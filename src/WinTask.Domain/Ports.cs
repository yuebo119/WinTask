using System;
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

/// <summary>
/// Read-only access to the latest immutable published process snapshot. Secondary consumers
/// (connections, actions, diagnostics) acquire a lease here instead of sharing the sampler's
/// mutable native source.
/// </summary>
public interface ILatestSnapshotSource
{
    SnapshotLease? AcquireLatest();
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

/// <summary>Validated Work Unit host → application owner PID map for the current snapshot.</summary>
public sealed class WorkUnitOwnershipBatch
{
    public static WorkUnitOwnershipBatch Empty { get; } = new(new Dictionary<uint, uint>());

    public WorkUnitOwnershipBatch(IReadOnlyDictionary<uint, uint> owners)
    {
        ArgumentNullException.ThrowIfNull(owners);
        Owners = owners;
    }

    /// <summary>Only unique, alive-plausible mappings with owner != host and nonzero PIDs are retained.</summary>
    public IReadOnlyDictionary<uint, uint> Owners { get; }
}

/// <summary>Reads PDH Work Unit Host Process ID / App Owner Process ID pairs.</summary>
public interface IWorkUnitOwnershipSource
{
    ValueTask<Result<WorkUnitOwnershipBatch>> ReadAsync(CancellationToken cancellationToken = default);
}

/// <summary>Assignment supplied by a future unified-category extension provider.</summary>
public sealed record ApplicationGroupAssignment(
    ProcessKey Key,
    string GroupKey,
    string? DisplayTitle = null,
    ProcessGroupReason Reason = ProcessGroupReason.None);

/// <summary>
/// Reserved extension seam for future Windows unified-category providers (26H2+). WinTask does not
/// hardcode Defender or guess undocumented mechanisms; providers remain opt-in and untrusted-input bounded.
/// </summary>
public interface IApplicationGroupProvider
{
    ValueTask<Result<IReadOnlyList<ApplicationGroupAssignment>>> ResolveAsync(
        IReadOnlyList<RawProcessSample> processes,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Optional hook for rate-based sources: the coordinator asks the source worker to reset its
/// previous counters/timestamps before the first sample after a timeout, failure, pause/resume or
/// recovery. The first valid sample after a reset reports N/A rates instead of a bad baseline.
/// </summary>
public interface IRateBaselineSource
{
    void ResetBaseline();
}

/// <summary>Reads live battery metrics (AC state, capacity, voltage, discharge power).</summary>
public interface IBatterySource
{
    ValueTask<Result<BatteryMetrics>> ReadAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Optional on-demand Bluetooth source (plan §3.3 / BT-04). ReadAsync always returns immediately
/// with the latest cached metrics or Unavailable; only a visible performance page triggers a
/// single-flight refresh when its TTL expired. Inactive state performs zero platform calls.
/// </summary>
public interface IBluetoothSource : IDisposable
{
    ValueTask<Result<BluetoothMetrics>> ReadAsync(CancellationToken cancellationToken = default);

    void SetActive(bool active);
}

/// <summary>Collects static hardware details on a background thread; results are cacheable.</summary>
public interface IHardwareInfoSource
{
    ValueTask<Result<HardwareOverview>> ReadAsync(bool refresh, CancellationToken cancellationToken = default);

    /// <summary>
    /// Lightweight overview read used before hardware details are opened: skips runtime-only probes
    /// such as the Direct3D feature-level detection. Sources without a cheaper path delegate here.
    /// </summary>
    ValueTask<Result<HardwareOverview>> ReadOverviewAsync(bool refresh, CancellationToken cancellationToken = default) =>
        ReadAsync(refresh, cancellationToken);
}

/// <summary>Executes a validated process command in the current integrity level (Windows adapter).</summary>
public interface IProcessActionService
{
    ValueTask<CommandOutcome> ExecuteAsync(ProcessCommand command, CancellationToken cancellationToken = default);
}

/// <summary>Reads the real Win32 priority class of a process identity without modifying it.</summary>
public interface IProcessPriorityReader
{
    ValueTask<Result<ProcessPriorityLevel>> GetPriorityAsync(ProcessKey target, string? targetName = null, CancellationToken cancellationToken = default);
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

    /// <summary>Overload that supplies the snapshot process name for access-denied fallbacks.</summary>
    ValueTask<Result<ProcessMetadata>> ResolveAsync(ProcessKey key, string? processName, CancellationToken cancellationToken = default) =>
        ResolveAsync(key, cancellationToken);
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

    /// <summary>Waits for queued writes to finish; stores that complete writes before returning may use the default.</summary>
    Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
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

public sealed record UpdateRelease(
    string Version,
    string TagName,
    string ReleaseUrl,
    string DownloadUrl,
    string Sha256,
    long SizeBytes,
    string Notes);

public enum UpdateCheckState
{
    Unsupported,
    UpToDate,
    UpdateAvailable,
    Failed,
}

public sealed record UpdateCheckResult(
    UpdateCheckState State,
    string Message,
    string? NewVersion = null,
    UpdateRelease? Release = null)
{
    public bool Supported => State != UpdateCheckState.Unsupported;

    public bool HasUpdate => State == UpdateCheckState.UpdateAvailable;
}

public sealed record PreparedUpdate(
    string Version,
    string PackagePath,
    string Sha256,
    bool IsSigned,
    string ReleaseUrl);

/// <summary>Manual GitHub Releases update check, download and updater launch. Never called automatically.</summary>
public interface IUpdateCoordinator
{
    ValueTask<UpdateCheckResult> CheckForUpdatesAsync(string currentVersion, CancellationToken cancellationToken = default);

    ValueTask<Result<PreparedUpdate>> DownloadUpdateAsync(UpdateRelease release, IProgress<int>? progress = null, CancellationToken cancellationToken = default);

    ValueTask<Result<bool>> LaunchUpdaterAsync(PreparedUpdate update, CancellationToken cancellationToken = default);
}
