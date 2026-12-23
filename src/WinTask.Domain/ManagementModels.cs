using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace WinTask.Domain;

public enum ServiceState
{
    Unknown = 0,
    Stopped = 1,
    StartPending = 2,
    StopPending = 3,
    Running = 4,
    ContinuePending = 5,
    PausePending = 6,
    Paused = 7,
}

public enum ServiceStartType
{
    Unknown = 0,
    Boot = 1,
    System = 2,
    Automatic = 3,
    Manual = 4,
    Disabled = 5,
}

public enum ServiceStartTypeOption
{
    Automatic = 0,
    AutomaticDelayed = 1,
    Manual = 2,
    Disabled = 3,
}

/// <summary>One Windows service row as shown on the Services page (docs/wintask-ui-ux-spec.md §5.2).</summary>
public sealed record ServiceInfo(
    string Name,
    string DisplayName,
    string? Description,
    ServiceState Status,
    ServiceStartType StartType,
    bool DelayedAutoStart,
    uint? Pid,
    string? Account,
    string? ImagePath,
    string? Group,
    IReadOnlyList<string> Dependencies,
    IReadOnlyList<string> Dependents,
    bool CanPauseContinue,
    bool IsProtected)
{
    public bool IsRunning => Status == ServiceState.Running;

    public bool IsStopped => Status == ServiceState.Stopped;

    public bool IsPaused => Status == ServiceState.Paused;
}

public enum StartupLocationKind
{
    RegistryCurrentUser = 0,
    RegistryLocalMachine = 1,
    StartupFolderUser = 2,
    StartupFolderCommon = 3,
    AppPackage = 4,
    ScheduledTask = 5,
}

/// <summary>One startup entry from Run keys, Startup folders, packaged apps or scheduled tasks.</summary>
public sealed record StartupItem(
    string Id,
    string Name,
    string? Publisher,
    string? Signature,
    bool IsEnabled,
    StartupLocationKind Location,
    string Command,
    string? TargetPath,
    bool RequiresAdmin,
    bool IsInvalid,
    string? LocationDetail = null,
    string? RegistryHive = null,
    string? RegistryPath = null,
    string? ValueName = null,
    int RegistryView = 64,
    string? FilePath = null,
    string? TaskPath = null,
    string? PackageFamilyName = null,
    string? PackageTaskId = null)
{
    public bool IsEnabledState => IsEnabled;
}

public enum ConnectionProtocol
{
    Tcp = 0,
    Udp = 1,
}

public enum ConnectionAddressFamily
{
    IPv4 = 0,
    IPv6 = 1,
}

public enum ConnectionState
{
    Unknown = 0,
    Listen = 1,
    Established = 2,
    TimeWait = 3,
    CloseWait = 4,
    SynSent = 5,
    SynReceived = 6,
    FinWait1 = 7,
    FinWait2 = 8,
    LastAck = 9,
    Closing = 10,
    Closed = 11,
    DeleteTcb = 12,
    Bound = 13,
}

/// <summary>One TCP/UDP endpoint attributed to a PID.</summary>
public sealed record ConnectionInfo(
    string Id,
    ConnectionProtocol Protocol,
    ConnectionAddressFamily Family,
    string LocalAddress,
    int LocalPort,
    string RemoteAddress,
    int RemotePort,
    ConnectionState State,
    uint Pid,
    string ProcessName,
    string? ProcessPath = null,
    ProcessKey? OwnerKey = null,
    long? SentBytes = null,
    long? ReceivedBytes = null,
    TimeSpan? Duration = null,
    string? ProcessDisplayName = null,
    string? ProcessApplicationName = null)
{
    public bool CanDisconnect => Protocol == ConnectionProtocol.Tcp
        && Family == ConnectionAddressFamily.IPv4
        && RemotePort != 0
        && State is not (ConnectionState.Listen or ConnectionState.Bound);
}

public enum FileOccupancySource
{
    RestartManager = 0,
    HandleScan = 1,
}

public sealed record FileOccupant(
    uint Pid,
    ProcessKey? Key,
    string Name,
    string? Path,
    string? UserName,
    FileOccupancySource Source,
    bool IsPartial = false);

public sealed record FileOccupancyProgress(
    string Stage,
    int Percent,
    string? Message = null,
    IReadOnlyList<FileOccupant>? PartialOccupants = null);

public sealed record FileOccupancyResult(
    string Path,
    IReadOnlyList<FileOccupant> Occupants,
    bool IsPartial,
    bool TimedOut,
    IReadOnlyList<string> Unqueryable,
    string? Note = null);

public enum WindowActionKind
{
    BringToFront = 0,
    Restore = 1,
    Minimize = 2,
    Maximize = 3,
    Close = 4,
}

/// <summary>Visible top-level window owned by a process; OwnerKey binds it to a specific process lifetime.</summary>
public sealed record WindowInfo(
    nint Handle,
    ProcessKey OwnerKey,
    uint Pid,
    string Title,
    bool IsVisible,
    bool IsMinimized,
    bool IsMaximized,
    bool IsForeground);

public enum IoPriorityLevel
{
    VeryLow = 0,
    Low = 1,
    Normal = 2,
    High = 3,
    Critical = 4,
}

public sealed record ProcessAdvancedOptions(
    ProcessKey Key,
    ulong AffinityMask,
    int LogicalProcessorCount,
    IoPriorityLevel IoPriority,
    int MemoryPriority,
    IReadOnlyList<int> CpuSets,
    IReadOnlyList<int> AvailableCpuSets,
    bool CpuSetsSupported);

/// <summary>SCM service enumeration and mutations. Mutations return NeedsElevation when denied.</summary>
public interface IServiceStore
{
    ValueTask<Result<IReadOnlyList<ServiceInfo>>> QueryAllAsync(CancellationToken cancellationToken = default);

    ValueTask<CommandOutcome> StartAsync(string name, CancellationToken cancellationToken = default);

    ValueTask<CommandOutcome> StopAsync(string name, CancellationToken cancellationToken = default);

    ValueTask<CommandOutcome> RestartAsync(string name, CancellationToken cancellationToken = default);

    ValueTask<CommandOutcome> PauseAsync(string name, CancellationToken cancellationToken = default);

    ValueTask<CommandOutcome> ResumeAsync(string name, CancellationToken cancellationToken = default);

    ValueTask<CommandOutcome> SetStartTypeAsync(string name, ServiceStartTypeOption option, CancellationToken cancellationToken = default);

    ValueTask<CommandOutcome> DeleteAsync(string name, CancellationToken cancellationToken = default);
}

public interface IStartupStore
{
    ValueTask<Result<IReadOnlyList<StartupItem>>> QueryAsync(CancellationToken cancellationToken = default);

    ValueTask<CommandOutcome> SetEnabledAsync(StartupItem item, bool enabled, CancellationToken cancellationToken = default);

    ValueTask<CommandOutcome> DeleteAsync(StartupItem item, CancellationToken cancellationToken = default);

    /// <summary>Last BIOS time in seconds when the platform exposes it; null renders as —.</summary>
    double? LastBiosSeconds { get; }
}

public interface IConnectionStore
{
    ValueTask<Result<IReadOnlyList<ConnectionInfo>>> QueryAsync(CancellationToken cancellationToken = default);

    ValueTask<CommandOutcome> DisconnectAsync(ConnectionInfo connection, CancellationToken cancellationToken = default);
}

public interface IFileOccupancyProbe
{
    ValueTask<Result<FileOccupancyResult>> QueryAsync(
        string path,
        bool includeChildren,
        bool allowHandleScan,
        IProgress<FileOccupancyProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

public interface IWindowService
{
    ValueTask<Result<IReadOnlyList<WindowInfo>>> QueryForProcessAsync(ProcessKey key, CancellationToken cancellationToken = default);

    ValueTask<Result<WindowInfo?>> PickWindowAsync(CancellationToken cancellationToken = default);

    ValueTask<CommandOutcome> ActAsync(WindowInfo window, WindowActionKind action, CancellationToken cancellationToken = default);
}

public interface IProcessAdvancedService
{
    ValueTask<Result<ProcessAdvancedOptions>> QueryAsync(ProcessKey key, CancellationToken cancellationToken = default);

    ValueTask<CommandOutcome> SetAffinityAsync(ProcessKey key, ulong affinityMask, CancellationToken cancellationToken = default);

    ValueTask<CommandOutcome> SetIoPriorityAsync(ProcessKey key, IoPriorityLevel level, CancellationToken cancellationToken = default);

    ValueTask<CommandOutcome> SetMemoryPriorityAsync(ProcessKey key, int memoryPriority, CancellationToken cancellationToken = default);

    ValueTask<CommandOutcome> SetCpuSetsAsync(ProcessKey key, IReadOnlyList<int> cpuSets, CancellationToken cancellationToken = default);
}

/// <summary>Protection and wording rules shared by Services/Startup/Connections/Windows UI and tests.</summary>
public static class ManagementProtection
{
    private static readonly HashSet<string> s_coreServices = new(StringComparer.OrdinalIgnoreCase)
    {
        "RpcSs", "RpcEptMapper", "DcomLaunch", "Power", "PlugPlay", "EventLog", "Schedule", "ProfSvc", "gpsvc", "LSM",
        "SamSs", "Winmgmt", "MpsSvc", "BFE", "Dhcp", "Dnscache", "Audiosrv", "AudioEndpointBuilder", "CryptSvc", "UserManager",
        "BrokerInfrastructure", "SystemEventsBroker", "StateRepository", "wuauserv", "TrustedInstaller", "WinDefend", "WSearch",
        "Spooler", "LanmanServer", "LanmanWorkstation",
    };

    public static bool IsProtectedService(string name) => s_coreServices.Contains(name);

    public static bool IsProtectedService(ServiceInfo service) => service.IsProtected || s_coreServices.Contains(service.Name);

    public static bool CanPauseService(ServiceInfo service) => service.CanPauseContinue && service.Status == ServiceState.Running;

    public static bool CanResumeService(ServiceInfo service) => service.CanPauseContinue && service.Status == ServiceState.Paused;

    public static bool CanStopService(ServiceInfo service) => service.Status is ServiceState.Running or ServiceState.Paused;

    public static bool CanStartService(ServiceInfo service) => service.Status == ServiceState.Stopped;

    public static bool CanRestartService(ServiceInfo service) => service.Status is ServiceState.Running or ServiceState.Paused;

    public static string StartTypeOptionText(ServiceStartTypeOption option) => option switch
    {
        ServiceStartTypeOption.Automatic => "自动",
        ServiceStartTypeOption.AutomaticDelayed => "自动（延迟启动）",
        ServiceStartTypeOption.Manual => "手动",
        ServiceStartTypeOption.Disabled => "禁用",
        _ => "手动",
    };
}
