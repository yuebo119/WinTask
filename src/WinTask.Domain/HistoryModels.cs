using System;
using System.Collections.Generic;

namespace WinTask.Domain;

public enum HistoryRangePreset
{
    Hour1 = 0,
    Hour24 = 1,
    Day7 = 2,
    Custom = 3,
}

/// <summary>One system-level history frame. Null values are missing samples and are never interpolated.</summary>
public sealed record HistoryFramePoint(
    long TimestampUnixMs,
    double? CpuPercent,
    double? MemoryUsedPercent,
    long? MemoryAvailableBytes,
    long? MemoryTotalBytes,
    double? DiskActivityPercent,
    double? DiskLatencyMs,
    double? DiskQueue,
    double? NetworkSendBytesPerSecond,
    double? NetworkReceiveBytesPerSecond,
    double? GpuPercent,
    double? BatteryPercent,
    int ResolutionMinutes = 0,
    double? CpuMinPercent = null,
    double? CpuMaxPercent = null,
    double? GpuMaxPercent = null,
    double? IntervalSeconds = null,
    double? MemoryUsedMaxPercent = null,
    int SampleCount = 1,
    int MissingCount = 0,
    long? FirstUnixMs = null,
    long? LastUnixMs = null,
    double? NetworkSendBytes = null,
    double? NetworkReceiveBytes = null)
{
    public double? CpuMin => CpuMinPercent ?? CpuPercent;

    public double? CpuMax => CpuMaxPercent ?? CpuPercent;

    public double? GpuMax => GpuMaxPercent ?? GpuPercent;

    public double? MemoryUsedMax => MemoryUsedMaxPercent ?? MemoryUsedPercent;

    public double? NetworkTotalBytesPerSecond => NetworkSendBytesPerSecond.HasValue || NetworkReceiveBytesPerSecond.HasValue
        ? (NetworkSendBytesPerSecond ?? 0) + (NetworkReceiveBytesPerSecond ?? 0)
        : null;

    /// <summary>Builds a raw system frame from the current snapshot metrics without fabricating missing values.</summary>
    public static HistoryFramePoint FromSystemMetrics(long timestampUnixMs, SystemMetrics system)
    {
        ArgumentNullException.ThrowIfNull(system);
        double? cpu = system.Cpu.TotalPercent.HasValue ? system.Cpu.TotalPercent.Value : null;
        double? memUsed = system.Memory.UsedPercent;
        long? memAvail = system.Memory.AvailableBytes.HasValue ? system.Memory.AvailableBytes.Value : null;
        long? memTotal = system.Memory.TotalBytes.HasValue ? system.Memory.TotalBytes.Value : null;

        double? diskActivity = null;
        double? diskLatency = null;
        double? diskQueue = null;
        for (int i = 0; i < system.Disks.Count; i++)
        {
            DiskDeviceMetrics disk = system.Disks[i];
            if (disk.ActivityPercent.HasValue)
            {
                diskActivity = Math.Max(diskActivity ?? 0, disk.ActivityPercent.Value);
            }

            if (disk.AverageResponseMs.HasValue)
            {
                diskLatency = Math.Max(diskLatency ?? 0, disk.AverageResponseMs.Value);
            }

            if (disk.QueueLength.HasValue)
            {
                diskQueue = (diskQueue ?? 0) + disk.QueueLength.Value;
            }
        }

        // A ready adapter reporting 0 bytes/second is a real zero, not missing data. Only when
        // there are no usable adapters at all is the frame network field N/A (null).
        double? netSend = null;
        double? netRecv = null;
        for (int i = 0; i < system.NetworkAdapters.Count; i++)
        {
            NetworkAdapterMetrics adapter = system.NetworkAdapters[i];
            if (IsAdapterUsable(adapter))
            {
                netSend = (netSend ?? 0) + adapter.SendBytesPerSecond;
                netRecv = (netRecv ?? 0) + adapter.ReceiveBytesPerSecond;
            }
        }

        double? gpu = null;
        for (int i = 0; i < system.Gpus.Count; i++)
        {
            GpuAdapterMetrics adapter = system.Gpus[i];
            if (adapter.UtilizationPercent.HasValue)
            {
                gpu = Math.Max(gpu ?? 0, adapter.UtilizationPercent.Value);
            }
        }

        double? battery = system.Battery.ChargePercent.HasValue ? system.Battery.ChargePercent.Value : null;
        return new HistoryFramePoint(
            timestampUnixMs,
            cpu,
            memUsed,
            memAvail,
            memTotal,
            diskActivity,
            diskLatency,
            diskQueue,
            netSend,
            netRecv,
            gpu,
            battery);
    }

    private static bool IsAdapterUsable(NetworkAdapterMetrics adapter) =>
        adapter.SendMbps.HasValue && adapter.ReceiveMbps.HasValue;
}

/// <summary>
/// One per-process sample captured with a history frame. <see cref="IntervalSeconds"/> is the real
/// time span the rates represent (null for legacy data, where consumers fall back to 5 seconds).
/// </summary>
public readonly record struct HistoryProcessSample(
    long TimestampUnixMs,
    ProcessKey Key,
    string Name,
    double? CpuPercent,
    long? MemoryBytes,
    double? DiskBytesPerSecond,
    double? NetworkMbps,
    double? GpuPercent,
    ProcessPowerLevel? Power,
    double? IntervalSeconds = null)
{
    public long StartTime100ns => Key.CreationTime100ns;

    public uint Pid => Key.Pid;
}

/// <summary>Per-process aggregate over a time range for history Top-process tables and CLI.</summary>
public sealed record HistoryProcessAggregate(
    ProcessKey Key,
    string Name,
    double? AverageCpuPercent,
    double? PeakCpuPercent,
    long? AverageMemoryBytes,
    long? PeakMemoryBytes,
    double? AverageDiskBytesPerSecond,
    double? NetworkBytes,
    double? AverageGpuPercent,
    int SampleCount,
    long FirstUnixMs,
    long LastUnixMs,
    double? EarlyCpuPercent = null,
    double? LateCpuPercent = null)
{
    /// <summary>Change between second and first half of the range; null when there is no data to compare.</summary>
    public double? CpuTrendPercent => EarlyCpuPercent.HasValue && LateCpuPercent.HasValue
        ? LateCpuPercent.Value - EarlyCpuPercent.Value
        : null;

    public uint Pid => Key.Pid;
}

/// <summary>Process start/exit record. Command line/user/path are redacted by default in exports.</summary>
public sealed record HistoryProcessLifecycle(
    ProcessKey Key,
    string Name,
    long StartUnixMs,
    long? EndUnixMs,
    uint ParentPid,
    string? Path = null,
    string? CommandLine = null,
    string? UserName = null,
    bool IsRedacted = true)
{
    public bool IsRunningAt(long timestampUnixMs) =>
        StartUnixMs <= timestampUnixMs && (EndUnixMs is null || EndUnixMs.Value > timestampUnixMs);
}

public enum HistoryEventKind
{
    CpuHigh = 0,
    MemoryPressure = 1,
    DiskSlow = 2,
    GpuHigh = 3,
    NoData = 4,
    AppHang = 5,
    Leak = 6,
    StartupSpike = 7,
}

public enum HistoryEventSeverity
{
    Info = 0,
    Warning = 1,
    Critical = 2,
}

/// <summary>Persisted system event with peak value and top contributor when available.</summary>
public sealed record HistoryEvent(
    long TimestampUnixMs,
    HistoryEventKind Kind,
    HistoryEventSeverity Severity,
    string Title,
    string Detail,
    double? PeakValue = null,
    ProcessKey? TopProcess = null,
    string? TopProcessName = null,
    long Id = 0)
{
    public ProcessKey? TopProcessKey => TopProcess;
}

/// <summary>Runtime status of the local history black box.</summary>
public sealed record HistoryStatus(
    bool Enabled,
    string DatabasePath,
    long SizeBytes,
    long? EarliestUnixMs,
    long? LatestUnixMs,
    int RetentionDays,
    long MaxSizeBytes,
    int FrameCount,
    int SampleCount,
    int EventCount,
    int LifecycleCount,
    long DroppedWrites,
    string? LastError,
    bool PartialData,
    bool MinuteAggregation,
    long FailedWrites = 0,
    long RetriedWrites = 0,
    bool WriteFaulted = false)
{
    public static HistoryStatus Empty(bool enabled = false) =>
        new(enabled, string.Empty, 0, null, null, 7, 2L * 1024 * 1024 * 1024, 0, 0, 0, 0, 0, null, false, true);

    public bool HasData => FrameCount > 0 || SampleCount > 0 || EventCount > 0;
}

/// <summary>Frame query. MaxPoints drives server-side bucketing so the UI never receives unbounded rows.</summary>
public sealed record HistoryFrameQuery(
    long FromUnixMs,
    long ToUnixMs,
    int MaxPoints = 600,
    bool IncludeMinuteAggregates = true);

public sealed record HistoryProcessQuery(
    long FromUnixMs,
    long ToUnixMs,
    int Limit = 20,
    IReadOnlyList<ProcessKey>? FocusKeys = null);

public sealed record HistoryProcessSamplesQuery(
    ProcessKey Key,
    long FromUnixMs,
    long ToUnixMs,
    int Limit = 3600);

/// <summary>Bulk trend query for a bounded set of process identities in one request.</summary>
public sealed record HistoryProcessSamplesBatchQuery(
    IReadOnlyList<ProcessKey> Keys,
    long FromUnixMs,
    long ToUnixMs,
    int LimitPerKey = 120);

public sealed record HistoryLifecycleQuery(
    long FromUnixMs,
    long ToUnixMs,
    int Limit = 1000);

public sealed record HistoryEventQuery(
    long FromUnixMs,
    long ToUnixMs,
    int Limit = 500);

/// <summary>Batch handed to the single history writer. The sampling thread only enqueues it.</summary>
public sealed record HistoryWriteBatch(
    HistoryFramePoint? Frame = null,
    IReadOnlyList<HistoryProcessSample>? ProcessSamples = null,
    IReadOnlyList<HistoryProcessLifecycle>? Lifecycle = null,
    IReadOnlyList<HistoryEvent>? Events = null)
{
    public bool IsEmpty =>
        Frame is null && (ProcessSamples is null || ProcessSamples.Count == 0)
        && (Lifecycle is null || Lifecycle.Count == 0)
        && (Events is null || Events.Count == 0);
}

public sealed record HistoryRetentionRequest(
    long NowUnixMs,
    int RetentionDays,
    long MaxSizeBytes,
    bool AggregateMinutes,
    bool DeleteOldestWholeDays = true);

public sealed record HistoryRetentionResult(
    int DeletedFrames,
    int DeletedSamples,
    int DeletedLifecycle,
    int DeletedEvents,
    int AggregatedFrames,
    int AggregatedProcesses,
    long SizeBytesAfter,
    long? EarliestUnixMsAfter,
    bool SizeTargetMet = true,
    string? CapacityStopReason = null);

public sealed record HistoryDeleteResult(int DeletedFrames, int DeletedSamples, int DeletedEvents, int DeletedLifecycle);

public sealed record HistoryExportRequest(
    string OutputPath,
    long? FromUnixMs,
    long? ToUnixMs,
    bool RedactSensitive = true,
    bool Overwrite = false);

public sealed record HistoryExportResult(
    bool Success,
    string? OutputPath,
    long SizeBytes,
    string? Sha256,
    string? Error);

public sealed record HistoryImportRequest(string PackagePath);

public sealed record HistoryImportResult(
    bool Success,
    string? DatabasePath,
    int FramesImported,
    int SamplesImported,
    int EventsImported,
    string? SchemaVersion,
    string? Error);

public sealed record HistoryWatchEntry(
    ProcessKey Key,
    string Name,
    long AddedUnixMs,
    string? Note = null);

public enum HistoryMetricKind
{
    Cpu = 0,
    Memory = 1,
    Disk = 2,
    Network = 3,
    Gpu = 4,
}
