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
    string? ModelName = null);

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

    protected override void OnUnmount()
    {
        UnsubscribeModel();
        _sidebarSplitter.CancelActiveDrag();
        // Drop any transient element references so the unmounted page tree can be collected.
        _dragResourceCaptureTarget = null;
        _resourceItemRefs.Clear();
        _resourceRects.Clear();
        _liveUpdaters.Clear();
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

        string previousKey = _liveStructureKey;
        bool hadKey = _hasLiveStructureKey;
        RefreshLiveData(model, model.Ui.Peek(), model.Hardware.Peek(), model.HardwareLoading.Peek());
        if (hadKey && !string.Equals(previousKey, _liveStructureKey, StringComparison.Ordinal))
        {
            _structureRevision.Value++;
            return;
        }

        for (int i = 0; i < _liveUpdaters.Count; i++)
        {
            _liveUpdaters[i]();
        }

        _liveRevision.Value++;
    }

    private void RefreshLiveData(AppModel model, UiState ui, HardwareOverview hardware, bool hardwareLoading)
    {
        SnapshotView snapshot = model.Snapshot.Peek();
        _liveSnapshot = snapshot;
        _liveUi = ui;
        _liveHardware = hardware;
        _liveHardwareLoading = hardwareLoading;
        _chartWindow = Math.Clamp(model.Settings.Refresh.ChartWindowSeconds, 60, 300);
        List<PerformanceResource> resources = BuildResources(model, snapshot, hardware, includeSeries: true, cache: _resourceCache);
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
        RefreshLiveData(model, ui, hardware, hardwareLoading);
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
        AddResource(resources, cache, new PerformanceResource("cpu", PerformanceResourceKind.Cpu, "C", "CPU", cpuSubtitle, MetricFormatter.FormatPercent(cpuPercent), cpuPercent, 100, includeSeries ? WindowedCached(history.Cpu, window, cache) : [], [], null, 0, 0));

        double? memoryPercentNullable = system.Memory.UsedPercent;
        string memorySubtitle = (system.Memory.UsedBytes.HasValue ? MetricFormatter.FormatBytes(system.Memory.UsedBytes.Value) : "—")
            + " / " + (system.Memory.TotalBytes.HasValue ? MetricFormatter.FormatBytes(system.Memory.TotalBytes.Value) : "—");
        AddResource(resources, cache, new PerformanceResource("memory", PerformanceResourceKind.Memory, "M", "内存", memorySubtitle, MetricFormatter.FormatPercent(memoryPercentNullable), memoryPercentNullable, 100, includeSeries ? WindowedCached(history.Memory, window, cache) : [], [], null, 1, 0));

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
                i));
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
                i));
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
                string.IsNullOrWhiteSpace(gpu.Name) ? null : gpu.Name));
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
                0));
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
                0));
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

    private Node LiveRegion(Func<Node> content) => new LiveRegionHost
    {
        Revision = _liveRevision,
        Content = content,
        Language = Model?.Settings.Language.Preference ?? LanguagePreference.SimplifiedChinese,
    };

    private double ResolveLiveMax(string resourceId, double fallback) =>
        _liveResourcesById.TryGetValue(resourceId, out PerformanceResource? live) ? live.ChartMax : fallback;

    private PerformanceResource ResolveLiveResource(string resourceId, PerformanceResource fallback) =>
        _liveResourcesById.TryGetValue(resourceId, out PerformanceResource? live) ? live : fallback;

    private sealed class LiveRegionHost : Component
    {
        public State<int>? Revision { get; set; }

        public Func<Node>? Content { get; set; }

        public LanguagePreference Language { get; set; }

        protected override Node Build()
        {
            if (Revision is not null)
            {
                _ = Revision.Value;
            }

            Loc.Use(Language);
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
        model.SetPerformanceResourceOrder(order, nextActive < 0 ? 0 : nextActive);
        return order;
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
            nodes.Add(LiveRegion(() => BuildBluetoothOverview(model, _liveSnapshot)));
            return nodes;
        }

        if (ui.PerfDetail)
        {
            nodes.Add(LiveRegion(() => BuildDetail(model, _liveSnapshot, _liveUi, _liveCurrent ?? current, _liveHardware, _liveHardwareLoading)));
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
            return LiveRegion(() => BuildGpuOverview(model, _liveSnapshot, _liveUi, _liveCurrent ?? current, _liveHardware, _liveRevision));
        }

        bool logicalCpu = current.Kind == PerformanceResourceKind.Cpu && ui.CpuChartMode == CpuChartMode.Logical;
        return new Div
        {
            Class = "wt-perf-overview" + (logicalCpu ? " is-cores" : string.Empty),
            Children =
            [
                BuildChartHead(model, snapshot, ui, current),
                BuildChartBody(model, snapshot, ui, current),
                LiveRegion(() => BuildStatsCard(model, _liveSnapshot, _liveCurrent ?? current, _liveHardware)),
            ],
        };
    }

    private static readonly Func<double?, string> FormatBytesValue = static value => MetricFormatter.FormatBytes(value);
    private static readonly Func<double?, string> FormatCompressedBytes = static value => MetricFormatter.FormatCompressedBytes(value);

    private static Node BuildGpuOverview(AppModel model, SnapshotView snapshot, UiState ui, PerformanceResource resource, HardwareOverview hardware, State<int>? liveRevision)
    {
        int window = Math.Clamp(model.Settings.Refresh.ChartWindowSeconds, 60, 300);
        bool dark = ShellPage.ResolveDark(model, ui);
        int index = resource.SourceIndex;
        GpuAdapterMetrics? gpu = index >= 0 && index < snapshot.System.Gpus.Count ? snapshot.System.Gpus[index] : null;
        GpuHardwareInfo? gpuHw = gpu is null ? null : FindGpu(hardware, gpu.Name);
        long dedicatedTotal = (gpu?.DedicatedMemoryBytes ?? 0) + Math.Max(0L, gpuHw?.HardwareReservedBytes ?? 0L);
        long sharedTotal = gpu?.SharedMemoryBytes ?? 0;
        double? dedicatedUsed = gpu is not null && gpu.DedicatedMemoryUsedBytes.HasValue ? gpu.DedicatedMemoryUsedBytes.Value : null;
        double? sharedUsed = gpu is not null && gpu.SharedMemoryUsedBytes.HasValue ? gpu.SharedMemoryUsedBytes.Value : null;
        double? totalUsed = dedicatedUsed is not null && sharedUsed is not null ? dedicatedUsed.Value + sharedUsed.Value : null;

        IReadOnlyList<GpuEngineSample> engines = gpu?.Engines ?? Array.Empty<GpuEngineSample>();
        IReadOnlyList<double?> dedicatedSeries = model.History.GpuDedicatedUsed(index);
        IReadOnlyList<double?> sharedSeries = model.History.GpuSharedUsed(index);
        string dedicatedPair = MetricFormatter.FormatMemoryPair(dedicatedUsed, dedicatedTotal > 0 ? dedicatedTotal : null);
        string sharedPair = MetricFormatter.FormatMemoryPair(sharedUsed, sharedTotal > 0 ? sharedTotal : null);

        Node engineBlock = BuildGpuEnginesBlock(model, ui, index, engines, window, dark, liveRevision);

        var dedicatedBlock = new Div
        {
            Class = "wt-gpu-block",
            Children =
            [
                new Div
                {
                    Class = "wt-gpu-chart-row",
                    Children =
                    [
                        new Text("专用 GPU 内存利用率") { Class = "wt-gpu-chart-title" },
                        new Text(MetricFormatter.FormatMemoryPair(dedicatedUsed, dedicatedTotal > 0 ? dedicatedTotal : null, spaced: true)) { Class = "wt-gpu-chart-cap" },
                    ],
                },
                new Div
                {
                    Class = "wt-gpu-mem-plot",
                    AriaLabel = Loc.ChartAria("专用 GPU 内存利用率", window),
                    Children =
                    [
                        new ChartAreaView
                        {
                            SeriesA = dedicatedSeries,
                            Max = Math.Max(1, dedicatedTotal),
                            ColorA = "#06b6d4",
                            WindowSeconds = window,
                            Dark = dark,
                            SeriesALabel = "专用 GPU 内存",
                            FormatA = FormatBytesValue,
                            LiveRevision = liveRevision,
                        },
                    ],
                },
            ],
        };

        var sharedBlock = new Div
        {
            Class = "wt-gpu-block",
            Children =
            [
                new Div
                {
                    Class = "wt-gpu-chart-row",
                    Children =
                    [
                        new Text("共享 GPU 内存利用率") { Class = "wt-gpu-chart-title" },
                        new Text(MetricFormatter.FormatMemoryPair(sharedUsed, sharedTotal > 0 ? sharedTotal : null, spaced: true)) { Class = "wt-gpu-chart-cap" },
                    ],
                },
                new Div
                {
                    Class = "wt-gpu-mem-plot",
                    AriaLabel = Loc.ChartAria("共享 GPU 内存利用率", window),
                    Children =
                    [
                        new ChartAreaView
                        {
                            SeriesA = sharedSeries,
                            Max = Math.Max(1, sharedTotal),
                            ColorA = "#8b5cf6",
                            WindowSeconds = window,
                            Dark = dark,
                            SeriesALabel = "共享 GPU 内存",
                            FormatA = FormatBytesValue,
                            LiveRevision = liveRevision,
                        },
                    ],
                },
            ],
        };

        var root = new Div
        {
            Class = "wt-gpu-overview",
            Children =
            [
                engineBlock,
                dedicatedBlock,
                sharedBlock,
                BuildGpuStats(gpu, gpuHw, dedicatedTotal, sharedTotal, dedicatedUsed, sharedUsed, totalUsed),
            ],
        };
        root.OnPointerDown = e =>
        {
            if (e.Button == PointerButtons.Right)
            {
                e.PreventDefault();
                e.StopPropagation();
                model.OpenContextMenu(BuildChartMenu(model, ui, resource, e.Position.X, e.Position.Y));
            }
        };

        return root;
    }

    private const int GpuSingleEngineSlot = 4;

    private static Node BuildGpuEnginesBlock(
        AppModel model,
        UiState ui,
        int adapterIndex,
        IReadOnlyList<GpuEngineSample> engines,
        int window,
        bool dark,
        State<int>? liveRevision)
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
            singleGrid.Children.Add(BuildGpuEngineCard(model, adapterIndex, GpuSingleEngineSlot, engine, engines, window, dark, menuOpen, rightColumn: false, single: true, liveRevision));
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
            grid.Children.Add(BuildGpuEngineCard(model, adapterIndex, slot, engine, engines, window, dark, menuOpen, rightColumn, single: false, liveRevision));
        }

        block.Children.Add(grid);
        return block;
    }

    private static Node BuildGpuEngineCard(
        AppModel model,
        int adapterIndex,
        int slot,
        GpuEngineSample engine,
        IReadOnlyList<GpuEngineSample> engines,
        int window,
        bool dark,
        bool menuOpen,
        bool rightColumn,
        bool single,
        State<int>? liveRevision = null)
    {
        string utilization = MetricFormatter.FormatPercent(engine.UtilizationPercent);
        int capturedSlot = slot;
        var selector = new Div
        {
            Class = "wt-gpu-engine-select" + (menuOpen ? " open" : string.Empty),
            Role = Role.Button,
            TabIndex = 0,
            AriaLabel = single
                ? Loc.T("选择 GPU 引擎")
                : Loc.T("选择 GPU 引擎") + " " + (slot + 1).ToString(CultureInfo.InvariantCulture),
        };
        selector.Attributes["title"] = Loc.T("选择 GPU 引擎");
        selector.Children.Add(UiKit.Icon(WtIcons.ChevronDown, 12));
        selector.Children.Add(new Text(engine.EngineType) { Class = "wt-gpu-engine-select-name" });
        selector.OnClick = e =>
        {
            e.StopPropagation();
            model.ToggleGpuEngineMenu(adapterIndex, capturedSlot);
        };
        selector.OnKeyDown = e =>
        {
            if (e.Key is "Enter" or " " or "ArrowDown")
            {
                e.PreventDefault();
                e.StopPropagation();
                model.ToggleGpuEngineMenu(adapterIndex, capturedSlot);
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
                    new Text(utilization) { Class = "wt-gpu-engine-val" },
                ],
            },
            new Div
            {
                Class = "wt-gpu-engine-plot",
                AriaLabel = Loc.ChartAria(engine.EngineType, window),
                Children =
                [
                    new ChartAreaView
                    {
                        SeriesA = model.History.GpuEngine(adapterIndex, engine.EngineType),
                        Max = 100,
                        ColorA = "#3b82f6",
                        WindowSeconds = window,
                        Dark = dark,
                        SeriesALabel = engine.EngineType,
                        FormatA = FormatPercentValue,
                        LiveRevision = liveRevision,
                    },
                ],
            },
        };
        if (menuOpen)
        {
            cardChildren.Add(BuildGpuEngineMenu(model, adapterIndex, capturedSlot, engine.EngineType, engines, rightColumn));
        }

        var card = new Div
        {
            Class = "wt-gpu-engine-card" + (single ? " is-single" : string.Empty) + (menuOpen ? " menu-open" : string.Empty),
            Children = cardChildren,
        };
        card.Attributes["title"] = engine.EngineType + " · " + utilization;
        return card;
    }

    private static Node BuildGpuEngineMenu(
        AppModel model,
        int adapterIndex,
        int slot,
        string selected,
        IReadOnlyList<GpuEngineSample> engines,
        bool alignRight)
    {
        int columns = engines.Count <= 8 ? 1 : engines.Count <= 16 ? 2 : 3;
        int rows = (engines.Count + columns - 1) / columns;
        var menu = new Div
        {
            Class = "wt-gpu-engine-menu cols-" + columns.ToString(CultureInfo.InvariantCulture) + (alignRight ? " align-right" : string.Empty),
            Role = Role.Menu,
            AriaLabel = Loc.T("GPU 引擎列表"),
            Style = string.Create(CultureInfo.InvariantCulture, $"grid-template-rows:repeat({rows},minmax(27px,auto));"),
        };
        for (int i = 0; i < engines.Count; i++)
        {
            GpuEngineSample option = engines[i];
            bool active = string.Equals(option.EngineType, selected, StringComparison.OrdinalIgnoreCase);
            string percent = MetricFormatter.FormatPercent(option.UtilizationPercent);
            int capturedAdapter = adapterIndex;
            int capturedSlot = slot;
            string capturedEngine = option.EngineType;
            var item = new Div
            {
                Class = "wt-gpu-engine-item" + (active ? " active" : string.Empty),
                Role = Role.MenuItem,
                TabIndex = 0,
                AriaLabel = option.EngineType + " " + percent,
                Children =
                [
                    new Text(option.EngineType) { Class = "wt-gpu-engine-item-name" },
                    new Text(percent) { Class = "wt-gpu-engine-item-val" },
                ],
            };
            item.OnClick = e =>
            {
                e.StopPropagation();
                model.SelectGpuEngine(capturedAdapter, capturedSlot, capturedEngine);
            };
            item.OnKeyDown = e =>
            {
                if (e.Key is "Enter" or " ")
                {
                    e.PreventDefault();
                    e.StopPropagation();
                    model.SelectGpuEngine(capturedAdapter, capturedSlot, capturedEngine);
                }
            };
            menu.Children.Add(item);
        }

        return menu;
    }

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

    private static Node BuildGpuStats(
        GpuAdapterMetrics? gpu,
        GpuHardwareInfo? gpuHw,
        long dedicatedTotal,
        long sharedTotal,
        double? dedicatedUsed,
        double? sharedUsed,
        double? totalUsed)
    {
        long totalCapacity = dedicatedTotal + sharedTotal;
        var metrics = new List<(string Label, string Value)>
        {
            ("利用率", MetricFormatter.FormatPercent(gpu is not null && gpu.UtilizationPercent.HasValue ? gpu.UtilizationPercent.Value : null)),
            ("专用 GPU 内存", MetricFormatter.FormatMemoryPair(dedicatedUsed, dedicatedTotal > 0 ? dedicatedTotal : null)),
            ("GPU 内存", MetricFormatter.FormatMemoryPair(totalUsed, totalCapacity > 0 ? totalCapacity : null)),
            ("共享 GPU 内存", MetricFormatter.FormatMemoryPair(sharedUsed, sharedTotal > 0 ? sharedTotal : null)),
            ("GPU 温度", gpu is not null && gpu.TemperatureCelsius.HasValue ? MetricFormatter.FormatTemperature(gpu.TemperatureCelsius.Value) : MetricFormatter.NotAvailable),
        };
        var facts = new List<(string Label, string Value)>
        {
            ("驱动程序版本", gpuHw?.DriverVersion ?? gpu?.DriverVersion ?? MetricFormatter.NotAvailable),
            ("驱动程序日期", gpuHw?.DriverDate ?? MetricFormatter.NotAvailable),
            ("DirectX 版本", gpuHw?.DirectXVersion ?? MetricFormatter.NotAvailable),
            ("物理位置", FormatGpuLocation(gpuHw)),
            ("为硬件保留的内存", gpuHw?.HardwareReservedBytes is { } reserved ? MetricFormatter.FormatBytes(reserved) : MetricFormatter.NotAvailable),
        };
        return BuildSummaryStats("is-gpu", metrics, facts);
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
            body.Children.Add(LiveRegion(() => BuildCoresBlock(model, _liveSnapshot, expanded: true, window, dark)));
        }
        else if (resource.Kind == PerformanceResourceKind.Cpu && ui.CpuChartMode == CpuChartMode.Numa)
        {
            body.Class += " is-numa";
            body.Children.Add(LiveRegion(() => BuildNumaGrid(model, _liveSnapshot, window, dark, _liveRevision)));
        }
        else
        {
            var tile = new Div { Class = "wt-chart-tile" };
            if (resource.Kind == PerformanceResourceKind.Battery)
            {
                body.Class += " is-battery";
                string[] axis = BuildAxisLabels(100, network: false);
                tile.Children.Add(BuildChartPlot(resource.SeriesA, null, 100, "#22c55e", null, window, Loc.ChartAria(resource.Title, window), axis,
                    dark, "剩余电量", FormatPercentValue, null, null));
                body.Children.Add(tile);
                body.Children.Add(LiveRegion(() =>
                {
                    SnapshotView liveSnapshot = _liveSnapshot;
                    BatteryMetrics battery = MergeBattery(liveSnapshot.System.Battery, _liveHardware.Battery);
                    return BuildBatteryExtras(model, battery, window, dark, _liveRevision);
                }));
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
                    dark, labelA, formatA, labelB, formatB, maxProvider, resource.Kind == PerformanceResourceKind.Network));
                body.Children.Add(tile);

                switch (resource.Kind)
                {
                    case PerformanceResourceKind.Memory:
                        body.Children.Add(LiveRegion(() => BuildMemoryExtras(_liveSnapshot.System.Memory)));
                        break;
                    case PerformanceResourceKind.Disk:
                        if (resource.SourceIndex >= 0 && resource.SourceIndex < snapshot.System.Disks.Count)
                        {
                            int diskIndex = resource.SourceIndex;
                            body.Children.Add(LiveRegion(() =>
                            {
                                SnapshotView liveSnapshot = _liveSnapshot;
                                if (diskIndex < 0 || diskIndex >= liveSnapshot.System.Disks.Count)
                                {
                                    return new Div { Class = "wt-extra-block" };
                                }

                                return BuildDiskExtras(model, liveSnapshot.System.Disks[diskIndex], diskIndex, window, dark, _liveRevision);
                            }));
                        }

                        break;
                    case PerformanceResourceKind.Gpu:
                        if (resource.SourceIndex >= 0 && resource.SourceIndex < snapshot.System.Gpus.Count)
                        {
                            int gpuIndex = resource.SourceIndex;
                            body.Children.Add(LiveRegion(() =>
                            {
                                SnapshotView liveSnapshot = _liveSnapshot;
                                if (gpuIndex < 0 || gpuIndex >= liveSnapshot.System.Gpus.Count)
                                {
                                    return new Div { Class = "wt-extra-block" };
                                }

                                return BuildGpuExtras(liveSnapshot.System.Gpus[gpuIndex]);
                            }));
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
        bool networkAxis = false)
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

    private static Node LegendItem(string color, string label, string? value = null)
    {
        var item = new Div { Class = "wt-legend-item" };
        var dot = new Span { Class = "wt-legend-dot" };
        dot.Style = "background:" + color + ";";
        item.Children.Add(dot);
        item.Children.Add(new Span(label));
        if (!string.IsNullOrEmpty(value))
        {
            item.Children.Add(new Span(value) { Class = "wt-legend-value" });
        }

        return item;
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

    private Node BuildCoresBlock(AppModel model, SnapshotView snapshot, bool expanded, int window, bool dark)
    {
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
            return BuildVirtualCoresBlock(block, model, cores, window, dark);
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
            grid.Children.Add(BuildCoreCard(model, cores[i], window, dark));
        }

        block.Children.Add(grid);
        return block;
    }

    private Node BuildVirtualCoresBlock(Div block, AppModel model, IReadOnlyList<CpuCoreSample> cores, int window, bool dark)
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
            grid.Children.Add(BuildCoreCard(model, cores[i], window, dark));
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

    private static Node BuildCoreCard(AppModel model, CpuCoreSample core, int window, bool dark)
    {
        IReadOnlyList<double?> series = Windowed(model.History.CpuCore(core.Index), window);
        string frequency = MetricFormatter.FormatFrequencyMhz(core.CurrentFrequencyMhz);
        string utilization = MetricFormatter.FormatPercent(core.UtilizationPercent);
        string index = core.Index.ToString(CultureInfo.InvariantCulture);
        var card = new Div
        {
            Class = "wt-core",
            AriaLabel = string.Create(CultureInfo.InvariantCulture, $"CPU {index}, {frequency}, {utilization}"),
            Children =
            [
                new Div
                {
                    Class = "wt-core-top",
                    Children =
                    [
                        new Text(frequency) { Class = "wt-core-freq" },
                        new Text(utilization) { Class = "wt-core-util" },
                    ],
                },
                new Div
                {
                    Class = "wt-core-chart",
                    Children =
                    [
                        new Div { Class = "wt-core-index-layer", Children = [Charts.CoreIndex(index)] },
                        Charts.CoreChart(series, dark, 160, 56),
                    ],
                },
            ],
        };
        card.Attributes["title"] = Loc.T(CpuCoreFrequencyTooltipText);
        return card;
    }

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

    private static Node BuildNumaGrid(AppModel model, SnapshotView snapshot, int window, bool dark, State<int>? liveRevision = null)
    {
        IReadOnlyList<CpuNumaNodeSample> nodes = snapshot.System.Cpu.NumaNodes;
        if (nodes.Count == 0)
        {
            return new Div { Class = "wt-notice-box", Children = [new Text("当前系统为单 NUMA 节点或未提供节点处理器掩码数据。")] };
        }

        var grid = new Div { Class = "wt-numa-grid" };
        for (int i = 0; i < nodes.Count; i++)
        {
            CpuNumaNodeSample node = nodes[i];
            IReadOnlyList<double?> series = Windowed(model.History.NumaNode(node.NodeIndex), window);
            grid.Children.Add(new Div
            {
                Class = "wt-numa-card",
                AriaLabel = "NUMA 节点 " + node.NodeIndex.ToString(CultureInfo.InvariantCulture) + " " + MetricFormatter.FormatPercent(node.UtilizationPercent),
                Children =
                [
                    new Div
                    {
                        Class = "wt-numa-head",
                        Children =
                        [
                            new Text("NUMA 节点 " + node.NodeIndex.ToString(CultureInfo.InvariantCulture)) { Class = "wt-numa-title" },
                            new Text(MetricFormatter.FormatPercent(node.UtilizationPercent)) { Class = "wt-numa-val" },
                        ],
                    },
                    new Text("处理器利用率聚合 · " + window.ToString(CultureInfo.InvariantCulture) + " 秒窗口") { Class = "wt-numa-sub" },
                    new Div
                    {
                        Class = "wt-numa-host",
                        Children =
                        [
                            new ChartAreaView
                            {
                                SeriesA = series,
                                Max = 100,
                                ColorA = "#3b82f6",
                                WindowSeconds = window,
                                Dark = dark,
                                SeriesALabel = "利用率",
                                FormatA = FormatPercentValue,
                                Width = 320,
                                Height = 110,
                                LiveRevision = liveRevision,
                            },
                        ],
                    },
                ],
            });
        }

        return grid;
    }

    private static Node BuildMemoryExtras(MemorySystemMetrics memory)
    {
        double? total = memory.TotalBytes.HasValue ? memory.TotalBytes.Value : null;
        if (total is null or <= 0)
        {
            return new Div { Class = "wt-extra-block", Children = [new Text("内存总量不可用") { Class = "wt-notice-box" }] };
        }

        double? used = memory.UsedBytes.HasValue
            ? Math.Max(0d, memory.UsedBytes.Value)
            : memory.AvailableBytes.HasValue
                ? Math.Max(0d, total.Value - memory.AvailableBytes.Value)
                : null;
        double? modified = memory.ModifiedBytes.HasValue ? Math.Max(0d, memory.ModifiedBytes.Value) : null;
        double? standby = memory.StandbyBytes.HasValue ? Math.Max(0d, memory.StandbyBytes.Value) : null;
        double? free = memory.FreeBytes.HasValue ? Math.Max(0d, memory.FreeBytes.Value) : null;
        // The four composition segments are mutually exclusive: active working-set pages
        // (used excluding dirty pages), Modified, Standby and Free.
        double? active = used.HasValue
            ? modified.HasValue ? Math.Max(0d, used.Value - modified.Value) : used.Value
            : null;

        var bar = new Div { Class = "wt-comp-bar", AriaLabel = "内存组合条" };
        AddMemorySegment(bar, active is { } activeBytes ? activeBytes / total.Value * 100d : 0d, "wt-mem-used");
        AddMemorySegment(bar, modified is { } modifiedBytes ? modifiedBytes / total.Value * 100d : 0d, "wt-mem-modified");
        AddMemorySegment(bar, standby is { } standbyBytes ? standbyBytes / total.Value * 100d : 0d, "wt-mem-standby");
        AddMemorySegment(bar, free is { } freeBytes ? freeBytes / total.Value * 100d : 0d, "wt-mem-free");

        var legend = new Div { Class = "wt-comp-legend" };
        legend.Children.Add(CompLegendItem("wt-mem-used", Loc.T("使用中", "memory"), active));
        legend.Children.Add(CompLegendItem("wt-mem-modified", Loc.T("已修改", "memory"), modified));
        legend.Children.Add(CompLegendItem("wt-mem-standby", Loc.T("备用", "memory"), standby));
        legend.Children.Add(CompLegendItem("wt-mem-free", Loc.T("空闲", "memory"), free));
        return new Div
        {
            Class = "wt-extra-block is-fixed",
            Children =
            [
                new Div
                {
                    Class = "wt-extra-head",
                    Children = [new Text("内存组合"), new Span("共 " + MetricFormatter.FormatBytes(total)) { Class = "wt-muted" }],
                },
                bar,
                legend,
            ],
        };
    }

    private static Node CompLegendItem(string swatchClass, string label, double? bytes)
    {
        return new Div
        {
            Class = "wt-comp-legend-item",
            Children =
            [
                new Span { Class = "wt-legend-dot " + swatchClass },
                new Span(label),
                new Text(MetricFormatter.FormatBytes(bytes)) { Class = "wt-comp-legend-value" },
            ],
        };
    }

    private static void AddMemorySegment(Div bar, double percent, string cls)
    {
        if (percent <= 0)
        {
            return;
        }

        bar.Children.Add(new Div
        {
            Class = "wt-mem-seg " + cls,
            Style = $"width:{Math.Clamp(percent, 0, 100).ToString("0.##", CultureInfo.InvariantCulture)}%;",
        });
    }

    private static Node BuildDiskExtras(AppModel model, DiskDeviceMetrics disk, int index, int window, bool dark, State<int>? liveRevision = null)
    {
        IReadOnlyList<double?> read = Windowed(model.History.DiskRead(index), window);
        IReadOnlyList<double?> write = Windowed(model.History.DiskWrite(index), window);
        double max = 1;
        for (int i = 0; i < read.Count; i++)
        {
            if (read[i] is { } r && r > max)
            {
                max = r;
            }

            if (i < write.Count && write[i] is { } w && w > max)
            {
                max = w;
            }
        }

        var legend = new Div { Class = "wt-legend" };
        legend.Children.Add(LegendItem("#10b981", "读取", MetricFormatter.FormatBytesPerSecond(disk.ReadBytesPerSecond.HasValue ? disk.ReadBytesPerSecond.Value : null)));
        legend.Children.Add(LegendItem("#f59e0b", "写入", MetricFormatter.FormatBytesPerSecond(disk.WriteBytesPerSecond.HasValue ? disk.WriteBytesPerSecond.Value : null)));
        return new Div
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
                            Max = NiceMax(max),
                            ColorA = "#10b981",
                            ColorB = "#f59e0b",
                            WindowSeconds = window,
                            Dark = dark,
                            SeriesALabel = "读取",
                            SeriesBLabel = "写入",
                            FormatA = FormatByteRateValue,
                            FormatB = FormatByteRateValue,
                            Width = 620,
                            Height = 92,
                            LiveRevision = liveRevision,
                        },
                    ],
                },
            ],
        };
    }

    private static Node BuildGpuExtras(GpuAdapterMetrics gpu)
    {
        var chips = new Div { Class = "wt-engine-chips" };
        IReadOnlyList<GpuEngineSample> engines = gpu.Engines;
        int shown = 0;
        for (int i = 0; i < engines.Count && shown < 6; i++)
        {
            GpuEngineSample engine = engines[i];
            var chip = new Div
            {
                Class = "wt-engine-chip",
                Children =
                [
                    new Span { Class = "wt-engine-dot" },
                    new Text(engine.EngineType),
                    new Text(MetricFormatter.FormatPercent(engine.UtilizationPercent)) { Class = "wt-engine-val" },
                ],
            };
            chips.Children.Add(chip);
            shown++;
        }

        string temp = gpu.TemperatureCelsius.HasValue ? "温度 " + MetricFormatter.FormatTemperature(gpu.TemperatureCelsius.Value) : "温度 —";
        var children = new NodeList
        {
            new Div
            {
                Class = "wt-extra-head",
                Children = [new Text("GPU 引擎与内存"), new Span(temp) { Class = "wt-muted" }],
            },
        };
        if (engines.Count > 0)
        {
            children.Add(chips);
        }

        double dedicatedTotal = gpu.DedicatedMemoryBytes;
        double dedicatedUsed = gpu.DedicatedMemoryUsedBytes.HasValue ? gpu.DedicatedMemoryUsedBytes.Value : 0;
        children.Add(MemoryBarRow("专用 GPU 内存",
            MetricFormatter.FormatBytes(gpu.DedicatedMemoryUsedBytes.HasValue ? dedicatedUsed : null) + " / " + MetricFormatter.FormatBytes(dedicatedTotal),
            dedicatedTotal > 0 ? dedicatedUsed / dedicatedTotal * 100 : 0, "wt-gpu-dedicated"));
        double sharedTotal = gpu.SharedMemoryBytes;
        double sharedUsed = gpu.SharedMemoryUsedBytes.HasValue ? gpu.SharedMemoryUsedBytes.Value : 0;
        children.Add(MemoryBarRow("共享 GPU 内存",
            MetricFormatter.FormatBytes(gpu.SharedMemoryUsedBytes.HasValue ? sharedUsed : null) + " / " + MetricFormatter.FormatBytes(sharedTotal),
            sharedTotal > 0 ? sharedUsed / sharedTotal * 100 : 0, "wt-gpu-shared"));
        return new Div { Class = "wt-extra-block", Children = children };
    }

    private static Node MemoryBarRow(string label, string value, double percent, string cls)
    {
        var fill = new Div { Class = "wt-mem-bar-fill " + cls };
        fill.Style = "width:" + Math.Clamp(percent, 0, 100).ToString("0.#", CultureInfo.InvariantCulture) + "%;";
        return new Div
        {
            Class = "wt-mem-bar-row",
            Children =
            [
                new Div
                {
                    Class = "wt-mem-bar-top",
                    Children = [new Text(label), new Text(value)],
                },
                new Div { Class = "wt-mem-bar", Children = [fill] },
            ],
        };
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

    private static Node BuildBatteryExtras(AppModel model, BatteryMetrics battery, int window, bool dark, State<int>? liveRevision = null)
    {
        string remaining = battery.EstimatedRemainingMinutes.HasValue ? FormatMinutes(battery.EstimatedRemainingMinutes.Value) : MetricFormatter.NotAvailable;
        string powerText = battery.DischargePowerWatts.HasValue ? MetricFormatter.FormatWatts(battery.DischargePowerWatts.Value) : MetricFormatter.NotAvailable;
        var tiles = new Div
        {
            Class = "wt-battery-tiles",
            Children =
            [
                QuickTile(remaining, "预计剩余时间"),
                QuickTile(powerText, "放电功率（估算）"),
                QuickTile(MetricFormatter.FormatPercent(battery.HealthPercent.HasValue ? battery.HealthPercent.Value : null), "健康度"),
                QuickTile(battery.CycleCount.HasValue ? battery.CycleCount.Value.ToString(CultureInfo.InvariantCulture) : MetricFormatter.NotAvailable, "循环次数"),
            ],
        };

        IReadOnlyList<double?> power = Windowed(model.History.BatteryPower, window);
        double max = 1;
        for (int i = 0; i < power.Count; i++)
        {
            if (power[i] is { } p && p > max)
            {
                max = p;
            }
        }

        var powerBlock = new Div
        {
            Class = "wt-extra-block wt-extra-chart",
            Children =
            [
                new Div
                {
                    Class = "wt-extra-head",
                    Children = [new Text("放电功率趋势（估算）"), LegendItem("#f59e0b", "当前", powerText)],
                },
                new Div
                {
                    Class = "wt-subchart-host",
                    Children =
                    [
                        new ChartAreaView
                        {
                            SeriesA = power,
                            Max = NiceMax(max),
                            ColorA = "#f59e0b",
                            WindowSeconds = window,
                            Dark = dark,
                            SeriesALabel = "放电功率",
                            FormatA = FormatWattsValue,
                            Width = 620,
                            Height = 92,
                            LiveRevision = liveRevision,
                        },
                    ],
                },
            ],
        };
        return new Div { Class = "wt-battery-extras", Children = [tiles, powerBlock] };
    }

    private static Node QuickTile(string value, string label) => new Div
    {
        Class = "wt-quick-tile",
        Children = [new Text(value) { Class = "wt-quick-tile-value" }, new Text(label) { Class = "wt-quick-tile-label" }],
    };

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

    private static string BuildSeriesTsv(PerformanceResource resource)
    {
        var builder = new StringBuilder(Loc.T("秒\t") + Loc.T(resource.Title));
        if (resource.SeriesB.Count > 0)
        {
            builder.Append('\t').Append(Loc.T(resource.SeriesBLabel ?? "发送"));
        }

        builder.AppendLine();
        for (int i = 0; i < resource.SeriesA.Count; i++)
        {
            int seconds = i - resource.SeriesA.Count + 1;
            builder.Append(seconds.ToString(CultureInfo.InvariantCulture)).Append('\t')
                .Append(resource.SeriesA[i] is { } a ? a.ToString("0.###", CultureInfo.InvariantCulture) : "N/A");
            if (resource.SeriesB.Count > i)
            {
                builder.Append('\t').Append(resource.SeriesB[i] is { } b ? b.ToString("0.###", CultureInfo.InvariantCulture) : "N/A");
            }

            builder.AppendLine();
        }

        return builder.ToString();
    }

    private Node BuildStatsCard(AppModel model, SnapshotView snapshot, PerformanceResource resource, HardwareOverview hardware)
    {
        SystemMetrics system = snapshot.System;
        var metrics = new List<(string Label, string Value)>();
        var facts = new List<(string Label, string Value)>();
        IReadOnlyList<string?>? metricNotes = null;
        IReadOnlyList<string?>? metricTooltips = null;
        string kindClass;
        switch (resource.Kind)
        {
            case PerformanceResourceKind.Cpu:
                kindClass = "is-cpu";
                metrics.Add(("利用率", MetricFormatter.FormatPercent(system.Cpu.TotalPercent.HasValue ? system.Cpu.TotalPercent.Value : null)));
                metrics.Add(("速度", MetricFormatter.FormatFrequencyMhz(system.Cpu.CurrentFrequencyMhz.HasValue ? system.Cpu.CurrentFrequencyMhz.Value : null)));
                metrics.Add(("进程", system.Cpu.ProcessCount.ToString(CultureInfo.InvariantCulture)));
                metrics.Add(("线程", system.Cpu.ThreadCount.ToString(CultureInfo.InvariantCulture)));
                metrics.Add(("句柄", system.Cpu.HandleCount.ToString(CultureInfo.InvariantCulture)));
                metrics.Add(("正常运行时间", FormatUptime(DisplayUptimeSeconds(snapshot))));
                metricTooltips = [null, CpuFrequencyTooltipText, null, null, null, null];
                facts.Add(("基准速度", MetricFormatter.FormatFrequencyMhz(
                    system.Cpu.BaseFrequencyMhz.HasValue
                        ? system.Cpu.BaseFrequencyMhz.Value
                        : hardware.Cpu.BaseFrequencyMhz)));
                facts.Add(("插槽", hardware.Cpu.NumaNodes is { } numa ? Math.Max(1, numa).ToString(CultureInfo.InvariantCulture) : "—"));
                facts.Add(("内核", system.Cpu.PhysicalCoreCount.ToString(CultureInfo.InvariantCulture)));
                facts.Add(("逻辑处理器", system.Cpu.LogicalProcessorCount.ToString(CultureInfo.InvariantCulture)));
                facts.Add(("虚拟化", hardware.Cpu.VirtualizationEnabled is { } v ? (v ? "已启用" : "未启用") : "—"));
                facts.Add(("L1 缓存", MetricFormatter.FormatBytes(hardware.Cpu.L1CacheBytes)));
                facts.Add(("L2 缓存", MetricFormatter.FormatBytes(hardware.Cpu.L2CacheBytes)));
                facts.Add(("L3 缓存", MetricFormatter.FormatBytes(hardware.Cpu.L3CacheBytes)));
                break;
            case PerformanceResourceKind.Memory:
                kindClass = "is-memory";
                string usedText = MetricFormatter.FormatBytes(system.Memory.UsedBytes.HasValue ? system.Memory.UsedBytes.Value : null);
                string compressedText = FormatCompressedBytes(system.Memory.CompressedBytes.HasValue ? system.Memory.CompressedBytes.Value : null);
                metrics.Add(("使用中(已压缩)", usedText + " (" + compressedText + ")"));
                metrics.Add(("可用", MetricFormatter.FormatBytes(system.Memory.AvailableBytes.HasValue ? system.Memory.AvailableBytes.Value : null)));
                metrics.Add(("已提交", MetricFormatter.FormatMemoryPair(
                    system.Memory.CommitTotalBytes.HasValue ? system.Memory.CommitTotalBytes.Value : null,
                    system.Memory.CommitLimitBytes.HasValue ? system.Memory.CommitLimitBytes.Value : null)));
                metrics.Add(("已缓存", MetricFormatter.FormatBytes(system.Memory.CachedBytes.HasValue ? system.Memory.CachedBytes.Value : null)));
                metrics.Add(("分页缓冲池", MetricFormatter.FormatBytes(system.Memory.PagedPoolBytes.HasValue ? system.Memory.PagedPoolBytes.Value : null)));
                metrics.Add(("非分页缓冲池", MetricFormatter.FormatBytes(system.Memory.NonPagedPoolBytes.HasValue ? system.Memory.NonPagedPoolBytes.Value : null)));
                facts.Add(("速度", hardware.Memory.SpeedMhz is { } speed ? speed.ToString(CultureInfo.InvariantCulture) + " MT/s" : "—"));
                facts.Add(("已使用的插槽", hardware.Memory.UsedSlots is { } usedSlots
                    ? hardware.Memory.TotalSlots is { } totalSlots
                        ? string.Create(CultureInfo.InvariantCulture, $"{usedSlots}/{totalSlots}")
                        : usedSlots.ToString(CultureInfo.InvariantCulture)
                    : hardware.Memory.TotalSlots is { } totalOnly ? "—/" + totalOnly.ToString(CultureInfo.InvariantCulture) : "—"));
                facts.Add(("外形规格", hardware.Memory.FormFactor ?? "—"));
                facts.Add(("为硬件保留的内存", system.Memory.HardwareReservedBytes.HasValue ? MetricFormatter.FormatBytes(system.Memory.HardwareReservedBytes.Value) : (hardware.Memory.HardwareReservedBytes is { } hr ? MetricFormatter.FormatBytes(hr) : "—")));
                break;
            case PerformanceResourceKind.Disk:
                kindClass = "is-disk";
                DiskDeviceMetrics? disk = resource.SourceIndex < system.Disks.Count ? system.Disks[resource.SourceIndex] : null;
                if (disk is not null)
                {
                    metrics.Add(("活动时间", MetricFormatter.FormatPercent(disk.ActivityPercent.HasValue ? disk.ActivityPercent.Value : null)));
                    metrics.Add(("平均响应", MetricFormatter.FormatLatencyMs(disk.AverageResponseMs.HasValue ? disk.AverageResponseMs.Value : null)));
                    metrics.Add(("读取速度", MetricFormatter.FormatBytesPerSecond(disk.ReadBytesPerSecond.HasValue ? disk.ReadBytesPerSecond.Value : null)));
                    metrics.Add(("写入速度", MetricFormatter.FormatBytesPerSecond(disk.WriteBytesPerSecond.HasValue ? disk.WriteBytesPerSecond.Value : null)));
                    facts.Add(("容量", MetricFormatter.FormatBytes(disk.CapacityBytes)));
                    facts.Add(("可用", MetricFormatter.FormatBytes(disk.FreeBytes)));
                    facts.Add(("类型", disk.MediaType ?? "—"));
                    facts.Add(("系统磁盘", disk.IsSystemDisk ? "是" : "否"));
                    facts.Add(("页面文件", disk.HasPageFile ? "是" : "否"));
                    facts.Add(("模型", disk.Model ?? "—"));
                }

                break;
            case PerformanceResourceKind.Network:
                kindClass = "is-network";
                NetworkAdapterMetrics? adapter = resource.SourceIndex < system.NetworkAdapters.Count ? system.NetworkAdapters[resource.SourceIndex] : null;
                if (adapter is not null)
                {
                    double? sendMbps = adapter.SendMbps.HasValue ? adapter.SendMbps.Value : null;
                    double? receiveMbps = adapter.ReceiveMbps.HasValue ? adapter.ReceiveMbps.Value : null;
                    metrics.Add(("发送", MetricFormatter.FormatNetworkRate(sendMbps)));
                    metrics.Add(("接收", MetricFormatter.FormatNetworkRate(receiveMbps)));
                    metricNotes = [MetricFormatter.FormatNetworkByteRate(sendMbps), MetricFormatter.FormatNetworkByteRate(receiveMbps)];
                    facts.Add(("适配器名称", adapter.Name));
                    facts.Add(("连接类型", (adapter.AdapterType ?? "—") + (adapter.IsVirtual ? "（虚拟）" : string.Empty)));
                    if (adapter.IsWireless)
                    {
                        facts.Add(("SSID", string.IsNullOrWhiteSpace(adapter.Ssid) ? MetricFormatter.NotAvailable : adapter.Ssid!));
                        facts.Add(("信号强度", adapter.SignalQualityPercent is { } signalPercent
                            ? signalPercent.ToString(CultureInfo.InvariantCulture) + "%"
                            : MetricFormatter.NotAvailable));
                    }

                    facts.Add(("DNS 名称", string.IsNullOrWhiteSpace(adapter.DnsName) ? MetricFormatter.NotAvailable : adapter.DnsName!));
                    facts.Add(("IPv4", SensitiveDisplay.Text(model, adapter.Ipv4 ?? "—")));
                    facts.Add(("IPv6", SensitiveDisplay.Text(model, adapter.Ipv6 ?? "—")));
                    facts.Add(("链路速度", FormatLinkSpeed(adapter.LinkSpeedBitsPerSecond)));
                    facts.Add(("MTU", adapter.Mtu > 0 ? adapter.Mtu.ToString(CultureInfo.InvariantCulture) : "—"));
                }

                break;
            case PerformanceResourceKind.Battery:
                kindClass = "is-battery";
                BatteryMetrics battery = MergeBattery(system.Battery, hardware.Battery);
                metrics.Add(("状态", BatteryStateText(battery)));
                metrics.Add(("剩余电量", MetricFormatter.FormatPercent(battery.ChargePercent.HasValue ? battery.ChargePercent.Value : null)));
                metrics.Add(("放电功率（估算）", battery.DischargePowerWatts.HasValue ? MetricFormatter.FormatWatts(battery.DischargePowerWatts.Value) : "—"));
                metrics.Add(("当前容量", MetricFormatter.FormatWh(battery.CurrentCapacityMwh.HasValue ? battery.CurrentCapacityMwh.Value : null)));
                metrics.Add(("预计剩余时间", battery.EstimatedRemainingMinutes.HasValue ? FormatMinutes(battery.EstimatedRemainingMinutes.Value) : "—"));
                facts.Add(("电压", battery.VoltageVolts.HasValue ? battery.VoltageVolts.Value.ToString("0.00", CultureInfo.InvariantCulture) + " V" : "—"));
                facts.Add(("设计容量", MetricFormatter.FormatWh(battery.DesignCapacityMwh.HasValue ? battery.DesignCapacityMwh.Value : null)));
                facts.Add(("满充容量", MetricFormatter.FormatWh(battery.FullChargeCapacityMwh.HasValue ? battery.FullChargeCapacityMwh.Value : null)));
                facts.Add(("健康度", MetricFormatter.FormatPercent(battery.HealthPercent.HasValue ? battery.HealthPercent.Value : null)));
                facts.Add(("循环次数", battery.CycleCount.HasValue ? battery.CycleCount.Value.ToString(CultureInfo.InvariantCulture) : "—"));
                break;
            case PerformanceResourceKind.Npu:
                kindClass = "is-npu";
                NpuMetrics npu = system.Npu;
                metrics.Add(("利用率", MetricFormatter.FormatPercent(npu.UtilizationPercent.HasValue ? npu.UtilizationPercent.Value : null)));
                facts.Add(("引擎", npu.EngineName ?? "—"));
                facts.Add(("内存", MetricFormatter.FormatBytes(npu.MemoryUsedBytes.HasValue ? npu.MemoryUsedBytes.Value : null)));
                break;
            case PerformanceResourceKind.Bluetooth:
                return BuildBluetoothStatsCard(model, system.Bluetooth);
            default:
                kindClass = "is-other";
                break;
        }

        return BuildSummaryStats(kindClass, metrics, facts, metricNotes, metricTooltips);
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
                string category = BluetoothCategoryText(device.Category);
                string address = string.IsNullOrEmpty(device.Address)
                    ? MetricFormatter.NotAvailable
                    : SensitiveDisplay.Text(model, device.Address);
                string status = device.IsConnected switch
                {
                    true => "已连接",
                    false => "已断开",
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
                string aria = string.Create(CultureInfo.InvariantCulture, $"{device.Name}，{category}，{address}，{status}")
                    + (device.IsConnected == true ? "，电量 " + batteryText : string.Empty);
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
                                new Text(device.Name) { Class = "wt-bt-device-name" },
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

    private Node BuildDetail(AppModel model, SnapshotView snapshot, UiState ui, PerformanceResource current, HardwareOverview hardware, bool hardwareLoading)
    {
        SystemMetrics system = snapshot.System;
        var grid = new Div { Class = "wt-detail-grid" };

        switch (current.Kind)
        {
            case PerformanceResourceKind.Cpu:
                {
                    CpuHardwareInfo cpu = hardware.Cpu;
                    grid.Children.Add(InfoCard("处理器信息",
                        ("型号", cpu.Name),
                        ("厂商", cpu.Manufacturer),
                        ("架构", cpu.Architecture),
                        ("家族 / 型号 / 步进", cpu.Family is null && cpu.Model is null ? null : $"{cpu.Family?.ToString(CultureInfo.InvariantCulture) ?? "—"} / {cpu.Model?.ToString(CultureInfo.InvariantCulture) ?? "—"} / {cpu.Stepping?.ToString(CultureInfo.InvariantCulture) ?? "—"}"),
                        ("物理内核 / 逻辑处理器", system.Cpu.PhysicalCoreCount.ToString(CultureInfo.InvariantCulture) + " / " + system.Cpu.LogicalProcessorCount.ToString(CultureInfo.InvariantCulture)),
                        ("P 核 / E 核", cpu.PerformanceCores is null ? "—" : cpu.PerformanceCores.Value.ToString(CultureInfo.InvariantCulture) + " / " + (cpu.EfficiencyCores?.ToString(CultureInfo.InvariantCulture) ?? "—")),
                        (CpuFrequencyDetailKey,
                            MetricFormatter.FormatFrequencyMhz(system.Cpu.CurrentFrequencyMhz.HasValue ? system.Cpu.CurrentFrequencyMhz.Value : null)
                            + " / "
                            + MetricFormatter.FormatFrequencyMhz(system.Cpu.BaseFrequencyMhz.HasValue ? system.Cpu.BaseFrequencyMhz.Value : null)),
                        ("L1 / L2 / L3 缓存", MetricFormatter.FormatBytes(cpu.L1CacheBytes) + " / " + MetricFormatter.FormatBytes(cpu.L2CacheBytes) + " / " + MetricFormatter.FormatBytes(cpu.L3CacheBytes)),
                        ("NUMA 节点", cpu.NumaNodes?.ToString(CultureInfo.InvariantCulture)),
                        ("虚拟化", cpu.VirtualizationEnabled is { } virt ? (virt ? "已启用" : "未启用") : "—")));

                    var instructionCard = new Div { Class = "wt-info-card" };
                    instructionCard.Children.Add(new Text("指令集") { Class = "wt-info-title" });
                    var chips = new Div { Class = "wt-chip-row" };
                    if (cpu.InstructionSets.Count == 0)
                    {
                        chips.Children.Add(new Text(hardware.CollectedAtUnixMs == 0 ? "正在读取…" : "—") { Class = "wt-chip" });
                    }
                    else
                    {
                        foreach (string set in cpu.InstructionSets)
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
                            UiKit.Kv("C1", MetricFormatter.FormatPercent(cpu.C1IdlePercent)),
                        UiKit.Kv("C2", MetricFormatter.FormatPercent(cpu.C2IdlePercent)),
                        UiKit.Kv("C3", MetricFormatter.FormatPercent(cpu.C3IdlePercent)),
                    ],
                    });
                    instructionCard.Children.Add(new Div
                    {
                        Class = "wt-notice-box",
                        Children = [new Text("CPU 温度不可用：WinTask 不安装内核驱动或常驻服务，仅使用 Windows 标准性能接口。")],
                    });
                    grid.Children.Add(instructionCard);
                    break;
                }

            case PerformanceResourceKind.Memory:
                {
                    grid.Children.Add(InfoCard("内存使用",
                        ("物理总量", MetricFormatter.FormatBytes(system.Memory.TotalBytes.HasValue ? system.Memory.TotalBytes.Value : null)),
                        ("可用", MetricFormatter.FormatBytes(system.Memory.AvailableBytes.HasValue ? system.Memory.AvailableBytes.Value : null)),
                        ("使用中", MetricFormatter.FormatBytes(system.Memory.UsedBytes.HasValue ? system.Memory.UsedBytes.Value : null)),
                        ("已压缩", FormatCompressedBytes(system.Memory.CompressedBytes.HasValue ? system.Memory.CompressedBytes.Value : null)),
                        ("已提交 / 上限", MetricFormatter.FormatBytes(system.Memory.CommitTotalBytes.HasValue ? system.Memory.CommitTotalBytes.Value : null) + " / " + MetricFormatter.FormatBytes(system.Memory.CommitLimitBytes.HasValue ? system.Memory.CommitLimitBytes.Value : null)),
                        ("已缓存", MetricFormatter.FormatBytes(system.Memory.CachedBytes.HasValue ? system.Memory.CachedBytes.Value : null)),
                        ("分页缓冲池", MetricFormatter.FormatBytes(system.Memory.PagedPoolBytes.HasValue ? system.Memory.PagedPoolBytes.Value : null)),
                        ("非分页缓冲池", MetricFormatter.FormatBytes(system.Memory.NonPagedPoolBytes.HasValue ? system.Memory.NonPagedPoolBytes.Value : null)),
                        ("为硬件保留", MetricFormatter.FormatBytes(system.Memory.HardwareReservedBytes.HasValue ? system.Memory.HardwareReservedBytes.Value : (hardware.Memory.HardwareReservedBytes is { } hr ? hr : null)))));

                    var slotsCard = new Div { Class = "wt-info-card" };
                    slotsCard.Children.Add(new Text("SMBIOS 内存插槽") { Class = "wt-info-title" });
                    if (hardware.Memory.Modules.Count == 0)
                    {
                        slotsCard.Children.Add(new Text(hardwareLoading || hardware.CollectedAtUnixMs == 0 ? "正在读取…" : "— 无法读取 SMBIOS 内存插槽信息") { Class = "wt-notice-box" });
                    }
                    else
                    {
                        foreach (MemoryModuleInfo module in hardware.Memory.Modules)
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
                                UiKit.Kv("序列号", SensitiveDisplay.Text(model, module.SerialNumber), "mono"),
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
                    break;
                }

            case PerformanceResourceKind.Disk:
                {
                    DiskHardwareInfo? disk = FindDisk(hardware, current.SourceIndex);
                    DiskDeviceMetrics? live = current.SourceIndex < system.Disks.Count ? system.Disks[current.SourceIndex] : null;
                    SmartHealthInfo? smart = disk?.Smart;
                    var healthValues = new NodeList
                {
                    HealthCard("健康状态", disk?.HealthStatus ?? "—"),
                    HealthCard("剩余寿命", smart?.RemainingLifePercent is { } life ? life.ToString("0", CultureInfo.InvariantCulture) + "%" : "—"),
                    HealthCard("温度", MetricFormatter.FormatTemperature(smart?.TemperatureCelsius)),
                    HealthCard("可用备用空间", smart?.AvailableSparePercent is { } spare ? spare.ToString("0", CultureInfo.InvariantCulture) + "%" : "—"),
                };
                    var healthCard = new Div { Class = "wt-info-card" };
                    healthCard.Children.Add(new Text("健康状态") { Class = "wt-info-title" });
                    healthCard.Children.Add(new Div { Class = "wt-health-grid", Children = healthValues });
                    if (!string.IsNullOrEmpty(smart?.UnavailableReason))
                    {
                        healthCard.Children.Add(new Div { Class = "wt-notice-box", Children = [new Text(smart!.UnavailableReason!)] });
                    }

                    grid.Children.Add(healthCard);

                    string volumesText = disk?.Volumes.Count > 0 ? string.Join(" ", disk.Volumes) : live?.MountPoint ?? "—";
                    grid.Children.Add(InfoCard("设备与累计数据",
                        ("型号", disk?.Model ?? live?.Model),
                        ("固件", disk?.Firmware),
                        ("序列号", SensitiveDisplay.Text(model, disk?.SerialNumber)),
                        ("接口", disk?.BusType ?? live?.MediaType),
                        ("容量 / 可用", MetricFormatter.FormatBytes(live?.CapacityBytes ?? disk?.CapacityBytes) + " / " + MetricFormatter.FormatBytes(live?.FreeBytes)),
                        ("卷", SensitiveDisplay.Text(model, volumesText)),
                        ("系统磁盘 / 页面文件", (live?.IsSystemDisk == true || disk?.IsSystemDisk == true ? "系统盘" : "非系统盘") + " / " + (live?.HasPageFile == true || disk?.HasPageFile == true ? "有页面文件" : "无页面文件")),
                        ("累计读取", MetricFormatter.FormatBytes(smart?.DataReadBytes)),
                        ("累计写入", MetricFormatter.FormatBytes(smart?.DataWrittenBytes)),
                        ("通电时间", smart?.PowerOnHours is { } hours ? hours.ToString("N0", CultureInfo.InvariantCulture) + " 小时" : "—"),
                        ("不安全关机 / 介质错误", (smart?.UnsafeShutdowns?.ToString(CultureInfo.InvariantCulture) ?? "—") + " / " + (smart?.MediaErrors?.ToString(CultureInfo.InvariantCulture) ?? "—"))));

                    var smartCard = new Div { Class = "wt-info-card" };
                    var smartHead = new Div
                    {
                        Class = "wt-toolbar",
                        Children =
                        [
                            new Text("SMART 属性表") { Class = "wt-info-title" },
                        new Div { Class = "wt-toolbar-spacer" },
                        UiKit.Button("十进制", () => model.SetSmartHex(false), "small " + (ui.SmartHex ? "ghost" : "primary")),
                        UiKit.Button("十六进制", () => model.SetSmartHex(true), "small " + (ui.SmartHex ? "primary" : "ghost")),
                        UiKit.Button("刷新", () => _ = model.EnsureHardwareAsync(forceRefresh: true), "ghost small"),
                    ],
                    };
                    smartCard.Children.Add(smartHead);
                    if (smart is null || smart.Attributes.Count == 0)
                    {
                        smartCard.Children.Add(new Text(hardwareLoading || hardware.CollectedAtUnixMs == 0 ? "正在读取…" : "— 当前设备未提供 SMART 属性") { Class = "wt-notice-box" });
                    }
                    else
                    {
                        var list = new Div { Class = "wt-kv" };
                        foreach (SmartAttribute attribute in smart.Attributes)
                        {
                            string raw = ui.SmartHex
                                ? "0x" + attribute.RawValue.ToString("X", CultureInfo.InvariantCulture)
                                : attribute.RawValue.ToString(CultureInfo.InvariantCulture);
                            list.Children.Add(UiKit.Kv(string.Create(CultureInfo.InvariantCulture, $"{attribute.Id} {attribute.Name}"), raw + (attribute.Status is null ? string.Empty : " · " + attribute.Status)));
                        }

                        smartCard.Children.Add(list);
                    }

                    grid.Children.Add(smartCard);
                    break;
                }

            case PerformanceResourceKind.Network:
                {
                    AdapterHardwareInfo? adapter = FindAdapter(hardware, current.Title);
                    NetworkAdapterMetrics? live = current.SourceIndex < system.NetworkAdapters.Count ? system.NetworkAdapters[current.SourceIndex] : null;
                    grid.Children.Add(InfoCard("适配器信息",
                        ("名称", live?.Name ?? adapter?.Name),
                        ("描述", live?.Description ?? adapter?.Description),
                        ("类型", (live?.AdapterType ?? adapter?.AdapterType ?? "—") + ((live?.IsVirtual ?? adapter?.IsVirtual) == true ? "（虚拟适配器）" : string.Empty)),
                        ("链路速度", FormatLinkSpeed(live?.LinkSpeedBitsPerSecond ?? adapter?.LinkSpeedBitsPerSecond ?? 0)),
                        ("IPv4", SensitiveDisplay.Text(model, live?.Ipv4 ?? adapter?.Ipv4)),
                        ("IPv6", SensitiveDisplay.Text(model, live?.Ipv6 ?? adapter?.Ipv6)),
                        ("物理地址", SensitiveDisplay.Text(model, live?.MacAddress ?? adapter?.MacAddress)),
                        ("MTU", (live?.Mtu ?? adapter?.Mtu) is { } mtu and > 0 ? mtu.ToString(CultureInfo.InvariantCulture) : "—"),
                        ("驱动版本", live?.DriverVersion ?? adapter?.DriverVersion),
                        ("驱动日期", live?.DriverDate ?? adapter?.DriverDate)));
                    grid.Children.Add(InfoCard("流量统计",
                        ("发送速率", MetricFormatter.FormatNetworkRate(live?.SendMbps.HasValue == true ? live.SendMbps.Value : null)),
                        ("接收速率", MetricFormatter.FormatNetworkRate(live?.ReceiveMbps.HasValue == true ? live.ReceiveMbps.Value : null)),
                        ("发送速度", MetricFormatter.FormatNetworkByteRate(live?.SendMbps.HasValue == true ? live.SendMbps.Value : null)),
                        ("接收速度", MetricFormatter.FormatNetworkByteRate(live?.ReceiveMbps.HasValue == true ? live.ReceiveMbps.Value : null)),
                        ("会话累计发送", adapter is null ? null : MetricFormatter.FormatBytes(adapter.TotalSentBytes)),
                        ("会话累计接收", adapter is null ? null : MetricFormatter.FormatBytes(adapter.TotalReceivedBytes)),
                        ("连接状态", (live?.IsUp ?? adapter?.IsUp) == true ? "已连接" : "未连接")));
                    break;
                }

            case PerformanceResourceKind.Gpu:
                {
                    GpuAdapterMetrics? live = current.SourceIndex < system.Gpus.Count ? system.Gpus[current.SourceIndex] : null;
                    GpuHardwareInfo? gpu = live is null ? null : FindGpu(hardware, live.Name);
                    long reserved = Math.Max(0L, gpu?.HardwareReservedBytes ?? 0L);
                    long dedicatedTotal = (live?.DedicatedMemoryBytes ?? 0) + reserved;
                    grid.Children.Add(InfoCard("GPU 信息",
                        ("型号", live?.Name ?? gpu?.Name),
                        ("类型", (live?.IsSoftware ?? gpu?.IsSoftware) == true ? "软件渲染（WARP）" : "硬件 GPU"),
                        ("驱动版本 / 日期", (gpu?.DriverVersion ?? live?.DriverVersion ?? "—") + " / " + (gpu?.DriverDate ?? "—")),
                        ("专用显存", MetricFormatter.FormatBytes(dedicatedTotal > 0 ? dedicatedTotal : null)),
                        ("为硬件保留的内存", gpu?.HardwareReservedBytes is { } reservedBytes ? MetricFormatter.FormatBytes(reservedBytes) : MetricFormatter.NotAvailable),
                        ("共享显存", MetricFormatter.FormatBytes(live?.SharedMemoryBytes ?? gpu?.SharedMemoryBytes)),
                        ("DirectX 版本", gpu?.DirectXVersion),
                        ("物理位置", FormatGpuLocation(gpu)),
                        ("温度（标准 API）", live is not null && live.TemperatureCelsius.HasValue ? MetricFormatter.FormatTemperature(live.TemperatureCelsius.Value) : MetricFormatter.NotAvailable),
                        ("核心 / 显存频率", MetricFormatter.FormatFrequencyMhz(live is not null && live.CoreClockMhz.HasValue ? live.CoreClockMhz.Value : null)
                            + " / " + MetricFormatter.FormatFrequencyMhz(live is not null && live.MemoryClockMhz.HasValue ? live.MemoryClockMhz.Value : null))));

                    var engineCard = new Div { Class = "wt-info-card" };
                    engineCard.Children.Add(new Text("引擎利用率") { Class = "wt-info-title" });
                    if (live is null || live.Engines.Count == 0)
                    {
                        engineCard.Children.Add(new Text("— 当前无 GPU 引擎计数器数据（需要 WDDM 2.0+ 驱动与 PDH GPU 计数器）") { Class = "wt-notice-box" });
                    }
                    else
                    {
                        var engineList = new Div { Class = "wt-kv" };
                        foreach (GpuEngineSample engine in live.Engines)
                        {
                            engineList.Children.Add(UiKit.Kv(engine.EngineType, MetricFormatter.FormatPercent(engine.UtilizationPercent)));
                        }

                        engineCard.Children.Add(engineList);
                    }

                    engineCard.Children.Add(new Div
                    {
                        Class = "wt-notice-box",
                        Children = [new Text("GPU 功耗需要厂商私有 SDK；系统未提供温度或频率时显示 —。")],
                    });
                    grid.Children.Add(engineCard);
                    break;
                }

            case PerformanceResourceKind.Battery:
                {
                    BatteryHardwareInfo hw = hardware.Battery;
                    BatteryMetrics battery = MergeBattery(system.Battery, hw);
                    grid.Children.Add(InfoCard("电池详情",
                        ("制造商 / 型号", (battery.Manufacturer ?? hw.Manufacturer ?? "—") + " / " + (battery.Model ?? hw.Model ?? "—")),
                        ("序列号", SensitiveDisplay.Text(model, battery.SerialNumber ?? hw.SerialNumber)),
                        ("化学成分", battery.Chemistry ?? hw.Chemistry),
                        ("状态", battery.OnAcPower == true ? "已接通电源" : battery.IsCharging == true ? "正在充电" : "使用电池"),
                        ("当前电量", MetricFormatter.FormatPercent(battery.ChargePercent.HasValue ? battery.ChargePercent.Value : null)),
                        ("当前 / 完全充电 / 设计容量", MetricFormatter.FormatWh(battery.CurrentCapacityMwh.HasValue ? battery.CurrentCapacityMwh.Value : null) + " / "
                            + MetricFormatter.FormatWh(battery.FullChargeCapacityMwh.HasValue ? battery.FullChargeCapacityMwh.Value : null) + " / "
                            + MetricFormatter.FormatWh(battery.DesignCapacityMwh.HasValue ? battery.DesignCapacityMwh.Value : null)),
                        ("健康度", MetricFormatter.FormatPercent(battery.HealthPercent.HasValue ? battery.HealthPercent.Value : null)),
                        ("循环次数", battery.CycleCount.HasValue ? battery.CycleCount.Value.ToString(CultureInfo.InvariantCulture) : "—"),
                        ("电压", battery.VoltageVolts.HasValue ? battery.VoltageVolts.Value.ToString("0.00", CultureInfo.InvariantCulture) + " V" : "—"),
                        ("放电功率（估算）", battery.DischargePowerWatts.HasValue ? MetricFormatter.FormatWatts(battery.DischargePowerWatts.Value) + "（电压 × 电流估算）" : "—"),
                        ("预计剩余时间", battery.EstimatedRemainingMinutes.HasValue ? battery.EstimatedRemainingMinutes.Value.ToString(CultureInfo.InvariantCulture) + " 分钟" : "—"),
                        ("设备路径", SensitiveDisplay.Text(model, battery.DevicePath ?? hw.DevicePath))));
                    grid.Children.Add(new Div
                    {
                        Class = "wt-notice-box",
                        Children = [new Text("放电功率由电压 × 电流计算，标注为估算值；设备未提供循环次数时显示 —。")],
                    });
                    break;
                }

            case PerformanceResourceKind.Npu:
                {
                    NpuMetrics npu = system.Npu;
                    grid.Children.Add(InfoCard("NPU",
                        ("名称", npu.Name),
                        ("最忙引擎", npu.EngineName),
                        ("利用率", MetricFormatter.FormatPercent(npu.UtilizationPercent.HasValue ? npu.UtilizationPercent.Value : null)),
                        ("内存", MetricFormatter.FormatBytes(npu.MemoryUsedBytes.HasValue ? npu.MemoryUsedBytes.Value : null)),
                        ("数据来源", "Windows NPU 性能计数器（能力探测）")));
                    break;
                }
        }

        return grid;
    }

    private static Node InfoCard(string title, params (string Key, string? Value)[] rows)
    {
        var kv = new Div { Class = "wt-kv" };
        foreach ((string key, string? value) in rows)
        {
            bool isIpv6 = key == "IPv6";
            Div row = UiKit.Kv(key, value, isIpv6 ? "is-ipv6" : string.Empty);
            if (isIpv6 && !string.IsNullOrEmpty(value) && value != MetricFormatter.NotAvailable)
            {
                row.Attributes["title"] = value;
            }

            if (string.Equals(key, CpuFrequencyDetailKey, StringComparison.Ordinal))
            {
                string frequencyTip = Loc.T(CpuFrequencyTooltipText);
                row.Attributes["title"] = frequencyTip;
                row.Attributes["aria-label"] = Loc.T(key) + " " + (value ?? MetricFormatter.NotAvailable) + (Loc.IsEnglish ? " — " : "，") + frequencyTip;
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

    private static Node HealthCard(string label, string value) => new Div
    {
        Class = "wt-health-card",
        Children =
        [
            new Text(label) { Class = "wt-health-label" },
            new Text(value) { Class = "wt-health-value" },
        ],
    };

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
