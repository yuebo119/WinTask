using System;
using System.Collections.Generic;
using System.Threading;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>
/// Fixed-capacity in-memory ring for the last 10 minutes of 1-second samples (system frame plus
/// up to 40 process samples per frame). Queries scan at most 600 slots (&lt;10 ms, no disk I/O).
/// </summary>
public sealed class HotHistoryRing
{
    public const int CapacitySeconds = 600;
    public const int MaxSamplesPerFrame = 40;

    private readonly Lock _gate = new();
    private readonly HistoryFramePoint?[] _frames = new HistoryFramePoint?[CapacitySeconds];
    private readonly HistoryProcessSample[][] _samples = new HistoryProcessSample[CapacitySeconds][];
    private readonly int[] _sampleCounts = new int[CapacitySeconds];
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

    public void Clear()
    {
        lock (_gate)
        {
            Array.Clear(_frames);
            Array.Clear(_samples);
            Array.Clear(_sampleCounts);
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
    public bool Record(HistoryFramePoint frame, ReadOnlySpan<HistoryProcessSample> samples)
    {
        ArgumentNullException.ThrowIfNull(frame);
        int take = Math.Min(samples.Length, MaxSamplesPerFrame);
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
            HistoryProcessSample[] buffer = _samples[slot] ??= new HistoryProcessSample[MaxSamplesPerFrame];
            int previousCount = _sampleCounts[slot];
            int written = 0;
            for (int i = 0; i < take; i++)
            {
                if (samples[i].Key.Pid != 0)
                {
                    buffer[written++] = samples[i];
                }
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

    public IReadOnlyList<HistoryProcessAggregate> QueryProcesses(long fromUnixMs, long toUnixMs, int limit)
    {
        limit = Math.Clamp(limit, 1, 100);
        lock (_gate)
        {
            var aggregates = new Dictionary<ProcessKey, Accumulator>();
            if (_count == 0 || toUnixMs < fromUnixMs)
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

            var result = new List<HistoryProcessAggregate>(aggregates.Count);
            foreach (KeyValuePair<ProcessKey, Accumulator> pair in aggregates)
            {
                result.Add(pair.Value.Build(pair.Key));
            }

            result.Sort(static (a, b) =>
            {
                int cmp = (b.AverageCpuPercent ?? -1).CompareTo(a.AverageCpuPercent ?? -1);
                if (cmp != 0)
                {
                    return cmp;
                }

                return (b.AverageMemoryBytes ?? 0).CompareTo(a.AverageMemoryBytes ?? 0);
            });
            if (result.Count > limit)
            {
                result.RemoveRange(limit, result.Count - limit);
            }

            return result;
        }
    }

    private struct Accumulator
    {
        private readonly string _name;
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
