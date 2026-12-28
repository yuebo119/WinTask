using System;
using System.Collections.Generic;
using System.Threading;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>
/// Fixed-capacity in-memory ring for the last 10 minutes of 1-second samples (system frame plus
/// up to Top-40 and watched process samples per frame). Queries scan at most 600 slots
/// (&lt;10 ms, no disk I/O) and use the same bucketing/filtering rules as the SQLite store.
/// </summary>
public sealed class HotHistoryRing
{
    public const int CapacitySeconds = 600;
    public const int MaxSamplesPerFrame = 40 + HistorySettings.MaxWatchedProcesses;

    private static readonly long[] s_bucketStepsMs =
    [
        5_000, 10_000, 30_000, 60_000, 300_000, 600_000, 1_800_000, 3_600_000,
    ];

    private readonly Lock _gate = new();
    private readonly HistoryFramePoint?[] _frames = new HistoryFramePoint?[CapacitySeconds];
    private readonly HistoryProcessSample[]?[] _samples = new HistoryProcessSample[CapacitySeconds][];
    private readonly int[] _sampleCounts = new int[CapacitySeconds];
    private readonly bool[] _truncatedSlots = new bool[CapacitySeconds];
    private readonly bool[] _persistedSlots = new bool[CapacitySeconds];
    private int _truncatedSlotCount;
    private int _next;
    private int _count;

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _count;
            }
        }
    }

    public long? OldestTimestampUnixMs
    {
        get
        {
            lock (_gate)
            {
                if (_count == 0)
                {
                    return null;
                }

                int start = (_next - _count + CapacitySeconds) % CapacitySeconds;
                return _frames[start]?.TimestampUnixMs;
            }
        }
    }

    public long? NewestTimestampUnixMs
    {
        get
        {
            lock (_gate)
            {
                if (_count == 0)
                {
                    return null;
                }

                int last = (_next - 1 + CapacitySeconds) % CapacitySeconds;
                return _frames[last]?.TimestampUnixMs;
            }
        }
    }

    /// <summary>True when any retained frame had more samples than this ring can hold.</summary>
    public bool HasTruncatedSamples
    {
        get
        {
            lock (_gate)
            {
                return _truncatedSlotCount > 0;
            }
        }
    }

    /// <summary>Diagnostics: number of ring slots that currently own a sample array.</summary>
    public int AllocatedSampleArrayCount
    {
        get
        {
            lock (_gate)
            {
                int count = 0;
                for (int i = 0; i < _samples.Length; i++)
                {
                    if (_samples[i] is not null)
                    {
                        count++;
                    }
                }

                return count;
            }
        }
    }

    /// <summary>Diagnostics: total sample struct slots currently allocated across the ring.</summary>
    public long AllocatedSampleCapacity
    {
        get
        {
            lock (_gate)
            {
                long capacity = 0;
                for (int i = 0; i < _samples.Length; i++)
                {
                    if (_samples[i] is { } buffer)
                    {
                        capacity += buffer.Length;
                    }
                }

                return capacity;
            }
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            Array.Clear(_frames);
            Array.Clear(_samples);
            Array.Clear(_sampleCounts);
            Array.Clear(_truncatedSlots);
            Array.Clear(_persistedSlots);
            _truncatedSlotCount = 0;
            _next = 0;
            _count = 0;
        }
    }

    /// <summary>Removes one process identity from every frame in the ring (after a store delete).</summary>
    public void RemoveProcess(ProcessKey key)
    {
        lock (_gate)
        {
            for (int slot = 0; slot < CapacitySeconds; slot++)
            {
                HistoryProcessSample[]? buffer = _samples[slot];
                int count = _sampleCounts[slot];
                if (buffer is null || count == 0)
                {
                    continue;
                }

                int write = 0;
                for (int i = 0; i < count; i++)
                {
                    if (!buffer[i].Key.Equals(key))
                    {
                        if (write != i)
                        {
                            buffer[write] = buffer[i];
                        }

                        write++;
                    }
                }

                if (write < count)
                {
                    Array.Clear(buffer, write, count - write);
                    _sampleCounts[slot] = write;
                }
            }
        }
    }

    /// <summary>
    /// Appends one frame. Returns false (without overwriting history) when the frame timestamp is
    /// not newer than the newest recorded sample, keeping the ring strictly monotonic.
    /// </summary>
    public bool Record(HistoryFramePoint frame, ReadOnlySpan<HistoryProcessSample> samples, bool persisted = true)
    {
        ArgumentNullException.ThrowIfNull(frame);
        lock (_gate)
        {
            if (_count > 0)
            {
                int last = (_next - 1 + CapacitySeconds) % CapacitySeconds;
                if (_frames[last] is { } newest && frame.TimestampUnixMs <= newest.TimestampUnixMs)
                {
                    return false;
                }
            }

            int slot = _next;
            _frames[slot] = frame;
            _persistedSlots[slot] = persisted;
            int previousCount = _sampleCounts[slot];
            if (_truncatedSlots[slot])
            {
                _truncatedSlotCount--;
                _truncatedSlots[slot] = false;
            }

            // Allocate/reuse a slot array sized to the actual non-PID-0 payload instead of always
            // reserving MaxSamplesPerFrame. Warm ticks only every 5 s, so most ring slots stay at
            // zero samples and never allocate storage at all.
            int required = 0;
            bool truncated = false;
            for (int i = 0; i < samples.Length; i++)
            {
                if (samples[i].Key.Pid == 0)
                {
                    continue;
                }

                if (required >= MaxSamplesPerFrame)
                {
                    truncated = true;
                    break;
                }

                required++;
            }

            HistoryProcessSample[]? buffer = _samples[slot];
            if (required == 0)
            {
                if (buffer is not null && previousCount > 0)
                {
                    Array.Clear(buffer, 0, previousCount);
                }

                if (buffer is not null && buffer.Length > 32)
                {
                    _samples[slot] = null;
                }

                _sampleCounts[slot] = 0;
                _next = (_next + 1) % CapacitySeconds;
                if (_count < CapacitySeconds)
                {
                    _count++;
                }

                return true;
            }

            if (buffer is null || buffer.Length < required)
            {
                buffer = new HistoryProcessSample[required];
                _samples[slot] = buffer;
                previousCount = 0;
            }
            else if (buffer.Length > 32 && buffer.Length > required * 4)
            {
                // Shrink slots reused by a much smaller frame so a burst does not permanently
                // retain the peak array capacity.
                var shrunk = new HistoryProcessSample[Math.Max(required, 8)];
                _samples[slot] = shrunk;
                buffer = shrunk;
                previousCount = 0;
            }

            int written = 0;
            for (int i = 0; i < samples.Length && written < required; i++)
            {
                if (samples[i].Key.Pid != 0)
                {
                    buffer[written++] = samples[i];
                }
            }

            if (truncated)
            {
                _truncatedSlots[slot] = true;
                _truncatedSlotCount++;
            }

            // Release stale string references left in the reused slot beyond the new frame.
            if (previousCount > written)
            {
                Array.Clear(buffer, written, previousCount - written);
            }

            _sampleCounts[slot] = written;
            _next = (_next + 1) % CapacitySeconds;
            if (_count < CapacitySeconds)
            {
                _count++;
            }

            return true;
        }
    }

    public IReadOnlyList<HistoryFramePoint> QueryFrames(long fromUnixMs, long toUnixMs)
    {
        lock (_gate)
        {
            var result = new List<HistoryFramePoint>();
            if (_count == 0 || toUnixMs < fromUnixMs)
            {
                return result;
            }

            int start = (_next - _count + CapacitySeconds) % CapacitySeconds;
            for (int i = 0; i < _count; i++)
            {
                HistoryFramePoint? frame = _frames[(start + i) % CapacitySeconds];
                if (frame is not null && frame.TimestampUnixMs >= fromUnixMs && frame.TimestampUnixMs < toUnixMs)
                {
                    result.Add(frame);
                }
            }

            return result;
        }
    }

    public IReadOnlyList<HistoryFramePoint> QueryFramesBucketed(
        long fromUnixMs,
        long toUnixMs,
        int maxPoints,
        bool includeMinuteAggregates = true)
    {
        lock (_gate)
        {
            if (_count == 0 || toUnixMs <= fromUnixMs)
            {
                return Array.Empty<HistoryFramePoint>();
            }

            long bucketMs = ComputeBucketMs(fromUnixMs, toUnixMs, maxPoints);
            var result = new List<HistoryFramePoint>();
            int start = (_next - _count + CapacitySeconds) % CapacitySeconds;
            long currentBucket = long.MinValue;
            FrameAccumulator accumulator = default;
            bool hasBucket = false;
            for (int i = 0; i < _count; i++)
            {
                int slotIndex = (start + i) % CapacitySeconds;
                HistoryFramePoint? frame = _frames[slotIndex];
                if (frame is null
                    || !_persistedSlots[slotIndex]
                    || frame.TimestampUnixMs < fromUnixMs
                    || frame.TimestampUnixMs >= toUnixMs
                    || (!includeMinuteAggregates && frame.ResolutionMinutes > 0))
                {
                    continue;
                }

                long bucket = frame.TimestampUnixMs / bucketMs * bucketMs;
                if (!hasBucket || bucket != currentBucket)
                {
                    if (hasBucket)
                    {
                        result.Add(accumulator.Build(currentBucket, bucketMs));
                    }

                    currentBucket = bucket;
                    accumulator = default;
                    hasBucket = true;
                }

                accumulator.Add(frame);
            }

            if (hasBucket)
            {
                result.Add(accumulator.Build(currentBucket, bucketMs));
            }

            return result;
        }
    }

    public IReadOnlyList<HistoryProcessAggregate> QueryProcesses(
        long fromUnixMs,
        long toUnixMs,
        int limit,
        IReadOnlyList<ProcessKey>? focusKeys = null)
    {
        limit = Math.Clamp(limit, 1, 200);
        lock (_gate)
        {
            var aggregates = new Dictionary<ProcessKey, Accumulator>();
            if (_count == 0 || toUnixMs <= fromUnixMs)
            {
                return Array.Empty<HistoryProcessAggregate>();
            }

            long mid = fromUnixMs + ((toUnixMs - fromUnixMs) / 2);
            int start = (_next - _count + CapacitySeconds) % CapacitySeconds;
            for (int i = 0; i < _count; i++)
            {
                int slot = (start + i) % CapacitySeconds;
                HistoryFramePoint? frame = _frames[slot];
                if (frame is null || frame.TimestampUnixMs < fromUnixMs || frame.TimestampUnixMs >= toUnixMs)
                {
                    continue;
                }

                HistoryProcessSample[]? samples = _samples[slot];
                int sampleCount = _sampleCounts[slot];
                if (samples is null || sampleCount == 0)
                {
                    continue;
                }

                for (int j = 0; j < sampleCount; j++)
                {
                    ref HistoryProcessSample sample = ref samples[j];
                    if (!aggregates.TryGetValue(sample.Key, out Accumulator accumulator))
                    {
                        accumulator = new Accumulator(sample.Name);
                    }

                    accumulator.Add(sample, mid);
                    aggregates[sample.Key] = accumulator;
                }
            }

            var result = new List<HistoryProcessAggregate>(Math.Min(aggregates.Count, limit));
            var resultKeys = new HashSet<ProcessKey>();
            if (aggregates.Count > 0)
            {
                var ranked = new List<HistoryProcessAggregate>(aggregates.Count);
                foreach (KeyValuePair<ProcessKey, Accumulator> pair in aggregates)
                {
                    ranked.Add(pair.Value.Build(pair.Key));
                }

                ranked.Sort(static (a, b) =>
                {
                    int cmp = (b.AverageCpuPercent ?? -1).CompareTo(a.AverageCpuPercent ?? -1);
                    if (cmp != 0)
                    {
                        return cmp;
                    }

                    cmp = (b.AverageMemoryBytes ?? 0).CompareTo(a.AverageMemoryBytes ?? 0);
                    if (cmp != 0)
                    {
                        return cmp;
                    }

                    cmp = a.Key.Pid.CompareTo(b.Key.Pid);
                    return cmp != 0 ? cmp : a.Key.CreationTime100ns.CompareTo(b.Key.CreationTime100ns);
                });

                int take = Math.Min(ranked.Count, limit);
                for (int i = 0; i < take; i++)
                {
                    result.Add(ranked[i]);
                    resultKeys.Add(ranked[i].Key);
                }
            }

            if (focusKeys is { Count: > 0 })
            {
                var unique = new HashSet<ProcessKey>();
                for (int i = 0; i < focusKeys.Count && unique.Count < 1000; i++)
                {
                    ProcessKey key = focusKeys[i];
                    if (key.Pid != 0)
                    {
                        unique.Add(key);
                    }
                }

                if (unique.Count > 0)
                {
                    var ordered = new List<ProcessKey>(unique);
                    ordered.Sort(static (left, right) =>
                    {
                        int cmp = left.Pid.CompareTo(right.Pid);
                        return cmp != 0 ? cmp : left.CreationTime100ns.CompareTo(right.CreationTime100ns);
                    });
                    for (int i = 0; i < ordered.Count; i++)
                    {
                        ProcessKey key = ordered[i];
                        if (resultKeys.Add(key) && aggregates.TryGetValue(key, out Accumulator accumulator))
                        {
                            result.Add(accumulator.Build(key));
                        }
                    }
                }
            }

            return result;
        }
    }

    /// <summary>Returns one process's samples in the same chronological order/limit as the SQL store.</summary>
    public IReadOnlyList<HistoryProcessSample> QuerySamples(ProcessKey key, long fromUnixMs, long toUnixMs, int limit)
    {
        limit = Math.Clamp(limit, 1, 100_000);
        lock (_gate)
        {
            if (_count == 0 || toUnixMs <= fromUnixMs || key.Pid == 0)
            {
                return Array.Empty<HistoryProcessSample>();
            }

            var result = new List<HistoryProcessSample>();
            int start = (_next - _count + CapacitySeconds) % CapacitySeconds;
            for (int i = 0; i < _count; i++)
            {
                int slot = (start + i) % CapacitySeconds;
                HistoryFramePoint? frame = _frames[slot];
                if (frame is null || frame.TimestampUnixMs < fromUnixMs || frame.TimestampUnixMs >= toUnixMs)
                {
                    continue;
                }

                HistoryProcessSample[]? samples = _samples[slot];
                int sampleCount = _sampleCounts[slot];
                if (samples is null || sampleCount == 0)
                {
                    continue;
                }

                for (int j = 0; j < sampleCount; j++)
                {
                    if (samples[j].Key.Equals(key))
                    {
                        result.Add(samples[j]);
                    }
                }
            }

            if (result.Count > limit)
            {
                result.RemoveRange(0, result.Count - limit);
            }

            return result;
        }
    }

    private static long ComputeBucketMs(long fromUnixMs, long toUnixMs, int maxPoints)
    {
        long span = Math.Max(1, toUnixMs - fromUnixMs);
        int points = Math.Clamp(maxPoints, 10, 5000);
        for (int i = 0; i < s_bucketStepsMs.Length; i++)
        {
            if (span / (double)s_bucketStepsMs[i] <= points)
            {
                return s_bucketStepsMs[i];
            }
        }

        return s_bucketStepsMs[^1];
    }

    private struct FrameAccumulator
    {
        private double _cpuSum;
        private int _cpuCount;
        private double _memUsedSum;
        private int _memUsedCount;
        private double _memAvailSum;
        private int _memAvailCount;
        private double _memTotalSum;
        private int _memTotalCount;
        private double _diskActivitySum;
        private int _diskActivityCount;
        private double? _latencyMax;
        private double _diskQueueSum;
        private int _diskQueueCount;
        private double _netSendSum;
        private int _netSendCount;
        private double _netRecvSum;
        private int _netRecvCount;
        private double _gpuSum;
        private int _gpuCount;
        private double _batterySum;
        private int _batteryCount;
        private double? _cpuMin;
        private double? _cpuMax;
        private double? _gpuMax;
        private int _maxResolution;

        public void Add(HistoryFramePoint frame)
        {
            Accumulate(frame.CpuPercent, ref _cpuSum, ref _cpuCount);
            Accumulate(frame.MemoryUsedPercent, ref _memUsedSum, ref _memUsedCount);
            Accumulate(frame.MemoryAvailableBytes, ref _memAvailSum, ref _memAvailCount);
            Accumulate(frame.MemoryTotalBytes, ref _memTotalSum, ref _memTotalCount);
            Accumulate(frame.DiskActivityPercent, ref _diskActivitySum, ref _diskActivityCount);
            if (frame.DiskLatencyMs is { } latency)
            {
                _latencyMax = _latencyMax is null ? latency : Math.Max(_latencyMax.Value, latency);
            }

            Accumulate(frame.DiskQueue, ref _diskQueueSum, ref _diskQueueCount);
            Accumulate(frame.NetworkSendBytesPerSecond, ref _netSendSum, ref _netSendCount);
            Accumulate(frame.NetworkReceiveBytesPerSecond, ref _netRecvSum, ref _netRecvCount);
            Accumulate(frame.GpuPercent, ref _gpuSum, ref _gpuCount);
            Accumulate(frame.BatteryPercent, ref _batterySum, ref _batteryCount);
            if (frame.CpuMin is { } cpuMin)
            {
                _cpuMin = _cpuMin is null ? cpuMin : Math.Min(_cpuMin.Value, cpuMin);
            }

            if (frame.CpuMax is { } cpuMax)
            {
                _cpuMax = _cpuMax is null ? cpuMax : Math.Max(_cpuMax.Value, cpuMax);
            }

            if (frame.GpuMax is { } gpuMax)
            {
                _gpuMax = _gpuMax is null ? gpuMax : Math.Max(_gpuMax.Value, gpuMax);
            }

            _maxResolution = Math.Max(_maxResolution, frame.ResolutionMinutes > 0 ? 1 : 0);
        }

        public readonly HistoryFramePoint Build(long bucketUnixMs, long bucketMs) => new(
            bucketUnixMs,
            Average(_cpuSum, _cpuCount),
            Average(_memUsedSum, _memUsedCount),
            AverageLong(_memAvailSum, _memAvailCount),
            AverageLong(_memTotalSum, _memTotalCount),
            Average(_diskActivitySum, _diskActivityCount),
            _latencyMax,
            Average(_diskQueueSum, _diskQueueCount),
            Average(_netSendSum, _netSendCount),
            Average(_netRecvSum, _netRecvCount),
            Average(_gpuSum, _gpuCount),
            Average(_batterySum, _batteryCount),
            bucketMs >= 60_000 ? (int)Math.Max(1, bucketMs / 60_000) : _maxResolution,
            _cpuMin,
            _cpuMax,
            _gpuMax);

        private static void Accumulate(double? value, ref double sum, ref int count)
        {
            if (value is { } v)
            {
                sum += v;
                count++;
            }
        }

        private static void Accumulate(long? value, ref double sum, ref int count)
        {
            if (value is { } v)
            {
                sum += v;
                count++;
            }
        }

        private static double? Average(double sum, int count) => count > 0 ? sum / count : null;

        private static long? AverageLong(double sum, int count) => count > 0 ? (long)(sum / count) : null;
    }

    private struct Accumulator
    {
        private string _name;
        private double _cpuSum;
        private int _cpuCount;
        private double? _cpuMax;
        private double _memSum;
        private int _memCount;
        private long? _memMax;
        private double _diskSum;
        private int _diskCount;
        private double _netBytesSum;
        private int _netCount;
        private double _gpuSum;
        private int _gpuCount;
        private double _earlySum;
        private int _earlyCount;
        private double _lateSum;
        private int _lateCount;
        private int _count;
        private long _first;
        private long _last;

        public Accumulator(string name)
        {
            _name = name ?? string.Empty;
            _first = long.MaxValue;
            _last = long.MinValue;
        }

        public void Add(HistoryProcessSample sample, long mid)
        {
            if (string.CompareOrdinal(sample.Name ?? string.Empty, _name) > 0)
            {
                _name = sample.Name ?? string.Empty;
            }

            _count++;
            if (sample.TimestampUnixMs < _first)
            {
                _first = sample.TimestampUnixMs;
            }

            if (sample.TimestampUnixMs > _last)
            {
                _last = sample.TimestampUnixMs;
            }

            if (sample.CpuPercent is { } cpu)
            {
                _cpuSum += cpu;
                _cpuCount++;
                _cpuMax = _cpuMax is null ? cpu : Math.Max(_cpuMax.Value, cpu);
                if (sample.TimestampUnixMs < mid)
                {
                    _earlySum += cpu;
                    _earlyCount++;
                }
                else
                {
                    _lateSum += cpu;
                    _lateCount++;
                }
            }

            if (sample.MemoryBytes is { } mem)
            {
                _memSum += mem;
                _memCount++;
                _memMax = _memMax is null ? mem : Math.Max(_memMax.Value, mem);
            }

            if (sample.DiskBytesPerSecond is { } disk)
            {
                _diskSum += disk;
                _diskCount++;
            }

            if (sample.NetworkMbps is { } net)
            {
                // Integrate rate over the actual sample interval; legacy samples without interval
                // keep the historical 5-second assumption rather than fabricating a new value.
                _netBytesSum += net * 125_000d * (sample.IntervalSeconds ?? 5d);
                _netCount++;
            }

            if (sample.GpuPercent is { } gpu)
            {
                _gpuSum += gpu;
                _gpuCount++;
            }
        }

        public readonly HistoryProcessAggregate Build(ProcessKey key) => new(
            key,
            _name,
            _cpuCount > 0 ? _cpuSum / _cpuCount : null,
            _cpuMax,
            _memCount > 0 ? (long)(_memSum / _memCount) : null,
            _memMax,
            _diskCount > 0 ? _diskSum / _diskCount : null,
            _netCount > 0 ? _netBytesSum : null,
            _gpuCount > 0 ? _gpuSum / _gpuCount : null,
            _count,
            _first == long.MaxValue ? 0 : _first,
            _last == long.MinValue ? 0 : _last,
            _earlyCount > 0 ? _earlySum / _earlyCount : null,
            _lateCount > 0 ? _lateSum / _lateCount : null);
    }
}
