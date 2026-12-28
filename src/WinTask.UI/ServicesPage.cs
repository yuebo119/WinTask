using System;
using System.Collections.Generic;
using System.Globalization;
using AwAUI.Platform;
using AwAUI.UI;
using WinTask.Domain;
using WinTask.Engine;

namespace WinTask.UI;

/// <summary>Services page: SCM-backed list, filters, lifecycle actions, context menu and detail sheet.</summary>
public sealed class ServicesPage : Component
{
    public AppModel? Model { get; set; }

    public Ref<Element>? SearchRef { get; set; }

    private static readonly TableColumnSpec[] s_columns =
    [
        new("name", "名称", 240, 140, 460, Elastic: true),
        new("pid", "PID", 70, 48, 120),
        new("status", "状态", 110, 68, 180),
        new("startup", "启动类型", 156, 84, 230),
        new("protect", "保护", 86, 56, 120),
        new("description", "描述", 230, 104, 420),
        new("group", "组", 150, 80, 260),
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

    public ServicesPage() => _scrollController = CreateScrollController();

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
        () => Model?.Settings.Tables.Services ?? s_emptyWidths,
        widths => Model?.UpdateSettings(s => s.Tables.Services = new Dictionary<string, double>(widths)));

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
        IReadOnlyList<ServiceInfo> all = model.Services.Value;
        bool loading = model.ServicesLoading.Value;
        string? error = model.ServicesError.Value;
        List<ServiceInfo> rows = ServiceViewLogic.Filter(all, ui.ServiceSearch, ui.ServiceFilter, ui.ServiceSortKey, ui.ServiceSortDescending);

        ScheduleScrollRestore();
        var toolbar = BuildToolbar(model, ui, all);
        var rowRefs = new Dictionary<string, Ref<Element>>(StringComparer.OrdinalIgnoreCase);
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
            Class = "wt-page wt-page-services",
            AriaLabel = "服务",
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

    private Node BuildToolbar(AppModel model, UiState ui, IReadOnlyList<ServiceInfo> all)
    {
        List<ServiceInfo> selected = SelectedServices(all, ui.SelectedServices);
        bool allStopped = selected.Count > 0 && selected.TrueForAll(ManagementProtection.CanStartService);
        bool allRunning = selected.Count > 0 && selected.TrueForAll(s => s.Status == ServiceState.Running);
        bool allPaused = selected.Count > 0 && selected.TrueForAll(ManagementProtection.CanResumeService);
        bool canPause = selected.Count > 0 && selected.TrueForAll(ManagementProtection.CanPauseService);
        bool canStop = selected.Count > 0 && selected.TrueForAll(ManagementProtection.CanStopService);
        const string noSelection = "请先选择服务";

        var toolbar = new Div { Class = "wt-toolbar" };
        toolbar.Children.Add(ManagementUi.SearchBox(ui.ServiceSearch, "搜索服务名称、描述或组", model.SetServiceSearch, SearchRef, toolbar: true));
        toolbar.Children.Add(ManagementUi.Segmented(
            ("全部", ui.ServiceFilter == ServiceStatusFilter.All, () => model.SetServiceFilter(ServiceStatusFilter.All)),
            ("运行中", ui.ServiceFilter == ServiceStatusFilter.Running, () => model.SetServiceFilter(ServiceStatusFilter.Running)),
            ("已停止", ui.ServiceFilter == ServiceStatusFilter.Stopped, () => model.SetServiceFilter(ServiceStatusFilter.Stopped)),
            ("已暂停", ui.ServiceFilter == ServiceStatusFilter.Paused, () => model.SetServiceFilter(ServiceStatusFilter.Paused))));
        toolbar.Children.Add(new Div { Class = "wt-toolbar-spacer" });
        toolbar.Children.Add(UiKit.Button("启动", () => model.RequestServiceBatchAction(ServiceActionKind.Start, selected), "ghost", disabled: !allStopped, tooltip: allStopped ? "启动选中的服务" : selected.Count == 0 ? noSelection : "仅已停止的服务可以启动", icon: WtIcons.Play, toolbar: true));
        toolbar.Children.Add(UiKit.Button("停止", () => model.RequestServiceBatchAction(ServiceActionKind.Stop, selected), "danger-soft", disabled: !canStop, tooltip: canStop ? "停止选中的服务" : selected.Count == 0 ? noSelection : "仅运行或已暂停的服务可以停止", icon: WtIcons.Square, toolbar: true));
        toolbar.Children.Add(UiKit.Button("重启", () => model.RequestServiceBatchAction(ServiceActionKind.Restart, selected), "ghost", disabled: !canStop, tooltip: canStop ? "重启选中的服务" : selected.Count == 0 ? noSelection : "仅运行中的服务可以重启", icon: WtIcons.Refresh, toolbar: true));
        toolbar.Children.Add(UiKit.Button("暂停", () => model.RequestServiceBatchAction(ServiceActionKind.Pause, selected), "ghost", disabled: !canPause, tooltip: canPause ? "暂停选中的服务" : selected.Count == 0 ? noSelection : "当前选择不支持暂停", icon: WtIcons.Pause, toolbar: true));
        toolbar.Children.Add(UiKit.Button("恢复", () => model.RequestServiceBatchAction(ServiceActionKind.Resume, selected), "ghost", disabled: !allPaused, tooltip: allPaused ? "恢复选中的服务" : selected.Count == 0 ? noSelection : "仅已暂停的服务可以恢复", icon: WtIcons.Play, toolbar: true));
        toolbar.Children.Add(UiKit.Button("打开服务", model.OpenServicesConsole, "ghost", ariaLabel: "打开服务", tooltip: "打开 Windows 服务控制台", icon: WtIcons.External, toolbar: true));
        toolbar.Children.Add(UiKit.IconButton(WtIcons.Refresh, () => _ = model.LoadServicesAsync(), "刷新服务列表", tooltip: "刷新（10 秒自动刷新）", size: 16));
        _ = allRunning;
        return toolbar;
    }

    private static List<ServiceInfo> SelectedServices(IReadOnlyList<ServiceInfo> all, HashSet<string> selected)
    {
        var result = new List<ServiceInfo>();
        if (selected.Count == 0)
        {
            return result;
        }

        for (int i = 0; i < all.Count; i++)
        {
            if (selected.Contains(all[i].Name))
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

    private Node BuildTable(AppModel model, UiState ui, List<ServiceInfo> rows, bool loading, string? error, Dictionary<string, Ref<Element>> rowRefs, ManagementColumnResize columns, string? scrollKey, List<Node> hoverTips)
    {
        var table = new Div { Class = "wt-mt", Role = Role.Grid, AriaLabel = "服务列表", Style = columns.BuildStyle(), Ref = columns.TableRef };
        table.Attributes["role"] = "grid";

        var header = new Div { Class = "wt-mt-head", Role = Role.Row };
        bool desc = ui.ServiceSortDescending;
        header.Children.Add(ManagementUi.ResizableHeaderCell(columns, "name", "名称", "name", () => model.SetServiceSort(ServiceSortKey.Name), ui.ServiceSortKey == ServiceSortKey.Name, desc));
        header.Children.Add(ManagementUi.ResizableHeaderCell(columns, "pid", "PID", "num", () => model.SetServiceSort(ServiceSortKey.Pid), ui.ServiceSortKey == ServiceSortKey.Pid, desc));
        header.Children.Add(ManagementUi.ResizableHeaderCell(columns, "status", "状态", "", () => model.SetServiceSort(ServiceSortKey.Status), ui.ServiceSortKey == ServiceSortKey.Status, desc));
        header.Children.Add(ManagementUi.ResizableHeaderCell(columns, "startup", "启动类型", "", () => model.SetServiceSort(ServiceSortKey.Startup), ui.ServiceSortKey == ServiceSortKey.Startup, desc));
        header.Children.Add(ManagementUi.ResizableHeaderCell(columns, "protect", "保护", "", () => model.SetServiceSort(ServiceSortKey.Protected), ui.ServiceSortKey == ServiceSortKey.Protected, desc));
        header.Children.Add(ManagementUi.ResizableHeaderCell(columns, "description", "描述", "", () => model.SetServiceSort(ServiceSortKey.Description), ui.ServiceSortKey == ServiceSortKey.Description, desc));
        header.Children.Add(ManagementUi.ResizableHeaderCell(columns, "group", "组", "", () => model.SetServiceSort(ServiceSortKey.Group), ui.ServiceSortKey == ServiceSortKey.Group, desc));
        table.Children.Add(header);

        var scroll = new Div { Class = "wt-mt-scroll", ScrollController = _scrollController };
        if (loading && rows.Count == 0)
        {
            scroll.Children.Add(ManagementUi.EmptyState("正在读取服务…", "通过服务控制管理器枚举本地服务", "…"));
        }
        else if (!string.IsNullOrEmpty(error) && rows.Count == 0)
        {
            scroll.Children.Add(ManagementUi.EmptyState("无法读取服务", error!, "!"));
        }
        else if (rows.Count == 0)
        {
            scroll.Children.Add(ManagementUi.EmptyState("没有匹配的服务", "调整搜索关键词或状态筛选。", "≡"));
        }
        else
        {
            _virtualRowCount = rows.Count;
            int includeIndex = -1;
            if (scrollKey is not null)
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    if (string.Equals(rows[i].Name, scrollKey, StringComparison.OrdinalIgnoreCase))
                    {
                        includeIndex = i;
                        break;
                    }
                }
            }

            (int first, int last) = _virtual.Compute(rows.Count, _scrollController.ViewportSize.Height, includeIndex);
            _renderedFirst = first;
            _renderedLast = last;
            var inner = new Div { Class = "wt-mt-inner" };
            if (first > 0)
            {
                inner.Children.Add(VirtualSpacer(first * ManagementVirtualizer.RowHeight));
            }

            for (int i = first; i <= last; i++)
            {
                ServiceInfo service = rows[i];
                bool selected = ui.SelectedServices.Contains(service.Name);
                Div nameCell = BuildNameCell(model, service);
                ServiceInfo captured = service;
                var rowRef = new Ref<Element>();
                rowRefs[service.Name] = rowRef;
                var tipRef = new Ref<Element>();
                hoverTips.Add(BuildHoverTip(model, service, tipRef));
                nameCell.OnPointerEnter = e => _rowTips.Enter(tipRef, e, Root?.Clock, model.Settings.Appearance.ReduceMotion, action => Root?.RequestAfterLayout(action));
                nameCell.OnPointerMove = e => _rowTips.Move(tipRef, e);
                nameCell.OnPointerLeave = _ => _rowTips.Leave(tipRef);
                var cells = new List<Node>
                {
                    nameCell,
                    ManagementUi.Cell(service.Pid?.ToString(CultureInfo.InvariantCulture) ?? "—", "num", service.Pid?.ToString(CultureInfo.InvariantCulture)),
                    BuildStatusCell(service),
                    ManagementUi.Cell(ManagementUi.StartTypeText(service), "", ManagementUi.StartTypeText(service)),
                    ManagementUi.Cell(service.IsProtected ? "受保护" : "—", "", service.IsProtected ? "核心系统服务" : null),
                    ManagementUi.Cell(string.IsNullOrWhiteSpace(service.Description) ? "—" : service.Description!, "muted", service.Description),
                    ManagementUi.Cell(string.IsNullOrWhiteSpace(service.Group) ? "—" : service.Group!, "muted", service.Group),
                };
                var row = ManagementUi.Row(
                    string.Empty,
                    selected,
                    rowRef: rowRef,
                    onClick: e => OnRowClick(model, captured, e),
                    onDoubleClick: e =>
                    {
                        e.StopPropagation();
                        model.SelectOnlyService(captured.Name);
                        model.OpenServiceDetail(captured);
                    },
                    onRightClick: e =>
                    {
                        if (!model.Ui.Peek().SelectedServices.Contains(captured.Name))
                        {
                            model.SelectOnlyService(captured.Name);
                        }

                        model.OpenContextMenu(BuildRowMenu(model, captured, e.Position.X, e.Position.Y));
                    },
                    cells: cells,
                    ariaLabel: service.DisplayName + (Loc.IsEnglish ? ", " : "，") + Loc.T(ServiceViewLogic.StateText(service.Status)) + (Loc.IsEnglish ? ", " : "，") + ManagementUi.StartTypeText(service));
                inner.Children.Add(row);
            }

            int trailing = rows.Count - 1 - last;
            if (trailing > 0)
            {
                inner.Children.Add(VirtualSpacer(trailing * ManagementVirtualizer.RowHeight));
            }

            scroll.Children.Add(inner);
        }

        table.Children.Add(scroll);
        _ = ui;
        return table;
    }

    internal static Div VirtualSpacer(int height)
    {
        var spacer = new Div { Class = "wt-mt-spacer", Style = "height:" + height.ToString(CultureInfo.InvariantCulture) + "px;" };
        spacer.Attributes["aria-hidden"] = "true";
        return spacer;
    }

    private static Div BuildHoverTip(AppModel model, ServiceInfo service, Ref<Element> tipRef)
    {
        var fields = new List<ManagementUi.HoverField>
        {
            new("状态", Loc.T(ServiceViewLogic.StateText(service.Status)) + " · " + ManagementUi.StartTypeText(service)),
        };
        if (service.Pid is { } pid && pid != 0)
        {
            fields.Add(new("PID", pid.ToString(CultureInfo.InvariantCulture)));
        }

        if (!string.IsNullOrWhiteSpace(service.Account))
        {
            fields.Add(new("登录身份", SensitiveDisplay.Text(model, service.Account!)));
        }

        if (!string.IsNullOrWhiteSpace(service.Group))
        {
            fields.Add(new("组", service.Group!));
        }

        if (service.IsProtected)
        {
            fields.Add(new("保护", Loc.T("受保护")));
        }

        fields.Add(new("路径", string.IsNullOrWhiteSpace(service.ImagePath) ? "—" : SensitiveDisplay.Text(model, service.ImagePath!), Mono: true));
        string? subtitle = string.Equals(service.DisplayName, service.Name, StringComparison.OrdinalIgnoreCase) ? null : service.Name;
        return ManagementUi.HoverTip(tipRef, service.DisplayName, subtitle, fields, string.IsNullOrWhiteSpace(service.Description) ? null : Loc.Protected(service.Description));
    }

    internal static ImageSource? ResolveIcon(AppModel model, ServiceInfo service)
    {
        string? path = ManagementIconPath.FromCommandLine(service.ImagePath);
        if (ManagementUi.IsIconPath(path))
        {
            return model.Icons.GetOrRequestByPath("service|" + service.Name, service.DisplayName, path);
        }

        if (service.Pid is uint pid && pid != 0)
        {
            return model.Icons.GetOrRequest(new ProcessKey(pid, 0), service.DisplayName, null);
        }

        return null;
    }

    private static Div BuildNameCell(AppModel model, ServiceInfo service)
    {
        var cell = new Div { Class = "wt-mt-cell name" };
        cell.Attributes["role"] = "gridcell";
        ImageSource? icon = ResolveIcon(model, service);
        cell.Children.Add(icon is not null
            ? UiKit.ProcessIcon(icon, service.DisplayName, service.Name)
            : new Div
            {
                Class = "wt-svc-icon-fallback",
                Children = [UiKit.Icon(WtIcons.Server, 16)],
            });
        cell.Children.Add(new Div
        {
            Class = "wt-mt-name-text",
            Children =
            [
                new Text(Loc.Protected(service.DisplayName)) { Class = "wt-mt-name" },
                new Text(Loc.Protected(service.Name)) { Class = "wt-mt-sub" },
            ],
        });
        return cell;
    }

    private static Node BuildStatusCell(ServiceInfo service)
    {
        var cell = new Div { Class = "wt-mt-cell" };
        cell.Attributes["role"] = "gridcell";
        var badge = UiKit.Badge(ServiceViewLogic.StateText(service.Status), ManagementUi.ServiceStateClass(service.Status));
        badge.Class = "wt-status-badge " + ManagementUi.ServiceStateClass(service.Status);
        cell.Children.Add(badge);
        return cell;
    }

    private static void OnRowClick(AppModel model, ServiceInfo service, PointerEvent e)
    {
        bool ctrl = (e.Modifiers & KeyModifiers.Control) != 0;
        if (ctrl)
        {
            model.ToggleServiceSelection(service.Name, additive: true);
        }
        else
        {
            model.SelectOnlyService(service.Name);
        }
    }

    public static ContextMenuModel BuildRowMenu(AppModel model, ServiceInfo service, double x, double y)
    {
        var items = new List<ContextMenuItem>
        {
            new("详情", Invoke: () => model.OpenServiceDetail(service)),
        };
        if (service.Pid is uint pid)
        {
            items.Add(new ContextMenuItem("转到进程", Invoke: () => model.NavigateToProcess(null, pid, service.DisplayName)));
        }

        items.Add(new ContextMenuItem(string.Empty, IsSeparator: true));
        if (ManagementProtection.CanStartService(service))
        {
            items.Add(new ContextMenuItem("启动", Invoke: () => model.RequestServiceAction(service, ServiceActionKind.Start)));
        }

        if (ManagementProtection.CanStopService(service))
        {
            items.Add(new ContextMenuItem("停止", Destructive: true, Invoke: () => model.RequestServiceAction(service, ServiceActionKind.Stop)));
        }

        if (ManagementProtection.CanRestartService(service))
        {
            items.Add(new ContextMenuItem("重启", Invoke: () => model.RequestServiceAction(service, ServiceActionKind.Restart)));
        }

        if (ManagementProtection.CanPauseService(service))
        {
            items.Add(new ContextMenuItem("暂停", Invoke: () => model.RequestServiceAction(service, ServiceActionKind.Pause)));
        }

        if (ManagementProtection.CanResumeService(service))
        {
            items.Add(new ContextMenuItem("恢复", Invoke: () => model.RequestServiceAction(service, ServiceActionKind.Resume)));
        }

        var startTypeItems = new List<ContextMenuItem>
        {
            StartTypeItem(model, service, ServiceStartTypeOption.Automatic),
            StartTypeItem(model, service, ServiceStartTypeOption.AutomaticDelayed),
            StartTypeItem(model, service, ServiceStartTypeOption.Manual),
            StartTypeItem(model, service, ServiceStartTypeOption.Disabled),
        };
        items.Add(new ContextMenuItem(
            "启动类型…",
            Invoke: () => model.OpenContextMenu(new ContextMenuModel(startTypeItems, x, y, "启动类型"))));
        items.Add(new ContextMenuItem(string.Empty, IsSeparator: true));
        items.Add(new ContextMenuItem("复制服务信息", Invoke: () => _ = model.CopyTextAndToastAsync(BuildServiceTsv(service), "已复制服务信息")));
        return new ContextMenuModel(items, x, y);
    }

    private static ContextMenuItem StartTypeItem(AppModel model, ServiceInfo service, ServiceStartTypeOption option)
    {
        return new ContextMenuItem(
            Loc.T(ManagementProtection.StartTypeOptionText(option), "starttype"),
            Checked: IsCurrentStartType(service, option),
            Invoke: () => model.RequestServiceStartType(service, option));
    }

    private static bool IsCurrentStartType(ServiceInfo service, ServiceStartTypeOption option) => option switch
    {
        ServiceStartTypeOption.Automatic => service.StartType == ServiceStartType.Automatic && !service.DelayedAutoStart,
        ServiceStartTypeOption.AutomaticDelayed => service.StartType == ServiceStartType.Automatic && service.DelayedAutoStart,
        ServiceStartTypeOption.Manual => service.StartType == ServiceStartType.Manual,
        ServiceStartTypeOption.Disabled => service.StartType == ServiceStartType.Disabled,
        _ => false,
    };

    public static Node? BuildDetailSheet(AppModel model, UiState ui, IReadOnlyList<ServiceInfo> services)
    {
        if (ui.ServiceDetailName is not { } name)
        {
            return null;
        }

        ServiceInfo? found = null;
        for (int i = 0; i < services.Count; i++)
        {
            if (string.Equals(services[i].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                found = services[i];
                break;
            }
        }

        if (found is null)
        {
            return null;
        }

        ServiceInfo service = found;
        var badges = new NodeList
        {
            UiKit.Badge(ServiceViewLogic.StateText(service.Status), ManagementUi.ServiceStateClass(service.Status)),
            UiKit.Badge(ManagementUi.StartTypeText(service), "group"),
        };
        if (service.IsProtected)
        {
            badges.Add(UiKit.Badge("受保护", "hung"));
        }

        Node icon = UiKit.ProcessIcon(ResolveIcon(model, service), service.DisplayName, service.Name, large: true);
        Node header = ManagementUi.SheetHeader(
            service.DisplayName,
            service.Name + (service.Pid is { } pid ? string.Create(CultureInfo.InvariantCulture, $" · PID {pid}") : " · 未运行"),
            badges,
            model.CloseServiceDetail,
            icon);

        var actions = new Div { Class = "wt-sheet-actions" };
        actions.Children.Add(UiKit.Button("启动", () => model.RequestServiceAction(service, ServiceActionKind.Start), "small", disabled: !ManagementProtection.CanStartService(service), tooltip: ManagementProtection.CanStartService(service) ? null : "仅已停止的服务可以启动", icon: WtIcons.Play));
        actions.Children.Add(UiKit.Button("停止", () => model.RequestServiceAction(service, ServiceActionKind.Stop), "danger-soft small", disabled: !ManagementProtection.CanStopService(service), tooltip: ManagementProtection.CanStopService(service) ? null : "仅运行或已暂停的服务可以停止", icon: WtIcons.Square));
        actions.Children.Add(UiKit.Button("重启", () => model.RequestServiceAction(service, ServiceActionKind.Restart), "small", disabled: !ManagementProtection.CanRestartService(service), tooltip: ManagementProtection.CanRestartService(service) ? null : "仅运行中的服务可以重启", icon: WtIcons.Refresh));
        actions.Children.Add(UiKit.Button("暂停", () => model.RequestServiceAction(service, ServiceActionKind.Pause), "small", disabled: !ManagementProtection.CanPauseService(service), tooltip: ManagementProtection.CanPauseService(service) ? null : "当前服务不支持暂停", icon: WtIcons.Pause));
        actions.Children.Add(UiKit.Button("恢复", () => model.RequestServiceAction(service, ServiceActionKind.Resume), "small", disabled: !ManagementProtection.CanResumeService(service), tooltip: ManagementProtection.CanResumeService(service) ? null : "仅已暂停的服务可以恢复", icon: WtIcons.Play));
        actions.Children.Add(UiKit.Button("复制详情", () => _ = model.CopyTextAndToastAsync(BuildDetailText(model, service), "已复制服务详情"), "ghost small", icon: WtIcons.Copy));
        actions.Children.Add(UiKit.Button(
            "删除服务",
            () => model.RequestServiceAction(service, ServiceActionKind.Delete),
            "danger-soft small",
            disabled: service.IsProtected,
            tooltip: service.IsProtected ? "受保护的系统服务不能删除" : "删除服务（需二次确认）",
            icon: WtIcons.X));

        var body = new NodeList();
        var overview = new Div { Class = "wt-sheet-section" };
        overview.Children.Add(new Text("概况") { Class = "wt-section-title" });
        var overviewGrid = new Div { Class = "wt-detail-grid" };
        overviewGrid.Children.Add(ManagementUi.DetailStat(
            "状态",
            ServiceViewLogic.StateText(service.Status),
            service.IsProtected ? "受保护" : null));
        overviewGrid.Children.Add(ManagementUi.DetailStat(
            "启动类型",
            ManagementUi.StartTypeText(service),
            "服务启动方式"));
        overviewGrid.Children.Add(ManagementUi.DetailStat(
            "PID",
            service.Pid?.ToString(CultureInfo.InvariantCulture) ?? MetricFormatter.NotAvailable,
            service.Pid is null ? "当前未运行" : null));
        overviewGrid.Children.Add(ManagementUi.DetailStat(
            "组",
            string.IsNullOrWhiteSpace(service.Group) ? MetricFormatter.NotAvailable : service.Group));
        overview.Children.Add(overviewGrid);
        body.Add(overview);

        var statusCard = new Div { Class = "wt-sheet-card" };
        statusCard.Children.Add(ManagementUi.SheetCardHead("常规", "服务配置与运行状态"));
        var kv = new Div { Class = "wt-kv-list" };
        kv.Children.Add(UiKit.Kv("服务名称", Loc.Protected(service.Name)));
        kv.Children.Add(UiKit.Kv("显示名称", Loc.Protected(service.DisplayName)));
        kv.Children.Add(UiKit.Kv("描述", Loc.Protected(service.Description)));
        kv.Children.Add(UiKit.Kv("状态", Loc.T(ServiceViewLogic.StateText(service.Status))));
        kv.Children.Add(UiKit.Kv("启动类型", ManagementUi.StartTypeText(service)));
        kv.Children.Add(UiKit.Kv("登录身份", Loc.Protected(SensitiveDisplay.Text(model, service.Account))));
        kv.Children.Add(UiKit.Kv("路径", Loc.Protected(SensitiveDisplay.Text(model, service.ImagePath)), "mono"));
        kv.Children.Add(UiKit.Kv("组", Loc.Protected(service.Group)));
        kv.Children.Add(UiKit.Kv("PID", service.Pid?.ToString(CultureInfo.InvariantCulture)));
        statusCard.Children.Add(kv);
        body.Add(statusCard);

        var startupCard = new Div { Class = "wt-sheet-card" };
        startupCard.Children.Add(ManagementUi.SheetCardHead("启动类型", "服务启动方式"));
        var startupButtons = new Div { Class = "wt-sheet-actions-inline" };
        foreach (ServiceStartTypeOption option in new[]
                 {
                     ServiceStartTypeOption.Automatic, ServiceStartTypeOption.AutomaticDelayed, ServiceStartTypeOption.Manual, ServiceStartTypeOption.Disabled,
                 })
        {
            ServiceStartTypeOption captured = option;
            string optionClass = IsCurrentStartType(service, captured) ? "small active" : "small";
            startupButtons.Children.Add(UiKit.Button(Loc.T(ManagementProtection.StartTypeOptionText(captured), "starttype"), () => model.RequestServiceStartType(service, captured), optionClass));
        }

        startupCard.Children.Add(startupButtons);
        body.Add(startupCard);

        var depsCard = new Div { Class = "wt-sheet-card" };
        depsCard.Children.Add(ManagementUi.SheetCardHead("依赖", "服务依赖关系"));
        var depsKv = new Div { Class = "wt-kv-list" };
        depsKv.Children.Add(UiKit.Kv("依赖的服务", service.Dependencies.Count == 0 ? "—" : Loc.Protected(string.Join(", ", service.Dependencies)), "mono"));
        depsKv.Children.Add(UiKit.Kv("被依赖", service.Dependents.Count == 0 ? "—" : Loc.Protected(string.Join(", ", service.Dependents)), "mono"));
        depsCard.Children.Add(depsKv);
        body.Add(depsCard);

        return ManagementUi.Sheet(model, "服务详情", header, actions, body);
    }

    private static string BuildServiceTsv(ServiceInfo service) =>
        string.Join('	',
            service.DisplayName.Length == 0 ? "—" : service.DisplayName,
            service.Name,
            Loc.T(ServiceViewLogic.StateText(service.Status)),
            ManagementUi.StartTypeText(service),
            service.Pid?.ToString(CultureInfo.InvariantCulture) ?? "—",
            service.Group ?? "—",
            service.Description ?? "—");

    private static string BuildDetailText(AppModel model, ServiceInfo service) => string.Join('\n',
        Loc.T(string.Create(CultureInfo.InvariantCulture, $"服务名称: {Loc.Data(SensitiveDisplay.Text(model, service.Name))}")),
        Loc.T(string.Create(CultureInfo.InvariantCulture, $"显示名称: {Loc.Data(SensitiveDisplay.Text(model, service.DisplayName))}")),
        Loc.T(string.Create(CultureInfo.InvariantCulture, $"状态: {Loc.T(ServiceViewLogic.StateText(service.Status))}")),
        Loc.T(string.Create(CultureInfo.InvariantCulture, $"启动类型: {ManagementUi.StartTypeText(service)}")),
        Loc.T(string.Create(CultureInfo.InvariantCulture, $"PID: {service.Pid?.ToString(CultureInfo.InvariantCulture) ?? "—"}")),
        Loc.T(string.Create(CultureInfo.InvariantCulture, $"登录身份: {Loc.Data(SensitiveDisplay.Text(model, service.Account ?? "—"))}")),
        Loc.T(string.Create(CultureInfo.InvariantCulture, $"路径: {Loc.Data(SensitiveDisplay.Text(model, service.ImagePath ?? "—"))}")),
        Loc.T(string.Create(CultureInfo.InvariantCulture, $"描述: {Loc.Data(SensitiveDisplay.Text(model, service.Description ?? "—"))}")),
        Loc.T(string.Create(CultureInfo.InvariantCulture, $"依赖: {Loc.Data(service.Dependencies.Count == 0 ? "—" : string.Join(", ", service.Dependencies))}")),
        Loc.T(string.Create(CultureInfo.InvariantCulture, $"被依赖: {Loc.Data(service.Dependents.Count == 0 ? "—" : string.Join(", ", service.Dependents))}")));
}
