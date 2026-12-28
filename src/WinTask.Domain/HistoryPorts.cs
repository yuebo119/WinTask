using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace WinTask.Domain;

/// <summary>
/// Local history persistence port. Writes are enqueued by the sampling thread and flushed by a
/// single background writer; reads use a read-only connection and never block sampling/UI.
/// </summary>
public enum HistoryEnqueueOutcome
{
    Accepted = 0,
    Evicted = 1,
    Rejected = 2,
    Closed = 3,
}

public readonly record struct HistoryEnqueueResult(HistoryEnqueueOutcome Outcome, int EvictedCount = 0)
{
    public bool Accepted => Outcome is HistoryEnqueueOutcome.Accepted or HistoryEnqueueOutcome.Evicted;
}

public interface IHistoryStore : IAsyncDisposable
{
    /// <summary>Non-blocking enqueue. Returns false when the bounded queue dropped the batch.</summary>
    bool TryEnqueue(HistoryWriteBatch batch);

    /// <summary>Detailed enqueue outcome: accepted, evicted older batches, rejected (read-only/full), or closed.</summary>
    HistoryEnqueueResult TryEnqueueWithResult(HistoryWriteBatch batch) =>
        TryEnqueue(batch)
            ? new HistoryEnqueueResult(HistoryEnqueueOutcome.Accepted)
            : new HistoryEnqueueResult(HistoryEnqueueOutcome.Rejected);

    /// <summary>Waits until all currently queued batches have been written (tests/shutdown/tools).</summary>
    ValueTask<Result<bool>> FlushAsync(CancellationToken cancellationToken = default);

    ValueTask<Result<HistoryStatus>> GetStatusAsync(CancellationToken cancellationToken = default);

    ValueTask<Result<IReadOnlyList<HistoryFramePoint>>> QueryFramesAsync(HistoryFrameQuery query, CancellationToken cancellationToken = default);

    ValueTask<Result<IReadOnlyList<HistoryProcessAggregate>>> QueryProcessesAsync(HistoryProcessQuery query, CancellationToken cancellationToken = default);

    ValueTask<Result<IReadOnlyList<HistoryProcessSample>>> QueryProcessSamplesAsync(HistoryProcessSamplesQuery query, CancellationToken cancellationToken = default);

    async ValueTask<Result<IReadOnlyDictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>>> QueryProcessSamplesBatchAsync(
        HistoryProcessSamplesBatchQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var result = new Dictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>();
        for (int i = 0; i < query.Keys.Count && i < 64; i++)
        {
            ProcessKey key = query.Keys[i];
            if (result.ContainsKey(key))
            {
                continue;
            }

            Result<IReadOnlyList<HistoryProcessSample>> single = await QueryProcessSamplesAsync(
                new HistoryProcessSamplesQuery(key, query.FromUnixMs, query.ToUnixMs, query.LimitPerKey),
                cancellationToken).ConfigureAwait(false);
            if (!single.IsSuccess)
            {
                return Result<IReadOnlyDictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>>.Failure(single.Error!);
            }

            result[key] = single.Value;
        }

        return Result<IReadOnlyDictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>>.Success(result);
    }

    ValueTask<Result<IReadOnlyList<HistoryProcessLifecycle>>> QueryLifecycleAsync(HistoryLifecycleQuery query, CancellationToken cancellationToken = default);

    ValueTask<Result<IReadOnlyList<HistoryEvent>>> QueryEventsAsync(HistoryEventQuery query, CancellationToken cancellationToken = default);

    /// <summary>Writes a batch synchronously through the writer thread (used by tests and imports).</summary>
    ValueTask<Result<bool>> AppendAsync(HistoryWriteBatch batch, CancellationToken cancellationToken = default);

    ValueTask<Result<HistoryRetentionResult>> ApplyRetentionAsync(HistoryRetentionRequest request, CancellationToken cancellationToken = default);

    /// <summary>Aggregates raw frames/samples older than the cutoff into 1-minute rows, then prunes raw rows.</summary>
    ValueTask<Result<(int Frames, int Processes)>> AggregateMinutesAsync(long olderThanUnixMs, long keepUntilUnixMs, CancellationToken cancellationToken = default);

    ValueTask<Result<HistoryDeleteResult>> DeleteAllAsync(CancellationToken cancellationToken = default);

    ValueTask<Result<int>> DeleteProcessAsync(ProcessKey key, CancellationToken cancellationToken = default);

    ValueTask<Result<HistoryExportResult>> ExportWtTraceAsync(HistoryExportRequest request, CancellationToken cancellationToken = default);

    ValueTask<Result<HistoryImportResult>> ImportWtTraceAsync(HistoryImportRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Optional process lifecycle source (ETW Kernel-Process); falls back to snapshot diffing.</summary>
public interface IProcessLifecycleSource : IDisposable
{
    /// <summary>Returns queued start/exit events since the previous call; empty/null when unavailable.</summary>
    IReadOnlyList<ProcessLifecycleEvent>? Drain();

    bool IsAvailable { get; }

    string? UnavailableReason { get; }
}

public sealed record ProcessLifecycleEvent(
    ProcessKey Key,
    string Name,
    uint ParentPid,
    long TimestampUnixMs,
    bool IsStart,
    string? Path = null,
    string? CommandLine = null,
    string? UserName = null);

/// <summary>Read-only view used by UI, CLI and MCP; owned by the engine.</summary>
public interface IHistoryService
{
    bool IsEnabled { get; }

    IHistoryStore? Store { get; }

    ValueTask<HistoryStatus> GetStatusAsync(CancellationToken cancellationToken = default);

    ValueTask<Result<IReadOnlyList<HistoryFramePoint>>> QueryFramesAsync(HistoryFrameQuery query, CancellationToken cancellationToken = default);

    ValueTask<Result<IReadOnlyList<HistoryProcessAggregate>>> QueryProcessesAsync(HistoryProcessQuery query, CancellationToken cancellationToken = default);

    ValueTask<Result<IReadOnlyList<HistoryProcessSample>>> QueryProcessSamplesAsync(HistoryProcessSamplesQuery query, CancellationToken cancellationToken = default);

    async ValueTask<Result<IReadOnlyDictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>>> QueryProcessSamplesBatchAsync(
        HistoryProcessSamplesBatchQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var result = new Dictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>();
        for (int i = 0; i < query.Keys.Count && i < 64; i++)
        {
            ProcessKey key = query.Keys[i];
            if (result.ContainsKey(key))
            {
                continue;
            }

            Result<IReadOnlyList<HistoryProcessSample>> single = await QueryProcessSamplesAsync(
                new HistoryProcessSamplesQuery(key, query.FromUnixMs, query.ToUnixMs, query.LimitPerKey),
                cancellationToken).ConfigureAwait(false);
            if (!single.IsSuccess)
            {
                return Result<IReadOnlyDictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>>.Failure(single.Error!);
            }

            result[key] = single.Value;
        }

        return Result<IReadOnlyDictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>>.Success(result);
    }

    ValueTask<Result<IReadOnlyList<HistoryProcessLifecycle>>> QueryLifecycleAsync(HistoryLifecycleQuery query, CancellationToken cancellationToken = default);

    ValueTask<Result<IReadOnlyList<HistoryEvent>>> QueryEventsAsync(HistoryEventQuery query, CancellationToken cancellationToken = default);

    /// <summary>Queries the last 10 minutes directly from the in-memory hot ring (≤10 ms, no disk).</summary>
    IReadOnlyList<HistoryFramePoint> QueryHotFrames(long fromUnixMs, long toUnixMs);

    IReadOnlyList<HistoryProcessAggregate> QueryHotProcesses(long fromUnixMs, long toUnixMs, int limit);

    IReadOnlyList<HistoryWatchEntry> WatchedProcesses { get; }

    ValueTask<Result<bool>> WatchProcessAsync(ProcessKey key, string name, CancellationToken cancellationToken = default);

    ValueTask<bool> UnwatchProcessAsync(ProcessKey key, CancellationToken cancellationToken = default);

    ValueTask<Result<HistoryRetentionResult>> RunRetentionAsync(CancellationToken cancellationToken = default);

    ValueTask<Result<HistoryDeleteResult>> DeleteAllAsync(CancellationToken cancellationToken = default);

    ValueTask<Result<int>> DeleteProcessAsync(ProcessKey key, CancellationToken cancellationToken = default);

    ValueTask<Result<HistoryExportResult>> ExportWtTraceAsync(HistoryExportRequest request, CancellationToken cancellationToken = default);

    ValueTask<Result<HistoryImportResult>> ImportWtTraceAsync(HistoryImportRequest request, CancellationToken cancellationToken = default);
}
