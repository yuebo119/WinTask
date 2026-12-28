namespace WinTask.Domain;

/// <summary>
/// Metric availability semantics from docs/wintask-metrics-spec.md §0.2.
/// A missing value is never reported as zero.
/// </summary>
public enum MetricStatus
{
    Unavailable = 0,
    Valid = 1,
    Estimated = 2,
    Partial = 3,
    Stale = 4,
}

/// <summary>Where a metric reading came from. UI tooltips and diagnostics expose this verbatim.</summary>
public enum MetricSource
{
    Unknown = 0,
    NtSnapshot = 1,
    Pdh = 2,
    Etw = 3,
    D3dkmt = 4,
    Win32 = 5,
    Cpuid = 6,
    Smbios = 7,
    Registry = 8,
    Derived = 9,
    Simulated = 10,
}

/// <summary>A metric reading that keeps value, availability, source and sample time together.</summary>
public readonly record struct MetricValue<T>(
    T Value,
    MetricStatus Status,
    MetricSource Source = MetricSource.Unknown,
    long TimestampUnixMs = 0)
    where T : struct
{
    public bool HasValue => Status != MetricStatus.Unavailable;

    public static MetricValue<T> Valid(T value, MetricSource source = MetricSource.Unknown, long timestampUnixMs = 0) =>
        new(value, MetricStatus.Valid, source, timestampUnixMs);

    public static MetricValue<T> Estimated(T value, MetricSource source = MetricSource.Unknown, long timestampUnixMs = 0) =>
        new(value, MetricStatus.Estimated, source, timestampUnixMs);

    public static MetricValue<T> Partial(T value, MetricSource source = MetricSource.Unknown, long timestampUnixMs = 0) =>
        new(value, MetricStatus.Partial, source, timestampUnixMs);

    public static MetricValue<T> Stale(T value, MetricSource source = MetricSource.Unknown, long timestampUnixMs = 0) =>
        new(value, MetricStatus.Stale, source, timestampUnixMs);

    public static MetricValue<T> Unavailable(MetricSource source = MetricSource.Unknown, long timestampUnixMs = 0) =>
        new(default, MetricStatus.Unavailable, source, timestampUnixMs);

    public MetricValue<T> WithStatus(MetricStatus status) => this with { Status = status };

    public MetricValue<T> AsStale() =>
        Status == MetricStatus.Unavailable ? this : this with { Status = MetricStatus.Stale };
}

/// <summary>Availability of one data source (ETW, PDH, NT snapshot, hardware IOCTL, ...).</summary>
public enum SourceState
{
    Healthy = 0,
    Degraded = 1,
    Unavailable = 2,
}

/// <summary>Immutable health snapshot for a named data source.</summary>
public sealed record SourceHealth(
    string SourceName,
    SourceState State,
    long LastSuccessUnixMs = 0,
    string? LastError = null,
    int ConsecutiveFailures = 0,
    long NextRetryUnixMs = 0)
{
    public static SourceHealth Healthy(string sourceName, long lastSuccessUnixMs = 0) =>
        new(sourceName, SourceState.Healthy, lastSuccessUnixMs);

    public static SourceHealth Unavailable(string sourceName, string? error = null) =>
        new(sourceName, SourceState.Unavailable, LastError: error);
}

/// <summary>Well-known structured error codes shared across layers.</summary>
public static class WinTaskErrorCodes
{
    public const string ProcessGone = "E_PROCESS_GONE";
    public const string IdentityMismatch = "E_IDENTITY_MISMATCH";
    public const string ProtectedProcess = "E_PROTECTED_PROCESS";
    public const string FrozenProcess = "E_FROZEN_PROCESS";
    public const string AccessDenied = "E_ACCESS_DENIED";
    public const string NeedsElevation = "E_NEEDS_ELEVATION";
    public const string InvalidArgument = "E_INVALID_ARGUMENT";
    public const string InvalidState = "E_INVALID_STATE";
    public const string Timeout = "E_TIMEOUT";
    public const string NotSupported = "E_NOT_SUPPORTED";
    public const string Unavailable = "E_UNAVAILABLE";
    public const string ConfirmationRequired = "E_CONFIRMATION_REQUIRED";
    public const string Cancelled = "E_CANCELLED";
    public const string SourceFailed = "E_SOURCE_FAILED";
    public const string SettingsCorrupt = "E_SETTINGS_CORRUPT";
    public const string HelperRejected = "E_HELPER_REJECTED";
    public const string HistoryCorrupt = "E_HISTORY_CORRUPT";
    public const string HistoryDiskFull = "E_HISTORY_DISK_FULL";
    public const string HistoryUnavailable = "E_HISTORY_UNAVAILABLE";
    public const string HistoryIncompatible = "E_HISTORY_INCOMPATIBLE";
    public const string FileExists = "E_FILE_EXISTS";
    public const string PermissionDenied = "E_PERMISSION_DENIED";
    public const string NotAvailable = "E_NOT_AVAILABLE";
    public const string WaitChainTimeout = "E_WCT_TIMEOUT";
    public const string WaitChainAccessDenied = "E_WCT_ACCESS_DENIED";
    public const string McpRejected = "E_MCP_REJECTED";
    public const string ReadOnly = "E_READ_ONLY";
    public const string Busy = "E_BUSY";
}
