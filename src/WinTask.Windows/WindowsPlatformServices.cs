using System;

namespace WinTask.Windows;

/// <summary>Composition bundle of all Windows adapters (created once in the Desktop composition root).</summary>
public sealed class WindowsPlatformServices : IDisposable
{
    public WindowsPlatformServices(TimeProvider? timeProvider = null)
    {
        TimeProvider = timeProvider ?? TimeProvider.System;
        SnapshotSource = new NativeProcessSnapshotSource(TimeProvider);
        GpuSource = new PdhGpuSource(TimeProvider);
        DiskSource = new DiskMetricsSource(TimeProvider);
        NetworkSource = new NetworkMetricsSource(TimeProvider);
        EtwNetworkSource = new EtwNetworkSource(TimeProvider);
        BatterySource = new BatterySource(TimeProvider);
        HardwareInfoSource = new HardwareInfoSource();
        ActionService = new WindowsProcessActionService(SnapshotSource);
        MetadataResolver = new WindowsProcessMetadataResolver();
        IconSource = new WindowsProcessIconSource();
        PrivilegeBroker = new ElevatedPrivilegeBroker(ActionService, TimeProvider);
    }

    public TimeProvider TimeProvider { get; }

    public NativeProcessSnapshotSource SnapshotSource { get; }

    public PdhGpuSource GpuSource { get; }

    public DiskMetricsSource DiskSource { get; }

    public NetworkMetricsSource NetworkSource { get; }

    public EtwNetworkSource EtwNetworkSource { get; }

    public BatterySource BatterySource { get; }

    public HardwareInfoSource HardwareInfoSource { get; }

    public WindowsProcessActionService ActionService { get; }

    public WindowsProcessMetadataResolver MetadataResolver { get; }

    public WindowsProcessIconSource IconSource { get; }

    public ElevatedPrivilegeBroker PrivilegeBroker { get; }

    public bool IsElevated => WindowsNative.IsProcessElevated();

    public void Dispose()
    {
        GpuSource.Dispose();
        DiskSource.Dispose();
        EtwNetworkSource.Dispose();
    }
}
