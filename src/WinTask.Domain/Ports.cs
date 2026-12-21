using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace WinTask.Domain;

/// <summary>Monotonic clock abstraction retained for simple deterministic tests.</summary>
public interface IClock
{
    long GetTimestamp();
}

/// <summary>Reads raw process counters and system CPU/memory in a single NT snapshot.</summary>
public interface IProcessSnapshotSource
{
    ValueTask<Result<RawProcessBatch>> ReadAsync(CancellationToken cancellationToken = default);
}

/// <summary>Reads per-adapter and per-process GPU utilization/memory plus NPU capability.</summary>
public interface IGpuSource
{
    ValueTask<Result<GpuBatch>> ReadAsync(CancellationToken cancellationToken = default);
}

/// <summary>Reads per-physical-disk activity/latency/throughput.</summary>
public interface IDiskSource
{
    ValueTask<Result<IReadOnlyList<DiskDeviceMetrics>>> ReadAsync(CancellationToken cancellationToken = default);
}

/// <summary>Reads network adapter identity, link speed and throughput.</summary>
public interface INetworkSource
{
    ValueTask<Result<IReadOnlyList<NetworkAdapterMetrics>>> ReadAsync(CancellationToken cancellationToken = default);
}

/// <summary>Reads per-process network rates from ETW (administrator; degrades to unavailable).</summary>
public interface IPerProcessNetworkSource
{
    ValueTask<Result<PerProcessNetworkBatch>> ReadAsync(CancellationToken cancellationToken = default);
}

/// <summary>Reads live battery metrics (AC state, capacity, voltage, discharge power).</summary>
public interface IBatterySource
{
    ValueTask<Result<BatteryMetrics>> ReadAsync(CancellationToken cancellationToken = default);
}

/// <summary>Collects static hardware details on a background thread; results are cacheable.</summary>
public interface IHardwareInfoSource
{
    ValueTask<Result<HardwareOverview>> ReadAsync(bool refresh, CancellationToken cancellationToken = default);
}

/// <summary>Executes a validated process command in the current integrity level (Windows adapter).</summary>
public interface IProcessActionService
{
    ValueTask<CommandOutcome> ExecuteAsync(ProcessCommand command, CancellationToken cancellationToken = default);
}

/// <summary>Runs whitelisted commands through the one-shot UAC helper when elevation is required.</summary>
public interface IPrivilegeBroker
{
    ValueTask<Result<bool>> IsElevatedAsync(CancellationToken cancellationToken = default);

    ValueTask<CommandOutcome> RunElevatedAsync(ElevatedCommandRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Resolves slow metadata (path/command line/user/signature) on demand, never on the sampling hot path.</summary>
public interface IProcessMetadataResolver
{
    ValueTask<Result<ProcessMetadata>> ResolveAsync(ProcessKey key, CancellationToken cancellationToken = default);
}

/// <summary>Decoded process icon bitmap in straight-alpha RGBA order.</summary>
public sealed record ProcessIconData(byte[] Rgba, int Width, int Height, string? ImagePath);

/// <summary>Resolves and caches each executable's shell icon off the sampling/UI hot path.</summary>
public interface IProcessIconSource
{
    ValueTask<Result<ProcessIconData?>> ResolveAsync(ProcessKey key, string processName, string? knownPath = null, CancellationToken cancellationToken = default);
}

/// <summary>Audit sink for process commands. Implementations must redact commands/paths/users.</summary>
public interface ICommandAuditLog
{
    void Record(CommandAuditEntry entry);
}

/// <summary>Settings persistence port implemented by WinTask.Storage.</summary>
public interface ISettingsStore
{
    AppSettings Load();

    ValueTask<Result<AppSettings>> SaveAsync(AppSettings settings, CancellationToken cancellationToken = default);
}

public enum TaskManagerReplacementStatus
{
    Disabled = 0,
    Enabled = 1,
    Conflict = 2,
    Error = 3,
}

/// <summary>Opt-in IFEO task manager replacement status and privileged enable/disable operations.</summary>
public interface ITaskManagerReplacementService
{
    bool IsSafeMode();

    TaskManagerReplacementStatus GetStatus();

    ValueTask<CommandOutcome> EnableAsync(CancellationToken cancellationToken = default);

    ValueTask<CommandOutcome> DisableAsync(CancellationToken cancellationToken = default);
}

/// <summary>HKCU Run login startup toggle.</summary>
public interface IAutostartService
{
    bool IsEnabled();

    ValueTask<Result<bool>> SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default);
}

public sealed record UpdateCheckResult(
    bool Supported,
    bool HasUpdate,
    string? NewVersion = null,
    string? Message = null,
    string? PackagePath = null);

/// <summary>Manual update check (HTTPS + ECDSA manifest + Authenticode). Never called automatically.</summary>
public interface IUpdateCoordinator
{
    ValueTask<UpdateCheckResult> CheckForUpdatesAsync(string currentVersion, CancellationToken cancellationToken = default);
}
