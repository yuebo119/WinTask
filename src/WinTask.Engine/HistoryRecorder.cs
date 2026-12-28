using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>
/// Observes published snapshots off the sampling thread (on the notification pump). Records each
/// fresh NT-base sample in the 10-minute in-memory ring and enqueues a 5-second frame (system
/// metrics + Top-N/watched processes) to the single history writer without blocking sampling or
/// disk I/O. Stale replays and duplicate timestamps are ignored.
/// </summary>
public sealed class HistoryRecorder : IDisposable
{
    public const long WarmIntervalMs = 5_000;
    private const int MaxPendingLifecycle = 5_000;
    private const int MaxPendingEvents = 500;

    private readonly IHistoryStore _store;
    private readonly HistorySettings _settings;
    private readonly IProcessLifecycleSource? _lifecycleSource;
    private readonly PerformanceMeters? _meters;
    private readonly HotHistoryRing _hot = new();
    private readonly HistoryEventDetector _detector = new();
    private readonly HashSet<ProcessKey> _known = new();
    private readonly HashSet<ProcessKey> _seen = new();
    private readonly Dictionary<ProcessKey, string> _knownNames = new();
    private readonly List<HistoryProcessSample> _ranked = new(HotHistoryRing.MaxSamplesPerFrame);
    private readonly List<HistoryProcessSample> _warm = new(128);
    private readonly Dictionary<ProcessKey, WarmAccumulator> _warmAccumulators = new();
    private readonly List<WarmAccumulator> _rankedAccumulators = new(128);
    private readonly HashSet<ProcessKey> _selectedWarmKeys = new();
    private readonly Stack<WarmAccumulator> _accumulatorPool = new(128);
    private const int MaxPooledAccumulators = 2048;
    private readonly List<HistoryProcessLifecycle> _pendingLifecycle = new();
    private readonly List<HistoryEvent> _pendingEvents = new();
    private readonly Lock _watchGate = new();
    private HistoryWatchEntry[] _watched = [];
    private long _resetGeneration;
    private long _seenResetGeneration;
    private long _clockRollbacks;
    private long _lastClockSkewMs;
    private SamplingCoordinator? _sampler;
    private long _lastWarmWriteMonotonicMs;
    private long _lastRecordedUnixMs;
    private long _lastRecordedMonotonicMs;
    private long _lastSnapshotUnixMs;
    private long _ignoredStaleFrames;
    private long _ignoredDuplicateFrames;
    private bool _disposed;

    public HistoryRecorder(
        IHistoryStore store,
        HistorySettings settings,
        IProcessLifecycleSource? lifecycleSource = null,
        PerformanceMeters? meters = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(settings);
        _store = store;
        _settings = settings;
        _lifecycleSource = lifecycleSource;
        _meters = meters;
    }

    /// <summary>Frames skipped because the NT process skeleton was stale/supplementary.</summary>
    public long IgnoredStaleFrames => Volatile.Read(ref _ignoredStaleFrames);

    /// <summary>Frames skipped because their timestamp was not newer than the last recorded frame.</summary>
    public long IgnoredDuplicateFrames => Volatile.Read(ref _ignoredDuplicateFrames);

    public HotHistoryRing Hot => _hot;

    public int AccumulatorPoolCount => _accumulatorPool.Count;

    public long LastSampleUnixMs => System.Threading.Volatile.Read(ref _lastSnapshotUnixMs);

    public long CapturedFrames { get; private set; }

    public long EnqueuedBatches { get; private set; }

    /// <summary>Number of wall-clock rollbacks observed; recording continued on monotonic timestamps.</summary>
    public long ClockRollbacks => Interlocked.Read(ref _clockRollbacks);

    /// <summary>Last observed wall-clock rollback magnitude in milliseconds.</summary>
    public long LastClockSkewMs => Interlocked.Read(ref _lastClockSkewMs);

    public void UpdateWatched(IReadOnlyList<HistoryWatchEntry> watched)
    {
        ArgumentNullException.ThrowIfNull(watched);
        var copy = new HistoryWatchEntry[watched.Count];
        for (int i = 0; i < watched.Count; i++)
        {
            copy[i] = watched[i];
        }

        lock (_watchGate)
        {
            _watched = copy;
        }
    }

    private HistoryWatchEntry[] WatchedSnapshot()
    {
        lock (_watchGate)
        {
            return _watched.Length == 0 ? [] : (HistoryWatchEntry[])_watched.Clone();
        }
    }

    /// <summary>Drops pending pre-delete lifecycle/events after a full history delete.</summary>
    public void ResetAfterDeleteAll() => Interlocked.Increment(ref _resetGeneration);

    public void Attach(SamplingCoordinator sampler)
    {
        ArgumentNullException.ThrowIfNull(sampler);
        if (ReferenceEquals(_sampler, sampler))
        {
            return;
        }

        if (_sampler is not null)
        {
            _sampler.SnapshotPublished -= OnSnapshot;
        }

        _sampler = sampler;
        sampler.SnapshotPublished += OnSnapshot;
    }

    public void Detach()
    {
        if (_sampler is not null)
        {
            _sampler.SnapshotPublished -= OnSnapshot;
            _sampler = null;
        }
    }

    private void OnSnapshot(ProcessSnapshot snapshot)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            Capture(snapshot);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // History capture must never break the sampling loop.
        }
    }

    private void Capture(ProcessSnapshot snapshot)
    {
        if (!_settings.Enabled)
        {
            _warmAccumulators.Clear();
            return;
        }

        long ts = snapshot.TimestampUnixMs;
        if (ts <= 0)
        {
            return;
        }

        if (!IsNtFresh(snapshot))
        {
            Interlocked.Increment(ref _ignoredStaleFrames);
            return;
        }

        long monotonicMs = snapshot.TimestampMonotonicMs;
        // Deduplicate by monotonic sample time (stale replay, supplementary publish or manual
        // re-tick), not by wall clock: a UTC clock rollback must not stall recording.
        if (_lastRecordedMonotonicMs > 0 && monotonicMs > 0 && monotonicMs <= _lastRecordedMonotonicMs)
        {
            Interlocked.Increment(ref _ignoredDuplicateFrames);
            return;
        }

        if (_lastRecordedMonotonicMs > 0 && monotonicMs <= 0 && ts <= _lastRecordedUnixMs)
        {
            Interlocked.Increment(ref _ignoredDuplicateFrames);
            return;
        }

        long resetGeneration = Interlocked.Read(ref _resetGeneration);
        if (resetGeneration != _seenResetGeneration)
        {
            _seenResetGeneration = resetGeneration;
            _pendingLifecycle.Clear();
            _pendingEvents.Clear();
        }

        if (ts <= _lastRecordedUnixMs)
        {
            long skew = (_lastRecordedUnixMs + 1) - ts;
            ts = _lastRecordedUnixMs + 1;
            Interlocked.Increment(ref _clockRollbacks);
            Interlocked.Exchange(ref _lastClockSkewMs, skew);
        }

        _lastRecordedUnixMs = ts;
        double? tickIntervalSeconds = _lastRecordedMonotonicMs > 0 && monotonicMs > _lastRecordedMonotonicMs
            ? Math.Clamp((monotonicMs - _lastRecordedMonotonicMs) / 1000d, 0.1d, 60d)
            : null;
        _lastRecordedMonotonicMs = monotonicMs;
        Volatile.Write(ref _lastSnapshotUnixMs, ts);
        HistoryFramePoint frame = HistoryFramePoint.FromSystemMetrics(ts, snapshot.System);
        ProcessColumns columns = snapshot.Columns;
        int count = snapshot.Count;
        _seen.Clear();
        _ranked.Clear();
        int warmSetting = _settings.TopProcessCount;
        int rankCapacity = Math.Max(HotHistoryRing.MaxSamplesPerFrame, warmSetting);
        double sampleWeight = tickIntervalSeconds ?? 1d;

        for (int i = 0; i < count; i++)
        {
            ProcessRowView row = columns.Row(i);
            ProcessKey key = row.Key;
            string name = row.Name ?? string.Empty;
            _seen.Add(key);
            if (_known.Add(key))
            {
                _knownNames[key] = name;
                AddLifecycle(new HistoryProcessLifecycle(
                    key,
                    name,
                    StartUnixMs(key, ts),
                    null,
                    row.ParentPid,
                    row.Path,
                    TrimCommandLine(row.CommandLine),
                    null,
                    IsRedacted: true));
            }

            var sample = new HistoryProcessSample(
                ts,
                key,
                name,
                row.CpuPercent,
                row.MemoryBytes.HasValue ? (long)row.MemoryBytes.Value : null,
                row.DiskBytesPerSecond,
                row.NetworkMbps,
                row.GpuPercent,
                row.Power,
                tickIntervalSeconds);
            AccumulateSample(sample, sampleWeight);
            InsertRanked(sample, rankCapacity);
        }

        if (_known.Count > _seen.Count)
        {
            List<ProcessKey>? ended = null;
            foreach (ProcessKey key in _known)
            {
                if (!_seen.Contains(key))
                {
                    (ended ??= []).Add(key);
                }
            }

            if (ended is not null)
            {
                for (int i = 0; i < ended.Count; i++)
                {
                    ProcessKey key = ended[i];
                    _known.Remove(key);
                    string name = _knownNames.Remove(key, out string? stored) ? stored : string.Empty;
                    AddLifecycle(new HistoryProcessLifecycle(key, name, StartUnixMs(key, ts), ts, 0));
                }
            }
        }

        DrainLifecycleSource(ts);
        HistoryProcessSample? top = _ranked.Count > 0 ? _ranked[0] : null;

        if (_settings.EventsEnabled && top is { } topSample)
        {
            List<HistoryEvent>? events = _detector.Observe(frame, topSample, ts);
            if (events is not null)
            {
                for (int i = 0; i < events.Count && _pendingEvents.Count < MaxPendingEvents; i++)
                {
                    _pendingEvents.Add(events[i]);
                }
            }
        }

        // Warm persistence uses a monotonic 5-second cadence so wall-clock rollback cannot stall
        // history writes or trigger duplicate frames. The hot ring records the exact same process
        // sample set at warm ticks (and an empty sample set between ticks) so hot and persisted
        // process queries are interchangeable for the same window.
        bool warmDue = _lastWarmWriteMonotonicMs == 0
            || (monotonicMs > _lastWarmWriteMonotonicMs && monotonicMs - _lastWarmWriteMonotonicMs >= WarmIntervalMs);
        double? warmIntervalSeconds = null;
        if (warmDue)
        {
            warmIntervalSeconds = _lastWarmWriteMonotonicMs > 0 && monotonicMs > _lastWarmWriteMonotonicMs
                ? Math.Clamp((monotonicMs - _lastWarmWriteMonotonicMs) / 1000d, 0.1d, 60d)
                : tickIntervalSeconds;
            frame = frame with { IntervalSeconds = warmIntervalSeconds ?? tickIntervalSeconds ?? WarmIntervalMs / 1000d };
            BuildWarmSamples(warmSetting, warmIntervalSeconds, ts);
            _hot.Record(frame, CollectionsMarshal.AsSpan(_warm), persisted: true);
            _lastWarmWriteMonotonicMs = monotonicMs;
        }
        else
        {
            _hot.Record(frame, ReadOnlySpan<HistoryProcessSample>.Empty, persisted: false);
            return;
        }

        HistoryProcessSample[] samplesCopy = _warm.Count > 0 ? _warm.ToArray() : Array.Empty<HistoryProcessSample>();
        IReadOnlyList<HistoryProcessLifecycle>? lifecycle = _pendingLifecycle.Count > 0 ? _pendingLifecycle.ToArray() : null;
        IReadOnlyList<HistoryEvent>? pendingEvents = _pendingEvents.Count > 0 ? _pendingEvents.ToArray() : null;
        _pendingLifecycle.Clear();
        _pendingEvents.Clear();
        long enqueueStart = Stopwatch.GetTimestamp();
        HistoryEnqueueResult enqueueResult = _store.TryEnqueueWithResult(new HistoryWriteBatch(frame, samplesCopy, lifecycle, pendingEvents));
        _meters?.HistoryEnqueueMs.Add(Stopwatch.GetElapsedTime(enqueueStart).TotalMilliseconds);
        for (int i = 0; i < enqueueResult.EvictedCount; i++)
        {
            _meters?.RecordQueueDrop();
        }

        if (!enqueueResult.Accepted)
        {
            _meters?.RecordQueueDrop();
            return;
        }

        CapturedFrames++;
        EnqueuedBatches++;
    }

    private void AccumulateSample(in HistoryProcessSample sample, double weight)
    {
        if (!_warmAccumulators.TryGetValue(sample.Key, out WarmAccumulator? accumulator))
        {
            accumulator = _accumulatorPool.Count > 0
                ? _accumulatorPool.Pop()
                : new WarmAccumulator();
            accumulator.Reset(sample.Key, sample.Name ?? string.Empty);
            _warmAccumulators.Add(sample.Key, accumulator);
        }

        accumulator.Add(sample, weight);
    }

    private void BuildWarmSamples(int warmSetting, double? fallbackIntervalSeconds, long currentTimestampUnixMs)
    {
        _warm.Clear();
        if (_warmAccumulators.Count == 0)
        {
            return;
        }

        HistoryWatchEntry[] watched = WatchedSnapshot();
        HashSet<ProcessKey> selected = _selectedWarmKeys;
        selected.Clear();
        if (warmSetting <= 0)
        {
            foreach (ProcessKey key in _warmAccumulators.Keys)
            {
                selected.Add(key);
            }
        }
        else
        {
            List<WarmAccumulator> ranked = _rankedAccumulators;
            ranked.Clear();
            foreach (WarmAccumulator accumulator in _warmAccumulators.Values)
            {
                ranked.Add(accumulator);
            }

            ranked.Sort(static (left, right) =>
            {
                int cmp = (right.AverageCpu ?? -1d).CompareTo(left.AverageCpu ?? -1d);
                if (cmp != 0)
                {
                    return cmp;
                }

                cmp = (right.AverageMemoryBytes ?? 0L).CompareTo(left.AverageMemoryBytes ?? 0L);
                if (cmp != 0)
                {
                    return cmp;
                }

                cmp = left.Key.Pid.CompareTo(right.Key.Pid);
                return cmp != 0 ? cmp : left.Key.CreationTime100ns.CompareTo(right.Key.CreationTime100ns);
            });

            int addedActive = 0;
            for (int i = 0; i < ranked.Count; i++)
            {
                WarmAccumulator accumulator = ranked[i];
                if (!_seen.Contains(accumulator.Key))
                {
                    // Short-lived process closed before the bucket boundary: emit its accumulated
                    // interval statistics instead of silently dropping all samples in this bucket.
                    selected.Add(accumulator.Key);
                }
                else if (addedActive < warmSetting)
                {
                    selected.Add(accumulator.Key);
                    addedActive++;
                }
            }
        }

        for (int w = 0; w < watched.Length; w++)
        {
            if (_warmAccumulators.ContainsKey(watched[w].Key))
            {
                selected.Add(watched[w].Key);
            }
        }

        foreach (ProcessKey key in selected)
        {
            if (_warmAccumulators.TryGetValue(key, out WarmAccumulator? accumulator))
            {
                _warm.Add(accumulator.Build(currentTimestampUnixMs, fallbackIntervalSeconds));
            }
        }

        foreach (WarmAccumulator accumulator in _warmAccumulators.Values)
        {
            if (_accumulatorPool.Count < MaxPooledAccumulators)
            {
                accumulator.Reset(default, string.Empty);
                _accumulatorPool.Push(accumulator);
            }
        }

        _warmAccumulators.Clear();
    }

    private sealed class WarmAccumulator
    {
        private double _duration;
        private double _cpuSum;
        private double _cpuWeight;
        private double _memSum;
        private double _memWeight;
        private double _diskSum;
        private double _diskWeight;
        private double _gpuSum;
        private double _gpuWeight;
        private double _netSum;
        private double _netWeight;
        private bool _netMissing;
        private long _lastTimestampUnixMs;
        private ProcessPowerLevel? _power;
        private string _name = string.Empty;

        public ProcessKey Key { get; private set; }

        public void Reset(ProcessKey key, string name)
        {
            Key = key;
            _name = name;
            _duration = 0d;
            _cpuSum = 0d;
            _cpuWeight = 0d;
            _memSum = 0d;
            _memWeight = 0d;
            _diskSum = 0d;
            _diskWeight = 0d;
            _gpuSum = 0d;
            _gpuWeight = 0d;
            _netSum = 0d;
            _netWeight = 0d;
            _netMissing = false;
            _lastTimestampUnixMs = 0L;
            _power = null;
        }

        public double? AverageCpu => _cpuWeight > 0d ? _cpuSum / _cpuWeight : null;

        public long? AverageMemoryBytes => _memWeight > 0d ? (long)(_memSum / _memWeight) : null;

        public void Add(in HistoryProcessSample sample, double weight)
        {
            if (!string.IsNullOrEmpty(sample.Name))
            {
                _name = sample.Name;
            }

            _lastTimestampUnixMs = sample.TimestampUnixMs;
            _power = sample.Power ?? _power;
            _duration += weight;
            if (sample.CpuPercent is { } cpu)
            {
                _cpuSum += cpu * weight;
                _cpuWeight += weight;
            }

            if (sample.MemoryBytes is { } memory)
            {
                _memSum += memory * weight;
                _memWeight += weight;
            }

            if (sample.DiskBytesPerSecond is { } disk)
            {
                _diskSum += disk * weight;
                _diskWeight += weight;
            }

            if (sample.GpuPercent is { } gpu)
            {
                _gpuSum += gpu * weight;
                _gpuWeight += weight;
            }

            if (sample.NetworkMbps is { } net)
            {
                _netSum += net * weight;
                _netWeight += weight;
            }
            else
            {
                _netMissing = true;
            }
        }

        public HistoryProcessSample Build(long currentTimestampUnixMs, double? fallbackIntervalSeconds)
        {
            double duration = _duration > 0d ? _duration : fallbackIntervalSeconds ?? 0d;
            double? networkAverage = !_netMissing && _netWeight > 0d ? _netSum / _netWeight : null;
            return new HistoryProcessSample(
                _lastTimestampUnixMs > 0 ? _lastTimestampUnixMs : currentTimestampUnixMs,
                Key,
                _name,
                AverageCpu,
                AverageMemoryBytes,
                _diskWeight > 0d ? _diskSum / _diskWeight : null,
                networkAverage,
                _gpuWeight > 0d ? _gpuSum / _gpuWeight : null,
                _power,
                duration > 0d ? duration : fallbackIntervalSeconds);
        }
    }

    private static bool IsNtFresh(ProcessSnapshot snapshot)
    {
        IReadOnlyList<SourceSnapshotState> states = snapshot.SourceStates;
        if (states.Count == 0)
        {
            return true;
        }

        for (int i = 0; i < states.Count; i++)
        {
            if (string.Equals(states[i].SourceName, SourceNames.NtSnapshot, StringComparison.Ordinal))
            {
                return states[i].Status == SourceFreshness.Fresh;
            }
        }

        return true;
    }

    private void InsertRanked(in HistoryProcessSample sample, int capacity)
    {
        int index = _ranked.Count;
        while (index > 0 && IsBetter(sample, _ranked[index - 1]))
        {
            index--;
        }

        if (index >= capacity)
        {
            return;
        }

        if (_ranked.Count >= capacity)
        {
            _ranked.RemoveAt(capacity - 1);
        }

        _ranked.Insert(index, sample);
    }

    private static bool IsBetter(in HistoryProcessSample candidate, in HistoryProcessSample existing)
    {
        int cpu = (candidate.CpuPercent ?? -1d).CompareTo(existing.CpuPercent ?? -1d);
        if (cpu != 0)
        {
            return cpu > 0;
        }

        return (candidate.MemoryBytes ?? 0) > (existing.MemoryBytes ?? 0);
    }

    private void DrainLifecycleSource(long ts)
    {
        if (_lifecycleSource is not { IsAvailable: true })
        {
            return;
        }

        IReadOnlyList<ProcessLifecycleEvent>? drained = _lifecycleSource.Drain();
        if (drained is null || drained.Count == 0)
        {
            return;
        }

        for (int i = 0; i < drained.Count; i++)
        {
            ProcessLifecycleEvent item = drained[i];
            if (item.IsStart)
            {
                uint parentPid = item.ParentPid;
                ProcessKey key = item.Key;
                string name = item.Name ?? string.Empty;
                string? path = item.Path;
                string? commandLine = item.CommandLine is null ? null : SensitiveDataRedactor.RedactCommandLine(item.CommandLine);
                string? user = item.UserName;
                if (!_seen.Contains(key))
                {
                    AddLifecycle(new HistoryProcessLifecycle(
                        key,
                        name,
                        StartUnixMs(key, item.TimestampUnixMs),
                        null,
                        parentPid,
                        path,
                        commandLine,
                        user,
                        IsRedacted: true));
                }
            }
            else
            {
                AddLifecycle(new HistoryProcessLifecycle(
                    item.Key,
                    item.Name ?? string.Empty,
                    StartUnixMs(item.Key, item.TimestampUnixMs),
                    item.TimestampUnixMs,
                    item.ParentPid));
            }
        }
    }

    private void AddLifecycle(HistoryProcessLifecycle lifecycle)
    {
        if (_pendingLifecycle.Count >= MaxPendingLifecycle)
        {
            _pendingLifecycle.RemoveAt(0);
        }

        _pendingLifecycle.Add(lifecycle);
    }

    private static long StartUnixMs(ProcessKey key, long fallbackUnixMs)
    {
        DateTimeOffset? created = key.CreationTimeUtc;
        if (created is { } value)
        {
            long ms = value.ToUnixTimeMilliseconds();
            if (ms > 0 && ms <= fallbackUnixMs + 86_400_000L)
            {
                return ms;
            }
        }

        return fallbackUnixMs;
    }

    private static string? TrimCommandLine(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
        {
            return null;
        }

        string redacted = SensitiveDataRedactor.RedactCommandLine(commandLine);
        return redacted.Length > 1024 ? redacted[..1024] : redacted;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Detach();
        _lifecycleSource?.Dispose();
    }
}
