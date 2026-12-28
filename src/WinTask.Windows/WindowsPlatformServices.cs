using System;
using System.Collections.Generic;
using System.Threading;
using WinTask.Domain;

namespace WinTask.Windows;

/// <summary>Composition bundle of all Windows adapters (created once in the Desktop composition root).</summary>
public sealed class WindowsPlatformServices : IDisposable
{
    /// <param name="timeProvider">Clock used by sampling/probing adapters.</param>
    /// <param name="snapshots">
    /// Read-only latest-snapshot provider shared from the composition root. When supplied, the
    /// action and connection services read immutable published snapshots instead of calling the
    /// sampler's mutable native source; when absent they fall back to an isolated private source.
    /// </param>
    public WindowsPlatformServices(TimeProvider? timeProvider = null, ILatestSnapshotSource? snapshots = null)
    {
        TimeProvider = timeProvider ?? TimeProvider.System;
        var pathResolver = new ProcessImagePathResolver();
        SnapshotSource = new NativeProcessSnapshotSource(TimeProvider, pathResolver);
        GpuSource = new PdhGpuSource(TimeProvider);
        WorkUnitSource = new PdhWorkUnitSource();
        DiskSource = new DiskMetricsSource(TimeProvider);
        NetworkSource = new NetworkMetricsSource(TimeProvider);
        EtwNetworkSource = new EtwNetworkSource(TimeProvider);
        BatterySource = new BatterySource(TimeProvider);
        HardwareInfoSource = new HardwareInfoSource();
        ActionService = new WindowsProcessActionService(SnapshotSource, snapshots);
        MetadataResolver = new WindowsProcessMetadataResolver(pathResolver);
        IconSource = new WindowsProcessIconSource(pathResolver);
        PrivilegeBroker = new ElevatedPrivilegeBroker(ActionService, TimeProvider);
        ServiceStore = new WindowsServiceStore();
        StartupStore = new WindowsStartupStore();
        ConnectionStore = new WindowsConnectionStore(snapshots is null ? SnapshotSource : null, snapshots);
        FileOccupancyProbe = new WindowsFileOccupancyProbe(Environment.ProcessPath);
        WindowService = new WindowsWindowService();
        AdvancedProcessService = new WindowsProcessAdvancedService();
        ProcessLifecycleSource = new EtwProcessLifecycleSource();
        WaitChainProbe = new WindowsWaitChainProbe();
        SignatureService = new WindowsSignatureService();
        ProcessDiagnosticsService = new WindowsProcessDiagnosticsService();
        BluetoothSource = new WindowsBluetoothSource(TimeProvider);
    }

    public TimeProvider TimeProvider { get; }

    public NativeProcessSnapshotSource SnapshotSource { get; }

    public PdhGpuSource GpuSource { get; }

    public PdhWorkUnitSource WorkUnitSource { get; }

    public DiskMetricsSource DiskSource { get; }

    public NetworkMetricsSource NetworkSource { get; }

    public EtwNetworkSource EtwNetworkSource { get; }

    public BatterySource BatterySource { get; }

    public WindowsBluetoothSource BluetoothSource { get; }

    public HardwareInfoSource HardwareInfoSource { get; }

    public WindowsProcessActionService ActionService { get; }

    public WindowsProcessMetadataResolver MetadataResolver { get; }

    public WindowsProcessIconSource IconSource { get; }

    public ElevatedPrivilegeBroker PrivilegeBroker { get; }

    public WindowsServiceStore ServiceStore { get; }

    public WindowsStartupStore StartupStore { get; }

    public WindowsConnectionStore ConnectionStore { get; }

    public WindowsFileOccupancyProbe FileOccupancyProbe { get; }

    public WindowsWindowService WindowService { get; }

    public WindowsProcessAdvancedService AdvancedProcessService { get; }

    public EtwProcessLifecycleSource ProcessLifecycleSource { get; }

    public WindowsWaitChainProbe WaitChainProbe { get; }

    public WindowsSignatureService SignatureService { get; }

    public WindowsProcessDiagnosticsService ProcessDiagnosticsService { get; }

    public bool IsElevated => WindowsNative.IsProcessElevated();

    private readonly Lock _disposeGate = new();
    private bool[]? _disposeDone;
    private IReadOnlyList<string> _disposeErrors = [];

    /// <summary>Optional test-only steps prepended to disposal to exercise slow/failing adapters.</summary>
    internal IReadOnlyList<(string Name, Action Dispose)>? LeadingDisposeSteps { get; init; }

    public IReadOnlyList<string> DisposeErrors
    {
        get
        {
            lock (_disposeGate)
            {
                return _disposeErrors;
            }
        }
    }

    public void Dispose()
    {
        lock (_disposeGate)
        {
            var steps = new List<(string Name, Action Dispose)>();
            if (LeadingDisposeSteps is { Count: > 0 } testSteps)
            {
                steps.AddRange(testSteps);
            }

            // Reverse dependency order: consumers stop before the shared snapshot source is released.
            steps.Add(("bluetooth", BluetoothSource.Dispose));
            steps.Add(("etw-process", ProcessLifecycleSource.Dispose));
            steps.Add(("etw-network", EtwNetworkSource.Dispose));
            steps.Add(("disk", DiskSource.Dispose));
            steps.Add(("workunit", WorkUnitSource.Dispose));
            steps.Add(("gpu", GpuSource.Dispose));
            steps.Add(("snapshot", SnapshotSource.Dispose));
            _disposeDone ??= new bool[steps.Count];
            if (_disposeDone.Length != steps.Count)
            {
                Array.Resize(ref _disposeDone, steps.Count);
            }

            var errors = new List<string>();
            for (int i = 0; i < steps.Count; i++)
            {
                if (_disposeDone[i])
                {
                    continue;
                }

                try
                {
                    steps[i].Dispose();
                    _disposeDone[i] = true;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // Keep releasing the remaining adapters; expose the failure for diagnostics and
                    // allow a later Dispose call to retry only the failed steps.
                    errors.Add(steps[i].Name + ":" + ex.GetType().Name);
                }
            }

            _disposeErrors = errors;
        }
    }
}
