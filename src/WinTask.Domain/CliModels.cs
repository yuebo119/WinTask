using System.Collections.Generic;

namespace WinTask.Domain;

/// <summary>Stable CLI JSON DTOs (schemaVersion 1). Command lines, user names and paths are excluded.</summary>
public sealed record CliProcessInfo(
    uint Pid,
    long StartTime100ns,
    string Name,
    string Status,
    double? CpuPercent,
    long? MemoryBytes,
    double? DiskBytesPerSecond,
    double? NetworkMbps,
    double? GpuPercent,
    string? Power);

public sealed record CliDiskInfo(
    string Name,
    double? ActivityPercent,
    double? AverageResponseMs,
    double? QueueLength,
    double? ReadBytesPerSecond,
    double? WriteBytesPerSecond);

public sealed record CliNetworkInfo(
    string Name,
    bool IsUp,
    double? SendBytesPerSecond,
    double? ReceiveBytesPerSecond,
    long LinkSpeedBitsPerSecond);

public sealed record CliGpuInfo(
    string Name,
    double? UtilizationPercent,
    string? BusiestEngine,
    long DedicatedMemoryBytes,
    double? DedicatedMemoryUsedBytes);

public sealed record CliPerformanceInfo(
    double? CpuPercent,
    double? KernelPercent,
    double? UserPercent,
    int LogicalProcessorCount,
    double? MemoryUsedPercent,
    long? MemoryTotalBytes,
    long? MemoryAvailableBytes,
    IReadOnlyList<CliDiskInfo> Disks,
    IReadOnlyList<CliNetworkInfo> Networks,
    IReadOnlyList<CliGpuInfo> Gpus,
    double? BatteryPercent,
    double? NpuPercent);

public sealed record CliServiceInfo(
    string Name,
    string? DisplayName,
    string Status,
    string StartType,
    bool IsProtected);

public sealed record CliStartupInfo(
    string Id,
    string Name,
    string? Publisher,
    bool IsEnabled,
    string Location,
    string? Impact);

public sealed record CliHistoryStatusInfo(
    bool Enabled,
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
    string? LastError);

public sealed record CliHistoryProcessInfo(
    uint Pid,
    long StartTime100ns,
    string Name,
    double? AverageCpuPercent,
    double? PeakCpuPercent,
    long? AverageMemoryBytes,
    long? PeakMemoryBytes,
    double? NetworkBytes,
    int SampleCount);

public sealed record CliHistoryResult(
    CliHistoryStatusInfo Status,
    long FromUnixMs,
    long ToUnixMs,
    IReadOnlyList<HistoryFramePoint> Frames,
    IReadOnlyList<CliHistoryProcessInfo> TopProcesses,
    IReadOnlyList<HistoryEvent> Events);

public sealed record CliDiagnosisEvidenceInfo(
    string Label,
    string Value,
    uint? Pid,
    string? ProcessName);

public sealed record CliDiagnosisInfo(
    string RuleId,
    string RuleVersion,
    string Title,
    string Summary,
    string Severity,
    double Confidence,
    string Status,
    string? Explanation,
    IReadOnlyList<CliDiagnosisEvidenceInfo> Evidence);

public sealed record CliDiagnosisResult(
    bool IsPartial,
    double ElapsedMs,
    long TimestampUnixMs,
    IReadOnlyList<CliDiagnosisInfo> Diagnoses);

public sealed record CliErrorInfo(string Code, string Message, string? Stage = null);

public sealed record CliExportResult(
    bool Success,
    string? OutputPath,
    long BytesWritten,
    int Rows,
    bool Redacted,
    string? Sha256,
    string? Error = null);

/// <summary>MCP read-only DTOs with a strict field whitelist (no command line/user/connection addresses).</summary>
public sealed record McpProcessInfo(
    uint Pid,
    long StartTime100ns,
    string Name,
    double? CpuPercent,
    long? MemoryBytes,
    double? DiskBytesPerSecond,
    double? NetworkMbps,
    double? GpuPercent);

public sealed record McpPerformanceInfo(
    double? CpuPercent,
    double? MemoryUsedPercent,
    long? MemoryAvailableBytes,
    long? MemoryTotalBytes,
    int ProcessCount,
    int ThreadCount);

public sealed record McpHistoryFrameInfo(
    long TimestampUnixMs,
    double? CpuPercent,
    double? MemoryUsedPercent,
    double? DiskActivityPercent,
    double? DiskLatencyMs,
    double? NetworkTotalBytesPerSecond,
    double? GpuPercent,
    int ResolutionMinutes);

public sealed record McpDiagnosisInfo(
    string RuleId,
    string Title,
    string Summary,
    string Severity,
    double Confidence,
    string Status);

public sealed record McpServiceInfo(
    string Name,
    string DisplayName,
    string Status,
    string StartType,
    bool DelayedAutoStart,
    uint? Pid,
    bool IsProtected);

public sealed record McpStartupInfo(
    string Name,
    string? Publisher,
    bool IsEnabled,
    string Location,
    bool RequiresAdmin,
    bool IsInvalid);
