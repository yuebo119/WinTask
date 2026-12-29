using System;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>Composition object handed to the UI layer; all platform-specific work stays behind Domain ports.</summary>
public sealed class AppRuntime
{
    public required SnapshotStore Snapshots { get; init; }

    public required SamplingCoordinator Sampler { get; init; }

    public required CommandDispatcher Commands { get; init; }

    public required ProcessMetadataService Metadata { get; init; }

    public IProcessIconSource? Icons { get; init; }

    /// <summary>Optional on-demand Bluetooth source shared with SamplingSources and UI activation (BT-04).</summary>
    public IBluetoothSource? BluetoothSource { get; init; }

    public required HardwareService Hardware { get; init; }

    public required ISettingsStore SettingsStore { get; init; }

    public required IProcessActionService Actions { get; init; }

    public required IPrivilegeBroker Privilege { get; init; }

    public required PerformanceMeters Meters { get; init; }

    public ITaskManagerReplacementService? TaskManagerReplacement { get; init; }

    public IAutostartService? Autostart { get; init; }

    public IUpdateCoordinator? Updates { get; init; }

    /// <summary>Composed local cleanup entry point (Storage adapter); null disables manual/automatic cleanup.</summary>
    public Func<CleanupSettings, LocalDataCleanupResult>? LocalDataCleanup { get; init; }

    public IServiceStore? Services { get; init; }

    public IStartupStore? Startup { get; init; }

    public IConnectionStore? Connections { get; init; }

    public IFileOccupancyProbe? FileOccupancy { get; init; }

    public IWindowService? Windows { get; init; }

    public IProcessAdvancedService? ProcessAdvanced { get; init; }

    public IHistoryService? History { get; init; }

    /// <summary>Opens a read-only history copy (imported .wtrace database) for viewing; composed by Desktop.</summary>
    public Func<string, ValueTask<Result<IHistoryService>>>? OpenHistoryCopy { get; init; }

    public IDiagnosisService? Diagnosis { get; init; }

    public IWaitChainProbe? WaitChain { get; init; }

    public ISignatureService? Signatures { get; init; }

    public IRuleService? Rules { get; init; }

    public IStartupImpactService? StartupImpact { get; init; }

    public IProcessDiagnosticsService? ProcessDiagnostics { get; init; }

    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    public uint SelfPid { get; init; }

    public bool IsElevated { get; set; }

    public const string DefaultGitHubUrl = "https://github.com/yuebo119/WinTask";

    public const string DefaultVersion = "0.4.0";

    public string Version { get; init; } = DefaultVersion;

    public string GitHubUrl { get; init; } = DefaultGitHubUrl;

    public CancellationToken StoppingToken { get; set; }
}
