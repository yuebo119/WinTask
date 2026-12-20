using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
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
    int SourceIndex);

/// <summary>Performance page: resource sidebar, overview chart/stats and detail cards.</summary>
public sealed class PerformancePage : Component
{
    public AppModel? Model { get; set; }

    protected override Node Build()
    {
        AppModel? model = Model;
        if (model is null)
        {
            return new Div { Class = "wt-page" };
        }

        SnapshotView snapshot = model.Snapshot.Value;
        UiState ui = model.Ui.Value;
        HardwareOverview hardware = model.Hardware.Value;
        bool hardwareLoading = model.HardwareLoading.Value;

        List<PerformanceResource> resources = BuildResources(model, snapshot);
        int index = Math.Clamp(ui.ResourceIndex, 0, resources.Count - 1);
        PerformanceResource current = resources[index];

        return new Div
        {
            Class = "wt-page",
            AriaLabel = "性能",
            Children =
            [
                new Div
                {
                    Class = "wt-perf",
                    Children =
                    [
                        BuildSidebar(model, resources, index),
                        new Div
                        {
                            Class = "wt-perf-main",
                            Children = BuildMain(model, snapshot, ui, current, hardware, hardwareLoading),
                        },
                    ],
                },
            ],
        };
    }

    public static List<PerformanceResource> BuildResources(AppModel model, SnapshotView snapshot)
    {
        SystemMetrics system = snapshot.System;
        PerformanceHistory history = model.History;
        int window = Math.Clamp(model.Settings.Refresh.ChartWindowSeconds, 60, 300);
        var resources = new List<PerformanceResource>();

        double? cpuPercent = system.Cpu.TotalPercent.HasValue ? system.Cpu.TotalPercent.Value : null;
        string cpuSubtitle = (system.Cpu.CurrentFrequencyMhz.HasValue ? MetricFormatter.FormatFrequencyMhz(system.Cpu.CurrentFrequencyMhz.Value) : "—")
            + " · " + system.Cpu.LogicalProcessorCount.ToString(CultureInfo.InvariantCulture) + " 逻辑处理器";
        resources.Add(new PerformanceResource("cpu", PerformanceResourceKind.Cpu, "C", "CPU", cpuSubtitle, MetricFormatter.FormatPercent(cpuPercent), cpuPercent, 100, Windowed(history.Cpu, window), [], null, 0, 0));

        double? memoryPercentNullable = system.Memory.UsedPercent;
        string memorySubtitle = (system.Memory.UsedBytes.HasValue ? MetricFormatter.FormatBytes(system.Memory.UsedBytes.Value) : "—")
            + " / " + (system.Memory.TotalBytes.HasValue ? MetricFormatter.FormatBytes(system.Memory.TotalBytes.Value) : "—");
        resources.Add(new PerformanceResource("memory", PerformanceResourceKind.Memory, "M", "内存", memorySubtitle, MetricFormatter.FormatPercent(memoryPercentNullable), memoryPercentNullable, 100, Windowed(history.Memory, window), [], null, 1, 0));

        for (int i = 0; i < system.Disks.Count; i++)
        {
            DiskDeviceMetrics disk = system.Disks[i];
            double? activity = disk.ActivityPercent.HasValue ? disk.ActivityPercent.Value : null;
            string subtitle = (disk.Model ?? "—") + " · 响应 " + MetricFormatter.FormatLatencyMs(disk.AverageResponseMs.HasValue ? disk.AverageResponseMs.Value : null);
            resources.Add(new PerformanceResource(
                "disk-" + i.ToString(CultureInfo.InvariantCulture),
                PerformanceResourceKind.Disk,
                "D",
                string.IsNullOrEmpty(disk.Name) ? "磁盘 " + i.ToString(CultureInfo.InvariantCulture) : disk.Name,
                subtitle,
                MetricFormatter.FormatPercent(activity),
                activity,
                100,
                Windowed(history.Disk(i), window),
                [],
                null,
                resources.Count,
                i));
        }

        if (system.NetworkAdapters.Count == 0)
        {
            resources.Add(new PerformanceResource("net-none", PerformanceResourceKind.Network, "N", "网络", "未检测到活动适配器", "—", null, 100, new double?[window], [], null, resources.Count, 0));
        }
        else
        {
            for (int i = 0; i < system.NetworkAdapters.Count; i++)
            {
                NetworkAdapterMetrics adapter = system.NetworkAdapters[i];
                string key = string.IsNullOrEmpty(adapter.Name) ? i.ToString(CultureInfo.InvariantCulture) : adapter.Name;
                IReadOnlyList<double?> receive = Windowed(history.NetworkReceive(key), window);
                IReadOnlyList<double?> send = Windowed(history.NetworkSend(key), window);
                double total = (adapter.SendMbps.HasValue ? adapter.SendMbps.Value : 0) + (adapter.ReceiveMbps.HasValue ? adapter.ReceiveMbps.Value : 0);
                string? valueText = adapter.SendMbps.HasValue && adapter.ReceiveMbps.HasValue ? MetricFormatter.FormatNetworkRate(total) : MetricFormatter.NotAvailable;
                string subtitle = "↓ " + MetricFormatter.FormatNetworkRate(adapter.ReceiveMbps.HasValue ? adapter.ReceiveMbps.Value : null)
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

                resources.Add(new PerformanceResource(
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
        }

        for (int i = 0; i < system.Gpus.Count; i++)
        {
            GpuAdapterMetrics gpu = system.Gpus[i];
            double? utilization = gpu.UtilizationPercent.HasValue ? gpu.UtilizationPercent.Value : null;
            string subtitle = (gpu.BusiestEngine ?? "无引擎数据")
                + " · 专用 " + (gpu.DedicatedMemoryUsedBytes.HasValue ? MetricFormatter.FormatBytes(gpu.DedicatedMemoryUsedBytes.Value) : "—")
                + " / " + MetricFormatter.FormatBytes(gpu.DedicatedMemoryBytes);
            resources.Add(new PerformanceResource(
                "gpu-" + i.ToString(CultureInfo.InvariantCulture),
                PerformanceResourceKind.Gpu,
                "G",
                "GPU " + i.ToString(CultureInfo.InvariantCulture),
                subtitle,
                MetricFormatter.FormatPercent(utilization),
                utilization,
                100,
                Windowed(history.Gpu(i), window),
                [],
                null,
                resources.Count,
                i));
        }

        BatteryMetrics battery = system.Battery;
        if (battery.IsPresent)
        {
            double? charge = battery.ChargePercent.HasValue ? battery.ChargePercent.Value : null;
            string state = battery.OnAcPower == true ? "已接通电源" : battery.IsCharging == true ? "正在充电" : "使用电池";
            string subtitle = state + " · 放电功率 " + (battery.DischargePowerWatts.HasValue ? MetricFormatter.FormatWatts(battery.DischargePowerWatts.Value) + "（估算）" : "—");
            resources.Add(new PerformanceResource(
                "battery",
                PerformanceResourceKind.Battery,
                "B",
                "电池",
                subtitle,
                MetricFormatter.FormatPercent(charge),
                charge,
                100,
                Windowed(history.BatteryCharge, window),
                [],
                null,
                resources.Count,
                0));
        }

        if (system.Npu.IsPresent)
        {
            double? util = system.Npu.UtilizationPercent.HasValue ? system.Npu.UtilizationPercent.Value : null;
            resources.Add(new PerformanceResource(
                "npu",
                PerformanceResourceKind.Npu,
                "N",
                "NPU",
                system.Npu.EngineName ?? "NPU",
                MetricFormatter.FormatPercent(util),
                util,
                100,
                new double?[window],
                [],
                null,
                resources.Count,
                0));
        }

        return resources;
    }

    private static IReadOnlyList<double?> Windowed(IReadOnlyList<double?> series, int seconds)
    {
        if (series.Count <= seconds)
        {
            return series;
        }

        var trimmed = new double?[seconds];
        int start = series.Count - seconds;
        for (int i = 0; i < seconds; i++)
        {
            trimmed[i] = series[start + i];
        }

        return trimmed;
    }

    private Node BuildSidebar(AppModel model, List<PerformanceResource> resources, int activeIndex)
    {
        var list = new Div { Class = "wt-res-list", AriaLabel = "资源列表" };
        for (int i = 0; i < resources.Count; i++)
        {
            PerformanceResource resource = resources[i];
            int captured = i;
            var item = new Div
            {
                Class = "wt-res-item" + (i == activeIndex ? " active" : string.Empty),
                Role = Role.Button,
                TabIndex = 0,
                AriaLabel = resource.Title + " " + resource.ValueText,
                OnClick = e =>
                {
                    e.StopPropagation();
                    model.SelectResource(captured);
                },
                OnKeyDown = e =>
                {
                    if (e.Key is "Enter" or " ")
                    {
                        e.PreventDefault();
                        model.SelectResource(captured);
                    }
                },
                Children =
                [
                    new Div
                    {
                        Class = "wt-res-top",
                        Children =
                        [
                            new Div { Class = "wt-res-icon", Children = [new Text(resource.Icon)] },
                            new Text(resource.Title) { Class = "wt-res-name" },
                            new Text(resource.ValueText) { Class = "wt-res-value" },
                        ],
                    },
                    BuildSparkline(resource.SeriesA),
                    new Text(resource.Subtitle) { Class = "wt-res-sub" },
                ],
            };
            list.Children.Add(item);
        }

        return new Div
        {
            Class = "wt-perf-side",
            Children =
            [
                new Div
                {
                    Class = "wt-res-head",
                    Children = [new Text("资源"), new Text(string.Create(CultureInfo.InvariantCulture, $"{resources.Count} 项"))],
                },
                list,
            ],
        };
    }

    private static Node BuildSparkline(IReadOnlyList<double?> series)
    {
        var spark = new Div { Class = "wt-spark", AriaLabel = "最近 60 秒趋势" };
        int start = Math.Max(0, series.Count - 24);
        double max = 1;
        for (int i = start; i < series.Count; i++)
        {
            if (series[i] is { } value && value > max)
            {
                max = value;
            }
        }

        for (int i = start; i < series.Count; i++)
        {
            double? value = series[i];
            double height = value is null ? 0 : Math.Clamp(value.Value / max * 100d, 2d, 100d);
            spark.Children.Add(new Div
            {
                Class = "wt-spark-bar" + (value is null ? " empty" : string.Empty),
                Style = $"height:{height.ToString("0.#", CultureInfo.InvariantCulture)}%;",
            });
        }

        return spark;
    }

    private NodeList BuildMain(AppModel model, SnapshotView snapshot, UiState ui, PerformanceResource current, HardwareOverview hardware, bool hardwareLoading)
    {
        var nodes = new NodeList();
        nodes.Add(BuildHeader(model, snapshot, ui, current, hardware));

        if (ui.PerfDetail)
        {
            nodes.Add(BuildDetail(model, snapshot, ui, current, hardware, hardwareLoading));
        }
        else
        {
            nodes.Add(new Div
            {
                Class = "wt-perf-overview",
                Children =
                [
                    BuildOverviewLeft(model, snapshot, ui, current),
                    BuildStats(model, snapshot, current, hardware),
                ],
            });
        }

        return nodes;
    }

    private static Node BuildOverviewLeft(AppModel model, SnapshotView snapshot, UiState ui, PerformanceResource current)
    {
        var left = new Div { Class = "wt-perf-main-col" };
        if (current.Kind == PerformanceResourceKind.Cpu && ui.CpuChartMode == CpuChartMode.Logical)
        {
            left.Children.Add(BuildCpuLogicalCard(model, snapshot));
            return left;
        }

        if (current.Kind == PerformanceResourceKind.Cpu && ui.CpuChartMode == CpuChartMode.Numa)
        {
            left.Children.Add(BuildCpuNumaCard(snapshot));
            return left;
        }

        if (current.Kind == PerformanceResourceKind.Memory)
        {
            left.Children.Add(BuildMemoryCompositionBar(snapshot.System.Memory));
        }

        left.Children.Add(BuildChartCard(model, ui, current));

        if (current.Kind == PerformanceResourceKind.Disk)
        {
            left.Children.Add(BuildDiskThroughputCard(model, snapshot.System, current));
        }
        else if (current.Kind == PerformanceResourceKind.Battery)
        {
            left.Children.Add(BuildBatteryPowerCard(model, snapshot.System.Battery));
        }

        return left;
    }

    private static Node BuildHeader(AppModel model, SnapshotView snapshot, UiState ui, PerformanceResource current, HardwareOverview hardware)
    {
        string title = current.Kind switch
        {
            PerformanceResourceKind.Cpu => "CPU",
            PerformanceResourceKind.Memory => "内存",
            _ => current.Title,
        };
        string subtitle = current.Kind switch
        {
            PerformanceResourceKind.Cpu => (hardware.Cpu.Name ?? "处理器") + " · 逻辑处理器 " + snapshot.System.Cpu.LogicalProcessorCount.ToString(CultureInfo.InvariantCulture),
            PerformanceResourceKind.Memory => (hardware.Memory.TotalBytes is { } total ? MetricFormatter.FormatBytes(total) : "—") + " 物理内存",
            PerformanceResourceKind.Disk => current.Subtitle,
            PerformanceResourceKind.Gpu => snapshot.System.Gpus.Count > current.SourceIndex ? snapshot.System.Gpus[current.SourceIndex].Name : current.Subtitle,
            _ => current.Subtitle,
        };

        var actions = new Div { Class = "wt-perf-actions" };
        if (current.Kind == PerformanceResourceKind.Cpu)
        {
            actions.Children.Add(BuildCpuModeButton(model, "总体", CpuChartMode.Overall, ui.CpuChartMode));
            actions.Children.Add(BuildCpuModeButton(model, "逻辑处理器", CpuChartMode.Logical, ui.CpuChartMode));
            actions.Children.Add(BuildCpuModeButton(model, "NUMA", CpuChartMode.Numa, ui.CpuChartMode));
        }

        actions.Children.Add(BuildPerfSegButton(model, "概览", !ui.PerfDetail));
        actions.Children.Add(BuildPerfSegButton(model, "详情", ui.PerfDetail));
        actions.Children.Add(UiKit.Button("硬件详情", () => _ = model.OpenHardwareSheetAsync(), "ghost small"));

        var head = new Div
        {
            Class = "wt-perf-head",
            Children =
            [
                new Text(title) { Class = "wt-perf-title" },
                new Text(subtitle) { Class = "wt-perf-subtitle" },
                actions,
            ],
        };
        return head;
    }

    private static Div BuildCpuModeButton(AppModel model, string label, CpuChartMode mode, CpuChartMode current)
    {
        var button = new Div
        {
            Class = "wt-btn small" + (mode == current ? " primary" : " ghost"),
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
            Class = "wt-btn small" + (active ? " primary" : " ghost"),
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

    private static Node BuildChartCard(AppModel model, UiState ui, PerformanceResource resource)
    {
        int window = Math.Clamp(model.Settings.Refresh.ChartWindowSeconds, 60, 300);
        string chartTitle = resource.Kind switch
        {
            PerformanceResourceKind.Cpu => $"利用率 %（{window} 秒）",
            PerformanceResourceKind.Memory => $"内存使用量 %（{window} 秒）",
            PerformanceResourceKind.Disk => $"活动时间 %（{window} 秒）",
            PerformanceResourceKind.Network => $"吞吐量（{window} 秒）",
            PerformanceResourceKind.Gpu => $"利用率 %（{window} 秒）",
            PerformanceResourceKind.Battery => $"电量 %（{window} 秒）",
            _ => $"利用率 %（{window} 秒）",
        };

        var area = new Div { Class = "wt-chart-area", AriaLabel = resource.Title + " " + window.ToString(CultureInfo.InvariantCulture) + " 秒图表" };
        int count = resource.SeriesA.Count;
        double max = Math.Max(1d, resource.ChartMax);
        for (int i = 0; i < count; i++)
        {
            var slot = new Div { Class = "wt-chart-slot" };
            AddBar(slot, resource.SeriesA[i], max, second: false);
            if (resource.SeriesB.Count > i)
            {
                AddBar(slot, resource.SeriesB[i], max, second: true);
            }

            area.Children.Add(slot);
        }

        var legend = new Div { Class = "wt-legend" };
        if (resource.Kind == PerformanceResourceKind.Network)
        {
            legend.Children.Add(new Span("■ 接收") { Class = "wt-legend-dot" });
            legend.Children.Add(new Span("■ 发送") { Class = "wt-legend-dot second" });
        }

        var chartCard = new Div
        {
            Class = "wt-chart-card",
            Children =
            [
                new Div
                {
                    Class = "wt-chart-head",
                    Children =
                    [
                        new Text(chartTitle),
                        new Text(resource.ValueText) { Class = "wt-chart-value" },
                    ],
                },
                area,
                new Div
                {
                    Class = "wt-chart-foot",
                    Children = [new Text("-" + window.ToString(CultureInfo.InvariantCulture) + " 秒"), legend, new Text("现在")],
                },
                new Text("右键图表可复制当前值 / 图表数据、切换 CPU 图形或打开资源监视器") { Class = "wt-field-desc" },
            ],
        };
        chartCard.OnPointerDown = e =>
        {
            if (e.Button == PointerButtons.Right)
            {
                e.PreventDefault();
                e.StopPropagation();
                model.OpenContextMenu(BuildChartMenu(model, ui, resource, e.Position.X, e.Position.Y));
            }
        };
        return chartCard;
    }

    private static void AddBar(Div slot, double? value, double max, bool second)
    {
        if (value is null)
        {
            slot.Children.Add(new Div { Class = "wt-chart-bar empty" + (second ? " second" : string.Empty) });
            return;
        }

        double height = Math.Clamp(value.Value / max * 100d, 0.5d, 100d);
        slot.Children.Add(new Div
        {
            Class = "wt-chart-bar" + (second ? " second" : string.Empty),
            Style = $"height:{height.ToString("0.#", CultureInfo.InvariantCulture)}%;",
        });
    }

    private static ContextMenuModel BuildChartMenu(AppModel model, UiState ui, PerformanceResource resource, double x, double y)
    {
        var items = new List<ContextMenuItem>();
        if (resource.Kind == PerformanceResourceKind.Cpu)
        {
            items.Add(new ContextMenuItem(
                "图形更改为",
                Children:
                [
                    new ContextMenuItem("总体利用率", Checked: ui.CpuChartMode == CpuChartMode.Overall, Invoke: () => model.SetCpuChartMode(CpuChartMode.Overall)),
                    new ContextMenuItem("逻辑处理器", Checked: ui.CpuChartMode == CpuChartMode.Logical, Invoke: () => model.SetCpuChartMode(CpuChartMode.Logical)),
                    new ContextMenuItem("NUMA 节点", Checked: ui.CpuChartMode == CpuChartMode.Numa, Invoke: () => model.SetCpuChartMode(CpuChartMode.Numa)),
                ]));
            items.Add(new ContextMenuItem("显示内核时间（0.2.0）", Disabled: true, DisabledReason: "0.2.0 开放"));
            items.Add(new ContextMenuItem(string.Empty, IsSeparator: true));
        }

        items.Add(new ContextMenuItem("复制当前值", Invoke: () => _ = model.CopyTextAndToastAsync(resource.ValueText, "已复制当前值")));
        items.Add(new ContextMenuItem("复制图表数据", Invoke: () => _ = model.CopyTextAndToastAsync(BuildSeriesTsv(resource), "已复制图表数据")));
        items.Add(new ContextMenuItem("打开资源监视器", Invoke: model.OpenResourceMonitor));
        return new ContextMenuModel(items, x, y, resource.Title);
    }

    private static Node BuildCpuLogicalCard(AppModel model, SnapshotView snapshot)
    {
        int window = Math.Clamp(model.Settings.Refresh.ChartWindowSeconds, 60, 300);
        var card = new Div { Class = "wt-chart-card" };
        card.Children.Add(new Text("逻辑处理器利用率（" + window.ToString(CultureInfo.InvariantCulture) + " 秒）") { Class = "wt-info-title" });
        IReadOnlyList<CpuCoreSample> cores = snapshot.System.Cpu.Cores;
        if (cores.Count == 0)
        {
            card.Children.Add(new Text("正在采样逻辑处理器利用率…") { Class = "wt-notice-box" });
            return card;
        }

        var grid = new Div { Class = "wt-core-grid" };
        for (int i = 0; i < cores.Count; i++)
        {
            CpuCoreSample core = cores[i];
            IReadOnlyList<double?> series = Windowed(model.History.CpuCore(core.Index), window);
            grid.Children.Add(new Div
            {
                Class = "wt-core-cell",
                AriaLabel = "CPU " + core.Index.ToString(CultureInfo.InvariantCulture) + " " + MetricFormatter.FormatPercent(core.UtilizationPercent),
                Children =
                [
                    new Div
                    {
                        Class = "wt-res-top",
                        Children =
                        [
                            new Text("CPU " + core.Index.ToString(CultureInfo.InvariantCulture)) { Class = "wt-res-name" },
                            new Text(MetricFormatter.FormatPercent(core.UtilizationPercent)) { Class = "wt-res-value" },
                        ],
                    },
                    BuildSparkline(series),
                ],
            });
        }

        card.Children.Add(grid);
        return card;
    }

    private static Node BuildCpuNumaCard(SnapshotView snapshot)
    {
        var card = new Div { Class = "wt-chart-card" };
        card.Children.Add(new Text("NUMA 节点利用率") { Class = "wt-info-title" });
        IReadOnlyList<CpuNumaNodeSample> nodes = snapshot.System.Cpu.NumaNodes;
        if (nodes.Count == 0)
        {
            card.Children.Add(new Text("当前系统为单 NUMA 节点或未提供节点处理器掩码数据。") { Class = "wt-notice-box" });
            return card;
        }

        var grid = new Div { Class = "wt-numa-grid" };
        for (int i = 0; i < nodes.Count; i++)
        {
            CpuNumaNodeSample node = nodes[i];
            double percent = Math.Clamp(node.UtilizationPercent, 0, 100);
            grid.Children.Add(new Div
            {
                Class = "wt-core-cell",
                AriaLabel = "NUMA 节点 " + node.NodeIndex.ToString(CultureInfo.InvariantCulture) + " " + MetricFormatter.FormatPercent(node.UtilizationPercent),
                Children =
                [
                    new Div
                    {
                        Class = "wt-res-top",
                        Children =
                        [
                            new Text("NUMA 节点 " + node.NodeIndex.ToString(CultureInfo.InvariantCulture)) { Class = "wt-res-name" },
                            new Text(MetricFormatter.FormatPercent(node.UtilizationPercent)) { Class = "wt-res-value" },
                        ],
                    },
                    new Div
                    {
                        Class = "wt-numa-bar",
                        Children = [new Div { Class = "wt-numa-fill", Style = $"width:{percent.ToString("0.#", CultureInfo.InvariantCulture)}%;" }],
                    },
                ],
            });
        }

        card.Children.Add(grid);
        return card;
    }

    private static Node BuildMemoryCompositionBar(MemorySystemMetrics memory)
    {
        double? total = memory.TotalBytes.HasValue ? memory.TotalBytes.Value : null;
        if (total is null or <= 0)
        {
            return new Div { Class = "wt-notice-box", Children = [new Text("内存总量不可用")] };
        }

        double used = memory.UsedBytes.HasValue ? memory.UsedBytes.Value : Math.Max(0, total.Value - (memory.AvailableBytes.HasValue ? memory.AvailableBytes.Value : 0));
        double compressed = memory.CompressedBytes.HasValue ? Math.Min(memory.CompressedBytes.Value, used) : 0;
        double available = memory.AvailableBytes.HasValue ? memory.AvailableBytes.Value : Math.Max(0, total.Value - used);
        double reserved = memory.HardwareReservedBytes.HasValue ? memory.HardwareReservedBytes.Value : 0;
        double scale = Math.Max(1, total.Value + reserved);
        double usedOnly = Math.Max(0, used - compressed);
        var bar = new Div { Class = "wt-mem-bar", AriaLabel = "内存组合条" };
        AddMemorySegment(bar, usedOnly / scale * 100, "wt-mem-used");
        AddMemorySegment(bar, compressed / scale * 100, "wt-mem-compressed");
        AddMemorySegment(bar, available / scale * 100, "wt-mem-available");
        AddMemorySegment(bar, reserved / scale * 100, "wt-mem-reserved");

        return new Div
        {
            Class = "wt-chart-card",
            Children =
            [
                new Div
                {
                    Class = "wt-legend",
                    Children =
                    [
                        new Span("■ 使用中 " + MetricFormatter.FormatBytes(used)) { Class = "wt-legend-note" },
                        new Span("■ 已压缩 " + MetricFormatter.FormatBytes(memory.CompressedBytes.HasValue ? memory.CompressedBytes.Value : null)) { Class = "wt-legend-note compressed" },
                        new Span("■ 可用 " + MetricFormatter.FormatBytes(available)) { Class = "wt-legend-note available" },
                        new Span("■ 硬件保留 " + MetricFormatter.FormatBytes(memory.HardwareReservedBytes.HasValue ? memory.HardwareReservedBytes.Value : null)) { Class = "wt-legend-note reserved" },
                    ],
                },
                bar,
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

    private static Node BuildDiskThroughputCard(AppModel model, SystemMetrics system, PerformanceResource current)
    {
        if (current.SourceIndex < 0 || current.SourceIndex >= system.Disks.Count)
        {
            return new Div();
        }

        DiskDeviceMetrics disk = system.Disks[current.SourceIndex];
        int window = Math.Clamp(model.Settings.Refresh.ChartWindowSeconds, 60, 300);
        IReadOnlyList<double?> read = Windowed(model.History.DiskRead(current.SourceIndex), window);
        IReadOnlyList<double?> write = Windowed(model.History.DiskWrite(current.SourceIndex), window);
        string value = MetricFormatter.FormatBytesPerSecond(disk.ReadBytesPerSecond.HasValue ? disk.ReadBytesPerSecond.Value : null)
            + " / " + MetricFormatter.FormatBytesPerSecond(disk.WriteBytesPerSecond.HasValue ? disk.WriteBytesPerSecond.Value : null);
        return BuildExtraChartCard(model, $"磁盘传输速率（{window} 秒，读取 / 写入）", value, read, write, "写入", current.Title);
    }

    private static Node BuildBatteryPowerCard(AppModel model, BatteryMetrics battery)
    {
        int window = Math.Clamp(model.Settings.Refresh.ChartWindowSeconds, 60, 300);
        string value = battery.DischargePowerWatts.HasValue ? MetricFormatter.FormatWatts(battery.DischargePowerWatts.Value) : MetricFormatter.NotAvailable;
        return BuildExtraChartCard(model, $"放电功率 W（{window} 秒，估算）", value, Windowed(model.History.BatteryPower, window), [], null, "电池");
    }

    private static Node BuildExtraChartCard(AppModel model, string title, string valueText, IReadOnlyList<double?> seriesA, IReadOnlyList<double?> seriesB, string? legendB, string resourceTitle)
    {
        int window = Math.Clamp(model.Settings.Refresh.ChartWindowSeconds, 60, 300);
        double max = 1;
        for (int i = 0; i < seriesA.Count; i++)
        {
            if (seriesA[i] is { } a && a > max)
            {
                max = a;
            }
        }

        for (int i = 0; i < seriesB.Count; i++)
        {
            if (seriesB[i] is { } b && b > max)
            {
                max = b;
            }
        }

        var area = new Div { Class = "wt-chart-area", AriaLabel = title };
        int count = seriesA.Count;
        for (int i = 0; i < count; i++)
        {
            var slot = new Div { Class = "wt-chart-slot" };
            AddBar(slot, seriesA[i], max, second: false);
            if (seriesB.Count > i)
            {
                AddBar(slot, seriesB[i], max, second: true);
            }

            area.Children.Add(slot);
        }

        var legend = new Div { Class = "wt-legend" };
        if (!string.IsNullOrEmpty(legendB))
        {
            legend.Children.Add(new Span("■ 读取") { Class = "wt-legend-dot" });
            legend.Children.Add(new Span("■ " + legendB) { Class = "wt-legend-dot second" });
        }

        var card = new Div
        {
            Class = "wt-chart-card",
            Children =
            [
                new Div
                {
                    Class = "wt-chart-head",
                    Children =
                    [
                        new Text(title),
                        new Text(valueText) { Class = "wt-chart-value small" },
                    ],
                },
                area,
                new Div
                {
                    Class = "wt-chart-foot",
                    Children = [new Text("-" + window.ToString(CultureInfo.InvariantCulture) + " 秒"), legend, new Text("现在")],
                },
            ],
        };
        card.OnPointerDown = e =>
        {
            if (e.Button == PointerButtons.Right)
            {
                e.PreventDefault();
                e.StopPropagation();
                model.OpenContextMenu(new ContextMenuModel(
                    [
                        new ContextMenuItem("复制当前值", Invoke: () => _ = model.CopyTextAndToastAsync(valueText, "已复制当前值")),
                        new ContextMenuItem("复制图表数据", Invoke: () => _ = model.CopyTextAndToastAsync(BuildRawSeriesTsv(resourceTitle, seriesA, seriesB, legendB), "已复制图表数据")),
                        new ContextMenuItem("打开资源监视器", Invoke: model.OpenResourceMonitor),
                    ],
                    e.Position.X,
                    e.Position.Y,
                    resourceTitle));
            }
        };
        return card;
    }

    private static string BuildRawSeriesTsv(string title, IReadOnlyList<double?> seriesA, IReadOnlyList<double?> seriesB, string? seriesBLabel)
    {
        var builder = new StringBuilder("秒\t" + title);
        if (seriesB.Count > 0)
        {
            builder.Append('\t').Append(string.IsNullOrEmpty(seriesBLabel) ? "系列2" : seriesBLabel);
        }

        builder.AppendLine();
        for (int i = 0; i < seriesA.Count; i++)
        {
            builder.Append((i - seriesA.Count + 1).ToString(CultureInfo.InvariantCulture)).Append('\t')
                .Append(seriesA[i] is { } a ? a.ToString("0.###", CultureInfo.InvariantCulture) : "N/A");
            if (seriesB.Count > i)
            {
                builder.Append('\t').Append(seriesB[i] is { } b ? b.ToString("0.###", CultureInfo.InvariantCulture) : "N/A");
            }

            builder.AppendLine();
        }

        return builder.ToString();
    }

    private static string BuildSeriesTsv(PerformanceResource resource)
    {
        var builder = new StringBuilder("秒\t" + resource.Title);
        if (resource.SeriesB.Count > 0)
        {
            builder.Append('\t').Append(resource.SeriesBLabel ?? "发送");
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

    private static Node BuildStats(AppModel model, SnapshotView snapshot, PerformanceResource resource, HardwareOverview hardware)
    {
        SystemMetrics system = snapshot.System;
        var stats = new Div { Class = "wt-stats" };

        switch (resource.Kind)
        {
            case PerformanceResourceKind.Cpu:
                stats.Children.Add(StatCard("利用率", MetricFormatter.FormatPercent(system.Cpu.TotalPercent.HasValue ? system.Cpu.TotalPercent.Value : null), null));
                stats.Children.Add(StatCard("速度", MetricFormatter.FormatFrequencyMhz(system.Cpu.CurrentFrequencyMhz.HasValue ? system.Cpu.CurrentFrequencyMhz.Value : null),
                    "基准 " + MetricFormatter.FormatFrequencyMhz(system.Cpu.BaseFrequencyMhz.HasValue ? system.Cpu.BaseFrequencyMhz.Value : null)));
                stats.Children.Add(StatCard("进程 / 线程 / 句柄",
                    system.Cpu.ProcessCount.ToString(CultureInfo.InvariantCulture) + " / " + system.Cpu.ThreadCount.ToString(CultureInfo.InvariantCulture) + " / " + system.Cpu.HandleCount.ToString(CultureInfo.InvariantCulture),
                    null, small: true));
                stats.Children.Add(StatCard("正常运行时间", FormatUptime(system.Cpu.UptimeSeconds), null));
                stats.Children.Add(StatGrid(
                    ("插槽", (hardware.Cpu.NumaNodes is { } numa ? Math.Max(1, numa) : 1).ToString(CultureInfo.InvariantCulture)),
                    ("内核", system.Cpu.PhysicalCoreCount.ToString(CultureInfo.InvariantCulture)),
                    ("逻辑处理器", system.Cpu.LogicalProcessorCount.ToString(CultureInfo.InvariantCulture)),
                    ("虚拟化", hardware.Cpu.VirtualizationEnabled is { } v ? (v ? "已启用" : "未启用") : "—")));
                break;
            case PerformanceResourceKind.Memory:
                stats.Children.Add(StatCard("使用中（已压缩）",
                    (system.Memory.UsedBytes.HasValue ? MetricFormatter.FormatBytes(system.Memory.UsedBytes.Value) : "—")
                    + "（" + (system.Memory.CompressedBytes.HasValue ? MetricFormatter.FormatBytes(system.Memory.CompressedBytes.Value) : "—") + "）",
                    "总量 " + (system.Memory.TotalBytes.HasValue ? MetricFormatter.FormatBytes(system.Memory.TotalBytes.Value) : "—")));
                stats.Children.Add(StatCard("可用", system.Memory.AvailableBytes.HasValue ? MetricFormatter.FormatBytes(system.Memory.AvailableBytes.Value) : "—", null));
                stats.Children.Add(StatCard("已提交 / 上限",
                    (system.Memory.CommitTotalBytes.HasValue ? MetricFormatter.FormatBytes(system.Memory.CommitTotalBytes.Value) : "—") + " / "
                    + (system.Memory.CommitLimitBytes.HasValue ? MetricFormatter.FormatBytes(system.Memory.CommitLimitBytes.Value) : "—"), null, small: true));
                stats.Children.Add(StatCard("已缓存", system.Memory.CachedBytes.HasValue ? MetricFormatter.FormatBytes(system.Memory.CachedBytes.Value) : "—", null));
                stats.Children.Add(StatCard("分页 / 非分页缓冲池",
                    (system.Memory.PagedPoolBytes.HasValue ? MetricFormatter.FormatBytes(system.Memory.PagedPoolBytes.Value) : "—") + " / "
                    + (system.Memory.NonPagedPoolBytes.HasValue ? MetricFormatter.FormatBytes(system.Memory.NonPagedPoolBytes.Value) : "—"), null, small: true));
                stats.Children.Add(StatGrid(
                    ("速度", hardware.Memory.SpeedMhz is { } speed ? speed.ToString(CultureInfo.InvariantCulture) + " MHz" : "—"),
                    ("已用插槽", hardware.Memory.UsedSlots is { } used ? used.ToString(CultureInfo.InvariantCulture) : "—"),
                    ("外形规格", hardware.Memory.FormFactor ?? "—"),
                    ("为硬件保留", system.Memory.HardwareReservedBytes.HasValue ? MetricFormatter.FormatBytes(system.Memory.HardwareReservedBytes.Value) : (hardware.Memory.HardwareReservedBytes is { } hr ? MetricFormatter.FormatBytes(hr) : "—"))));
                break;
            case PerformanceResourceKind.Disk:
                DiskDeviceMetrics? disk = resource.SourceIndex < system.Disks.Count ? system.Disks[resource.SourceIndex] : null;
                if (disk is not null)
                {
                    stats.Children.Add(StatCard("活动时间", MetricFormatter.FormatPercent(disk.ActivityPercent.HasValue ? disk.ActivityPercent.Value : null), "平均响应 " + MetricFormatter.FormatLatencyMs(disk.AverageResponseMs.HasValue ? disk.AverageResponseMs.Value : null)));
                    stats.Children.Add(StatCard("容量", MetricFormatter.FormatBytes(disk.CapacityBytes), "可用 " + MetricFormatter.FormatBytes(disk.FreeBytes)));
                    stats.Children.Add(StatCard("读取速度", MetricFormatter.FormatBytesPerSecond(disk.ReadBytesPerSecond.HasValue ? disk.ReadBytesPerSecond.Value : null), null));
                    stats.Children.Add(StatCard("写入速度", MetricFormatter.FormatBytesPerSecond(disk.WriteBytesPerSecond.HasValue ? disk.WriteBytesPerSecond.Value : null), null));
                    stats.Children.Add(StatGrid(
                        ("类型", disk.MediaType ?? "—"),
                        ("系统磁盘", disk.IsSystemDisk ? "是" : "否"),
                        ("页面文件", disk.HasPageFile ? "是" : "否"),
                        ("模型", disk.Model ?? "—")));
                }

                break;
            case PerformanceResourceKind.Network:
                NetworkAdapterMetrics? adapter = resource.SourceIndex < system.NetworkAdapters.Count ? system.NetworkAdapters[resource.SourceIndex] : null;
                if (adapter is not null)
                {
                    stats.Children.Add(StatCard("发送", MetricFormatter.FormatNetworkRate(adapter.SendMbps.HasValue ? adapter.SendMbps.Value : null), null));
                    stats.Children.Add(StatCard("接收", MetricFormatter.FormatNetworkRate(adapter.ReceiveMbps.HasValue ? adapter.ReceiveMbps.Value : null), null));
                    stats.Children.Add(StatCard("适配器名称", adapter.Name, adapter.Description, small: true));
                    stats.Children.Add(StatCard("连接类型", adapter.AdapterType ?? "—", null));
                    stats.Children.Add(StatGrid(
                        ("IPv4", adapter.Ipv4 ?? "—"),
                        ("IPv6", adapter.Ipv6 ?? "—"),
                        ("链路速度", FormatLinkSpeed(adapter.LinkSpeedBitsPerSecond)),
                        ("MTU", adapter.Mtu > 0 ? adapter.Mtu.ToString(CultureInfo.InvariantCulture) : "—")));
                }

                break;
            case PerformanceResourceKind.Gpu:
                GpuAdapterMetrics? gpu = resource.SourceIndex < system.Gpus.Count ? system.Gpus[resource.SourceIndex] : null;
                if (gpu is not null)
                {
                    stats.Children.Add(StatCard("最忙引擎", gpu.BusiestEngine ?? "—", "利用率 " + MetricFormatter.FormatPercent(gpu.UtilizationPercent.HasValue ? gpu.UtilizationPercent.Value : null)));
                    stats.Children.Add(StatCard("专用显存", MetricFormatter.FormatBytes(gpu.DedicatedMemoryBytes),
                        "已用 " + (gpu.DedicatedMemoryUsedBytes.HasValue ? MetricFormatter.FormatBytes(gpu.DedicatedMemoryUsedBytes.Value) : "—")));
                    stats.Children.Add(StatCard("共享显存", MetricFormatter.FormatBytes(gpu.SharedMemoryBytes),
                        "已用 " + (gpu.SharedMemoryUsedBytes.HasValue ? MetricFormatter.FormatBytes(gpu.SharedMemoryUsedBytes.Value) : "—")));
                    stats.Children.Add(StatCard("GPU 温度", MetricFormatter.FormatTemperature(gpu.TemperatureCelsius.HasValue ? gpu.TemperatureCelsius.Value : null), "标准 API 不可得时显示 —"));
                    stats.Children.Add(StatGrid(
                        ("驱动版本", gpu.DriverVersion ?? "—"),
                        ("核心频率", MetricFormatter.FormatFrequencyMhz(gpu.CoreClockMhz.HasValue ? gpu.CoreClockMhz.Value : null)),
                        ("显存频率", MetricFormatter.FormatFrequencyMhz(gpu.MemoryClockMhz.HasValue ? gpu.MemoryClockMhz.Value : null)),
                        ("引擎数", gpu.Engines.Count.ToString(CultureInfo.InvariantCulture))));
                }

                break;
            case PerformanceResourceKind.Battery:
                BatteryMetrics battery = system.Battery;
                stats.Children.Add(StatCard("电量", MetricFormatter.FormatPercent(battery.ChargePercent.HasValue ? battery.ChargePercent.Value : null),
                    battery.OnAcPower == true ? "已接通电源" : battery.IsCharging == true ? "正在充电" : "使用电池"));
                stats.Children.Add(StatCard("放电功率（估算）", battery.DischargePowerWatts.HasValue ? MetricFormatter.FormatWatts(battery.DischargePowerWatts.Value) : "—", "电压 × 电流估算"));
                stats.Children.Add(StatCard("电压", battery.VoltageVolts.HasValue ? battery.VoltageVolts.Value.ToString("0.00", CultureInfo.InvariantCulture) + " V" : "—", null));
                stats.Children.Add(StatCard("健康度", MetricFormatter.FormatPercent(battery.HealthPercent.HasValue ? battery.HealthPercent.Value : null), "满充 ÷ 设计容量"));
                stats.Children.Add(StatGrid(
                    ("当前容量", MetricFormatter.FormatWh(battery.CurrentCapacityMwh.HasValue ? battery.CurrentCapacityMwh.Value : null)),
                    ("完全充电容量", MetricFormatter.FormatWh(battery.FullChargeCapacityMwh.HasValue ? battery.FullChargeCapacityMwh.Value : null)),
                    ("设计容量", MetricFormatter.FormatWh(battery.DesignCapacityMwh.HasValue ? battery.DesignCapacityMwh.Value : null)),
                    ("循环次数", battery.CycleCount.HasValue ? battery.CycleCount.Value.ToString(CultureInfo.InvariantCulture) : "—")));
                break;
            case PerformanceResourceKind.Npu:
                NpuMetrics npu = system.Npu;
                stats.Children.Add(StatCard("利用率", MetricFormatter.FormatPercent(npu.UtilizationPercent.HasValue ? npu.UtilizationPercent.Value : null), npu.EngineName ?? "—"));
                stats.Children.Add(StatCard("内存", MetricFormatter.FormatBytes(npu.MemoryUsedBytes.HasValue ? npu.MemoryUsedBytes.Value : null), null));
                break;
        }

        return stats;
    }

    private static Node StatCard(string label, string value, string? sub, bool small = false)
    {
        var children = new NodeList
        {
            new Text(label) { Class = "wt-stat-label" },
            new Text(value) { Class = "wt-stat-value" + (small ? " small" : string.Empty) },
        };
        if (!string.IsNullOrEmpty(sub))
        {
            children.Add(new Text(sub) { Class = "wt-stat-sub" });
        }

        return new Div { Class = "wt-stat-card", Children = children };
    }

    private static Node StatGrid(params (string Label, string Value)[] cells)
    {
        var grid = new Div { Class = "wt-stat-grid" };
        foreach ((string label, string value) in cells)
        {
            grid.Children.Add(StatCard(label, value, null, small: true));
        }

        return grid;
    }

    private static string FormatUptime(long seconds)
    {
        if (seconds <= 0)
        {
            return "—";
        }

        TimeSpan span = TimeSpan.FromSeconds(seconds);
        return string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalDays} 天 {span.Hours} 小时 {span.Minutes} 分");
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
                        ("当前 / 基准频率", MetricFormatter.FormatFrequencyMhz(cpu.CurrentFrequencyMhz) + " / " + MetricFormatter.FormatFrequencyMhz(cpu.BaseFrequencyMhz)),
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
                        Children = [new Text("CPU 温度不可用：0.1.0 不启用内核传感器或驱动，不伪造温度读数。")],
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
                        ("已压缩", MetricFormatter.FormatBytes(system.Memory.CompressedBytes.HasValue ? system.Memory.CompressedBytes.Value : null)),
                        ("已提交 / 上限", MetricFormatter.FormatBytes(system.Memory.CommitTotalBytes.HasValue ? system.Memory.CommitTotalBytes.Value : null) + " / " + MetricFormatter.FormatBytes(system.Memory.CommitLimitBytes.HasValue ? system.Memory.CommitLimitBytes.Value : null)),
                        ("已缓存", MetricFormatter.FormatBytes(system.Memory.CachedBytes.HasValue ? system.Memory.CachedBytes.Value : null)),
                        ("分页 / 非分页缓冲池", MetricFormatter.FormatBytes(system.Memory.PagedPoolBytes.HasValue ? system.Memory.PagedPoolBytes.Value : null) + " / " + MetricFormatter.FormatBytes(system.Memory.NonPagedPoolBytes.HasValue ? system.Memory.NonPagedPoolBytes.Value : null)),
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
                                UiKit.Kv("序列号（脱敏）", module.SerialNumberMasked ?? "—"),
                            ],
                            });
                        }
                    }

                    slotsCard.Children.Add(new Div
                    {
                        Class = "wt-notice-box",
                        Children = [new Text("时序与温度需内核传感器，不在 0.1.0 范围；序列号仅显示脱敏后的后 4 位。")],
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

                    grid.Children.Add(InfoCard("设备与累计数据",
                        ("型号", disk?.Model ?? live?.Model),
                        ("固件", disk?.Firmware),
                        ("序列号", disk?.SerialNumber),
                        ("接口", disk?.BusType ?? live?.MediaType),
                        ("容量 / 可用", MetricFormatter.FormatBytes(live?.CapacityBytes ?? disk?.CapacityBytes) + " / " + MetricFormatter.FormatBytes(live?.FreeBytes)),
                        ("卷", disk?.Volumes.Count > 0 ? string.Join(" ", disk.Volumes) : live?.MountPoint),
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
                        ("类型", live?.AdapterType ?? adapter?.AdapterType),
                        ("链路速度", FormatLinkSpeed(live?.LinkSpeedBitsPerSecond ?? adapter?.LinkSpeedBitsPerSecond ?? 0)),
                        ("IPv4", live?.Ipv4 ?? adapter?.Ipv4),
                        ("IPv6", live?.Ipv6 ?? adapter?.Ipv6),
                        ("物理地址", live?.MacAddress ?? adapter?.MacAddress),
                        ("MTU", (live?.Mtu ?? adapter?.Mtu) is { } mtu and > 0 ? mtu.ToString(CultureInfo.InvariantCulture) : "—"),
                        ("驱动版本", live?.DriverVersion ?? adapter?.DriverVersion),
                        ("驱动日期", live?.DriverDate ?? adapter?.DriverDate)));
                    grid.Children.Add(InfoCard("流量统计",
                        ("发送速率", MetricFormatter.FormatNetworkRate(live?.SendMbps.HasValue == true ? live.SendMbps.Value : null)),
                        ("接收速率", MetricFormatter.FormatNetworkRate(live?.ReceiveMbps.HasValue == true ? live.ReceiveMbps.Value : null)),
                        ("会话累计发送", adapter is null ? null : MetricFormatter.FormatBytes(adapter.TotalSentBytes)),
                        ("会话累计接收", adapter is null ? null : MetricFormatter.FormatBytes(adapter.TotalReceivedBytes)),
                        ("连接状态", (live?.IsUp ?? adapter?.IsUp) == true ? "已连接" : "未连接")));
                    break;
                }

            case PerformanceResourceKind.Gpu:
                {
                    GpuAdapterMetrics? live = current.SourceIndex < system.Gpus.Count ? system.Gpus[current.SourceIndex] : null;
                    GpuHardwareInfo? gpu = live is null ? null : FindGpu(hardware, live.Name);
                    grid.Children.Add(InfoCard("GPU 信息",
                        ("型号", live?.Name ?? gpu?.Name),
                        ("驱动版本 / 日期", (gpu?.DriverVersion ?? "—") + " / " + (gpu?.DriverDate ?? live?.DriverVersion ?? "—")),
                        ("专用显存", MetricFormatter.FormatBytes(live?.DedicatedMemoryBytes ?? gpu?.DedicatedMemoryBytes)),
                        ("共享显存", MetricFormatter.FormatBytes(live?.SharedMemoryBytes ?? gpu?.SharedMemoryBytes)),
                        ("立即可用 DirectX", gpu?.DirectXVersion),
                        ("物理位置", gpu?.PhysicalLocation),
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
                        Children = [new Text("实测 GPU 功耗需要 NVML/ADLX 等厂商 SDK，不在依赖白名单内；WinTask 不伪造瓦数。GPU 温度/频率标准 API 不可得时显示 —。")],
                    });
                    grid.Children.Add(engineCard);
                    break;
                }

            case PerformanceResourceKind.Battery:
                {
                    BatteryMetrics battery = system.Battery;
                    BatteryHardwareInfo hw = hardware.Battery;
                    string serial = hw.SerialNumber is { Length: > 4 } s ? "****" + s[^4..] : (string.IsNullOrEmpty(hw.SerialNumber) ? "—" : "****");
                    grid.Children.Add(InfoCard("电池详情",
                        ("制造商 / 型号", (battery.Manufacturer ?? hw.Manufacturer ?? "—") + " / " + (battery.Model ?? hw.Model ?? "—")),
                        ("序列号（脱敏）", serial),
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
                        ("设备路径", battery.DevicePath)));
                    grid.Children.Add(new Div
                    {
                        Class = "wt-notice-box",
                        Children = [new Text("放电功率由电压 × 电流计算并标注估算；循环次数不可得时显示 —，不虚报。")],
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
            kv.Children.Add(UiKit.Kv(key, value));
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

    /// <summary>Builds the non-modal hardware details sheet.</summary>
    public static Node? BuildHardwareSheet(AppModel model, UiState ui, HardwareOverview hardware, bool loading)
    {
        if (!ui.HardwareSheetOpen)
        {
            return null;
        }

        var body = new NodeList();
        if (hardware.CollectedAtUnixMs == 0)
        {
            body.Add(new Div
            {
                Class = "wt-notice-box",
                Children = [new Text(loading ? "正在后台采集硬件信息…（不阻塞 UI，通常不超过 100 ms 显示缓存）" : "尚未采集到硬件信息")],
            });
        }

        var cpu = hardware.Cpu;
        var cpuKv = new Div { Class = "wt-kv" };
        cpuKv.Children.Add(UiKit.Kv("处理器", cpu.Name));
        cpuKv.Children.Add(UiKit.Kv("厂商 / 架构", (cpu.Manufacturer ?? "—") + " / " + (cpu.Architecture ?? "—")));
        cpuKv.Children.Add(UiKit.Kv("核心 / 线程", cpu.PhysicalCores + " / " + cpu.LogicalProcessors));
        cpuKv.Children.Add(UiKit.Kv("P 核 / E 核", cpu.PerformanceCores is null ? "—" : cpu.PerformanceCores + " / " + (cpu.EfficiencyCores?.ToString(CultureInfo.InvariantCulture) ?? "—")));
        cpuKv.Children.Add(UiKit.Kv("基准 / 当前频率", MetricFormatter.FormatFrequencyMhz(cpu.BaseFrequencyMhz) + " / " + MetricFormatter.FormatFrequencyMhz(cpu.CurrentFrequencyMhz)));
        cpuKv.Children.Add(UiKit.Kv("缓存 L1 / L2 / L3", MetricFormatter.FormatBytes(cpu.L1CacheBytes) + " / " + MetricFormatter.FormatBytes(cpu.L2CacheBytes) + " / " + MetricFormatter.FormatBytes(cpu.L3CacheBytes)));
        cpuKv.Children.Add(UiKit.Kv("虚拟化 / NUMA", (cpu.VirtualizationEnabled is { } v ? (v ? "已启用" : "未启用") : "—") + " / " + (cpu.NumaNodes?.ToString(CultureInfo.InvariantCulture) ?? "—")));
        cpuKv.Children.Add(UiKit.Kv("指令集", cpu.InstructionSets.Count == 0 ? "—" : string.Join(" ", cpu.InstructionSets)));
        body.Add(Section("CPU", cpuKv));

        var memory = hardware.Memory;
        var memoryKv = new Div { Class = "wt-kv" };
        memoryKv.Children.Add(UiKit.Kv("物理内存", MetricFormatter.FormatBytes(memory.TotalBytes)));
        memoryKv.Children.Add(UiKit.Kv("插槽（已用 / 总）", (memory.UsedSlots?.ToString(CultureInfo.InvariantCulture) ?? "—") + " / " + (memory.TotalSlots?.ToString(CultureInfo.InvariantCulture) ?? "—")));
        memoryKv.Children.Add(UiKit.Kv("速度 / 类型", (memory.SpeedMhz is { } speed ? speed + " MT/s" : "—") + " / " + (memory.Modules.Count > 0 ? memory.Modules[0].MemoryType ?? "—" : "—")));
        memoryKv.Children.Add(UiKit.Kv("为硬件保留", MetricFormatter.FormatBytes(memory.HardwareReservedBytes)));
        if (memory.Modules.Count > 0)
        {
            foreach (MemoryModuleInfo module in memory.Modules)
            {
                memoryKv.Children.Add(UiKit.Kv(
                    "插槽 " + (module.Slot ?? "—"),
                    MetricFormatter.FormatBytes(module.CapacityBytes) + " · " + (module.ConfiguredSpeedMhz is { } cs ? cs + " MT/s" : "—") + " · " + (module.Manufacturer ?? "—") + " " + (module.PartNumber ?? string.Empty) + " · 序列号 " + (module.SerialNumberMasked ?? "—")));
            }
        }

        body.Add(Section("内存", memoryKv));

        if (hardware.Gpus.Count > 0)
        {
            var gpuKv = new Div { Class = "wt-kv" };
            foreach (GpuHardwareInfo gpu in hardware.Gpus)
            {
                gpuKv.Children.Add(UiKit.Kv(
                    "GPU " + gpu.Index.ToString(CultureInfo.InvariantCulture),
                    (gpu.Name ?? "—") + " · 专用 " + MetricFormatter.FormatBytes(gpu.DedicatedMemoryBytes) + " · 共享 " + MetricFormatter.FormatBytes(gpu.SharedMemoryBytes)
                    + " · 驱动 " + (gpu.DriverVersion ?? "—") + " " + (gpu.DriverDate ?? string.Empty) + " · DirectX " + (gpu.DirectXVersion ?? "—")));
            }

            body.Add(Section("GPU", gpuKv));
        }

        if (hardware.Disks.Count > 0)
        {
            var diskKv = new Div { Class = "wt-kv" };
            foreach (DiskHardwareInfo disk in hardware.Disks)
            {
                diskKv.Children.Add(UiKit.Kv(
                    "磁盘 " + disk.Index.ToString(CultureInfo.InvariantCulture),
                    (disk.Model ?? "—") + " · " + (disk.BusType ?? "—") + " · " + MetricFormatter.FormatBytes(disk.CapacityBytes)
                    + " · 卷 " + (disk.Volumes.Count > 0 ? string.Join(" ", disk.Volumes) : "—") + " · 健康 " + (disk.HealthStatus ?? "—")));
            }

            body.Add(Section("磁盘", diskKv));
        }

        if (hardware.NetworkAdapters.Count > 0)
        {
            var netKv = new Div { Class = "wt-kv" };
            foreach (AdapterHardwareInfo adapter in hardware.NetworkAdapters)
            {
                netKv.Children.Add(UiKit.Kv(
                    adapter.Name,
                    (adapter.Description ?? adapter.AdapterType ?? "—") + " · " + FormatLinkSpeed(adapter.LinkSpeedBitsPerSecond) + " · IPv4 " + (adapter.Ipv4 ?? "—")
                    + " · IPv6 " + (adapter.Ipv6 ?? "—") + " · MAC " + (adapter.MacAddress ?? "—") + " · MTU " + (adapter.Mtu > 0 ? adapter.Mtu.ToString(CultureInfo.InvariantCulture) : "—")
                    + " · 驱动 " + (adapter.DriverVersion ?? "—")));
            }

            body.Add(Section("网络", netKv));
        }

        SystemHardwareInfo sys = hardware.System;
        var systemKv = new Div { Class = "wt-kv" };
        systemKv.Children.Add(UiKit.Kv("Windows", sys.WindowsVersion));
        systemKv.Children.Add(UiKit.Kv("Build / 版本", sys.BuildNumber > 0 ? sys.BuildNumber.ToString(CultureInfo.InvariantCulture) + " · " + (sys.Edition ?? "—") : "—"));
        systemKv.Children.Add(UiKit.Kv("固件 / Secure Boot", (sys.UefiFirmware is { } uefi ? (uefi ? "UEFI" : "BIOS") : "—") + " / " + (sys.SecureBootEnabled is { } sb ? (sb ? "已启用" : "未启用") : "—")));
        systemKv.Children.Add(UiKit.Kv("BIOS", (sys.BiosVendor ?? "—") + " " + (sys.BiosVersion ?? string.Empty) + " " + (sys.BiosDate ?? string.Empty)));
        systemKv.Children.Add(UiKit.Kv("主板", (sys.BoardManufacturer ?? "—") + " " + (sys.BoardProduct ?? string.Empty)));
        body.Add(Section("系统", systemKv));

        var batteryKv = new Div { Class = "wt-kv" };
        BatteryHardwareInfo battery = hardware.Battery;
        batteryKv.Children.Add(UiKit.Kv("状态", battery.IsPresent ? "检测到电池" : "未检测到电池"));
        if (battery.IsPresent)
        {
            batteryKv.Children.Add(UiKit.Kv("制造商 / 型号", (battery.Manufacturer ?? "—") + " / " + (battery.Model ?? "—")));
            batteryKv.Children.Add(UiKit.Kv("设计 / 满充容量", MetricFormatter.FormatWh(battery.DesignCapacityMwh) + " / " + MetricFormatter.FormatWh(battery.FullChargeCapacityMwh)));
            batteryKv.Children.Add(UiKit.Kv("健康度 / 循环次数", MetricFormatter.FormatPercent(battery.HealthPercent) + " / " + (battery.CycleCount?.ToString(CultureInfo.InvariantCulture) ?? "—")));
            batteryKv.Children.Add(UiKit.Kv("化学成分", battery.Chemistry));
        }

        body.Add(Section("电池", batteryKv));
        if (hardware.Sources.Count > 0)
        {
            body.Add(new Text("数据来源：" + string.Join("、", hardware.Sources) + "；缺失字段显示 —，不伪造读数。") { Class = "wt-field-desc" });
        }

        return new Div
        {
            Class = "wt-sheet-panel",
            AriaLabel = "硬件详情",
            Children =
            [
                new Div
                {
                    Class = "wt-sheet-header",
                    Children =
                    [
                        new Div
                        {
                            Class = "wt-sheet-section",
                            Children =
                            [
                                new Text("硬件详情") { Class = "wt-sheet-title" },
                                new Text("标准权限读取；不安装驱动或服务") { Class = "wt-sheet-sub" },
                            ],
                        },
                        new Div
                        {
                            Class = "wt-toolbar",
                            Children =
                            [
                                UiKit.Button("刷新", () => _ = model.EnsureHardwareAsync(forceRefresh: true), "ghost small"),
                                UiKit.IconButton("✕", model.CloseHardwareSheet, "关闭硬件详情"),
                            ],
                        },
                    ],
                },
                new Div { Class = "wt-sheet-body", Children = body },
            ],
        };
    }

    private static Node Section(string title, Node content) => new Div
    {
        Class = "wt-sheet-section",
        Children =
        [
            new Text(title) { Class = "wt-section-title" },
            content,
        ],
    };
}
