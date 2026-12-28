using System;

namespace WinTask.Engine;

/// <summary>
/// Expected cadence and freshness thresholds of one sampling source (optimization plan §3.1.3).
/// Defaults: StaleAfter = max(2 × expected interval, 2.5 s); UnavailableAfter = max(4 × expected, 10 s).
/// </summary>
public sealed record SourceRefreshPolicy(
    double ExpectedIntervalMs,
    double StaleAfterMs,
    double UnavailableAfterMs)
{
    public static SourceRefreshPolicy ForInterval(
        double intervalMs,
        double? staleAfterMs = null,
        double? unavailableAfterMs = null)
    {
        double expected = intervalMs > 0 ? intervalMs : 1000d;
        return new SourceRefreshPolicy(
            expected,
            staleAfterMs ?? Math.Max(2d * expected, 2500d),
            unavailableAfterMs ?? Math.Max(4d * expected, 10000d));
    }
}

/// <summary>
/// Immutable per-source slot content. The value is only replaced by a newer successful sample;
/// failed attempts keep the last real value with <see cref="LastAttemptSucceeded"/> false.
/// </summary>
internal sealed record SourceSlot
{
    public required string SourceName { get; init; }

    public object? Value { get; init; }

    public bool HasValue { get; init; }

    /// <summary>Monotonic sequence incremented only by successful samples for this source.</summary>
    public long Sequence { get; init; }

    /// <summary>Tick trigger sequence whose attempt produced the current value.</summary>
    public long FreshTickSequence { get; init; }

    /// <summary>Tick trigger sequence of the most recent completed attempt (success or failure).</summary>
    public long LastAttemptTickSequence { get; init; }

    public bool LastAttemptSucceeded { get; init; }

    public double SampledStartedAtMonotonicMs { get; init; }

    public double SampledCompletedAtMonotonicMs { get; init; }

    public long SampledAtUnixMs { get; init; }

    public long CompletedUnixMs { get; init; }

    public string? ErrorCode { get; init; }

    public T? GetValue<T>()
        where T : class => Value as T;
}

internal sealed record SourceCompletion(
    long TickSequence,
    bool Success,
    string? ErrorCode,
    string? ErrorDetail,
    double ElapsedMs,
    double StartLagMs,
    long CompletedUnixMs,
    long CompletedMonotonicMs,
    SourceSlot Slot);

internal interface ISourceWorker : IDisposable
{
    string Name { get; }

    int Index { get; }

    SourceSlot Latest { get; }

    bool IsBusy { get; }

    void Start();

    void Trigger(long tickSequence, double budgetMs, long tickStartMonotonicMs, double cutoffMs = 0d);

    void RequestBaselineReset();

    void RequestStop();

    bool WaitForExit(int milliseconds);

    void Stop();
}
