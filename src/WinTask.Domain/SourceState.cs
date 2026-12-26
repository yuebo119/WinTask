namespace WinTask.Domain;

/// <summary>Freshness of one sampling source at the moment a snapshot is published.</summary>
public enum SourceFreshness
{
    Fresh = 0,
    Stale = 1,
    Unavailable = 2,
}

/// <summary>
/// Per-source timing and freshness metadata attached to a snapshot for local diagnostics, status bar
/// detail and probe output. This is a side-car contract: it is never serialized into CLI/MCP JSON,
/// history frames or .wtrace exports, and it does not change any existing snapshot field.
/// </summary>
public sealed record SourceSnapshotState(
    string SourceName,
    SourceFreshness Status,
    long Sequence,
    long SampledStartedAtMonotonicMs,
    long SampledCompletedAtMonotonicMs,
    long SampledAtUnixMs,
    long AgeMs,
    long ExpectedIntervalMs,
    long StaleAfterMs,
    long UnavailableAfterMs,
    string? ErrorCode)
{
    public bool IsFresh => Status == SourceFreshness.Fresh;

    public bool IsUsable => Status != SourceFreshness.Unavailable;
}
