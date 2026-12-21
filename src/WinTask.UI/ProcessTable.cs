using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using AwAUI.Controls;
using AwAUI.Platform;
using AwAUI.UI;
using WinTask.Domain;
using WinTask.Engine;

namespace WinTask.UI;

/// <summary>
/// Virtualized process table: fixed row height, visible rows only, semantic rows/cells,
/// column widths driven by CSS variables, heat-mapped numeric cells and resize handles.
/// </summary>
public sealed class ProcessTable : Component
{
    private ProcessColumnKey? _resizeKey;
    private double _resizeStartX;
    private double _resizeStartWidth;
    private double _resizeOriginalWidth;
    private long _resizeRequestId;
    private ProcessColumnKey? _lastBoundaryKey;
    private long _lastBoundaryTime;
    private ProcessKey? _lastClickKey;
    private long _lastClickTime;

    public AppModel? Model { get; set; }

    public ProcessViewRow[] Rows { get; set; } = [];

    public IReadOnlyList<ProcessColumnKey> Columns { get; set; } = [];

    public Dictionary<ProcessColumnKey, double> Widths { get; set; } = [];

    public double TotalMemoryBytes { get; set; }

    public TableSummary Summary { get; set; } = TableSummary.Empty;

    public HashSet<ProcessKey> Selected { get; set; } = [];

    public int RowHeight { get; set; } = 32;

    public int IconRevision { get; set; }

    public Func<ProcessRow, double, double, ContextMenuModel>? RowMenu { get; set; }

    public Func<ProcessViewRow, double, double, ContextMenuModel>? GroupMenu { get; set; }

    public Func<ProcessColumnKey, double, double, ContextMenuModel>? ColumnMenu { get; set; }

    public ScrollController ScrollController { get; } = new();

    protected override string GlobalStyleSheet => ShellStyles.Css;

    protected override Node Build()
    {
        Loc.Use(Model?.Settings.Language.Preference ?? LanguagePreference.SimplifiedChinese);
        return Loc.Apply(BuildCore());
    }

    private Node BuildCore()
    {
        string tracks = BuildTracks(Columns, Widths, out double minWidth);
        string style = $"--wt-cols: {tracks}; --wt-minw: {minWidth.ToString("0", CultureInfo.InvariantCulture)}px; --wt-row-h: {RowHeight.ToString("0", CultureInfo.InvariantCulture)}px;";
        Node header = BuildHeader();
        Node body;
        if (Rows.Length == 0)
        {
            body = new Div
            {
                Class = "wt-pt-empty",
                Children =
                [
                    new Text("没有匹配的进程") { Class = "wt-empty-title" },
                    new Text("尝试清除搜索条件或切换视图") { Class = "wt-empty-sub" },
                ],
            };
        }
        else
        {
            body = new ItemsRepeater
            {
                ItemsSource = Rows,
                ItemHeight = RowHeight,
                Overscan = 1,
                ItemTemplate = BuildRow,
                ScrollController = ScrollController,
                Style = "height:100%;width:100%;",
            };
        }

        var table = new Div
        {
            Class = "wt-pt",
            Style = style,
            Role = Role.Grid,
            AriaLabel = "进程表",
            Children =
            [
                new Div
                {
                    Class = "wt-pt-hscroll",
                    OnScroll = OnHorizontalScroll,
                    OnPointerDownCapture = e =>
                    {
                        if (Model is not null && Model.Ui.Peek().ContextMenu is not null)
                        {
                            Model.CloseMenus();
                        }
                    },
                    Children =
                    [
                        new Div
                        {
                            Class = "wt-pt-inner",
                            Children =
                            [
                                header,
                                new Div
                                {
                                    Class = "wt-pt-body",
                                    Children = [body],
                                },
                            ],
                        },
                    ],
                },
            ],
        };
        table.Attributes["aria-rowcount"] = (Rows.Length + 1).ToString(CultureInfo.InvariantCulture);
        table.Attributes["aria-colcount"] = Columns.Count.ToString(CultureInfo.InvariantCulture);
        return table;
    }

    private static void OnHorizontalScroll(ScrollEvent e)
    {
        // The name column stays frozen by translating it with the horizontal scroll offset.
        // Updating CSS variables on the scroll container keeps the per-frame path to one style write
        // instead of sticky layout on every realized name cell; the opaque background is only needed
        // once the column actually overlaps scrolled cells.
        double x = Math.Max(0, e.Offset.X);
        Element? target = e.CurrentTarget;
        if (target is null)
        {
            return;
        }

        target.SetStyleOverride("--wt-pt-scrollx", x.ToString("0.##", CultureInfo.InvariantCulture) + "px");
        target.SetStyleOverride("--wt-pt-name-bg", x > 0.5 ? "var(--wt-bg)" : null);
    }

    protected override bool PropsEqual(Component other)
    {
        if (other is not ProcessTable table)
        {
            return false;
        }

        return ReferenceEquals(Model, table.Model)
            && ReferenceEquals(Rows, table.Rows)
            && ReferenceEquals(Columns, table.Columns)
            && ReferenceEquals(Widths, table.Widths)
            && ReferenceEquals(Selected, table.Selected)
            && Summary == table.Summary
            && RowHeight == table.RowHeight
            && IconRevision == table.IconRevision
            && TotalMemoryBytes.Equals(table.TotalMemoryBytes);
    }

    protected override void AdoptProps(Component other)
    {
        if (other is not ProcessTable table)
        {
            return;
        }

        Model = table.Model;
        Rows = table.Rows;
        Columns = table.Columns;
        Widths = table.Widths;
        TotalMemoryBytes = table.TotalMemoryBytes;
        Summary = table.Summary;
        Selected = table.Selected;
        RowHeight = table.RowHeight;
        IconRevision = table.IconRevision;
        RowMenu = table.RowMenu;
        GroupMenu = table.GroupMenu;
        ColumnMenu = table.ColumnMenu;
    }

    private Node BuildHeader()
    {
        var cells = new NodeList();
        for (int i = 0; i < Columns.Count; i++)
        {
            cells.Add(BuildHeaderCell(Columns[i]));
        }

        return new Div
        {
            Class = "wt-pt-row wt-pt-head",
            Role = Role.Row,
            Children = cells,
        };
    }

    private Node BuildHeaderCell(ProcessColumnKey key)
    {
        var children = new NodeList
        {
            new Text(ProcessColumnLayout.ShortTitle(key)) { Class = "wt-head-title" },
        };

        string? summary = SummaryText(key);
        if (!string.IsNullOrEmpty(summary))
        {
            children.Add(new Span(summary) { Class = "wt-head-summary" });
        }

        ProcessSort sort = Model?.Ui.Peek().Sort ?? ProcessSort.Default;
        if (sort.Key == key)
        {
            children.Add(UiKit.Icon(sort.Descending ? WtIcons.ArrowDown : WtIcons.ArrowUp, 12, "wt-sort-arrow"));
        }

        bool rightAligned = key is not (ProcessColumnKey.Name or ProcessColumnKey.Status);
        string cls = "wt-pt-head-cell" + (rightAligned ? " num" : string.Empty)
            + (key == ProcessColumnKey.Name ? " name" : string.Empty)
            + (key == ProcessColumnKey.Power ? " power-col" : string.Empty);

        double width = Widths.TryGetValue(key, out double overrideWidth)
            ? overrideWidth
            : ProcessColumnLayout.DefaultWidth(key);

        var resizer = new Div
        {
            Class = "wt-col-resizer",
            TabIndex = 0,
            Role = Role.Separator,
            AriaLabel = string.Create(CultureInfo.InvariantCulture, $"调整{ProcessColumnLayout.ShortTitle(key)}列宽，当前 {width:0} 像素"),
            OnPointerDown = e => OnResizePointerDown(key, e),
            OnPointerMove = e => OnResizePointerMove(key, e),
            OnPointerUp = e => OnResizePointerUp(key, e),
            OnPointerCancel = _ => OnResizePointerCancel(key),
            OnKeyDown = e => OnResizeKeyDown(key, e),
        };
        resizer.Attributes["aria-valuenow"] = width.ToString("0", CultureInfo.InvariantCulture);
        resizer.Attributes["aria-valuemin"] = ProcessColumnLayout.MinWidth(key).ToString("0", CultureInfo.InvariantCulture);
        resizer.Attributes["aria-valuemax"] = ProcessColumnLayout.MaxWidth(key).ToString("0", CultureInfo.InvariantCulture);

        var headerCell = new Div
        {
            Class = cls,
            Role = Role.None,
            OnClick = _ => Model?.ToggleSort(key),
            OnPointerDown = e =>
            {
                if (e.Button == PointerButtons.Right)
                {
                    e.PreventDefault();
                    e.StopPropagation();
                    ContextMenuModel? menu = ColumnMenu?.Invoke(key, e.Position.X, e.Position.Y);
                    if (menu is not null)
                    {
                        Model?.OpenContextMenu(menu);
                    }
                }
            },
            Children =
            [
                new Div { Class = "wt-head-content", Children = children },
                resizer,
            ],
        };
        headerCell.Attributes["role"] = "columnheader";
        if (sort.Key == key)
        {
            headerCell.Attributes["aria-sort"] = sort.Descending ? "descending" : "ascending";
        }

        return headerCell;
    }

    private string? SummaryText(ProcessColumnKey key) => key switch
    {
        ProcessColumnKey.Cpu => MetricFormatter.FormatPercentHeader(Summary.CpuPercent),
        ProcessColumnKey.Memory => MetricFormatter.FormatPercentHeader(Summary.MemoryPercent),
        ProcessColumnKey.Disk => MetricFormatter.FormatPercentHeader(Summary.DiskPercent),
        ProcessColumnKey.Network => MetricFormatter.FormatPercentHeader(Summary.NetworkPercent),
        ProcessColumnKey.Gpu => MetricFormatter.FormatPercentHeader(Summary.GpuPercent),
        _ => null,
    };

    private static string BuildTracks(IReadOnlyList<ProcessColumnKey> columns, Dictionary<ProcessColumnKey, double> widths, out double minWidth)
    {
        var builder = new StringBuilder();
        double total = 0;
        for (int i = 0; i < columns.Count; i++)
        {
            ProcessColumnKey key = columns[i];
            if (i > 0)
            {
                builder.Append(' ');
            }

            if (widths.TryGetValue(key, out double custom))
            {
                double clamped = ProcessColumnLayout.ClampWidth(key, custom);
                builder.Append(clamped.ToString("0", CultureInfo.InvariantCulture)).Append("px");
                total += clamped;
            }
            else if (key == ProcessColumnKey.Name)
            {
                builder.Append("minmax(").Append(ProcessColumnLayout.MinNameWidth.ToString("0", CultureInfo.InvariantCulture)).Append("px, 1fr)");
                total += ProcessColumnLayout.MinNameWidth;
            }
            else
            {
                double width = ProcessColumnLayout.DefaultWidth(key);
                builder.Append(width.ToString("0", CultureInfo.InvariantCulture)).Append("px");
                total += width;
            }
        }

        minWidth = total;
        return builder.ToString();
    }

    private Node BuildRow(object? item)
    {
        if (item is not ProcessViewRow viewRow)
        {
            return new Div { Class = "wt-pt-row wt-pt-data" };
        }

        ProcessRow row = viewRow.Row;
        bool selected = !viewRow.IsGroup && Selected.Contains(row.Key);
        int depthClass = Math.Min(viewRow.Depth, 6);
        string cls = "wt-pt-row wt-pt-data"
            + (viewRow.IsGroup ? " wt-pt-group" : string.Empty)
            + (selected ? " selected" : string.Empty)
            + " wt-d" + depthClass.ToString(CultureInfo.InvariantCulture);

        var cells = new NodeList();
        for (int i = 0; i < Columns.Count; i++)
        {
            cells.Add(BuildCell(viewRow, Columns[i]));
        }

        ProcessKey hoverKey = viewRow.IsGroup
            ? new ProcessKey(0, StringComparer.Ordinal.GetHashCode(viewRow.GroupKey))
            : viewRow.Key;
        var node = new Div
        {
            Class = cls,
            Role = Role.Row,
            AriaLabel = BuildRowAccessibleLabel(viewRow),
            OnClick = e => OnRowClick(viewRow, e),
            OnPointerEnter = _ => Model?.RowHoverEnter(hoverKey),
            OnPointerLeave = _ => Model?.RowHoverLeave(hoverKey),
            OnPointerDown = e =>
            {
                if (e.Button == PointerButtons.Right)
                {
                    e.PreventDefault();
                    e.StopPropagation();
                    OpenContextFor(viewRow, e.Position.X, e.Position.Y);
                }
                else if (Model is not null && Model.Ui.Peek().ContextMenu is not null)
                {
                    Model.CloseMenus();
                }
            },
            Children = cells,
        };
        if (selected)
        {
            node.Attributes["aria-selected"] = "true";
        }

        return Loc.Apply(node);
    }

    private static string BuildRowAccessibleLabel(ProcessViewRow viewRow)
    {
        ProcessRow row = viewRow.Row;
        if (viewRow.IsGroup)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{row.Name} 分组，{viewRow.ChildCount} 个进程，CPU {MetricFormatter.FormatPercent(row.CpuPercent)}，内存 {MetricFormatter.FormatProcessMemory(row.MemoryBytes)}");
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{row.Name}，PID {row.Pid}，{row.Status}，CPU {MetricFormatter.FormatPercent(row.CpuPercent)}，内存 {MetricFormatter.FormatProcessMemory(row.MemoryBytes)}");
    }

    private Node BuildCell(ProcessViewRow viewRow, ProcessColumnKey key)
    {
        ProcessRow row = viewRow.Row;
        switch (key)
        {
            case ProcessColumnKey.Name:
                return BuildNameCell(viewRow);
            case ProcessColumnKey.Status:
                return BuildStatusCell(viewRow);
            case ProcessColumnKey.Cpu:
                return NumericCell(MetricFormatter.FormatPercent(row.CpuPercent), HeatMap.Classify(ProcessColumnKey.Cpu, row.CpuPercent), row.CpuPercent, "标准 CPU 利用率：Δ进程 CPU 时间 ÷ (ΔWall × 逻辑处理器数) × 100");
            case ProcessColumnKey.CpuUtility:
                return NumericCell(MetricFormatter.FormatPercent(row.CpuUtilityPercent), HeatMap.Classify(ProcessColumnKey.CpuUtility, row.CpuUtilityPercent), row.CpuUtilityPercent, "CPU Utility（旧 TM 对照，近似估算）");
            case ProcessColumnKey.Memory:
                return NumericCell(
                    MetricFormatter.FormatProcessMemory(row.MemoryBytes),
                    HeatMap.Classify(ProcessColumnKey.Memory, row.MemoryBytes, TotalMemoryBytes),
                    row.MemoryBytes,
                    "Private Working Set（私有工作集）");
            case ProcessColumnKey.Disk:
                return NumericCell(MetricFormatter.FormatBytesPerSecond(row.DiskBytesPerSecond), HeatMap.Classify(ProcessColumnKey.Disk, row.DiskBytesPerSecond), row.DiskBytesPerSecond, "进程磁盘读写合计速率");
            case ProcessColumnKey.Network:
                return NumericCell(MetricFormatter.FormatNetworkRate(row.NetworkMbps), HeatMap.Classify(ProcessColumnKey.Network, row.NetworkMbps), row.NetworkMbps, row.NetworkMbps is null ? "网络：需要管理员权限运行 ETW，当前不可用" : "ETW 每进程网络收发速率合计");
            case ProcessColumnKey.Gpu:
                return NumericCell(MetricFormatter.FormatPercent(row.GpuPercent), HeatMap.Classify(ProcessColumnKey.Gpu, row.GpuPercent), row.GpuPercent, row.GpuEngine is null ? "GPU 利用率" : "GPU 最忙引擎：" + row.GpuEngine);
            case ProcessColumnKey.Power:
                return PowerCell(row.Power, MetricFormatter.FormatPowerLevel(row.Power));
            default:
                return new Div { Class = "wt-pt-cell", Role = Role.Cell };
        }
    }

    private static Node BuildStatusCell(ProcessViewRow viewRow)
    {
        string status = viewRow.IsGroup ? "运行中" : viewRow.Row.Status;
        string display = status is "效率模式" or "已挂起" or "无响应" ? status : "运行中";
        string cls = status switch
        {
            "效率模式" => "wt-st eff",
            "已挂起" => "wt-st susp",
            "无响应" => "wt-st hang",
            _ => "wt-st run",
        };
        return new Span(display) { Class = cls, Role = Role.Cell };
    }

    private static Node PowerCell(ProcessPowerLevel? power, string label)
    {
        string cls = power switch
        {
            ProcessPowerLevel.VeryLow => "p0",
            ProcessPowerLevel.Low => "p1",
            ProcessPowerLevel.Medium => "p2",
            ProcessPowerLevel.High => "p3",
            ProcessPowerLevel.VeryHigh => "p4",
            _ => "pna",
        };
        return new Span(string.IsNullOrEmpty(label) ? MetricFormatter.NotAvailable : label)
        {
            Class = "wt-power " + cls,
            Role = Role.Cell,
        };
    }

    private Node BuildNameCell(ProcessViewRow viewRow)
    {
        ProcessRow row = viewRow.Row;
        var children = new NodeList();
        if (viewRow.ChildCount > 0)
        {
            children.Add(new Div
            {
                Class = "wt-chevron" + (viewRow.IsExpanded ? " open" : string.Empty),
                AriaLabel = viewRow.IsExpanded ? "折叠" : "展开",
                OnClick = e =>
                {
                    e.StopPropagation();
                    if (Model is null)
                    {
                        return;
                    }

                    if (viewRow.IsGroup)
                    {
                        Model.ToggleGroupCollapsed(viewRow.GroupKey);
                    }
                    else
                    {
                        Model.ToggleProcessCollapsed(viewRow.Key);
                    }
                },
                Children = [UiKit.Icon(WtIcons.ChevronRight, 13)],
            });
        }
        else
        {
            children.Add(new Div { Class = "wt-chevron-space" });
        }

        ImageSource? icon = Model?.Icons.GetOrRequest(viewRow.IconKey, row.Name, row.Path);
        children.Add(UiKit.ProcessIcon(icon, row.Name, viewRow.GroupKey, group: viewRow.IsGroup));
        children.Add(new Text(row.Name) { Class = viewRow.IsGroup ? "wt-proc-name group" : "wt-proc-name" });
        if (viewRow.IsGroup)
        {
            children.Add(new Span(string.Create(CultureInfo.InvariantCulture, $"({viewRow.ChildCount})")) { Class = "wt-group-count" });
        }

        var cell = new Div
        {
            Class = "wt-pt-cell name",
            Role = Role.Cell,
            Children = children,
        };

        if (!viewRow.IsGroup)
        {
            var more = new Span("⋯")
            {
                Class = "wt-row-more",
                AriaLabel = "更多操作",
            };
            more.OnClick = e =>
            {
                e.StopPropagation();
                OpenContextFor(viewRow, e.Position.X, e.Position.Y);
            };
            cell.Children.Add(more);
        }

        return cell;
    }

    private static Node NumericCell(string text, HeatLevel level, double? value, string tooltip)
    {
        _ = tooltip;
        bool none = value is null || value.Value <= 0;
        string cls = none
            ? (value is null ? "wt-heat wt-pt-num na" : "wt-heat wt-pt-num zero")
            : "wt-heat wt-pt-num " + HeatClass(level);
        return new Span(text) { Class = cls, Role = Role.Cell };
    }

    private static string HeatClass(HeatLevel level) => level switch
    {
        HeatLevel.Low => "heat-low",
        HeatLevel.Medium => "heat-mid",
        HeatLevel.High => "heat-high",
        HeatLevel.Critical => "heat-critical",
        _ => "heat-none",
    };

    private static string StatusClass(string status) => status switch
    {
        "已挂起" => "suspended",
        "效率模式" => "efficiency",
        "无响应" => "hung",
        _ => "running",
    };

    private static string PowerClass(ProcessPowerLevel? level) => level switch
    {
        ProcessPowerLevel.VeryLow => "p0",
        ProcessPowerLevel.Low => "p1",
        ProcessPowerLevel.Medium => "p2",
        ProcessPowerLevel.High => "p3",
        ProcessPowerLevel.VeryHigh => "p4",
        _ => "pna",
    };

    private static string FirstGlyph(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return "?";
        }

        char c = char.ToUpperInvariant(name[0]);
        return char.IsLetterOrDigit(c) ? c.ToString() : "?";
    }

    private void OnRowClick(ProcessViewRow viewRow, PointerEvent e)
    {
        if (Model is null)
        {
            return;
        }

        if (viewRow.IsGroup)
        {
            Model.HandleRowClick(Rows, viewRow, (e.Modifiers & KeyModifiers.Control) != 0, shift: false);
            return;
        }

        long now = Environment.TickCount64;
        if (_lastClickKey == viewRow.Key && now - _lastClickTime <= 500)
        {
            _lastClickKey = null;
            Model.OpenDetail(viewRow.Row);
            return;
        }

        _lastClickKey = viewRow.Key;
        _lastClickTime = now;
        Model.HandleRowClick(Rows, viewRow, (e.Modifiers & KeyModifiers.Control) != 0, (e.Modifiers & KeyModifiers.Shift) != 0);
    }

    private void OpenContextFor(ProcessViewRow viewRow, double x, double y)
    {
        if (Model is null)
        {
            return;
        }

        ContextMenuModel? menu = viewRow.IsGroup ? GroupMenu?.Invoke(viewRow, x, y) : RowMenu?.Invoke(viewRow.Row, x, y);
        if (menu is not null)
        {
            Model.OpenContextMenu(menu);
        }
    }

    private void OnResizePointerDown(ProcessColumnKey key, PointerEvent e)
    {
        if (e.Button != PointerButtons.Left || Model is null)
        {
            return;
        }

        e.PreventDefault();
        e.StopPropagation();

        long now = Environment.TickCount64;
        if (_lastBoundaryKey == key && now - _lastBoundaryTime <= 400)
        {
            _lastBoundaryKey = null;
            Model.ResetColumnWidth(key);
            return;
        }

        _lastBoundaryKey = key;
        _lastBoundaryTime = now;

        double currentWidth = Widths.TryGetValue(key, out double custom)
            ? custom
            : ProcessColumnLayout.DefaultWidth(key);
        _resizeKey = key;
        _resizeStartX = e.Position.X;
        _resizeStartWidth = currentWidth;
        _resizeOriginalWidth = currentWidth;
        _resizeRequestId = e.PointerId;
        e.Target?.SetPointerCapture(e.PointerId);
    }

    private void OnResizePointerMove(ProcessColumnKey key, PointerEvent e)
    {
        if (Model is null || _resizeKey != key || _resizeRequestId != e.PointerId)
        {
            return;
        }

        double delta = e.Position.X - _resizeStartX;
        double next = ProcessColumnLayout.ClampWidth(key, _resizeStartWidth + delta);
        if (Math.Abs(next - _resizeStartWidth) < 0.5)
        {
            return;
        }

        Model.SetColumnWidth(key, next, persist: false);
    }

    private void OnResizePointerUp(ProcessColumnKey key, PointerEvent e)
    {
        if (_resizeKey != key)
        {
            return;
        }

        e.Target?.ReleasePointerCapture(e.PointerId);
        _resizeKey = null;
        _resizeRequestId = 0;
        Model?.CommitColumnWidths();
    }

    private void OnResizePointerCancel(ProcessColumnKey key)
    {
        if (_resizeKey != key)
        {
            return;
        }

        _resizeKey = null;
        _resizeRequestId = 0;
        Model?.SetColumnWidth(key, _resizeOriginalWidth, persist: false);
        Model?.CommitColumnWidths();
    }

    private void OnResizeKeyDown(ProcessColumnKey key, KeyEvent e)
    {
        if (Model is null)
        {
            return;
        }

        double current = Widths.TryGetValue(key, out double custom) ? custom : ProcessColumnLayout.DefaultWidth(key);
        switch (e.Key)
        {
            case "ArrowLeft":
                Model.SetColumnWidth(key, current - ProcessColumnLayout.KeyboardResizeStep((e.Modifiers & KeyModifiers.Shift) != 0));
                e.PreventDefault();
                break;
            case "ArrowRight":
                Model.SetColumnWidth(key, current + ProcessColumnLayout.KeyboardResizeStep((e.Modifiers & KeyModifiers.Shift) != 0));
                e.PreventDefault();
                break;
            case "Home":
            case "Enter":
                Model.ResetColumnWidth(key);
                e.PreventDefault();
                break;
        }
    }
}
