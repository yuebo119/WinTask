using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>
/// Observes published snapshots on the sampling thread. Records every sample in the 10-minute
/// in-memory ring and enqueues a 5-second frame (system metrics + Top-N/watched processes)
/// to the single history writer without blocking sampling or disk I/O.
/// </summary>
public sealed class HistoryRecorder : IDisposable
{
    public const long WarmIntervalMs = 5_000;
    private const int MaxPendingLifecycle = 5_000;
    private const int MaxPendingEvents = 500;

    private readonly IHistoryStore _store;
    private readonly HistorySettings _settings;
    private readonly IProcessLifecycleSource? _lifecycleSource;
    private readonly HotHistoryRing _hot = new();
    private readonly HistoryEventDetector _detector = new();
    private readonly HashSet<ProcessKey> _known = new();
    private readonly HashSet<ProcessKey> _seen = new();
    private readonly Dictionary<ProcessKey, string> _knownNames = new();
    private readonly List<HistoryProcessSample> _samples = new(512);
    private readonly List<HistoryProcessSample> _warm = new(128);
    private readonly List<HistoryProcessSample> _hotSamples = new(HotHistoryRing.MaxSamplesPerFrame);
    private readonly List<HistoryProcessLifecycle> _pendingLifecycle = new();
    private readonly List<HistoryEvent> _pendingEvents = new();
    private SamplingCoordinator? _sampler;
    private long _lastWarmWriteUnixMs;
    private long _lastSnapshotUnixMs;
    private bool _disposed;

    public HistoryRecorder(IHistoryStore store, HistorySettings settings, IProcessLifecycleSource? lifecycleSource = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(settings);
        _store = store;
        _settings = settings;
        _lifecycleSource = lifecycleSource;
    }

    public HotHistoryRing Hot => _hot;

    public long LastSampleUnixMs => System.Threading.Volatile.Read(ref _lastSnapshotUnixMs);

    public long CapturedFrames { get; private set; }

    public long EnqueuedBatches { get; private set; }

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
            return;
        }

        long ts = snapshot.TimestampUnixMs;
        if (ts <= 0)
        {
            return;
        }

        Volatile.Write(ref _lastSnapshotUnixMs, ts);
        HistoryFramePoint frame = HistoryFramePoint.FromSystemMetrics(ts, snapshot.System);
        ProcessColumns columns = snapshot.Columns;
        int count = snapshot.Count;
        _samples.Clear();
        _seen.Clear();

        for (int i = 0; i < count; i++)
        {
            ProcessRowView row = columns.Row(i);
            if (row.Key.Pid == 0)
            {
                // System Idle Process is idle CPU time, not a process workload; keep history lists
                // comparable to the process page instead of ranking idle time as a top process.
                continue;
            }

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

            _samples.Add(new HistoryProcessSample(
                ts,
                key,
                name,
                row.CpuPercent,
                row.MemoryBytes.HasValue ? (long)row.MemoryBytes.Value : null,
                row.DiskBytesPerSecond,
                row.NetworkMbps,
                row.GpuPercent,
                row.Power));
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
        _samples.Sort(static (a, b) =>
        {
            int cmp = (b.CpuPercent ?? -1).CompareTo(a.CpuPercent ?? -1);
            if (cmp != 0)
            {
                return cmp;
            }

            return (b.MemoryBytes ?? 0).CompareTo(a.MemoryBytes ?? 0);
        });

        HistoryProcessSample? top = _samples.Count > 0 ? _samples[0] : null;
        _hotSamples.Clear();
        int hotCount = Math.Min(_samples.Count, HotHistoryRing.MaxSamplesPerFrame);
        for (int i = 0; i < hotCount; i++)
        {
            _hotSamples.Add(_samples[i]);
        }

        _hot.Record(frame, CollectionsMarshal.AsSpan(_hotSamples));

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

        if (_lastWarmWriteUnixMs != 0 && ts - _lastWarmWriteUnixMs < WarmIntervalMs)
        {
            return;
        }

        _lastWarmWriteUnixMs = ts;
        _warm.Clear();
        int topProcessCount = _settings.TopProcessCount <= 0
            ? _samples.Count
            : Math.Min(_settings.TopProcessCount, _samples.Count);
        for (int i = 0; i < topProcessCount; i++)
        {
            _warm.Add(_samples[i]);
        }

        if (_settings.WatchedProcesses.Count > 0)
        {
            for (int w = 0; w < _settings.WatchedProcesses.Count; w++)
            {
                ProcessKey watchedKey = _settings.WatchedProcesses[w].Key;
                if (ContainsKey(_warm, watchedKey))
                {
                    continue;
                }

                for (int i = topProcessCount; i < _samples.Count; i++)
                {
                    if (_samples[i].Key == watchedKey)
                    {
                        _warm.Add(_samples[i]);
                        break;
                    }
                }
            }
        }

        HistoryProcessSample[] samplesCopy = _warm.Count > 0 ? _warm.ToArray() : Array.Empty<HistoryProcessSample>();
        IReadOnlyList<HistoryProcessLifecycle>? lifecycle = _pendingLifecycle.Count > 0 ? _pendingLifecycle.ToArray() : null;
        IReadOnlyList<HistoryEvent>? pendingEvents = _pendingEvents.Count > 0 ? _pendingEvents.ToArray() : null;
        _pendingLifecycle.Clear();
        _pendingEvents.Clear();
        _store.TryEnqueue(new HistoryWriteBatch(frame, samplesCopy, lifecycle, pendingEvents));
        CapturedFrames++;
        EnqueuedBatches++;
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

    private static bool ContainsKey(List<HistoryProcessSample> list, ProcessKey key)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].Key == key)
            {
                return true;
            }
        }

        return false;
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
