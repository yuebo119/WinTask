using System;
using System.Collections.Generic;
using System.Globalization;
using AwAUI.Platform;
using AwAUI.UI;
using WinTask.Domain;
using WinTask.Engine;

namespace WinTask.UI;

/// <summary>Startup page: Run keys, Startup folders, packaged startup tasks and scheduled tasks.</summary>
public sealed class StartupPage : Component
{
    public AppModel? Model { get; set; }

    public Ref<Element>? SearchRef { get; set; }

    private static readonly TableColumnSpec[] s_columns =
    [
        new("name", "名称", 220, 132, 420, Elastic: true),
        new("publisher", "发布者", 150, 72, 260),
        new("status", "状态", 130, 72, 220),
        new("impact", "启动影响", 112, 68, 150),
        new("location", "位置/作用域", 216, 100, 320),
        new("command", "命令", 280, 124, 480),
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

    public StartupPage() => _scrollController = CreateScrollController();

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
        () => Model?.Settings.Tables.Startup ?? s_emptyWidths,
        widths => Model?.UpdateSettings(s => s.Tables.Startup = new Dictionary<string, double>(widths)));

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
        IReadOnlyList<StartupItem> all = model.StartupItems.Value;
        bool loading = model.StartupLoading.Value;
        string? error = model.StartupError.Value;
        List<StartupItem> rows = VisibleRows(model, ui);
        double? lastBios = model.Runtime.Startup?.LastBiosSeconds;

        var toolbar = new Div { Class = "wt-toolbar" };
        toolbar.Children.Add(ManagementUi.SearchBox(ui.StartupSearch, "搜索启动项、发布者或命令", model.SetStartupSearch, SearchRef, toolbar: true));
        toolbar.Children.Add(ManagementUi.Segmented(
            ("全部", ui.StartupStatusFilter == StartupStatusFilter.All, () => model.SetStartupStatusFilter(StartupStatusFilter.All)),
            ("已启用", ui.StartupStatusFilter == StartupStatusFilter.Enabled, () => model.SetStartupStatusFilter(StartupStatusFilter.Enabled)),
            ("已禁用", ui.StartupStatusFilter == StartupStatusFilter.Disabled, () => model.SetStartupStatusFilter(StartupStatusFilter.Disabled))));
        toolbar.Children.Add(ManagementUi.Segmented(
            ("全部位置", ui.StartupLocationFilter == StartupLocationFilter.All, () => model.SetStartupLocationFilter(StartupLocationFilter.All)),
            ("注册表", ui.StartupLocationFilter == StartupLocationFilter.Registry, () => model.SetStartupLocationFilter(StartupLocationFilter.Registry)),
            ("启动文件夹", ui.StartupLocationFilter == StartupLocationFilter.StartupFolder, () => model.SetStartupLocationFilter(StartupLocationFilter.StartupFolder)),
            ("应用包", ui.StartupLocationFilter == StartupLocationFilter.AppPackage, () => model.SetStartupLocationFilter(StartupLocationFilter.AppPackage)),
            ("计划任务", ui.StartupLocationFilter == StartupLocationFilter.ScheduledTask, () => model.SetStartupLocationFilter(StartupLocationFilter.ScheduledTask))));
        toolbar.Children.Add(new Div { Class = "wt-toolbar-spacer" });

        var selected = new List<StartupItem>();
        for (int i = 0; i < all.Count; i++)
        {
            if (ui.SelectedStartup.Contains(all[i].Id))
            {
                selected.Add(all[i]);
            }
        }

        bool canEnable = selected.Count > 0 && selected.Exists(item => !item.IsEnabled);
        bool canDisable = selected.Count > 0 && selected.Exists(item => item.IsEnabled);
        toolbar.Children.Add(UiKit.Button("启用", () => model.RequestStartupBatchToggle(true, selected), "ghost", disabled: !canEnable, tooltip: canEnable ? "启用选中的启动项" : "请选择已禁用的启动项", icon: WtIcons.Play, toolbar: true));
        toolbar.Children.Add(UiKit.Button("禁用", () => model.RequestStartupBatchToggle(false, selected), "danger-soft", disabled: !canDisable, tooltip: canDisable ? "禁用选中的启动项" : "请选择已启用的启动项", icon: WtIcons.Square, toolbar: true));
        toolbar.Children.Add(UiKit.IconButton(WtIcons.Refresh, () => _ = model.LoadStartupAsync(), "刷新启动项", tooltip: "刷新启动项", size: 16));
        var meta = new Div
        {
            Class = "wt-page-meta",
            Children = [new Text("上次 BIOS 所用时间：" + (lastBios is { } seconds ? seconds.ToString("0.0", CultureInfo.InvariantCulture) + " 秒" : "—"))],
        };

        ScheduleScrollRestore();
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
            Class = "wt-page wt-page-startup",
            AriaLabel = Loc.T("启动", "nav"),
            Ref = _rowTips.PageRootRef,
            OnPointerLeave = _ => _rowTips.Hide(),
            Children = [toolbar, meta, new Div { Class = "wt-card", Children = [table] }],
        };
        foreach (Node tip in hoverTips)
        {
            page.Children.Add(tip);
        }

        return page;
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

    private Node BuildTable(AppModel model, UiState ui, List<StartupItem> rows, bool loading, string? error, Dictionary<string, Ref<Element>> rowRefs, ManagementColumnResize columns, string? scrollKey, List<Node> hoverTips)
    {
        var table = new Div { Class = "wt-mt", Role = Role.Grid, AriaLabel = "启动项列表", Style = columns.BuildStyle(), Ref = columns.TableRef };
        table.Attributes["role"] = "grid";
        var header = new Div { Class = "wt-mt-head", Role = Role.Row };
        bool desc = ui.StartupSortDescending;
        header.Children.Add(ManagementUi.ResizableHeaderCell(columns, "name", "名称", "name", () => model.SetStartupSort(StartupSortKey.Name), ui.StartupSortKey == StartupSortKey.Name, desc));
        header.Children.Add(ManagementUi.ResizableHeaderCell(columns, "publisher", "发布者", "", () => model.SetStartupSort(StartupSortKey.Publisher), ui.StartupSortKey == StartupSortKey.Publisher, desc));
        header.Children.Add(ManagementUi.ResizableHeaderCell(columns, "status", "状态", "", () => model.SetStartupSort(StartupSortKey.Status), ui.StartupSortKey == StartupSortKey.Status, desc));
        header.Children.Add(ManagementUi.ResizableHeaderCell(columns, "impact", "启动影响", "", () => model.SetStartupSort(StartupSortKey.Impact), ui.StartupSortKey == StartupSortKey.Impact, desc));
        header.Children.Add(ManagementUi.ResizableHeaderCell(columns, "location", "位置/作用域", "", () => model.SetStartupSort(StartupSortKey.Location), ui.StartupSortKey == StartupSortKey.Location, desc));
        header.Children.Add(ManagementUi.ResizableHeaderCell(columns, "command", "命令", "", () => model.SetStartupSort(StartupSortKey.Command), ui.StartupSortKey == StartupSortKey.Command, desc));
        table.Children.Add(header);

        var scroll = new Div { Class = "wt-mt-scroll", ScrollController = _scrollController };
        if (loading && rows.Count == 0)
        {
            scroll.Children.Add(ManagementUi.EmptyState("正在读取启动项…", "枚举注册表 Run、启动文件夹、应用包与计划任务", "…"));
        }
        else if (!string.IsNullOrEmpty(error) && rows.Count == 0)
        {
            scroll.Children.Add(ManagementUi.EmptyState("无法读取启动项", error!, "!"));
        }
        else if (rows.Count == 0)
        {
            scroll.Children.Add(ManagementUi.EmptyState("没有匹配的启动项", "调整搜索关键词、状态或位置筛选。", "≡"));
        }
        else
        {
            _virtualRowCount = rows.Count;
            int includeIndex = -1;
            if (scrollKey is not null)
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    if (string.Equals(rows[i].Id, scrollKey, StringComparison.Ordinal))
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
                inner.Children.Add(ServicesPage.VirtualSpacer(first * ManagementVirtualizer.RowHeight));
            }

            for (int i = first; i <= last; i++)
            {
                StartupItem item = rows[i];
                bool selected = ui.SelectedStartup.Contains(item.Id);
                Div nameCell = BuildNameCell(model, item);
                var tipRef = new Ref<Element>();
                hoverTips.Add(BuildHoverTip(model, item, tipRef));
                nameCell.OnPointerEnter = e => _rowTips.Enter(tipRef, e, Root?.Clock, model.Settings.Appearance.ReduceMotion, action => Root?.RequestAfterLayout(action));
                nameCell.OnPointerMove = e => _rowTips.Move(tipRef, e);
                nameCell.OnPointerLeave = _ => _rowTips.Leave(tipRef);
                var cells = new List<Node>
                {
                    nameCell,
                    ManagementUi.Cell(string.IsNullOrWhiteSpace(item.Publisher) ? "—" : item.Publisher!, "muted", item.Publisher),
                    BuildStatusCell(model, item),
                    ManagementUi.Cell(ImpactText(model, item.Id), ImpactClass(model, item.Id), ImpactTitle(model, item.Id)),
                    BuildScopeCell(model, item),
                    ManagementUi.Cell(SensitiveDisplay.Text(model, string.IsNullOrWhiteSpace(item.Command) ? "—" : item.Command), "mono muted", SensitiveDisplay.Text(model, item.Command)),
                };
                StartupItem captured = item;
                var rowRef = new Ref<Element>();
                rowRefs[item.Id] = rowRef;
                var row = ManagementUi.Row(
                    string.Empty,
                    selected,
                    rowRef: rowRef,
                    onClick: e =>
                    {
                        bool ctrl = (e.Modifiers & KeyModifiers.Control) != 0;
                        if (ctrl)
                        {
                            model.ToggleStartupSelection(captured.Id, additive: true);
                        }
                        else
                        {
                            model.SelectOnlyStartup(captured.Id);
                        }
                    },
                    onDoubleClick: e =>
                    {
                        e.StopPropagation();
                        model.SelectOnlyStartup(captured.Id);
                        model.OpenStartupDetail(captured);
                    },
                    onRightClick: e =>
                    {
                        if (!model.Ui.Peek().SelectedStartup.Contains(captured.Id))
                        {
                            model.SelectOnlyStartup(captured.Id);
                        }

                        model.OpenContextMenu(BuildRowMenu(model, captured, e.Position.X, e.Position.Y));
                    },
                    cells: cells,
                    ariaLabel: item.Name + (Loc.IsEnglish ? ", " : "，") + Loc.T(StartupViewLogic.StatusText(item)) + (Loc.IsEnglish ? ", " : "，") + Loc.T(StartupViewLogic.LocationScopeText(item)));
                inner.Children.Add(row);
            }

            int trailing = rows.Count - 1 - last;
            if (trailing > 0)
            {
                inner.Children.Add(ServicesPage.VirtualSpacer(trailing * ManagementVirtualizer.RowHeight));
            }

            scroll.Children.Add(inner);
        }

        table.Children.Add(scroll);
        return table;
    }

    internal static ImageSource? ResolveIcon(AppModel model, StartupItem item)
    {
        string? path = ManagementIconPath.Resolve(item.TargetPath, item.Command);
        return ManagementUi.IsIconPath(path)
            ? model.Icons.GetOrRequestByPath("startup|" + item.Id, item.Name, path)
            : null;
    }

    private static Div BuildHoverTip(AppModel model, StartupItem item, Ref<Element> tipRef)
    {
        var fields = new List<ManagementUi.HoverField>
        {
            new("状态", Loc.T(StartupViewLogic.StatusText(item))),
            new("作用域", Loc.T(StartupViewLogic.LocationScopeText(item))),
            new("启动影响", Loc.T(ImpactText(model, item.Id))),
        };
        if (item.RequiresAdmin)
        {
            fields.Add(new("所需权限", Loc.T("管理员（按次 UAC）")));
        }

        if (!string.IsNullOrWhiteSpace(item.Signature))
        {
            fields.Add(new("签名", Loc.T(item.Signature!)));
        }

        fields.Add(new("命令", SensitiveDisplay.Text(model, string.IsNullOrWhiteSpace(item.Command) ? "—" : item.Command), Mono: true));
        string? subtitle = string.IsNullOrWhiteSpace(item.Publisher) ? null : item.Publisher;
        string? note = item.IsInvalid ? "目标文件不存在或快捷方式无法解析，此启动项可能已失效。" : null;
        return ManagementUi.HoverTip(tipRef, item.Name, subtitle, fields, note);
    }

    private static Div BuildNameCell(AppModel model, StartupItem item)
    {
        var cell = new Div { Class = "wt-mt-cell name" };
        cell.Attributes["role"] = "gridcell";
        cell.Children.Add(UiKit.ProcessIcon(ResolveIcon(model, item), item.Name, item.Id));
        var text = new Div { Class = "wt-mt-name-text" };
        text.Children.Add(new Text(Loc.Protected(item.Name)) { Class = "wt-mt-name" });
        if (item.IsInvalid)
        {
            text.Children.Add(new Text("已失效") { Class = "wt-mt-sub wt-mt-invalid" });
        }
        else if (item.RequiresAdmin)
        {
            text.Children.Add(new Text("需管理员权限") { Class = "wt-mt-sub" });
        }

        cell.Children.Add(text);
        return cell;
    }

    private static Node BuildStatusCell(AppModel model, StartupItem item)
    {
        var cell = new Div { Class = "wt-mt-cell wt-mt-status-cell" };
        cell.Attributes["role"] = "gridcell";
        var toggle = new Div
        {
            Class = "wt-switch" + (item.IsEnabled ? " on" : string.Empty),
            Role = Role.Switch,
            TabIndex = 0,
            AriaLabel = (item.IsEnabled ? "禁用 " : "启用 ") + item.Name,
            Children = [new Div { Class = "wt-switch-knob" }],
        };
        toggle.Attributes["aria-checked"] = item.IsEnabled ? "true" : "false";
        StartupItem captured = item;
        toggle.OnClick = e =>
        {
            e.StopPropagation();
            model.RequestToggleStartup(captured);
        };
        cell.Children.Add(toggle);
        cell.Children.Add(new Span(item.IsEnabled ? "已启用" : "已禁用") { Class = "wt-mt-switch-text" });
        return cell;
    }

    private static Node BuildScopeCell(AppModel model, StartupItem item)
    {
        var cell = new Div { Class = "wt-mt-cell" };
        cell.Attributes["role"] = "gridcell";
        cell.Attributes["title"] = Loc.T(StartupViewLogic.LocationScopeText(item))
            + (string.IsNullOrEmpty(item.LocationDetail) ? string.Empty : " · " + Loc.Protected(SensitiveDisplay.Text(model, item.LocationDetail)));
        cell.Children.Add(new Text(StartupViewLogic.LocationScopeText(item)) { Class = "wt-mt-scope" });
        if (item.RequiresAdmin)
        {
            cell.Children.Add(new Span("需管理员") { Class = "wt-mini-badge" });
        }

        return cell;
    }

    public static ContextMenuModel BuildRowMenu(AppModel model, StartupItem item, double x, double y)
    {
        var items = new List<ContextMenuItem>
        {
            new("详情", Invoke: () => model.OpenStartupDetail(item)),
            new(
                item.IsEnabled ? "禁用" : "启用",
                Destructive: item.IsEnabled,
                Invoke: () => model.RequestToggleStartup(item)),
            new(string.Empty, IsSeparator: true),
        };
        if (!string.IsNullOrWhiteSpace(item.TargetPath) && !item.IsInvalid)
        {
            items.Add(new ContextMenuItem("打开文件位置", Invoke: () => _ = model.OpenFileLocationAsync(item.TargetPath!)));
        }

        items.Add(new ContextMenuItem("复制命令", Invoke: () => _ = model.CopyTextAndToastAsync(SensitiveDisplay.Text(model, item.Command), "已复制启动命令")));
        if (item.Location != StartupLocationKind.AppPackage)
        {
            items.Add(new ContextMenuItem(string.Empty, IsSeparator: true));
            items.Add(new ContextMenuItem("删除启动项", Destructive: true, Invoke: () => model.RequestDeleteStartup(item)));
        }

        return new ContextMenuModel(items, x, y);
    }

    public static Node? BuildDetailSheet(AppModel model, UiState ui, IReadOnlyList<StartupItem> items)
    {
        if (ui.StartupDetailId is not { } id)
        {
            return null;
        }

        StartupItem? found = null;
        for (int i = 0; i < items.Count; i++)
        {
            if (string.Equals(items[i].Id, id, StringComparison.Ordinal))
            {
                found = items[i];
                break;
            }
        }

        if (found is null)
        {
            return null;
        }

        StartupItem item = found;
        var badges = new NodeList
        {
            UiKit.Badge(item.IsEnabled ? "已启用" : "已禁用", item.IsEnabled ? "efficiency" : string.Empty),
        };
        if (item.IsInvalid)
        {
            badges.Add(UiKit.Badge("已失效", "hung"));
        }

        if (item.RequiresAdmin)
        {
            badges.Add(UiKit.Badge("需管理员权限", "suspended"));
        }

        Node icon = UiKit.ProcessIcon(ResolveIcon(model, item), item.Name, item.Id, large: true);
        string subtitle = "启动项 · " + StartupViewLogic.LocationScopeText(item)
            + (string.IsNullOrWhiteSpace(item.Publisher) ? string.Empty : " · " + Loc.Data(item.Publisher));
        Node header = ManagementUi.SheetHeader(
            Loc.Protected(item.Name),
            Loc.T(subtitle),
            badges,
            model.CloseStartupDetail,
            icon);

        var actions = new Div { Class = "wt-sheet-actions" };
        actions.Children.Add(UiKit.Button(
            item.IsEnabled ? "禁用" : "启用",
            () => model.RequestToggleStartup(item),
            item.IsEnabled ? "danger-soft small" : "small",
            icon: item.IsEnabled ? WtIcons.Square : WtIcons.Play));
        actions.Children.Add(UiKit.Button(
            "打开文件位置",
            () => _ = model.OpenFileLocationAsync(item.TargetPath),
            "small",
            disabled: string.IsNullOrWhiteSpace(item.TargetPath) || item.IsInvalid,
            tooltip: string.IsNullOrWhiteSpace(item.TargetPath) || item.IsInvalid ? "目标文件不存在" : null,
            icon: WtIcons.Folder));
        actions.Children.Add(UiKit.Button("复制命令", () => _ = model.CopyTextAndToastAsync(SensitiveDisplay.Text(model, item.Command), "已复制启动命令"), "ghost small", icon: WtIcons.Copy));
        actions.Children.Add(UiKit.Button("删除启动项", () => model.RequestDeleteStartup(item), "danger-soft small", disabled: item.Location == StartupLocationKind.AppPackage, tooltip: item.Location == StartupLocationKind.AppPackage ? "应用包启动项只能禁用" : null, icon: WtIcons.X));

        var body = new NodeList();
        if (item.IsInvalid)
        {
            body.Add(new Div
            {
                Class = "wt-notice-box wt-notice-warning",
                Children = [new Text("目标文件不存在或快捷方式无法解析，此启动项可能已失效。")],
            });
        }

        var overview = new Div { Class = "wt-sheet-section" };
        overview.Children.Add(new Text("概况") { Class = "wt-section-title" });
        var overviewGrid = new Div { Class = "wt-detail-grid" };
        overviewGrid.Children.Add(ManagementUi.DetailStat(
            "状态",
            item.IsEnabled ? "已启用" : "已禁用",
            item.IsInvalid ? "已失效" : null));
        overviewGrid.Children.Add(ManagementUi.DetailStat(
            "启动影响",
            ImpactText(model, item.Id)));
        overviewGrid.Children.Add(ManagementUi.DetailStat(
            "所需权限",
            item.RequiresAdmin ? "管理员（按次 UAC）" : "标准权限"));
        overviewGrid.Children.Add(ManagementUi.DetailStat(
            "位置",
            StartupViewLogic.LocationKindText(item.Location),
            StartupViewLogic.LocationScopeText(item)));
        overview.Children.Add(overviewGrid);
        body.Add(overview);

        var identity = new Div { Class = "wt-sheet-card" };
        identity.Children.Add(ManagementUi.SheetCardHead("启动项", "配置与状态"));
        var kv = new Div { Class = "wt-kv-list" };
        kv.Children.Add(UiKit.Kv("名称", Loc.Protected(item.Name)));
        kv.Children.Add(UiKit.Kv("发布者", Loc.Protected(item.Publisher)));
        kv.Children.Add(UiKit.Kv("签名", Loc.T(item.Signature ?? "—")));
        kv.Children.Add(UiKit.Kv("状态", Loc.T(item.IsEnabled ? "已启用" : "已禁用")));
        kv.Children.Add(UiKit.Kv("位置", Loc.T(StartupViewLogic.LocationKindText(item.Location))));
        kv.Children.Add(UiKit.Kv("作用域", Loc.T(StartupViewLogic.LocationScopeText(item))));
        kv.Children.Add(UiKit.Kv("所需权限", Loc.T(item.RequiresAdmin ? "管理员（按次 UAC）" : "标准权限")));
        kv.Children.Add(UiKit.Kv("启动影响", ImpactDetailText(model, item.Id)));
        identity.Children.Add(kv);
        body.Add(identity);

        var commandCard = new Div { Class = "wt-sheet-card" };
        commandCard.Children.Add(ManagementUi.SheetCardHead("位置与命令", "启动来源与命令"));
        var commandKv = new Div { Class = "wt-kv-list" };
        commandKv.Children.Add(UiKit.Kv("位置详情", Loc.Protected(SensitiveDisplay.Text(model, item.LocationDetail)), "mono"));
        commandKv.Children.Add(UiKit.Kv("注册表路径", Loc.Protected(SensitiveDisplay.Text(model, item.RegistryPath is null ? null : item.RegistryHive + "\\" + item.RegistryPath)), "mono"));
        commandKv.Children.Add(UiKit.Kv("值名称", Loc.Protected(item.ValueName), "mono"));
        commandKv.Children.Add(UiKit.Kv("快捷方式/文件", Loc.Protected(SensitiveDisplay.Text(model, item.FilePath)), "mono"));
        commandKv.Children.Add(UiKit.Kv("计划任务", Loc.Protected(SensitiveDisplay.Text(model, item.TaskPath)), "mono"));
        commandKv.Children.Add(UiKit.Kv("应用包", Loc.Protected(item.PackageFamilyName), "mono"));
        commandKv.Children.Add(UiKit.Kv("命令", Loc.Protected(SensitiveDisplay.Text(model, item.Command)), "mono"));
        commandKv.Children.Add(UiKit.Kv("可执行文件", Loc.Protected(SensitiveDisplay.Text(model, item.TargetPath)), "mono"));
        commandCard.Children.Add(commandKv);
        body.Add(commandCard);

        return ManagementUi.Sheet(model, "启动项详情", header, actions, body);
    }

    internal static List<StartupItem> VisibleRows(AppModel model, UiState ui) =>
        StartupViewLogic.Filter(
            model.StartupItems.Peek(),
            ui.StartupSearch,
            ui.StartupStatusFilter,
            ui.StartupLocationFilter,
            ui.StartupSortKey,
            ui.StartupSortDescending,
            id => FindImpact(model, id)?.Level ?? StartupImpactLevel.Unknown);

    internal static StartupImpact? FindImpact(AppModel model, string itemId)
    {
        IReadOnlyList<StartupImpact> impacts = model.StartupImpactState.Value;
        for (int i = 0; i < impacts.Count; i++)
        {
            if (string.Equals(impacts[i].ItemId, itemId, StringComparison.Ordinal))
            {
                return impacts[i];
            }
        }

        return null;
    }

    internal static string ImpactLevelText(StartupImpactLevel level) => level switch
    {
        StartupImpactLevel.High => "高",
        StartupImpactLevel.Medium => "中",
        StartupImpactLevel.Low => "低",
        _ => MetricFormatter.NotAvailable,
    };

    private static string ImpactText(AppModel model, string itemId)
    {
        StartupImpact? impact = FindImpact(model, itemId);
        if (impact is null)
        {
            return model.StartupImpactLoading.Value ? "评估中…" : MetricFormatter.NotAvailable;
        }

        return ImpactLevelText(impact.Level);
    }

    private static string ImpactClass(AppModel model, string itemId)
    {
        StartupImpact? impact = FindImpact(model, itemId);
        return impact is { HasData: true } ? "impact-" + impact.Level.ToString().ToLowerInvariant() : "muted";
    }

    private static string ImpactTitle(AppModel model, string itemId)
    {
        StartupImpact? impact = FindImpact(model, itemId);
        if (impact?.Evidence is { Length: > 0 } evidence)
        {
            return evidence;
        }

        return model.StartupImpactError.Value ?? "暂无登录后 0–120 秒历史样本";
    }

    private static string ImpactDetailText(AppModel model, string itemId)
    {
        StartupImpact? impact = FindImpact(model, itemId);
        if (impact is null)
        {
            return model.StartupImpactError.Value ?? (model.StartupImpactLoading.Value ? "正在评估登录时间线…" : MetricFormatter.NotAvailable);
        }

        string level = ImpactLevelText(impact.Level);
        if (impact is { HasData: true, Evidence: { Length: > 0 } evidence })
        {
            return level + " · " + evidence;
        }

        return impact.Evidence ?? level;
    }
}
