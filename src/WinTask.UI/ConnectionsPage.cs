using System;
using System.Collections.Generic;
using System.Globalization;
using AwAUI.Platform;
using AwAUI.UI;
using WinTask.Domain;
using WinTask.Engine;

namespace WinTask.UI;

/// <summary>Connections page: TCP/UDP endpoints, filters, grouping, disconnect and details.</summary>
public sealed class ConnectionsPage : Component
{
    public AppModel? Model { get; set; }

    public Ref<Element>? SearchRef { get; set; }

    private static readonly TableColumnSpec[] s_columns =
    [
        new("process", "进程", 220, 128, 420, Elastic: true),
        new("pid", "PID", 70, 48, 120),
        new("protocol", "协议", 82, 52, 110),
        new("local", "本地地址", 180, 92, 340),
        new("localPort", "本地端口", 90, 56, 120),
        new("remote", "远端地址", 180, 92, 340),
        new("remotePort", "远端端口", 90, 56, 120),
        new("state", "状态", 120, 68, 180),
    ];

    private static readonly Dictionary<string, double> s_emptyWidths = [];
    private readonly ManagementVirtualizer _virtual = new();
    private ScrollController _scrollController;
    private double _savedScrollX;
    private double _savedScrollY;
    private bool _restoreScroll;
    private int _virtualRowCount;
    private int _renderedFirst = -1;
    private int _renderedLast = -1;
    private ManagementColumnResize? _columnResize;
    private int _lastScrollRevision = -1;
    private readonly RowTipController _rowTips = new();

    public ConnectionsPage() => _scrollController = CreateScrollController();

    private ScrollController CreateScrollController()
    {
        var controller = new ScrollController();
        controller.Scrolled += OnVirtualScrolled;
        return controller;
    }

    private void OnVirtualScrolled(ScrollEvent e)
    {
        _rowTips.Hide();
        _virtual.OnScrolled(e);
        UpdateVirtualWindow();
    }

    private void UpdateVirtualWindow()
    {
        (int first, int last) = _virtual.Compute(_virtualRowCount, _scrollController.ViewportSize.Height);
        if (first == _renderedFirst && last == _renderedLast)
        {
            return;
        }

        _renderedFirst = first;
        _renderedLast = last;
        Invalidate();
    }

    private ManagementColumnResize EnsureColumns() => _columnResize ??= new ManagementColumnResize(
        s_columns,
        () => Model?.Settings.Tables.Connections ?? s_emptyWidths,
        widths => Model?.UpdateSettings(s => s.Tables.Connections = new Dictionary<string, double>(widths)));

    protected override void OnUnmount()
    {
        _columnResize?.CancelActiveDrag();
        _rowTips.Hide();
        ReleaseScrollController();
        base.OnUnmount();
    }

    private void ReleaseScrollController()
    {
        _savedScrollX = _scrollController.OffsetX;
        _savedScrollY = _scrollController.OffsetY;
        _restoreScroll = _savedScrollX > 0.5 || _savedScrollY > 0.5;
        // AwAUI's ScrollController keeps a reference to its last scroll Element after the
        // element is unmounted. Drop our reference so the old page element tree can be collected.
        _scrollController.Scrolled -= OnVirtualScrolled;
        _scrollController = CreateScrollController();
        _virtual.SetOffset(0);
        _renderedFirst = -1;
        _renderedLast = -1;
    }

    private void ScheduleScrollRestore()
    {
        if (!_restoreScroll)
        {
            return;
        }

        _restoreScroll = false;
        _virtual.SetOffset(_savedScrollY);
        double x = _savedScrollX;
        double y = _savedScrollY;
        Root?.RequestAfterLayout(() => _scrollController.JumpTo(x, y));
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
        IReadOnlyList<ConnectionInfo> all = model.Connections.Value;
        bool loading = model.ConnectionsLoading.Value;
        string? error = model.ConnectionsError.Value;
        List<ConnectionInfo> rows = SortedRows(all, ui);

        ScheduleScrollRestore();
        var toolbar = BuildToolbar(model, ui, all);
        var rowRefs = new Dictionary<string, Ref<Element>>(StringComparer.Ordinal);
        ManagementColumnResize columns = EnsureColumns();
        string? scrollKey = !string.IsNullOrEmpty(ui.ManagementScrollKey) && ui.ManagementScrollRevision != _lastScrollRevision
            ? ui.ManagementScrollKey
            : null;
        var hoverTips = new List<Node>();
        var table = BuildTable(model, ui, rows, loading, error, rowRefs, columns, scrollKey, hoverTips);
        Root?.RequestAfterLayout(columns.ApplyToRoot);
        Root?.RequestAfterLayout(UpdateVirtualWindow);
        RequestScroll(ui, rowRefs);
        var page = new Div
        {
            Class = "wt-page wt-page-connections",
            AriaLabel = "连接",
            Ref = _rowTips.PageRootRef,
            OnPointerLeave = _ => _rowTips.Hide(),
            Children = [toolbar, new Div { Class = "wt-card", Children = [table] }],
        };
        foreach (Node tip in hoverTips)
        {
            page.Children.Add(tip);
        }

        return page;
    }

    internal static bool IsSystemConnection(ConnectionInfo item) =>
        item.Pid is 0 or 4
        || item.ProcessName is "System" or "System Idle Process" or "Registry" or "Memory Compression" or "Secure System" or "System Interrupts" or "未知";

    internal static List<ConnectionInfo> SortedRows(IReadOnlyList<ConnectionInfo> all, UiState ui)
    {
        List<ConnectionInfo> rows = ConnectionViewLogic.Filter(all, ui.ConnectionSearch, ui.ConnectionFilter);
        if (ui.ConnectionHideSystem)
        {
            rows.RemoveAll(IsSystemConnection);
        }

        ConnectionViewLogic.Sort(rows, ui.ConnectionSortKey, ui.ConnectionSortDescending);
        return rows;
    }

    /// <summary>Rows currently visible on the page, respecting filters, hidden system entries and collapsed groups.</summary>
    internal static List<ConnectionInfo> VisibleRows(IReadOnlyList<ConnectionInfo> all, UiState ui)
    {
        List<ConnectionInfo> rows = SortedRows(all, ui);
        if (!ui.ConnectionGrouped || ui.CollapsedConnectionGroups.Count == 0)
        {
            return rows;
        }

        var visible = new List<ConnectionInfo>(rows.Count);
        List<ConnectionGroup> groups = ConnectionViewLogic.GroupByApp(rows, preserveOrder: true);
        for (int i = 0; i < groups.Count; i++)
        {
            if (!ui.CollapsedConnectionGroups.Contains(groups[i].Key))
            {
                visible.AddRange(groups[i].Items);
            }
        }

        return visible;
    }

    private Node BuildToolbar(AppModel model, UiState ui, IReadOnlyList<ConnectionInfo> all)
    {
        List<ConnectionInfo> selected = SelectedConnections(all, ui.SelectedConnections);
        bool single = selected.Count == 1;
        bool canDisconnect = selected.Count > 0 && selected.TrueForAll(c => c.CanDisconnect);

        var toolbar = new Div { Class = "wt-toolbar" };
        toolbar.Children.Add(ManagementUi.SearchBox(ui.ConnectionSearch, "搜索端口、PID、进程或地址", model.SetConnectionSearch, SearchRef, toolbar: true));
        toolbar.Children.Add(ManagementUi.Segmented(
            ("全部", ui.ConnectionFilter == ConnectionFilter.All, () => model.SetConnectionFilter(ConnectionFilter.All)),
            ("TCP", ui.ConnectionFilter == ConnectionFilter.Tcp, () => model.SetConnectionFilter(ConnectionFilter.Tcp)),
            ("UDP", ui.ConnectionFilter == ConnectionFilter.Udp, () => model.SetConnectionFilter(ConnectionFilter.Udp)),
            ("监听", ui.ConnectionFilter == ConnectionFilter.Listen, () => model.SetConnectionFilter(ConnectionFilter.Listen)),
            ("已建立", ui.ConnectionFilter == ConnectionFilter.Established, () => model.SetConnectionFilter(ConnectionFilter.Established))));
        toolbar.Children.Add(new Div { Class = "wt-toolbar-spacer" });
        toolbar.Children.Add(ManagementUi.Segmented(
            ("列表", !ui.ConnectionGrouped, () => model.SetConnectionGrouped(false)),
            ("按应用", ui.ConnectionGrouped, () => model.SetConnectionGrouped(true))));
        toolbar.Children.Add(UiKit.Button(
            ui.ConnectionHideSystem ? "显示系统" : "隐藏系统",
            () => model.SetConnectionHideSystem(!ui.ConnectionHideSystem),
            "ghost",
            tooltip: ui.ConnectionHideSystem ? "显示系统进程的连接" : "隐藏 PID 0/4 与系统进程的连接",
            icon: ui.ConnectionHideSystem ? WtIcons.Eye : WtIcons.EyeOff,
            toolbar: true));
        toolbar.Children.Add(UiKit.Button(
            "转到进程",
            () =>
            {
                if (selected.Count == 1)
                {
                    model.NavigateToProcess(selected[0].OwnerKey, selected[0].Pid, selected[0].ProcessName);
                }
            },
            "ghost",
            disabled: !single,
            tooltip: single ? "转到对应进程" : "请选择单条连接以转到进程",
            icon: WtIcons.Apps,
            toolbar: true));
        toolbar.Children.Add(UiKit.Button(
            "断开连接",
            () => model.RequestDisconnectConnections(selected),
            "danger-soft",
            disabled: !canDisconnect,
            tooltip: selected.Count == 0 ? "请先选择连接" : canDisconnect ? "断开选中连接" : "仅支持断开 IPv4 TCP 连接；IPv6/UDP 不提供强制断开",
            icon: WtIcons.X,
            toolbar: true));
        toolbar.Children.Add(UiKit.IconButton(WtIcons.Refresh, () => _ = model.LoadConnectionsAsync(), "刷新连接", tooltip: "刷新（2 秒自动刷新）", size: 16));
        return toolbar;
    }

    private static List<ConnectionInfo> SelectedConnections(IReadOnlyList<ConnectionInfo> all, HashSet<string> selected)
    {
        var result = new List<ConnectionInfo>();
        if (selected.Count == 0)
        {
            return result;
        }

        for (int i = 0; i < all.Count; i++)
        {
            if (selected.Contains(all[i].Id))
            {
                result.Add(all[i]);
            }
        }

        return result;
    }

    private void RequestScroll(UiState ui, Dictionary<string, Ref<Element>> rowRefs)
    {
        if (string.IsNullOrEmpty(ui.ManagementScrollKey) || ui.ManagementScrollRevision == _lastScrollRevision)
        {
            return;
        }

        _lastScrollRevision = ui.ManagementScrollRevision;
        string key = ui.ManagementScrollKey!;
        Root?.RequestAfterLayout(() =>
        {
            if (rowRefs.TryGetValue(key, out Ref<Element>? rowRef) && rowRef.Current is { } element)
            {
                _ = _scrollController.ScrollIntoView(element, ScrollAlignment.Nearest);
            }
        });
    }

    private readonly record struct ConnectionDisplayRow(ConnectionInfo? Item, ConnectionGroup? Group, bool Expanded, bool Indented);

    private static int FindDisplayIndex(List<ConnectionDisplayRow> displayRows, string key)
    {
        for (int i = 0; i < displayRows.Count; i++)
        {
            ConnectionDisplayRow entry = displayRows[i];
            if (entry.Item is { } item && string.Equals(item.Id, key, StringComparison.Ordinal))
            {
                return i;
            }
        }

        for (int i = 0; i < displayRows.Count; i++)
        {
            ConnectionDisplayRow entry = displayRows[i];
            if (entry.Group is { } group && string.Equals(group.Key, key, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private Node BuildGroupRow(AppModel model, UiState ui, ConnectionGroup group, bool expanded, List<Node> hoverTips)
    {
        Div groupCell = BuildGroupCell(model, group, expanded, ui.ConnectionGrouped);
        string groupKey = group.Key;
        var tipRef = new Ref<Element>();
        hoverTips.Add(BuildGroupHoverTip(model, group, tipRef));
        groupCell.OnPointerEnter = e => _rowTips.Enter(tipRef, e, Root?.Clock, model.Settings.Appearance.ReduceMotion, action => Root?.RequestAfterLayout(action));
        groupCell.OnPointerMove = e => _rowTips.Move(tipRef, e);
        groupCell.OnPointerLeave = _ => _rowTips.Leave(tipRef);
        var headerCells = new List<Node>
        {
            groupCell,
            ManagementUi.Cell(string.Empty),
            ManagementUi.Cell(string.Empty),
            ManagementUi.Cell(string.Empty),
            ManagementUi.Cell(string.Empty),
            ManagementUi.Cell(string.Empty),
            ManagementUi.Cell(string.Empty),
            ManagementUi.Cell(string.Empty),
        };
        return ManagementUi.Row(
            string.Empty,
            selected: false,
            group: true,
            onClick: e =>
            {
                e.StopPropagation();
                model.ToggleConnectionGroupCollapsed(groupKey);
            },
            cells: headerCells,
            ariaLabel: Loc.T(group.Title) + (Loc.IsEnglish ? " (" : "（") + group.Items.Count.ToString(CultureInfo.InvariantCulture) + (Loc.IsEnglish ? " connections)" : " 个连接）"));
    }

    private Node BuildTable(AppModel model, UiState ui, List<ConnectionInfo> rows, bool loading, string? error, Dictionary<string, Ref<Element>> rowRefs, ManagementColumnResize columns, string? scrollKey, List<Node> hoverTips)
    {
        var table = new Div { Class = "wt-mt", Role = Role.Grid, AriaLabel = "连接列表", Style = columns.BuildStyle(), Ref = columns.TableRef };
        table.Attributes["role"] = "grid";
        var header = new Div { Class = "wt-mt-head", Role = Role.Row };
        bool desc = ui.ConnectionSortDescending;
        header.Children.Add(ManagementUi.ResizableHeaderCell(columns, "process", Loc.T("进程", "col"), "name", () => model.SetConnectionSort(ConnectionSortKey.Process), ui.ConnectionSortKey == ConnectionSortKey.Process, desc));
        header.Children.Add(ManagementUi.ResizableHeaderCell(columns, "pid", "PID", "num", () => model.SetConnectionSort(ConnectionSortKey.Pid), ui.ConnectionSortKey == ConnectionSortKey.Pid, desc));
        header.Children.Add(ManagementUi.ResizableHeaderCell(columns, "protocol", "协议", "", () => model.SetConnectionSort(ConnectionSortKey.Protocol), ui.ConnectionSortKey == ConnectionSortKey.Protocol, desc));
        header.Children.Add(ManagementUi.ResizableHeaderCell(columns, "local", "本地地址", "", () => model.SetConnectionSort(ConnectionSortKey.LocalAddress), ui.ConnectionSortKey == ConnectionSortKey.LocalAddress, desc));
        header.Children.Add(ManagementUi.ResizableHeaderCell(columns, "localPort", "本地端口", "num", () => model.SetConnectionSort(ConnectionSortKey.LocalPort), ui.ConnectionSortKey == ConnectionSortKey.LocalPort, desc));
        header.Children.Add(ManagementUi.ResizableHeaderCell(columns, "remote", "远端地址", "", () => model.SetConnectionSort(ConnectionSortKey.RemoteAddress), ui.ConnectionSortKey == ConnectionSortKey.RemoteAddress, desc));
        header.Children.Add(ManagementUi.ResizableHeaderCell(columns, "remotePort", "远端端口", "num", () => model.SetConnectionSort(ConnectionSortKey.RemotePort), ui.ConnectionSortKey == ConnectionSortKey.RemotePort, desc));
        header.Children.Add(ManagementUi.ResizableHeaderCell(columns, "state", "状态", "", () => model.SetConnectionSort(ConnectionSortKey.State), ui.ConnectionSortKey == ConnectionSortKey.State, desc));
        table.Children.Add(header);

        var scroll = new Div { Class = "wt-mt-scroll", ScrollController = _scrollController };
        if (loading && rows.Count == 0)
        {
            scroll.Children.Add(ManagementUi.EmptyState("正在读取连接…", "通过 IP Helper 枚举 TCP/UDP 端点", "…"));
        }
        else if (!string.IsNullOrEmpty(error) && rows.Count == 0)
        {
            scroll.Children.Add(ManagementUi.EmptyState("无法读取连接", error!, "!"));
        }
        else if (rows.Count == 0)
        {
            scroll.Children.Add(ManagementUi.EmptyState("没有匹配的连接", "调整搜索关键词或协议/状态筛选。", "≡"));
        }
        else
        {
            var displayRows = new List<ConnectionDisplayRow>(rows.Count + 16);
            if (ui.ConnectionGrouped)
            {
                List<ConnectionGroup> groups = ConnectionViewLogic.GroupByApp(rows, preserveOrder: true);
                for (int g = 0; g < groups.Count; g++)
                {
                    ConnectionGroup group = groups[g];
                    bool expanded = !ui.CollapsedConnectionGroups.Contains(group.Key);
                    displayRows.Add(new ConnectionDisplayRow(null, group, expanded, false));
                    if (!expanded)
                    {
                        continue;
                    }

                    for (int i = 0; i < group.Items.Count; i++)
                    {
                        displayRows.Add(new ConnectionDisplayRow(group.Items[i], null, true, true));
                    }
                }
            }
            else
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    displayRows.Add(new ConnectionDisplayRow(rows[i], null, true, false));
                }
            }

            _virtualRowCount = displayRows.Count;
            int includeIndex = scrollKey is null ? -1 : FindDisplayIndex(displayRows, scrollKey);
            (int first, int last) = _virtual.Compute(displayRows.Count, _scrollController.ViewportSize.Height, includeIndex);
            _renderedFirst = first;
            _renderedLast = last;
            var inner = new Div { Class = "wt-mt-inner" };
            if (first > 0)
            {
                inner.Children.Add(ServicesPage.VirtualSpacer(first * ManagementVirtualizer.RowHeight));
            }

            for (int index = first; index <= last; index++)
            {
                ConnectionDisplayRow entry = displayRows[index];
                if (entry.Group is { } group)
                {
                    inner.Children.Add(BuildGroupRow(model, ui, group, entry.Expanded, hoverTips));
                }
                else if (entry.Item is { } connection)
                {
                    inner.Children.Add(BuildConnectionRow(model, ui, connection, entry.Indented, rowRefs, hoverTips));
                }
            }

            int trailing = displayRows.Count - 1 - last;
            if (trailing > 0)
            {
                inner.Children.Add(ServicesPage.VirtualSpacer(trailing * ManagementVirtualizer.RowHeight));
            }

            scroll.Children.Add(inner);
        }

        table.Children.Add(scroll);
        return table;
    }

    private static Div BuildGroupCell(AppModel model, ConnectionGroup group, bool expanded, bool grouped)
    {
        var cell = new Div { Class = "wt-mt-cell name wt-mt-group-cell" };
        cell.Attributes["role"] = "gridcell";
        cell.Children.Add(new Span(expanded ? "▾" : "▸") { Class = "wt-mt-chevron" });
        ConnectionInfo? first = group.Items.Count > 0 ? group.Items[0] : null;
        ImageSource? icon = first is null ? null : ResolveIcon(model, first);
        cell.Children.Add(UiKit.ProcessIcon(icon, group.Title, group.Key));
        cell.Children.Add(new Span(group.Title) { Class = "wt-mt-name wt-mt-scope" });
        cell.Children.Add(new Span("(" + group.Items.Count.ToString(CultureInfo.InvariantCulture) + ")") { Class = "wt-mt-sub-inline" });
        if (group.IsUnknown)
        {
            cell.Children.Add(new Span("未知/无所属") { Class = "wt-mini-badge" });
        }

        _ = grouped;
        return cell;
    }

    private Node BuildConnectionRow(AppModel model, UiState ui, ConnectionInfo connection, bool indented, Dictionary<string, Ref<Element>> rowRefs, List<Node> hoverTips)
    {
        bool selected = ui.SelectedConnections.Contains(connection.Id);
        string remoteAddress = connection.RemotePort == 0 || connection.RemoteAddress == "*" ? "—" : connection.RemoteAddress;
        string remotePort = connection.RemotePort == 0 ? "—" : connection.RemotePort.ToString(CultureInfo.InvariantCulture);
        Div nameCell = BuildNameCell(model, connection, indented);
        ConnectionInfo captured = connection;
        var rowRef = new Ref<Element>();
        rowRefs[connection.Id] = rowRef;
        var tipRef = new Ref<Element>();
        hoverTips.Add(BuildConnectionHoverTip(model, connection, tipRef));
        nameCell.OnPointerEnter = e => _rowTips.Enter(tipRef, e, Root?.Clock, model.Settings.Appearance.ReduceMotion, action => Root?.RequestAfterLayout(action));
        nameCell.OnPointerMove = e => _rowTips.Move(tipRef, e);
        nameCell.OnPointerLeave = _ => _rowTips.Leave(tipRef);
        var cells = new List<Node>
        {
            nameCell,
            ManagementUi.Cell(connection.Pid.ToString(CultureInfo.InvariantCulture), "num"),
            BuildProtocolCell(connection),
            ManagementUi.Cell(SensitiveDisplay.Text(model, connection.LocalAddress), "mono", SensitiveDisplay.Text(model, connection.LocalAddress)),
            ManagementUi.Cell(connection.LocalPort.ToString(CultureInfo.InvariantCulture), "num"),
            ManagementUi.Cell(SensitiveDisplay.Text(model, remoteAddress), "mono " + (remotePort == "—" ? "muted" : string.Empty), SensitiveDisplay.Text(model, remoteAddress)),
            ManagementUi.Cell(remotePort, "num " + (remotePort == "—" ? "muted" : string.Empty)),
            BuildStateCell(connection),
        };
        return ManagementUi.Row(
            string.Empty,
            selected,
            rowRef: rowRef,
            onClick: e =>
            {
                bool ctrl = (e.Modifiers & KeyModifiers.Control) != 0;
                if (ctrl)
                {
                    model.ToggleConnectionSelection(captured.Id, additive: true);
                }
                else
                {
                    model.SelectOnlyConnection(captured.Id);
                }
            },
            onDoubleClick: e =>
            {
                e.StopPropagation();
                model.SelectOnlyConnection(captured.Id);
                model.OpenConnectionDetail(captured);
            },
            onRightClick: e =>
            {
                if (!model.Ui.Peek().SelectedConnections.Contains(captured.Id))
                {
                    model.SelectOnlyConnection(captured.Id);
                }

                model.OpenContextMenu(BuildRowMenu(model, captured, e.Position.X, e.Position.Y));
            },
            cells: cells,
            ariaLabel: ProcessNameUi.ConnectionTitle(connection) + (Loc.IsEnglish ? ", PID " : "，PID ") + connection.Pid.ToString(CultureInfo.InvariantCulture) + (Loc.IsEnglish ? ", " : "，") + ConnectionViewLogic.ProtocolText(connection) + (Loc.IsEnglish ? ", " : "，") + SensitiveDisplay.Text(model, connection.LocalAddress + ":" + connection.LocalPort.ToString(CultureInfo.InvariantCulture)));
    }

    internal static ImageSource? ResolveIcon(AppModel model, ConnectionInfo connection)
    {
        if (connection.OwnerKey is { IsEmpty: false } ownerKey)
        {
            return model.Icons.GetOrRequest(ownerKey, connection.ProcessName, connection.ProcessPath);
        }

        return ManagementUi.IsIconPath(connection.ProcessPath)
            ? model.Icons.GetOrRequestByPath("connection|" + connection.ProcessPath, connection.ProcessName, connection.ProcessPath)
            : null;
    }

    private static Div BuildConnectionHoverTip(AppModel model, ConnectionInfo connection, Ref<Element> tipRef)
    {
        string title = ProcessNameUi.ConnectionTitle(connection);
        string subtitle = connection.ProcessName + " · PID " + connection.Pid.ToString(CultureInfo.InvariantCulture);
        if (!string.IsNullOrWhiteSpace(connection.ProcessDisplayName)
            && !string.Equals(connection.ProcessDisplayName, title, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(connection.ProcessDisplayName, connection.ProcessName, StringComparison.OrdinalIgnoreCase))
        {
            subtitle += " · " + connection.ProcessDisplayName;
        }

        string local = connection.LocalAddress + ":" + connection.LocalPort.ToString(CultureInfo.InvariantCulture);
        string remote = connection.RemotePort == 0 || connection.RemoteAddress == "*"
            ? "—"
            : connection.RemoteAddress + ":" + connection.RemotePort.ToString(CultureInfo.InvariantCulture);
        var fields = new List<ManagementUi.HoverField>
        {
            new("端点", ConnectionViewLogic.ProtocolText(connection) + " · " + Loc.T(ConnectionViewLogic.StateText(connection)) + " · " + (connection.Family == ConnectionAddressFamily.IPv6 ? "IPv6" : "IPv4")),
            new("本地地址", SensitiveDisplay.Text(model, local), Mono: true),
            new("远端地址", SensitiveDisplay.Text(model, remote), Mono: true),
            new("路径", string.IsNullOrWhiteSpace(connection.ProcessPath) ? "—" : SensitiveDisplay.Text(model, connection.ProcessPath!), Mono: true),
        };
        return ManagementUi.HoverTip(tipRef, title, subtitle, fields);
    }

    private static Div BuildGroupHoverTip(AppModel model, ConnectionGroup group, Ref<Element> tipRef)
    {
        string subtitle = group.Items.Count.ToString(CultureInfo.InvariantCulture) + " " + Loc.T("个连接")
            + (group.IsUnknown ? " · " + Loc.T("未知/无所属") : string.Empty);
        var fields = new List<ManagementUi.HoverField>
        {
            new("路径", string.IsNullOrWhiteSpace(group.ProcessPath) ? "—" : SensitiveDisplay.Text(model, group.ProcessPath!), Mono: true),
        };
        return ManagementUi.HoverTip(tipRef, group.Title, subtitle, fields);
    }

    private static Div BuildNameCell(AppModel model, ConnectionInfo connection, bool indented)
    {
        string title = ProcessNameUi.ConnectionTitle(connection);
        var cell = new Div { Class = "wt-mt-cell name" + (indented ? " wt-mt-indent" : string.Empty) };
        cell.Attributes["role"] = "gridcell";
        cell.Children.Add(UiKit.ProcessIcon(ResolveIcon(model, connection), title, connection.ProcessName));
        var text = new Div { Class = "wt-mt-name-text" };
        text.Children.Add(new Text(Loc.Protected(title)) { Class = "wt-mt-name" });
        string? subtitle = ProcessNameUi.ConnectionSubtitle(connection, SensitiveDisplay.IsVisible(model));
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            text.Children.Add(new Text(Loc.Protected(subtitle)) { Class = "wt-mt-sub" });
        }

        cell.Children.Add(text);
        return cell;
    }

    private static Node BuildProtocolCell(ConnectionInfo connection)
    {
        var cell = new Div { Class = "wt-mt-cell" };
        cell.Attributes["role"] = "gridcell";
        cell.Children.Add(UiKit.Badge(ConnectionViewLogic.ProtocolText(connection), connection.Protocol == ConnectionProtocol.Tcp ? "efficiency" : "suspended"));
        if (connection.Family == ConnectionAddressFamily.IPv6)
        {
            cell.Children.Add(new Span("v6") { Class = "wt-mini-badge" });
        }

        return cell;
    }

    private static Node BuildStateCell(ConnectionInfo connection)
    {
        var cell = new Div { Class = "wt-mt-cell" };
        cell.Attributes["role"] = "gridcell";
        cell.Children.Add(UiKit.Badge(ConnectionViewLogic.StateText(connection), ManagementUi.ConnectionStateClass(connection.State)));
        return cell;
    }

    public static ContextMenuModel BuildRowMenu(AppModel model, ConnectionInfo connection, double x, double y)
    {
        bool hasProcess = connection.Pid != 0;
        var items = new List<ContextMenuItem>
        {
            new("详情", Invoke: () => model.OpenConnectionDetail(connection)),
        };
        if (hasProcess)
        {
            items.Add(new ContextMenuItem("转到进程", Invoke: () => model.NavigateToProcess(connection.OwnerKey, connection.Pid, connection.ProcessName)));
        }

        if (connection.CanDisconnect)
        {
            items.Add(new ContextMenuItem("断开连接", Destructive: true, Invoke: () => model.RequestDisconnectConnections([connection])));
        }

        if (hasProcess)
        {
            items.Add(new ContextMenuItem("结束进程", Destructive: true, Invoke: () => model.RequestEndConnectionProcess(connection)));
        }

        items.Add(new ContextMenuItem(string.Empty, IsSeparator: true));
        items.Add(new ContextMenuItem("复制连接信息", Invoke: () => _ = model.CopyTextAndToastAsync(BuildConnectionTsv(model, connection), "已复制连接信息")));
        return new ContextMenuModel(items, x, y);
    }

    public static Node? BuildDetailSheet(AppModel model, UiState ui, IReadOnlyList<ConnectionInfo> connections)
    {
        if (ui.ConnectionDetailId is not { } id)
        {
            return null;
        }

        ConnectionInfo? found = null;
        for (int i = 0; i < connections.Count; i++)
        {
            if (string.Equals(connections[i].Id, id, StringComparison.Ordinal))
            {
                found = connections[i];
                break;
            }
        }

        if (found is null)
        {
            return null;
        }

        ConnectionInfo connection = found;
        var badges = new NodeList
        {
            UiKit.Badge(ConnectionViewLogic.ProtocolText(connection), connection.Protocol == ConnectionProtocol.Tcp ? "efficiency" : "suspended"),
            UiKit.Badge(connection.Family == ConnectionAddressFamily.IPv6 ? "IPv6" : "IPv4", "group"),
            UiKit.Badge(ConnectionViewLogic.StateText(connection), ManagementUi.ConnectionStateClass(connection.State)),
        };
        string connectionTitle = ProcessNameUi.ConnectionTitle(connection);
        Node icon = UiKit.ProcessIcon(ResolveIcon(model, connection), connectionTitle, connection.ProcessName, large: true);
        Node header = ManagementUi.SheetHeader(
            connectionTitle,
            string.Create(CultureInfo.InvariantCulture, $"PID {connection.Pid} · {SensitiveDisplay.Text(model, connection.LocalAddress + ":" + connection.LocalPort.ToString(CultureInfo.InvariantCulture))}"),
            badges,
            model.CloseConnectionDetail,
            icon);

        var actions = new Div { Class = "wt-sheet-actions" };
        actions.Children.Add(UiKit.Button("转到进程", () => model.NavigateToProcess(connection.OwnerKey, connection.Pid, connection.ProcessName), "small", disabled: connection.Pid == 0, tooltip: connection.Pid == 0 ? "PID 0 没有对应的用户态进程" : null, icon: WtIcons.Apps));
        actions.Children.Add(UiKit.Button("结束进程", () => model.RequestEndConnectionProcess(connection), "danger-soft small", disabled: connection.Pid == 0, tooltip: connection.Pid == 0 ? "PID 0 没有对应的用户态进程" : null, icon: WtIcons.Square));
        actions.Children.Add(UiKit.Button("断开连接", () => model.RequestDisconnectConnections([connection]), "danger-soft small", disabled: !connection.CanDisconnect, tooltip: connection.CanDisconnect ? null : "仅支持断开 IPv4 TCP 连接；IPv6/UDP 不提供强制断开", icon: WtIcons.X));
        actions.Children.Add(UiKit.Button("复制详情", () => _ = model.CopyTextAndToastAsync(BuildConnectionDetailText(model, connection), "已复制连接详情"), "ghost small", icon: WtIcons.Copy));

        var body = new NodeList();
        var overview = new Div { Class = "wt-sheet-section" };
        overview.Children.Add(new Text("概况") { Class = "wt-section-title" });
        var overviewGrid = new Div { Class = "wt-detail-grid" };
        string ipVersion = connection.Family == ConnectionAddressFamily.IPv6 ? "IPv6" : "IPv4";
        overviewGrid.Children.Add(ManagementUi.DetailStat(
            "协议",
            ConnectionViewLogic.ProtocolText(connection) + " · " + ipVersion));
        overviewGrid.Children.Add(ManagementUi.DetailStat(
            "状态",
            ConnectionViewLogic.StateText(connection)));
        bool hasTraffic = connection.SentBytes is not null || connection.ReceivedBytes is not null;
        string trafficValue = hasTraffic
            ? MetricFormatter.FormatBytes((connection.SentBytes ?? 0) + (connection.ReceivedBytes ?? 0))
            : MetricFormatter.NotAvailable;
        string trafficSub = hasTraffic
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"发送 {MetricFormatter.FormatBytes(connection.SentBytes ?? 0)} · 接收 {MetricFormatter.FormatBytes(connection.ReceivedBytes ?? 0)}")
            : "需要每连接 ETW 观测";
        overviewGrid.Children.Add(ManagementUi.DetailStat("流量", trafficValue, trafficSub));
        string durationValue = connection.Duration is { } duration
            ? duration.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture)
            : MetricFormatter.NotAvailable;
        overviewGrid.Children.Add(ManagementUi.DetailStat(
            "时长",
            durationValue,
            connection.Duration is null ? "需要连接建立观测" : null));
        overview.Children.Add(overviewGrid);
        body.Add(overview);

        var endpoint = new Div { Class = "wt-sheet-card" };
        endpoint.Children.Add(ManagementUi.SheetCardHead("端点", "本地与远端地址"));
        var kv = new Div { Class = "wt-kv-list" };
        kv.Children.Add(UiKit.Kv("协议", ConnectionViewLogic.ProtocolText(connection) + (connection.Family == ConnectionAddressFamily.IPv6 ? " · IPv6" : " · IPv4")));
        kv.Children.Add(UiKit.Kv("本地地址", SensitiveDisplay.Text(model, connection.LocalAddress), "mono"));
        kv.Children.Add(UiKit.Kv("本地端口", connection.LocalPort.ToString(CultureInfo.InvariantCulture)));
        kv.Children.Add(UiKit.Kv("远端地址", SensitiveDisplay.Text(model, connection.RemoteAddress == "*" || connection.RemotePort == 0 ? null : connection.RemoteAddress), "mono"));
        kv.Children.Add(UiKit.Kv("远端端口", connection.RemotePort == 0 ? null : connection.RemotePort.ToString(CultureInfo.InvariantCulture)));
        kv.Children.Add(UiKit.Kv("状态", ConnectionViewLogic.StateText(connection)));
        endpoint.Children.Add(kv);
        body.Add(endpoint);

        var process = new Div { Class = "wt-sheet-card" };
        process.Children.Add(ManagementUi.SheetCardHead(Loc.T("进程", "card"), "按 PID 归属"));
        var pKv = new Div { Class = "wt-kv-list" };
        pKv.Children.Add(UiKit.Kv(Loc.T("进程", "card"), connectionTitle));
        if (!string.IsNullOrWhiteSpace(connection.ProcessDisplayName)
            && !string.Equals(connection.ProcessDisplayName, connectionTitle, StringComparison.OrdinalIgnoreCase))
        {
            pKv.Children.Add(UiKit.Kv("进程角色", connection.ProcessDisplayName));
        }

        if (!string.Equals(connectionTitle, connection.ProcessName, StringComparison.OrdinalIgnoreCase))
        {
            pKv.Children.Add(UiKit.Kv("可执行文件", connection.ProcessName));
        }

        pKv.Children.Add(UiKit.Kv("PID", connection.Pid.ToString(CultureInfo.InvariantCulture)));
        pKv.Children.Add(UiKit.Kv("路径", SensitiveDisplay.Text(model, connection.ProcessPath), "mono"));
        process.Children.Add(pKv);
        body.Add(process);

        return ManagementUi.Sheet(model, "连接详情", header, actions, body);
    }

    private static string BuildConnectionTsv(AppModel model, ConnectionInfo c) =>
        string.Join('	',
            ProcessNameUi.ConnectionTitle(c),
            c.Pid.ToString(CultureInfo.InvariantCulture),
            ConnectionViewLogic.ProtocolText(c),
            SensitiveDisplay.Text(model, c.LocalAddress),
            c.LocalPort.ToString(CultureInfo.InvariantCulture),
            c.RemotePort == 0 ? "*" : SensitiveDisplay.Text(model, c.RemoteAddress),
            c.RemotePort == 0 ? "*" : c.RemotePort.ToString(CultureInfo.InvariantCulture),
            Loc.T(ConnectionViewLogic.StateText(c)));

    private static string BuildConnectionDetailText(AppModel model, ConnectionInfo c) => string.Join('\n',
        Loc.T(string.Create(CultureInfo.InvariantCulture, $"进程: {Loc.Data(ProcessNameUi.ConnectionTitle(c))}")),
        Loc.T(string.Create(CultureInfo.InvariantCulture, $"可执行文件: {Loc.Data(c.ProcessName)}")),
        Loc.T(string.Create(CultureInfo.InvariantCulture, $"PID: {c.Pid}")),
        Loc.T(string.Create(CultureInfo.InvariantCulture, $"协议: {ConnectionViewLogic.ProtocolText(c)} / {(c.Family == ConnectionAddressFamily.IPv6 ? "IPv6" : "IPv4")}")),
        Loc.T(string.Create(CultureInfo.InvariantCulture, $"本地地址: {Loc.Data(SensitiveDisplay.Text(model, c.LocalAddress + ":" + c.LocalPort.ToString(CultureInfo.InvariantCulture)))}")),
        Loc.T(string.Create(CultureInfo.InvariantCulture, $"远端地址: {Loc.Data(c.RemotePort == 0 ? "—" : SensitiveDisplay.Text(model, c.RemoteAddress + ":" + c.RemotePort.ToString(CultureInfo.InvariantCulture)))}")),
        Loc.T(string.Create(CultureInfo.InvariantCulture, $"状态: {Loc.T(ConnectionViewLogic.StateText(c))}")),
        Loc.T(string.Create(CultureInfo.InvariantCulture, $"路径: {Loc.Data(SensitiveDisplay.Text(model, c.ProcessPath ?? "—"))}")));
}
