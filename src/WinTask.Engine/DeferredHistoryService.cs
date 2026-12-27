using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>
/// Placeholder history service used while the SQLite store opens in the background after startup.
/// Requests made before initialization complete return structured unavailable results instead of
/// blocking the UI thread; once initialized every call delegates to the real service.
/// </summary>
public sealed class DeferredHistoryService : IHistoryService
{
    private volatile IHistoryService? _inner;

    public bool IsReady => _inner is not null;

    public IHistoryService? Inner => _inner;

    public void SetInner(IHistoryService service) => _inner = service;

    public IHistoryStore? Store => _inner?.Store;

    public bool IsEnabled => _inner is { IsEnabled: true };

    public IReadOnlyList<HistoryWatchEntry> WatchedProcesses =>
        _inner?.WatchedProcesses ?? Array.Empty<HistoryWatchEntry>();

    public ValueTask<HistoryStatus> GetStatusAsync(CancellationToken cancellationToken = default) =>
        _inner is { } inner
            ? inner.GetStatusAsync(cancellationToken)
            : ValueTask.FromResult(HistoryStatus.Empty(false) with { LastError = "历史服务正在初始化" });

    public ValueTask<Result<IReadOnlyList<HistoryFramePoint>>> QueryFramesAsync(HistoryFrameQuery query, CancellationToken cancellationToken = default) =>
        _inner is { } inner
            ? inner.QueryFramesAsync(query, cancellationToken)
            : Unavailable<IReadOnlyList<HistoryFramePoint>>();

    public ValueTask<Result<IReadOnlyList<HistoryProcessAggregate>>> QueryProcessesAsync(HistoryProcessQuery query, CancellationToken cancellationToken = default) =>
        _inner is { } inner
            ? inner.QueryProcessesAsync(query, cancellationToken)
            : Unavailable<IReadOnlyList<HistoryProcessAggregate>>();

    public ValueTask<Result<IReadOnlyList<HistoryProcessSample>>> QueryProcessSamplesAsync(HistoryProcessSamplesQuery query, CancellationToken cancellationToken = default) =>
        _inner is { } inner
            ? inner.QueryProcessSamplesAsync(query, cancellationToken)
            : Unavailable<IReadOnlyList<HistoryProcessSample>>();

    public ValueTask<Result<IReadOnlyList<HistoryProcessLifecycle>>> QueryLifecycleAsync(HistoryLifecycleQuery query, CancellationToken cancellationToken = default) =>
        _inner is { } inner
            ? inner.QueryLifecycleAsync(query, cancellationToken)
            : Unavailable<IReadOnlyList<HistoryProcessLifecycle>>();

    public ValueTask<Result<IReadOnlyList<HistoryEvent>>> QueryEventsAsync(HistoryEventQuery query, CancellationToken cancellationToken = default) =>
        _inner is { } inner
            ? inner.QueryEventsAsync(query, cancellationToken)
            : Unavailable<IReadOnlyList<HistoryEvent>>();

    public IReadOnlyList<HistoryFramePoint> QueryHotFrames(long fromUnixMs, long toUnixMs) =>
        _inner?.QueryHotFrames(fromUnixMs, toUnixMs) ?? Array.Empty<HistoryFramePoint>();

    public IReadOnlyList<HistoryProcessAggregate> QueryHotProcesses(long fromUnixMs, long toUnixMs, int limit) =>
        _inner?.QueryHotProcesses(fromUnixMs, toUnixMs, limit) ?? Array.Empty<HistoryProcessAggregate>();

    public ValueTask<Result<bool>> WatchProcessAsync(ProcessKey key, string name, CancellationToken cancellationToken = default) =>
        _inner is { } inner
            ? inner.WatchProcessAsync(key, name, cancellationToken)
            : Unavailable<bool>();

    public ValueTask<bool> UnwatchProcessAsync(ProcessKey key, CancellationToken cancellationToken = default) =>
        _inner is { } inner ? inner.UnwatchProcessAsync(key, cancellationToken) : ValueTask.FromResult(false);

    public ValueTask<Result<HistoryRetentionResult>> RunRetentionAsync(CancellationToken cancellationToken = default) =>
        _inner is { } inner
            ? inner.RunRetentionAsync(cancellationToken)
            : Unavailable<HistoryRetentionResult>();

    public ValueTask<Result<HistoryDeleteResult>> DeleteAllAsync(CancellationToken cancellationToken = default) =>
        _inner is { } inner
            ? inner.DeleteAllAsync(cancellationToken)
            : Unavailable<HistoryDeleteResult>();

    public ValueTask<Result<int>> DeleteProcessAsync(ProcessKey key, CancellationToken cancellationToken = default) =>
        _inner is { } inner
            ? inner.DeleteProcessAsync(key, cancellationToken)
            : Unavailable<int>();

    public ValueTask<Result<HistoryExportResult>> ExportWtTraceAsync(HistoryExportRequest request, CancellationToken cancellationToken = default) =>
        _inner is { } inner
            ? inner.ExportWtTraceAsync(request, cancellationToken)
            : Unavailable<HistoryExportResult>();

    public ValueTask<Result<HistoryImportResult>> ImportWtTraceAsync(HistoryImportRequest request, CancellationToken cancellationToken = default) =>
        _inner is { } inner
            ? inner.ImportWtTraceAsync(request, cancellationToken)
            : Unavailable<HistoryImportResult>();

    private static ValueTask<Result<T>> Unavailable<T>() =>
        ValueTask.FromResult(Result<T>.Failure(WinTaskErrorCodes.HistoryUnavailable, "本地历史正在初始化", "history-deferred"));
}
