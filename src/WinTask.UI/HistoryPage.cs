using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using WinTask.Domain;

namespace WinTask.UI;

/// <summary>
/// 7-day local history page (0.3-008): KPI cards, trend chart with compare, event timeline,
/// Top processes, replay, diagnosis suggestions and .wtrace export/import.
/// </summary>
public sealed class HistoryPage : Component
{
    private static readonly (HistoryMetricKind Kind, string Label, string Short, string Color)[] s_metrics =
    [
        (HistoryMetricKind.Cpu, "CPU", "CPU", "#3b82f6"),
        (HistoryMetricKind.Memory, "内存", "内存", "#8b5cf6"),
        (HistoryMetricKind.Disk, "磁盘", "磁盘", "#10b981"),
        (HistoryMetricKind.Network, "网络", "网络", "#f59e0b"),
        (HistoryMetricKind.Gpu, "GPU", "GPU", "#06b6d4"),
    ];

    private readonly Ref<Element> _warnCardRef = new();
    private readonly List<Ref<Element>> _warnTipRefs = [];
    private int _activeWarnTip = -1;
    private double _warnTipRowTop;
    private double _warnTipRowBottom;
    private Rect _warnTipRowScreenRect;

    public AppModel? Model { get; set; }

    protected override void OnUnmount()
    {
        _warnTipRefs.Clear();
        _activeWarnTip = -1;
        base.OnUnmount();
    }

    protected override Node Build()
    {
        Loc.Use(Model?.Settings.Language.Preference ?? LanguagePreference.SimplifiedChinese);
        return Loc.Apply(BuildCore());
    }

    private Node BuildCore()
    {
        AppModel? model = Model;
        if (model is null)
        {
            return new Div { Class = "wt-page" };
        }

        UiState ui = model.Ui.Value;
        HistoryStatus status = model.HistoryStatusState.Value;
        IReadOnlyList<HistoryFramePoint> frames = model.HistoryFrames.Value;
        IReadOnlyList<HistoryFramePoint> compareFrames = model.HistoryCompareFrames.Value;
        IReadOnlyList<HistoryProcessAggregate> processes = model.HistoryTopProcesses.Value;
        IReadOnlyList<HistoryEvent> events = model.HistoryEvents.Value;
        bool loading = model.HistoryLoading.Value;
        string? error = model.HistoryError.Value;
        bool imported = model.HistorySourceState.Value.IsImported;

        var page = new Div
        {
            Class = "wt-page wt-page-history",
            AriaLabel = "历史",
            OnPointerMove = e =>
            {
                if (_activeWarnTip >= 0 && !ContainsWarningRow(e.Position))
                {
                    HideWarningTip();
                }
            },
            OnPointerLeave = _ => HideWarningTip(),
        };
        page.Children.Add(BuildHeader(model, ui, status, loading));

        if (!imported && model.Runtime.History is null)
        {
            page.Children.Add(Notice("本地历史不可用", "当前运行环境未启用 SQLite 历史存储，暂时无法读取本地历史记录。"));
            return page;
        }

        if (!imported && !status.Enabled)
        {
            page.Children.Add(Notice("本地历史已关闭", "可在 设置 → 历史 中开启本地黑匣子（默认保留 7 天；数据仅保存在本机，零遥测）。"));
        }

        if (!string.IsNullOrEmpty(error))
        {
            page.Children.Add(Notice("读取历史失败", error!));
        }

        if (!loading && status.FrameCount == 0 && frames.Count == 0 && events.Count == 0 && (imported || status.Enabled))
        {
            page.Children.Add(imported
                ? Notice("导入副本暂无数据", "该 .wtrace 副本中没有可显示的历史帧或事件。")
                : Notice("暂无历史数据", "历史通常每 5 秒记录一次系统与 Top 进程样本；运行一段时间后这里会出现 KPI、趋势与事件。"));
            return page;
        }

        if (ui.HistoryReplayAtUnixMs is { } replayAt)
        {
            page.Children.Add(BuildReplayCard(model, replayAt, model.HistoryReplayFrame.Value, model.HistoryReplayProcesses.Value));
        }

        var body = new Div { Class = "wt-hist-body" };
        HistoryPageProjection projection = HistoryPageProjection.Build(frames, compareFrames);
        body.Children.Add(BuildKpiGrid(model, ui, projection));
        body.Children.Add(BuildChartAndEvents(model, ui, projection, events));
        body.Children.Add(BuildTopAndDiagnosis(model, ui, processes));
        page.Children.Add(body);
        return page;
    }

    private static Node BuildHeader(AppModel model, UiState ui, HistoryStatus status, bool loading)
    {
        HistoryViewSource source = model.HistorySourceState.Value;
        bool imported = source.IsImported;
        string retention = status.RetentionDays > 0 ? status.RetentionDays.ToString(CultureInfo.InvariantCulture) : model.Settings.History.RetentionDays.ToString(CultureInfo.InvariantCulture);
        string subtitle;
        if (imported)
        {
            string earliest = source.EarliestUnixMs is { } e ? AppModel.FormatHistoryTime(e) : "—";
            string latest = source.LatestUnixMs is { } l ? AppModel.FormatHistoryTime(l) : "—";
            subtitle = "导入副本（只读）· " + (source.FileName ?? "未知文件") + " · 数据时间 " + earliest + " – " + latest + " · 不影响本机历史";
        }
        else
        {
            subtitle = Loc.T(string.Create(CultureInfo.InvariantCulture, $"本机历史记录 · 保留 {retention} 天 · 通常每 5 秒记录一次 · 本地 SQLite（WAL）· 零遥测"));
            if (status.SizeBytes > 0)
            {
                subtitle += Loc.T(string.Create(CultureInfo.InvariantCulture, $" · 已用 {MetricFormatter.FormatBytes(status.SizeBytes)}"));
            }

            if (status.PartialData)
            {
                subtitle += Loc.T(" · 部分数据可能缺失");
            }
        }

        string badgeText = loading
            ? "读取中"
            : imported
                ? "导入副本 · 只读"
                : ui.HistoryReplayAtUnixMs is not null ? "本机历史 · 回放中" : "本机历史 · 实时";
        string badgeClass = imported ? "wt-hist-badge imported" : "wt-hist-badge";
        var head = new Div { Class = "wt-perf-head wt-hist-head" };
        var text = new Div
        {
            Class = "wt-perf-head-text",
            Children =
            [
                new Div
                {
                    Class = "wt-perf-title-line",
                    Children =
                    [
                        new Text("历史") { Class = "wt-perf-title" },
                        loading ? UiKit.Badge("读取中", "wt-hist-loading") : UiKit.Badge(badgeText, badgeClass),
                    ],
                },
                new Text(subtitle) { Class = "wt-perf-subtitle" },
            ],
        };
        head.Children.Add(text);

        var actions = new Div { Class = "wt-perf-actions wt-hist-actions" };
        actions.Children.Add(ManagementUi.Segmented(
            ("1 小时", ui.HistoryRange == HistoryRangePreset.Hour1, () => model.SetHistoryRange(HistoryRangePreset.Hour1)),
            ("24 小时", ui.HistoryRange == HistoryRangePreset.Hour24, () => model.SetHistoryRange(HistoryRangePreset.Hour24)),
            ("7 天", ui.HistoryRange == HistoryRangePreset.Day7, () => model.SetHistoryRange(HistoryRangePreset.Day7))));
        actions.Children.Add(UiKit.Button(
            ui.HistoryCompare ? "对比：开" : "对比上一时段",
            model.ToggleHistoryCompare,
            "small" + (ui.HistoryCompare ? " active" : string.Empty),
            tooltip: "在同一图表中叠加上一时段的趋势"));
        actions.Children.Add(UiKit.Button(
            imported ? "返回实时历史" : "追踪最新",
            () => _ = (imported ? model.ReturnToLiveHistoryAsync() : model.TrackLatestHistoryAsync()),
            "small" + (!imported && ui.HistoryReplayAtUnixMs is not null ? " active" : string.Empty),
            tooltip: imported ? "关闭导入副本并返回本机实时历史" : "清除回放并刷新到最新历史",
            icon: imported ? WtIcons.Restore : WtIcons.Refresh));
        actions.Children.Add(UiKit.IconButton(WtIcons.Refresh, () => _ = model.LoadHistoryAsync(), "刷新历史", tooltip: "刷新当前历史数据源", size: 16));
        actions.Children.Add(UiKit.Button("导出 .wtrace", () => _ = ExportCurrentRangeAsync(model), "small", tooltip: "导出当前时段（默认脱敏命令行/路径/用户名）", icon: WtIcons.FileText));
        actions.Children.Add(UiKit.Button("导入", () => _ = model.ImportHistoryAsync(), "small", tooltip: "导入 .wtrace 为只读副本并切换查看", icon: WtIcons.Folder));

        var wrapper = new Div { Class = "wt-hist-header" };
        wrapper.Children.Add(head);
        wrapper.Children.Add(actions);
        return wrapper;
    }

    private static Task ExportCurrentRangeAsync(AppModel model)
    {
        (long from, long to) = model.GetHistoryRangeBounds(model.Ui.Peek().HistoryRange);
        return model.ExportHistoryAsync(from, to);
    }

    private static Node BuildKpiGrid(AppModel model, UiState ui, HistoryPageProjection projection)
    {
        var grid = new Div { Class = "wt-kpi-grid", Role = Role.Group, AriaLabel = "历史 KPI" };
        for (int m = 0; m < s_metrics.Length; m++)
        {
            (HistoryMetricKind kind, string label, string shortLabel, string color) = s_metrics[m];
            (double? avg, double? peak, double? min) = projection.Stats[m];
            string valueText = kind == HistoryMetricKind.Network ? MetricFormatter.FormatBytesPerSecond(avg) : MetricFormatter.FormatPercent(avg);
            string sub = "峰值 " + FormatMetric(kind, peak) + " · 最低 " + FormatMetric(kind, min);
            var spark = new Div
            {
                Class = "wt-kpi-spark",
                Children =
                [
                    new SparklineChartView
                    {
                        Series = projection.KpiSparklines[m],
                        Color = color,
                        Width = 140f,
                        Height = 26f,
                        Dark = ShellPage.ResolveDark(model, ui),
                    },
                ],
            };
            var card = new Div
            {
                Class = "wt-kpi-card" + (ui.HistoryMetric == kind ? " active" : string.Empty),
                Role = Role.Button,
                TabIndex = 0,
                AriaLabel = Loc.T(label) + " " + Loc.T("平均") + " " + valueText + (Loc.IsEnglish ? ", " : "，") + Loc.T(sub),
                Children =
                [
                    new Span(shortLabel) { Class = "wt-kpi-head" },
                    new Span(valueText) { Class = "wt-kpi-val" },
                    new Span(sub) { Class = "wt-kpi-sub" },
                    spark,
                ],
            };
            HistoryMetricKind captured = kind;
            card.OnClick = e =>
            {
                e.StopPropagation();
                model.SetHistoryMetric(captured);
            };
            card.OnKeyDown = e =>
            {
                if (e.Key is "Enter" or " ")
                {
                    e.PreventDefault();
                    model.SetHistoryMetric(captured);
                }
            };
            grid.Children.Add(card);
        }

        return grid;
    }

    private static Node BuildChartAndEvents(AppModel model, UiState ui, HistoryPageProjection projection, IReadOnlyList<HistoryEvent> events)
    {
        var layout = new Div { Class = "wt-history-grid" };
        (HistoryMetricKind kind, string label, _, string color) = MetricFor(ui.HistoryMetric);
        int metricIndex = MetricIndexOf(kind);
        double?[] values = projection.Series[metricIndex];
        IReadOnlyList<HistoryFramePoint> frames = projection.Frames;
        IReadOnlyList<HistoryFramePoint> compareFrames = projection.CompareFrames;
        (double? avg, double? peak, double? min) = projection.Stats[metricIndex];

        var chartCard = new Div { Class = "wt-card wt-chart-card wt-hist-chart-card" };
        var chartHead = new Div { Class = "wt-chart-head" };
        chartHead.Children.Add(new Div
        {
            Class = "wt-metric-head-left",
            Children =
            [
                new Text(label + " · 平均") { Class = "wt-metric-label" },
                new Text(FormatMetric(kind, avg)) { Class = "wt-metric-big" },
            ],
        });
        var right = new Div { Class = "wt-metric-head-right" };
        var metricSeg = new Div { Class = "wt-seg wt-seg-small", Role = Role.Group, AriaLabel = "趋势指标" };
        for (int i = 0; i < s_metrics.Length; i++)
        {
            HistoryMetricKind metricKind = s_metrics[i].Kind;
            string metricShort = s_metrics[i].Short;
            var button = new Div
            {
                Class = "wt-seg-btn" + (ui.HistoryMetric == metricKind ? " active" : string.Empty),
                Role = Role.Button,
                TabIndex = 0,
                AriaLabel = metricShort,
                Children = [new Text(metricShort)],
            };
            button.OnClick = e =>
            {
                e.StopPropagation();
                model.SetHistoryMetric(metricKind);
            };
            metricSeg.Children.Add(button);
        }

        right.Children.Add(metricSeg);
        right.Children.Add(new Text("峰值 " + FormatMetric(kind, peak) + " · 最低 " + FormatMetric(kind, min) + (ui.HistoryCompare ? " · 对比上一时段" : string.Empty)) { Class = "wt-hist-legend" });
        chartHead.Children.Add(right);
        chartCard.Children.Add(chartHead);

        if (frames.Count == 0)
        {
            chartCard.Children.Add(new Div { Class = "wt-hist-chart-empty", Children = [new Text("所选时段暂无采样点")] });
        }
        else
        {
            double?[]? compareSeries = ui.HistoryCompare ? projection.CompareSeries?[metricIndex] : null;

            double max = ChartMax(kind, values, compareSeries);

            var chartHost = new Div
            {
                Class = "wt-hist-chart-host",
                Children =
                [
                    new StaticChartAreaView
                    {
                        SeriesA = values,
                        SeriesB = compareSeries,
                        Max = max,
                        ColorA = color,
                        ColorB = compareSeries is null ? null : "#94a3b8",
                        Width = 720f,
                        Height = 190f,
                        Dark = ShellPage.ResolveDark(model, ui),
                    },
                ],
            };
            (long from, long to) = model.GetHistoryRangeBounds(ui.HistoryRange);
            if (ui.HistoryReplayAtUnixMs is { } replayAt && replayAt >= from && replayAt <= to && to > from)
            {
                double fraction = Math.Clamp((replayAt - from) / (double)(to - from), 0d, 1d);
                var marker = new Div
                {
                    Class = "wt-hist-replay-marker",
                    Style = string.Create(CultureInfo.InvariantCulture, $"left:{fraction * 100:0.##}%;"),
                    Children =
                    [
                        new Div
                        {
                            Class = "wt-hist-replay-marker-label",
                            Children = [new Text("回放 " + AppModel.FormatHistoryTime(replayAt))],
                        },
                    ],
                };
                chartHost.Children.Add(marker);
            }

            chartCard.Children.Add(chartHost);
            chartCard.Children.Add(new Div
            {
                Class = "wt-chart-xaxis wt-hist-xaxis",
                Children =
                [
                    new Text(FormatAxisTime(from, ui.HistoryRange)),
                    new Text(FormatAxisTime((from + to) / 2, ui.HistoryRange)),
                    new Text(FormatAxisTime(to, ui.HistoryRange)),
                ],
            });
        }

        layout.Children.Add(chartCard);
        layout.Children.Add(BuildTimeline(model, ui, events));
        return layout;
    }

    private static Node BuildTimeline(AppModel model, UiState ui, IReadOnlyList<HistoryEvent> events)
    {
        var card = new Div { Class = "wt-card wt-hist-timeline-card" };
        var head = new Div { Class = "wt-hist-card-head" };
        head.Children.Add(new Text("事件时间线") { Class = "wt-hist-card-title" });
        head.Children.Add(new Text(events.Count.ToString(CultureInfo.InvariantCulture) + " 条") { Class = "wt-hist-muted" });
        card.Children.Add(head);
        var list = new Div { Class = "wt-hist-timeline" };
        if (events.Count == 0)
        {
            list.Children.Add(new Text("暂无事件（CPU/内存/磁盘/GPU 持续高压与采样空档会记录在这里）") { Class = "wt-hist-empty-line" });
        }
        else
        {
            for (int i = 0; i < events.Count && i < 60; i++)
            {
                HistoryEvent ev = events[i];
                string tone = ev.Severity switch
                {
                    HistoryEventSeverity.Critical => " danger",
                    HistoryEventSeverity.Warning => " warn",
                    _ => string.Empty,
                };
                bool activeReplay = ui.HistoryReplayAtUnixMs is { } replayAt && Math.Abs(ev.TimestampUnixMs - replayAt) <= 1000;
                var item = new Div
                {
                    Class = "wt-tl-item" + tone + (activeReplay ? " active" : string.Empty),
                    Role = Role.Button,
                    TabIndex = 0,
                    AriaLabel = Loc.T("事件") + " " + Loc.T(ev.Title) + " " + ModelHistoryTime(ev.TimestampUnixMs),
                    Children =
                    [
                        new Span { Class = "wt-tl-dot" },
                        new Div
                        {
                            Class = "wt-tl-body",
                            Children =
                            [
                                new Div
                                {
                                    Class = "wt-tl-top",
                                    Children =
                                    [
                                        new Span(ev.Title) { Class = "wt-tl-title" },
                                        new Span(ModelHistoryTime(ev.TimestampUnixMs)) { Class = "wt-tl-time" },
                                    ],
                                },
                                new Text(ev.Detail) { Class = "wt-tl-desc" },
                            ],
                        },
                    ],
                };
                item.OnClick = e =>
                {
                    e.StopPropagation();
                    _ = model.ReplayHistoryAsync(ev.TimestampUnixMs);
                };
                item.OnPointerDown = e =>
                {
                    if (e.Button == PointerButtons.Right)
                    {
                        e.PreventDefault();
                        e.StopPropagation();
                        model.OpenContextMenu(new ContextMenuModel(
                        [
                            new ContextMenuItem("回放该时刻", Invoke: () => _ = model.ReplayHistoryAsync(ev.TimestampUnixMs)),
                            new ContextMenuItem("复制事件摘要", Invoke: () => _ = model.CopyTextAndToastAsync(Loc.T(ev.Title) + " · " + ModelHistoryTime(ev.TimestampUnixMs) + " · " + Loc.T(ev.Detail), "已复制事件摘要")),
                            new ContextMenuItem("导出所选时段 .wtrace", Invoke: () => _ = ExportCurrentRangeAsync(model)),
                        ], e.Position.X, e.Position.Y, "历史事件"));
                    }
                };
                list.Children.Add(item);
            }
        }

        card.Children.Add(list);
        card.Children.Add(new Text("事件来自本地历史阈值规则；点击事件可回放到该时刻，并同步更新图表标记与 Top 进程。") { Class = "wt-hist-foot" });
        return card;
    }

    private Node BuildTopAndDiagnosis(AppModel model, UiState ui, IReadOnlyList<HistoryProcessAggregate> processes)
    {
        var layout = new Div { Class = "wt-history-bottom" };
        var topCard = new Div { Class = "wt-card wt-hist-top-card" };
        bool replayActive = ui.HistoryReplayAtUnixMs is not null;
        IReadOnlyList<HistoryProcessAggregate> displayProcesses = replayActive ? model.HistoryReplayProcesses.Value : processes;
        var head = new Div { Class = "wt-hist-card-head" };
        head.Children.Add(new Text(replayActive ? "Top 进程 · 回放时刻附近" : "Top 进程 · 按平均 CPU") { Class = "wt-hist-card-title" });
        head.Children.Add(new Text(displayProcesses.Count.ToString(CultureInfo.InvariantCulture) + " 项") { Class = "wt-hist-muted" });
        topCard.Children.Add(head);

        var toolbar = new Div { Class = "wt-hist-top-toolbar" };
        toolbar.Children.Add(ManagementUi.SearchBox(ui.HistorySearch, "搜索 Top 进程", model.SetHistorySearch));
        toolbar.Children.Add(UiKit.Button(
            ui.HistoryWatchedOnly ? "仅观察：开" : "仅观察",
            model.ToggleHistoryWatchedOnly,
            "small" + (ui.HistoryWatchedOnly ? " active" : string.Empty),
            tooltip: "只显示观察列表中的进程"));
        int watchedCount = model.Runtime.History?.WatchedProcesses.Count ?? 0;
        toolbar.Children.Add(new Text("观察列表 " + watchedCount.ToString(CultureInfo.InvariantCulture) + " 项") { Class = "wt-hist-muted" });
        topCard.Children.Add(toolbar);

        IReadOnlyDictionary<string, IReadOnlyList<double?>> sparklines = model.HistoryTopSparklines.Value;
        var table = new Div { Class = "wt-hist-table", Role = Role.Grid, AriaLabel = "历史 Top 进程" };
        var header = new Div { Class = "wt-hist-row head", Role = Role.Row };
        string[] columns = [Loc.T("进程", "col"), "趋势", "平均 CPU", "变化", "峰值 CPU", "内存峰值", "网络", "样本"];
        for (int i = 0; i < columns.Length; i++)
        {
            header.Children.Add(new Span(columns[i]) { Class = "wt-hist-cell" });
        }

        table.Children.Add(header);
        int shown = 0;
        for (int i = 0; i < displayProcesses.Count; i++)
        {
            HistoryProcessAggregate process = displayProcesses[i];
            if (!string.IsNullOrWhiteSpace(ui.HistorySearch) && !process.Name.Contains(ui.HistorySearch, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            shown++;
            string trendText;
            string trendClass;
            if (process.CpuTrendPercent is { } trend)
            {
                bool up = trend >= 0;
                trendText = (up ? "↑ " : "↓ ") + Math.Abs(trend).ToString("0.0", CultureInfo.InvariantCulture) + "%";
                trendClass = up ? " up" : " down";
            }
            else
            {
                trendText = "—";
                trendClass = string.Empty;
            }

            string sparkKey = process.Key.ToString();
            Node spark = sparklines.TryGetValue(sparkKey, out IReadOnlyList<double?>? series) && series.Count > 0
                ? new SparklineChartView
                {
                    Series = series,
                    Color = "#3b82f6",
                    Width = 74f,
                    Height = 20f,
                    Dark = ShellPage.ResolveDark(model, ui),
                }
                : new Text("—") { Class = "wt-hist-muted" };
            string networkText = process.NetworkBytes.HasValue ? MetricFormatter.FormatBytes(process.NetworkBytes.Value) : MetricFormatter.NotAvailable;
            string networkTitle = process.NetworkBytes.HasValue
                ? "ETW 按 PID 归属的累计网络流量"
                : "逐进程网络无法归属";

            var row = new Div
            {
                Class = "wt-hist-row",
                Role = Role.Row,
                TabIndex = 0,
                AriaLabel = Loc.Protected(process.Name) + " " + Loc.T("平均 CPU") + " " + MetricFormatter.FormatPercent(process.AverageCpuPercent),
                Children =
                [
                    new Span { Class = "wt-hist-cell name", Children = [new Text(Loc.Protected(process.Name))] },
                    new Div { Class = "wt-hist-cell spark", Children = [spark] },
                    new Span(MetricFormatter.FormatPercent(process.AverageCpuPercent)) { Class = "wt-hist-cell num" },
                    new Span(trendText) { Class = "wt-hist-cell num delta" + trendClass },
                    new Span(MetricFormatter.FormatPercent(process.PeakCpuPercent)) { Class = "wt-hist-cell num" },
                    new Span(MetricFormatter.FormatProcessMemory(process.PeakMemoryBytes)) { Class = "wt-hist-cell num" },
                    new Span(networkText) { Class = "wt-hist-cell num" + (process.NetworkBytes.HasValue ? string.Empty : " muted") },
                    new Span(process.SampleCount.ToString(CultureInfo.InvariantCulture)) { Class = "wt-hist-cell num" },
                ],
            };
            row.Attributes["title"] = networkTitle;
            ProcessKey key = process.Key;
            string processName = process.Name;
            row.OnClick = e =>
            {
                e.StopPropagation();
                model.OpenHistoricalProcess(key, processName);
            };
            row.OnDoubleClick = e =>
            {
                e.StopPropagation();
                model.OpenHistoricalProcess(key, processName);
            };
            row.OnPointerDown = e =>
            {
                if (e.Button == PointerButtons.Right)
                {
                    e.PreventDefault();
                    e.StopPropagation();
                    bool watched = model.Runtime.History?.WatchedProcesses.Any(w => w.Key == key) ?? false;
                    model.OpenContextMenu(new ContextMenuModel(
                    [
                        new ContextMenuItem("查看进程详情", Invoke: () => model.OpenHistoricalProcess(key, processName)),
                        new ContextMenuItem("复制进程名", Invoke: () => _ = model.CopyTextAndToastAsync(processName, "已复制进程名")),
                        new ContextMenuItem(watched ? "取消观察该进程" : "观察该进程", Invoke: () => _ = model.ToggleWatchProcessAsync(key, processName)),
                        new ContextMenuItem("导出所选时段 .wtrace", Invoke: () => _ = ExportCurrentRangeAsync(model)),
                        new ContextMenuItem("删除该进程历史", Destructive: true, Invoke: () => model.RequestDeleteProcessHistory(key, processName)),
                    ], e.Position.X, e.Position.Y, processName));
                }
            };
            table.Children.Add(row);
        }

        if (shown == 0)
        {
            table.Children.Add(new Div { Class = "wt-hist-table-empty", Children = [new Text("所选时段没有匹配的进程样本")] });
        }

        topCard.Children.Add(table);
        topCard.Children.Add(new Text("逐进程网络来自 ETW 按 PID 归属；标准权限下无法归属时显示 —。历史通常每 5 秒记录一次，超过 7 天的保留数据可按分钟聚合，查询精度会标注。") { Class = "wt-hist-foot" });
        layout.Children.Add(topCard);
        layout.Children.Add(BuildHistoryWarnings(model));
        return layout;
    }

    private Node BuildHistoryWarnings(AppModel model)
    {
        IReadOnlyList<WarningHistoryEntry> history = model.WarningHistory.Value;
        _warnTipRefs.Clear();
        _activeWarnTip = -1;
        var card = new Div { Class = "wt-hist-diag-stack", Ref = _warnCardRef };
        var head = new Div { Class = "wt-hist-card-head" };
        head.Children.Add(new Text("历史警告") { Class = "wt-hist-card-title" });
        var actions = new Div { Class = "wt-hist-card-actions" };
        actions.Children.Add(new Text(history.Count.ToString(CultureInfo.InvariantCulture) + " 条") { Class = "wt-hist-muted" });
        actions.Children.Add(UiKit.Button("全部", model.OpenWarningCenter, "small ghost", tooltip: "打开提醒中心查看全部历史警告"));
        head.Children.Add(actions);
        card.Children.Add(head);
        if (history.Count == 0)
        {
            card.Children.Add(new Text("暂无历史警告。诊断提醒与警告提示会保留在这里，横幅消失后仍可回看。") { Class = "wt-hist-empty-line" });
            return card;
        }

        var list = new Div { Class = "wt-hist-warn-list", OnPointerLeave = _ => HideWarningTip() };
        for (int i = 0; i < history.Count; i++)
        {
            WarningHistoryEntry entry = history[i];
            Node rowNode = DiagnosisUi.BuildWarningHistoryRow(model, entry, includeTitleAttribute: false);
            if (rowNode is Div row)
            {
                int index = i;
                row.OnPointerEnter = e => ShowWarningTip(index, e);
                row.OnPointerLeave = _ => HideWarningTip(index);
            }

            list.Children.Add(rowNode);
            var tipRef = new Ref<Element>();
            _warnTipRefs.Add(tipRef);
            card.Children.Add(new Div
            {
                Class = "wt-warn-history-tip",
                Ref = tipRef,
                Style = "display:none;",
                Children =
                [
                    new Text(entry.Title) { Class = "wt-warn-history-tip-title" },
                    new Text(entry.Summary) { Class = "wt-warn-history-tip-summary" },
                    new Div { Class = "wt-warn-history-tip-arrow" },
                ],
            });
        }

        card.Children.Add(list);
        return card;
    }

    private void ShowWarningTip(int index, PointerEvent e)
    {
        if (index < 0 || index >= _warnTipRefs.Count || _warnCardRef.Current is not { } card)
        {
            return;
        }

        HideWarningTip();
        Element? tip = _warnTipRefs[index].Current;
        if (tip is null)
        {
            return;
        }

        Rect cardRect = card.GetBoundingClientRect();
        Rect rowRect = e.CurrentTarget?.GetBoundingClientRect() ?? default;
        _warnTipRowTop = rowRect.Height > 0 ? rowRect.Top - cardRect.Top : 8;
        _warnTipRowBottom = rowRect.Height > 0 ? rowRect.Bottom - cardRect.Top : 48;
        _warnTipRowScreenRect = rowRect;
        _activeWarnTip = index;
        tip.SetStyleOverride("top", Math.Max(8, _warnTipRowTop).ToString("0.#", CultureInfo.InvariantCulture) + "px");
        tip.SetStyleOverride("display", "block");
        Root?.RequestAfterLayout(AdjustWarningTipPosition);
    }

    private void HideWarningTip(int index)
    {
        if (_activeWarnTip == index)
        {
            HideWarningTip();
        }
    }

    private bool ContainsWarningRow(Point point)
    {
        if (_warnTipRowScreenRect.Width <= 0 || _warnTipRowScreenRect.Height <= 0)
        {
            return false;
        }

        const double pad = 6d;
        return point.X >= _warnTipRowScreenRect.Left - pad
            && point.X <= _warnTipRowScreenRect.Right + pad
            && point.Y >= _warnTipRowScreenRect.Top - pad
            && point.Y <= _warnTipRowScreenRect.Bottom + pad;
    }

    private void HideWarningTip()
    {
        if (_activeWarnTip >= 0 && _activeWarnTip < _warnTipRefs.Count)
        {
            _warnTipRefs[_activeWarnTip].Current?.SetStyleOverride("display", "none");
        }

        _activeWarnTip = -1;
        _warnTipRowScreenRect = default;
    }

    private void AdjustWarningTipPosition()
    {
        if (_activeWarnTip < 0 || _activeWarnTip >= _warnTipRefs.Count
            || _warnCardRef.Current is not { } card || _warnTipRefs[_activeWarnTip].Current is not { } tip)
        {
            return;
        }

        double cardHeight = card.GetBoundingClientRect().Height;
        double tipHeight = tip.GetBoundingClientRect().Height;
        if (cardHeight <= 0 || tipHeight <= 0)
        {
            return;
        }

        double maxTop = Math.Max(8, cardHeight - tipHeight - 8);
        double rowCenter = (_warnTipRowTop + _warnTipRowBottom) * 0.5;
        double top = Math.Clamp(rowCenter - 18, 8, maxTop);
        tip.SetStyleOverride("top", top.ToString("0.#", CultureInfo.InvariantCulture) + "px");
    }

    private static Node BuildReplayCard(AppModel model, long replayAt, HistoryFramePoint? frame, IReadOnlyList<HistoryProcessAggregate> processes)
    {
        var card = new Div { Class = "wt-card wt-hist-replay-card" };
        var head = new Div { Class = "wt-hist-card-head" };
        head.Children.Add(new Text("回放 · " + AppModel.FormatHistoryTime(replayAt)) { Class = "wt-hist-card-title" });
        head.Children.Add(UiKit.Button("关闭回放", model.CloseHistoryReplay, "small ghost"));
        card.Children.Add(head);
        if (frame is null)
        {
            card.Children.Add(new Text("该时刻没有可用的历史帧。") { Class = "wt-hist-muted" });
        }
        else
        {
            card.Children.Add(new Text(
                Loc.T(string.Create(
                    CultureInfo.InvariantCulture,
                    $"CPU {MetricFormatter.FormatPercent(frame.CpuPercent)} · 内存 {MetricFormatter.FormatPercent(frame.MemoryUsedPercent)} · 磁盘 {MetricFormatter.FormatPercent(frame.DiskActivityPercent)} · 网络 {MetricFormatter.FormatBytesPerSecond(frame.NetworkTotalBytesPerSecond)} · GPU {MetricFormatter.FormatPercent(frame.GpuPercent)}"))
                + (frame.ResolutionMinutes > 0 ? Loc.T(" · 分钟聚合精度") : Loc.T(" · 原始 5 秒帧")))
            {
                Class = "wt-hist-replay-metrics",
            });
        }

        var list = new Div { Class = "wt-hist-replay-list" };
        for (int i = 0; i < processes.Count && i < 5; i++)
        {
            HistoryProcessAggregate process = processes[i];
            var chip = new Div
            {
                Class = "wt-hist-replay-chip",
                Role = Role.Button,
                TabIndex = 0,
                Children =
                [
                    new Span(process.Name),
                    new Span("CPU " + MetricFormatter.FormatPercent(process.AverageCpuPercent)) { Class = "wt-hist-muted" },
                ],
            };
            ProcessKey key = process.Key;
            string name = process.Name;
            chip.OnClick = e =>
            {
                e.StopPropagation();
                model.OpenHistoricalProcess(key, name);
            };
            list.Children.Add(chip);
        }

        if (processes.Count > 0)
        {
            card.Children.Add(new Text("该时刻附近最忙进程") { Class = "wt-hist-muted" });
            card.Children.Add(list);
        }

        return card;
    }

    private static Node Notice(string title, string message) => new Div
    {
        Class = "wt-notice-box wt-hist-notice",
        Children =
        [
            new Text(title) { Class = "wt-hist-notice-title" },
            new Text(message) { Class = "wt-hist-notice-text" },
        ],
    };

    internal static (HistoryMetricKind Kind, string Label, string Short, string Color) MetricFor(HistoryMetricKind kind)
    {
        for (int i = 0; i < s_metrics.Length; i++)
        {
            if (s_metrics[i].Kind == kind)
            {
                return s_metrics[i];
            }
        }

        return s_metrics[0];
    }

    internal static int MetricIndexOf(HistoryMetricKind kind)
    {
        for (int i = 0; i < s_metrics.Length; i++)
        {
            if (s_metrics[i].Kind == kind)
            {
                return i;
            }
        }

        return 0;
    }

    internal static void FillSeries(IReadOnlyList<HistoryFramePoint> frames, HistoryMetricKind kind, double?[] target)
    {
        int count = Math.Min(frames.Count, target.Length);
        for (int i = 0; i < count; i++)
        {
            HistoryFramePoint frame = frames[i];
            target[i] = kind switch
            {
                HistoryMetricKind.Cpu => frame.CpuPercent,
                HistoryMetricKind.Memory => frame.MemoryUsedPercent,
                HistoryMetricKind.Disk => frame.DiskActivityPercent,
                HistoryMetricKind.Network => frame.NetworkTotalBytesPerSecond,
                HistoryMetricKind.Gpu => frame.GpuPercent,
                _ => null,
            };
        }
    }

    internal static (double? Avg, double? Peak, double? Min) ComputeStats(IReadOnlyList<double?> values, HistoryMetricKind kind)
    {
        double sum = 0;
        int count = 0;
        double? peak = null;
        double? min = null;
        for (int i = 0; i < values.Count; i++)
        {
            if (values[i] is not { } value)
            {
                continue;
            }

            sum += value;
            count++;
            peak = peak is null ? value : Math.Max(peak.Value, value);
            min = min is null ? value : Math.Min(min.Value, value);
        }

        return (count > 0 ? sum / count : null, peak, min);
    }

    internal static string FormatMetric(HistoryMetricKind kind, double? value) =>
        kind == HistoryMetricKind.Network ? MetricFormatter.FormatBytesPerSecond(value) : MetricFormatter.FormatPercent(value);

    internal static string ModelHistoryTime(long unixMs) => AppModel.FormatHistoryTime(unixMs);

    private static string FormatAxisTime(long unixMs, HistoryRangePreset range)
    {
        DateTimeOffset local = DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime();
        return range == HistoryRangePreset.Day7
            ? local.ToString("MM-dd", CultureInfo.InvariantCulture)
            : local.ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    private static double ChartMax(HistoryMetricKind kind, IReadOnlyList<double?> values, IReadOnlyList<double?>? compare)
    {
        if (kind != HistoryMetricKind.Network)
        {
            return 100;
        }

        double max = 1;
        for (int i = 0; i < values.Count; i++)
        {
            if (values[i] is { } value && value > max)
            {
                max = value;
            }
        }

        if (compare is not null)
        {
            for (int i = 0; i < compare.Count; i++)
            {
                if (compare[i] is { } value && value > max)
                {
                    max = value;
                }
            }
        }

        return max * 1.15;
    }

    private static double?[] Downsample(double?[] values, int maxPoints)
    {
        if (values.Length <= maxPoints)
        {
            return values;
        }

        int step = (int)Math.Ceiling(values.Length / (double)maxPoints);
        var result = new double?[(values.Length + step - 1) / step];
        for (int i = 0; i < result.Length; i++)
        {
            int start = i * step;
            int end = Math.Min(values.Length, start + step);
            double sum = 0;
            int count = 0;
            for (int j = start; j < end; j++)
            {
                if (values[j] is { } value)
                {
                    sum += value;
                    count++;
                }
            }

            result[i] = count > 0 ? sum / count : null;
        }

        return result;
    }

    private static double?[] ResampleToCount(double?[] source, int targetCount)
    {
        if (source.Length == targetCount || source.Length == 0)
        {
            return source;
        }

        var result = new double?[targetCount];
        for (int i = 0; i < targetCount; i++)
        {
            int index = targetCount <= 1 ? 0 : (int)Math.Round(i * (source.Length - 1) / (double)(targetCount - 1));
            result[i] = source[Math.Clamp(index, 0, source.Length - 1)];
        }

        return result;
    }
}

/// <summary>
/// Single-pass page projection: builds metric series, KPI stats, KPI sparkline downsamples and
/// compare overlays once per history frame snapshot so KPI cards and the main chart share the
/// same computed values instead of each re-filling and re-aggregating the frames.
/// </summary>
internal sealed class HistoryPageProjection
{
    private const int KpiSparkPoints = 60;

    private HistoryPageProjection(
        IReadOnlyList<HistoryFramePoint> frames,
        IReadOnlyList<HistoryFramePoint> compareFrames,
        double?[][] series,
        (double? Avg, double? Peak, double? Min)[] stats,
        double?[][] kpiSparklines,
        double?[][]? compareSeries)
    {
        Frames = frames;
        CompareFrames = compareFrames;
        Series = series;
        Stats = stats;
        KpiSparklines = kpiSparklines;
        CompareSeries = compareSeries;
    }

    public IReadOnlyList<HistoryFramePoint> Frames { get; }

    public IReadOnlyList<HistoryFramePoint> CompareFrames { get; }

    public double?[][] Series { get; }

    public (double? Avg, double? Peak, double? Min)[] Stats { get; }

    public double?[][] KpiSparklines { get; }

    public double?[][]? CompareSeries { get; }

    public static HistoryPageProjection Build(IReadOnlyList<HistoryFramePoint> frames, IReadOnlyList<HistoryFramePoint> compareFrames)
    {
        int metricCount = 5;
        var series = new double?[metricCount][];
        var stats = new (double? Avg, double? Peak, double? Min)[metricCount];
        var sparklines = new double?[metricCount][];
        for (int m = 0; m < metricCount; m++)
        {
            var values = new double?[frames.Count];
            HistoryPage.FillSeries(frames, (HistoryMetricKind)m, values);
            series[m] = values;
            stats[m] = HistoryPage.ComputeStats(values, (HistoryMetricKind)m);
            sparklines[m] = Downsample(values, KpiSparkPoints);
        }

        double?[][]? compareSeries = null;
        if (compareFrames.Count > 0)
        {
            compareSeries = new double?[metricCount][];
            for (int m = 0; m < metricCount; m++)
            {
                var values = new double?[compareFrames.Count];
                HistoryPage.FillSeries(compareFrames, (HistoryMetricKind)m, values);
                double?[] resampled = ResampleToCount(values, Math.Max(2, frames.Count));
                compareSeries[m] = ResampleToCount(resampled, frames.Count);
            }
        }

        return new HistoryPageProjection(frames, compareFrames, series, stats, sparklines, compareSeries);
    }

    private static double?[] Downsample(double?[] values, int maxPoints)
    {
        if (values.Length <= maxPoints)
        {
            return values;
        }

        int step = (int)Math.Ceiling(values.Length / (double)maxPoints);
        var result = new double?[(values.Length + step - 1) / step];
        for (int i = 0; i < result.Length; i++)
        {
            int start = i * step;
            int end = Math.Min(values.Length, start + step);
            double sum = 0;
            int count = 0;
            for (int j = start; j < end; j++)
            {
                if (values[j] is { } value)
                {
                    sum += value;
                    count++;
                }
            }

            result[i] = count > 0 ? sum / count : null;
        }

        return result;
    }

    private static double?[] ResampleToCount(double?[] source, int targetCount)
    {
        if (source.Length == targetCount || source.Length == 0)
        {
            return source;
        }

        var result = new double?[targetCount];
        for (int i = 0; i < targetCount; i++)
        {
            int index = targetCount <= 1 ? 0 : (int)Math.Round(i * (source.Length - 1) / (double)(targetCount - 1));
            result[i] = source[Math.Clamp(index, 0, source.Length - 1)];
        }

        return result;
    }
}
