using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>
/// Engine facade over the history store and recorder: hot-ring lookups, settings-overlaid status,
/// watch list, retention scheduling and export/import. UI, CLI and MCP all read through this service.
/// </summary>
public sealed class HistoryService : IHistoryService, IAsyncDisposable
{
    private readonly IHistoryStore? _store;
    private readonly HistoryRecorder? _recorder;
    private readonly HistorySettings _settings;
    private readonly TimeProvider _timeProvider;
    private readonly PerformanceMeters? _meters;
    private readonly CancellationTokenSource _cts = new();
    private readonly Lock _watchGate = new();
    private readonly Task? _maintenanceTask;

    public HistoryService(
        IHistoryStore? store,
        HistoryRecorder? recorder,
        HistorySettings settings,
        TimeProvider? timeProvider = null,
        bool startMaintenance = true,
        PerformanceMeters? meters = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _store = store;
        _recorder = recorder;
        _settings = settings;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _meters = meters;
        _recorder?.UpdateWatched(_settings.WatchedProcesses);
        if (startMaintenance && store is not null)
        {
            _maintenanceTask = MaintenanceLoopAsync();
        }
    }

    public bool IsEnabled => _store is not null && _settings.Enabled;

    public IHistoryStore? Store => _store;

    public HistorySettings Settings => _settings;

    public IReadOnlyList<HistoryWatchEntry> WatchedProcesses
    {
        get
        {
            lock (_watchGate)
            {
                return _settings.WatchedProcesses.ToArray();
            }
        }
    }

    public async ValueTask<HistoryStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        if (_store is null)
        {
            return HistoryStatus.Empty(false) with
            {
                RetentionDays = _settings.RetentionDays,
                MaxSizeBytes = _settings.MaxSizeBytes,
                MinuteAggregation = _settings.MinuteAggregation,
            };
        }

        Result<HistoryStatus> result = await MeasureQueryAsync(_store.GetStatusAsync(cancellationToken)).ConfigureAwait(false);
        if (result.IsSuccess)
        {
            return result.Value with
            {
                Enabled = _settings.Enabled,
                RetentionDays = _settings.RetentionDays,
                MaxSizeBytes = _settings.MaxSizeBytes,
                MinuteAggregation = _settings.MinuteAggregation,
            };
        }

        return HistoryStatus.Empty(_settings.Enabled) with
        {
            RetentionDays = _settings.RetentionDays,
            MaxSizeBytes = _settings.MaxSizeBytes,
            MinuteAggregation = _settings.MinuteAggregation,
            LastError = result.Error?.Message ?? "历史状态不可用",
        };
    }

    public async ValueTask<Result<IReadOnlyList<HistoryFramePoint>>> QueryFramesAsync(HistoryFrameQuery query, CancellationToken cancellationToken = default)
    {
        if (_store is null)
        {
            return Result<IReadOnlyList<HistoryFramePoint>>.Failure(WinTaskErrorCodes.HistoryUnavailable, "本地历史未启用", "history-query");
        }

        if (TryQueryHotFrames(query, out IReadOnlyList<HistoryFramePoint>? hot))
        {
            return Result<IReadOnlyList<HistoryFramePoint>>.Success(hot!);
        }

        return await MeasureQueryAsync(_store.QueryFramesAsync(query, cancellationToken)).ConfigureAwait(false);
    }

    public async ValueTask<Result<IReadOnlyList<HistoryProcessAggregate>>> QueryProcessesAsync(HistoryProcessQuery query, CancellationToken cancellationToken = default)
    {
        if (_store is null)
        {
            return Result<IReadOnlyList<HistoryProcessAggregate>>.Failure(WinTaskErrorCodes.HistoryUnavailable, "本地历史未启用", "history-query");
        }

        if (TryQueryHotProcesses(query, out IReadOnlyList<HistoryProcessAggregate>? hot))
        {
            return Result<IReadOnlyList<HistoryProcessAggregate>>.Success(hot!);
        }

        return await MeasureQueryAsync(_store.QueryProcessesAsync(query, cancellationToken)).ConfigureAwait(false);
    }

    public async ValueTask<Result<IReadOnlyList<HistoryProcessSample>>> QueryProcessSamplesAsync(HistoryProcessSamplesQuery query, CancellationToken cancellationToken = default)
    {
        if (_store is null)
        {
            return Result<IReadOnlyList<HistoryProcessSample>>.Failure(WinTaskErrorCodes.HistoryUnavailable, "本地历史未启用", "history-query");
        }

        if (TryQueryHotSamples(query, out IReadOnlyList<HistoryProcessSample>? hot))
        {
            return Result<IReadOnlyList<HistoryProcessSample>>.Success(hot!);
        }

        return await MeasureQueryAsync(_store.QueryProcessSamplesAsync(query, cancellationToken)).ConfigureAwait(false);
    }

    public async ValueTask<Result<IReadOnlyDictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>>> QueryProcessSamplesBatchAsync(
        HistoryProcessSamplesBatchQuery query,
        CancellationToken cancellationToken = default)
    {
        if (_store is null)
        {
            return Result<IReadOnlyDictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>>.Failure(
                WinTaskErrorCodes.HistoryUnavailable,
                "本地历史未启用",
                "history-query");
        }

        if (TryQueryHotSamplesBatch(query, out IReadOnlyDictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>? hot))
        {
            return Result<IReadOnlyDictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>>.Success(hot!);
        }

        return await MeasureQueryAsync(_store.QueryProcessSamplesBatchAsync(query, cancellationToken)).ConfigureAwait(false);
    }

    public async ValueTask<Result<IReadOnlyList<HistoryProcessLifecycle>>> QueryLifecycleAsync(HistoryLifecycleQuery query, CancellationToken cancellationToken = default)
    {
        if (_store is null)
        {
            return Result<IReadOnlyList<HistoryProcessLifecycle>>.Failure(WinTaskErrorCodes.HistoryUnavailable, "本地历史未启用", "history-query");
        }

        return await MeasureQueryAsync(_store.QueryLifecycleAsync(query, cancellationToken)).ConfigureAwait(false);
    }

    public async ValueTask<Result<IReadOnlyList<HistoryEvent>>> QueryEventsAsync(HistoryEventQuery query, CancellationToken cancellationToken = default)
    {
        if (_store is null)
        {
            return Result<IReadOnlyList<HistoryEvent>>.Failure(WinTaskErrorCodes.HistoryUnavailable, "本地历史未启用", "history-query");
        }

        return await MeasureQueryAsync(_store.QueryEventsAsync(query, cancellationToken)).ConfigureAwait(false);
    }

    /// <summary>Diagnostics: occupied slots in the in-memory hot history ring.</summary>
    public int HotRingSlots => _recorder?.Hot.Count ?? 0;

    /// <summary>Diagnostics: hot-ring slots currently owning an allocated sample array.</summary>
    public int HotRingAllocatedArrays => _recorder?.Hot.AllocatedSampleArrayCount ?? 0;

    /// <summary>Diagnostics: total pooled history sample struct capacity in the hot ring.</summary>
    public long HotRingAllocatedSampleCapacity => _recorder?.Hot.AllocatedSampleCapacity ?? 0;

    /// <summary>Diagnostics: reusable warm-accumulator objects currently pooled.</summary>
    public int WarmAccumulatorPoolCount => _recorder?.AccumulatorPoolCount ?? 0;

    public IReadOnlyList<HistoryFramePoint> QueryHotFrames(long fromUnixMs, long toUnixMs) =>
        _recorder?.Hot.QueryFrames(fromUnixMs, toUnixMs) ?? Array.Empty<HistoryFramePoint>();

    public IReadOnlyList<HistoryProcessAggregate> QueryHotProcesses(long fromUnixMs, long toUnixMs, int limit) =>
        _recorder?.Hot.QueryProcesses(fromUnixMs, toUnixMs, limit) ?? Array.Empty<HistoryProcessAggregate>();

    public ValueTask<Result<bool>> WatchProcessAsync(ProcessKey key, string name, CancellationToken cancellationToken = default)
    {
        if (key.IsEmpty)
        {
            return ValueTask.FromResult(Result<bool>.Failure(WinTaskErrorCodes.InvalidArgument, "无法观察无效进程", "history-watch"));
        }

        lock (_watchGate)
        {
            for (int i = 0; i < _settings.WatchedProcesses.Count; i++)
            {
                if (_settings.WatchedProcesses[i].Key == key)
                {
                    return ValueTask.FromResult(Result<bool>.Success(true));
                }
            }

            if (_settings.WatchedProcesses.Count >= HistorySettings.MaxWatchedProcesses)
            {
                return ValueTask.FromResult(Result<bool>.Failure(WinTaskErrorCodes.InvalidState, "观察列表已满", "history-watch"));
            }

            _settings.WatchedProcesses.Add(new HistoryWatchEntry(key, name ?? string.Empty, _timeProvider.GetUtcNow().ToUnixTimeMilliseconds()));
            _recorder?.UpdateWatched(_settings.WatchedProcesses);
        }

        return ValueTask.FromResult(Result<bool>.Success(true));
    }

    public ValueTask<bool> UnwatchProcessAsync(ProcessKey key, CancellationToken cancellationToken = default)
    {
        lock (_watchGate)
        {
            for (int i = _settings.WatchedProcesses.Count - 1; i >= 0; i--)
            {
                if (_settings.WatchedProcesses[i].Key == key)
                {
                    _settings.WatchedProcesses.RemoveAt(i);
                    _recorder?.UpdateWatched(_settings.WatchedProcesses);
                    return ValueTask.FromResult(true);
                }
            }
        }

        return ValueTask.FromResult(false);
    }

    public async ValueTask<Result<HistoryRetentionResult>> RunRetentionAsync(CancellationToken cancellationToken = default)
    {
        if (_store is null)
        {
            return Result<HistoryRetentionResult>.Failure(WinTaskErrorCodes.HistoryUnavailable, "本地历史未启用", "history-retention");
        }

        var request = new HistoryRetentionRequest(
            _timeProvider.GetUtcNow().ToUnixTimeMilliseconds(),
            _settings.RetentionDays,
            _settings.MaxSizeBytes,
            _settings.MinuteAggregation);
        return await _store.ApplyRetentionAsync(request, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<Result<HistoryDeleteResult>> DeleteAllAsync(CancellationToken cancellationToken = default)
    {
        if (_store is null)
        {
            return Result<HistoryDeleteResult>.Failure(WinTaskErrorCodes.HistoryUnavailable, "本地历史未启用", "history-delete");
        }

        Result<HistoryDeleteResult> deleted = await _store.DeleteAllAsync(cancellationToken).ConfigureAwait(false);
        if (deleted.IsSuccess)
        {
            // Only clear in-memory history after the durable delete committed; a failed delete must
            // keep hot data visible and report the error.
            _recorder?.Hot.Clear();
            _recorder?.ResetAfterDeleteAll();
        }

        return deleted;
    }

    public async ValueTask<Result<int>> DeleteProcessAsync(ProcessKey key, CancellationToken cancellationToken = default)
    {
        if (_store is null)
        {
            return Result<int>.Failure(WinTaskErrorCodes.HistoryUnavailable, "本地历史未启用", "history-delete");
        }

        Result<int> deleted = await _store.DeleteProcessAsync(key, cancellationToken).ConfigureAwait(false);
        if (deleted.IsSuccess)
        {
            _recorder?.Hot.RemoveProcess(key);
        }

        return deleted;
    }

    public async ValueTask<Result<HistoryExportResult>> ExportWtTraceAsync(HistoryExportRequest request, CancellationToken cancellationToken = default)
    {
        if (_store is null)
        {
            return Result<HistoryExportResult>.Failure(WinTaskErrorCodes.HistoryUnavailable, "本地历史未启用", "history-export");
        }

        return await _store.ExportWtTraceAsync(request, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<Result<HistoryImportResult>> ImportWtTraceAsync(HistoryImportRequest request, CancellationToken cancellationToken = default)
    {
        if (_store is null)
        {
            return Result<HistoryImportResult>.Failure(WinTaskErrorCodes.HistoryUnavailable, "本地历史未启用", "history-import");
        }

        return await _store.ImportWtTraceAsync(request, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        if (_maintenanceTask is not null)
        {
            try
            {
                await _maintenanceTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected during shutdown.
            }
        }

        if (_store is not null)
        {
            await _store.FlushAsync().ConfigureAwait(false);
            await _store.DisposeAsync().ConfigureAwait(false);
        }

        _cts.Dispose();
    }

    private async ValueTask<Result<T>> MeasureQueryAsync<T>(ValueTask<Result<T>> pending)
    {
        if (_meters is null)
        {
            return await pending.ConfigureAwait(false);
        }

        long started = Stopwatch.GetTimestamp();
        Result<T> result = await pending.ConfigureAwait(false);
        _meters.SqliteQueryMs.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        return result;
    }

    private long _hotHits;
    private long _hotMisses;

    /// <summary>Allows tests/diagnostics to force the SQLite path without changing query semantics.</summary>
    public bool HotQueryEnabled { get; set; } = true;

    /// <summary>Number of history queries served directly from the in-memory ring.</summary>
    public long HotHitCount => Interlocked.Read(ref _hotHits);

    /// <summary>Number of history queries that fell through to SQLite.</summary>
    public long HotMissCount => Interlocked.Read(ref _hotMisses);

    private bool TryQueryHotFrames(HistoryFrameQuery query, out IReadOnlyList<HistoryFramePoint>? frames)
    {
        frames = null;
        HotHistoryRing? hot = _recorder?.Hot;
        if (!HotQueryEnabled || !CanServeHot(hot, query.FromUnixMs, query.ToUnixMs, requireSamples: false))
        {
            Interlocked.Increment(ref _hotMisses);
            return false;
        }

        Interlocked.Increment(ref _hotHits);
        frames = hot!.QueryFramesBucketed(query.FromUnixMs, query.ToUnixMs, query.MaxPoints, query.IncludeMinuteAggregates);
        return true;
    }

    private bool TryQueryHotProcesses(HistoryProcessQuery query, out IReadOnlyList<HistoryProcessAggregate>? processes)
    {
        processes = null;
        HotHistoryRing? hot = _recorder?.Hot;
        if (!HotQueryEnabled || !CanServeHot(hot, query.FromUnixMs, query.ToUnixMs, requireSamples: true))
        {
            Interlocked.Increment(ref _hotMisses);
            return false;
        }

        Interlocked.Increment(ref _hotHits);
        processes = hot!.QueryProcesses(query.FromUnixMs, query.ToUnixMs, query.Limit, query.FocusKeys);
        return true;
    }

    private bool TryQueryHotSamples(HistoryProcessSamplesQuery query, out IReadOnlyList<HistoryProcessSample>? samples)
    {
        samples = null;
        HotHistoryRing? hot = _recorder?.Hot;
        if (!HotQueryEnabled || !CanServeHot(hot, query.FromUnixMs, query.ToUnixMs, requireSamples: true))
        {
            Interlocked.Increment(ref _hotMisses);
            return false;
        }

        Interlocked.Increment(ref _hotHits);
        samples = hot!.QuerySamples(query.Key, query.FromUnixMs, query.ToUnixMs, query.Limit);
        return true;
    }

    private bool TryQueryHotSamplesBatch(
        HistoryProcessSamplesBatchQuery query,
        out IReadOnlyDictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>? batch)
    {
        batch = null;
        HotHistoryRing? hot = _recorder?.Hot;
        if (!HotQueryEnabled
            || query.ToUnixMs <= query.FromUnixMs
            || !CanServeHot(hot, query.FromUnixMs, query.ToUnixMs, requireSamples: true))
        {
            Interlocked.Increment(ref _hotMisses);
            return false;
        }

        Interlocked.Increment(ref _hotHits);
        var keys = new List<ProcessKey>();
        var seen = new HashSet<ProcessKey>();
        for (int i = 0; i < query.Keys.Count && keys.Count < 64; i++)
        {
            ProcessKey key = query.Keys[i];
            if (key.Pid != 0 && seen.Add(key))
            {
                keys.Add(key);
            }
        }

        var result = new Dictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>(keys.Count);
        int limitPerKey = Math.Clamp(query.LimitPerKey, 1, 10_000);
        for (int i = 0; i < keys.Count; i++)
        {
            IReadOnlyList<HistoryProcessSample> samples = hot!.QuerySamples(keys[i], query.FromUnixMs, query.ToUnixMs, limitPerKey);
            result[keys[i]] = samples.Count == 0 ? Array.Empty<HistoryProcessSample>() : samples;
        }

        batch = result;
        return true;
    }

    private static bool CanServeHot(HotHistoryRing? hot, long fromUnixMs, long toUnixMs, bool requireSamples)
    {
        if (hot is null || toUnixMs <= fromUnixMs)
        {
            return false;
        }

        // Coverage is based on the actual retained time range rather than a fixed 600 s constant:
        // sparse sampling can cover far more wall time in the same 600-frame ring. Hot frames are
        // only recorded from fresh NT-base snapshots; truncated process sets must fall back to SQL.
        long? oldest = hot.OldestTimestampUnixMs;
        long? newest = hot.NewestTimestampUnixMs;
        if (oldest is null || newest is null || fromUnixMs < oldest.Value)
        {
            return false;
        }

        // The query end may extend past newest (e.g. diagnosis now+1000 ms) because the hot ring
        // and the durable store share the same latest recorded sample; only the start boundary
        // determines whether older persistent rows could be missing from memory.
        return newest.Value >= oldest.Value && (!requireSamples || !hot.HasTruncatedSamples);
    }

    private async Task MaintenanceLoopAsync()
    {
        try
        {
            // Yield before the first store pass so constructing HistoryService never runs
            // synchronous retention work on the caller/UI thread.
            await Task.Delay(TimeSpan.FromMilliseconds(1)).ConfigureAwait(false);
            await RunRetentionSafeAsync().ConfigureAwait(false);
            using var timer = new PeriodicTimer(TimeSpan.FromHours(1), _timeProvider);
            while (await timer.WaitForNextTickAsync(_cts.Token).ConfigureAwait(false))
            {
                await RunRetentionSafeAsync().ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Shutdown.
        }
    }

    private async Task RunRetentionSafeAsync()
    {
        try
        {
            await RunRetentionAsync(_cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Retention errors are surfaced through HistoryStatus.LastError by the store.
        }
    }
}
