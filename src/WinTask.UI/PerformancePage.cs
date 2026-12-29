using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using WinTask.Domain;

namespace WinTask.UI;

public enum PerformanceResourceKind
{
    Cpu = 0,
    Memory = 1,
    Disk = 2,
    Network = 3,
    Gpu = 4,
    Battery = 5,
    Npu = 6,
    Bluetooth = 7,
}

public sealed record PerformanceResource(
    string Id,
    PerformanceResourceKind Kind,
    string Icon,
    string Title,
    string Subtitle,
    string ValueText,
    double? Percent,
    double ChartMax,
    IReadOnlyList<double?> SeriesA,
    IReadOnlyList<double?> SeriesB,
    string? SeriesBLabel,
    int Index,
    int SourceIndex,
    string? ModelName = null,
    IReadOnlyList<long?>? Timestamps = null);

/// <summary>Performance page: resource sidebar, overview chart/stats and detail cards.</summary>
public sealed class PerformancePage : Component
{
    private const double SidebarSplitterWidth = ResizeConstraints.SidebarSplitterWidth;
    private const string CpuFrequencyDetailKey = "当前频率 / 基准频率";
    private const string CpuFrequencyTooltipText = "当前时钟（Processor Information _Total 的 Processor Frequency × % Processor Performance ÷ 100，约 700 ms 采样，与 Windows 任务管理器“速度”同源，属估算值，非有效时钟或硬件实际时钟）";
    private const string CpuCoreFrequencyTooltipText = "单逻辑处理器当前时钟（Processor Frequency × % Processor Performance ÷ 100，约 700 ms 采样，属估算值，非有效时钟或硬件实际时钟）";
    private readonly Ref<Element> _perfRef = new();
    private readonly Ref<Element> _sidebarRef = new();
    private readonly Ref<Element> _mainRef = new();
    private readonly SplitterHandle _sidebarSplitter;
    private readonly List<Ref<Element>> _resourceItemRefs = [];
    private readonly List<Rect> _resourceRects = [];
    private int _dragResourceIndex = -1;
    private long _dragResourcePointerId;
    private double _dragResourceStartY;
    private bool _dragResourceActive;
    private int _dragResourceInsertIndex = -1;
    private double _dragResourceLastDelta;
    private double _dragResourceSlotStep;
    private bool _suppressResourceClick;
    private Element? _dragResourceCaptureTarget;
    private ScrollController _coresScrollController = new();
    private int _coreGridTotalRows;
    private int _coreGridFirstRow = -1;
    private int _coreGridLastRow = -1;
    private double _coreGridViewportHeight;
    private int _lastUiResourceIndex = -1;
    private string? _lastResourceId;
    private readonly State<int> _liveRevision = new(0);
    private readonly State<int> _structureRevision = new(0);
    private readonly ResourceCache _resourceCache = new();
    private readonly Dictionary<string, PerformanceResource> _liveResourcesById = new(StringComparer.Ordinal);
    private readonly List<Action> _liveUpdaters = [];
    private Action? _statsCardRefresh;
    private AppModel? _subscribedModel;
    private SnapshotView _liveSnapshot = SnapshotView.Empty;
    private HardwareOverview _liveHardware = HardwareOverview.Empty;
    private bool _liveHardwareLoading;
    private UiState _liveUi = new();
    private List<PerformanceResource> _liveResources = [];
    private PerformanceResource? _liveCurrent;
    private int _liveActiveIndex;
    private int _chartWindow = 60;
    private string _liveStructureKey = string.Empty;
    private bool _hasLiveStructureKey;
    private bool _hasLiveResources;
    private int _resourceBuildCount;

    private const int CoreVirtualColumns = 8;
    private const double CoreVirtualRowHeight = 96d;
    private const double CoreVirtualGap = 8d;
    private const double CoreVirtualRowPitch = CoreVirtualRowHeight + CoreVirtualGap;
    private const int CoreFitLimit = 32;
    private const int CoreVirtualOverscanRows = 1;

    public AppModel? Model { get; set; }

    /// <summary>When true (live window), uptime advances from the snapshot timestamp to paint time.</summary>
    public bool LiveClock { get; set; }

    /// <summary>Number of times the page skeleton was rebuilt from structural state (diagnostics/tests).</summary>
    internal int StructureBuildCount { get; private set; }

    /// <summary>Number of times the live stats card content was rebuilt (signature changes only; diagnostics/tests).</summary>
    internal int StatsCardBuildCount { get; private set; }

    /// <summary>Number of times the logical-processor grid content was rebuilt (diagnostics/tests).</summary>
    internal int CoreGridBuildCount { get; private set; }

    /// <summary>Number of times the NUMA grid content was rebuilt (diagnostics/tests).</summary>
    internal int NumaGridBuildCount { get; private set; }

    /// <summary>Number of times resource cards/series were recomputed (diagnostics/tests).</summary>
    internal int ResourceBuildCount => _resourceBuildCount;

    public PerformancePage()
    {
        _sidebarSplitter = new SplitterHandle
        {
            Vertical = true,
            ExtraClass = "wt-perf-side-splitter",
            AriaLabel = static value => string.Create(CultureInfo.InvariantCulture, $"调整资源列表宽度，当前 {value:0} 像素"),
            Tooltip = "拖动调整资源列表宽度 · 双击复位",
            Min = PerformanceSettings.MinSidebarWidth,
            Max = PerformanceSettings.MaxSidebarWidth,
            Step = ResizeConstraints.SplitterStep,
            LargeStep = ResizeConstraints.SplitterLargeStep,
            Direction = 1,
            GetValue = SidebarCurrentWidth,
            GetAvailableMax = SidebarAvailableMax,
            Preview = PreviewSidebarWidth,
            Commit = CommitSidebarWidth,
            Cancel = CancelSidebarResize,
            Reset = ResetSidebarWidth,
        };
    }

    protected override void OnMount()
    {
        base.OnMount();
        SubscribeModel();
    }

    internal int LiveResourceCount => _liveResources.Count;

    internal int LiveUpdaterCount => _liveUpdaters.Count;

    internal int ResourceCacheEntryCount => _resourceCache.Previous.Count + _resourceCache.SeriesViews.Count + _resourceCache.TimestampViews.Count;

    internal int ResourceItemRefCount => _resourceItemRefs.Count;

    internal bool HasLiveCurrent => _liveCurrent is not null;

    internal bool HasSubscribedModel => _subscribedModel is not null;

    internal int LiveResourcesByIdCount => _liveResourcesById.Count;

    internal bool HasLiveStructureKey => _hasLiveStructureKey;

    protected override void OnUnmount()
    {
        UnsubscribeModel();
        _sidebarSplitter.CancelActiveDrag();
        // Drop any transient element references and live snapshot/resource state so the unmounted
        // page tree and its chart caches can be collected (AOT-M-03).
        _dragResourceCaptureTarget = null;
        _resourceItemRefs.Clear();
        _resourceRects.Clear();
        _liveUpdaters.Clear();
        _statsCardRefresh = null;
        _resourceCache.Previous.Clear();
        _resourceCache.SeriesViews.Clear();
        _resourceCache.TimestampViews.Clear();
        _liveResourcesById.Clear();
        _liveResources = [];
        _liveSnapshot = SnapshotView.Empty;
        _liveUi = new UiState();
        _liveHardware = HardwareOverview.Empty;
        _liveHardwareLoading = false;
        _liveCurrent = null;
        _liveStructureKey = string.Empty;
        _hasLiveStructureKey = false;
        _hasLiveResources = false;
        _liveActiveIndex = 0;
        _lastUiResourceIndex = -1;
        _lastResourceId = null;
        _coresScrollController = new ScrollController();
        _coreGridTotalRows = 0;
        _coreGridFirstRow = -1;
        _coreGridLastRow = -1;
        _coreGridViewportHeight = 0;
        base.OnUnmount();
    }

    private void SubscribeModel()
    {
        if (ReferenceEquals(_subscribedModel, Model))
        {
            return;
        }

        UnsubscribeModel();
        _subscribedModel = Model;
        if (_subscribedModel is not null)
        {
            _subscribedModel.SnapshotUiRefreshed += OnSnapshotUiRefreshed;
        }
    }

    private void UnsubscribeModel()
    {
        if (_subscribedModel is not null)
        {
            _subscribedModel.SnapshotUiRefreshed -= OnSnapshotUiRefreshed;
            _subscribedModel = null;
        }
    }

    private void OnSnapshotUiRefreshed()
    {
        AppModel? model = Model;
        if (model is null)
        {
            return;
        }

        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        string previousKey = _liveStructureKey;
        bool hadKey = _hasLiveStructureKey;
        RefreshLiveData(model, model.Ui.Peek(), model.Hardware.Peek(), model.HardwareLoading.Peek());
        if (hadKey && !string.Equals(previousKey, _liveStructureKey, StringComparison.Ordinal))
        {
            _structureRevision.Value++;
            model.Runtime.Meters.PerformancePageRefreshMs.Add(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            return;
        }

        for (int i = 0; i < _liveUpdaters.Count; i++)
        {
            _liveUpdaters[i]();
        }

        _liveRevision.Value++;
        model.Runtime.Meters.PerformancePageRefreshMs.Add(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    private void RefreshLiveDataIfNeeded(AppModel model, UiState ui, HardwareOverview hardware, bool hardwareLoading)
    {
        SnapshotView snapshot = model.Snapshot.Peek();
        int window = Math.Clamp(model.Settings.Refresh.ChartWindowSeconds, 60, 300);
        if (_hasLiveResources
            && ReferenceEquals(_liveSnapshot, snapshot)
            && ReferenceEquals(_liveUi, ui)
            && ReferenceEquals(_liveHardware, hardware)
            && _liveHardwareLoading == hardwareLoading
            && _chartWindow == window)
        {
            return;
        }

        RefreshLiveData(model, ui, hardware, hardwareLoading, snapshot, window);
    }

    private void RefreshLiveData(AppModel model, UiState ui, HardwareOverview hardware, bool hardwareLoading)
    {
        SnapshotView snapshot = model.Snapshot.Peek();
        int window = Math.Clamp(model.Settings.Refresh.ChartWindowSeconds, 60, 300);
        RefreshLiveData(model, ui, hardware, hardwareLoading, snapshot, window);
    }

    private void RefreshLiveData(
        AppModel model,
        UiState ui,
        HardwareOverview hardware,
        bool hardwareLoading,
        SnapshotView snapshot,
        int window)
    {
        _liveSnapshot = snapshot;
        _liveUi = ui;
        _liveHardware = hardware;
        _liveHardwareLoading = hardwareLoading;
        _chartWindow = window;
        _resourceBuildCount++;
        List<PerformanceResource> resources = BuildResources(model, snapshot, hardware, includeSeries: true, cache: _resourceCache);
        _hasLiveResources = true;
        _liveResources = resources;
        _liveResourcesById.Clear();
        for (int i = 0; i < resources.Count; i++)
        {
            _liveResourcesById[resources[i].Id] = resources[i];
        }

        int requestedIndex = ui.ResourceIndex;
        int index = requestedIndex >= 0 && requestedIndex < resources.Count ? requestedIndex : 0;
        if (resources.Count > 0 && _lastResourceId is not null && _lastUiResourceIndex == requestedIndex)
        {
            bool sameAtRequested = index < resources.Count
                && string.Equals(resources[index].Id, _lastResourceId, StringComparison.Ordinal);
            if (!sameAtRequested)
            {
                int preserved = resources.FindIndex(resource => string.Equals(resource.Id, _lastResourceId, StringComparison.Ordinal));
                index = preserved >= 0 ? preserved : 0;
                if (preserved < 0)
                {
                    // Keep the missing id until the device returns; the caller only sees the fallback index.
                    _lastUiResourceIndex = requestedIndex;
                    _liveActiveIndex = index;
                    _liveCurrent = resources.Count > 0 ? resources[index] : null;
                    _liveStructureKey = BuildLiveStructureKey(resources, index, _liveCurrent);
                    _hasLiveStructureKey = true;
                    return;
                }
            }
        }

        _lastUiResourceIndex = requestedIndex;
        _liveActiveIndex = index;
        _liveCurrent = resources.Count > 0 ? resources[index] : null;
        if (_liveCurrent is not null)
        {
            _lastResourceId = _liveCurrent.Id;
        }

        _liveStructureKey = BuildLiveStructureKey(resources, index, _liveCurrent);
        _hasLiveStructureKey = true;
    }

    private static string BuildLiveStructureKey(List<PerformanceResource> resources, int activeIndex, PerformanceResource? current)
    {
        var builder = new StringBuilder(64);
        for (int i = 0; i < resources.Count; i++)
        {
            if (i > 0)
            {
                builder.Append('|');
            }

            builder.Append(resources[i].Id).Append(':').Append(resources[i].Title).Append(':').Append(resources[i].ModelName);
        }

        builder.Append("#idx=").Append(activeIndex).Append("#cur=").Append(current?.Id ?? string.Empty);
        return builder.ToString();
    }

    protected override Node Build()
    {
        Loc.Use(Model?.Settings.Language.Preference ?? LanguagePreference.SimplifiedChinese);
        Node node = Loc.Apply(BuildCore());
        if (_dragResourceIndex >= 0 && _dragResourcePointerId != 0)
        {
            Root?.RequestAfterLayout(ReapplyResourceDragVisuals);
        }

        if (_coreGridTotalRows > 0)
        {
            Root?.RequestAfterLayout(SyncCoreGridViewport);
        }

        return node;
    }

    private Node BuildCore()
    {
        AppModel? model = Model;
        if (model is null)
        {
            return new Div { Class = "wt-page" };
        }

        StructureBuildCount++;
        SubscribeModel();
        _ = _structureRevision.Value;
        UiState ui = model.Ui.Value;
        HardwareOverview hardware = model.Hardware.Value;
        bool hardwareLoading = model.HardwareLoading.Value;
        RefreshLiveDataIfNeeded(model, ui, hardware, hardwareLoading);
        SnapshotView snapshot = _liveSnapshot;
        List<PerformanceResource> resources = _liveResources;
        PerformanceResource current = _liveCurrent ?? new PerformanceResource("cpu", PerformanceResourceKind.Cpu, "C", "CPU", "—", "—", null, 100, [], [], null, 0, 0);
        _liveUpdaters.Clear();
        if (current.Kind != PerformanceResourceKind.Cpu || ui.PerfDetail || ui.CpuChartMode != CpuChartMode.Logical)
        {
            _coreGridTotalRows = 0;
            _coreGridFirstRow = -1;
            _coreGridLastRow = -1;
        }

        double? sidebarWidth = _sidebarSplitter.DraggingValue ?? ui.PerfSidebarWidth;
        string perfStyle = sidebarWidth is { } sideWidth
            ? string.Create(CultureInfo.InvariantCulture, $"--wt-perf-side-w:{sideWidth:0.#}px;")
            : string.Empty;

        return new Div
        {
            Class = "wt-page wt-page-performance",
            AriaLabel = "性能",
            Children =
            [
                new Div
                {
                    Class = "wt-perf",
                    Ref = _perfRef,
                    Style = perfStyle,
                    Children =
                    [
                        BuildSidebar(model, resources, _liveActiveIndex),
                        _sidebarSplitter.Build(),
                        new Div
                        {
                            Class = "wt-perf-main" + (ui.PerfDetail && current.Kind != PerformanceResourceKind.Bluetooth ? " is-detail" : string.Empty),
                            Ref = _mainRef,
                            Children = BuildMain(model, snapshot, ui, current, hardware, hardwareLoading),
                        },
                    ],
                },
            ],
        };
    }

    public static List<PerformanceResource> BuildResources(AppModel model, SnapshotView snapshot, HardwareOverview? hardware = null, bool includeSeries = true) =>
        BuildResources(model, snapshot, hardware, includeSeries, null);

    private static List<PerformanceResource> BuildResources(
        AppModel model,
        SnapshotView snapshot,
        HardwareOverview? hardware,
        bool includeSeries,
        ResourceCache? cache)
    {
        SystemMetrics system = snapshot.System;
        HardwareOverview hw = hardware ?? model.Hardware.Peek();
        PerformanceHistory history = model.History;
        int window = Math.Clamp(model.Settings.Refresh.ChartWindowSeconds, 60, 300);
        var resources = new List<PerformanceResource>();

        double? cpuPercent = system.Cpu.TotalPercent.HasValue ? system.Cpu.TotalPercent.Value : null;
        string cpuSubtitle = system.Cpu.CurrentFrequencyMhz.HasValue ? MetricFormatter.FormatFrequencyMhz(system.Cpu.CurrentFrequencyMhz.Value) : "—";
        AddResource(resources, cache, new PerformanceResource("cpu", PerformanceResourceKind.Cpu, "C", "CPU", cpuSubtitle, MetricFormatter.FormatPercent(cpuPercent), cpuPercent, 100, includeSeries ? WindowedCached(history.Cpu, window, cache) : [], [], null, 0, 0, null, includeSeries ? WindowedTimestamps(history.Timestamps, window, cache) : null));

        double? memoryPercentNullable = system.Memory.UsedPercent;
        string memorySubtitle = (system.Memory.UsedBytes.HasValue ? MetricFormatter.FormatBytes(system.Memory.UsedBytes.Value) : "—")
            + " / " + (system.Memory.TotalBytes.HasValue ? MetricFormatter.FormatBytes(system.Memory.TotalBytes.Value) : "—");
        AddResource(resources, cache, new PerformanceResource("memory", PerformanceResourceKind.Memory, "M", "内存", memorySubtitle, MetricFormatter.FormatPercent(memoryPercentNullable), memoryPercentNullable, 100, includeSeries ? WindowedCached(history.Memory, window, cache) : [], [], null, 1, 0, null, includeSeries ? WindowedTimestamps(history.Timestamps, window, cache) : null));

        for (int i = 0; i < system.Disks.Count; i++)
        {
            DiskDeviceMetrics disk = system.Disks[i];
            double? activity = disk.ActivityPercent.HasValue ? disk.ActivityPercent.Value : null;
            string diskKind = string.IsNullOrWhiteSpace(disk.MediaType) ? (disk.Model ?? "—") : disk.MediaType!;
            string subtitle = diskKind + " · 响应 " + MetricFormatter.FormatLatencyMs(disk.AverageResponseMs.HasValue ? disk.AverageResponseMs.Value : null);
            AddResource(resources, cache, new PerformanceResource(
                "disk-" + i.ToString(CultureInfo.InvariantCulture),
                PerformanceResourceKind.Disk,
                "D",
                string.IsNullOrEmpty(disk.Name) ? "磁盘 " + i.ToString(CultureInfo.InvariantCulture) : disk.Name,
                subtitle,
                MetricFormatter.FormatPercent(activity),
                activity,
                100,
                includeSeries ? WindowedCached(history.Disk(i), window, cache) : [],
                [],
                null,
                resources.Count,
                i,
                null,
                includeSeries ? WindowedTimestamps(history.Timestamps, window, cache) : null));
        }

        for (int i = 0; i < system.NetworkAdapters.Count; i++)
        {
            NetworkAdapterMetrics adapter = system.NetworkAdapters[i];
            if (!IsNetworkAdapterVisible(adapter))
            {
                continue;
            }

            string key = string.IsNullOrEmpty(adapter.Name) ? i.ToString(CultureInfo.InvariantCulture) : adapter.Name;
            IReadOnlyList<double?> receive = includeSeries ? WindowedCached(history.NetworkReceive(key), window, cache) : [];
            IReadOnlyList<double?> send = includeSeries ? WindowedCached(history.NetworkSend(key), window, cache) : [];
            double total = (adapter.SendMbps.HasValue ? adapter.SendMbps.Value : 0) + (adapter.ReceiveMbps.HasValue ? adapter.ReceiveMbps.Value : 0);
            string? valueText = adapter.SendMbps.HasValue && adapter.ReceiveMbps.HasValue ? MetricFormatter.FormatNetworkRate(total) : MetricFormatter.NotAvailable;
            string subtitle = (adapter.IsVirtual ? "虚拟 · " : string.Empty)
                + "↓ " + MetricFormatter.FormatNetworkRate(adapter.ReceiveMbps.HasValue ? adapter.ReceiveMbps.Value : null)
                + " · ↑ " + MetricFormatter.FormatNetworkRate(adapter.SendMbps.HasValue ? adapter.SendMbps.Value : null);
            double max = 1;
            for (int s = 0; s < receive.Count; s++)
            {
                if (receive[s] is { } rv && rv > max)
                {
                    max = rv;
                }
            }

            for (int s = 0; s < send.Count; s++)
            {
                if (send[s] is { } sv && sv > max)
                {
                    max = sv;
                }
            }

            max = NiceMax(max);
            AddResource(resources, cache, new PerformanceResource(
                "net-" + i.ToString(CultureInfo.InvariantCulture),
                PerformanceResourceKind.Network,
                "N",
                string.IsNullOrEmpty(adapter.Name) ? "网络 " + i.ToString(CultureInfo.InvariantCulture) : adapter.Name,
                subtitle,
                valueText,
                adapter.SendMbps.HasValue ? total : null,
                max,
                receive,
                send,
                "发送",
                resources.Count,
                i,
                null,
                includeSeries ? WindowedTimestamps(history.Timestamps, window, cache) : null));
        }

        for (int i = 0; i < system.Gpus.Count; i++)
        {
            GpuAdapterMetrics gpu = system.Gpus[i];
            if (!IsGpuAccessible(gpu))
            {
                continue;
            }

            double? utilization = gpu.UtilizationPercent.HasValue ? gpu.UtilizationPercent.Value : null;
            string temperature = gpu.TemperatureCelsius.HasValue ? MetricFormatter.FormatTemperature(gpu.TemperatureCelsius.Value) : "—";
            string subtitle = (gpu.IsSoftware ? "软件渲染 · " : string.Empty)
                + "GPU " + i.ToString(CultureInfo.InvariantCulture)
                + " · " + temperature;
            AddResource(resources, cache, new PerformanceResource(
                "gpu-" + i.ToString(CultureInfo.InvariantCulture),
                PerformanceResourceKind.Gpu,
                "G",
                "GPU " + i.ToString(CultureInfo.InvariantCulture),
                subtitle,
                MetricFormatter.FormatPercent(utilization),
                utilization,
                100,
                includeSeries ? WindowedCached(history.Gpu(i), window, cache) : [],
                [],
                null,
                resources.Count,
                i,
                string.IsNullOrWhiteSpace(gpu.Name) ? null : gpu.Name,
                includeSeries ? WindowedTimestamps(history.Timestamps, window, cache) : null));
        }

        BatteryMetrics battery = MergeBattery(system.Battery, hw.Battery);
        if (IsBatteryAccessible(battery))
        {
            double? charge = battery.ChargePercent.HasValue ? battery.ChargePercent.Value : null;
            string subtitle = BatteryStateText(battery);
            AddResource(resources, cache, new PerformanceResource(
                "battery",
                PerformanceResourceKind.Battery,
                "B",
                "电池",
                subtitle,
                MetricFormatter.FormatPercent(charge),
                charge,
                100,
                includeSeries ? WindowedCached(history.BatteryCharge, window, cache) : [],
                [],
                null,
                resources.Count,
                0,
                null,
                includeSeries ? WindowedTimestamps(history.Timestamps, window, cache) : null));
        }

        BluetoothMetrics bluetooth = system.Bluetooth;
        // 蓝牙关闭（Off/Disabled/未知）时不在性能页显示蓝牙资源，只有无线电开启才显示。
        if (bluetooth.IsPresent && bluetooth.RadioState == BluetoothRadioState.On)
        {
            int connectedBluetooth = CountConnectedBluetooth(bluetooth);
            int pairedBluetooth = bluetooth.Devices.Count;
            string BluetoothSubtitle = string.IsNullOrWhiteSpace(bluetooth.AdapterName) ? MetricFormatter.NotAvailable : bluetooth.AdapterName!;
            string BluetoothValue = string.Create(CultureInfo.InvariantCulture, $"{connectedBluetooth} 已连接 / {pairedBluetooth} 已配对");
            AddResource(resources, cache, new PerformanceResource(
                "bluetooth",
                PerformanceResourceKind.Bluetooth,
                "B",
                "蓝牙",
                BluetoothSubtitle,
                BluetoothValue,
                null,
                100,
                [],
                [],
                null,
                resources.Count,
                0));
        }

        if (system.Npu.IsPresent)
        {
            double? util = system.Npu.UtilizationPercent.HasValue ? system.Npu.UtilizationPercent.Value : null;
            AddResource(resources, cache, new PerformanceResource(
                "npu",
                PerformanceResourceKind.Npu,
                "N",
                "NPU",
                system.Npu.EngineName ?? "NPU",
                MetricFormatter.FormatPercent(util),
                util,
                100,
                includeSeries ? new double?[window] : [],
                [],
                null,
                resources.Count,
                0,
                null,
                includeSeries ? WindowedTimestamps(history.Timestamps, window, cache) : null));
        }

        return ApplyResourceOrder(resources, model.Settings.Performance.ResourceOrder);
    }

    private static List<PerformanceResource> ApplyResourceOrder(List<PerformanceResource> resources, IReadOnlyList<string> order)
    {
        if (order.Count == 0)
        {
            return resources;
        }

        var byId = new Dictionary<string, PerformanceResource>(resources.Count, StringComparer.Ordinal);
        for (int i = 0; i < resources.Count; i++)
        {
            byId[resources[i].Id] = resources[i];
        }

        var ordered = new List<PerformanceResource>(resources.Count);
        var used = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < order.Count; i++)
        {
            string id = order[i];
            if (byId.TryGetValue(id, out PerformanceResource? resource) && used.Add(id))
            {
                ordered.Add(resource);
            }
        }

        for (int i = 0; i < resources.Count; i++)
        {
            if (used.Add(resources[i].Id))
            {
                ordered.Add(resources[i]);
            }
        }

        return ordered;
    }

    private static double NiceMax(double value)
    {
        if (value <= 0 || double.IsNaN(value) || double.IsInfinity(value))
        {
            return 1;
        }

        double exponent = Math.Floor(Math.Log10(value));
        double fraction = value / Math.Pow(10, exponent);
        double nice = fraction <= 1 ? 1 : fraction <= 2 ? 2 : fraction <= 2.5 ? 2.5 : fraction <= 5 ? 5 : 10;
        return nice * Math.Pow(10, exponent);
    }

    private static IReadOnlyList<double?> Windowed(IReadOnlyList<double?> series, int seconds) =>
        WindowedCached(series, seconds, null);

    private static IReadOnlyList<long?> WindowedTimestamps(IReadOnlyList<long?> timestamps, int seconds, ResourceCache? cache = null)
    {
        if (timestamps.Count <= seconds)
        {
            return timestamps;
        }

        if (cache is null)
        {
            return new TimestampSliceView(timestamps, timestamps.Count - seconds, seconds);
        }

        if (!cache.TimestampViews.TryGetValue(seconds, out IReadOnlyList<long?>? view))
        {
            view = new TimestampSliceView(timestamps, timestamps.Count - seconds, seconds);
            cache.TimestampViews[seconds] = view;
        }

        return view;
    }

    private sealed class TimestampSliceView : IReadOnlyList<long?>
    {
        private readonly IReadOnlyList<long?> _source;
        private readonly int _start;
        private readonly int _count;

        public TimestampSliceView(IReadOnlyList<long?> source, int start, int count)
        {
            _source = source;
            _start = start;
            _count = count;
        }

        public int Count => _count;

        public long? this[int index]
        {
            get
            {
                if ((uint)index >= (uint)_count)
                {
                    throw new ArgumentOutOfRangeException(nameof(index));
                }

                return _source[_start + index];
            }
        }

        public IEnumerator<long?> GetEnumerator()
        {
            for (int i = 0; i < _count; i++)
            {
                yield return _source[_start + i];
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static IReadOnlyList<double?> WindowedCached(IReadOnlyList<double?> series, int seconds, ResourceCache? cache)
    {
        if (series.Count <= seconds)
        {
            return series;
        }

        if (cache is null)
        {
            return new SeriesSliceView(series, series.Count - seconds, seconds);
        }

        var key = (Source: series, Window: seconds);
        if (!cache.SeriesViews.TryGetValue(key, out IReadOnlyList<double?>? view))
        {
            view = new SeriesSliceView(series, series.Count - seconds, seconds);
            cache.SeriesViews[key] = view;
        }

        return view;
    }

    private static void AddResource(List<PerformanceResource> resources, ResourceCache? cache, PerformanceResource candidate)
    {
        if (cache is not null && cache.Previous.TryGetValue(candidate.Id, out PerformanceResource? previous) && previous == candidate)
        {
            resources.Add(previous);
            return;
        }

        resources.Add(candidate);
        if (cache is not null)
        {
            cache.Previous[candidate.Id] = candidate;
        }
    }

    private sealed class ResourceCache
    {
        public Dictionary<string, PerformanceResource> Previous { get; } = new(StringComparer.Ordinal);

        public Dictionary<(IReadOnlyList<double?> Source, int Window), IReadOnlyList<double?>> SeriesViews { get; } = new();

        public Dictionary<int, IReadOnlyList<long?>> TimestampViews { get; } = new();
    }

    /// <summary>Zero-copy window over a live ring view (avoids copying 300 element arrays per series per build).</summary>
    private sealed class SeriesSliceView : IReadOnlyList<double?>
    {
        private readonly IReadOnlyList<double?> _source;
        private readonly int _start;
        private readonly int _count;

        public SeriesSliceView(IReadOnlyList<double?> source, int start, int count)
        {
            _source = source;
            _start = start;
            _count = count;
        }

        public int Count => _count;

        public double? this[int index]
        {
            get
            {
                if ((uint)index >= (uint)_count)
                {
                    throw new ArgumentOutOfRangeException(nameof(index));
                }

                return _source[_start + index];
            }
        }

        public IEnumerator<double?> GetEnumerator()
        {
            for (int i = 0; i < _count; i++)
            {
                yield return _source[_start + i];
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private string BluetoothStructureSignature()
    {
        BluetoothMetrics bluetooth = _liveSnapshot.System.Bluetooth;
        var builder = new StringBuilder(96);
        builder.Append(Loc.IsEnglish ? "en" : "zh")
            .Append('|').Append(Model?.Settings.Privacy.ShowSensitiveInfo == true ? '1' : '0')
            .Append('|').Append(bluetooth.IsPresent ? '1' : '0')
            .Append('|').Append((int)bluetooth.RadioState)
            .Append('|').Append(bluetooth.AdapterName)
            .Append('|').Append(bluetooth.Address)
            .Append('|').Append(bluetooth.Manufacturer)
            .Append('|').Append(bluetooth.Connectable is { } connectable ? (connectable ? '1' : '-') : '-')
            .Append('|').Append(bluetooth.Discoverable is { } discoverable ? (discoverable ? '1' : '-') : '-');
        for (int i = 0; i < bluetooth.Devices.Count; i++)
        {
            BluetoothDeviceMetrics device = bluetooth.Devices[i];
            builder.Append('|').Append(device.Name)
                .Append('|').Append(device.Address)
                .Append('|').Append((int)device.Category)
                .Append('|').Append(device.IsLowEnergy ? '1' : '0')
                .Append('|').Append(device.IsConnected is { } connected ? (connected ? '1' : '-') : '-')
                .Append('|').Append(device.BatteryPercent.HasValue ? device.BatteryPercent.Value.ToString(CultureInfo.InvariantCulture) : "-");
        }

        return builder.ToString();
    }

    private string CoresStructureSignature(bool expanded, int window, bool dark)
    {
        IReadOnlyList<CpuCoreSample> cores = _liveSnapshot.System.Cpu.Cores;
        int indexHash = 17;
        for (int i = 0; i < cores.Count; i++)
        {
            indexHash = unchecked((indexHash * 31) + cores[i].Index);
        }

        return (expanded ? "e" : "c")
            + "|" + window.ToString(CultureInfo.InvariantCulture)
            + "|" + (dark ? "d" : "l")
            + "|" + (Loc.IsEnglish ? "en" : "zh")
            + "|" + _liveUi.SettingsRevision.ToString(CultureInfo.InvariantCulture)
            + "|" + cores.Count.ToString(CultureInfo.InvariantCulture)
            + "|" + indexHash.ToString(CultureInfo.InvariantCulture)
            + "|" + _coreGridFirstRow.ToString(CultureInfo.InvariantCulture)
            + "|" + _coreGridLastRow.ToString(CultureInfo.InvariantCulture)
            + "|" + _coreGridTotalRows.ToString(CultureInfo.InvariantCulture);
    }

    private string NumaStructureSignature(int window, bool dark)
    {
        IReadOnlyList<CpuNumaNodeSample> nodes = _liveSnapshot.System.Cpu.NumaNodes;
        int indexHash = 17;
        for (int i = 0; i < nodes.Count; i++)
        {
            indexHash = unchecked((indexHash * 31) + nodes[i].NodeIndex);
        }

        return window.ToString(CultureInfo.InvariantCulture)
            + "|" + (dark ? "d" : "l")
            + "|" + (Loc.IsEnglish ? "en" : "zh")
            + "|" + _liveUi.SettingsRevision.ToString(CultureInfo.InvariantCulture)
            + "|" + nodes.Count.ToString(CultureInfo.InvariantCulture)
            + "|" + indexHash.ToString(CultureInfo.InvariantCulture);
    }

    private static Text BoundText(Func<string> provider, string className)
    {
        Text text = Text.Bind(() => Loc.T(provider()));
        text.Class = className;
        return text;
    }

    private sealed class CoreCardView : Component
    {
        private readonly Ref<Element> _cardRef = new();
        private Node? _rootNode;
        private int _builtIndex = -1;
        private int _builtWindow;
        private bool _builtDark;
        private LanguagePreference _builtLanguage = LanguagePreference.SimplifiedChinese;
        private State<int>? _builtRevision;
        private bool _subscribed;

        public AppModel? Model { get; set; }

        public int CoreIndex { get; set; }

        public int WindowSeconds { get; set; }

        public bool Dark { get; set; }

        public LanguagePreference Language { get; set; } = LanguagePreference.SimplifiedChinese;

        public State<int>? LiveRevision { get; set; }

        protected override void OnMount()
        {
            base.OnMount();
            Subscribe();
        }

        protected override void OnUnmount()
        {
            Unsubscribe();
            _rootNode = null;
            base.OnUnmount();
        }

        protected override bool PropsEqual(Component other) =>
            other is CoreCardView card
            && ReferenceEquals(Model, card.Model)
            && CoreIndex == card.CoreIndex
            && WindowSeconds == card.WindowSeconds
            && Dark == card.Dark
            && Language == card.Language
            && ReferenceEquals(LiveRevision, card.LiveRevision);

        protected override void AdoptProps(Component other)
        {
            if (other is not CoreCardView card)
            {
                return;
            }

            Unsubscribe();
            Model = card.Model;
            CoreIndex = card.CoreIndex;
            WindowSeconds = card.WindowSeconds;
            Dark = card.Dark;
            Language = card.Language;
            LiveRevision = card.LiveRevision;
            Subscribe();
        }

        private void Subscribe()
        {
            if (!_subscribed && Model is not null)
            {
                Model.SnapshotUiRefreshed += OnSnapshotRefreshed;
                _subscribed = true;
            }
        }

        private void Unsubscribe()
        {
            if (_subscribed && Model is not null)
            {
                Model.SnapshotUiRefreshed -= OnSnapshotRefreshed;
            }

            _subscribed = false;
        }

        private CpuCoreSample? CurrentCore()
        {
            if (Model is null)
            {
                return null;
            }

            IReadOnlyList<CpuCoreSample> cores = Model.Snapshot.Peek().System.Cpu.Cores;
            for (int i = 0; i < cores.Count; i++)
            {
                if (cores[i].Index == CoreIndex)
                {
                    return cores[i];
                }
            }

            return null;
        }

        private string AriaText()
        {
            CpuCoreSample? core = CurrentCore();
            string index = CoreIndex.ToString(CultureInfo.InvariantCulture);
            string frequency = MetricFormatter.FormatFrequencyMhz(core?.CurrentFrequencyMhz);
            string utilization = MetricFormatter.FormatPercent(core?.UtilizationPercent);
            return string.Create(CultureInfo.InvariantCulture, $"CPU {index}, {frequency}, {utilization}");
        }

        private void OnSnapshotRefreshed()
        {
            if (_cardRef.Current is { } card)
            {
                card.SetAttributeOverride("aria-label", Loc.T(AriaText()));
                card.SetAttributeOverride("title", Loc.T(CpuCoreFrequencyTooltipText));
            }
        }

        protected override Node Build()
        {
            if (Model is null)
            {
                return new Div { Class = "wt-core" };
            }

            if (_rootNode is null || _builtIndex != CoreIndex || _builtWindow != WindowSeconds || _builtDark != Dark || _builtLanguage != Language || !ReferenceEquals(_builtRevision, LiveRevision))
            {
                _builtIndex = CoreIndex;
                _builtWindow = WindowSeconds;
                _builtDark = Dark;
                _builtLanguage = Language;
                _builtRevision = LiveRevision;
                string index = CoreIndex.ToString(CultureInfo.InvariantCulture);
                IReadOnlyList<double?> series = Windowed(Model.History.CpuCore(CoreIndex), WindowSeconds);
                CpuCoreSample? core = CurrentCore();
                var root = new Div
                {
                    Class = "wt-core",
                    Ref = _cardRef,
                    AriaLabel = AriaText(),
                    Children =
                    [
                        new Div
                        {
                            Class = "wt-core-top",
                            Children =
                            [
                                BoundText(() =>
                                {
                                    _ = LiveRevision?.Value;
                                    return MetricFormatter.FormatFrequencyMhz(CurrentCore()?.CurrentFrequencyMhz);
                                }, "wt-core-freq"),
                                BoundText(() =>
                                {
                                    _ = LiveRevision?.Value;
                                    return MetricFormatter.FormatPercent(CurrentCore()?.UtilizationPercent);
                                }, "wt-core-util"),
                            ],
                        },
                        new Div
                        {
                            Class = "wt-core-chart",
                            Children =
                            [
                                new Div { Class = "wt-core-index-layer", Children = [new CoreIndexView { Text = index }] },
                                new CoreChartView
                                {
                                    Series = series,
                                    Dark = Dark,
                                    Width = 160,
                                    Height = 56,
                                    LiveRevision = LiveRevision,
                                },
                            ],
                        },
                    ],
                };
                root.Attributes["title"] = Loc.T(CpuCoreFrequencyTooltipText);
                _rootNode = Loc.Apply(root);
            }

            return _rootNode;
        }
    }

    private sealed class NumaCardView : Component
    {
        private readonly Ref<Element> _cardRef = new();
        private Node? _rootNode;
        private int _builtNode = -1;
        private int _builtWindow;
        private bool _builtDark;
        private LanguagePreference _builtLanguage = LanguagePreference.SimplifiedChinese;
        private State<int>? _builtRevision;
        private bool _subscribed;

        public AppModel? Model { get; set; }

        public int NodeIndex { get; set; }

        public int WindowSeconds { get; set; }

        public bool Dark { get; set; }

        public LanguagePreference Language { get; set; } = LanguagePreference.SimplifiedChinese;

        public State<int>? LiveRevision { get; set; }

        protected override void OnMount()
        {
            base.OnMount();
            Subscribe();
        }

        protected override void OnUnmount()
        {
            Unsubscribe();
            _rootNode = null;
            base.OnUnmount();
        }

        protected override bool PropsEqual(Component other) =>
            other is NumaCardView card
            && ReferenceEquals(Model, card.Model)
            && NodeIndex == card.NodeIndex
            && WindowSeconds == card.WindowSeconds
            && Dark == card.Dark
            && Language == card.Language
            && ReferenceEquals(LiveRevision, card.LiveRevision);

        protected override void AdoptProps(Component other)
        {
            if (other is not NumaCardView card)
            {
                return;
            }

            Unsubscribe();
            Model = card.Model;
            NodeIndex = card.NodeIndex;
            WindowSeconds = card.WindowSeconds;
            Dark = card.Dark;
            Language = card.Language;
            LiveRevision = card.LiveRevision;
            Subscribe();
        }

        private void Subscribe()
        {
            if (!_subscribed && Model is not null)
            {
                Model.SnapshotUiRefreshed += OnSnapshotRefreshed;
                _subscribed = true;
            }
        }

        private void Unsubscribe()
        {
            if (_subscribed && Model is not null)
            {
                Model.SnapshotUiRefreshed -= OnSnapshotRefreshed;
            }

            _subscribed = false;
        }

        private CpuNumaNodeSample? CurrentNode()
        {
            if (Model is null)
            {
                return null;
            }

            IReadOnlyList<CpuNumaNodeSample> nodes = Model.Snapshot.Peek().System.Cpu.NumaNodes;
            for (int i = 0; i < nodes.Count; i++)
            {
                if (nodes[i].NodeIndex == NodeIndex)
                {
                    return nodes[i];
                }
            }

            return null;
        }

        private string AriaText()
        {
            string utilization = MetricFormatter.FormatPercent(CurrentNode()?.UtilizationPercent);
            return "NUMA 节点 " + NodeIndex.ToString(CultureInfo.InvariantCulture) + " " + utilization;
        }

        private void OnSnapshotRefreshed()
        {
            if (_cardRef.Current is { } card)
            {
                card.SetAttributeOverride("aria-label", Loc.T(AriaText()));
            }
        }

        protected override Node Build()
        {
            if (Model is null)
            {
                return new Div { Class = "wt-numa-card" };
            }

            if (_rootNode is null || _builtNode != NodeIndex || _builtWindow != WindowSeconds || _builtDark != Dark || _builtLanguage != Language || !ReferenceEquals(_builtRevision, LiveRevision))
            {
                _builtNode = NodeIndex;
                _builtWindow = WindowSeconds;
                _builtDark = Dark;
                _builtLanguage = Language;
                _builtRevision = LiveRevision;
                string nodeLabel = "NUMA 节点 " + NodeIndex.ToString(CultureInfo.InvariantCulture);
                IReadOnlyList<double?> series = Windowed(Model.History.NumaNode(NodeIndex), WindowSeconds);
                _rootNode = new Div
                {
                    Class = "wt-numa-card",
                    Ref = _cardRef,
                    AriaLabel = AriaText(),
                    Children =
                    [
                        new Div
                        {
                            Class = "wt-numa-head",
                            Children =
                            [
                                new Text(nodeLabel) { Class = "wt-numa-title" },
                                BoundText(() =>
                                {
                                    _ = LiveRevision?.Value;
                                    return MetricFormatter.FormatPercent(CurrentNode()?.UtilizationPercent);
                                }, "wt-numa-val"),
                            ],
                        },
                        new Text("处理器利用率聚合 · " + WindowSeconds.ToString(CultureInfo.InvariantCulture) + " 秒窗口") { Class = "wt-numa-sub" },
                        new Div
                        {
                            Class = "wt-numa-host",
                            Children =
                            [
                                new ChartAreaView
                                {
                                    SeriesA = series,
                                    Timestamps = WindowedTimestamps(Model.History.Timestamps, WindowSeconds),
                                    Max = 100,
                                    ColorA = "#3b82f6",
                                    WindowSeconds = WindowSeconds,
                                    Dark = Dark,
                                    SeriesALabel = "利用率",
                                    FormatA = FormatPercentValue,
                                    Width = 320,
                                    Height = 110,
                                    LiveRevision = LiveRevision,
                                },
                            ],
                        },
                    ],
                };
                Loc.Apply(_rootNode);
            }

            return _rootNode;
        }
    }

    private static double TailMax(IReadOnlyList<double?> series, int window)
    {
        int start = Math.Max(0, series.Count - Math.Max(1, window));
        double max = 1;
        for (int i = start; i < series.Count; i++)
        {
            if (series[i] is { } value && value > max)
            {
                max = value;
            }
        }

        return max;
    }

    private static double DiskIoMax(AppModel model, int index, int window)
    {
        double max = 1;
        IReadOnlyList<double?> read = model.History.DiskRead(index);
        IReadOnlyList<double?> write = model.History.DiskWrite(index);
        int startRead = Math.Max(0, read.Count - Math.Max(1, window));
        for (int i = startRead; i < read.Count; i++)
        {
            if (read[i] is { } value && value > max)
            {
                max = value;
            }
        }

        int startWrite = Math.Max(0, write.Count - Math.Max(1, window));
        for (int i = startWrite; i < write.Count; i++)
        {
            if (write[i] is { } value && value > max)
            {
                max = value;
            }
        }

        return max;
    }

    private static (double? Active, double? Modified, double? Standby, double? Free, double? Total) MemoryComposition(MemorySystemMetrics memory)
    {
        double? total = memory.TotalBytes.HasValue ? memory.TotalBytes.Value : null;
        if (total is null or <= 0)
        {
            return (null, null, null, null, null);
        }

        double? used = memory.UsedBytes.HasValue
            ? Math.Max(0d, memory.UsedBytes.Value)
            : memory.AvailableBytes.HasValue
                ? Math.Max(0d, total.Value - memory.AvailableBytes.Value)
                : null;
        double? modified = memory.ModifiedBytes.HasValue ? Math.Max(0d, memory.ModifiedBytes.Value) : null;
        double? standby = memory.StandbyBytes.HasValue ? Math.Max(0d, memory.StandbyBytes.Value) : null;
        double? free = memory.FreeBytes.HasValue ? Math.Max(0d, memory.FreeBytes.Value) : null;
        double? active = used.HasValue
            ? modified.HasValue ? Math.Max(0d, used.Value - modified.Value) : used.Value
            : null;
        return (active, modified, standby, free, total);
    }

    private static Div BoundLegendItem(string color, string label, Func<string> valueProvider)
    {
        var dot = new Span { Class = "wt-legend-dot" };
        dot.Style = "background:" + color + ";";
        return new Div
        {
            Class = "wt-legend-item",
            Children =
            [
                dot,
                new Span(label),
                BoundText(valueProvider, "wt-legend-value"),
            ],
        };
    }

    private sealed class MemoryExtrasView : Component
    {
        private readonly List<(int Index, Ref<Element> Ref)> _segmentRefs = [];
        private Node? _rootNode;
        private string _structureKey = string.Empty;

        public AppModel? Model { get; set; }

        public LanguagePreference Language { get; set; } = LanguagePreference.SimplifiedChinese;

        public State<int>? LiveRevision { get; set; }

        protected override bool PropsEqual(Component other) =>
            other is MemoryExtrasView view
            && ReferenceEquals(Model, view.Model)
            && Language == view.Language
            && ReferenceEquals(LiveRevision, view.LiveRevision);

        protected override void AdoptProps(Component other)
        {
            if (other is MemoryExtrasView view)
            {
                Model = view.Model;
                Language = view.Language;
                LiveRevision = view.LiveRevision;
            }
        }

        protected override void OnUnmount()
        {
            _rootNode = null;
            _segmentRefs.Clear();
            base.OnUnmount();
        }

        private MemorySystemMetrics CurrentMemory() =>
            Model is null ? MemorySystemMetrics.Unavailable : Model.Snapshot.Peek().System.Memory;

        protected override Node Build()
        {
            if (Model is null)
            {
                return new Div { Class = "wt-extra-block" };
            }

            if (LiveRevision is not null)
            {
                _ = LiveRevision.Value;
            }

            (double? active, double? modified, double? standby, double? free, double? total) = MemoryComposition(CurrentMemory());
            int mask = 0;
            if (active is > 0)
            {
                mask |= 1;
            }

            if (modified is > 0)
            {
                mask |= 2;
            }

            if (standby is > 0)
            {
                mask |= 4;
            }

            if (free is > 0)
            {
                mask |= 8;
            }

            string key = string.Create(
                CultureInfo.InvariantCulture,
                $"{(total is > 0 ? 1 : 0)}|{mask}|{(Language == LanguagePreference.English ? "en" : "zh")}|{Model.Ui.Peek().SettingsRevision}");
            if (_rootNode is null || !string.Equals(key, _structureKey, StringComparison.Ordinal))
            {
                _structureKey = key;
                _segmentRefs.Clear();
                _rootNode = CreateRoot(total, mask);
                Loc.Apply(_rootNode);
            }

            UpdateSegmentWidths(active, modified, standby, free, total);
            return _rootNode;
        }

        private Node CreateRoot(double? total, int mask)
        {
            if (total is null or <= 0)
            {
                return new Div
                {
                    Class = "wt-extra-block",
                    Children = [new Text("内存总量不可用") { Class = "wt-notice-box" }],
                };
            }

            (double? active, double? modified, double? standby, double? free, _) = MemoryComposition(CurrentMemory());
            double[] percents =
            [
                Percent(active, total.Value),
                Percent(modified, total.Value),
                Percent(standby, total.Value),
                Percent(free, total.Value),
            ];
            var bar = new Div { Class = "wt-comp-bar", AriaLabel = "内存组合" };
            AddSegment(bar, 0, mask, percents[0], "wt-mem-used");
            AddSegment(bar, 1, mask, percents[1], "wt-mem-modified");
            AddSegment(bar, 2, mask, percents[2], "wt-mem-standby");
            AddSegment(bar, 3, mask, percents[3], "wt-mem-free");

            var legend = new Div { Class = "wt-comp-legend" };
            legend.Children.Add(BoundCompLegendItem("wt-mem-used", Loc.T("使用中", "memory"), () => MetricFormatter.FormatBytes(MemoryComposition(CurrentMemory()).Active)));
            legend.Children.Add(BoundCompLegendItem("wt-mem-modified", Loc.T("已修改", "memory"), () => MetricFormatter.FormatBytes(MemoryComposition(CurrentMemory()).Modified)));
            legend.Children.Add(BoundCompLegendItem("wt-mem-standby", Loc.T("备用", "memory"), () => MetricFormatter.FormatBytes(MemoryComposition(CurrentMemory()).Standby)));
            legend.Children.Add(BoundCompLegendItem("wt-mem-free", Loc.T("空闲", "memory"), () => MetricFormatter.FormatBytes(MemoryComposition(CurrentMemory()).Free)));
            return new Div
            {
                Class = "wt-extra-block is-fixed",
                Children =
                [
                    new Div
                    {
                        Class = "wt-extra-head",
                        Children =
                        [
                            new Text("内存组合"),
                            BoundText(() => "共 " + MetricFormatter.FormatBytes(MemoryComposition(CurrentMemory()).Total), "wt-muted"),
                        ],
                    },
                    bar,
                    legend,
                ],
            };
        }

        private void AddSegment(Div bar, int index, int mask, double percent, string cls)
        {
            if ((mask & (1 << index)) == 0)
            {
                return;
            }

            var segmentRef = new Ref<Element>();
            _segmentRefs.Add((index, segmentRef));
            bar.Children.Add(new Div
            {
                Class = "wt-mem-seg " + cls,
                Ref = segmentRef,
                Style = "width:" + Math.Clamp(percent, 0, 100).ToString("0.##", CultureInfo.InvariantCulture) + "%;",
            });
        }

        private void UpdateSegmentWidths(double? active, double? modified, double? standby, double? free, double? total)
        {
            if (total is null or <= 0)
            {
                return;
            }

            double[] percents =
            [
                Percent(active, total.Value),
                Percent(modified, total.Value),
                Percent(standby, total.Value),
                Percent(free, total.Value),
            ];
            for (int i = 0; i < _segmentRefs.Count; i++)
            {
                (int index, Ref<Element> segmentRef) = _segmentRefs[i];
                if (segmentRef.Current is { } element)
                {
                    element.SetStyleOverride("width", Math.Clamp(percents[index], 0, 100).ToString("0.##", CultureInfo.InvariantCulture) + "%");
                }
            }
        }

        private static double Percent(double? bytes, double total) =>
            bytes is { } value && total > 0 ? Math.Max(0d, value) / total * 100d : 0d;

        private static Div BoundCompLegendItem(string swatchClass, string label, Func<string> provider) => new()
        {
            Class = "wt-comp-legend-item",
            Children =
            [
                new Span { Class = "wt-legend-dot " + swatchClass },
                new Span(label),
                BoundText(provider, "wt-comp-legend-value"),
            ],
        };
    }

    private sealed class DiskExtrasView : Component
    {
        private Node? _rootNode;
        private int _builtIndex = -1;
        private int _builtWindow;
        private bool _builtDark;
        private LanguagePreference _builtLanguage = LanguagePreference.SimplifiedChinese;
        private State<int>? _builtRevision;

        public AppModel? Model { get; set; }

        public int DiskIndex { get; set; }

        public int WindowSeconds { get; set; }

        public bool Dark { get; set; }

        public LanguagePreference Language { get; set; } = LanguagePreference.SimplifiedChinese;

        public State<int>? LiveRevision { get; set; }

        protected override bool PropsEqual(Component other) =>
            other is DiskExtrasView view
            && ReferenceEquals(Model, view.Model)
            && DiskIndex == view.DiskIndex
            && WindowSeconds == view.WindowSeconds
            && Dark == view.Dark
            && Language == view.Language
            && ReferenceEquals(LiveRevision, view.LiveRevision);

        protected override void AdoptProps(Component other)
        {
            if (other is not DiskExtrasView view)
            {
                return;
            }

            Model = view.Model;
            DiskIndex = view.DiskIndex;
            WindowSeconds = view.WindowSeconds;
            Dark = view.Dark;
            Language = view.Language;
            LiveRevision = view.LiveRevision;
        }

        protected override void OnUnmount()
        {
            _rootNode = null;
            base.OnUnmount();
        }

        private DiskDeviceMetrics? CurrentDisk()
        {
            if (Model is null)
            {
                return null;
            }

            IReadOnlyList<DiskDeviceMetrics> disks = Model.Snapshot.Peek().System.Disks;
            return DiskIndex >= 0 && DiskIndex < disks.Count ? disks[DiskIndex] : null;
        }

        protected override Node Build()
        {
            if (Model is null)
            {
                return new Div { Class = "wt-extra-block" };
            }

            if (_rootNode is null || _builtIndex != DiskIndex || _builtWindow != WindowSeconds || _builtDark != Dark
                || _builtLanguage != Language || !ReferenceEquals(_builtRevision, LiveRevision))
            {
                _builtIndex = DiskIndex;
                _builtWindow = WindowSeconds;
                _builtDark = Dark;
                _builtLanguage = Language;
                _builtRevision = LiveRevision;
                AppModel model = Model;
                IReadOnlyList<double?> read = Windowed(model.History.DiskRead(DiskIndex), WindowSeconds);
                IReadOnlyList<double?> write = Windowed(model.History.DiskWrite(DiskIndex), WindowSeconds);
                var legend = new Div { Class = "wt-legend" };
                legend.Children.Add(BoundLegendItem("#10b981", "读取", () => MetricFormatter.FormatBytesPerSecond(
                    CurrentDisk() is { } disk && disk.ReadBytesPerSecond.HasValue ? disk.ReadBytesPerSecond.Value : (double?)null)));
                legend.Children.Add(BoundLegendItem("#f59e0b", "写入", () => MetricFormatter.FormatBytesPerSecond(
                    CurrentDisk() is { } disk && disk.WriteBytesPerSecond.HasValue ? disk.WriteBytesPerSecond.Value : (double?)null)));
                _rootNode = new Div
                {
                    Class = "wt-extra-block wt-extra-chart",
                    Children =
                    [
                        new Div
                        {
                            Class = "wt-extra-head",
                            Children = [new Text("磁盘传输速率"), legend],
                        },
                        new Div
                        {
                            Class = "wt-subchart-host",
                            Children =
                            [
                                new ChartAreaView
                                {
                                    SeriesA = read,
                                    SeriesB = write,
                                    Timestamps = WindowedTimestamps(model.History.Timestamps, WindowSeconds),
                                    Max = NiceMax(DiskIoMax(model, DiskIndex, WindowSeconds)),
                                    MaxProvider = () => NiceMax(DiskIoMax(model, DiskIndex, WindowSeconds)),
                                    ColorA = "#10b981",
                                    ColorB = "#f59e0b",
                                    WindowSeconds = WindowSeconds,
                                    Dark = Dark,
                                    SeriesALabel = "读取",
                                    SeriesBLabel = "写入",
                                    FormatA = FormatByteRateValue,
                                    FormatB = FormatByteRateValue,
                                    Width = 620,
                                    Height = 92,
                                    LiveRevision = LiveRevision,
                                },
                            ],
                        },
                    ],
                };
                Loc.Apply(_rootNode);
            }

            return _rootNode;
        }
    }

    private sealed class BatteryExtrasView : Component
    {
        private Node? _rootNode;
        private int _builtWindow;
        private bool _builtDark;
        private LanguagePreference _builtLanguage = LanguagePreference.SimplifiedChinese;
        private State<int>? _builtRevision;

        public AppModel? Model { get; set; }

        public int WindowSeconds { get; set; }

        public bool Dark { get; set; }

        public LanguagePreference Language { get; set; } = LanguagePreference.SimplifiedChinese;

        public State<int>? LiveRevision { get; set; }

        protected override bool PropsEqual(Component other) =>
            other is BatteryExtrasView view
            && ReferenceEquals(Model, view.Model)
            && WindowSeconds == view.WindowSeconds
            && Dark == view.Dark
            && Language == view.Language
            && ReferenceEquals(LiveRevision, view.LiveRevision);

        protected override void AdoptProps(Component other)
        {
            if (other is not BatteryExtrasView view)
            {
                return;
            }

            Model = view.Model;
            WindowSeconds = view.WindowSeconds;
            Dark = view.Dark;
            Language = view.Language;
            LiveRevision = view.LiveRevision;
        }

        protected override void OnUnmount()
        {
            _rootNode = null;
            base.OnUnmount();
        }

        private BatteryMetrics CurrentBattery() =>
            Model is null ? BatteryMetrics.Unavailable : MergeBattery(Model.Snapshot.Peek().System.Battery, Model.Hardware.Peek().Battery);

        private string PowerText()
        {
            BatteryMetrics battery = CurrentBattery();
            return battery.DischargePowerWatts.HasValue ? MetricFormatter.FormatWatts(battery.DischargePowerWatts.Value) : MetricFormatter.NotAvailable;
        }

        protected override Node Build()
        {
            if (Model is null)
            {
                return new Div { Class = "wt-battery-extras" };
            }

            if (_rootNode is null || _builtWindow != WindowSeconds || _builtDark != Dark
                || _builtLanguage != Language || !ReferenceEquals(_builtRevision, LiveRevision))
            {
                _builtWindow = WindowSeconds;
                _builtDark = Dark;
                _builtLanguage = Language;
                _builtRevision = LiveRevision;
                AppModel model = Model;
                IReadOnlyList<double?> power = Windowed(model.History.BatteryPower, WindowSeconds);
                var tiles = new Div
                {
                    Class = "wt-battery-tiles",
                    Children =
                    [
                        BoundQuickTile(() =>
                        {
                            BatteryMetrics battery = CurrentBattery();
                            return battery.EstimatedRemainingMinutes.HasValue ? FormatMinutes(battery.EstimatedRemainingMinutes.Value) : MetricFormatter.NotAvailable;
                        }, "预计剩余时间"),
                        BoundQuickTile(PowerText, "放电功率（估算）"),
                        BoundQuickTile(() =>
                        {
                            BatteryMetrics battery = CurrentBattery();
                            return MetricFormatter.FormatPercent(battery.HealthPercent.HasValue ? battery.HealthPercent.Value : (double?)null);
                        }, "健康度"),
                        BoundQuickTile(() =>
                        {
                            BatteryMetrics battery = CurrentBattery();
                            return battery.CycleCount.HasValue ? battery.CycleCount.Value.ToString(CultureInfo.InvariantCulture) : MetricFormatter.NotAvailable;
                        }, "循环次数"),
                    ],
                };

                var powerBlock = new Div
                {
                    Class = "wt-extra-block wt-extra-chart",
                    Children =
                    [
                        new Div
                        {
                            Class = "wt-extra-head",
                            Children =
                            [
                                new Text("放电功率趋势（估算）"),
                                BoundLegendItem("#f59e0b", "当前", PowerText),
                            ],
                        },
                        new Div
                        {
                            Class = "wt-subchart-host",
                            Children =
                            [
                                new ChartAreaView
                                {
                                    SeriesA = power,
                                    Timestamps = WindowedTimestamps(model.History.Timestamps, WindowSeconds),
                                    Max = NiceMax(TailMax(model.History.BatteryPower, WindowSeconds)),
                                    MaxProvider = () => NiceMax(TailMax(model.History.BatteryPower, WindowSeconds)),
                                    ColorA = "#f59e0b",
                                    WindowSeconds = WindowSeconds,
                                    Dark = Dark,
                                    SeriesALabel = "放电功率",
                                    FormatA = FormatWattsValue,
                                    Width = 620,
                                    Height = 92,
                                    LiveRevision = LiveRevision,
                                },
                            ],
                        },
                    ],
                };
                _rootNode = new Div { Class = "wt-battery-extras", Children = [tiles, powerBlock] };
                Loc.Apply(_rootNode);
            }

            return _rootNode;
        }

        private static Div BoundQuickTile(Func<string> provider, string label) => new()
        {
            Class = "wt-quick-tile",
            Children =
            [
                BoundText(provider, "wt-quick-tile-value"),
                new Text(label) { Class = "wt-quick-tile-label" },
            ],
        };
    }

    private readonly record struct BoundMetric(string Label, Func<string> Value, Func<string>? Note = null);

    private readonly record struct BoundFact(string Label, Func<string> Value);

    private static Node BuildBoundSummaryStats(string kindClass, IReadOnlyList<BoundMetric> metrics, IReadOnlyList<BoundFact> facts)
    {
        var rows = new Div { Class = "wt-stat-rows" };
        for (int i = 0; i < metrics.Count; i++)
        {
            BoundMetric metric = metrics[i];
            Node labelNode;
            if (kindClass == "is-network" && metric.Label is "发送" or "接收")
            {
                labelNode = new Div
                {
                    Class = "wt-sr-label has-swatch",
                    Children =
                    [
                        new Span(string.Empty) { Class = "wt-stat-swatch " + (metric.Label == "发送" ? "swatch-send" : "swatch-receive") },
                        new Text(metric.Label),
                    ],
                };
            }
            else
            {
                labelNode = new Text(metric.Label) { Class = "wt-sr-label" };
            }

            var rowChildren = new NodeList
            {
                labelNode,
                BoundText(metric.Value, "wt-sr-val"),
            };
            if (metric.Note is not null)
            {
                rowChildren.Add(BoundText(metric.Note, "wt-sr-alt"));
            }

            rows.Children.Add(new Div { Class = "wt-stat-row", Children = rowChildren });
        }

        var children = new NodeList { rows };
        if (facts.Count > 0)
        {
            var hwRows = new Div { Class = "wt-hw-rows" };
            for (int i = 0; i < facts.Count; i++)
            {
                BoundFact fact = facts[i];
                bool isIpv6 = fact.Label == "IPv6";
                hwRows.Children.Add(new Div
                {
                    Class = "wt-hw-row" + (isIpv6 ? " is-ipv6" : string.Empty),
                    Children =
                    [
                        new Text(fact.Label) { Class = "wt-hw-label" },
                        BoundText(fact.Value, "wt-hw-val" + (isIpv6 ? " is-ipv6" : string.Empty)),
                    ],
                });
            }

            children.Add(hwRows);
        }

        Node root = new Div { Class = "wt-stats-card " + kindClass, Children = children };
        return Loc.Apply(root);
    }

    private static Node BuildGpuStatsBound(AppModel model, int adapterIndex)
    {
        GpuAdapterMetrics? LiveGpu()
        {
            IReadOnlyList<GpuAdapterMetrics> gpus = model.Snapshot.Peek().System.Gpus;
            return adapterIndex >= 0 && adapterIndex < gpus.Count ? gpus[adapterIndex] : null;
        }

        GpuHardwareInfo? LiveHardwareInfo()
        {
            GpuAdapterMetrics? gpu = LiveGpu();
            return gpu is null ? null : FindGpu(model.Hardware.Peek(), gpu.Name);
        }

        long DedicatedTotal()
        {
            GpuAdapterMetrics? gpu = LiveGpu();
            GpuHardwareInfo? hw = LiveHardwareInfo();
            return (gpu?.DedicatedMemoryBytes ?? 0) + Math.Max(0L, hw?.HardwareReservedBytes ?? 0L);
        }

        long SharedTotal() => LiveGpu()?.SharedMemoryBytes ?? 0;

        double? DedicatedUsed()
        {
            GpuAdapterMetrics? gpu = LiveGpu();
            return gpu is not null && gpu.DedicatedMemoryUsedBytes.HasValue ? gpu.DedicatedMemoryUsedBytes.Value : null;
        }

        double? SharedUsed()
        {
            GpuAdapterMetrics? gpu = LiveGpu();
            return gpu is not null && gpu.SharedMemoryUsedBytes.HasValue ? gpu.SharedMemoryUsedBytes.Value : null;
        }

        double? TotalUsed()
        {
            double? dedicated = DedicatedUsed();
            double? shared = SharedUsed();
            return dedicated is not null && shared is not null ? dedicated.Value + shared.Value : null;
        }

        var metrics = new List<BoundMetric>
        {
            new("利用率", () => LiveGpu() is { } gpu && gpu.UtilizationPercent.HasValue ? MetricFormatter.FormatPercent(gpu.UtilizationPercent.Value) : MetricFormatter.FormatPercent(null)),
            new("专用 GPU 内存", () => MetricFormatter.FormatMemoryPair(DedicatedUsed(), DedicatedTotal() > 0 ? DedicatedTotal() : null)),
            new("GPU 内存", () => MetricFormatter.FormatMemoryPair(TotalUsed(), DedicatedTotal() + SharedTotal() > 0 ? DedicatedTotal() + SharedTotal() : null)),
            new("共享 GPU 内存", () => MetricFormatter.FormatMemoryPair(SharedUsed(), SharedTotal() > 0 ? SharedTotal() : null)),
            new("GPU 温度", () => LiveGpu() is { } gpu && gpu.TemperatureCelsius.HasValue ? MetricFormatter.FormatTemperature(gpu.TemperatureCelsius.Value) : MetricFormatter.NotAvailable),
        };
        var facts = new List<BoundFact>
        {
            new("驱动程序版本", () => LiveHardwareInfo()?.DriverVersion ?? LiveGpu()?.DriverVersion ?? MetricFormatter.NotAvailable),
            new("驱动程序日期", () => LiveHardwareInfo()?.DriverDate ?? MetricFormatter.NotAvailable),
            new("DirectX 版本", () => LiveHardwareInfo()?.DirectXVersion ?? MetricFormatter.NotAvailable),
            new("物理位置", () => FormatGpuLocation(LiveHardwareInfo())),
            new("为硬件保留的内存", () => LiveHardwareInfo()?.HardwareReservedBytes is { } reserved ? MetricFormatter.FormatBytes(reserved) : MetricFormatter.NotAvailable),
        };
        return BuildBoundSummaryStats("is-gpu", metrics, facts);
    }

    private sealed class GpuEngineCardView : Component
    {
        private readonly Ref<Element> _cardRef = new();
        private readonly List<(string Name, Ref<Element> Ref)> _menuItemRefs = [];
        private Node? _rootNode;
        private string _builtKey = string.Empty;
        private bool _subscribed;

        public AppModel? Model { get; set; }

        public int AdapterIndex { get; set; }

        public int Slot { get; set; }

        public string EngineType { get; set; } = string.Empty;

        public IReadOnlyList<string> EngineNames { get; set; } = [];

        public bool Single { get; set; }

        public bool RightColumn { get; set; }

        public bool MenuOpen { get; set; }

        public int WindowSeconds { get; set; }

        public bool Dark { get; set; }

        public LanguagePreference Language { get; set; } = LanguagePreference.SimplifiedChinese;

        public State<int>? LiveRevision { get; set; }

        protected override void OnMount()
        {
            base.OnMount();
            Subscribe();
        }

        protected override void OnUnmount()
        {
            Unsubscribe();
            _rootNode = null;
            _menuItemRefs.Clear();
            base.OnUnmount();
        }

        protected override bool PropsEqual(Component other)
        {
            if (other is not GpuEngineCardView card
                || !ReferenceEquals(Model, card.Model)
                || AdapterIndex != card.AdapterIndex
                || Slot != card.Slot
                || !string.Equals(EngineType, card.EngineType, StringComparison.OrdinalIgnoreCase)
                || Single != card.Single
                || RightColumn != card.RightColumn
                || MenuOpen != card.MenuOpen
                || WindowSeconds != card.WindowSeconds
                || Dark != card.Dark
                || Language != card.Language
                || !ReferenceEquals(LiveRevision, card.LiveRevision)
                || EngineNames.Count != card.EngineNames.Count)
            {
                return false;
            }

            for (int i = 0; i < EngineNames.Count; i++)
            {
                if (!string.Equals(EngineNames[i], card.EngineNames[i], StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }

        protected override void AdoptProps(Component other)
        {
            if (other is not GpuEngineCardView card)
            {
                return;
            }

            Unsubscribe();
            Model = card.Model;
            AdapterIndex = card.AdapterIndex;
            Slot = card.Slot;
            EngineType = card.EngineType;
            EngineNames = card.EngineNames;
            Single = card.Single;
            RightColumn = card.RightColumn;
            MenuOpen = card.MenuOpen;
            WindowSeconds = card.WindowSeconds;
            Dark = card.Dark;
            Language = card.Language;
            LiveRevision = card.LiveRevision;
            Subscribe();
        }

        private void Subscribe()
        {
            if (!_subscribed && Model is not null)
            {
                Model.SnapshotUiRefreshed += OnSnapshotRefreshed;
                _subscribed = true;
            }
        }

        private void Unsubscribe()
        {
            if (_subscribed && Model is not null)
            {
                Model.SnapshotUiRefreshed -= OnSnapshotRefreshed;
            }

            _subscribed = false;
        }

        private double? EngineUtilization(string engineName)
        {
            if (Model is null)
            {
                return null;
            }

            IReadOnlyList<GpuAdapterMetrics> gpus = Model.Snapshot.Peek().System.Gpus;
            if (AdapterIndex < 0 || AdapterIndex >= gpus.Count)
            {
                return null;
            }

            IReadOnlyList<GpuEngineSample> engines = gpus[AdapterIndex].Engines;
            for (int i = 0; i < engines.Count; i++)
            {
                if (string.Equals(engines[i].EngineType, engineName, StringComparison.OrdinalIgnoreCase))
                {
                    return engines[i].UtilizationPercent;
                }
            }

            return null;
        }

        private void OnSnapshotRefreshed()
        {
            if (_cardRef.Current is { } card)
            {
                string utilization = MetricFormatter.FormatPercent(EngineUtilization(EngineType));
                card.SetAttributeOverride("title", Loc.T(EngineType + " · " + utilization));
            }

            for (int i = 0; i < _menuItemRefs.Count; i++)
            {
                (string name, Ref<Element> itemRef) = _menuItemRefs[i];
                if (itemRef.Current is { } item)
                {
                    string percent = MetricFormatter.FormatPercent(EngineUtilization(name));
                    item.SetAttributeOverride("aria-label", Loc.T(name + " " + percent));
                }
            }
        }

        private string BuildKey() => string.Create(
            CultureInfo.InvariantCulture,
            $"{AdapterIndex}|{Slot}|{EngineType}|{EngineNames.Count}|{Single}|{RightColumn}|{MenuOpen}|{WindowSeconds}|{(Dark ? "d" : "l")}|{(Language == LanguagePreference.English ? "en" : "zh")}|{(Model is null ? 0 : Model.Ui.Peek().SettingsRevision)}");

        protected override Node Build()
        {
            if (Model is null)
            {
                return new Div { Class = "wt-gpu-engine-card" };
            }

            string key = BuildKey();
            if (_rootNode is null || !string.Equals(key, _builtKey, StringComparison.Ordinal))
            {
                _builtKey = key;
                _menuItemRefs.Clear();
                AppModel model = Model;
                string utilization = MetricFormatter.FormatPercent(EngineUtilization(EngineType));
                string engineType = EngineType;
                int adapterIndex = AdapterIndex;
                int slot = Slot;
                var selector = new Div
                {
                    Class = "wt-gpu-engine-select" + (MenuOpen ? " open" : string.Empty),
                    Role = Role.Button,
                    TabIndex = 0,
                    AriaLabel = Single
                        ? Loc.T("选择 GPU 引擎")
                        : Loc.T("选择 GPU 引擎") + " " + (Slot + 1).ToString(CultureInfo.InvariantCulture),
                };
                selector.Attributes["title"] = Loc.T("选择 GPU 引擎");
                selector.Children.Add(UiKit.Icon(WtIcons.ChevronDown, 12));
                selector.Children.Add(new Text(EngineType) { Class = "wt-gpu-engine-select-name" });
                selector.OnClick = e =>
                {
                    e.StopPropagation();
                    model.ToggleGpuEngineMenu(adapterIndex, slot);
                };
                selector.OnKeyDown = e =>
                {
                    if (e.Key is "Enter" or " " or "ArrowDown")
                    {
                        e.PreventDefault();
                        e.StopPropagation();
                        model.ToggleGpuEngineMenu(adapterIndex, slot);
                    }
                };

                var cardChildren = new NodeList
                {
                    new Div
                    {
                        Class = "wt-gpu-engine-head",
                        Children =
                        [
                            selector,
                            BoundText(() => MetricFormatter.FormatPercent(EngineUtilization(engineType)), "wt-gpu-engine-val"),
                        ],
                    },
                    new Div
                    {
                        Class = "wt-gpu-engine-plot",
                        AriaLabel = Loc.ChartAria(EngineType, WindowSeconds),
                        Children =
                        [
                            new ChartAreaView
                            {
                                SeriesA = model.History.GpuEngine(adapterIndex, engineType),
                                Timestamps = WindowedTimestamps(model.History.Timestamps, WindowSeconds),
                                Max = 100,
                                ColorA = "#3b82f6",
                                WindowSeconds = WindowSeconds,
                                Dark = Dark,
                                SeriesALabel = engineType,
                                FormatA = FormatPercentValue,
                                LiveRevision = LiveRevision,
                            },
                        ],
                    },
                };
                if (MenuOpen)
                {
                    cardChildren.Add(BuildMenu(model, refs: _menuItemRefs));
                }

                var card = new Div
                {
                    Class = "wt-gpu-engine-card" + (Single ? " is-single" : string.Empty) + (MenuOpen ? " menu-open" : string.Empty),
                    Ref = _cardRef,
                    Children = cardChildren,
                };
                card.Attributes["title"] = Loc.T(EngineType + " · " + utilization);
                _rootNode = Loc.Apply(card);
            }

            return _rootNode;
        }

        private Node BuildMenu(AppModel model, List<(string Name, Ref<Element> Ref)> refs)
        {
            IReadOnlyList<string> names = EngineNames;
            int count = names.Count;
            int columns = count <= 8 ? 1 : count <= 16 ? 2 : 3;
            int rows = (count + columns - 1) / columns;
            int adapterIndex = AdapterIndex;
            int slot = Slot;
            var menu = new Div
            {
                Class = "wt-gpu-engine-menu cols-" + columns.ToString(CultureInfo.InvariantCulture) + (RightColumn ? " align-right" : string.Empty),
                Role = Role.Menu,
                AriaLabel = Loc.T("GPU 引擎列表"),
                Style = string.Create(CultureInfo.InvariantCulture, $"grid-template-rows:repeat({rows},minmax(27px,auto));"),
            };
            for (int i = 0; i < count; i++)
            {
                string name = names[i];
                bool active = string.Equals(name, EngineType, StringComparison.OrdinalIgnoreCase);
                string percent = MetricFormatter.FormatPercent(EngineUtilization(name));
                var itemRef = new Ref<Element>();
                refs.Add((name, itemRef));
                var item = new Div
                {
                    Class = "wt-gpu-engine-item" + (active ? " active" : string.Empty),
                    Role = Role.MenuItem,
                    TabIndex = 0,
                    AriaLabel = Loc.T(name + " " + percent),
                    Ref = itemRef,
                    Children =
                    [
                        new Text(name) { Class = "wt-gpu-engine-item-name" },
                        BoundText(() => MetricFormatter.FormatPercent(EngineUtilization(name)), "wt-gpu-engine-item-val"),
                    ],
                };
                string engineName = name;
                item.OnClick = e =>
                {
                    e.StopPropagation();
                    model.SelectGpuEngine(adapterIndex, slot, engineName);
                };
                item.OnKeyDown = e =>
                {
                    if (e.Key is "Enter" or " ")
                    {
                        e.PreventDefault();
                        e.StopPropagation();
                        model.SelectGpuEngine(adapterIndex, slot, engineName);
                    }
                };
                menu.Children.Add(item);
            }

            return menu;
        }
    }

    private sealed class GpuOverviewView : Component
    {
        private Node? _rootNode;
        private string _builtKey = string.Empty;

        public AppModel? Model { get; set; }

        public int AdapterIndex { get; set; }

        public UiState? Ui { get; set; }

        public bool Dark { get; set; }

        public int WindowSeconds { get; set; }

        public LanguagePreference Language { get; set; } = LanguagePreference.SimplifiedChinese;

        public State<int>? LiveRevision { get; set; }

        protected override bool PropsEqual(Component other) =>
            other is GpuOverviewView view
            && ReferenceEquals(Model, view.Model)
            && AdapterIndex == view.AdapterIndex
            && ReferenceEquals(Ui, view.Ui)
            && Dark == view.Dark
            && WindowSeconds == view.WindowSeconds
            && Language == view.Language
            && ReferenceEquals(LiveRevision, view.LiveRevision);

        protected override void AdoptProps(Component other)
        {
            if (other is not GpuOverviewView view)
            {
                return;
            }

            Model = view.Model;
            AdapterIndex = view.AdapterIndex;
            Ui = view.Ui;
            Dark = view.Dark;
            WindowSeconds = view.WindowSeconds;
            Language = view.Language;
            LiveRevision = view.LiveRevision;
        }

        protected override void OnUnmount()
        {
            _rootNode = null;
            base.OnUnmount();
        }

        private GpuAdapterMetrics? LiveGpu()
        {
            if (Model is null)
            {
                return null;
            }

            IReadOnlyList<GpuAdapterMetrics> gpus = Model.Snapshot.Peek().System.Gpus;
            return AdapterIndex >= 0 && AdapterIndex < gpus.Count ? gpus[AdapterIndex] : null;
        }

        private GpuHardwareInfo? LiveHardwareInfo()
        {
            GpuAdapterMetrics? gpu = LiveGpu();
            return gpu is null || Model is null ? null : FindGpu(Model.Hardware.Peek(), gpu.Name);
        }

        private long LiveDedicatedTotal()
        {
            GpuAdapterMetrics? gpu = LiveGpu();
            GpuHardwareInfo? hw = LiveHardwareInfo();
            return (gpu?.DedicatedMemoryBytes ?? 0) + Math.Max(0L, hw?.HardwareReservedBytes ?? 0L);
        }

        private long LiveSharedTotal() => LiveGpu()?.SharedMemoryBytes ?? 0;

        private double? LiveDedicatedUsed()
        {
            GpuAdapterMetrics? gpu = LiveGpu();
            return gpu is not null && gpu.DedicatedMemoryUsedBytes.HasValue ? gpu.DedicatedMemoryUsedBytes.Value : null;
        }

        private double? LiveSharedUsed()
        {
            GpuAdapterMetrics? gpu = LiveGpu();
            return gpu is not null && gpu.SharedMemoryUsedBytes.HasValue ? gpu.SharedMemoryUsedBytes.Value : null;
        }

        private string BuildKey()
        {
            GpuAdapterMetrics? gpu = LiveGpu();
            IReadOnlyList<GpuEngineSample> engines = gpu?.Engines ?? Array.Empty<GpuEngineSample>();
            var builder = new System.Text.StringBuilder(96);
            builder.Append(AdapterIndex).Append('|').Append(Dark ? 'd' : 'l').Append('|').Append(WindowSeconds).Append('|').Append(Language == LanguagePreference.English ? "en" : "zh");
            builder.Append('|').Append(Model is null ? 0 : Model.Ui.Peek().SettingsRevision);
            if (Ui is { } ui)
            {
                builder.Append('|').Append(ui.GpuSingleEngineView ? '1' : '0')
                    .Append('|').Append(ui.GpuEngineMenuAdapter).Append('|').Append(ui.GpuEngineMenuSlot)
                    .Append('|').Append(ui.GpuEngineChoices.Count);
                for (int i = 0; i < ui.GpuEngineChoices.Count; i++)
                {
                    GpuEngineSlotChoice choice = ui.GpuEngineChoices[i];
                    builder.Append('|').Append(choice.AdapterIndex).Append(',').Append(choice.Slot).Append(',').Append(choice.EngineType);
                }
            }

            builder.Append('|').Append(engines.Count);
            for (int i = 0; i < engines.Count; i++)
            {
                builder.Append('|').Append(engines[i].EngineType);
            }

            return builder.ToString();
        }

        protected override Node Build()
        {
            if (Model is null || Ui is null)
            {
                return new Div { Class = "wt-gpu-overview" };
            }

            string key = BuildKey();
            if (_rootNode is null || !string.Equals(key, _builtKey, StringComparison.Ordinal))
            {
                _builtKey = key;
                _rootNode = BuildRoot();
                Loc.Apply(_rootNode);
            }

            return _rootNode;
        }

        private Node BuildRoot()
        {
            AppModel model = Model!;
            UiState ui = Ui!;
            int index = AdapterIndex;
            GpuAdapterMetrics? gpu = LiveGpu();
            IReadOnlyList<GpuEngineSample> engines = gpu?.Engines ?? Array.Empty<GpuEngineSample>();
            var engineNames = new List<string>(engines.Count);
            for (int i = 0; i < engines.Count; i++)
            {
                engineNames.Add(engines[i].EngineType);
            }

            Node engineBlock = BuildEnginesBlock(model, ui, index, engines, engineNames);
            GpuAdapterMetrics? currentGpu = LiveGpu();
            GpuHardwareInfo? currentHardware = LiveHardwareInfo();
            long dedicatedTotal = (currentGpu?.DedicatedMemoryBytes ?? 0) + Math.Max(0L, currentHardware?.HardwareReservedBytes ?? 0L);
            long sharedTotal = currentGpu?.SharedMemoryBytes ?? 0;

            Node dedicatedBlock = BuildMemoryBlock(
                model,
                "wt-gpu-mem-plot",
                "专用 GPU 内存利用率",
                "专用 GPU 内存",
                "#06b6d4",
                model.History.GpuDedicatedUsed(index),
                dedicatedTotal,
                () => LiveDedicatedTotal(),
                () => LiveDedicatedUsed(),
                () => LiveDedicatedTotal());
            Node sharedBlock = BuildMemoryBlock(
                model,
                "wt-gpu-mem-plot",
                "共享 GPU 内存利用率",
                "共享 GPU 内存",
                "#8b5cf6",
                model.History.GpuSharedUsed(index),
                sharedTotal,
                () => LiveSharedTotal(),
                () => LiveSharedUsed(),
                () => LiveSharedTotal());

            var root = new Div
            {
                Class = "wt-gpu-overview",
                Children =
                [
                    engineBlock,
                    dedicatedBlock,
                    sharedBlock,
                    BuildGpuStatsBound(model, index),
                ],
            };
            root.OnPointerDown = e =>
            {
                if (e.Button != PointerButtons.Right)
                {
                    return;
                }

                e.PreventDefault();
                e.StopPropagation();
                List<PerformanceResource> resources = BuildResources(model, model.Snapshot.Peek());
                string id = "gpu-" + AdapterIndex.ToString(CultureInfo.InvariantCulture);
                for (int i = 0; i < resources.Count; i++)
                {
                    if (string.Equals(resources[i].Id, id, StringComparison.Ordinal))
                    {
                        model.OpenContextMenu(BuildChartMenu(model, Ui!, resources[i], e.Position.X, e.Position.Y));
                        return;
                    }
                }
            };
            return root;
        }

        private Node BuildEnginesBlock(AppModel model, UiState ui, int adapterIndex, IReadOnlyList<GpuEngineSample> engines, IReadOnlyList<string> engineNames)
        {
            var block = new Div { Class = "wt-gpu-block wt-gpu-engines-block" };
            if (engines.Count == 0)
            {
                block.Children.Add(new Div { Class = "wt-notice-box", Children = [new Text("无引擎数据")] });
                return block;
            }

            List<string> defaults = ResolveDefaultGpuEngineOrder(engines);
            if (ui.GpuSingleEngineView)
            {
                string? resolvedName = ResolveGpuSlotEngine(ui, adapterIndex, GpuSingleEngineSlot, engines, defaults);
                if (!TryFindGpuEngine(engines, resolvedName, out GpuEngineSample engine))
                {
                    engine = engines[0];
                }

                bool menuOpen = ui.GpuEngineMenuAdapter == adapterIndex && ui.GpuEngineMenuSlot == GpuSingleEngineSlot;
                var singleGrid = new Div { Class = "wt-gpu-engines-grid cols-1 is-single" };
                singleGrid.Children.Add(BuildGpuEngineCard(model, adapterIndex, GpuSingleEngineSlot, engine.EngineType, engineNames, WindowSeconds, Dark, Language, menuOpen, rightColumn: false, single: true, LiveRevision));
                block.Children.Add(singleGrid);
                return block;
            }

            int cardCount = Math.Min(4, engines.Count);
            var grid = new Div { Class = "wt-gpu-engines-grid cols-" + (cardCount <= 1 ? "1" : "2") };
            for (int slot = 0; slot < cardCount; slot++)
            {
                string? resolvedName = ResolveGpuSlotEngine(ui, adapterIndex, slot, engines, defaults);
                if (!TryFindGpuEngine(engines, resolvedName, out GpuEngineSample engine))
                {
                    engine = engines[Math.Min(slot, engines.Count - 1)];
                }

                bool menuOpen = ui.GpuEngineMenuAdapter == adapterIndex && ui.GpuEngineMenuSlot == slot;
                bool rightColumn = cardCount > 1 && (slot % 2) == 1;
                grid.Children.Add(BuildGpuEngineCard(model, adapterIndex, slot, engine.EngineType, engineNames, WindowSeconds, Dark, Language, menuOpen, rightColumn, single: false, LiveRevision));
            }

            block.Children.Add(grid);
            return block;
        }

        private static Node BuildGpuEngineCard(
            AppModel model,
            int adapterIndex,
            int slot,
            string engineType,
            IReadOnlyList<string> engineNames,
            int window,
            bool dark,
            LanguagePreference language,
            bool menuOpen,
            bool rightColumn,
            bool single,
            State<int>? liveRevision)
        {
            return new GpuEngineCardView
            {
                Model = model,
                AdapterIndex = adapterIndex,
                Slot = slot,
                EngineType = engineType,
                EngineNames = engineNames,
                Single = single,
                RightColumn = rightColumn,
                MenuOpen = menuOpen,
                WindowSeconds = window,
                Dark = dark,
                Language = language,
                LiveRevision = liveRevision,
            };
        }

        private Node BuildMemoryBlock(
            AppModel model,
            string plotClass,
            string title,
            string seriesLabel,
            string color,
            IReadOnlyList<double?> series,
            long initialTotal,
            Func<long> totalProvider,
            Func<double?> usedProvider,
            Func<long> capTotalProvider)
        {
            return new Div
            {
                Class = "wt-gpu-block",
                Children =
                [
                    new Div
                    {
                        Class = "wt-gpu-chart-row",
                        Children =
                        [
                            new Text(title) { Class = "wt-gpu-chart-title" },
                            BoundText(() => MetricFormatter.FormatMemoryPair(usedProvider(), capTotalProvider() > 0 ? capTotalProvider() : null, spaced: true), "wt-gpu-chart-cap"),
                        ],
                    },
                    new Div
                    {
                        Class = plotClass,
                        AriaLabel = Loc.ChartAria(title, WindowSeconds),
                        Children =
                        [
                            new ChartAreaView
                            {
                                SeriesA = series,
                                Timestamps = Model is null ? null : WindowedTimestamps(Model.History.Timestamps, WindowSeconds),
                                Max = Math.Max(1, initialTotal),
                                MaxProvider = () => Math.Max(1, totalProvider()),
                                ColorA = color,
                                WindowSeconds = WindowSeconds,
                                Dark = Dark,
                                SeriesALabel = seriesLabel,
                                FormatA = FormatBytesValue,
                                LiveRevision = LiveRevision,
                            },
                        ],
                    },
                ],
            };
        }
    }

    private sealed class DetailView : Component
    {
        private enum AttributeKind
        {
            Ipv6Title,
            CpuFrequencyAria,
        }

        private readonly record struct AttributeBinding(Ref<Element> Ref, Func<string?> Provider, AttributeKind Kind, string Key);

        private readonly List<AttributeBinding> _attributeBindings = [];
        private Node? _rootNode;
        private string _builtKey = string.Empty;

        public AppModel? Model { get; set; }

        public PerformanceResourceKind Kind { get; set; }

        public int SourceIndex { get; set; }

        public string ResourceTitle { get; set; } = string.Empty;

        public UiState? Ui { get; set; }

        public HardwareOverview HardwareSnapshot { get; set; } = HardwareOverview.Empty;

        public bool HardwareLoading { get; set; }

        public LanguagePreference Language { get; set; } = LanguagePreference.SimplifiedChinese;

        public State<int>? LiveRevision { get; set; }

        protected override bool PropsEqual(Component other) =>
            other is DetailView view
            && ReferenceEquals(Model, view.Model)
            && Kind == view.Kind
            && SourceIndex == view.SourceIndex
            && string.Equals(ResourceTitle, view.ResourceTitle, StringComparison.Ordinal)
            && ReferenceEquals(Ui, view.Ui)
            && ReferenceEquals(HardwareSnapshot, view.HardwareSnapshot)
            && HardwareLoading == view.HardwareLoading
            && Language == view.Language
            && ReferenceEquals(LiveRevision, view.LiveRevision);

        protected override void AdoptProps(Component other)
        {
            if (other is not DetailView view)
            {
                return;
            }

            Model = view.Model;
            Kind = view.Kind;
            SourceIndex = view.SourceIndex;
            ResourceTitle = view.ResourceTitle;
            Ui = view.Ui;
            HardwareSnapshot = view.HardwareSnapshot;
            HardwareLoading = view.HardwareLoading;
            Language = view.Language;
            LiveRevision = view.LiveRevision;
        }

        protected override void OnUnmount()
        {
            _rootNode = null;
            _attributeBindings.Clear();
            base.OnUnmount();
        }

        private SnapshotView CurrentSnapshot() => Model?.Snapshot.Peek() ?? SnapshotView.Empty;

        private HardwareOverview CurrentHardware() => Model?.Hardware.Peek() ?? HardwareSnapshot;

        private bool CurrentHardwareLoading() => Model?.HardwareLoading.Peek() ?? HardwareLoading;

        private bool SmartHex => (Ui ?? Model?.Ui.Peek()) is { SmartHex: true };

        private CpuHardwareInfo HardwareCpu() => CurrentHardware().Cpu;

        private MemoryHardwareInfo HardwareMemory() => CurrentHardware().Memory;

        private DiskHardwareInfo? HardwareDisk() => FindDisk(CurrentHardware(), SourceIndex);

        private AdapterHardwareInfo? HardwareAdapter() => FindAdapter(CurrentHardware(), ResourceTitle);

        private DiskDeviceMetrics? LiveDisk()
        {
            IReadOnlyList<DiskDeviceMetrics> disks = CurrentSnapshot().System.Disks;
            return SourceIndex >= 0 && SourceIndex < disks.Count ? disks[SourceIndex] : null;
        }

        private NetworkAdapterMetrics? LiveAdapter()
        {
            IReadOnlyList<NetworkAdapterMetrics> adapters = CurrentSnapshot().System.NetworkAdapters;
            return SourceIndex >= 0 && SourceIndex < adapters.Count ? adapters[SourceIndex] : null;
        }

        private GpuAdapterMetrics? LiveGpu()
        {
            IReadOnlyList<GpuAdapterMetrics> gpus = CurrentSnapshot().System.Gpus;
            return SourceIndex >= 0 && SourceIndex < gpus.Count ? gpus[SourceIndex] : null;
        }

        private GpuHardwareInfo? HardwareGpu()
        {
            GpuAdapterMetrics? gpu = LiveGpu();
            return gpu is null ? null : FindGpu(CurrentHardware(), gpu.Name);
        }

        private string? Sensitive(string? value) => Model is null ? value : SensitiveDisplay.Text(Model, value);

        private static string Normalize(string? value) => string.IsNullOrEmpty(value) ? MetricFormatter.NotAvailable : value;

        private Text DetailText(Func<string?> provider, string className)
        {
            Text text = Text.Bind(() =>
            {
                _ = LiveRevision?.Value;
                if (Model is not null)
                {
                    _ = Model.Snapshot.Value;
                    _ = Model.Hardware.Value;
                    _ = Model.HardwareLoading.Value;
                }

                return Loc.T(Normalize(provider()));
            });
            text.Class = className;
            return text;
        }

        private string BuildStructureKey()
        {
            HardwareOverview hardware = CurrentHardware();
            var builder = new StringBuilder(96);
            builder.Append((int)Kind).Append('|').Append(SourceIndex.ToString(CultureInfo.InvariantCulture))
                .Append('|').Append(ResourceTitle)
                .Append('|').Append(Language == LanguagePreference.English ? "en" : "zh")
                .Append('|').Append(SmartHex ? 'h' : 'd')
                .Append('|').Append(SensitiveDisplay.IsVisible(Model) ? '1' : '0')
                .Append('|').Append(CurrentHardwareLoading() ? '1' : '0')
                .Append('|').Append(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(hardware));
            if (Kind == PerformanceResourceKind.Gpu)
            {
                GpuAdapterMetrics? gpu = LiveGpu();
                builder.Append("|g").Append(gpu is null ? '0' : '1');
                if (gpu is not null)
                {
                    builder.Append(':').Append(gpu.Engines.Count.ToString(CultureInfo.InvariantCulture));
                    for (int i = 0; i < gpu.Engines.Count; i++)
                    {
                        builder.Append(',').Append(gpu.Engines[i].EngineType);
                    }
                }
            }
            else if (Kind == PerformanceResourceKind.Disk)
            {
                builder.Append("|d").Append(HardwareDisk() is null ? '0' : '1').Append(LiveDisk() is null ? '0' : '1');
            }
            else if (Kind == PerformanceResourceKind.Network)
            {
                builder.Append("|n").Append(LiveAdapter() is null ? '0' : '1').Append(HardwareAdapter() is null ? '0' : '1');
            }
            else if (Kind == PerformanceResourceKind.Cpu)
            {
                builder.Append("|c").Append(HardwareCpu().InstructionSets.Count.ToString(CultureInfo.InvariantCulture));
            }
            else if (Kind == PerformanceResourceKind.Memory)
            {
                builder.Append("|m").Append(HardwareMemory().Modules.Count.ToString(CultureInfo.InvariantCulture));
            }

            return builder.ToString();
        }

        protected override Node Build()
        {
            if (Model is null)
            {
                return new Div { Class = "wt-detail-grid" };
            }

            if (LiveRevision is not null)
            {
                _ = LiveRevision.Value;
            }

            string key = BuildStructureKey();
            if (_rootNode is null || !string.Equals(key, _builtKey, StringComparison.Ordinal))
            {
                _builtKey = key;
                _attributeBindings.Clear();
                _rootNode = BuildRoot(Model);
                Loc.Apply(_rootNode);
            }

            UpdateAttributeBindings();
            return _rootNode;
        }

        private void UpdateAttributeBindings()
        {
            for (int i = 0; i < _attributeBindings.Count; i++)
            {
                AttributeBinding binding = _attributeBindings[i];
                if (binding.Ref.Current is not { } element)
                {
                    continue;
                }

                string value = Normalize(binding.Provider());
                if (binding.Kind == AttributeKind.Ipv6Title)
                {
                    element.SetAttributeOverride("title", value != MetricFormatter.NotAvailable ? value : null);
                }
                else
                {
                    string tip = Loc.T(CpuFrequencyTooltipText);
                    element.SetAttributeOverride(
                        "aria-label",
                        Loc.T(binding.Key) + " " + value + (Loc.IsEnglish ? " — " : "，") + tip);
                }
            }
        }

        private Node BuildRoot(AppModel model)
        {
            var grid = new Div { Class = "wt-detail-grid" };
            switch (Kind)
            {
                case PerformanceResourceKind.Cpu:
                    BuildCpu(grid);
                    break;
                case PerformanceResourceKind.Memory:
                    BuildMemory(grid);
                    break;
                case PerformanceResourceKind.Disk:
                    BuildDisk(grid, model);
                    break;
                case PerformanceResourceKind.Network:
                    BuildNetwork(grid);
                    break;
                case PerformanceResourceKind.Gpu:
                    BuildGpu(grid);
                    break;
                case PerformanceResourceKind.Battery:
                    BuildBattery(grid);
                    break;
                case PerformanceResourceKind.Npu:
                    BuildNpu(grid);
                    break;
            }

            return grid;
        }

        private Div DetailInfoCard(string title, params (string Key, Func<string?> Provider, string ExtraClass)[] rows)
        {
            var kv = new Div { Class = "wt-kv" };
            for (int i = 0; i < rows.Length; i++)
            {
                (string key, Func<string?> provider, string extraClass) = rows[i];
                bool isIpv6 = key == "IPv6";
                var rowRef = new Ref<Element>();
                string valueClass = "wt-kv-value"
                    + (isIpv6 ? " is-ipv6" : string.Empty)
                    + (string.IsNullOrEmpty(extraClass) ? string.Empty : " " + extraClass);
                var row = new Div
                {
                    Class = "wt-kv-row",
                    Ref = rowRef,
                    Children =
                    [
                        new Text(key) { Class = "wt-kv-key" },
                        DetailText(provider, valueClass),
                    ],
                };
                if (isIpv6)
                {
                    string initial = Normalize(provider());
                    if (initial != MetricFormatter.NotAvailable)
                    {
                        row.Attributes["title"] = initial;
                    }

                    _attributeBindings.Add(new AttributeBinding(rowRef, provider, AttributeKind.Ipv6Title, key));
                }
                else if (string.Equals(key, CpuFrequencyDetailKey, StringComparison.Ordinal))
                {
                    string tip = Loc.T(CpuFrequencyTooltipText);
                    string initial = Normalize(provider());
                    row.Attributes["title"] = tip;
                    row.Attributes["aria-label"] = Loc.T(key) + " " + initial + (Loc.IsEnglish ? " — " : "，") + tip;
                    _attributeBindings.Add(new AttributeBinding(rowRef, provider, AttributeKind.CpuFrequencyAria, key));
                }

                kv.Children.Add(row);
            }

            return new Div
            {
                Class = "wt-info-card",
                Children =
                [
                    new Text(title) { Class = "wt-info-title" },
                    kv,
                ],
            };
        }

        private Div DetailHealthCard(string label, Func<string?> provider) => new()
        {
            Class = "wt-health-card",
            Children =
            [
                new Text(label) { Class = "wt-health-label" },
                DetailText(provider, "wt-health-value"),
            ],
        };

        private void BuildCpu(Div grid)
        {
            grid.Children.Add(DetailInfoCard("处理器信息",
                ("型号", () => HardwareCpu().Name, string.Empty),
                ("厂商", () => HardwareCpu().Manufacturer, string.Empty),
                ("架构", () => HardwareCpu().Architecture, string.Empty),
                ("家族 / 型号 / 步进", () =>
                {
                    CpuHardwareInfo cpu = HardwareCpu();
                    return cpu.Family is null && cpu.Model is null
                        ? null
                        : $"{cpu.Family?.ToString(CultureInfo.InvariantCulture) ?? "—"} / {cpu.Model?.ToString(CultureInfo.InvariantCulture) ?? "—"} / {cpu.Stepping?.ToString(CultureInfo.InvariantCulture) ?? "—"}";
                }, string.Empty),
                ("物理内核 / 逻辑处理器", () =>
                {
                    CpuSystemMetrics cpu = CurrentSnapshot().System.Cpu;
                    return cpu.PhysicalCoreCount.ToString(CultureInfo.InvariantCulture) + " / " + cpu.LogicalProcessorCount.ToString(CultureInfo.InvariantCulture);
                }, string.Empty),
                ("P 核 / E 核", () =>
                {
                    CpuHardwareInfo cpu = HardwareCpu();
                    return cpu.PerformanceCores is null ? "—" : cpu.PerformanceCores.Value.ToString(CultureInfo.InvariantCulture) + " / " + (cpu.EfficiencyCores?.ToString(CultureInfo.InvariantCulture) ?? "—");
                }, string.Empty),
                (CpuFrequencyDetailKey, () =>
                {
                    CpuSystemMetrics cpu = CurrentSnapshot().System.Cpu;
                    return MetricFormatter.FormatFrequencyMhz(cpu.CurrentFrequencyMhz.HasValue ? cpu.CurrentFrequencyMhz.Value : null)
                        + " / "
                        + MetricFormatter.FormatFrequencyMhz(cpu.BaseFrequencyMhz.HasValue ? cpu.BaseFrequencyMhz.Value : null);
                }, string.Empty),
                ("L1 / L2 / L3 缓存", () =>
                {
                    CpuHardwareInfo cpu = HardwareCpu();
                    return MetricFormatter.FormatBytes(cpu.L1CacheBytes) + " / " + MetricFormatter.FormatBytes(cpu.L2CacheBytes) + " / " + MetricFormatter.FormatBytes(cpu.L3CacheBytes);
                }, string.Empty),
                ("NUMA 节点", () => HardwareCpu().NumaNodes?.ToString(CultureInfo.InvariantCulture), string.Empty),
                ("虚拟化", () => HardwareCpu().VirtualizationEnabled is { } virt ? (virt ? "已启用" : "未启用") : "—", string.Empty)));

            CpuHardwareInfo cpuHardware = HardwareCpu();
            var instructionCard = new Div { Class = "wt-info-card" };
            instructionCard.Children.Add(new Text("指令集") { Class = "wt-info-title" });
            var chips = new Div { Class = "wt-chip-row" };
            if (cpuHardware.InstructionSets.Count == 0)
            {
                chips.Children.Add(new Text(CurrentHardware().CollectedAtUnixMs == 0 ? "正在读取…" : "—") { Class = "wt-chip" });
            }
            else
            {
                foreach (string set in cpuHardware.InstructionSets)
                {
                    chips.Children.Add(UiKit.Chip(set));
                }
            }

            instructionCard.Children.Add(chips);
            instructionCard.Children.Add(new Text("空闲状态（C-State）") { Class = "wt-info-title" });
            instructionCard.Children.Add(new Div
            {
                Class = "wt-kv",
                Children =
                [
                    UiKit.Kv("C1", MetricFormatter.FormatPercent(cpuHardware.C1IdlePercent)),
                    UiKit.Kv("C2", MetricFormatter.FormatPercent(cpuHardware.C2IdlePercent)),
                    UiKit.Kv("C3", MetricFormatter.FormatPercent(cpuHardware.C3IdlePercent)),
                ],
            });
            instructionCard.Children.Add(new Div
            {
                Class = "wt-notice-box",
                Children = [new Text("CPU 温度不可用：WinTask 不安装内核驱动或常驻服务，仅使用 Windows 标准性能接口。")],
            });
            grid.Children.Add(instructionCard);
        }

        private void BuildMemory(Div grid)
        {
            grid.Children.Add(DetailInfoCard("内存使用",
                ("物理总量", () => MetricFormatter.FormatBytes(CurrentSnapshot().System.Memory.TotalBytes.HasValue ? CurrentSnapshot().System.Memory.TotalBytes.Value : null), string.Empty),
                ("可用", () => MetricFormatter.FormatBytes(CurrentSnapshot().System.Memory.AvailableBytes.HasValue ? CurrentSnapshot().System.Memory.AvailableBytes.Value : null), string.Empty),
                ("使用中", () => MetricFormatter.FormatBytes(CurrentSnapshot().System.Memory.UsedBytes.HasValue ? CurrentSnapshot().System.Memory.UsedBytes.Value : null), string.Empty),
                ("已压缩", () => FormatCompressedBytes(CurrentSnapshot().System.Memory.CompressedBytes.HasValue ? CurrentSnapshot().System.Memory.CompressedBytes.Value : null), string.Empty),
                ("已提交 / 上限", () =>
                {
                    MemorySystemMetrics memory = CurrentSnapshot().System.Memory;
                    return MetricFormatter.FormatBytes(memory.CommitTotalBytes.HasValue ? memory.CommitTotalBytes.Value : null)
                        + " / "
                        + MetricFormatter.FormatBytes(memory.CommitLimitBytes.HasValue ? memory.CommitLimitBytes.Value : null);
                }, string.Empty),
                ("已缓存", () => MetricFormatter.FormatBytes(CurrentSnapshot().System.Memory.CachedBytes.HasValue ? CurrentSnapshot().System.Memory.CachedBytes.Value : null), string.Empty),
                ("分页缓冲池", () => MetricFormatter.FormatBytes(CurrentSnapshot().System.Memory.PagedPoolBytes.HasValue ? CurrentSnapshot().System.Memory.PagedPoolBytes.Value : null), string.Empty),
                ("非分页缓冲池", () => MetricFormatter.FormatBytes(CurrentSnapshot().System.Memory.NonPagedPoolBytes.HasValue ? CurrentSnapshot().System.Memory.NonPagedPoolBytes.Value : null), string.Empty),
                ("为硬件保留", () => CurrentSnapshot().System.Memory.HardwareReservedBytes.HasValue
                    ? MetricFormatter.FormatBytes(CurrentSnapshot().System.Memory.HardwareReservedBytes.Value)
                    : (CurrentHardware().Memory.HardwareReservedBytes is { } hr ? MetricFormatter.FormatBytes(hr) : null), string.Empty)));

            MemoryHardwareInfo memoryHardware = HardwareMemory();
            var slotsCard = new Div { Class = "wt-info-card" };
            slotsCard.Children.Add(new Text("SMBIOS 内存插槽") { Class = "wt-info-title" });
            if (memoryHardware.Modules.Count == 0)
            {
                slotsCard.Children.Add(new Text(CurrentHardwareLoading() || CurrentHardware().CollectedAtUnixMs == 0 ? "正在读取…" : "— 无法读取 SMBIOS 内存插槽信息") { Class = "wt-notice-box" });
            }
            else
            {
                foreach (MemoryModuleInfo module in memoryHardware.Modules)
                {
                    slotsCard.Children.Add(new Div
                    {
                        Class = "wt-kv",
                        Children =
                        [
                            UiKit.Kv("插槽", module.Slot ?? "—"),
                            UiKit.Kv("容量", MetricFormatter.FormatBytes(module.CapacityBytes)),
                            UiKit.Kv("配置 / 最高速率", (module.ConfiguredSpeedMhz is { } c ? c.ToString(CultureInfo.InvariantCulture) + " MT/s" : "—") + " / " + (module.MaxSpeedMhz is { } m ? m.ToString(CultureInfo.InvariantCulture) + " MT/s" : "—")),
                            UiKit.Kv("Rank / 位宽", (module.Rank is { } r ? "Rank " + r.ToString(CultureInfo.InvariantCulture) : "—") + " / " + (module.DataWidthBits is { } dw ? dw.ToString(CultureInfo.InvariantCulture) + " bit" : "—")),
                            UiKit.Kv("电压", module.VoltageMillivolts is { } v ? (v / 1000d).ToString("0.00", CultureInfo.InvariantCulture) + " V" : "—"),
                            UiKit.Kv("类型 / 外形", (module.MemoryType ?? "—") + " / " + (module.FormFactor ?? "—")),
                            UiKit.Kv("制造商 / 型号", (module.Manufacturer ?? "—") + " / " + (module.PartNumber ?? "—")),
                            UiKit.Kv("序列号", Model is null ? module.SerialNumber : SensitiveDisplay.Text(Model, module.SerialNumber), "mono"),
                        ],
                    });
                }
            }

            slotsCard.Children.Add(new Div
            {
                Class = "wt-notice-box",
                Children = [new Text("内存时序与温度需要内核传感器支持；关闭“显示敏感信息”时，序列号等字段统一显示为“已脱敏”。")],
            });
            grid.Children.Add(slotsCard);
        }

        private void BuildDisk(Div grid, AppModel model)
        {
            DiskHardwareInfo? hardwareDisk = HardwareDisk();
            SmartHealthInfo? smart = hardwareDisk?.Smart;
            var healthCard = new Div { Class = "wt-info-card" };
            healthCard.Children.Add(new Text("健康状态") { Class = "wt-info-title" });
            healthCard.Children.Add(new Div
            {
                Class = "wt-health-grid",
                Children =
                [
                    DetailHealthCard("健康状态", () => HardwareDisk()?.HealthStatus ?? "—"),
                    DetailHealthCard("剩余寿命", () => HardwareDisk()?.Smart?.RemainingLifePercent is { } life ? life.ToString("0", CultureInfo.InvariantCulture) + "%" : "—"),
                    DetailHealthCard("温度", () => MetricFormatter.FormatTemperature(HardwareDisk()?.Smart?.TemperatureCelsius)),
                    DetailHealthCard("可用备用空间", () => HardwareDisk()?.Smart?.AvailableSparePercent is { } spare ? spare.ToString("0", CultureInfo.InvariantCulture) + "%" : "—"),
                ],
            });
            if (!string.IsNullOrEmpty(smart?.UnavailableReason))
            {
                healthCard.Children.Add(new Div { Class = "wt-notice-box", Children = [new Text(smart!.UnavailableReason!)] });
            }

            grid.Children.Add(healthCard);
            grid.Children.Add(DetailInfoCard("设备与累计数据",
                ("型号", () => HardwareDisk()?.Model ?? LiveDisk()?.Model, string.Empty),
                ("固件", () => HardwareDisk()?.Firmware, string.Empty),
                ("序列号", () => Sensitive(HardwareDisk()?.SerialNumber), string.Empty),
                ("接口", () => HardwareDisk()?.BusType ?? LiveDisk()?.MediaType, string.Empty),
                ("容量 / 可用", () =>
                {
                    DiskDeviceMetrics? live = LiveDisk();
                    DiskHardwareInfo? disk = HardwareDisk();
                    return MetricFormatter.FormatBytes(live?.CapacityBytes ?? disk?.CapacityBytes)
                        + " / "
                        + MetricFormatter.FormatBytes(live?.FreeBytes);
                }, string.Empty),
                ("卷", () =>
                {
                    DiskHardwareInfo? disk = HardwareDisk();
                    DiskDeviceMetrics? live = LiveDisk();
                    string volumes = disk?.Volumes.Count > 0 ? string.Join(" ", disk.Volumes) : live?.MountPoint ?? "—";
                    return Sensitive(volumes);
                }, string.Empty),
                ("系统磁盘 / 页面文件", () =>
                {
                    DiskDeviceMetrics? live = LiveDisk();
                    DiskHardwareInfo? disk = HardwareDisk();
                    return (live?.IsSystemDisk == true || disk?.IsSystemDisk == true ? "系统盘" : "非系统盘")
                        + " / "
                        + (live?.HasPageFile == true || disk?.HasPageFile == true ? "有页面文件" : "无页面文件");
                }, string.Empty),
                ("累计读取", () => MetricFormatter.FormatBytes(HardwareDisk()?.Smart?.DataReadBytes), string.Empty),
                ("累计写入", () => MetricFormatter.FormatBytes(HardwareDisk()?.Smart?.DataWrittenBytes), string.Empty),
                ("通电时间", () => HardwareDisk()?.Smart?.PowerOnHours is { } hours ? hours.ToString("N0", CultureInfo.InvariantCulture) + " 小时" : "—", string.Empty),
                ("不安全关机 / 介质错误", () =>
                {
                    SmartHealthInfo? currentSmart = HardwareDisk()?.Smart;
                    return (currentSmart?.UnsafeShutdowns?.ToString(CultureInfo.InvariantCulture) ?? "—") + " / " + (currentSmart?.MediaErrors?.ToString(CultureInfo.InvariantCulture) ?? "—");
                }, string.Empty)));

            bool smartHex = SmartHex;
            var smartCard = new Div { Class = "wt-info-card" };
            var smartHead = new Div
            {
                Class = "wt-toolbar",
                Children =
                [
                    new Text("SMART 属性表") { Class = "wt-info-title" },
                    new Div { Class = "wt-toolbar-spacer" },
                    UiKit.Button("十进制", () => model.SetSmartHex(false), "small " + (smartHex ? "ghost" : "primary")),
                    UiKit.Button("十六进制", () => model.SetSmartHex(true), "small " + (smartHex ? "primary" : "ghost")),
                    UiKit.Button("刷新", () => _ = model.EnsureHardwareAsync(forceRefresh: true, includeDetails: true), "ghost small"),
                ],
            };
            smartCard.Children.Add(smartHead);
            SmartHealthInfo? smartNow = HardwareDisk()?.Smart;
            if (smartNow is null || smartNow.Attributes.Count == 0)
            {
                smartCard.Children.Add(new Text(CurrentHardwareLoading() || CurrentHardware().CollectedAtUnixMs == 0 ? "正在读取…" : "— 当前设备未提供 SMART 属性") { Class = "wt-notice-box" });
            }
            else
            {
                var list = new Div { Class = "wt-kv" };
                foreach (SmartAttribute attribute in smartNow.Attributes)
                {
                    string raw = smartHex
                        ? "0x" + attribute.RawValue.ToString("X", CultureInfo.InvariantCulture)
                        : attribute.RawValue.ToString(CultureInfo.InvariantCulture);
                    list.Children.Add(UiKit.Kv(string.Create(CultureInfo.InvariantCulture, $"{attribute.Id} {attribute.Name}"), raw + (attribute.Status is null ? string.Empty : " · " + attribute.Status)));
                }

                smartCard.Children.Add(list);
            }

            grid.Children.Add(smartCard);
        }

        private void BuildNetwork(Div grid)
        {
            grid.Children.Add(DetailInfoCard("适配器信息",
                ("名称", () => LiveAdapter()?.Name ?? HardwareAdapter()?.Name, string.Empty),
                ("描述", () => LiveAdapter()?.Description ?? HardwareAdapter()?.Description, string.Empty),
                ("类型", () =>
                {
                    NetworkAdapterMetrics? live = LiveAdapter();
                    AdapterHardwareInfo? adapter = HardwareAdapter();
                    return (live?.AdapterType ?? adapter?.AdapterType ?? "—")
                        + ((live?.IsVirtual ?? adapter?.IsVirtual) == true ? "（虚拟适配器）" : string.Empty);
                }, string.Empty),
                ("链路速度", () => FormatLinkSpeed(LiveAdapter()?.LinkSpeedBitsPerSecond ?? HardwareAdapter()?.LinkSpeedBitsPerSecond ?? 0), string.Empty),
                ("IPv4", () => Sensitive(LiveAdapter()?.Ipv4 ?? HardwareAdapter()?.Ipv4), string.Empty),
                ("IPv6", () => Sensitive(LiveAdapter()?.Ipv6 ?? HardwareAdapter()?.Ipv6), string.Empty),
                ("物理地址", () => Sensitive(LiveAdapter()?.MacAddress ?? HardwareAdapter()?.MacAddress), string.Empty),
                ("MTU", () => (LiveAdapter()?.Mtu ?? HardwareAdapter()?.Mtu) is { } mtu and > 0 ? mtu.ToString(CultureInfo.InvariantCulture) : "—", string.Empty),
                ("驱动版本", () => LiveAdapter()?.DriverVersion ?? HardwareAdapter()?.DriverVersion, string.Empty),
                ("驱动日期", () => LiveAdapter()?.DriverDate ?? HardwareAdapter()?.DriverDate, string.Empty)));
            grid.Children.Add(DetailInfoCard("流量统计",
                ("发送速率", () => MetricFormatter.FormatNetworkRate(LiveAdapter() is { } live && live.SendMbps.HasValue ? live.SendMbps.Value : (double?)null), string.Empty),
                ("接收速率", () => MetricFormatter.FormatNetworkRate(LiveAdapter() is { } live && live.ReceiveMbps.HasValue ? live.ReceiveMbps.Value : (double?)null), string.Empty),
                ("发送速度", () => MetricFormatter.FormatNetworkByteRate(LiveAdapter() is { } live && live.SendMbps.HasValue ? live.SendMbps.Value : (double?)null), string.Empty),
                ("接收速度", () => MetricFormatter.FormatNetworkByteRate(LiveAdapter() is { } live && live.ReceiveMbps.HasValue ? live.ReceiveMbps.Value : (double?)null), string.Empty),
                ("会话累计发送", () => HardwareAdapter() is { } adapter ? MetricFormatter.FormatBytes(adapter.TotalSentBytes) : null, string.Empty),
                ("会话累计接收", () => HardwareAdapter() is { } adapter ? MetricFormatter.FormatBytes(adapter.TotalReceivedBytes) : null, string.Empty),
                ("连接状态", () => (LiveAdapter()?.IsUp ?? HardwareAdapter()?.IsUp) == true ? "已连接" : "未连接", string.Empty)));
        }

        private void BuildGpu(Div grid)
        {
            grid.Children.Add(DetailInfoCard("GPU 信息",
                ("型号", () => LiveGpu()?.Name ?? HardwareGpu()?.Name, string.Empty),
                ("类型", () =>
                {
                    GpuAdapterMetrics? live = LiveGpu();
                    GpuHardwareInfo? gpu = HardwareGpu();
                    return (live?.IsSoftware ?? gpu?.IsSoftware) == true ? "软件渲染（WARP）" : "硬件 GPU";
                }, string.Empty),
                ("驱动版本 / 日期", () =>
                {
                    GpuAdapterMetrics? live = LiveGpu();
                    GpuHardwareInfo? gpu = HardwareGpu();
                    return (gpu?.DriverVersion ?? live?.DriverVersion ?? "—") + " / " + (gpu?.DriverDate ?? "—");
                }, string.Empty),
                ("专用显存", () =>
                {
                    GpuAdapterMetrics? live = LiveGpu();
                    GpuHardwareInfo? gpu = HardwareGpu();
                    long reserved = Math.Max(0L, gpu?.HardwareReservedBytes ?? 0L);
                    long dedicatedTotal = (live?.DedicatedMemoryBytes ?? 0) + reserved;
                    return MetricFormatter.FormatBytes(dedicatedTotal > 0 ? dedicatedTotal : null);
                }, string.Empty),
                ("为硬件保留的内存", () => HardwareGpu()?.HardwareReservedBytes is { } reservedBytes ? MetricFormatter.FormatBytes(reservedBytes) : MetricFormatter.NotAvailable, string.Empty),
                ("共享显存", () =>
                {
                    GpuAdapterMetrics? live = LiveGpu();
                    GpuHardwareInfo? gpu = HardwareGpu();
                    return MetricFormatter.FormatBytes(live?.SharedMemoryBytes ?? gpu?.SharedMemoryBytes);
                }, string.Empty),
                ("DirectX 版本", () => HardwareGpu()?.DirectXVersion, string.Empty),
                ("物理位置", () => FormatGpuLocation(HardwareGpu()), string.Empty),
                ("温度（标准 API）", () => LiveGpu() is { } live && live.TemperatureCelsius.HasValue ? MetricFormatter.FormatTemperature(live.TemperatureCelsius.Value) : MetricFormatter.NotAvailable, string.Empty),
                ("核心 / 显存频率", () =>
                {
                    GpuAdapterMetrics? live = LiveGpu();
                    return MetricFormatter.FormatFrequencyMhz(live is not null && live.CoreClockMhz.HasValue ? live.CoreClockMhz.Value : (double?)null)
                        + " / "
                        + MetricFormatter.FormatFrequencyMhz(live is not null && live.MemoryClockMhz.HasValue ? live.MemoryClockMhz.Value : (double?)null);
                }, string.Empty)));

            GpuAdapterMetrics? gpuNow = LiveGpu();
            var engineCard = new Div { Class = "wt-info-card" };
            engineCard.Children.Add(new Text("引擎利用率") { Class = "wt-info-title" });
            if (gpuNow is null || gpuNow.Engines.Count == 0)
            {
                engineCard.Children.Add(new Text("— 当前无 GPU 引擎计数器数据（需要 WDDM 2.0+ 驱动与 PDH GPU 计数器）") { Class = "wt-notice-box" });
            }
            else
            {
                var engineList = new Div { Class = "wt-kv" };
                for (int i = 0; i < gpuNow.Engines.Count; i++)
                {
                    string engineType = gpuNow.Engines[i].EngineType;
                    engineList.Children.Add(new Div
                    {
                        Class = "wt-kv-row",
                        Children =
                        [
                            new Text(engineType) { Class = "wt-kv-key" },
                            DetailText(() =>
                            {
                                GpuAdapterMetrics? live = LiveGpu();
                                if (live is not null)
                                {
                                    for (int e = 0; e < live.Engines.Count; e++)
                                    {
                                        if (string.Equals(live.Engines[e].EngineType, engineType, StringComparison.Ordinal))
                                        {
                                            return MetricFormatter.FormatPercent(live.Engines[e].UtilizationPercent);
                                        }
                                    }
                                }

                                return MetricFormatter.NotAvailable;
                            }, "wt-kv-value"),
                        ],
                    });
                }

                engineCard.Children.Add(engineList);
            }

            engineCard.Children.Add(new Div
            {
                Class = "wt-notice-box",
                Children = [new Text("GPU 功耗需要厂商私有 SDK；系统未提供温度或频率时显示 —。")],
            });
            grid.Children.Add(engineCard);
        }

        private void BuildBattery(Div grid)
        {
            grid.Children.Add(DetailInfoCard("电池详情",
                ("制造商 / 型号", () =>
                {
                    BatteryMetrics battery = MergeBattery(CurrentSnapshot().System.Battery, CurrentHardware().Battery);
                    BatteryHardwareInfo hardware = CurrentHardware().Battery;
                    return (battery.Manufacturer ?? hardware.Manufacturer ?? "—") + " / " + (battery.Model ?? hardware.Model ?? "—");
                }, string.Empty),
                ("序列号", () =>
                {
                    BatteryMetrics battery = MergeBattery(CurrentSnapshot().System.Battery, CurrentHardware().Battery);
                    return Sensitive(battery.SerialNumber ?? CurrentHardware().Battery.SerialNumber);
                }, string.Empty),
                ("化学成分", () =>
                {
                    BatteryMetrics battery = MergeBattery(CurrentSnapshot().System.Battery, CurrentHardware().Battery);
                    return battery.Chemistry ?? CurrentHardware().Battery.Chemistry;
                }, string.Empty),
                ("状态", () =>
                {
                    BatteryMetrics battery = MergeBattery(CurrentSnapshot().System.Battery, CurrentHardware().Battery);
                    return battery.OnAcPower == true ? "已接通电源" : battery.IsCharging == true ? "正在充电" : "使用电池";
                }, string.Empty),
                ("当前电量", () =>
                {
                    BatteryMetrics battery = MergeBattery(CurrentSnapshot().System.Battery, CurrentHardware().Battery);
                    return MetricFormatter.FormatPercent(battery.ChargePercent.HasValue ? battery.ChargePercent.Value : null);
                }, string.Empty),
                ("当前 / 完全充电 / 设计容量", () =>
                {
                    BatteryMetrics battery = MergeBattery(CurrentSnapshot().System.Battery, CurrentHardware().Battery);
                    return MetricFormatter.FormatWh(battery.CurrentCapacityMwh.HasValue ? battery.CurrentCapacityMwh.Value : null)
                        + " / "
                        + MetricFormatter.FormatWh(battery.FullChargeCapacityMwh.HasValue ? battery.FullChargeCapacityMwh.Value : null)
                        + " / "
                        + MetricFormatter.FormatWh(battery.DesignCapacityMwh.HasValue ? battery.DesignCapacityMwh.Value : null);
                }, string.Empty),
                ("健康度", () =>
                {
                    BatteryMetrics battery = MergeBattery(CurrentSnapshot().System.Battery, CurrentHardware().Battery);
                    return MetricFormatter.FormatPercent(battery.HealthPercent.HasValue ? battery.HealthPercent.Value : null);
                }, string.Empty),
                ("循环次数", () =>
                {
                    BatteryMetrics battery = MergeBattery(CurrentSnapshot().System.Battery, CurrentHardware().Battery);
                    return battery.CycleCount.HasValue ? battery.CycleCount.Value.ToString(CultureInfo.InvariantCulture) : "—";
                }, string.Empty),
                ("电压", () =>
                {
                    BatteryMetrics battery = MergeBattery(CurrentSnapshot().System.Battery, CurrentHardware().Battery);
                    return battery.VoltageVolts.HasValue ? battery.VoltageVolts.Value.ToString("0.00", CultureInfo.InvariantCulture) + " V" : "—";
                }, string.Empty),
                ("放电功率（估算）", () =>
                {
                    BatteryMetrics battery = MergeBattery(CurrentSnapshot().System.Battery, CurrentHardware().Battery);
                    return battery.DischargePowerWatts.HasValue ? MetricFormatter.FormatWatts(battery.DischargePowerWatts.Value) + "（电压 × 电流估算）" : "—";
                }, string.Empty),
                ("预计剩余时间", () =>
                {
                    BatteryMetrics battery = MergeBattery(CurrentSnapshot().System.Battery, CurrentHardware().Battery);
                    return battery.EstimatedRemainingMinutes.HasValue ? battery.EstimatedRemainingMinutes.Value.ToString(CultureInfo.InvariantCulture) + " 分钟" : "—";
                }, string.Empty),
                ("设备路径", () =>
                {
                    BatteryMetrics battery = MergeBattery(CurrentSnapshot().System.Battery, CurrentHardware().Battery);
                    return Sensitive(battery.DevicePath ?? CurrentHardware().Battery.DevicePath);
                }, string.Empty)));
            grid.Children.Add(new Div
            {
                Class = "wt-notice-box",
                Children = [new Text("放电功率由电压 × 电流计算，标注为估算值；设备未提供循环次数时显示 —。")],
            });
        }

        private void BuildNpu(Div grid)
        {
            grid.Children.Add(DetailInfoCard("NPU",
                ("名称", () => CurrentSnapshot().System.Npu.Name, string.Empty),
                ("最忙引擎", () => CurrentSnapshot().System.Npu.EngineName, string.Empty),
                ("利用率", () => MetricFormatter.FormatPercent(CurrentSnapshot().System.Npu.UtilizationPercent.HasValue ? CurrentSnapshot().System.Npu.UtilizationPercent.Value : null), string.Empty),
                ("内存", () => MetricFormatter.FormatBytes(CurrentSnapshot().System.Npu.MemoryUsedBytes.HasValue ? CurrentSnapshot().System.Npu.MemoryUsedBytes.Value : null), string.Empty),
                ("数据来源", () => "Windows NPU 性能计数器（能力探测）", string.Empty)));
        }
    }

    private static readonly PerformanceResource s_fallbackResource =
        new("cpu", PerformanceResourceKind.Cpu, "C", "CPU", "—", "—", null, 100, [], [], null, 0, 0);

    private Text LiveText(Func<SnapshotView, PerformanceResource, string> selector, string? className = null)
    {
        Text text = Text.Bind(() =>
        {
            _ = _liveRevision.Value;
            PerformanceResource current = _liveCurrent ?? s_fallbackResource;
            return Loc.T(selector(_liveSnapshot, current));
        });
        if (!string.IsNullOrEmpty(className))
        {
            text.Class = className;
        }

        return text;
    }

    private Text LiveResourceText(string resourceId, Func<PerformanceResource, string> selector, string? className = null)
    {
        Text text = Text.Bind(() =>
        {
            _ = _liveRevision.Value;
            return _liveResourcesById.TryGetValue(resourceId, out PerformanceResource? live)
                ? Loc.T(selector(live))
                : string.Empty;
        });
        if (!string.IsNullOrEmpty(className))
        {
            text.Class = className;
        }

        return text;
    }

    private Node LiveRegion(Func<Node> content, Func<string>? signature = null, Action? refresh = null) => new LiveRegionHost
    {
        Revision = _liveRevision,
        Content = content,
        Signature = signature,
        Refresh = refresh,
        Language = Model?.Settings.Language.Preference ?? LanguagePreference.SimplifiedChinese,
    };

    private double ResolveLiveMax(string resourceId, double fallback) =>
        _liveResourcesById.TryGetValue(resourceId, out PerformanceResource? live) ? live.ChartMax : fallback;

    private PerformanceResource ResolveLiveResource(string resourceId, PerformanceResource fallback) =>
        _liveResourcesById.TryGetValue(resourceId, out PerformanceResource? live) ? live : fallback;

    private sealed class LiveRegionHost : Component
    {
        private Node? _cachedNode;
        private string? _cachedSignature;

        public State<int>? Revision { get; set; }

        public Func<Node>? Content { get; set; }

        public Func<string>? Signature { get; set; }

        public Action? Refresh { get; set; }

        public LanguagePreference Language { get; set; }

        protected override Node Build()
        {
            if (Revision is not null)
            {
                _ = Revision.Value;
            }

            Loc.Use(Language);
            if (Signature is not null)
            {
                string signature = Signature();
                if (_cachedNode is not null && string.Equals(signature, _cachedSignature, StringComparison.Ordinal))
                {
                    Refresh?.Invoke();
                    return _cachedNode;
                }

                Node rebuilt = Loc.Apply(Content!.Invoke());
                _cachedNode = rebuilt;
                _cachedSignature = signature;
                return rebuilt;
            }

            return Loc.Apply(Content!.Invoke());
        }

        protected override bool PropsEqual(Component other) => false;

        protected override void AdoptProps(Component other)
        {
            if (other is not LiveRegionHost region)
            {
                return;
            }

            Revision = region.Revision;
            Content = region.Content;
            Signature = region.Signature;
            Refresh = region.Refresh;
            Language = region.Language;
        }
    }

    private Node BuildSidebar(AppModel model, List<PerformanceResource> resources, int activeIndex)
    {
        _resourceItemRefs.Clear();
        bool dark = ShellPage.ResolveDark(model, model.Ui.Peek());
        var list = new Div { Class = "wt-res-list", AriaLabel = "资源列表" };
        for (int i = 0; i < resources.Count; i++)
        {
            PerformanceResource resource = resources[i];
            string resourceId = resource.Id;
            int captured = i;
            string color = ResourceColor(resource.Kind);
            bool network = resource.Kind == PerformanceResourceKind.Network;
            IReadOnlyList<double?>? seriesB = network && resource.SeriesB.Count > 0 ? resource.SeriesB : null;
            string displayTitle = ResourceDisplayTitle(resource);
            var itemRef = new Ref<Element>();
            _resourceItemRefs.Add(itemRef);
            BuildSidebarItemTexts(resource, out string itemAria, out string itemTitle);

            var item = new Div
            {
                Class = "wt-res-item " + ResourceClass(resource.Kind) + (i == activeIndex ? " active" : string.Empty) + (i == _dragResourceIndex && _dragResourceActive ? " dragging" : string.Empty),
                Ref = itemRef,
                Role = Role.Button,
                TabIndex = 0,
                AriaLabel = itemAria,
                OnClick = e =>
                {
                    e.StopPropagation();
                    if (_suppressResourceClick)
                    {
                        _suppressResourceClick = false;
                        return;
                    }

                    model.SelectResource(captured);
                },
                OnPointerDown = e => OnResourcePointerDown(e, captured),
                OnPointerMove = e => OnResourcePointerMove(e, resources),
                OnPointerUp = e => OnResourcePointerUp(e, resources, activeIndex, cancel: false),
                OnPointerCancel = e => OnResourcePointerUp(e, resources, activeIndex, cancel: true),
                OnKeyDown = e =>
                {
                    if (e.Key is "Enter" or " ")
                    {
                        e.PreventDefault();
                        model.SelectResource(captured);
                        return;
                    }

                    if ((e.Modifiers & KeyModifiers.Alt) != 0 && e.Key is "ArrowUp" or "ArrowDown")
                    {
                        int target = Math.Clamp(captured + (e.Key == "ArrowUp" ? -1 : 1), 0, resources.Count - 1);
                        if (target != captured)
                        {
                            e.PreventDefault();
                            CommitResourceMove(model, resources, activeIndex, captured, target);
                        }
                    }
                },
                Children =
                [
                    resource.Kind == PerformanceResourceKind.Bluetooth
                        ? new Div
                        {
                            Class = "wt-res-bt-tile",
                            Children = [UiKit.Icon(WtIcons.Bluetooth, 22)],
                        }
                        : new Div
                        {
                            Class = "wt-res-chart",
                            Children =
                            [
                                new MiniChartView
                                {
                                    SeriesA = resource.SeriesA,
                                    SeriesB = seriesB,
                                    Max = resource.ChartMax,
                                    MaxProvider = () => ResolveLiveMax(resourceId, resource.ChartMax),
                                    ColorA = network ? "#3b82f6" : color,
                                    ColorB = network ? "#f59e0b" : null,
                                    Width = 88,
                                    Height = 50,
                                    Dark = dark,
                                    LiveRevision = _liveRevision,
                                },
                            ],
                        },
                    new Div
                    {
                        Class = "wt-res-text",
                        Children =
                        [
                            new Div
                            {
                                Class = "wt-res-top",
                                Children =
                                [
                                    new Text(displayTitle) { Class = "wt-res-name" },
                                    LiveResourceText(resourceId, static live => live.ValueText, "wt-res-value"),
                                ],
                            },
                            LiveResourceText(resourceId, static live => live.Subtitle, "wt-res-sub"),
                        ],
                    },
                ],
            };
            item.Attributes["title"] = itemTitle;
            _liveUpdaters.Add(() =>
            {
                if (itemRef.Current is not { } element || !_liveResourcesById.TryGetValue(resourceId, out PerformanceResource? live))
                {
                    return;
                }

                BuildSidebarItemTexts(live, out string liveAria, out string liveTitle);
                element.SetAttributeOverride("aria-label", liveAria);
                element.SetAttributeOverride("title", liveTitle);
            });
            list.Children.Add(item);
        }

        return new Div
        {
            Class = "wt-perf-side",
            Ref = _sidebarRef,
            Style = _sidebarSplitter.DraggingValue is { } draggingSide
                ? string.Create(CultureInfo.InvariantCulture, $"--wt-perf-side-w:{draggingSide:0.#}px;")
                : string.Empty,
            Children = [list],
        };
    }

    private static string ResourceDisplayTitle(PerformanceResource resource) =>
        resource.Kind == PerformanceResourceKind.Gpu && !string.IsNullOrWhiteSpace(resource.ModelName)
            ? resource.ModelName!
            : resource.Title;

    private static void BuildSidebarItemTexts(PerformanceResource resource, out string itemAria, out string itemTitle)
    {
        string localizedTitle = Loc.T(ResourceDisplayTitle(resource));
        string localizedValue = Loc.T(resource.ValueText);
        itemAria = localizedTitle + " " + localizedValue + (Loc.IsEnglish ? ", " : "，") + Loc.T("可拖动调整顺序");
        itemTitle = localizedTitle + " · " + localizedValue + "\n" + Loc.T("拖动调整顺序");
        if (resource.Kind == PerformanceResourceKind.Cpu)
        {
            string frequencyTip = Loc.T(CpuFrequencyTooltipText);
            itemAria = localizedTitle + " " + localizedValue
                + (Loc.IsEnglish ? ", " : "，") + Loc.T(resource.Subtitle)
                + (Loc.IsEnglish ? ", " : "，") + frequencyTip
                + (Loc.IsEnglish ? ", " : "，") + Loc.T("可拖动调整顺序");
            itemTitle = localizedTitle + " · " + localizedValue + "\n" + Loc.T(resource.Subtitle) + " · " + frequencyTip + "\n" + Loc.T("拖动调整顺序");
        }
    }

    private void OnResourcePointerDown(PointerEvent e, int index)
    {
        if (e.Button != PointerButtons.Left || Model is null)
        {
            return;
        }

        _dragResourceIndex = index;
        _dragResourcePointerId = e.PointerId;
        _dragResourceStartY = e.Position.Y;
        _dragResourceActive = false;
        _dragResourceInsertIndex = -1;
        _dragResourceLastDelta = 0;
        _suppressResourceClick = false;
        _resourceRects.Clear();
        for (int i = 0; i < _resourceItemRefs.Count; i++)
        {
            if (_resourceItemRefs[i].Current is { } element)
            {
                _resourceRects.Add(element.GetBoundingClientRect());
            }
        }

        _dragResourceSlotStep = index >= 0 && index < _resourceRects.Count ? _resourceRects[index].Height + 5 : 0;

        _dragResourceCaptureTarget = e.CurrentTarget;
        _dragResourceCaptureTarget?.SetPointerCapture(e.PointerId);
    }

    private void OnResourcePointerMove(PointerEvent e, List<PerformanceResource> resources)
    {
        if (_dragResourceIndex < 0 || e.PointerId != _dragResourcePointerId)
        {
            return;
        }

        double delta = e.Position.Y - _dragResourceStartY;
        if (!_dragResourceActive)
        {
            if (Math.Abs(delta) < 3)
            {
                return;
            }

            _dragResourceActive = true;
            _suppressResourceClick = true;
            if (CurrentResourceItem(_dragResourceIndex) is { } source)
            {
                ApplyResourceDragLift(source);
            }
        }

        e.PreventDefault();
        _dragResourceLastDelta = delta;
        if (CurrentResourceItem(_dragResourceIndex) is { } dragged)
        {
            VisualProps props = VisualProps.Identity;
            props.TranslateY = (float)delta;
            dragged.SetVisualOverride(in props);
        }

        int insert = resources.Count;
        int count = Math.Min(resources.Count, _resourceRects.Count);
        for (int i = 0; i < count; i++)
        {
            Rect rect = _resourceRects[i];
            if (e.Position.Y < rect.Top + rect.Height / 2)
            {
                insert = i;
                break;
            }
        }

        if (insert == _dragResourceInsertIndex)
        {
            return;
        }

        _dragResourceInsertIndex = insert;
        ApplyResourceSiblingOffsets(_dragResourceIndex, insert, _dragResourceSlotStep);
    }

    private Element? CurrentResourceItem(int index) =>
        index >= 0 && index < _resourceItemRefs.Count ? _resourceItemRefs[index].Current : null;

    private static void ApplyResourceDragLift(Element source)
    {
        source.SetStyleOverride("opacity", "1");
        source.SetStyleOverride("background", "var(--wt-card)");
        source.SetStyleOverride("box-shadow", "var(--wt-shadow-lift)");
        source.SetStyleOverride("z-index", "20");
        source.SetStyleOverride("position", "relative");
        source.SetStyleOverride("transition", "none");
        source.SetStyleOverride("cursor", "grabbing");
    }

    private void ReapplyResourceDragVisuals()
    {
        if (_dragResourceIndex < 0 || CurrentResourceItem(_dragResourceIndex) is not { } source)
        {
            return;
        }

        if (_dragResourcePointerId != 0 && !ReferenceEquals(_dragResourceCaptureTarget, source))
        {
            _dragResourceCaptureTarget = source;
            source.SetPointerCapture(_dragResourcePointerId);
        }

        if (!_dragResourceActive)
        {
            return;
        }

        ApplyResourceDragLift(source);
        VisualProps props = VisualProps.Identity;
        props.TranslateY = (float)_dragResourceLastDelta;
        source.SetVisualOverride(in props);
        ApplyResourceSiblingOffsets(_dragResourceIndex, _dragResourceInsertIndex, _dragResourceSlotStep, animate: false);
    }

    private void ApplyResourceSiblingOffsets(int from, int insert, double slotStep, bool animate = true)
    {
        if (slotStep <= 0)
        {
            return;
        }

        for (int i = 0; i < _resourceItemRefs.Count; i++)
        {
            if (i == from || CurrentResourceItem(i) is not { } element)
            {
                continue;
            }

            double offset = 0;
            if (insert > from && i > from && i < insert)
            {
                offset = -slotStep;
            }
            else if (insert < from && i >= insert && i < from)
            {
                offset = slotStep;
            }

            bool allowAnimate = animate && Model?.Settings.Appearance.ReduceMotion != true;
            element.SetStyleOverride("transition", allowAnimate ? null : "none");
            element.SetStyleOverride(
                "transform",
                Math.Abs(offset) < 0.01
                    ? null
                    : string.Create(CultureInfo.InvariantCulture, $"translateY({offset:0.##}px)"));
        }
    }

    private void OnResourcePointerUp(PointerEvent e, List<PerformanceResource> resources, int activeIndex, bool cancel)
    {
        if (_dragResourceIndex < 0 || e.PointerId != _dragResourcePointerId)
        {
            return;
        }

        _dragResourceCaptureTarget?.ReleasePointerCapture(e.PointerId);
        _dragResourceCaptureTarget = null;
        int from = _dragResourceIndex;
        int insert = _dragResourceInsertIndex;
        bool active = _dragResourceActive;
        double delta = _dragResourceLastDelta;
        double slotStep = _dragResourceSlotStep;
        Dictionary<string, double>? oldTops = null;
        if (!cancel && active && insert >= 0 && Model is not null)
        {
            oldTops = new Dictionary<string, double>(resources.Count);
            for (int i = 0; i < resources.Count; i++)
            {
                if (CurrentResourceItem(i) is { IsAttached: true } element)
                {
                    oldTops[resources[i].Id] = element.GetBoundingClientRect().Top;
                    continue;
                }

                double top = i < _resourceRects.Count ? _resourceRects[i].Top : 0;
                if (i == from)
                {
                    top += delta;
                }
                else if (insert > from && i > from && i < insert)
                {
                    top -= slotStep;
                }
                else if (insert < from && i >= insert && i < from)
                {
                    top += slotStep;
                }

                oldTops[resources[i].Id] = top;
            }
        }

        ClearResourceDragVisuals();
        _dragResourceIndex = -1;
        _dragResourcePointerId = 0;
        _dragResourceActive = false;
        _dragResourceInsertIndex = -1;
        if (cancel || !active || insert < 0 || Model is null)
        {
            return;
        }

        int newIndex = insert > from ? insert - 1 : insert;
        List<string>? order = CommitResourceMove(Model, resources, activeIndex, from, newIndex);
        if (order is not null && oldTops is not null && Model.Settings.Appearance.ReduceMotion is false)
        {
            Root?.RequestAfterLayout(() => PlayResourceSettle(oldTops, order));
        }
    }

    private void PlayResourceSettle(Dictionary<string, double> oldTops, List<string> order)
    {
        if (!IsMounted)
        {
            return;
        }

        var pending = new List<Element>(order.Count);
        int count = Math.Min(order.Count, _resourceItemRefs.Count);
        for (int i = 0; i < count; i++)
        {
            if (_resourceItemRefs[i].Current is not { IsAttached: true } element
                || !oldTops.TryGetValue(order[i], out double oldTop))
            {
                continue;
            }

            double dy = oldTop - element.GetBoundingClientRect().Top;
            if (Math.Abs(dy) < 0.5)
            {
                continue;
            }

            element.SetStyleOverride("transition", "none");
            element.SetStyleOverride("transform", string.Create(CultureInfo.InvariantCulture, $"translateY({dy:0.##}px)"));
            pending.Add(element);
        }

        if (pending.Count == 0)
        {
            return;
        }

        Root?.RequestAfterLayout(() =>
        {
            if (!IsMounted)
            {
                return;
            }

            foreach (Element element in pending)
            {
                element.SetStyleOverride("transition", null);
                element.SetStyleOverride("transform", null);
            }
        });
    }

    private void ClearResourceDragVisuals()
    {
        for (int i = 0; i < _resourceItemRefs.Count; i++)
        {
            if (_resourceItemRefs[i].Current is { } element)
            {
                element.ClearVisualOverride();
                element.SetStyleOverride("transform", null);
                element.SetStyleOverride("transition", null);
                element.SetStyleOverride("opacity", null);
                element.SetStyleOverride("background", null);
                element.SetStyleOverride("box-shadow", null);
                element.SetStyleOverride("z-index", null);
                element.SetStyleOverride("position", null);
                element.SetStyleOverride("cursor", null);
            }
        }

        _resourceRects.Clear();
        _dragResourceLastDelta = 0;
        _dragResourceSlotStep = 0;
    }

    private static List<string>? CommitResourceMove(AppModel model, List<PerformanceResource> resources, int activeIndex, int from, int newIndex)
    {
        if (from < 0 || from >= resources.Count)
        {
            return null;
        }

        newIndex = Math.Clamp(newIndex, 0, resources.Count - 1);
        if (newIndex == from)
        {
            return null;
        }

        var order = new List<string>(resources.Count);
        for (int i = 0; i < resources.Count; i++)
        {
            order.Add(resources[i].Id);
        }

        string moved = order[from];
        order.RemoveAt(from);
        order.Insert(newIndex, moved);
        string activeId = resources[Math.Clamp(activeIndex, 0, resources.Count - 1)].Id;
        int nextActive = order.IndexOf(activeId);
        List<string> merged = MergeResourceOrder(model.Settings.Performance.ResourceOrder, resources, order);
        model.SetPerformanceResourceOrder(merged, nextActive < 0 ? 0 : nextActive);
        return order;
    }

    /// <summary>
    /// Rewrites only the visible resource slots in the persisted order, leaving IDs of temporarily
    /// hidden/absent resources in place so they return to their saved position later.
    /// </summary>
    private static List<string> MergeResourceOrder(
        IReadOnlyList<string> existing,
        List<PerformanceResource> resources,
        List<string> visibleOrder)
    {
        var visibleIds = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < resources.Count; i++)
        {
            visibleIds.Add(resources[i].Id);
        }

        var merged = new List<string>(Math.Max(existing.Count, visibleOrder.Count));
        var used = new HashSet<string>(StringComparer.Ordinal);
        int nextVisible = 0;
        for (int i = 0; i < existing.Count; i++)
        {
            string id = existing[i];
            if (visibleIds.Contains(id))
            {
                if (nextVisible < visibleOrder.Count)
                {
                    string replacement = visibleOrder[nextVisible++];
                    if (used.Add(replacement))
                    {
                        merged.Add(replacement);
                    }
                }
            }
            else if (used.Add(id))
            {
                merged.Add(id);
            }
        }

        while (nextVisible < visibleOrder.Count)
        {
            string replacement = visibleOrder[nextVisible++];
            if (used.Add(replacement))
            {
                merged.Add(replacement);
            }
        }

        return merged;
    }

    private static string ResourceClass(PerformanceResourceKind kind) => kind switch
    {
        PerformanceResourceKind.Cpu => "res-cpu",
        PerformanceResourceKind.Memory => "res-mem",
        PerformanceResourceKind.Disk => "res-disk",
        PerformanceResourceKind.Network => "res-net",
        PerformanceResourceKind.Gpu => "res-gpu",
        PerformanceResourceKind.Battery => "res-battery",
        PerformanceResourceKind.Bluetooth => "res-bluetooth",
        _ => "res-npu",
    };

    private static string ResourceColor(PerformanceResourceKind kind) => kind switch
    {
        PerformanceResourceKind.Cpu => "#3b82f6",
        PerformanceResourceKind.Memory => "#8b5cf6",
        PerformanceResourceKind.Disk => "#10b981",
        PerformanceResourceKind.Network => "#f59e0b",
        PerformanceResourceKind.Gpu => "#06b6d4",
        PerformanceResourceKind.Battery => "#22c55e",
        PerformanceResourceKind.Bluetooth => "#3b82f6",
        _ => "#6366f1",
    };

    private NodeList BuildMain(AppModel model, SnapshotView snapshot, UiState ui, PerformanceResource current, HardwareOverview hardware, bool hardwareLoading)
    {
        var nodes = new NodeList();
        nodes.Add(BuildHeader(model, snapshot, ui, current, hardware));
        if (current.Kind == PerformanceResourceKind.Bluetooth)
        {
            // Bluetooth is strictly read-only: always the single overview layout, no PerfDetail
            // switch and no charts (BT-05); switching to another resource restores its PerfDetail.
            nodes.Add(LiveRegion(() => BuildBluetoothOverview(model, _liveSnapshot), BluetoothStructureSignature));
            return nodes;
        }

        if (ui.PerfDetail)
        {
            nodes.Add(new DetailView
            {
                Model = model,
                Kind = current.Kind,
                SourceIndex = current.SourceIndex,
                ResourceTitle = current.Title,
                Ui = ui,
                HardwareSnapshot = hardware,
                HardwareLoading = hardwareLoading,
                Language = model.Settings.Language.Preference,
                LiveRevision = _liveRevision,
            });
        }
        else
        {
            nodes.Add(BuildOverview(model, snapshot, ui, current, hardware));
        }

        return nodes;
    }

    private Node BuildOverview(AppModel model, SnapshotView snapshot, UiState ui, PerformanceResource current, HardwareOverview hardware)
    {
        if (current.Kind == PerformanceResourceKind.Gpu)
        {
            return new GpuOverviewView
            {
                Model = model,
                AdapterIndex = current.SourceIndex,
                Ui = ui,
                Dark = ShellPage.ResolveDark(model, ui),
                WindowSeconds = Math.Clamp(model.Settings.Refresh.ChartWindowSeconds, 60, 300),
                Language = model.Settings.Language.Preference,
                LiveRevision = _liveRevision,
            };
        }

        bool logicalCpu = current.Kind == PerformanceResourceKind.Cpu && ui.CpuChartMode == CpuChartMode.Logical;
        return new Div
        {
            Class = "wt-perf-overview" + (logicalCpu ? " is-cores" : string.Empty),
            Children =
            [
                BuildChartHead(model, snapshot, ui, current),
                BuildChartBody(model, snapshot, ui, current),
                LiveRegion(
                    () => BuildStatsCard(model, _liveSnapshot, _liveCurrent ?? current),
                    () => StatsCardStructureSignature(_liveCurrent ?? current),
                    () => _statsCardRefresh?.Invoke()),
            ],
        };
    }

    private static readonly Func<double?, string> FormatBytesValue = static value => MetricFormatter.FormatBytes(value);
    private static readonly Func<double?, string> FormatCompressedBytes = static value => MetricFormatter.FormatCompressedBytes(value);

    private const int GpuSingleEngineSlot = 4;

    private static List<string> ResolveDefaultGpuEngineOrder(IReadOnlyList<GpuEngineSample> engines)
    {
        int limit = Math.Min(4, engines.Count);
        var order = new List<string>(limit);
        if (limit == 0)
        {
            return order;
        }

        bool Contains(string name)
        {
            for (int i = 0; i < order.Count; i++)
            {
                if (string.Equals(order[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        void AddMatch(Func<string, bool> predicate)
        {
            if (order.Count >= limit)
            {
                return;
            }

            for (int i = 0; i < engines.Count; i++)
            {
                string name = engines[i].EngineType;
                if (!Contains(name) && predicate(name))
                {
                    order.Add(name);
                    return;
                }
            }
        }

        AddMatch(name => string.Equals(name, "3D", StringComparison.OrdinalIgnoreCase));
        AddMatch(name => string.Equals(name, "Copy", StringComparison.OrdinalIgnoreCase));
        AddMatch(name => name.Contains("Video Encode", StringComparison.OrdinalIgnoreCase) || name.Contains("Video Codec", StringComparison.OrdinalIgnoreCase));
        AddMatch(name => name.Contains("Video Decode", StringComparison.OrdinalIgnoreCase));
        for (int i = 0; i < engines.Count && order.Count < limit; i++)
        {
            string name = engines[i].EngineType;
            if (!Contains(name))
            {
                order.Add(name);
            }
        }

        return order;
    }

    private static string? ResolveGpuSlotEngine(
        UiState ui,
        int adapterIndex,
        int slot,
        IReadOnlyList<GpuEngineSample> engines,
        IReadOnlyList<string> defaults)
    {
        for (int i = 0; i < ui.GpuEngineChoices.Count; i++)
        {
            GpuEngineSlotChoice choice = ui.GpuEngineChoices[i];
            if (choice.AdapterIndex == adapterIndex
                && choice.Slot == slot
                && TryFindGpuEngine(engines, choice.EngineType, out GpuEngineSample chosen))
            {
                return chosen.EngineType;
            }
        }

        return slot >= 0 && slot < defaults.Count ? defaults[slot] : null;
    }

    private static bool TryFindGpuEngine(IReadOnlyList<GpuEngineSample> engines, string? name, out GpuEngineSample match)
    {
        if (!string.IsNullOrEmpty(name))
        {
            for (int i = 0; i < engines.Count; i++)
            {
                if (string.Equals(engines[i].EngineType, name, StringComparison.OrdinalIgnoreCase))
                {
                    match = engines[i];
                    return true;
                }
            }
        }

        match = default;
        return false;
    }

    private static bool IsNetworkAdapterVisible(NetworkAdapterMetrics adapter) =>
        !adapter.IsWireless || adapter.HasWirelessStatus;

    private static bool IsGpuAccessible(GpuAdapterMetrics gpu) => gpu.UtilizationPercent.HasValue;

    private static bool IsBatteryAccessible(BatteryMetrics battery) =>
        battery.IsPresent && battery.ChargePercent.HasValue;

    private static Node BuildSummaryStats(
        string kindClass,
        IReadOnlyList<(string Label, string Value)> metrics,
        IReadOnlyList<(string Label, string Value)> facts,
        IReadOnlyList<string?>? metricNotes = null,
        IReadOnlyList<string?>? metricTooltips = null)
    {
        var rows = new Div { Class = "wt-stat-rows" };
        for (int i = 0; i < metrics.Count; i++)
        {
            (string label, string value) = metrics[i];
            Node labelNode;
            if (kindClass == "is-network" && label is "发送" or "接收")
            {
                labelNode = new Div
                {
                    Class = "wt-sr-label has-swatch",
                    Children =
                    [
                        new Span(string.Empty) { Class = "wt-stat-swatch " + (label == "发送" ? "swatch-send" : "swatch-receive") },
                        new Text(label),
                    ],
                };
            }
            else
            {
                labelNode = new Text(label) { Class = "wt-sr-label" };
            }

            var rowChildren = new NodeList
            {
                labelNode,
                new Text(value) { Class = "wt-sr-val" },
            };
            if (metricNotes is not null && i < metricNotes.Count && !string.IsNullOrEmpty(metricNotes[i]))
            {
                rowChildren.Add(new Text(metricNotes[i]!) { Class = "wt-sr-alt" });
            }

            var row = new Div
            {
                Class = "wt-stat-row",
                Children = rowChildren,
            };
            if (metricTooltips is not null && i < metricTooltips.Count && !string.IsNullOrEmpty(metricTooltips[i]))
            {
                string tooltip = Loc.T(metricTooltips[i]!);
                row.Attributes["title"] = tooltip;
                row.Attributes["aria-label"] = Loc.T(label) + " " + Loc.T(value) + (Loc.IsEnglish ? " — " : "，") + tooltip;
            }

            rows.Children.Add(row);
        }

        var children = new NodeList { rows };
        if (facts.Count > 0)
        {
            var hwRows = new Div { Class = "wt-hw-rows" };
            for (int i = 0; i < facts.Count; i++)
            {
                (string label, string value) = facts[i];
                bool isIpv6 = label == "IPv6";
                var row = new Div
                {
                    Class = "wt-hw-row" + (isIpv6 ? " is-ipv6" : string.Empty),
                    Children =
                    [
                        new Text(label) { Class = "wt-hw-label" },
                        new Text(value) { Class = "wt-hw-val" + (isIpv6 ? " is-ipv6" : string.Empty) },
                    ],
                };
                if (isIpv6 && value != MetricFormatter.NotAvailable)
                {
                    row.Attributes["title"] = value;
                }

                hwRows.Children.Add(row);
            }

            children.Add(hwRows);
        }

        return new Div { Class = "wt-stats-card " + kindClass, Children = children };
    }

    private static string FormatGpuLocation(GpuHardwareInfo? gpuHw)
    {
        if (gpuHw is { PciBus: { } bus, PciDevice: { } device, PciFunction: { } function })
        {
            return Loc.T(string.Create(CultureInfo.InvariantCulture, $"PCI 总线 {bus}、设备 {device}、功能 {function}"));
        }

        return string.IsNullOrWhiteSpace(gpuHw?.PhysicalLocation) ? MetricFormatter.NotAvailable : gpuHw!.PhysicalLocation!;
    }

    private double SidebarCurrentWidth()
    {
        if (Model?.Ui.Peek().PerfSidebarWidth is { } configured)
        {
            return configured;
        }

        double fallback = _sidebarRef.Current?.GetBoundingClientRect().Width ?? 0;
        return double.IsFinite(fallback) && fallback > 0 ? fallback : PerformanceSettings.DefaultSidebarWidth;
    }

    private double SidebarAvailableMax()
    {
        double perfWidth = _perfRef.Current?.GetBoundingClientRect().Width ?? 0;
        if (!double.IsFinite(perfWidth) || perfWidth <= 0)
        {
            return PerformanceSettings.MaxSidebarWidth;
        }

        double sideWidth = _sidebarRef.Current?.GetBoundingClientRect().Width ?? 0;
        double mainWidth = _mainRef.Current?.GetBoundingClientRect().Width ?? 0;
        double availableWidth = sideWidth > 0 && mainWidth > 0
            ? sideWidth + mainWidth + SidebarSplitterWidth
            : perfWidth;
        return double.IsFinite(availableWidth)
            ? ResizeConstraints.SidebarMaxWidthFor(availableWidth)
            : PerformanceSettings.MaxSidebarWidth;
    }

    private void PreviewSidebarWidth(double width)
    {
        string styleValue = width.ToString("0.#", CultureInfo.InvariantCulture) + "px";
        _perfRef.Current?.SetStyleOverride("--wt-perf-side-w", styleValue);
        _sidebarRef.Current?.SetStyleOverride("--wt-perf-side-w", styleValue);
    }

    private void CommitSidebarWidth(double width)
    {
        _perfRef.Current?.SetStyleOverride("--wt-perf-side-w", null);
        _sidebarRef.Current?.SetStyleOverride("--wt-perf-side-w", null);
        Model?.SetPerformanceSidebarWidth(width);
    }

    private void ResetSidebarWidth()
    {
        _perfRef.Current?.SetStyleOverride("--wt-perf-side-w", null);
        _sidebarRef.Current?.SetStyleOverride("--wt-perf-side-w", null);
        Model?.SetPerformanceSidebarWidth(null);
    }

    private void CancelSidebarResize()
    {
        _perfRef.Current?.SetStyleOverride("--wt-perf-side-w", null);
        _sidebarRef.Current?.SetStyleOverride("--wt-perf-side-w", null);
    }

    private Node BuildHeader(AppModel model, SnapshotView snapshot, UiState ui, PerformanceResource current, HardwareOverview hardware)
    {
        if (current.Kind == PerformanceResourceKind.Bluetooth)
        {
            return new Div
            {
                Class = "wt-perf-head is-bluetooth",
                Children =
                [
                    new Div
                    {
                        Class = "wt-perf-head-main is-bluetooth",
                        Children =
                        [
                            new Div
                            {
                                Class = "wt-perf-head-pair",
                                Children =
                                [
                                    new Div { Class = "wt-perf-head-left", Children = [new Text("蓝牙") { Class = "wt-perf-title" }] },
                                    LiveText((snap, _) =>
                                    {
                                        BluetoothMetrics live = snap.System.Bluetooth;
                                        return string.IsNullOrWhiteSpace(live.AdapterName) ? MetricFormatter.NotAvailable : live.AdapterName!;
                                    }, "wt-perf-head-model"),
                                ],
                            },
                            new Div
                            {
                                Class = "wt-perf-head-pair",
                                Children =
                                [
                                    new Text("已配对和已连接的设备") { Class = "wt-perf-head-sub" },
                                    LiveText((snap, _) =>
                                    {
                                        BluetoothMetrics live = snap.System.Bluetooth;
                                        return string.Create(CultureInfo.InvariantCulture, $"{CountConnectedBluetooth(live)} / {live.Devices.Count}");
                                    }, "wt-perf-head-sub is-count"),
                                ],
                            },
                        ],
                    },
                ],
            };
        }

        string title = current.Kind switch
        {
            PerformanceResourceKind.Cpu => "CPU",
            PerformanceResourceKind.Memory => "内存",
            PerformanceResourceKind.Gpu => "GPU",
            _ => current.Title,
        };
        var titleLine = new Div
        {
            Class = "wt-perf-head-left",
            Children =
            [
                new Text(title) { Class = "wt-perf-title" },
                BuildPerfSeg(model, ui.PerfDetail),
            ],
        };
        if (current.Kind == PerformanceResourceKind.Gpu && !ui.PerfDetail)
        {
            titleLine.Children.Add(BuildGpuEngineViewSeg(model, ui.GpuSingleEngineView));
        }

        string subtitleClass = current.Kind switch
        {
            PerformanceResourceKind.Cpu or PerformanceResourceKind.Gpu or PerformanceResourceKind.Disk or PerformanceResourceKind.Network => "wt-perf-head-model",
            _ => "wt-perf-head-sub",
        };
        Text subtitleNode = LiveText((snap, cur) => HeaderSubtitle(snap, cur, _liveHardware), subtitleClass);
        return new Div
        {
            Class = "wt-perf-head",
            Children =
            [
                new Div
                {
                    Class = "wt-perf-head-main",
                    Children = [titleLine, subtitleNode],
                },
            ],
        };
    }

    private static string HeaderSubtitle(SnapshotView snapshot, PerformanceResource current, HardwareOverview hardware)
    {
        switch (current.Kind)
        {
            case PerformanceResourceKind.Cpu:
                return string.IsNullOrWhiteSpace(hardware.Cpu.Name) ? "处理器" : hardware.Cpu.Name!;
            case PerformanceResourceKind.Gpu:
                GpuAdapterMetrics? gpu = current.SourceIndex >= 0 && current.SourceIndex < snapshot.System.Gpus.Count ? snapshot.System.Gpus[current.SourceIndex] : null;
                return !string.IsNullOrWhiteSpace(gpu?.Name)
                    ? gpu!.Name!
                    : (string.IsNullOrWhiteSpace(current.ModelName) ? current.Title : current.ModelName!);
            case PerformanceResourceKind.Disk:
                DiskDeviceMetrics? disk = current.SourceIndex >= 0 && current.SourceIndex < snapshot.System.Disks.Count ? snapshot.System.Disks[current.SourceIndex] : null;
                return string.IsNullOrWhiteSpace(disk?.Model) ? MetricFormatter.NotAvailable : disk!.Model!;
            case PerformanceResourceKind.Network:
                NetworkAdapterMetrics? adapter = current.SourceIndex >= 0 && current.SourceIndex < snapshot.System.NetworkAdapters.Count ? snapshot.System.NetworkAdapters[current.SourceIndex] : null;
                return !string.IsNullOrWhiteSpace(adapter?.Description)
                    ? adapter!.Description!
                    : (!string.IsNullOrWhiteSpace(adapter?.Name) ? adapter!.Name! : MetricFormatter.NotAvailable);
            case PerformanceResourceKind.Memory:
                return (hardware.Memory.TotalBytes is { } total ? MetricFormatter.FormatBytes(total) : "—") + " 物理内存"
                    + (hardware.Memory.UsedSlots is { } usedSlots ? string.Create(CultureInfo.InvariantCulture, $" · {usedSlots} / {(hardware.Memory.TotalSlots ?? usedSlots)} 插槽") : string.Empty);
            default:
                return current.Subtitle;
        }
    }

    private static Div BuildGpuEngineViewSeg(AppModel model, bool single)
    {
        var seg = new Div { Class = "wt-seg small", Role = Role.Group, AriaLabel = "GPU 引擎视图" };
        seg.Children.Add(BuildGpuEngineViewButton(model, "多引擎", single: false, active: !single));
        seg.Children.Add(BuildGpuEngineViewButton(model, "单引擎", single: true, active: single));
        return seg;
    }

    private static Div BuildGpuEngineViewButton(AppModel model, string label, bool single, bool active)
    {
        var button = new Div
        {
            Class = "wt-seg-btn" + (active ? " active" : string.Empty),
            Role = Role.Button,
            TabIndex = 0,
            AriaLabel = "GPU 引擎视图：" + label,
            Children = [new Text(label)],
        };
        button.OnClick = e =>
        {
            e.StopPropagation();
            model.SetGpuEngineView(single);
        };
        button.OnKeyDown = e =>
        {
            if (e.Key is "Enter" or " ")
            {
                e.PreventDefault();
                e.StopPropagation();
                model.SetGpuEngineView(single);
            }
        };
        return button;
    }

    private static Div BuildPerfSeg(AppModel model, bool detail)
    {
        var seg = new Div { Class = "wt-seg small", Role = Role.Group, AriaLabel = "性能视图" };
        seg.Children.Add(BuildPerfSegButton(model, "概览", !detail));
        seg.Children.Add(BuildPerfSegButton(model, "详情", detail));
        return seg;
    }

    private static Div BuildCpuModeSeg(AppModel model, CpuChartMode current)
    {
        var seg = new Div { Class = "wt-seg small", Role = Role.Group, AriaLabel = "CPU 图形模式" };
        seg.Children.Add(BuildCpuModeButton(model, "总体", CpuChartMode.Overall, current));
        seg.Children.Add(BuildCpuModeButton(model, "逻辑处理器", CpuChartMode.Logical, current));
        seg.Children.Add(BuildCpuModeButton(model, "NUMA", CpuChartMode.Numa, current));
        return seg;
    }

    private static Div BuildCpuModeButton(AppModel model, string label, CpuChartMode mode, CpuChartMode current)
    {
        var button = new Div
        {
            Class = "wt-seg-btn" + (mode == current ? " active" : string.Empty),
            Role = Role.Button,
            TabIndex = 0,
            AriaLabel = "CPU 图形：" + label,
            Children = [new Text(label)],
        };
        button.OnClick = e =>
        {
            e.StopPropagation();
            model.SetCpuChartMode(mode);
        };
        return button;
    }

    private static Div BuildPerfSegButton(AppModel model, string label, bool active)
    {
        var button = new Div
        {
            Class = "wt-seg-btn" + (active ? " active" : string.Empty),
            Role = Role.Button,
            TabIndex = 0,
            AriaLabel = label,
            Children = [new Text(label)],
        };
        bool detail = label == "详情";
        button.OnClick = e =>
        {
            e.StopPropagation();
            model.SetPerformanceDetail(detail);
        };
        return button;
    }

    private Node BuildChartHead(AppModel model, SnapshotView snapshot, UiState ui, PerformanceResource resource)
    {
        int window = Math.Clamp(model.Settings.Refresh.ChartWindowSeconds, 60, 300);
        PerformanceResourceKind kind = resource.Kind;
        Node bigValueNode = LiveText((snap, cur) => kind switch
        {
            PerformanceResourceKind.Memory => MetricFormatter.FormatBytes(snap.System.Memory.UsedBytes.HasValue ? snap.System.Memory.UsedBytes.Value : null) + " / "
                + MetricFormatter.FormatBytes(snap.System.Memory.TotalBytes.HasValue ? snap.System.Memory.TotalBytes.Value : null),
            _ => cur.ValueText,
        }, "wt-metric-big");
        Node tipNode = LiveText((snap, cur) => kind switch
        {
            PerformanceResourceKind.Cpu => "当前 CPU 总利用率",
            PerformanceResourceKind.Memory => "已用内存 / 物理内存总量",
            PerformanceResourceKind.Disk => "磁盘活动时间占比",
            PerformanceResourceKind.Network => "接收与发送总吞吐量",
            PerformanceResourceKind.Gpu => "当前 GPU 利用率",
            PerformanceResourceKind.Battery => "剩余电量 · " + BatteryStateText(MergeBattery(snap.System.Battery, _liveHardware.Battery)),
            PerformanceResourceKind.Npu => "当前 NPU 利用率",
            _ => "利用率",
        });

        var metricValue = new Div { Class = "wt-metric-value" };
        metricValue.Children.Add(bigValueNode);
        metricValue.Children.Add(new Div { Class = "wt-metric-tip", Children = [tipNode] });
        var metricLine = new Div { Class = "wt-metric-line", Children = [metricValue] };

        var headLeft = new Div { Class = "wt-metric-head-left", Children = [metricLine] };
        var headRight = new Div { Class = "wt-metric-head-right" };
        if (kind == PerformanceResourceKind.Cpu)
        {
            if (ui.ShowKernelTime && ui.CpuChartMode == CpuChartMode.Overall)
            {
                Node totalNode = LiveText((snap, _) => MetricFormatter.FormatPercent(snap.System.Cpu.TotalPercent.HasValue ? snap.System.Cpu.TotalPercent.Value : null));
                Node kernelNode = LiveText((snap, _) => MetricFormatter.FormatPercent(snap.System.Cpu.KernelPercent.HasValue ? snap.System.Cpu.KernelPercent.Value : null));
                var cpuLegend = new Div { Class = "wt-legend" };
                cpuLegend.Children.Add(LegendItemNode("#3b82f6", "总利用率", totalNode));
                cpuLegend.Children.Add(LegendItemNode("#f59e0b", "内核时间", kernelNode));
                headRight.Children.Add(cpuLegend);
            }

            headRight.Children.Add(BuildCpuModeSeg(model, ui.CpuChartMode));
        }
        else if (kind == PerformanceResourceKind.Battery)
        {
            Node powerNode = LiveText((snap, _) =>
            {
                BatteryMetrics battery = MergeBattery(snap.System.Battery, _liveHardware.Battery);
                return battery.DischargePowerWatts.HasValue ? MetricFormatter.FormatWatts(battery.DischargePowerWatts.Value) : MetricFormatter.NotAvailable;
            });
            var legend = new Div { Class = "wt-legend" };
            legend.Children.Add(LegendItemNode("#22c55e", "剩余电量", LiveText((_, cur) => cur.ValueText)));
            legend.Children.Add(LegendItemNode("#f59e0b", "放电功率", powerNode));
            headRight.Children.Add(legend);
        }

        var head = new Div { Class = "wt-chart-head", Children = [headLeft, headRight] };
        head.OnPointerDown = e =>
        {
            if (e.Button == PointerButtons.Right)
            {
                e.PreventDefault();
                e.StopPropagation();
                model.OpenContextMenu(BuildChartMenu(model, ui, resource, e.Position.X, e.Position.Y));
            }
        };
        return head;
    }

    private Node BuildChartBody(AppModel model, SnapshotView snapshot, UiState ui, PerformanceResource resource)
    {
        int window = Math.Clamp(model.Settings.Refresh.ChartWindowSeconds, 60, 300);
        bool dark = ShellPage.ResolveDark(model, ui);
        string color = resource.Kind == PerformanceResourceKind.Network ? "#3b82f6" : ResourceColor(resource.Kind);
        string? colorB = resource.Kind == PerformanceResourceKind.Network ? "#f59e0b" : null;
        var body = new Div { Class = "wt-chart-body" };
        if (resource.Kind == PerformanceResourceKind.Cpu && ui.CpuChartMode == CpuChartMode.Logical)
        {
            body.Class += " is-cores";
            body.Children.Add(LiveRegion(
                () => BuildCoresBlock(model, _liveSnapshot, expanded: true, window, dark, _liveRevision),
                () => CoresStructureSignature(expanded: true, window, dark)));
        }
        else if (resource.Kind == PerformanceResourceKind.Cpu && ui.CpuChartMode == CpuChartMode.Numa)
        {
            body.Class += " is-numa";
            body.Children.Add(LiveRegion(
                () => BuildNumaGrid(model, _liveSnapshot, window, dark, _liveRevision),
                () => NumaStructureSignature(window, dark)));
        }
        else
        {
            var tile = new Div { Class = "wt-chart-tile" };
            if (resource.Kind == PerformanceResourceKind.Battery)
            {
                body.Class += " is-battery";
                string[] axis = BuildAxisLabels(100, network: false);
                tile.Children.Add(BuildChartPlot(resource.SeriesA, null, 100, "#22c55e", null, window, Loc.ChartAria(resource.Title, window), axis,
                    dark, "剩余电量", FormatPercentValue, null, null, timestamps: resource.Timestamps));
                body.Children.Add(tile);
                body.Children.Add(new BatteryExtrasView
                {
                    Model = model,
                    WindowSeconds = window,
                    Dark = dark,
                    Language = model.Settings.Language.Preference,
                    LiveRevision = _liveRevision,
                });
            }
            else
            {
                string[] axis = BuildAxisLabels(resource.ChartMax, resource.Kind == PerformanceResourceKind.Network);
                bool showKernel = resource.Kind == PerformanceResourceKind.Cpu && ui.ShowKernelTime && ui.CpuChartMode == CpuChartMode.Overall;
                IReadOnlyList<double?>? seriesB = resource.Kind == PerformanceResourceKind.Network
                    ? resource.SeriesB
                    : showKernel
                        ? Windowed(model.History.Kernel, window)
                        : null;
                string? colorSecond = resource.Kind == PerformanceResourceKind.Network
                    ? colorB
                    : showKernel
                        ? "#f59e0b"
                        : null;
                string? labelB = resource.Kind == PerformanceResourceKind.Network
                    ? "发送"
                    : showKernel
                        ? "内核时间"
                        : null;
                double? totalMemoryBytes = snapshot.System.Memory.TotalBytes.HasValue ? snapshot.System.Memory.TotalBytes.Value : null;
                Func<double?, string> formatA = resource.Kind switch
                {
                    PerformanceResourceKind.Memory => FormatMemoryValue(totalMemoryBytes),
                    PerformanceResourceKind.Network => FormatNetworkValue,
                    _ => FormatPercentValue,
                };
                Func<double?, string>? formatB = resource.Kind == PerformanceResourceKind.Network
                    ? FormatNetworkValue
                    : showKernel
                        ? FormatPercentValue
                        : null;
                string labelA = resource.Kind switch
                {
                    PerformanceResourceKind.Cpu => "总利用率",
                    PerformanceResourceKind.Memory => "使用中",
                    PerformanceResourceKind.Disk => "活动时间",
                    PerformanceResourceKind.Network => "接收",
                    PerformanceResourceKind.Gpu => "利用率",
                    _ => resource.Title,
                };
                Func<double>? maxProvider = resource.Kind == PerformanceResourceKind.Network
                    ? () => ResolveLiveMax(resource.Id, resource.ChartMax)
                    : null;
                tile.Children.Add(BuildChartPlot(resource.SeriesA, seriesB,
                    resource.ChartMax, color, colorSecond, window, Loc.ChartAria(resource.Title, window), axis,
                    dark, labelA, formatA, labelB, formatB, maxProvider, resource.Kind == PerformanceResourceKind.Network, resource.Timestamps));
                body.Children.Add(tile);

                switch (resource.Kind)
                {
                    case PerformanceResourceKind.Memory:
                        body.Children.Add(new MemoryExtrasView
                        {
                            Model = model,
                            Language = model.Settings.Language.Preference,
                            LiveRevision = _liveRevision,
                        });
                        break;
                    case PerformanceResourceKind.Disk:
                        if (resource.SourceIndex >= 0 && resource.SourceIndex < snapshot.System.Disks.Count)
                        {
                            body.Children.Add(new DiskExtrasView
                            {
                                Model = model,
                                DiskIndex = resource.SourceIndex,
                                WindowSeconds = window,
                                Dark = dark,
                                Language = model.Settings.Language.Preference,
                                LiveRevision = _liveRevision,
                            });
                        }

                        break;
                }
            }
        }

        body.OnPointerDown = e =>
        {
            if (e.Button == PointerButtons.Right)
            {
                e.PreventDefault();
                e.StopPropagation();
                model.OpenContextMenu(BuildChartMenu(model, ui, _liveCurrent ?? resource, e.Position.X, e.Position.Y));
            }
        };
        return body;
    }

    private static string[] BuildAxisLabels(double max, bool network)
    {
        string[] result = new string[5];
        for (int i = 0; i < 5; i++)
        {
            double value = max * (4 - i) / 4d;
            result[i] = network ? MetricFormatter.FormatNetworkRate(value) : value.ToString("0.#", CultureInfo.InvariantCulture) + "%";
        }

        return result;
    }

    private static readonly Func<double?, string> FormatPercentValue = static value => MetricFormatter.FormatPercent(value);
    private static readonly Func<double?, string> FormatNetworkValue = static value => MetricFormatter.FormatNetworkRate(value);
    private static readonly Func<double?, string> FormatByteRateValue = static value => MetricFormatter.FormatBytesPerSecond(value);
    private static readonly Func<double?, string> FormatWattsValue = static value => MetricFormatter.FormatWatts(value);

    private static Func<double?, string> FormatMemoryValue(double? totalBytes) => value =>
        value is { } percent && totalBytes is > 0
            ? MetricFormatter.FormatBytes(totalBytes.Value * Math.Clamp(percent, 0, 100) / 100.0)
            : MetricFormatter.NotAvailable;

    private Node BuildChartPlot(
        IReadOnlyList<double?> seriesA,
        IReadOnlyList<double?>? seriesB,
        double max,
        string colorA,
        string? colorB,
        int window,
        string ariaLabel,
        string[] axisLabels,
        bool dark,
        string? seriesALabel,
        Func<double?, string>? formatA,
        string? seriesBLabel,
        Func<double?, string>? formatB,
        Func<double>? maxProvider = null,
        bool networkAxis = false,
        IReadOnlyList<long?>? timestamps = null)
    {
        var yaxis = new Div { Class = "wt-chart-yaxis" };
        if (maxProvider is null)
        {
            for (int i = 0; i < axisLabels.Length; i++)
            {
                yaxis.Children.Add(new Text(axisLabels[i]));
            }
        }
        else
        {
            for (int i = 0; i < axisLabels.Length; i++)
            {
                int tickIndex = i;
                Text label = Text.Bind(() =>
                {
                    _ = _liveRevision.Value;
                    double liveMax = Math.Max(0, maxProvider());
                    double value = liveMax * (4 - tickIndex) / 4d;
                    return Loc.T(networkAxis
                        ? MetricFormatter.FormatNetworkRate(value)
                        : value.ToString("0.#", CultureInfo.InvariantCulture) + "%");
                });
                yaxis.Children.Add(label);
            }
        }

        var host = new Div
        {
            Class = "wt-chart-host",
            AriaLabel = ariaLabel,
            Children =
            [
                new ChartAreaView
                {
                    SeriesA = seriesA,
                    SeriesB = seriesB,
                    Timestamps = timestamps,
                    Max = Math.Max(1, max),
                    ColorA = colorA,
                    ColorB = colorB,
                    WindowSeconds = window,
                    Dark = dark,
                    SeriesALabel = seriesALabel,
                    SeriesBLabel = seriesBLabel,
                    FormatA = formatA,
                    FormatB = formatB,
                    LiveRevision = _liveRevision,
                    MaxProvider = maxProvider,
                },
            ],
        };
        var plot = new Div
        {
            Class = "wt-chart-plot",
            Children = [yaxis, host],
        };
        var xaxis = new Div
        {
            Class = "wt-chart-xaxis",
            Children =
            [
                new Text("-" + window.ToString(CultureInfo.InvariantCulture) + " 秒"),
                new Text("-" + (window / 2).ToString(CultureInfo.InvariantCulture) + " 秒"),
                new Text("现在"),
            ],
        };
        return new Div { Class = "wt-chart-wrap", Children = [plot, xaxis] };
    }

    private static Node LegendItemNode(string color, string label, Node valueNode)
    {
        var item = new Div { Class = "wt-legend-item" };
        var dot = new Span { Class = "wt-legend-dot" };
        dot.Style = "background:" + color + ";";
        item.Children.Add(dot);
        item.Children.Add(new Span(label));
        if (valueNode is Text valueText)
        {
            valueText.Class = "wt-legend-value";
        }

        item.Children.Add(valueNode);
        return item;
    }

    private Node BuildCoresBlock(AppModel model, SnapshotView snapshot, bool expanded, int window, bool dark, State<int>? liveRevision = null)
    {
        CoreGridBuildCount++;
        var block = new Div { Class = "wt-cores-block" + (expanded ? " expanded" : string.Empty) };
        IReadOnlyList<CpuCoreSample> cores = snapshot.System.Cpu.Cores;
        if (!expanded)
        {
            block.Children.Add(new Div
            {
                Class = "wt-cores-head",
                Children =
                [
                    new Text("逻辑处理器"),
                    new Span(string.Create(CultureInfo.InvariantCulture, $"{cores.Count} 个 · {window} 秒窗口")) { Class = "wt-muted" },
                ],
            });
        }

        if (cores.Count == 0)
        {
            _coreGridTotalRows = 0;
            block.Children.Add(new Text("正在采样逻辑处理器利用率…") { Class = "wt-notice-box" });
            return block;
        }

        if (expanded && cores.Count > CoreFitLimit)
        {
            return BuildVirtualCoresBlock(block, model, cores, window, dark, liveRevision);
        }

        _coreGridTotalRows = 0;
        _coreGridFirstRow = -1;
        _coreGridLastRow = -1;
        int columns = CoreGridColumns(cores.Count);
        int rows = (cores.Count + columns - 1) / Math.Max(1, columns);
        double minCardHeight = 72d;
        double compactGap = 6d;
        string minHeightStyle = string.Create(
            CultureInfo.InvariantCulture,
            $"--wt-core-min-h:{(rows * minCardHeight) + (Math.Max(0, rows - 1) * compactGap):0.#}px;");
        var grid = new Div
        {
            Class = "wt-cores-grid cols-" + columns.ToString(CultureInfo.InvariantCulture) + " is-fit",
            Style = minHeightStyle,
        };
        for (int i = 0; i < cores.Count; i++)
        {
            grid.Children.Add(BuildCoreCard(model, cores[i], window, dark, liveRevision));
        }

        block.Children.Add(grid);
        return block;
    }

    private Node BuildVirtualCoresBlock(Div block, AppModel model, IReadOnlyList<CpuCoreSample> cores, int window, bool dark, State<int>? liveRevision = null)
    {
        int totalRows = (cores.Count + CoreVirtualColumns - 1) / CoreVirtualColumns;
        double viewport = _coresScrollController.ViewportSize.Height;
        if (viewport <= 1)
        {
            viewport = _coreGridViewportHeight > 1 ? _coreGridViewportHeight : 480d;
        }

        (int firstRow, int lastRow) = ComputeCoreRows(totalRows, viewport, _coresScrollController.OffsetY);
        _coreGridTotalRows = totalRows;
        _coreGridViewportHeight = viewport;
        _coreGridFirstRow = firstRow;
        _coreGridLastRow = lastRow;

        double totalHeight = Math.Max(CoreVirtualRowHeight, (totalRows * CoreVirtualRowPitch) - CoreVirtualGap);
        block.Children.Add(new Div
        {
            Class = "wt-cores-virtual-head",
            Children =
            [
                new Text("逻辑处理器"),
                new Text(string.Create(CultureInfo.InvariantCulture, $"{cores.Count} 个 · 8 列 × {totalRows} 行 · 滚动查看全部")) { Class = "wt-cores-virtual-meta" },
            ],
        });
        var canvas = new Div
        {
            Class = "wt-cores-virtual-canvas",
            Style = string.Create(CultureInfo.InvariantCulture, $"height:{totalHeight:0.##}px;"),
        };
        var grid = new Div
        {
            Class = "wt-cores-grid cols-" + CoreVirtualColumns.ToString(CultureInfo.InvariantCulture) + " is-virtual",
            Style = string.Create(CultureInfo.InvariantCulture, $"top:{firstRow * CoreVirtualRowPitch:0.##}px;"),
        };
        int firstIndex = firstRow * CoreVirtualColumns;
        int lastIndex = Math.Min(cores.Count - 1, ((lastRow + 1) * CoreVirtualColumns) - 1);
        for (int i = firstIndex; i <= lastIndex; i++)
        {
            grid.Children.Add(BuildCoreCard(model, cores[i], window, dark, liveRevision));
        }

        canvas.Children.Add(grid);
        block.Children.Add(new Div
        {
            Class = "wt-cores-scroll",
            AriaLabel = string.Create(CultureInfo.InvariantCulture, $"逻辑处理器 {cores.Count} 个"),
            ScrollController = _coresScrollController,
            OnScroll = OnCoreGridScroll,
            Children = [canvas],
        });
        return block;
    }

    private static Node BuildCoreCard(AppModel model, CpuCoreSample core, int window, bool dark, State<int>? liveRevision = null) =>
        new CoreCardView
        {
            Model = model,
            CoreIndex = core.Index,
            WindowSeconds = window,
            Dark = dark,
            Language = model.Settings.Language.Preference,
            LiveRevision = liveRevision,
        };

    private static (int FirstRow, int LastRow) ComputeCoreRows(int totalRows, double viewportHeight, double offsetY)
    {
        if (totalRows <= 0)
        {
            return (0, -1);
        }

        double height = viewportHeight > 1 ? viewportHeight : 480d;
        int visibleRows = Math.Max(1, (int)Math.Ceiling(height / CoreVirtualRowPitch));
        int windowRows = visibleRows + (CoreVirtualOverscanRows * 2);
        int first = Math.Max(0, (int)(Math.Max(0, offsetY) / CoreVirtualRowPitch) - CoreVirtualOverscanRows);
        if (first + windowRows > totalRows)
        {
            first = Math.Max(0, totalRows - windowRows);
        }

        int last = Math.Min(totalRows - 1, first + windowRows - 1);
        return (first, last);
    }

    private void OnCoreGridScroll(ScrollEvent e)
    {
        if (_coreGridTotalRows <= 0)
        {
            return;
        }

        double viewport = _coresScrollController.ViewportSize.Height;
        if (viewport <= 1)
        {
            viewport = _coreGridViewportHeight > 1 ? _coreGridViewportHeight : 480d;
        }

        (int firstRow, int lastRow) = ComputeCoreRows(_coreGridTotalRows, viewport, e.Offset.Y);
        if (firstRow == _coreGridFirstRow && lastRow == _coreGridLastRow)
        {
            return;
        }

        _coreGridFirstRow = firstRow;
        _coreGridLastRow = lastRow;
        Invalidate();
    }

    private void SyncCoreGridViewport()
    {
        if (_coreGridTotalRows <= 0)
        {
            return;
        }

        double height = _coresScrollController.ViewportSize.Height;
        if (height <= 1 || Math.Abs(height - _coreGridViewportHeight) <= 0.5)
        {
            return;
        }

        (int firstRow, int lastRow) = ComputeCoreRows(_coreGridTotalRows, height, _coresScrollController.OffsetY);
        _coreGridViewportHeight = height;
        if (firstRow == _coreGridFirstRow && lastRow == _coreGridLastRow)
        {
            return;
        }

        _coreGridFirstRow = firstRow;
        _coreGridLastRow = lastRow;
        Invalidate();
    }

    private static int CoreGridColumns(int count)
    {
        if (count <= 0)
        {
            return 1;
        }

        if (count <= 3)
        {
            return count;
        }

        int best = Math.Min(count, 8);
        double bestScore = double.MaxValue;
        int maxColumns = Math.Min(count, 16);
        for (int columns = 2; columns <= maxColumns; columns++)
        {
            int rows = (count + columns - 1) / columns;
            double cardAspect = 1.86d * rows / columns;
            double score = Math.Abs(Math.Log(cardAspect / 1.45d)) + ((columns * rows) - count) * 0.35d;
            if (score < bestScore)
            {
                bestScore = score;
                best = columns;
            }
        }

        return best;
    }

    private Node BuildNumaGrid(AppModel model, SnapshotView snapshot, int window, bool dark, State<int>? liveRevision = null)
    {
        NumaGridBuildCount++;
        IReadOnlyList<CpuNumaNodeSample> nodes = snapshot.System.Cpu.NumaNodes;
        if (nodes.Count == 0)
        {
            return new Div { Class = "wt-notice-box", Children = [new Text("当前系统为单 NUMA 节点或未提供节点处理器掩码数据。")] };
        }

        var grid = new Div { Class = "wt-numa-grid" };
        for (int i = 0; i < nodes.Count; i++)
        {
            grid.Children.Add(new NumaCardView
            {
                Model = model,
                NodeIndex = nodes[i].NodeIndex,
                WindowSeconds = window,
                Dark = dark,
                Language = model.Settings.Language.Preference,
                LiveRevision = liveRevision,
            });
        }

        return grid;
    }

    private static BatteryMetrics MergeBattery(BatteryMetrics live, BatteryHardwareInfo hardware)
    {
        if (!live.IsPresent && !hardware.IsPresent)
        {
            return live;
        }

        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        MetricValue<double> Pick(MetricValue<double> value, double? fallback) =>
            value.HasValue
                ? value
                : fallback is null
                    ? MetricValue<double>.Unavailable(MetricSource.Win32)
                    : MetricValue<double>.Valid(fallback.Value, MetricSource.Win32, now);
        MetricValue<int> PickInt(MetricValue<int> value, int? fallback) =>
            value.HasValue
                ? value
                : fallback is null
                    ? MetricValue<int>.Unavailable(MetricSource.Win32)
                    : MetricValue<int>.Valid(fallback.Value, MetricSource.Win32, now);

        return live with
        {
            IsPresent = true,
            Manufacturer = live.Manufacturer ?? hardware.Manufacturer,
            Model = live.Model ?? hardware.Model,
            SerialNumber = live.SerialNumber ?? hardware.SerialNumber,
            Chemistry = live.Chemistry ?? hardware.Chemistry,
            DevicePath = live.DevicePath ?? hardware.DevicePath,
            OnAcPower = live.OnAcPower ?? hardware.OnAcPower,
            IsCharging = live.IsCharging ?? hardware.IsCharging,
            ChargePercent = Pick(live.ChargePercent, hardware.ChargePercent),
            VoltageVolts = Pick(live.VoltageVolts, hardware.VoltageVolts),
            DischargePowerWatts = Pick(live.DischargePowerWatts, hardware.DischargePowerWatts),
            DesignCapacityMwh = Pick(live.DesignCapacityMwh, hardware.DesignCapacityMwh),
            FullChargeCapacityMwh = Pick(live.FullChargeCapacityMwh, hardware.FullChargeCapacityMwh),
            CurrentCapacityMwh = Pick(live.CurrentCapacityMwh, hardware.CurrentCapacityMwh),
            HealthPercent = Pick(live.HealthPercent, hardware.HealthPercent),
            CycleCount = PickInt(live.CycleCount, hardware.CycleCount),
            EstimatedRemainingMinutes = PickInt(live.EstimatedRemainingMinutes, hardware.EstimatedRemainingMinutes),
        };
    }

    private static string BatteryStateText(BatteryMetrics battery)
    {
        if (battery.OnAcPower == true)
        {
            return battery.IsCharging == true ? "充电中（接通电源）" : "已接通电源";
        }

        return battery.IsCharging == true ? "充电中" : "使用中（放电）";
    }

    private static string FormatMinutes(int minutes)
    {
        if (minutes <= 0)
        {
            return MetricFormatter.NotAvailable;
        }

        int hours = minutes / 60;
        int rest = minutes % 60;
        return hours > 0 ? string.Create(CultureInfo.InvariantCulture, $"{hours} 小时 {rest} 分") : string.Create(CultureInfo.InvariantCulture, $"{rest} 分钟");
    }

    private static ContextMenuModel BuildChartMenu(AppModel model, UiState ui, PerformanceResource resource, double x, double y)
    {
        var items = new List<ContextMenuItem>();
        if (resource.Kind == PerformanceResourceKind.Cpu)
        {
            items.Add(new ContextMenuItem("显示内核时间", Checked: ui.ShowKernelTime, Invoke: () => model.SetShowKernelTime(!ui.ShowKernelTime)));
            items.Add(new ContextMenuItem(string.Empty, IsSeparator: true));
        }

        items.Add(new ContextMenuItem("复制当前值", Invoke: () => _ = model.CopyTextAndToastAsync(resource.ValueText, "已复制当前值")));
        items.Add(new ContextMenuItem("复制图表数据", Invoke: () => _ = model.CopyTextAndToastAsync(BuildSeriesTsv(resource), "已复制图表数据")));
        items.Add(new ContextMenuItem("打开资源监视器", Invoke: model.OpenResourceMonitor));
        return new ContextMenuModel(items, x, y, resource.Title);
    }

    internal static string BuildSeriesTsv(PerformanceResource resource)
    {
        bool hasTimestamps = resource.Timestamps is { Count: > 0 };
        var builder = new StringBuilder(Loc.T(hasTimestamps ? "时间\t" : "秒\t") + Loc.T(resource.Title));
        if (resource.SeriesB.Count > 0)
        {
            builder.Append('\t').Append(Loc.T(resource.SeriesBLabel ?? "发送"));
        }

        builder.AppendLine();
        int count = resource.SeriesA.Count;
        for (int i = 0; i < count; i++)
        {
            string timeText;
            if (hasTimestamps
                && resource.Timestamps is { } timestamps
                && i < timestamps.Count
                && timestamps[i] is { } timestampUnixMs)
            {
                timeText = DateTimeOffset.FromUnixTimeMilliseconds(timestampUnixMs)
                    .ToLocalTime()
                    .ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            }
            else
            {
                timeText = (i - count + 1).ToString(CultureInfo.InvariantCulture);
            }

            builder.Append(timeText).Append('\t')
                .Append(resource.SeriesA[i] is { } a ? a.ToString("0.###", CultureInfo.InvariantCulture) : "N/A");
            if (resource.SeriesB.Count > i)
            {
                builder.Append('\t').Append(resource.SeriesB[i] is { } b ? b.ToString("0.###", CultureInfo.InvariantCulture) : "N/A");
            }

            builder.AppendLine();
        }

        return builder.ToString();
    }

    private readonly record struct StatMetricDescriptor(
        string Label,
        Func<SnapshotView, PerformanceResource, string> Value,
        Func<SnapshotView, PerformanceResource, string>? Note = null,
        string? Tooltip = null);

    private readonly record struct StatFactDescriptor(
        string Label,
        Func<SnapshotView, PerformanceResource, string> Value);

    private readonly record struct StatAttributeBinding(
        Ref<Element> Ref,
        string Label,
        Func<SnapshotView, PerformanceResource, string> Value,
        string? Tooltip,
        bool IsFact);

    private static DiskDeviceMetrics? LiveDisk(SnapshotView snapshot, PerformanceResource resource) =>
        resource.SourceIndex >= 0 && resource.SourceIndex < snapshot.System.Disks.Count ? snapshot.System.Disks[resource.SourceIndex] : null;

    private static NetworkAdapterMetrics? LiveAdapter(SnapshotView snapshot, PerformanceResource resource) =>
        resource.SourceIndex >= 0 && resource.SourceIndex < snapshot.System.NetworkAdapters.Count ? snapshot.System.NetworkAdapters[resource.SourceIndex] : null;

    private string StatsCardStructureSignature(PerformanceResource resource)
    {
        SystemMetrics system = _liveSnapshot.System;
        string lang = Loc.IsEnglish ? "en" : "zh";
        string revision = _liveUi.SettingsRevision.ToString(CultureInfo.InvariantCulture)
            + "|" + (Model?.Settings.Privacy.ShowSensitiveInfo == true ? "s1" : "s0");
        switch (resource.Kind)
        {
            case PerformanceResourceKind.Disk:
                return "disk|" + lang + "|" + revision + "|" + resource.SourceIndex.ToString(CultureInfo.InvariantCulture)
                    + "|" + (resource.SourceIndex >= 0 && resource.SourceIndex < system.Disks.Count ? "1" : "0");
            case PerformanceResourceKind.Network:
                NetworkAdapterMetrics? adapter = resource.SourceIndex >= 0 && resource.SourceIndex < system.NetworkAdapters.Count
                    ? system.NetworkAdapters[resource.SourceIndex]
                    : null;
                return "net|" + lang + "|" + revision + "|" + resource.SourceIndex.ToString(CultureInfo.InvariantCulture)
                    + "|" + (adapter is null ? "0" : adapter.IsWireless ? "w" : "e");
            default:
                return resource.Kind.ToString() + "|" + lang + "|" + revision + "|" + resource.SourceIndex.ToString(CultureInfo.InvariantCulture);
        }
    }

    private Node BuildStatsCard(AppModel model, SnapshotView snapshot, PerformanceResource resource)
    {
        StatsCardBuildCount++;
        var metrics = new List<StatMetricDescriptor>();
        var facts = new List<StatFactDescriptor>();
        string kindClass;
        switch (resource.Kind)
        {
            case PerformanceResourceKind.Cpu:
                kindClass = "is-cpu";
                metrics.Add(new("利用率", (snap, _) => MetricFormatter.FormatPercent(snap.System.Cpu.TotalPercent.HasValue ? snap.System.Cpu.TotalPercent.Value : null)));
                metrics.Add(new("速度", (snap, _) => MetricFormatter.FormatFrequencyMhz(snap.System.Cpu.CurrentFrequencyMhz.HasValue ? snap.System.Cpu.CurrentFrequencyMhz.Value : null), Tooltip: CpuFrequencyTooltipText));
                metrics.Add(new("进程", (snap, _) => snap.System.Cpu.ProcessCount.ToString(CultureInfo.InvariantCulture)));
                metrics.Add(new("线程", (snap, _) => snap.System.Cpu.ThreadCount.ToString(CultureInfo.InvariantCulture)));
                metrics.Add(new("句柄", (snap, _) => snap.System.Cpu.HandleCount.ToString(CultureInfo.InvariantCulture)));
                metrics.Add(new("正常运行时间", (snap, _) => FormatUptime(DisplayUptimeSeconds(snap))));
                facts.Add(new("基准速度", (snap, _) => MetricFormatter.FormatFrequencyMhz(
                    snap.System.Cpu.BaseFrequencyMhz.HasValue
                        ? snap.System.Cpu.BaseFrequencyMhz.Value
                        : _liveHardware.Cpu.BaseFrequencyMhz)));
                facts.Add(new("插槽", (_, _) => _liveHardware.Cpu.NumaNodes is { } numa ? Math.Max(1, numa).ToString(CultureInfo.InvariantCulture) : "—"));
                facts.Add(new("内核", (snap, _) => snap.System.Cpu.PhysicalCoreCount.ToString(CultureInfo.InvariantCulture)));
                facts.Add(new("逻辑处理器", (snap, _) => snap.System.Cpu.LogicalProcessorCount.ToString(CultureInfo.InvariantCulture)));
                facts.Add(new("虚拟化", (_, _) => _liveHardware.Cpu.VirtualizationEnabled is { } v ? (v ? "已启用" : "未启用") : "—"));
                facts.Add(new("L1 缓存", (_, _) => MetricFormatter.FormatBytes(_liveHardware.Cpu.L1CacheBytes)));
                facts.Add(new("L2 缓存", (_, _) => MetricFormatter.FormatBytes(_liveHardware.Cpu.L2CacheBytes)));
                facts.Add(new("L3 缓存", (_, _) => MetricFormatter.FormatBytes(_liveHardware.Cpu.L3CacheBytes)));
                break;
            case PerformanceResourceKind.Memory:
                kindClass = "is-memory";
                metrics.Add(new("使用中(已压缩)", (snap, _) => MetricFormatter.FormatBytes(snap.System.Memory.UsedBytes.HasValue ? snap.System.Memory.UsedBytes.Value : null)
                    + " (" + FormatCompressedBytes(snap.System.Memory.CompressedBytes.HasValue ? snap.System.Memory.CompressedBytes.Value : null) + ")"));
                metrics.Add(new("可用", (snap, _) => MetricFormatter.FormatBytes(snap.System.Memory.AvailableBytes.HasValue ? snap.System.Memory.AvailableBytes.Value : null)));
                metrics.Add(new("已提交", (snap, _) => MetricFormatter.FormatMemoryPair(
                    snap.System.Memory.CommitTotalBytes.HasValue ? snap.System.Memory.CommitTotalBytes.Value : null,
                    snap.System.Memory.CommitLimitBytes.HasValue ? snap.System.Memory.CommitLimitBytes.Value : null)));
                metrics.Add(new("已缓存", (snap, _) => MetricFormatter.FormatBytes(snap.System.Memory.CachedBytes.HasValue ? snap.System.Memory.CachedBytes.Value : null)));
                metrics.Add(new("分页缓冲池", (snap, _) => MetricFormatter.FormatBytes(snap.System.Memory.PagedPoolBytes.HasValue ? snap.System.Memory.PagedPoolBytes.Value : null)));
                metrics.Add(new("非分页缓冲池", (snap, _) => MetricFormatter.FormatBytes(snap.System.Memory.NonPagedPoolBytes.HasValue ? snap.System.Memory.NonPagedPoolBytes.Value : null)));
                facts.Add(new("速度", (_, _) => _liveHardware.Memory.SpeedMhz is { } speed ? speed.ToString(CultureInfo.InvariantCulture) + " MT/s" : "—"));
                facts.Add(new("已使用的插槽", (_, _) => _liveHardware.Memory.UsedSlots is { } usedSlots
                    ? _liveHardware.Memory.TotalSlots is { } totalSlots
                        ? string.Create(CultureInfo.InvariantCulture, $"{usedSlots}/{totalSlots}")
                        : usedSlots.ToString(CultureInfo.InvariantCulture)
                    : _liveHardware.Memory.TotalSlots is { } totalOnly ? "—/" + totalOnly.ToString(CultureInfo.InvariantCulture) : "—"));
                facts.Add(new("外形规格", (_, _) => _liveHardware.Memory.FormFactor ?? "—"));
                facts.Add(new("为硬件保留的内存", (snap, _) => snap.System.Memory.HardwareReservedBytes.HasValue
                    ? MetricFormatter.FormatBytes(snap.System.Memory.HardwareReservedBytes.Value)
                    : (_liveHardware.Memory.HardwareReservedBytes is { } hr ? MetricFormatter.FormatBytes(hr) : "—")));
                break;
            case PerformanceResourceKind.Disk:
                kindClass = "is-disk";
                if (LiveDisk(snapshot, resource) is not null)
                {
                    metrics.Add(new("活动时间", (snap, cur) => MetricFormatter.FormatPercent(LiveDisk(snap, cur) is { } d && d.ActivityPercent.HasValue ? d.ActivityPercent.Value : (double?)null)));
                    metrics.Add(new("平均响应", (snap, cur) => MetricFormatter.FormatLatencyMs(LiveDisk(snap, cur) is { } d && d.AverageResponseMs.HasValue ? d.AverageResponseMs.Value : (double?)null)));
                    metrics.Add(new("读取速度", (snap, cur) => MetricFormatter.FormatBytesPerSecond(LiveDisk(snap, cur) is { } d && d.ReadBytesPerSecond.HasValue ? d.ReadBytesPerSecond.Value : (double?)null)));
                    metrics.Add(new("写入速度", (snap, cur) => MetricFormatter.FormatBytesPerSecond(LiveDisk(snap, cur) is { } d && d.WriteBytesPerSecond.HasValue ? d.WriteBytesPerSecond.Value : (double?)null)));
                    facts.Add(new("容量", (snap, cur) => LiveDisk(snap, cur) is { } d ? MetricFormatter.FormatBytes(d.CapacityBytes) : MetricFormatter.NotAvailable));
                    facts.Add(new("可用", (snap, cur) => LiveDisk(snap, cur) is { } d ? MetricFormatter.FormatBytes(d.FreeBytes) : MetricFormatter.NotAvailable));
                    facts.Add(new("类型", (snap, cur) => LiveDisk(snap, cur) is { } d ? d.MediaType ?? "—" : "—"));
                    facts.Add(new("系统磁盘", (snap, cur) => LiveDisk(snap, cur) is { } d && d.IsSystemDisk ? "是" : "否"));
                    facts.Add(new("页面文件", (snap, cur) => LiveDisk(snap, cur) is { } d && d.HasPageFile ? "是" : "否"));
                    facts.Add(new("模型", (snap, cur) => LiveDisk(snap, cur) is { } d ? d.Model ?? "—" : "—"));
                }

                break;
            case PerformanceResourceKind.Network:
                kindClass = "is-network";
                if (LiveAdapter(snapshot, resource) is not null)
                {
                    metrics.Add(new("发送",
                        (snap, cur) => MetricFormatter.FormatNetworkRate(LiveAdapter(snap, cur) is { } a && a.SendMbps.HasValue ? a.SendMbps.Value : (double?)null),
                        (snap, cur) => MetricFormatter.FormatNetworkByteRate(LiveAdapter(snap, cur) is { } a && a.SendMbps.HasValue ? a.SendMbps.Value : (double?)null)));
                    metrics.Add(new("接收",
                        (snap, cur) => MetricFormatter.FormatNetworkRate(LiveAdapter(snap, cur) is { } a && a.ReceiveMbps.HasValue ? a.ReceiveMbps.Value : (double?)null),
                        (snap, cur) => MetricFormatter.FormatNetworkByteRate(LiveAdapter(snap, cur) is { } a && a.ReceiveMbps.HasValue ? a.ReceiveMbps.Value : (double?)null)));
                    facts.Add(new("适配器名称", (snap, cur) => LiveAdapter(snap, cur) is { } a ? a.Name : MetricFormatter.NotAvailable));
                    facts.Add(new("连接类型", (snap, cur) => LiveAdapter(snap, cur) is { } a ? (a.AdapterType ?? "—") + (a.IsVirtual ? "（虚拟）" : string.Empty) : "—"));
                    if (LiveAdapter(snapshot, resource)!.IsWireless)
                    {
                        facts.Add(new("SSID", (snap, cur) => LiveAdapter(snap, cur) is { } a && !string.IsNullOrWhiteSpace(a.Ssid) ? a.Ssid! : MetricFormatter.NotAvailable));
                        facts.Add(new("信号强度", (snap, cur) => LiveAdapter(snap, cur) is { } a && a.SignalQualityPercent is { } signalPercent
                            ? signalPercent.ToString(CultureInfo.InvariantCulture) + "%"
                            : MetricFormatter.NotAvailable));
                    }

                    facts.Add(new("DNS 名称", (snap, cur) => LiveAdapter(snap, cur) is { } a && !string.IsNullOrWhiteSpace(a.DnsName) ? a.DnsName! : MetricFormatter.NotAvailable));
                    facts.Add(new("IPv4", (snap, cur) => SensitiveDisplay.Text(model, (LiveAdapter(snap, cur) is { } a ? a.Ipv4 : null) ?? "—")));
                    facts.Add(new("IPv6", (snap, cur) => SensitiveDisplay.Text(model, (LiveAdapter(snap, cur) is { } a ? a.Ipv6 : null) ?? "—")));
                    facts.Add(new("链路速度", (snap, cur) => FormatLinkSpeed(LiveAdapter(snap, cur) is { } a ? a.LinkSpeedBitsPerSecond : 0)));
                    facts.Add(new("MTU", (snap, cur) => LiveAdapter(snap, cur) is { } a && a.Mtu > 0 ? a.Mtu.ToString(CultureInfo.InvariantCulture) : "—"));
                }

                break;
            case PerformanceResourceKind.Battery:
                kindClass = "is-battery";
                metrics.Add(new("状态", (snap, _) => BatteryStateText(MergeBattery(snap.System.Battery, _liveHardware.Battery))));
                metrics.Add(new("剩余电量", (snap, _) => MetricFormatter.FormatPercent(MergeBattery(snap.System.Battery, _liveHardware.Battery).ChargePercent.HasValue ? MergeBattery(snap.System.Battery, _liveHardware.Battery).ChargePercent.Value : (double?)null)));
                metrics.Add(new("放电功率（估算）", (snap, _) => MergeBattery(snap.System.Battery, _liveHardware.Battery).DischargePowerWatts is { } watts ? MetricFormatter.FormatWatts(watts.Value) : "—"));
                metrics.Add(new("当前容量", (snap, _) => MetricFormatter.FormatWh(MergeBattery(snap.System.Battery, _liveHardware.Battery).CurrentCapacityMwh.HasValue ? MergeBattery(snap.System.Battery, _liveHardware.Battery).CurrentCapacityMwh.Value : (double?)null)));
                metrics.Add(new("预计剩余时间", (snap, _) => MergeBattery(snap.System.Battery, _liveHardware.Battery).EstimatedRemainingMinutes is { } minutes ? FormatMinutes(minutes.Value) : "—"));
                facts.Add(new("电压", (snap, _) => MergeBattery(snap.System.Battery, _liveHardware.Battery).VoltageVolts is { } volts ? volts.Value.ToString("0.00", CultureInfo.InvariantCulture) + " V" : "—"));
                facts.Add(new("设计容量", (snap, _) => MergeBattery(snap.System.Battery, _liveHardware.Battery).DesignCapacityMwh is { } designWh ? MetricFormatter.FormatWh(designWh.Value) : MetricFormatter.NotAvailable));
                facts.Add(new("满充容量", (snap, _) => MergeBattery(snap.System.Battery, _liveHardware.Battery).FullChargeCapacityMwh is { } fullWh ? MetricFormatter.FormatWh(fullWh.Value) : MetricFormatter.NotAvailable));
                facts.Add(new("健康度", (snap, _) => MergeBattery(snap.System.Battery, _liveHardware.Battery).HealthPercent is { } health ? MetricFormatter.FormatPercent(health.Value) : MetricFormatter.NotAvailable));
                facts.Add(new("循环次数", (snap, _) => MergeBattery(snap.System.Battery, _liveHardware.Battery).CycleCount is { } cycles ? cycles.Value.ToString(CultureInfo.InvariantCulture) : "—"));
                break;
            case PerformanceResourceKind.Npu:
                kindClass = "is-npu";
                metrics.Add(new("利用率", (snap, _) => MetricFormatter.FormatPercent(snap.System.Npu.UtilizationPercent.HasValue ? snap.System.Npu.UtilizationPercent.Value : null)));
                facts.Add(new("引擎", (snap, _) => snap.System.Npu.EngineName ?? "—"));
                facts.Add(new("内存", (snap, _) => MetricFormatter.FormatBytes(snap.System.Npu.MemoryUsedBytes.HasValue ? snap.System.Npu.MemoryUsedBytes.Value : null)));
                break;
            case PerformanceResourceKind.Bluetooth:
                return BuildBluetoothStatsCard(model, snapshot.System.Bluetooth);
            default:
                kindClass = "is-other";
                break;
        }

        return BuildLiveSummaryStats(kindClass, metrics, facts, resource);
    }

    private Node BuildLiveSummaryStats(
        string kindClass,
        List<StatMetricDescriptor> metrics,
        List<StatFactDescriptor> facts,
        PerformanceResource initialResource)
    {
        var bindings = new List<StatAttributeBinding>();
        var rows = new Div { Class = "wt-stat-rows" };
        for (int i = 0; i < metrics.Count; i++)
        {
            StatMetricDescriptor metric = metrics[i];
            Node labelNode;
            if (kindClass == "is-network" && metric.Label is "发送" or "接收")
            {
                labelNode = new Div
                {
                    Class = "wt-sr-label has-swatch",
                    Children =
                    [
                        new Span(string.Empty) { Class = "wt-stat-swatch " + (metric.Label == "发送" ? "swatch-send" : "swatch-receive") },
                        new Text(metric.Label),
                    ],
                };
            }
            else
            {
                labelNode = new Text(metric.Label) { Class = "wt-sr-label" };
            }

            var rowChildren = new NodeList
            {
                labelNode,
                LiveText(metric.Value, "wt-sr-val"),
            };
            if (metric.Note is not null)
            {
                rowChildren.Add(LiveText(metric.Note, "wt-sr-alt"));
            }

            var rowRef = new Ref<Element>();
            var row = new Div
            {
                Class = "wt-stat-row",
                Ref = rowRef,
                Children = rowChildren,
            };
            if (!string.IsNullOrEmpty(metric.Tooltip))
            {
                string tooltip = Loc.T(metric.Tooltip);
                string initialValue = metric.Value(_liveSnapshot, initialResource);
                row.Attributes["title"] = tooltip;
                row.Attributes["aria-label"] = Loc.T(metric.Label) + " " + Loc.T(initialValue) + (Loc.IsEnglish ? " — " : "，") + tooltip;
                bindings.Add(new StatAttributeBinding(rowRef, metric.Label, metric.Value, metric.Tooltip, IsFact: false));
            }

            rows.Children.Add(row);
        }

        var children = new NodeList { rows };
        if (facts.Count > 0)
        {
            var hwRows = new Div { Class = "wt-hw-rows" };
            for (int i = 0; i < facts.Count; i++)
            {
                StatFactDescriptor fact = facts[i];
                bool isIpv6 = fact.Label == "IPv6";
                var rowRef = new Ref<Element>();
                var row = new Div
                {
                    Class = "wt-hw-row" + (isIpv6 ? " is-ipv6" : string.Empty),
                    Ref = rowRef,
                    Children =
                    [
                        new Text(fact.Label) { Class = "wt-hw-label" },
                        LiveText(fact.Value, "wt-hw-val" + (isIpv6 ? " is-ipv6" : string.Empty)),
                    ],
                };
                string initialValue = fact.Value(_liveSnapshot, initialResource);
                if (isIpv6 && initialValue != MetricFormatter.NotAvailable)
                {
                    row.Attributes["title"] = initialValue;
                }

                if (isIpv6)
                {
                    bindings.Add(new StatAttributeBinding(rowRef, fact.Label, fact.Value, null, IsFact: true));
                }

                hwRows.Children.Add(row);
            }

            children.Add(hwRows);
        }

        _statsCardRefresh = () =>
        {
            PerformanceResource current = _liveCurrent ?? s_fallbackResource;
            SnapshotView currentSnapshot = _liveSnapshot;
            for (int i = 0; i < bindings.Count; i++)
            {
                StatAttributeBinding binding = bindings[i];
                if (binding.Ref.Current is not { } element)
                {
                    continue;
                }

                string value = binding.Value(currentSnapshot, current);
                if (binding.IsFact)
                {
                    element.SetAttributeOverride("title", value != MetricFormatter.NotAvailable ? value : null);
                }
                else
                {
                    string tooltip = Loc.T(binding.Tooltip ?? string.Empty);
                    element.SetAttributeOverride("aria-label", Loc.T(binding.Label) + " " + Loc.T(value) + (Loc.IsEnglish ? " — " : "，") + tooltip);
                }
            }
        };

        return new Div { Class = "wt-stats-card " + kindClass, Children = children };
    }

    private static int CountConnectedBluetooth(BluetoothMetrics bluetooth)
    {
        int connected = 0;
        for (int i = 0; i < bluetooth.Devices.Count; i++)
        {
            if (bluetooth.Devices[i].IsConnected == true)
            {
                connected++;
            }
        }

        return connected;
    }

    private static string BluetoothCategoryText(BluetoothDeviceCategory category) => category switch
    {
        BluetoothDeviceCategory.Audio => "音频",
        BluetoothDeviceCategory.Computer => "计算机",
        BluetoothDeviceCategory.Phone => "电话",
        BluetoothDeviceCategory.Network => "网络",
        BluetoothDeviceCategory.Peripheral => "外设",
        BluetoothDeviceCategory.Wearable => "可穿戴",
        BluetoothDeviceCategory.OtherLowEnergy => "其他 (BLE)",
        _ => "其他",
    };

    private static string BluetoothRadioStateText(BluetoothRadioState state) => state switch
    {
        BluetoothRadioState.On => "已开启",
        BluetoothRadioState.Off => Loc.T("已关闭", "bluetooth"),
        BluetoothRadioState.Disabled => "已禁用",
        _ => MetricFormatter.NotAvailable,
    };

    private static Node BuildBluetoothOverview(AppModel model, SnapshotView snapshot)
    {
        BluetoothMetrics bluetooth = snapshot.System.Bluetooth;
        var card = new Div
        {
            Class = "wt-card wt-bt-device-card",
            AriaLabel = "蓝牙设备列表",
        };
        var list = new Div { Class = "wt-bt-device-list", Role = Role.List };
        if (bluetooth.Devices.Count == 0)
        {
            list.Children.Add(new Div
            {
                Class = "wt-bt-empty",
                Children = [new Text("没有已配对或已连接的设备")],
            });
        }
        else
        {
            for (int i = 0; i < bluetooth.Devices.Count; i++)
            {
                BluetoothDeviceMetrics device = bluetooth.Devices[i];
                string category = Loc.T(BluetoothCategoryText(device.Category));
                string address = string.IsNullOrEmpty(device.Address)
                    ? MetricFormatter.NotAvailable
                    : SensitiveDisplay.Text(model, device.Address);
                string status = device.IsConnected switch
                {
                    true => Loc.T("已连接"),
                    false => Loc.T("已断开"),
                    _ => MetricFormatter.NotAvailable,
                };
                string stateClass = device.IsConnected switch
                {
                    true => " is-connected",
                    false => " is-disconnected",
                    _ => " is-unknown",
                };
                string batteryText = device.BatteryPercent is { } batteryPercent
                    ? batteryPercent.ToString(CultureInfo.InvariantCulture) + "%"
                    : MetricFormatter.NotAvailable;
                string batteryLabel = Loc.T("电量") + " " + batteryText;
                string separator = Loc.IsEnglish ? ", " : "，";
                string aria = device.Name + separator + category + separator + address + separator + status
                    + (device.IsConnected == true ? separator + batteryLabel : string.Empty);
                var side = new Div { Class = "wt-bt-device-side" };
                side.Children.Add(new Text(status) { Class = "wt-bt-device-status" + stateClass });
                if (device.IsConnected == true)
                {
                    var battery = new Div
                    {
                        Class = "wt-bt-battery" + (device.BatteryPercent is null ? " is-unknown" : string.Empty),
                        AriaLabel = batteryLabel,
                        Children =
                        [
                            UiKit.Icon(WtIcons.Battery, 12),
                            new Text(batteryText) { Class = "wt-bt-battery-val" },
                        ],
                    };
                    battery.Attributes["title"] = batteryLabel;
                    side.Children.Add(battery);
                }

                var row = new Div
                {
                    Class = "wt-bt-device",
                    Role = Role.ListItem,
                    AriaLabel = aria,
                    Children =
                    [
                        new Span { Class = "wt-bt-dot" + stateClass },
                        new Div
                        {
                            Class = "wt-bt-device-text",
                            Children =
                            [
                                new Text(Loc.Protected(device.Name)) { Class = "wt-bt-device-name" },
                                new Div
                                {
                                    Class = "wt-bt-device-meta",
                                    Children =
                                    [
                                        new Text(category) { Class = "wt-bt-category" },
                                        new Text(" | ") { Class = "wt-bt-sep" },
                                        new Text(address) { Class = "wt-bt-address" },
                                    ],
                                },
                            ],
                        },
                        side,
                    ],
                };
                row.Attributes["title"] = device.Name;
                list.Children.Add(row);
            }
        }

        card.Children.Add(list);
        return new Div
        {
            Class = "wt-perf-overview is-bluetooth",
            Children = [card, BuildBluetoothStatsCard(model, bluetooth)],
        };
    }

    private static Node BuildBluetoothStatsCard(AppModel model, BluetoothMetrics bluetooth)
    {
        bool available = bluetooth.IsPresent;
        bool radioOn = bluetooth.RadioState == BluetoothRadioState.On;
        string connectedText = available ? CountConnectedBluetooth(bluetooth).ToString(CultureInfo.InvariantCulture) : MetricFormatter.NotAvailable;
        string pairedText = available ? bluetooth.Devices.Count.ToString(CultureInfo.InvariantCulture) : MetricFormatter.NotAvailable;
        string connectableText = radioOn && bluetooth.Connectable is { } connectable ? (connectable ? "是" : "否") : MetricFormatter.NotAvailable;
        string discoverableText = radioOn && bluetooth.Discoverable is { } discoverable ? (discoverable ? "是" : "否") : MetricFormatter.NotAvailable;
        var metrics = new List<(string Label, string Value)>
        {
            ("已连接", connectedText),
            ("已配对", pairedText),
            ("可连接", connectableText),
            ("可发现", discoverableText),
        };
        string adapter = string.IsNullOrWhiteSpace(bluetooth.AdapterName) ? MetricFormatter.NotAvailable : bluetooth.AdapterName!;
        string address = string.IsNullOrWhiteSpace(bluetooth.Address)
            ? MetricFormatter.NotAvailable
            : SensitiveDisplay.Text(model, bluetooth.Address);
        string manufacturer = string.IsNullOrWhiteSpace(bluetooth.Manufacturer) ? MetricFormatter.NotAvailable : bluetooth.Manufacturer!;
        var facts = new List<(string Label, string Value)>
        {
            ("适配器名称", adapter),
            ("蓝牙地址", address),
            ("制造商", manufacturer),
            ("无线电状态", BluetoothRadioStateText(bluetooth.RadioState)),
        };
        return BuildSummaryStats("is-bluetooth", metrics, facts);
    }

    private long DisplayUptimeSeconds(SnapshotView snapshot) =>
        LiveClock
            ? ResolveDisplayUptimeSeconds(snapshot.System.Cpu.UptimeSeconds, snapshot.TimestampUnixMs, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
            : snapshot.System.Cpu.UptimeSeconds;

    /// <summary>
    /// Advances the sampled uptime by the elapsed time since the snapshot was taken so the clock
    /// shown at paint time is current even if sampling or rendering finished late.
    /// </summary>
    internal static long ResolveDisplayUptimeSeconds(long sampledUptimeSeconds, long snapshotTimestampUnixMs, long nowUnixMs)
    {
        if (sampledUptimeSeconds <= 0 || snapshotTimestampUnixMs <= 0)
        {
            return sampledUptimeSeconds;
        }

        long elapsedMs = nowUnixMs - snapshotTimestampUnixMs;
        return elapsedMs > 0 ? sampledUptimeSeconds + elapsedMs / 1000 : sampledUptimeSeconds;
    }

    private static string FormatUptime(long seconds)
    {
        if (seconds <= 0)
        {
            return "—";
        }

        TimeSpan span = TimeSpan.FromSeconds(seconds);
        return string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalDays}:{span.Hours:00}:{span.Minutes:00}:{span.Seconds:00}");
    }

    private static string FormatLinkSpeed(long bitsPerSecond)
    {
        if (bitsPerSecond <= 0)
        {
            return "—";
        }

        return bitsPerSecond >= 1_000_000_000
            ? (bitsPerSecond / 1_000_000_000d).ToString("0.#", CultureInfo.InvariantCulture) + " Gbps"
            : (bitsPerSecond / 1_000_000d).ToString("0.#", CultureInfo.InvariantCulture) + " Mbps";
    }

    private static DiskHardwareInfo? FindDisk(HardwareOverview hardware, int sourceIndex)
    {
        for (int i = 0; i < hardware.Disks.Count; i++)
        {
            if (hardware.Disks[i].Index == sourceIndex)
            {
                return hardware.Disks[i];
            }
        }

        return sourceIndex >= 0 && sourceIndex < hardware.Disks.Count ? hardware.Disks[sourceIndex] : null;
    }

    private static AdapterHardwareInfo? FindAdapter(HardwareOverview hardware, string name)
    {
        for (int i = 0; i < hardware.NetworkAdapters.Count; i++)
        {
            if (string.Equals(hardware.NetworkAdapters[i].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return hardware.NetworkAdapters[i];
            }
        }

        return null;
    }

    private static GpuHardwareInfo? FindGpu(HardwareOverview hardware, string? name)
    {
        for (int i = 0; i < hardware.Gpus.Count; i++)
        {
            if (string.Equals(hardware.Gpus[i].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return hardware.Gpus[i];
            }
        }

        return hardware.Gpus.Count > 0 ? hardware.Gpus[0] : null;
    }
}
