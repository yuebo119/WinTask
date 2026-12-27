using System;
using System.Collections.Generic;

namespace WinTask.Domain;

/// <summary>One raw process record read from NtQuerySystemInformation (no rates computed yet).</summary>
public readonly record struct RawProcessSample(
    ProcessKey Key,
    uint ParentPid,
    string Name,
    string? Path,
    long CpuTime100ns,
    int ThreadCount,
    int HandleCount,
    int BasePriority,
    int SessionId,
    long PrivateWorkingSetBytes,
    long WorkingSetBytes,
    long PagefileBytes,
    long ReadTransferBytes,
    long WriteTransferBytes,
    long OtherTransferBytes,
    long ReadOperationCount,
    long WriteOperationCount,
    long OtherOperationCount,
    bool IsProtected,
    bool IsSuspended,
    bool IsEfficiencyMode,
    bool HasVisibleWindow,
    bool IsElevated = false,
    string? UserName = null,
    string? UserSid = null,
    long CycleTime = 0,
    bool IsHung = false,
    bool Is32Bit = false);

/// <summary>
/// Result of one NT snapshot read: raw processes plus system CPU and memory counters. The process
/// array may be a reused buffer larger than the valid prefix; <see cref="Count"/> is authoritative.
/// </summary>
public sealed record RawProcessBatch(
    RawProcessSample[] Processes,
    CpuSystemMetrics Cpu,
    MemorySystemMetrics Memory,
    long TimestampUnixMs,
    long TimestampMonotonicMs)
{
    /// <summary>Valid number of leading entries in <see cref="Processes"/>; -1 means the whole array is valid.</summary>
    public int ProcessCount { get; init; } = -1;

    public int Count => ProcessCount >= 0 ? Math.Min(ProcessCount, Processes.Length) : Processes.Length;
}

/// <summary>Per-process GPU usage resolved from PDH GPU Engine / GPU Process Memory counters.</summary>
public readonly record struct ProcessGpuSample(
    double UtilizationPercent,
    string? BusiestEngine,
    long DedicatedMemoryBytes,
    long SharedMemoryBytes);

/// <summary>System GPU and NPU reading.</summary>
public sealed record GpuBatch(
    IReadOnlyList<GpuAdapterMetrics> Adapters,
    IReadOnlyDictionary<uint, ProcessGpuSample> Processes,
    NpuMetrics Npu,
    bool IsReady = true);

/// <summary>Per-process network rates in Mbps and bytes/second (1000-base network units).</summary>
public readonly record struct NetworkRateSample(
    double SendMbps,
    double ReceiveMbps,
    long SendBytesPerSecond,
    long ReceiveBytesPerSecond);

/// <summary>
/// ETW aggregate per-PID network rates for the current sampling interval. <see cref="IsReady"/> is
/// false on the first sample, after a baseline reset, or when the gap between samples exceeded the
/// usable baseline window: consumers must report N/A rather than fabricating zero.
/// </summary>
public sealed record PerProcessNetworkBatch(
    IReadOnlyDictionary<uint, NetworkRateSample> Processes,
    double UnknownSendMbps,
    double UnknownReceiveMbps,
    bool IsReady = true);

/// <summary>Slow process metadata resolved on demand by the Windows adapter.</summary>
public sealed record ProcessMetadata(
    ProcessKey Key,
    string? Path = null,
    string? CommandLine = null,
    string? UserName = null,
    string? UserSid = null,
    string? Publisher = null,
    string? Signature = null,
    bool? IsElevated = null,
    bool? HasVisibleWindow = null,
    string? FileDescription = null,
    string? ProductName = null,
    string? DisplayName = null,
    string? ApplicationName = null,
    string? PackageFullName = null,
    string? PackageFamilyName = null,
    string? ApplicationUserModelId = null,
    bool PackageIsMultiApp = false,
    string? PackageDisplayName = null,
    string? PackageLogoPath = null,
    bool? IsCritical = null,
    bool PackageManifestKnown = false,
    int? PriorityClass = null);

/// <summary>Request sent to the elevated helper sub-mode; only whitelisted fields are allowed.</summary>
public sealed record ElevatedCommandRequest(
    ProcessCommand Command,
    string ConfirmationNonce,
    string RequestId,
    int ProtocolVersion = 1);

/// <summary>Redacted audit record for a command attempt.</summary>
public sealed record CommandAuditEntry(
    long TimestampUnixMs,
    ProcessCommandKind Kind,
    ProcessKey? Target,
    bool Success,
    string? ErrorCode,
    bool Elevated,
    bool WasConfirmed);
