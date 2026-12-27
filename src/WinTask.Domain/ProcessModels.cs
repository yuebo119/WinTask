using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace WinTask.Domain;

public enum ProcessColumnKey
{
    Name = 0,
    Status = 1,
    Cpu = 2,
    Memory = 3,
    Disk = 4,
    Network = 5,
    Gpu = 6,
    Power = 7,
    CpuUtility = 8,
    Pid = 9,
    UserName = 10,
    SessionId = 11,
    Priority = 12,
    Threads = 13,
    Handles = 14,
    WorkingSet = 15,
    Commit = 16,
    DiskRead = 17,
    DiskWrite = 18,
    NetworkSend = 19,
    NetworkReceive = 20,
    GpuEngine = 21,
    GpuMemory = 22,
    StartTime = 23,
    CommandLine = 24,
    Publisher = 25,
    Path = 26,
    ParentPid = 27,
    Signature = 28,
}

public enum ResourceDisplayMode
{
    Actual = 0,
    Percent = 1,
}

public enum ProcessPowerLevel
{
    VeryLow = 0,
    Low = 1,
    Medium = 2,
    High = 3,
    VeryHigh = 4,
}

public enum ProcessViewMode
{
    Apps = 0,
    Tree = 1,
    List = 2,
}

/// <summary>How the Apps view groups processes into application entries.</summary>
public enum ProcessGroupingMode
{
    /// <summary>App identity + process tree; system hosts and window-owning child apps are excluded.</summary>
    AppIdentityTree = 0,

    /// <summary>Legacy grouping by executable base name only.</summary>
    ExecutableName = 1,
}

/// <summary>Whether the Apps view keeps the Apps / Background / Windows sections.</summary>
public enum ProcessPartitionMode
{
    Sections = 0,
    Unified = 1,
}

/// <summary>Why a process row belongs to its expanded application group.</summary>
public enum ProcessGroupReason
{
    None = 0,
    MainWindow = 1,
    GroupRoot = 2,
    SameExecutable = 3,
    ChildProcess = 4,
    SameIdentity = 5,
    WorkUnitOwner = 6,
    PackageIdentity = 7,
    AppUserModelId = 8,
}

/// <summary>Highest-priority identity source resolved for a process row.</summary>
public enum ProcessIdentitySource
{
    None = 0,
    WorkUnitOwner = 1,
    PackageIdentity = 2,
    AppUserModelId = 3,
    ExecutablePath = 4,
    ProcessTree = 5,
}

[JsonConverter(typeof(JsonStringEnumConverter<ProcessPriorityLevel>))]
public enum ProcessPriorityLevel
{
    Idle = 0,
    BelowNormal = 1,
    Normal = 2,
    AboveNormal = 3,
    High = 4,
    Realtime = 5,
    Unknown = 6,
}

/// <summary>
/// Maps between Win32 priority class constants (GetPriorityClass / SetPriorityClass) and the
/// UI/rule enum. Raw NT BasePriority values (0, 4, 8, 10...) are scheduling priorities and must
/// never be fed into this mapping.
/// </summary>
public static class ProcessPriority
{
    public const int IdleClass = 0x00000040;
    public const int BelowNormalClass = 0x00004000;
    public const int NormalClass = 0x00000020;
    public const int AboveNormalClass = 0x00008000;
    public const int HighClass = 0x00000080;
    public const int RealtimeClass = 0x00000100;

    public static ProcessPriorityLevel FromNativeClass(int? nativeClass) => nativeClass switch
    {
        IdleClass => ProcessPriorityLevel.Idle,
        BelowNormalClass => ProcessPriorityLevel.BelowNormal,
        NormalClass => ProcessPriorityLevel.Normal,
        AboveNormalClass => ProcessPriorityLevel.AboveNormal,
        HighClass => ProcessPriorityLevel.High,
        RealtimeClass => ProcessPriorityLevel.Realtime,
        _ => ProcessPriorityLevel.Unknown,
    };

    public static bool TryToNativeClass(ProcessPriorityLevel level, out int nativeClass)
    {
        switch (level)
        {
            case ProcessPriorityLevel.Idle:
                nativeClass = IdleClass;
                return true;
            case ProcessPriorityLevel.BelowNormal:
                nativeClass = BelowNormalClass;
                return true;
            case ProcessPriorityLevel.Normal:
                nativeClass = NormalClass;
                return true;
            case ProcessPriorityLevel.AboveNormal:
                nativeClass = AboveNormalClass;
                return true;
            case ProcessPriorityLevel.High:
                nativeClass = HighClass;
                return true;
            case ProcessPriorityLevel.Realtime:
                nativeClass = RealtimeClass;
                return true;
            default:
                nativeClass = 0;
                return false;
        }
    }
}

public readonly record struct ProcessSort(ProcessColumnKey Key, bool Descending)
{
    public static ProcessSort Default => new(ProcessColumnKey.Cpu, Descending: true);
}

/// <summary>Well-known process-level flags decoded from the snapshot and OS queries.</summary>
[Flags]
public enum ProcessFlags
{
    None = 0,
    HasVisibleWindow = 1 << 0,
    Suspended = 1 << 1,
    EfficiencyMode = 1 << 2,
    Protected = 1 << 3,
    Elevated = 1 << 4,
    Frozen = 1 << 5,
    NewProcess = 1 << 6,
    Hung = 1 << 7,
    Is32Bit = 1 << 8,
    Critical = 1 << 9,
}

/// <summary>
/// Immutable row consumed by the process table. Null numeric values mean N/A, never zero.
/// Positional members 1–11 are stable; later optional members carry details for the sheet and actions.
/// </summary>
public sealed record ProcessRow(
    ProcessKey Key,
    string Name,
    string Status,
    double? CpuPercent,
    double? MemoryBytes,
    double? DiskBytesPerSecond,
    double? NetworkMbps,
    double? GpuPercent,
    ProcessPowerLevel? Power,
    string? Path = null,
    string? GroupName = null,
    double? CpuUtilityPercent = null,
    string? GpuEngine = null,
    uint ParentPid = 0,
    int ThreadCount = 0,
    int HandleCount = 0,
    string? UserName = null,
    string? CommandLine = null,
    string? Publisher = null,
    string? Signature = null,
    long? WorkingSetBytes = null,
    long? CommitBytes = null,
    long? ReadBytesPerSecond = null,
    long? WriteBytesPerSecond = null,
    long? NetworkSendBytesPerSecond = null,
    long? NetworkReceiveBytesPerSecond = null,
    long? GpuDedicatedMemoryBytes = null,
    int? PriorityClass = null,
    int SessionId = 0,
    bool IsSuspended = false,
    bool IsEfficiencyMode = false,
    bool IsProtected = false,
    bool HasVisibleWindow = false,
    bool IsElevated = false,
    ProcessFlags Flags = ProcessFlags.None,
    string? UserSid = null,
    long? OtherBytesPerSecond = null,
    double? ReadOperationsPerSecond = null,
    double? WriteOperationsPerSecond = null,
    double? OtherOperationsPerSecond = null,
    string? DisplayName = null,
    string? ApplicationName = null,
    string? PackageGroupKey = null,
    string? PackageLogoPath = null,
    string? GroupKey = null,
    ProcessIdentitySource IdentitySource = ProcessIdentitySource.None,
    uint WorkUnitOwnerPid = 0)
{
    public static IReadOnlyList<ProcessColumnKey> DefaultColumns { get; } =
    [
        ProcessColumnKey.Name,
        ProcessColumnKey.Status,
        ProcessColumnKey.Cpu,
        ProcessColumnKey.Memory,
        ProcessColumnKey.Disk,
        ProcessColumnKey.Network,
        ProcessColumnKey.Gpu,
        ProcessColumnKey.Power,
    ];

    /// <summary>Columns available in the column picker (default columns first, optional after).</summary>
    public static IReadOnlyList<ProcessColumnKey> AllColumns { get; } =
    [
        ProcessColumnKey.Name,
        ProcessColumnKey.Status,
        ProcessColumnKey.Cpu,
        ProcessColumnKey.CpuUtility,
        ProcessColumnKey.Memory,
        ProcessColumnKey.Disk,
        ProcessColumnKey.Network,
        ProcessColumnKey.Gpu,
        ProcessColumnKey.Power,
        ProcessColumnKey.Pid,
        ProcessColumnKey.UserName,
        ProcessColumnKey.SessionId,
        ProcessColumnKey.Priority,
        ProcessColumnKey.Threads,
        ProcessColumnKey.Handles,
        ProcessColumnKey.WorkingSet,
        ProcessColumnKey.Commit,
        ProcessColumnKey.DiskRead,
        ProcessColumnKey.DiskWrite,
        ProcessColumnKey.NetworkSend,
        ProcessColumnKey.NetworkReceive,
        ProcessColumnKey.GpuEngine,
        ProcessColumnKey.GpuMemory,
        ProcessColumnKey.StartTime,
        ProcessColumnKey.CommandLine,
        ProcessColumnKey.Publisher,
        ProcessColumnKey.Path,
        ProcessColumnKey.ParentPid,
        ProcessColumnKey.Signature,
    ];

    public uint Pid => Key.Pid;

    public DateTimeOffset? StartTimeUtc => Key.CreationTimeUtc;

    public bool Is32Bit => Flags.HasFlag(ProcessFlags.Is32Bit);

    public bool IsCritical => Flags.HasFlag(ProcessFlags.Critical);

    public ProcessPriorityLevel Priority => ProcessPriority.FromNativeClass(PriorityClass);
}
