using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using AwAUI;
using AwAUI.Svg;
using AwAUI.UI;
using WinTask.Domain;
using WinTask.Engine;
using AppTheme = WinTask.Domain.AppTheme;

namespace WinTask.UI;

public sealed record PaletteItem(string Group, string Title, string Kind, Action Invoke);

/// <summary>Menus, command palette, settings dialog, dialogs, sheet overlays and toast rendering.</summary>
public static partial class Overlays
{
    public static List<ContextMenuItem> BuildColumnPickerItems(AppModel model)
    {
        UiState ui = model.Ui.Peek();
        var items = new List<ContextMenuItem>();
        foreach (ProcessColumnKey key in ProcessRow.AllColumns)
        {
            bool isName = key == ProcessColumnKey.Name;
            bool visible = isName || !ui.HiddenColumns.Contains(key);
            ProcessColumnKey captured = key;
            items.Add(new ContextMenuItem(
                ProcessColumnLayout.Title(key),
                Checked: visible,
                Disabled: isName,
                DisabledReason: isName ? "名称列固定显示" : null,
                Invoke: isName ? null : () => model.ToggleColumn(captured)));
        }

        items.Add(new ContextMenuItem(string.Empty, IsSeparator: true));
        items.Add(new ContextMenuItem("恢复默认列", Invoke: model.ResetColumns));
        return items;
    }

    // ---- context menus ----

    public static Node BuildContextMenu(AppModel model, ContextMenuModel menu) =>
        new ContextMenuView { Model = model, Menu = menu };

    /// <summary>
    /// Context menu host that measures itself after layout and flips/shifts inside the window bounds,
    /// so menus opened near the bottom or right edge grow upward/leftward instead of clipping.
    /// </summary>
    private sealed class ContextMenuView : Component
    {
        private const double Margin = 8;
        private readonly Ref<Element> _menuRef = new();
        private IReadOnlyList<ContextMenuItem>? _lastItems;
        private double _sourceX;
        private double _sourceY;
        private double _left;
        private double _top;
        private bool _positioned;

        public AppModel? Model { get; set; }

        public ContextMenuModel? Menu { get; set; }

        protected override Node Build()
        {
            AppModel? model = Model;
            ContextMenuModel? menu = Menu;
            if (model is null || menu is null)
            {
                return new Div();
            }

            Loc.Use(model.Settings.Language.Preference);
            if (!ReferenceEquals(_lastItems, menu.Items) || Math.Abs(_sourceX - menu.X) > 0.5 || Math.Abs(_sourceY - menu.Y) > 0.5)
            {
                _lastItems = menu.Items;
                _sourceX = menu.X;
                _sourceY = menu.Y;
                _positioned = false;
            }

            double left = _positioned ? _left : Math.Max(Margin, menu.X);
            double top = _positioned ? _top : Math.Max(Margin, menu.Y);
            var container = new Div
            {
                Class = "wt-menu",
                Ref = _menuRef,
                Role = Role.Menu,
                AriaLabel = menu.Title ?? "上下文菜单",
                Style = string.Create(CultureInfo.InvariantCulture, $"left:{left:0.#}px;top:{top:0.#}px;"),
            };
            if (!string.IsNullOrEmpty(menu.Title))
            {
                container.Children.Add(new Text(menu.Title!) { Class = "wt-menu-title" });
            }

            BuildMenuItems(container, model, menu.Items, model.CloseMenus);
            Root?.RequestAfterLayout(AdjustPosition);
            return Loc.Apply(container);
        }

        private void AdjustPosition()
        {
            if (_menuRef.Current is not { } menu || Root?.RootElement is not { } root)
            {
                return;
            }

            Rect viewport = root.GetBoundingClientRect();
            Rect rect = menu.GetBoundingClientRect();
            double width = rect.Width;
            double height = rect.Height;
            double left = _sourceX;
            double top = _sourceY;
            if (left + width > viewport.Width - Margin)
            {
                left = viewport.Width - Margin - width;
            }

            if (left < Margin)
            {
                left = Margin;
            }

            if (top + height > viewport.Height - Margin)
            {
                double above = _sourceY - height - 2;
                top = above >= Margin ? above : viewport.Height - Margin - height;
            }

            if (top < Margin)
            {
                top = Margin;
            }

            _left = left;
            _top = top;
            _positioned = true;
            menu.SetStyleOverride("left", left.ToString("0.#", CultureInfo.InvariantCulture) + "px");
            menu.SetStyleOverride("top", top.ToString("0.#", CultureInfo.InvariantCulture) + "px");
        }
    }

    private static void BuildMenuItems(Div container, AppModel model, IReadOnlyList<ContextMenuItem> items, Action? beforeInvoke)
    {
        for (int i = 0; i < items.Count; i++)
        {
            ContextMenuItem item = items[i];
            if (item.IsSeparator)
            {
                container.Children.Add(new Div { Class = "wt-menu-sep" });
                continue;
            }

            if (item.Children is { Count: > 0 } children)
            {
                container.Children.Add(new Text(item.Label) { Class = "wt-menu-title" });
                var group = new Div { Class = "wt-menu-group" };
                BuildMenuItems(group, model, children, beforeInvoke);
                container.Children.Add(group);
                continue;
            }

            var row = new Div
            {
                Class = "wt-menu-item" + (item.Disabled ? " disabled" : string.Empty) + (item.Destructive ? " destructive" : string.Empty),
                Role = Role.MenuItem,
                TabIndex = item.Disabled ? -1 : 0,
            };
            if (item.Checked)
            {
                row.Children.Add(UiKit.Icon(WtIcons.Check, 14, "wt-menu-check"));
            }
            else
            {
                row.Children.Add(new Div { Class = "wt-menu-check-space" });
            }

            row.Children.Add(new Text(item.Label));
            if (!string.IsNullOrEmpty(item.Shortcut))
            {
                row.Children.Add(new Span(item.Shortcut!) { Class = "wt-menu-shortcut" });
            }

            if (item.Disabled)
            {
                row.Attributes["aria-disabled"] = "true";
                if (!string.IsNullOrEmpty(item.DisabledReason))
                {
                    row.Attributes["title"] = item.DisabledReason;
                }
            }

            ContextMenuItem captured = item;
            if (!item.Disabled && item.Invoke is not null)
            {
                row.OnClick = e =>
                {
                    e.StopPropagation();
                    beforeInvoke?.Invoke();
                    captured.Invoke?.Invoke();
                };
            }

            container.Children.Add(row);
        }
    }

    public static Node BuildAppMenu(AppModel model)
    {
        UiState ui = model.Ui.Peek();
        AppSettings settings = model.Settings;
        var items = new List<ContextMenuItem>
        {
            new("命令面板", "Ctrl+K", Invoke: model.OpenPalette),
            new("运行新任务…", Invoke: model.OpenNewTask),
            new("文件占用查询…", Invoke: () => model.OpenFileOccupancy()),
            new("拾取屏幕窗口…", Invoke: () => _ = model.StartWindowPickerAsync()),
            new(string.Empty, IsSeparator: true),
            new("视图：应用", Checked: ui.ViewMode == ProcessViewMode.Apps, Invoke: () => model.SetViewMode(ProcessViewMode.Apps)),
            new("视图：树", Checked: ui.ViewMode == ProcessViewMode.Tree, Invoke: () => model.SetViewMode(ProcessViewMode.Tree)),
            new("视图：列表", Checked: ui.ViewMode == ProcessViewMode.List, Invoke: () => model.SetViewMode(ProcessViewMode.List)),
            new("行密度：舒适 (32)", Checked: settings.Appearance.Density == RowDensity.Comfortable, Invoke: () => model.UpdateSettings(s => s.Appearance.Density = RowDensity.Comfortable)),
            new("行密度：紧凑 (28)", Checked: settings.Appearance.Density == RowDensity.Compact, Invoke: () => model.UpdateSettings(s => s.Appearance.Density = RowDensity.Compact)),
            new("列显示…", Invoke: model.OpenColumnDialog),
            new("自动宽度", Invoke: model.AutoFitAllColumns),
            new("资源值：" + (ui.ResourceMode == ResourceDisplayMode.Percent ? "百分比" : "实际值"), Invoke: () => model.SetResourceDisplayMode(ui.ResourceMode == ResourceDisplayMode.Percent ? ResourceDisplayMode.Actual : ResourceDisplayMode.Percent)),
            new(string.Empty, IsSeparator: true),
            new("刷新间隔：0.5 秒", Checked: ui.IntervalSeconds == 0.5, Invoke: () => model.SetInterval(0.5)),
            new("刷新间隔：1 秒", Checked: ui.IntervalSeconds == 1, Invoke: () => model.SetInterval(1)),
            new("刷新间隔：2 秒", Checked: ui.IntervalSeconds == 2, Invoke: () => model.SetInterval(2)),
            new("刷新间隔：5 秒", Checked: ui.IntervalSeconds == 5, Invoke: () => model.SetInterval(5)),
            new("暂停刷新", "Space", Checked: ui.Paused, Invoke: model.TogglePause),
            new(string.Empty, IsSeparator: true),
            new("主题：浅色", Checked: settings.Appearance.Theme == AppTheme.Light, Invoke: () => model.UpdateSettings(s => s.Appearance.Theme = AppTheme.Light)),
            new("主题：深色", Checked: settings.Appearance.Theme == AppTheme.Dark, Invoke: () => model.UpdateSettings(s => s.Appearance.Theme = AppTheme.Dark)),
            new("主题：跟随系统", Checked: settings.Appearance.Theme == AppTheme.System, Invoke: () => model.UpdateSettings(s => s.Appearance.Theme = AppTheme.System)),
            new("状态栏显示", Checked: settings.Appearance.ShowStatusBar, Invoke: () => model.UpdateSettings(s => s.Appearance.ShowStatusBar = !s.Appearance.ShowStatusBar)),
            new("经典菜单栏", Checked: settings.Appearance.ShowClassicMenuBar, Invoke: () => model.UpdateSettings(s => s.Appearance.ShowClassicMenuBar = !s.Appearance.ShowClassicMenuBar)),
            new("减少动效", Checked: settings.Appearance.ReduceMotion, Invoke: () => model.UpdateSettings(s => s.Appearance.ReduceMotion = !s.Appearance.ReduceMotion)),
            new(string.Empty, IsSeparator: true),
            new("设置…", "Ctrl+,", Invoke: () => model.OpenSettings()),
            new("快捷键", "Ctrl+/", Invoke: model.OpenShortcuts),
            new("诊断日志", Invoke: () => _ = model.CopyTextAndToastAsync(model.Runtime.Meters.FormatDiagnostics(), "已复制脱敏诊断信息")),
            new("关于", Invoke: () => model.OpenSettings("about")),
            new(string.Empty, IsSeparator: true),
            new("退出", Invoke: () => model.RequestExit?.Invoke()),
        };

        var menu = new Div { Class = "wt-menu wt-appmenu", Role = Role.Menu, AriaLabel = "应用菜单" };
        BuildMenuItems(menu, model, items, model.CloseMenus);
        return menu;
    }

    public static Node? BuildClassicMenuBar(AppModel model, UiState ui)
    {
        if (!model.Settings.Appearance.ShowClassicMenuBar)
        {
            return null;
        }

        var bar = new Div { Class = "wt-menubar", Role = Role.MenuBar, AriaLabel = "经典菜单栏" };
        AddClassicTrigger(bar, model, ui, "file", "文件(F)");
        AddClassicTrigger(bar, model, ui, "options", "选项(O)");
        AddClassicTrigger(bar, model, ui, "view", "查看(V)");
        AddClassicTrigger(bar, model, ui, "help", "帮助(H)");

        if (ui.ClassicMenu is not null)
        {
            List<ContextMenuItem> items = ClassicMenuItems(model, ui.ClassicMenu);
            var popup = new Div { Class = "wt-menu wt-classic-menu", Role = Role.Menu };
            BuildMenuItems(popup, model, items, model.CloseMenus);
            bar.Children.Add(popup);
        }

        return bar;
    }

    private static void AddClassicTrigger(Div bar, AppModel model, UiState ui, string key, string label)
    {
        var trigger = new Div
        {
            Class = "wt-menu-trigger" + (ui.ClassicMenu == key ? " open" : string.Empty),
            Role = Role.MenuItem,
            TabIndex = 0,
            AriaLabel = label,
            Children = [new Text(label)],
        };
        trigger.OnClick = e =>
        {
            e.StopPropagation();
            model.OpenClassicMenu(key);
        };
        bar.Children.Add(trigger);
    }

    private static List<ContextMenuItem> ClassicMenuItems(AppModel model, string menu)
    {
        UiState ui = model.Ui.Peek();
        AppSettings settings = model.Settings;
        return menu switch
        {
            "file" =>
            [
                new ContextMenuItem("运行新任务…", Invoke: model.OpenNewTask),
                new ContextMenuItem("文件占用查询…", Invoke: () => model.OpenFileOccupancy()),
                new ContextMenuItem(string.Empty, IsSeparator: true),
                new ContextMenuItem("退出", Invoke: () => model.RequestExit?.Invoke()),
            ],
            "options" =>
            [
                new ContextMenuItem("始终置顶", Checked: settings.Startup.AlwaysOnTop, Invoke: () => model.UpdateSettings(s => s.Startup.AlwaysOnTop = !s.Startup.AlwaysOnTop)),
                new ContextMenuItem("刷新间隔：0.5 秒", Checked: ui.IntervalSeconds == 0.5, Invoke: () => model.SetInterval(0.5)),
                new ContextMenuItem("刷新间隔：1 秒", Checked: ui.IntervalSeconds == 1, Invoke: () => model.SetInterval(1)),
                new ContextMenuItem("刷新间隔：2 秒", Checked: ui.IntervalSeconds == 2, Invoke: () => model.SetInterval(2)),
                new ContextMenuItem("刷新间隔：5 秒", Checked: ui.IntervalSeconds == 5, Invoke: () => model.SetInterval(5)),
                new ContextMenuItem("暂停刷新", Checked: ui.Paused, Invoke: model.TogglePause),
                new ContextMenuItem(string.Empty, IsSeparator: true),
                new ContextMenuItem("设置…", Invoke: () => model.OpenSettings()),
            ],
            "view" =>
            [
                new ContextMenuItem("进程视图：应用", Checked: ui.ViewMode == ProcessViewMode.Apps, Invoke: () => model.SetViewMode(ProcessViewMode.Apps)),
                new ContextMenuItem("进程视图：树", Checked: ui.ViewMode == ProcessViewMode.Tree, Invoke: () => model.SetViewMode(ProcessViewMode.Tree)),
                new ContextMenuItem("进程视图：列表", Checked: ui.ViewMode == ProcessViewMode.List, Invoke: () => model.SetViewMode(ProcessViewMode.List)),
                new ContextMenuItem("显示列…", Invoke: model.OpenColumnDialog),
                new ContextMenuItem("自动宽度", Invoke: model.AutoFitAllColumns),
                new ContextMenuItem("恢复默认列", Invoke: model.ResetColumns),
                new ContextMenuItem(string.Empty, IsSeparator: true),
                new ContextMenuItem("状态栏显示", Checked: settings.Appearance.ShowStatusBar, Invoke: () => model.UpdateSettings(s => s.Appearance.ShowStatusBar = !s.Appearance.ShowStatusBar)),
                new ContextMenuItem("经典菜单栏", Checked: settings.Appearance.ShowClassicMenuBar, Invoke: () => model.UpdateSettings(s => s.Appearance.ShowClassicMenuBar = !s.Appearance.ShowClassicMenuBar)),
            ],
            _ =>
            [
                new ContextMenuItem("快捷键", Invoke: model.OpenShortcuts),
                new ContextMenuItem("诊断日志", Invoke: () => _ = model.CopyTextAndToastAsync(model.Runtime.Meters.FormatDiagnostics(), "已复制脱敏诊断信息")),
                new ContextMenuItem(string.Empty, IsSeparator: true),
                new ContextMenuItem("关于", Invoke: () => model.OpenSettings("about")),
            ],
        };
    }

    // ---- command palette ----

    public static List<PaletteItem> BuildPaletteItems(AppModel model, SnapshotView snapshot, UiState ui)
    {
        string query = ui.PaletteQuery.Trim();
        bool Matches(string text, string? extra = null) =>
            query.Length == 0
            || text.Contains(query, StringComparison.OrdinalIgnoreCase)
            || (extra is not null && extra.Contains(query, StringComparison.OrdinalIgnoreCase))
            || Loc.Translate(text).Contains(query, StringComparison.OrdinalIgnoreCase)
            || (extra is not null && Loc.Translate(extra).Contains(query, StringComparison.OrdinalIgnoreCase));

        var items = new List<PaletteItem>();
        AddPage(items, model, ui, AppPage.Processes, "进程", Matches);
        AddPage(items, model, ui, AppPage.Performance, "性能", Matches);
        AddPage(items, model, ui, AppPage.Services, "服务", Matches);
        AddPage(items, model, ui, AppPage.Startup, "启动", Matches);
        AddPage(items, model, ui, AppPage.Connections, "连接", Matches);
        AddPage(items, model, ui, AppPage.History, "历史", Matches);

        if (Matches("运行新任务", "launch run"))
        {
            items.Add(new PaletteItem("操作", "运行新任务…", "操作", model.OpenNewTask));
        }

        if (Matches("文件占用", "handle occupancy lock"))
        {
            items.Add(new PaletteItem("操作", "文件占用查询…", "操作", () => model.OpenFileOccupancy()));
        }

        if (Matches("拾取窗口", "pick window crosshair"))
        {
            items.Add(new PaletteItem("操作", "拾取屏幕窗口定位进程", "操作", () => _ = model.StartWindowPickerAsync()));
        }

        if (Matches("列显示", "columns"))
        {
            items.Add(new PaletteItem("操作", "选择显示列…", "操作", model.OpenColumnDialog));
        }

        if (Matches("打开服务", "services.msc"))
        {
            items.Add(new PaletteItem("操作", "打开服务管理器", "操作", model.OpenServicesConsole));
        }

        if (Matches(ui.Paused ? "继续刷新" : "暂停刷新", "pause"))
        {
            items.Add(new PaletteItem("操作", ui.Paused ? "继续刷新" : "暂停刷新", "操作", model.TogglePause));
        }

        if (Matches("立即刷新", "refresh"))
        {
            items.Add(new PaletteItem("操作", "立即刷新", "操作", model.ForceRefresh));
        }

        if (Matches("打开设置", "settings"))
        {
            items.Add(new PaletteItem("操作", "打开设置", "操作", () => model.OpenSettings()));
        }

        if (Matches("快捷键", "keyboard"))
        {
            items.Add(new PaletteItem("操作", "查看快捷键", "操作", model.OpenShortcuts));
        }

        if (Matches("检查更新", "update"))
        {
            items.Add(new PaletteItem("操作", "检查更新（GitHub Releases）", "操作", () => _ = model.CheckForUpdatesAsync()));
        }

        if (Matches("打开资源监视器", "resmon"))
        {
            items.Add(new PaletteItem("操作", "打开资源监视器", "操作", model.OpenResourceMonitor));
        }

        if (Matches("硬件详情", "hardware"))
        {
            items.Add(new PaletteItem("操作", "打开硬件详情", "操作", () => _ = model.OpenHardwareSheetAsync()));
        }

        string[] categories = ["外观", "进程", "启动与后台", "组件", "刷新", "权限", "语言", "关于"];
        string[] categoryKeys = ["appearance", "process", "startup", "components", "refresh", "permission", "language", "about"];
        for (int i = 0; i < categories.Length; i++)
        {
            string key = categoryKeys[i];
            if (Matches("设置：" + categories[i], categories[i]))
            {
                items.Add(new PaletteItem("设置", "设置：" + categories[i], "设置", () => model.OpenSettings(key)));
            }
        }

        List<PerformanceResource> resources = PerformancePage.BuildResources(model, snapshot);
        for (int i = 0; i < resources.Count; i++)
        {
            PerformanceResource resource = resources[i];
            if (Matches(resource.Title, resource.Subtitle))
            {
                PerformanceResource captured = resource;
                string title = captured.Title + "（性能）";
                items.Add(new PaletteItem("性能资源", title, "资源", () =>
                {
                    model.SetPage(AppPage.Performance);
                    model.SelectResource(captured.Index);
                }));
            }
        }

        int processMatches = 0;
        ProcessRowCollection rows = snapshot.Rows;
        for (int i = 0; i < rows.Length && processMatches < 16; i++)
        {
            ProcessRowView row = rows[i];
            string pidText = row.Pid.ToString(CultureInfo.InvariantCulture);
            if (query.Length > 0 && !(row.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || pidText.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (row.Path?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
                || (row.GroupName?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)))
            {
                continue;
            }

            ProcessRow captured = row.ToRow();
            string title = captured.Name + string.Create(CultureInfo.InvariantCulture, $" (PID {captured.Pid})");
            items.Add(new PaletteItem("进程", title, "进程", () =>
            {
                model.SetPage(AppPage.Processes);
                model.OpenDetail(captured);
            }));
            processMatches++;
        }

        return items;
    }

    private static void AddPage(List<PaletteItem> items, AppModel model, UiState ui, AppPage page, string title, Func<string, string?, bool> matches)
    {
        if (matches("切换到" + title, page == ui.Page ? "current" : null))
        {
            AppPage captured = page;
            items.Add(new PaletteItem("页面", "切换到" + title, "页面", () => model.SetPage(captured)));
        }
    }

    public static Node BuildPalette(AppModel model, UiState ui, SnapshotView snapshot, Ref<Element>? inputRef, bool animateIn = false)
    {
        List<PaletteItem> items = BuildPaletteItems(model, snapshot, ui);
        int activeIndex = items.Count == 0 ? 0 : Math.Clamp(ui.PaletteIndex, 0, items.Count - 1);
        var list = new Div { Class = "wt-palette-list" };
        string? lastGroup = null;
        for (int i = 0; i < items.Count; i++)
        {
            PaletteItem item = items[i];
            if (!string.Equals(lastGroup, item.Group, StringComparison.Ordinal))
            {
                lastGroup = item.Group;
                list.Children.Add(new Text(item.Group) { Class = "wt-palette-group" });
            }

            int capturedIndex = i;
            PaletteItem capturedItem = item;
            var row = new Div
            {
                Class = "wt-palette-item" + (i == activeIndex ? " active" : string.Empty),
                Role = Role.MenuItem,
                TabIndex = 0,
                AriaLabel = item.Title,
                OnClick = e =>
                {
                    e.StopPropagation();
                    RunPaletteItem(model, capturedItem);
                },
                Children =
                [
                    UiKit.Icon(PaletteIcon(item.Group), 16, "wt-palette-icon"),
                    new Text(item.Title),
                    new Text(item.Kind) { Class = "wt-palette-kind" },
                ],
            };
            _ = capturedIndex;
            list.Children.Add(row);
        }

        if (items.Count == 0)
        {
            list.Children.Add(new Div { Class = "wt-pt-empty", Children = [new Text("没有匹配的命令或进程") { Class = "wt-empty-title" }] });
        }

        var input = new Input
        {
            Value = ui.PaletteQuery,
            Placeholder = "搜索页面、操作、设置、性能资源或进程…",
            AriaLabel = "命令面板搜索",
            Class = "wt-palette-input",
            Ref = inputRef,
            OnInput = e => model.SetPaletteQuery(e.Value),
            OnKeyDown = e =>
            {
                switch (e.Key)
                {
                    case "ArrowDown":
                        e.PreventDefault();
                        model.MovePaletteSelection(1, items.Count);
                        break;
                    case "ArrowUp":
                        e.PreventDefault();
                        model.MovePaletteSelection(-1, items.Count);
                        break;
                    case "Enter":
                        e.PreventDefault();
                        if (items.Count > 0)
                        {
                            PaletteItem selected = items[Math.Clamp(model.Ui.Peek().PaletteIndex, 0, items.Count - 1)];
                            RunPaletteItem(model, selected);
                        }

                        break;
                    case "Escape":
                        e.PreventDefault();
                        model.ClosePalette();
                        break;
                }
            },
        };

        return new Div
        {
            Class = "wt-overlay palette" + (animateIn ? " wt-motion-in" : string.Empty),
            OnPointerDown = e =>
            {
                e.StopPropagation();
                model.ClosePalette();
            },
            Children =
            [
                new Div
                {
                    Class = "wt-palette",
                    OnPointerDown = e => e.StopPropagation(),
                    Children =
                    [
                        new Div
                        {
                            Class = "wt-palette-input-row",
                            Children =
                            [
                                UiKit.Icon(WtIcons.Search, 18),
                                input,
                                new Span("Esc") { Class = "wt-kbd" },
                            ],
                        },
                        list,
                        new Div
                        {
                            Class = "wt-palette-foot",
                            Children =
                            [
                                new Span("↑↓") { Class = "wt-kbd" },
                                new Text("选择"),
                                new Span("Enter") { Class = "wt-kbd" },
                                new Text("执行"),
                                new Span("Esc") { Class = "wt-kbd" },
                                new Text("关闭"),
                            ],
                        },
                    ],
                },
            ],
        };
    }

    private static AwAUI.Svg.SvgDocument PaletteIcon(string group) => group switch
    {
        "页面" => WtIcons.Apps,
        "操作" => WtIcons.Zap,
        "设置" => WtIcons.Settings,
        "性能资源" => WtIcons.Cpu,
        "进程" => WtIcons.Apps,
        _ => WtIcons.Search,
    };

    private static void RunPaletteItem(AppModel model, PaletteItem item)
    {
        model.ClosePalette();
        item.Invoke();
    }

    // ---- settings ----

    public static Node BuildSettings(AppModel model, UiState ui, AboutPane? aboutPane = null, bool animateIn = false)
    {
        var nav = new Div { Class = "wt-settings-nav", AriaLabel = "设置分类" };
        (string Key, string Label, AwAUI.Svg.SvgDocument Icon)[] categories =
        [
            ("appearance", "外观", WtIcons.Sun),
            ("process", "进程", WtIcons.Apps),
            ("startup", "启动与后台", WtIcons.Rocket),
            ("components", "组件", WtIcons.Cpu),
            ("refresh", "刷新", WtIcons.Refresh),
            ("permission", "权限", WtIcons.Shield),
            ("history", "历史", WtIcons.History),
            ("cleanup", "清理", WtIcons.Folder),
            ("alerts", "提醒", WtIcons.Alert),
            ("rules", "规则", WtIcons.Sliders),
            ("language", "语言", WtIcons.Info),
            ("update", "更新", WtIcons.ArrowDown),
            ("about", "关于", WtIcons.Info),
        ];
        foreach ((string key, string label, AwAUI.Svg.SvgDocument icon) in categories)
        {
            string captured = key;
            var navItem = new Div
            {
                Class = "wt-settings-nav-item" + (ui.SettingsCategory == key ? " active" : string.Empty),
                Role = Role.Tab,
                TabIndex = 0,
                AriaLabel = label,
                Children = [UiKit.Icon(icon, 16), new Text(label)],
            };
            navItem.OnClick = e =>
            {
                e.StopPropagation();
                model.SetSettingsCategory(captured);
            };
            nav.Children.Add(navItem);
        }

        Node content = ui.SettingsCategory == "about"
            ? CreateAboutPane(model, aboutPane)
            : new Div { Class = "wt-settings-content", Children = BuildSettingsContent(model, ui, ui.SettingsCategory) };
        return new Div
        {
            Class = "wt-overlay" + (animateIn ? " wt-motion-in" : string.Empty),
            OnPointerDown = e =>
            {
                e.StopPropagation();
                model.CloseSettings();
            },
            Children =
            [
                new Div
                {
                    Class = "wt-settings",
                    OnPointerDown = e => e.StopPropagation(),
                    Children =
                    [
                        new Div
                        {
                            Class = "wt-settings-header",
                            Children =
                            [
                                new Text("设置") { Class = "wt-settings-heading" },
                                UiKit.IconButton(WtIcons.X, model.CloseSettings, "关闭设置", size: 17),
                            ],
                        },
                        new Div
                        {
                            Class = "wt-settings-body",
                            Children = [nav, content],
                        },
                        new Div
                        {
                            Class = "wt-settings-footer",
                            Children =
                            [
                                new Text("更改即时生效并自动持久化到本地") { Class = "wt-settings-footnote" },
                                UiKit.Button("完成", model.CloseSettings, "primary small"),
                            ],
                        },
                    ],
                },
            ],
        };
    }

    private static void AddSettingsTitle(NodeList nodes, string title, string description)
    {
        nodes.Add(new Text(title) { Class = "wt-settings-title" });
        nodes.Add(new Text(description) { Class = "wt-settings-desc" });
    }

    private static NodeList BuildSettingsContent(AppModel model, UiState ui, string category)
    {
        AppSettings settings = model.Settings;
        var nodes = new NodeList();
        switch (category)
        {
            case "process":
                AddSettingsTitle(nodes, "进程", "应用视图的分组口径与分区方式；更改即时生效，仅影响应用视图，树/列表视图仍逐进程显示。");
                nodes.Add(ChoiceRow(
                    "应用分组口径",
                    "应用身份 + 进程树会沿父进程树汇总同一应用的子进程，并排除系统宿主与拥有独立可见窗口的其他应用；按可执行文件名保留传统逐名归组",
                    ["应用身份 + 进程树（推荐）", "按可执行文件名"],
                    settings.ProcessTable.GroupingMode == ProcessGroupingMode.ExecutableName ? 1 : 0,
                    index => model.UpdateSettings(s => s.ProcessTable.GroupingMode = index == 1 ? ProcessGroupingMode.ExecutableName : ProcessGroupingMode.AppIdentityTree)));
                nodes.Add(ChoiceRow(
                    "进程页分区",
                    "按应用 / 后台进程 / Windows 进程分区显示，或取消分区在统一列表中按同一口径排序统计",
                    ["应用 / 后台 / Windows 分区", "统一列表（不分区）"],
                    settings.ProcessTable.PartitionMode == ProcessPartitionMode.Unified ? 1 : 0,
                    index => model.UpdateSettings(s => s.ProcessTable.PartitionMode = index == 1 ? ProcessPartitionMode.Unified : ProcessPartitionMode.Sections)));
                nodes.Add(Notice("归属规则：有可见窗口的进程作为应用入口；同一应用身份且位于其进程树内的进程按“同一可执行文件”或“子进程树”归入，并在展开行的名称后显示归属原因。拥有独立可见窗口的其他应用、系统宿主（如 conhost、RuntimeBroker、svchost）与 Explorer 启动边界不会被合并。"));
                nodes.Add(Notice("统一列表只去掉“应用 / 后台进程 / Windows 进程”分区标题，不会强行合并不相关进程；系统宿主与独立后台进程仍保留独立行。每个进程在任一模式下只出现一次；组汇总仅累加有效数值，缺失值不按 0 计，电源使用情况取组内最高档。"));
                break;

            case "startup":
                AddSettingsTitle(nodes, "启动与后台", "登录启动、默认页面、关闭行为与后台采样节拍。");
                nodes.Add(SwitchRow("登录 Windows 时启动", "仅写入当前用户 HKCU Run 启动项，可随时关闭", settings.Startup.LaunchOnLogin, on => _ = model.SetAutostartAsync(on)));
                nodes.Add(ChoiceRow("默认页面", "启动时默认显示的页面", ["进程", "性能"], settings.Startup.DefaultPage == AppPage.Performance ? 1 : 0,
                    index => model.UpdateSettings(s => s.Startup.DefaultPage = index == 1 ? AppPage.Performance : AppPage.Processes)));
                nodes.Add(ChoiceRow("关闭窗口行为", "关闭主窗口时退出或保留在托盘（托盘需启用）", ["退出", "保留在托盘"], settings.Startup.CloseBehavior == CloseBehavior.MinimizeToTray ? 1 : 0,
                    index => model.UpdateSettings(s => s.Startup.CloseBehavior = index == 1 ? CloseBehavior.MinimizeToTray : CloseBehavior.Exit)));
                nodes.Add(ChoiceRow("后台刷新间隔", "最小化/隐藏到托盘后的采样间隔", ["1 秒", "2 秒", "5 秒", "10 秒"],
                    settings.Startup.BackgroundIntervalSeconds switch { 1 => 0, 2 => 1, 5 => 2, _ => 3 },
                    index => model.UpdateSettings(s => s.Startup.BackgroundIntervalSeconds = index switch { 0 => 1, 1 => 2, 2 => 5, _ => 10 })));
                nodes.Add(SwitchRow("全局热键 Ctrl+Alt+Esc", "显示/隐藏 WinTask 主窗口（可关闭）", settings.Startup.GlobalHotKeyEnabled, on => model.UpdateSettings(s => s.Startup.GlobalHotKeyEnabled = on)));
                break;

            case "components":
                AddSettingsTitle(nodes, "组件", "托盘、桌面/任务栏监控与阈值着色；不安装常驻服务或驱动。");
                nodes.Add(SwitchRow("托盘图标", "在系统托盘显示 WinTask 图标", settings.Components.TrayIconEnabled, on => model.UpdateSettings(s => s.Components.TrayIconEnabled = on)));
                nodes.Add(SwitchRow("托盘图标显示实时 CPU 状态", "托盘图标保持 W-Pulse 标识，活性点颜色随 CPU 负载变化（每秒刷新）；悬停卡片始终显示 CPU/内存/进程", settings.Components.TrayShowCpu, on => model.UpdateSettings(s => s.Components.TrayShowCpu = on)));
                nodes.Add(SwitchRow("托盘悬停状态卡片", "悬停托盘图标时只显示一张统一状态卡片（CPU/内存/进程与进度条、实时/暂停状态）；不再叠加系统原生提示", settings.Components.TrayHoverCard, on => model.UpdateSettings(s => s.Components.TrayHoverCard = on)));
                nodes.Add(SwitchRow("托盘右键菜单", "右键托盘图标显示快捷操作菜单", settings.Components.TrayContextMenu, on => model.UpdateSettings(s => s.Components.TrayContextMenu = on)));
                nodes.Add(SwitchRow("关闭到托盘", "关闭按钮隐藏到托盘而不是退出（与“启动与后台 → 关闭窗口行为”同步）", settings.Startup.CloseBehavior == CloseBehavior.MinimizeToTray, on => model.UpdateSettings(s => s.Startup.CloseBehavior = on ? CloseBehavior.MinimizeToTray : CloseBehavior.Exit)));
                nodes.Add(SwitchRow("从托盘打开时切到进程页", "从托盘菜单或点击托盘图标恢复窗口时切回进程页", settings.Components.OpenFromTrayToProcesses, on => model.UpdateSettings(s => s.Components.OpenFromTrayToProcesses = on)));
                nodes.Add(ChoiceRow("偏高阈值", "用于托盘/监控着色（不影响进程表热图）", ["60%", "70%", "80%"], settings.Components.WarningThresholdPercent switch { 60 => 0, 70 => 1, _ => 2 },
                    index => model.UpdateSettings(s => s.Components.WarningThresholdPercent = index switch { 0 => 60, 1 => 70, _ => 80 })));
                nodes.Add(ChoiceRow("严重阈值", "必须高于偏高阈值（80% / 90% / 95%）", ["80%", "90%", "95%"], settings.Components.CriticalThresholdPercent switch { 80 => 0, 90 => 1, _ => 2 },
                    index => model.UpdateSettings(s => s.Components.CriticalThresholdPercent = index switch { 0 => 80, 1 => 90, _ => 95 })));
                nodes.Add(SwitchRow("桌面监控", "在桌面右上角显示始终置顶的 CPU/内存监控卡片（按偏高/严重阈值着色；不安装服务/驱动，不改变进程表热图）", settings.Components.DesktopMonitorEnabled, on => model.UpdateSettings(s => s.Components.DesktopMonitorEnabled = on)));
                nodes.Add(SwitchRow("任务栏监控", "在工作区右下角显示紧凑的 CPU/内存监控条（按偏高/严重阈值着色；不安装服务/驱动）", settings.Components.TaskbarMonitorEnabled, on => model.UpdateSettings(s => s.Components.TaskbarMonitorEnabled = on)));
                nodes.Add(Notice("WinTask 不安装常驻特权服务或驱动；需要管理员权限的操作按次通过 UAC Helper 执行，执行后立即退出。"));
                break;

            case "refresh":
                AddSettingsTitle(nodes, "刷新", "前台采样节拍、图表时间窗口与暂停状态。");
                nodes.Add(ChoiceRow("前台刷新间隔", "进程/性能采样节拍（后台最小化后使用后台间隔）", ["0.5 秒", "1 秒", "2 秒", "5 秒"],
                    settings.Refresh.ForegroundIntervalSeconds switch { 0.5 => 0, 1 => 1, 2 => 2, _ => 3 },
                    index => model.SetInterval(index switch { 0 => 0.5, 1 => 1, 2 => 2, _ => 5 })));
                nodes.Add(ChoiceRow("图表时间窗口", "性能图表横轴窗口", ["60 秒", "120 秒", "300 秒"],
                    settings.Refresh.ChartWindowSeconds switch { 60 => 0, 120 => 1, _ => 2 },
                    index => model.UpdateSettings(s => s.Refresh.ChartWindowSeconds = index switch { 0 => 60, 1 => 120, _ => 300 })));
                nodes.Add(SwitchRow("暂停刷新", "保留最后一帧并标记为已暂停", model.Ui.Peek().Paused, _ => model.TogglePause()));
                nodes.Add(SwitchRow("CPU 图表显示内核时间", "在 CPU 总利用率图表上叠加内核时间曲线（右键菜单可切换）", settings.Refresh.ShowKernelTime, on => model.SetShowKernelTime(on)));
                nodes.Add(Notice("采样线程使用 BelowNormal 优先级；数据源失败会降级并显示 — / 旧值，不伪造 0。"));
                break;

            case "permission":
                AddSettingsTitle(nodes, "权限", "当前权限、按次 UAC Helper 与替换任务管理器（IFEO）。");
                nodes.Add(new Div
                {
                    Class = "wt-field-row",
                    Children =
                    [
                        new Div
                        {
                            Class = "wt-field-text",
                            Children =
                            [
                                new Text("当前权限：" + (model.Runtime.IsElevated ? "管理员" : "标准权限")) { Class = "wt-field-label" },
                                new Text("默认以标准权限运行；需要管理员权限的操作按次请求 UAC") { Class = "wt-field-desc" },
                            ],
                        },
                        UiKit.Button("以管理员身份重启", () => _ = RestartElevatedAsync(model), "small", disabled: model.RestartElevatedAsync is null, tooltip: model.RestartElevatedAsync is null ? "当前环境不支持" : null),
                    ],
                });
                nodes.Add(Notice("UAC Helper：同 exe 子模式 `--elevated-helper`，命名管道 PIPE_REJECT_REMOTE_CLIENTS + 显式 ACL，校验 PID/映像路径/签名/用户 SID/会话/完整性/一次性 nonce；单命令、10 秒超时、执行后退出。"));
                string statusText = ui.ReplacementStatus switch
                {
                    TaskManagerReplacementStatus.Enabled => "已由 WinTask 启用",
                    TaskManagerReplacementStatus.Conflict => "检测到第三方 Debugger 冲突",
                    TaskManagerReplacementStatus.Error => "无法读取状态",
                    _ => "未启用（默认关闭）",
                };
                nodes.Add(new Div
                {
                    Class = "wt-field-row",
                    Children =
                    [
                        new Div
                        {
                            Class = "wt-field-text",
                            Children =
                            [
                                new Text("替换任务管理器（IFEO）") { Class = "wt-field-label" },
                                new Text("当前状态：" + statusText + "；不删除 taskmgr.exe，不覆盖第三方 Debugger，安全模式下不启用") { Class = "wt-field-desc" },
                            ],
                        },
                        UiKit.Button(
                            ui.ReplacementStatus == TaskManagerReplacementStatus.Enabled ? "恢复默认" : "启用替换",
                            () => _ = (ui.ReplacementStatus == TaskManagerReplacementStatus.Enabled ? model.DisableTaskManagerReplacementAsync() : model.EnableTaskManagerReplacementAsync()),
                            "small"),
                    ],
                });
                nodes.Add(Notice("替换任务管理器：默认关闭，启用需 UAC 与自检（受保护目录 + 有效签名 + 非安全模式 + 无第三方 Debugger 冲突）；不删除 taskmgr.exe，不覆盖第三方配置，可一键恢复。部分安全软件可能将 IFEO 替换标记为可疑，请保留安装器/说明并使用全局热键 Ctrl+Alt+Esc 作为替代入口。"));
                break;

            case "history":
                BuildHistorySettingsContent(nodes, model);
                break;

            case "cleanup":
                BuildCleanupSettingsContent(nodes, model);
                break;

            case "alerts":
                BuildAlertsSettingsContent(nodes, model);
                break;

            case "rules":
                BuildRulesSettingsContent(nodes, model, ui);
                break;

            case "language":
                AddSettingsTitle(nodes, "语言", "界面语言与数字/单位格式；切换后立即生效。");
                nodes.Add(ChoiceRow("界面语言", "进程名、命令行与路径保留原文，不翻译", ["跟随系统", "简体中文", "English"],
                    settings.Language.Preference switch { LanguagePreference.SimplifiedChinese => 1, LanguagePreference.English => 2, _ => 0 },
                    index => model.UpdateSettings(s => s.Language.Preference = index switch { 1 => LanguagePreference.SimplifiedChinese, 2 => LanguagePreference.English, _ => LanguagePreference.System })));
                nodes.Add(Notice("数字与单位按当前区域格式显示；容量使用 1024 进制，网络速率使用 1000 进制；N/A 统一显示 — 并永远排在最后。"));
                break;

            case "update":
                AddSettingsTitle(nodes, "更新", "启动后择机检查 GitHub Releases 正式版本；发现新版本可下载或取消，下载完成并通过校验后提示重启并更新。");
                nodes.Add(SwitchRow("启动后检查更新", "窗口就绪后延迟在后台查询 GitHub Releases 最新正式版本；只访问 GitHub Releases，不发送遥测或设备标识；关闭后仍可在关于页手动检查", settings.Update.CheckOnStartup, on => model.UpdateSettings(s => s.Update.CheckOnStartup = on)));
                nodes.Add(ChoiceRow("启动检查延迟", "延迟查询避免与启动采样和界面初始化争用资源", ["5 秒", "15 秒", "30 秒", "60 秒"],
                    settings.Update.StartupCheckDelaySeconds switch { 5 => 0, 15 => 1, 30 => 2, _ => 3 },
                    index => model.UpdateSettings(s => s.Update.StartupCheckDelaySeconds = index switch { 0 => 5, 1 => 15, 2 => 30, _ => 60 })));
                nodes.Add(Notice("更新检查只读取 GitHub Releases 元数据与 SHA256SUMS.txt，不发送使用数据或设备标识。下载限制 256 MB 并校验 SHA-256、PE 头与 Authenticode 策略（未签名构建需明确确认）；下载完成后提示“重启并更新”。取消启动提醒后同一版本不会重复提醒，仍可手动检查。"));
                nodes.Add(Notice("更新失败、网络不可用或取消下载不会改动当前版本；若更新后新版本无法正常启动，临时更新器会自动回滚并重新启动旧版本。"));
                break;

            case "about":
                foreach (Node item in BuildAboutContent(model, ui))
                {
                    nodes.Add(item);
                }

                break;

            default:
                AddSettingsTitle(nodes, "外观", "主题、密度与强调色即时生效；高对比度可手动开启或跟随系统。");
                nodes.Add(ChoiceRow("主题", "浅色 / 深色 / 跟随系统", ["浅色", "深色", "跟随系统"],
                    settings.Appearance.Theme switch { AppTheme.Light => 0, AppTheme.Dark => 1, _ => 2 },
                    index => model.UpdateSettings(s => s.Appearance.Theme = index switch { 0 => AppTheme.Light, 1 => AppTheme.Dark, _ => AppTheme.System })));
                nodes.Add(ChoiceRow("行密度", "舒适 32 px / 紧凑 28 px", ["舒适 32", "紧凑 28"],
                    settings.Appearance.Density == RowDensity.Compact ? 1 : 0,
                    index => model.UpdateSettings(s => s.Appearance.Density = index == 0 ? RowDensity.Comfortable : RowDensity.Compact)));
                nodes.Add(ChoiceRow("强调色", "用于焦点、选中与主按钮，不用于热图", ["跟随系统", "蓝", "靛蓝", "青", "玫红"],
                    settings.Appearance.Accent switch { AccentColor.Blue => 1, AccentColor.Indigo => 2, AccentColor.Teal => 3, AccentColor.Rose => 4, _ => 0 },
                    index => model.UpdateSettings(s => s.Appearance.Accent = index switch { 1 => AccentColor.Blue, 2 => AccentColor.Indigo, 3 => AccentColor.Teal, 4 => AccentColor.Rose, _ => AccentColor.System })));
                nodes.Add(SwitchRow("状态栏显示", "显示底部状态栏", settings.Appearance.ShowStatusBar, on => model.UpdateSettings(s => s.Appearance.ShowStatusBar = on)));
                nodes.Add(SwitchRow("经典菜单栏", "显示 文件/选项/查看/帮助 菜单栏（默认隐藏，使用命令面板与 ⋯ 菜单）", settings.Appearance.ShowClassicMenuBar, on => model.UpdateSettings(s => s.Appearance.ShowClassicMenuBar = on)));
                nodes.Add(SwitchRow("减少动效", "统一动效总开关：关闭页面切换、弹层入场、列表重排与控件过渡动画，数据刷新保持即时", settings.Appearance.ReduceMotion, on => model.UpdateSettings(s => s.Appearance.ReduceMotion = on)));
                nodes.Add(SwitchRow("高对比度", "增强边框与文字对比；同时跟随系统高对比设置", settings.Appearance.HighContrast, on => model.UpdateSettings(s => s.Appearance.HighContrast = on)));
                break;
        }

        return nodes;
    }

    private static void BuildCleanupSettingsContent(NodeList nodes, AppModel model)
    {
        AppSettings settings = model.Settings;
        AddSettingsTitle(nodes, "清理", "管理 WinTask 自己产生的过期临时文件与旧版 SQLite 原生库；不会触碰历史数据库、导出/导入、设置、日志或其他用户文件。");
        nodes.Add(ChoiceRow("清理时机", "自动清理的触发时机；启动清理在窗口就绪后于后台线程执行，不阻塞界面", ["启动时（推荐）", "退出时", "启动与退出时", "定时清理", "仅手动"],
            settings.Cleanup.Trigger switch
            {
                CleanupTrigger.OnStartup => 0,
                CleanupTrigger.OnExit => 1,
                CleanupTrigger.OnStartupAndExit => 2,
                CleanupTrigger.Periodic => 3,
                _ => 4,
            },
            index => model.UpdateSettings(s => s.Cleanup.Trigger = index switch
            {
                0 => CleanupTrigger.OnStartup,
                1 => CleanupTrigger.OnExit,
                2 => CleanupTrigger.OnStartupAndExit,
                3 => CleanupTrigger.Periodic,
                _ => CleanupTrigger.Manual,
            })));
        nodes.Add(ChoiceRow("残留判定时间", "只有最后修改时间早于该阈值的临时文件才会被清理；阈值内的在途写入保留", ["10 分钟", "1 小时", "24 小时", "7 天"],
            settings.Cleanup.StaleTempMinutes switch { 10 => 0, 60 => 1, 1440 => 2, _ => 3 },
            index => model.UpdateSettings(s => s.Cleanup.StaleTempMinutes = index switch { 0 => 10, 1 => 60, 2 => 1440, _ => 10080 })));
        if (settings.Cleanup.Trigger == CleanupTrigger.Periodic)
        {
            nodes.Add(ChoiceRow("定时清理间隔", "应用运行期间按该间隔在后台扫描一次；不会阻塞采样与界面", ["1 小时", "6 小时", "24 小时"],
                settings.Cleanup.PeriodicIntervalHours switch { 1 => 0, 6 => 1, _ => 2 },
                index => model.UpdateSettings(s => s.Cleanup.PeriodicIntervalHours = index switch { 0 => 1, 1 => 6, _ => 24 })));
        }

        nodes.Add(SwitchRow("清理旧版 SQLite 原生库", "删除 native 下不属于当前版本的旧哈希目录；仅当目录为普通目录且只包含自有文件时才删除", settings.Cleanup.RemoveOldNativeVersions, on => model.UpdateSettings(s => s.Cleanup.RemoveOldNativeVersions = on)));
        nodes.Add(new Div
        {
            Class = "wt-field-row",
            Children =
            [
                new Div
                {
                    Class = "wt-field-text",
                    Children =
                    [
                        new Text("立即清理") { Class = "wt-field-label" },
                        new Text("按当前“残留判定时间”和选项立即扫描清理；结果显示在提示中") { Class = "wt-field-desc" },
                    ],
                },
                UiKit.Button("立即清理", () => _ = model.RunCleanupNowAsync(), "small", icon: WtIcons.Refresh),
            ],
        });
        nodes.Add(Notice("清理只匹配 WinTask 自有精确命名：settings.json.tmp-<GUID>、rules.json.tmp-<GUID>、e_sqlite3.dll.<GUID>.tmp 与 native 下旧哈希目录；不匹配用户其他文件。启动清理在窗口就绪后延迟于后台线程执行，避免启动卡顿；手动清理与定时清理同样在后台线程运行。"));
        nodes.Add(Notice("清理失败（例如文件被占用或目录无权限）会直接跳过，不影响应用启动与使用；清理数量仅写入本地日志与界面提示，不含路径。策略或阈值修改在下次对应时机生效。"));
    }

    private static void BuildHistorySettingsContent(NodeList nodes, AppModel model)
    {
        AppSettings settings = model.Settings;
        AddSettingsTitle(nodes, "历史", "本地黑匣子（SQLite WAL）默认保留 7 天，可扩展至 30 天；数据只保存在本机，零遥测。");
        HistoryStatus status = model.HistoryStatusState.Value;
        var statusCard = new Div { Class = "wt-hist-settings-card" };
        string statusText;
        if (model.Runtime.History is null)
        {
            statusText = "历史存储未初始化（可能无法打开数据库或目录无权限）。";
        }
        else
        {
            string earliest = status.EarliestUnixMs is { } e ? AppModel.FormatHistoryTime(e) : "—";
            string latest = status.LatestUnixMs is { } l ? AppModel.FormatHistoryTime(l) : "—";
            string enabledText = status.Enabled ? Loc.T("已开启", "toggle") : Loc.T("已关闭", "toggle");
            statusText = Loc.T(string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"状态：{enabledText} · 占用 {MetricFormatter.FormatBytes(status.SizeBytes)} · {status.FrameCount} 帧 / {status.SampleCount} 进程样本 / {status.EventCount} 事件 · 最早 {earliest} · 最新 {latest}"))
                + (status.DroppedWrites > 0 ? Loc.T(string.Create(System.Globalization.CultureInfo.InvariantCulture, $" · 丢弃 {status.DroppedWrites} 批（背压）")) : string.Empty)
                + (status.LastError is { Length: > 0 } error ? Loc.T(string.Create(System.Globalization.CultureInfo.InvariantCulture, $" · 最近错误：{error}")) : string.Empty);
        }

        statusCard.Children.Add(new Text(statusText) { Class = "wt-hist-settings-status" });
        statusCard.Children.Add(new Text("数据库位置：" + (string.IsNullOrEmpty(status.DatabasePath) ? (settings.History.Directory ?? "%LOCALAPPDATA%\\WinTask\\history") : status.DatabasePath)) { Class = "wt-hist-muted" });
        var actions = new Div { Class = "wt-diag-actions" };
        actions.Children.Add(UiKit.Button("刷新状态", () => _ = model.LoadHistoryAsync(), "small"));
        actions.Children.Add(UiKit.Button("立即清理与聚合", () => _ = model.RunHistoryRetentionAsync(), "small"));
        actions.Children.Add(UiKit.Button("导出 .wtrace", () => _ = model.ExportHistoryAsync(), "small"));
        actions.Children.Add(UiKit.Button("导入 .wtrace", () => _ = model.ImportHistoryAsync(), "small"));
        actions.Children.Add(UiKit.Button("清除全部历史", model.RequestClearHistory, "danger-soft small"));
        statusCard.Children.Add(actions);
        nodes.Add(statusCard);

        nodes.Add(SwitchRow("启用本地历史", "关闭后停止写入新样本；已有历史仍可查看与导出", settings.History.Enabled, on => model.UpdateSettings(s => s.History.Enabled = on)));
        nodes.Add(ChoiceRow("保留天数", "默认 7 天；扩展超过 7 天时可对超出部分按分钟聚合", ["7 天", "14 天", "30 天"],
            settings.History.RetentionDays switch { <= 7 => 0, <= 14 => 1, _ => 2 },
            index => model.UpdateSettings(s => s.History.RetentionDays = index switch { 0 => 7, 1 => 14, _ => 30 })));
        nodes.Add(ChoiceRow("温层 Top 进程", "每 5 秒帧记录的进程范围（热层始终保留最近 10 分钟）", ["Top 20", "Top 40", "全部"],
            settings.History.TopProcessCount switch { 20 => 0, 40 => 1, _ => 2 },
            index => model.UpdateSettings(s => s.History.TopProcessCount = index switch { 0 => 20, 1 => 40, _ => 0 })));
        nodes.Add(SwitchRow("超过 7 天按分钟聚合", "超出 7 天的保留数据按 1 分钟均值/极值/占用最高进程聚合，查询精度标注", settings.History.MinuteAggregation, on => model.UpdateSettings(s => s.History.MinuteAggregation = on)));
        nodes.Add(SwitchRow("记录系统事件", "CPU 高、内存压力、磁盘慢、GPU 高与采样空档事件（含冷却时间，避免抖动误报）", settings.History.EventsEnabled, on => model.UpdateSettings(s => s.History.EventsEnabled = on)));
        nodes.Add(SwitchRow("泄漏提示", "按句柄/子进程/残留内存的样本窗口阈值提示，正常高峰不触发；可在进程详情忽略", settings.History.LeakHintsEnabled, on => model.UpdateSettings(s => s.History.LeakHintsEnabled = on)));
        nodes.Add(SwitchRow("MCP 只读接口", "默认关闭；仅同用户命名管道、字段白名单、只读查询（不含命令行/账户/连接地址）", settings.Mcp.Enabled, on => model.UpdateSettings(s => s.Mcp.Enabled = on)));

        IReadOnlyList<HistoryWatchEntry> watched = model.Runtime.History?.WatchedProcesses ?? Array.Empty<HistoryWatchEntry>();
        if (watched.Count > 0)
        {
            nodes.Add(new Text("观察列表") { Class = "wt-settings-section-label" });
            for (int i = 0; i < watched.Count; i++)
            {
                HistoryWatchEntry entry = watched[i];
                var row = new Div { Class = "wt-rule-row" };
                row.Children.Add(new Div
                {
                    Class = "wt-field-text",
                    Children =
                    [
                        new Text(entry.Name) { Class = "wt-field-label" },
                        new Text("PID " + entry.Key.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture) + " · 跨启动保留样本") { Class = "wt-field-desc" },
                    ],
                });
                row.Children.Add(UiKit.Button("取消观察", () => _ = model.ToggleWatchProcessAsync(entry.Key, entry.Name), "ghost small"));
                nodes.Add(row);
            }
        }

        if (settings.History.IgnoredLeakKeys.Count > 0)
        {
            var ignoredRow = new Div { Class = "wt-rule-row" };
            ignoredRow.Children.Add(new Text("已忽略 " + settings.History.IgnoredLeakKeys.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 个进程的泄漏提示") { Class = "wt-field-desc" });
            ignoredRow.Children.Add(UiKit.Button("恢复提示", () =>
            {
                model.UpdateSettings(s => s.History.IgnoredLeakKeys.Clear());
                _ = model.LoadDiagnosisAsync(force: true);
                model.ShowToast("已恢复泄漏提示", NoticeKind.Success);
            }, "small"));
            nodes.Add(ignoredRow);
        }

        nodes.Add(Notice("历史写入由单后台线程批量事务执行，不阻塞采样；磁盘满/权限失败会显示在状态中而不会崩溃。含命令行/路径/用户名的导出默认脱敏；清除与按进程删除需确认。"));
    }

    private static void BuildAlertsSettingsContent(NodeList nodes, AppModel model)
    {
        AddSettingsTitle(nodes, "提醒", "控制进程页诊断警告横幅，并保留最近警告以便横幅消失后回看；历史仅保存在本机。");
        nodes.Add(SwitchRow(
            "显示进程页诊断警告横幅",
            "关闭后不在进程页显示严重/警告横幅，减少打扰；诊断仍会在后台评估并记录历史。",
            model.Settings.Diagnosis.ShowBanners,
            on => model.SetDiagnosisBannersEnabled(on)));
        nodes.Add(SwitchRow(
            "显示警告/错误提示横幅",
            "关闭后不弹出警告/错误 Toast，仍会记录到历史警告，避免错过需要回看的信息。",
            model.Settings.Diagnosis.ShowToastWarnings,
            on => model.UpdateSettings(s => s.Diagnosis.ShowToastWarnings = on)));
        IReadOnlyList<WarningHistoryEntry> history = model.WarningHistory.Value;
        var actions = new Div { Class = "wt-diag-actions" };
        actions.Children.Add(UiKit.Button("刷新诊断", () => _ = model.LoadDiagnosisAsync(force: true), "small", icon: WtIcons.Refresh));
        actions.Children.Add(UiKit.Button("清空历史警告", model.ClearWarningHistory, "small", disabled: history.Count == 0, icon: WtIcons.X));
        nodes.Add(actions);
        nodes.Add(new Text("历史警告（最近 " + DiagnosisSettings.MaxHistoryEntries.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 条，新警告在最前）")
        {
            Class = "wt-settings-section-label",
        });
        if (history.Count == 0)
        {
            nodes.Add(Notice("暂无历史警告。诊断横幅和警告/错误提示出现后会记录在这里。"));
            return;
        }

        var list = new Div { Class = "wt-warn-history-list" };
        for (int i = 0; i < history.Count; i++)
        {
            list.Children.Add(DiagnosisUi.BuildWarningHistoryRow(model, history[i]));
        }

        nodes.Add(list);
        nodes.Add(Notice("诊断警告横幅在当前条件解除、手动关闭或关闭“显示进程页诊断警告横幅”后消失；警告/错误 Toast 会自动隐藏。两种情况都会保留在上面的历史中。"));
    }

    private static void BuildRulesSettingsContent(NodeList nodes, AppModel model, UiState ui)
    {
        AddSettingsTitle(nodes, "规则", "基础持久规则（0.3-041）：按进程名或完整路径匹配，设置优先级或效率模式；启动时自动应用并计数成功/权限不足/失败，可回滚。");
        if (model.Runtime.Rules is null)
        {
            nodes.Add(Notice("当前环境不支持持久规则。"));
            return;
        }

        var actions = new Div { Class = "wt-diag-actions" };
        actions.Children.Add(UiKit.Button("新建规则", model.OpenRuleEditor, "small", icon: WtIcons.Plus));
        actions.Children.Add(UiKit.Button("立即应用到当前进程", () => _ = model.ApplyRulesAsync(), "small", icon: WtIcons.Play));
        actions.Children.Add(UiKit.Button("回滚上次应用", model.RequestRollbackRules, "small", icon: WtIcons.Restore));
        actions.Children.Add(UiKit.Button("导入规则文件", () => _ = model.ImportRulesFromFileAsync(), "small", icon: WtIcons.Folder));
        actions.Children.Add(UiKit.Button("导出规则 JSON", () => _ = model.ExportRulesAsync(), "small", icon: WtIcons.Copy));
        nodes.Add(actions);

        if (ui.RuleEditorOpen)
        {
            var editor = new Div { Class = "wt-rule-editor" };
            editor.Children.Add(new Text("新建规则") { Class = "wt-settings-section-label" });
            editor.Children.Add(new Input
            {
                Value = ui.RuleDraftName,
                Placeholder = "规则名称（可选）",
                AriaLabel = "规则名称",
                Class = "wt-input",
                OnInput = e => model.SetRuleDraftName(e.Value),
            });
            editor.Children.Add(new Input
            {
                Value = ui.RuleDraftPattern,
                Placeholder = ui.RuleDraftMatchKind == RuleMatchKind.Name ? "进程名（如 code.exe 或 *.exe）" : "完整路径（如 C:\\Tools\\app.exe 或 C:\\Tools\\*）",
                AriaLabel = "匹配模式",
                Class = "wt-input",
                OnInput = e => model.SetRuleDraftPattern(e.Value),
            });
            editor.Children.Add(ChoiceRow("匹配方式", "按名称匹配进程名，按路径匹配完整映像路径；支持 * 与 ? 通配", ["进程名", "完整路径"],
                ui.RuleDraftMatchKind == RuleMatchKind.Path ? 1 : 0,
                index => model.SetRuleDraftMatchKind(index == 1 ? RuleMatchKind.Path : RuleMatchKind.Name)));
            editor.Children.Add(ChoiceRow("动作", "设置 CPU 优先级或切换效率模式", ["优先级", "效率模式"],
                ui.RuleDraftActionKind == RuleActionKind.EfficiencyMode ? 1 : 0,
                index => model.SetRuleDraftActionKind(index == 1 ? RuleActionKind.EfficiencyMode : RuleActionKind.Priority)));
            if (ui.RuleDraftActionKind == RuleActionKind.Priority)
            {
                editor.Children.Add(ChoiceRow("优先级", "应用到匹配进程的优先级类", ["空闲", "低于正常", "正常", "高于正常", "高"],
                    ui.RuleDraftPriority switch { ProcessPriorityLevel.Idle => 0, ProcessPriorityLevel.BelowNormal => 1, ProcessPriorityLevel.Normal => 2, ProcessPriorityLevel.AboveNormal => 3, _ => 4 },
                    index => model.SetRuleDraftPriority(index switch { 0 => ProcessPriorityLevel.Idle, 1 => ProcessPriorityLevel.BelowNormal, 2 => ProcessPriorityLevel.Normal, 3 => ProcessPriorityLevel.AboveNormal, _ => ProcessPriorityLevel.High })));
            }
            else
            {
                editor.Children.Add(SwitchRow("启用效率模式", "降低匹配进程的调度优先级与功耗", ui.RuleDraftEfficiencyEnabled, model.SetRuleDraftEfficiencyEnabled));
            }

            var editorActions = new Div { Class = "wt-diag-actions" };
            editorActions.Children.Add(UiKit.Button("保存规则", () => _ = model.SaveRuleDraftAsync(), "primary small"));
            editorActions.Children.Add(UiKit.Button("取消", model.CloseRuleEditor, "ghost small"));
            editor.Children.Add(editorActions);
            nodes.Add(editor);
        }

        IReadOnlyList<ProcessRule> rules = model.Runtime.Rules.Rules;
        if (rules.Count == 0)
        {
            nodes.Add(Notice("尚未配置规则。规则仅在点击“应用”或下次启动时生效，不会静默修改进程。"));
        }
        else
        {
            for (int i = 0; i < rules.Count; i++)
            {
                ProcessRule rule = rules[i];
                var row = new Div { Class = "wt-rule-row" };
                string matchText = Loc.T(rule.MatchKind == RuleMatchKind.Path ? "路径" : "名称") + " · " + rule.Pattern;
                string actionText = rule.ActionKind == RuleActionKind.Priority
                    ? Loc.T("优先级：") + Loc.T(PriorityText(rule.Priority))
                    : Loc.T(rule.EfficiencyEnabled ? "效率模式：开启" : "效率模式：关闭");
                row.Children.Add(new Div
                {
                    Class = "wt-field-text",
                    Children =
                    [
                        new Text(string.IsNullOrWhiteSpace(rule.DisplayName) ? rule.Pattern : rule.DisplayName) { Class = "wt-field-label" },
                        new Text(matchText + " · " + actionText) { Class = "wt-field-desc" },
                    ],
                });
                string id = rule.Id;
                bool enabled = rule.Enabled;
                row.Children.Add(UiKit.Button(enabled ? "已启用" : "已禁用", () => _ = model.ToggleRuleAsync(id, !enabled), "small" + (enabled ? " active" : " ghost")));
                row.Children.Add(UiKit.Button("删除", () => _ = model.DeleteRuleAsync(id), "danger-soft small"));
                nodes.Add(row);
            }
        }

        RuleRunSummary? summary = model.RuleSummary.Value;
        if (summary is not null)
        {
            nodes.Add(new Text(Loc.T(string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"上次应用：{AppModel.FormatHistoryTime(summary.TimestampUnixMs)} · 匹配 {summary.Matched} · 成功 {summary.Succeeded} · 权限不足 {summary.AccessDenied} · 失败 {summary.Failed}")))
            { Class = "wt-hist-muted" });
        }

        nodes.Add(Notice("规则优先级上限为“高”（不提供实时优先级）；权限不足或失败会记录计数，不自动重试；回滚会把上次成功应用的进程恢复到之前的优先级/效率模式。"));
    }

    private static string PriorityText(ProcessPriorityLevel priority) => priority switch
    {
        ProcessPriorityLevel.Idle => "空闲",
        ProcessPriorityLevel.BelowNormal => "低于正常",
        ProcessPriorityLevel.Normal => "正常",
        ProcessPriorityLevel.AboveNormal => "高于正常",
        ProcessPriorityLevel.High => "高",
        ProcessPriorityLevel.Realtime => "实时",
        _ => "正常",
    };

    private static AboutPane CreateAboutPane(AppModel model, AboutPane? aboutPane)
    {
        aboutPane ??= new AboutPane();
        aboutPane.Model = model;
        return aboutPane;
    }

    internal static NodeList BuildAboutContent(AppModel model, UiState ui)
    {
        var nodes = new NodeList();
        AddSettingsTitle(nodes, "关于 WinTask", "版本、更新、许可证、版权声明与支持信息。");
        nodes.Add(BuildAboutHero(model));
        nodes.Add(new Text("版本与更新") { Class = "wt-about-section-title" });
        nodes.Add(BuildAboutUpdateCard(model, ui));
        nodes.Add(new Text("项目与支持") { Class = "wt-about-section-title" });
        nodes.Add(BuildAboutProjectCard(model));
        nodes.Add(new Text("法律与声明") { Class = "wt-about-section-title" });
        nodes.Add(BuildAboutLegalCard(model));
        nodes.Add(new Text("诊断与日志") { Class = "wt-about-section-title" });
        nodes.Add(BuildAboutDiagnosticsCard(model));
        return nodes;
    }

    private static Node BuildAboutHero(AppModel model)
    {
        var main = new Div
        {
            Class = "wt-about-hero-main",
            Children =
            [
                new Div
                {
                    Class = "wt-about-title-row",
                    Children =
                    [
                        new Text("WinTask") { Class = "wt-about-name" },
                        UiKit.Badge(model.Runtime.Version, "wt-about-version"),
                        UiKit.Badge("正式版", "wt-about-channel"),
                    ],
                },
                new Text("快速、原生、诚实的 Windows 任务管理器与诊断台。") { Class = "wt-about-tagline" },
                new Text("C# 15 / .NET 11 NativeAOT 单文件 · 无服务 · 无驱动 · 零遥测 · 启动可按设置检查更新") { Class = "wt-about-meta" },
                new Text(model.Runtime.IsElevated ? "当前以管理员权限运行。" : "当前以标准权限运行；部分系统进程信息与操作受限。") { Class = "wt-about-meta" },
                new Text("© 2026 WinTask contributors · MIT License") { Class = "wt-about-copyright" },
            ],
        };
        return new Div
        {
            Class = "wt-about-hero",
            Children = [UiKit.BrandMark(64, "wt-about-hero-icon"), main],
        };
    }

    private static Node BuildAboutUpdateCard(AppModel model, UiState ui)
    {
        var card = new Div { Class = "wt-about-card wt-about-update-card" };
        var header = new Div { Class = "wt-about-card-head" };
        header.Children.Add(new Div { Class = "wt-about-card-icon", Children = [UiKit.Icon(WtIcons.Refresh, 17)] });
        header.Children.Add(new Text("GitHub Releases") { Class = "wt-about-card-title" });
        header.Children.Add(new Div { Class = "wt-about-card-spacer" });
        header.Children.Add(UiKit.Badge(UpdatePhaseLabel(ui.UpdatePhase), "wt-about-update-badge " + UpdatePhaseClass(ui.UpdatePhase)));
        card.Children.Add(header);

        string status = string.IsNullOrEmpty(ui.UpdateStatus)
            ? "从 GitHub Releases 检查最新正式版本；可在设置 → 更新配置启动后自动检查，也可随时手动检查。下载后校验 SHA-256 与代码签名（如有）；未签名构建需确认安装，失败保留当前版本。"
            : ui.UpdateStatus;
        card.Children.Add(new Text(status) { Class = "wt-about-update-status" });

        if (ui.UpdatePhase == UpdateUiPhase.Available && !string.IsNullOrEmpty(ui.UpdateVersion))
        {
            var box = new Div { Class = "wt-about-release-box" };
            var releaseHead = new Div { Class = "wt-about-release-head" };
            releaseHead.Children.Add(new Text($"新版本 v{ui.UpdateVersion}") { Class = "wt-about-release-title" });
            if (ui.UpdateSizeBytes > 0)
            {
                double megabytes = ui.UpdateSizeBytes / (1024.0 * 1024.0);
                releaseHead.Children.Add(new Text(string.Create(CultureInfo.InvariantCulture, $"{megabytes:0.0} MB")) { Class = "wt-about-release-size" });
            }

            box.Children.Add(releaseHead);
            if (!string.IsNullOrWhiteSpace(ui.UpdateNotes))
            {
                box.Children.Add(new Text(ui.UpdateNotes!) { Class = "wt-about-release-notes" });
            }

            var actions = new Div { Class = "wt-about-card-actions" };
            actions.Children.Add(UiKit.Button("下载并更新", () => _ = model.DownloadUpdateAsync(), "primary small", icon: WtIcons.ArrowDown));
            if (!string.IsNullOrEmpty(ui.UpdateReleaseUrl))
            {
                string url = ui.UpdateReleaseUrl!;
                actions.Children.Add(UiKit.Button("发布说明", () => _ = model.OpenExternalUrlAsync(url), "ghost small", icon: WtIcons.External));
            }

            box.Children.Add(actions);
            card.Children.Add(box);
        }
        else if (ui.UpdatePhase == UpdateUiPhase.Downloading)
        {
            int percent = Math.Clamp(ui.UpdateProgressPercent, 0, 100);
            var progressRow = new Div { Class = "wt-about-progress-row" };
            var progress = new Div { Class = "wt-about-progress" };
            progress.Children.Add(new Div
            {
                Class = "wt-about-progress-fill",
                Style = string.Create(CultureInfo.InvariantCulture, $"width:{percent}%;"),
            });
            progressRow.Children.Add(progress);
            progressRow.Children.Add(new Text(string.Create(CultureInfo.InvariantCulture, $"{percent}%")) { Class = "wt-about-progress-pct" });
            card.Children.Add(progressRow);
            var actions = new Div { Class = "wt-about-card-actions" };
            actions.Children.Add(UiKit.Button("取消下载", model.CancelUpdateAsync, "ghost small", icon: WtIcons.X));
            card.Children.Add(actions);
        }
        else if (ui.UpdatePhase == UpdateUiPhase.Ready && !string.IsNullOrEmpty(ui.UpdateVersion))
        {
            var box = new Div { Class = "wt-about-release-box" };
            var releaseHead = new Div { Class = "wt-about-release-head" };
            releaseHead.Children.Add(new Text($"更新包 v{ui.UpdateVersion} 已就绪") { Class = "wt-about-release-title" });
            box.Children.Add(releaseHead);
            box.Children.Add(new Text(ui.UpdateIsSigned
                ? "已通过 Authenticode 签名校验，可重启并安装更新。"
                : "未签名构建：该更新包未做代码签名，仅通过 GitHub Release 的 SHA-256 校验；点击“重启并更新”即表示确认安装。")
            {
                Class = ui.UpdateIsSigned ? "wt-about-verify-ok" : "wt-about-verify-warn",
            });
            var actions = new Div { Class = "wt-about-card-actions" };
            actions.Children.Add(UiKit.Button("重启并更新", () => _ = model.InstallPreparedUpdateAsync(), "primary small", icon: WtIcons.Refresh));
            if (!string.IsNullOrEmpty(ui.UpdateReleaseUrl))
            {
                string url = ui.UpdateReleaseUrl!;
                actions.Children.Add(UiKit.Button("发布说明", () => _ = model.OpenExternalUrlAsync(url), "ghost small", icon: WtIcons.External));
            }

            box.Children.Add(actions);
            card.Children.Add(box);
        }

        bool busy = ui.UpdatePhase is UpdateUiPhase.Checking or UpdateUiPhase.Downloading or UpdateUiPhase.Installing;
        string checkClass = ui.UpdatePhase is UpdateUiPhase.Idle or UpdateUiPhase.UpToDate or UpdateUiPhase.Failed or UpdateUiPhase.Unsupported
            ? "primary small"
            : "small";
        var footer = new Div { Class = "wt-about-card-actions" };
        footer.Children.Add(UiKit.Button("检查更新", () => _ = model.CheckForUpdatesAsync(), checkClass, icon: WtIcons.Refresh, disabled: busy));
        footer.Children.Add(UiKit.Button("查看发行版", () => _ = model.OpenExternalUrlAsync(model.Runtime.GitHubUrl.TrimEnd('/') + "/releases"), "ghost small", icon: WtIcons.External));
        card.Children.Add(footer);
        return card;
    }

    private static string UpdatePhaseLabel(UpdateUiPhase phase) => phase switch
    {
        UpdateUiPhase.Checking => "检查中",
        UpdateUiPhase.UpToDate => "已是最新",
        UpdateUiPhase.Available => "发现新版本",
        UpdateUiPhase.Downloading => "下载中",
        UpdateUiPhase.Ready => "可安装",
        UpdateUiPhase.Installing => "安装中",
        UpdateUiPhase.Failed => "检查失败",
        UpdateUiPhase.Unsupported => "不可用",
        _ => "未检查",
    };

    private static string UpdatePhaseClass(UpdateUiPhase phase) => phase switch
    {
        UpdateUiPhase.UpToDate or UpdateUiPhase.Ready => "ok",
        UpdateUiPhase.Available or UpdateUiPhase.Downloading or UpdateUiPhase.Checking or UpdateUiPhase.Installing => "busy",
        UpdateUiPhase.Failed or UpdateUiPhase.Unsupported => "warn",
        _ => "idle",
    };

    private static Node BuildAboutProjectCard(AppModel model)
    {
        string repo = model.Runtime.GitHubUrl.TrimEnd('/');
        string repoDisplay = repo
            .Replace("https://", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("http://", string.Empty, StringComparison.OrdinalIgnoreCase);
        var card = new Div { Class = "wt-about-card" };
        var head = new Div { Class = "wt-about-card-head" };
        head.Children.Add(new Div { Class = "wt-about-card-icon", Children = [UiKit.Icon(WtIcons.Globe, 17)] });
        head.Children.Add(new Text("GitHub 仓库") { Class = "wt-about-card-title" });
        head.Children.Add(new Div { Class = "wt-about-card-spacer" });
        head.Children.Add(AboutLinkAnchor(model, repo, repoDisplay, "打开 GitHub 仓库"));
        card.Children.Add(head);
        card.Children.Add(new Text("源代码、正式版本发布、问题反馈与更新日志；点击上方链接可直接打开 GitHub 仓库。") { Class = "wt-about-card-desc" });
        var actions = new Div { Class = "wt-about-card-actions" };
        actions.Children.Add(UiKit.Button("打开仓库", () => _ = model.OpenExternalUrlAsync(repo), "ghost small", icon: WtIcons.External));
        actions.Children.Add(UiKit.Button("问题反馈", () => _ = model.OpenExternalUrlAsync(repo + "/issues"), "ghost small", icon: WtIcons.MessageCircle));
        actions.Children.Add(UiKit.Button("发行版", () => _ = model.OpenExternalUrlAsync(repo + "/releases"), "ghost small", icon: WtIcons.Package));
        actions.Children.Add(UiKit.Button("文档索引", () => _ = model.OpenExternalUrlAsync(repo + "/blob/main/docs/README.md"), "ghost small", icon: WtIcons.BookOpen));
        actions.Children.Add(UiKit.Button("快速开始", () => _ = model.OpenExternalUrlAsync(repo + "/blob/main/README.md"), "ghost small", icon: WtIcons.FileText));
        actions.Children.Add(UiKit.Button("更新日志", () => _ = model.OpenExternalUrlAsync(repo + "/blob/main/CHANGELOG.md"), "ghost small", icon: WtIcons.History));
        card.Children.Add(actions);
        card.Children.Add(AboutRow(
            WtIcons.MessageCircle,
            "QQ 交流群",
            "中文社区；问题反馈与使用交流",
            "861701503",
            UiKit.Button("复制群号", () => _ = model.CopyTextAndToastAsync("861701503", "已复制 QQ 群号"), "small", icon: WtIcons.Copy)));
        return card;
    }

    private static Node BuildAboutLegalCard(AppModel model)
    {
        var card = new Div { Class = "wt-about-card" };
        card.Children.Add(AboutRow(
            WtIcons.Scale,
            "许可证与版权声明",
            "WinTask 依据 MIT License 发布；版权 © 2026 WinTask contributors。使用、修改与再分发需保留版权与许可声明。",
            null,
            UiKit.Button("查看许可证", () => model.OpenLegalDocument(LegalDocumentKind.License), "small", icon: WtIcons.FileText)));
        card.Children.Add(AboutRow(
            WtIcons.Package,
            "第三方组件与许可",
            "发布版本包含的第三方组件、版本、许可标识与完整许可文本（MIT / ISC），随应用离线提供。",
            null,
            UiKit.Button("查看许可声明", () => model.OpenLegalDocument(LegalDocumentKind.ThirdParty), "small", icon: WtIcons.FileText)));
        card.Children.Add(AboutRow(
            WtIcons.Shield,
            "隐私与安全声明",
            "零遥测、无后台服务、无内核驱动；启动后可按设置延迟检查 GitHub Releases 正式版本（可在“更新”设置关闭），仅在检查或下载更新时访问 GitHub Releases，不发送使用数据或设备标识。",
            null));
        return card;
    }

    private static Node BuildAboutDiagnosticsCard(AppModel model)
    {
        var card = new Div { Class = "wt-about-card" };
        card.Children.Add(AboutRow(
            WtIcons.Copy,
            "脱敏诊断信息",
            "复制版本、权限、数据源健康、性能计数与设置摘要；不包含用户名、路径、命令行或 URL。",
            null,
            UiKit.Button("复制脱敏诊断信息", () => _ = CopyDiagnosticsAsync(model), "small", icon: WtIcons.Copy)));
        card.Children.Add(AboutRow(
            WtIcons.Folder,
            "日志",
            "仅保存于本机，不记录命令行、凭据或文件内容；公开日志前请检查路径中的用户名。",
            "%LOCALAPPDATA%\\WinTask\\logs",
            UiKit.Button(
                "打开日志文件夹",
                () => _ = model.OpenLogsFolderAsync(),
                "small",
                icon: WtIcons.Folder,
                tooltip: "在资源管理器中打开日志目录")));
        card.Children.Add(AboutRow(
            WtIcons.Power,
            "退出应用",
            "关闭 WinTask；默认不驻留后台，除非在设置中启用托盘。",
            null,
            UiKit.Button("退出 WinTask", () => model.RequestExit?.Invoke(), "small", icon: WtIcons.Power)));
        return card;
    }

    private static Div AboutLinkAnchor(AppModel model, string url, string label, string ariaLabel)
    {
        string captured = url;
        var anchor = new Div
        {
            Class = "wt-about-anchor",
            Role = Role.Button,
            TabIndex = 0,
            AriaLabel = ariaLabel,
            Children = [new Text(label)],
        };
        anchor.OnClick = e =>
        {
            e.StopPropagation();
            _ = model.OpenExternalUrlAsync(captured);
        };
        anchor.OnKeyDown = e =>
        {
            if (e.Key is "Enter" or " ")
            {
                e.PreventDefault();
                _ = model.OpenExternalUrlAsync(captured);
            }
        };
        anchor.Attributes["title"] = url;
        return anchor;
    }

    private static Node AboutRow(SvgDocument icon, string title, string description, string? value, params Node[] actions)
    {
        var main = new Div
        {
            Class = "wt-about-row-main",
            Children =
            [
                new Text(title) { Class = "wt-about-row-title" },
                new Text(description) { Class = "wt-about-row-desc" },
            ],
        };
        if (!string.IsNullOrEmpty(value))
        {
            main.Children.Add(new Text(value!) { Class = "wt-about-row-value" });
        }

        var children = new NodeList();
        children.Add(new Div { Class = "wt-about-row-icon", Children = [UiKit.Icon(icon, 17)] });
        children.Add(main);
        if (actions.Length > 0)
        {
            children.Add(new Div { Class = "wt-about-row-actions", Children = [.. actions] });
        }

        return new Div
        {
            Class = "wt-about-row",
            Children = children,
        };
    }

    public static Node BuildLegalDocument(AppModel model, LegalDocumentKind document, bool animateIn = false)
    {
        bool isLicense = document == LegalDocumentKind.License;
        string title = isLicense ? "许可证" : "第三方组件许可声明";
        string description = isLicense
            ? "WinTask 依据 MIT License 发布；以下为随应用嵌入的完整许可文本。"
            : "发布版本包含的第三方组件、版本、许可标识与许可文本；随应用离线提供。";
        string text = LegalDocuments.Get(document);
        string copyMessage = isLicense ? "已复制许可证文本" : "已复制第三方许可声明";

        return new Div
        {
            Class = "wt-overlay legal" + (animateIn ? " wt-motion-in" : string.Empty),
            OnPointerDown = e =>
            {
                e.StopPropagation();
                model.CloseLegalDocument();
            },
            Children =
            [
                new Div
                {
                    Class = "wt-dialog legal",
                    OnPointerDown = e => e.StopPropagation(),
                    Children =
                    [
                        new Div
                        {
                            Class = "wt-dialog-header",
                            Children =
                            [
                                new Text(title) { Class = "wt-dialog-title" },
                                new Text(description) { Class = "wt-dialog-desc" },
                            ],
                        },
                        new Div
                        {
                            Class = "wt-dialog-body",
                            Children =
                            [
                                new Div
                                {
                                    Class = "wt-legal-scroll",
                                    Role = Role.None,
                                    Children = [BuildLegalText(text)],
                                },
                            ],
                        },
                        new Div
                        {
                            Class = "wt-dialog-footer",
                            Children =
                            [
                                UiKit.Button("复制全文", () => _ = model.CopyTextAndToastAsync(text, copyMessage), "small", icon: WtIcons.Copy),
                                UiKit.Button("关闭", model.CloseLegalDocument, "primary small"),
                            ],
                        },
                    ],
                },
            ],
        };
    }

    private static Div BuildLegalText(string text)
    {
        var body = new Div { Class = "wt-legal-text" };
        foreach (string line in text.Split('\n'))
        {
            if (line.Length == 0)
            {
                body.Children.Add(new Div { Class = "wt-legal-gap" });
            }
            else
            {
                body.Children.Add(new Text(line) { Class = "wt-legal-line" });
            }
        }

        return body;
    }

    private static async Task RestartElevatedAsync(AppModel model)
    {
        if (model.RestartElevatedAsync is null)
        {
            return;
        }

        try
        {
            await model.RestartElevatedAsync();
        }
        catch (OperationCanceledException)
        {
            model.ShowToast("已取消管理员权限请求", NoticeKind.Info);
        }
        catch (Exception)
        {
            model.ShowToast("无法以管理员身份重启", NoticeKind.Warning);
        }
    }

    private static async Task CopyDiagnosticsAsync(AppModel model)
    {
        string text = "WinTask " + model.Runtime.Version + "\nPermissions: " + (model.Runtime.IsElevated ? "Administrator" : "Standard") + "\n" + model.Runtime.Meters.FormatDiagnostics();
        await model.CopyTextAndToastAsync(text, "已复制脱敏诊断信息").ConfigureAwait(false);
    }

    private static Node Notice(string text) => new Div
    {
        Class = "wt-notice-box",
        Children = [new Text(text)],
    };

    private static Node SwitchRow(string label, string description, bool isOn, Action<bool> onToggle, bool disabled = false)
    {
        var toggle = new Div
        {
            Class = "wt-switch" + (isOn ? " on" : string.Empty) + (disabled ? " disabled" : string.Empty),
            Role = Role.Switch,
            TabIndex = disabled ? -1 : 0,
            AriaLabel = label,
            Children = [new Div { Class = "wt-switch-knob" }],
        };
        if (!disabled)
        {
            toggle.OnClick = e =>
            {
                e.StopPropagation();
                onToggle(!isOn);
            };
        }

        return new Div
        {
            Class = "wt-field-row",
            Children =
            [
                new Div
                {
                    Class = "wt-field-text",
                    Children =
                    [
                        new Text(label) { Class = "wt-field-label" },
                        new Text(description) { Class = "wt-field-desc" },
                    ],
                },
                toggle,
            ],
        };
    }

    private static Node ChoiceRow(string label, string description, string[] options, int selectedIndex, Action<int> onSelect)
    {
        var choices = new Div { Class = "wt-choice-row" };
        for (int i = 0; i < options.Length; i++)
        {
            int captured = i;
            var choice = new Div
            {
                Class = "wt-choice" + (i == selectedIndex ? " active" : string.Empty),
                Role = Role.Radio,
                TabIndex = 0,
                AriaLabel = label + "：" + options[i],
                Children = [new Text(options[i])],
            };
            choice.OnClick = e =>
            {
                e.StopPropagation();
                onSelect(captured);
            };
            choices.Children.Add(choice);
        }

        return new Div
        {
            Class = "wt-field-row",
            Children =
            [
                new Div
                {
                    Class = "wt-field-text",
                    Children =
                    [
                        new Text(label) { Class = "wt-field-label" },
                        new Text(description) { Class = "wt-field-desc" },
                    ],
                },
                choices,
            ],
        };
    }

    // ---- shortcuts / new task / confirm ----

    public static Node BuildShortcuts(AppModel model, bool animateIn = false)
    {
        (string Action, string Keys)[] rows =
        [
            ("打开命令面板", "Ctrl+K"),
            ("打开设置", "Ctrl+,"),
            ("快捷键面板", "Ctrl+/"),
            ("切换标签页", "Ctrl+1..6"),
            ("下一 / 上一标签页", "Ctrl+Tab / Ctrl+Shift+Tab"),
            ("立即刷新快照", "F5"),
            ("暂停 / 继续刷新", "Space"),
            ("聚焦搜索框", "Ctrl+F"),
            ("全选当前视图进程行", "Ctrl+A"),
            ("复制选中行 (TSV)", "Ctrl+C"),
            ("结束任务", "Delete / Alt+E"),
            ("打开详情 Sheet", "Enter"),
            ("移动选中行", "↑ ↓ PgUp PgDn Home End"),
            ("多选 / 范围选择", "Ctrl / Shift + 点击"),
            ("关闭 Sheet / 菜单 / 清除搜索", "Esc"),
            ("显示 / 隐藏 WinTask", "Ctrl+Alt+Esc（全局）"),
            ("经典菜单栏", "Alt+F / O / V / H"),
            ("调整列宽分隔条", "← → (Shift ±48) / Home 复位"),
            ("列头移动", "Alt+Shift+← / →"),
            ("列表字母定位", "字母 / 数字键（连续输入前缀）"),
            ("列选择 / 自动宽度", "表头右键 / 双击列宽分隔条"),
            ("文件占用查询", "拖入文件到进程页或工具栏“文件占用”"),
        ];

        var table = new Div { Class = "wt-kv" };
        foreach ((string action, string keys) in rows)
        {
            table.Children.Add(UiKit.Kv(action, keys));
        }

        return new Div
        {
            Class = "wt-overlay" + (animateIn ? " wt-motion-in" : string.Empty),
            OnPointerDown = e =>
            {
                e.StopPropagation();
                model.CloseShortcuts();
            },
            Children =
            [
                new Div
                {
                    Class = "wt-dialog wide",
                    OnPointerDown = e => e.StopPropagation(),
                    Children =
                    [
                        new Div
                        {
                            Class = "wt-dialog-header",
                            Children =
                            [
                                new Text("键盘快捷键") { Class = "wt-dialog-title" },
                                new Text("所有核心操作均可键盘完成；分隔条可 Tab 聚焦并用方向键调整") { Class = "wt-dialog-desc" },
                            ],
                        },
                        new Div { Class = "wt-dialog-body", Children = [table] },
                        new Div { Class = "wt-dialog-footer", Children = [UiKit.Button("关闭", model.CloseShortcuts, "primary")] },
                    ],
                },
            ],
        };
    }

    public static Node BuildNewTask(AppModel model, UiState ui, bool animateIn = false)
    {
        var pathInput = new Input
        {
            Value = ui.NewTaskPath,
            Placeholder = "程序路径或名称，例如 notepad.exe",
            AriaLabel = "程序",
            Class = "wt-input",
            OnInput = e => model.SetNewTaskInput(e.Value, model.Ui.Peek().NewTaskArgs),
            OnSubmit = e => _ = model.RequestRunNewTaskAsync(e.Value, model.Ui.Peek().NewTaskArgs),
        };
        var argsInput = new Input
        {
            Value = ui.NewTaskArgs,
            Placeholder = "参数（可选，直接传给 CreateProcess，不经过 shell）",
            AriaLabel = "参数",
            Class = "wt-input",
            OnInput = e => model.SetNewTaskInput(model.Ui.Peek().NewTaskPath, e.Value),
            OnSubmit = e => _ = model.RequestRunNewTaskAsync(model.Ui.Peek().NewTaskPath, e.Value),
        };

        return new Div
        {
            Class = "wt-overlay" + (animateIn ? " wt-motion-in" : string.Empty),
            OnPointerDown = e =>
            {
                e.StopPropagation();
                model.CloseNewTask();
            },
            Children =
            [
                new Div
                {
                    Class = "wt-dialog",
                    OnPointerDown = e => e.StopPropagation(),
                    Children =
                    [
                        new Div
                        {
                            Class = "wt-dialog-header",
                            Children =
                            [
                                new Text("运行新任务") { Class = "wt-dialog-title" },
                                new Text("以标准权限启动程序；不自动提权、不通过 shell 拼接命令") { Class = "wt-dialog-desc" },
                            ],
                        },
                        new Div
                        {
                            Class = "wt-dialog-body",
                            Children =
                            [
                                new Text("程序") { Class = "wt-field-label" },
                                pathInput,
                                new Text("参数") { Class = "wt-field-label" },
                                argsInput,
                            ],
                        },
                        new Div
                        {
                            Class = "wt-dialog-footer",
                            Children =
                            [
                                UiKit.Button("取消", model.CloseNewTask, "ghost"),
                                UiKit.Button("运行", () => _ = model.RequestRunNewTaskAsync(ui.NewTaskPath, ui.NewTaskArgs), "primary"),
                            ],
                        },
                    ],
                },
            ],
        };
    }

    public static Node BuildUpdatePrompt(AppModel model, UiState ui, bool animateIn = false)
    {
        string title = ui.UpdatePhase switch
        {
            UpdateUiPhase.Downloading => "正在下载更新",
            UpdateUiPhase.Ready => "更新包已就绪",
            UpdateUiPhase.Installing => "正在安装更新",
            UpdateUiPhase.Failed => "更新失败",
            _ => "发现新版本",
        };
        var body = new Div { Class = "wt-dialog-body" };
        if (!string.IsNullOrEmpty(ui.UpdateStatus))
        {
            body.Children.Add(new Text(ui.UpdateStatus) { Class = "wt-dialog-desc" });
        }

        if (!string.IsNullOrEmpty(ui.UpdateVersion)
            && ui.UpdatePhase is UpdateUiPhase.Available or UpdateUiPhase.Downloading or UpdateUiPhase.Ready or UpdateUiPhase.Failed)
        {
            var box = new Div { Class = "wt-about-release-box" };
            var head = new Div { Class = "wt-about-release-head" };
            head.Children.Add(new Text($"新版本 v{ui.UpdateVersion}") { Class = "wt-about-release-title" });
            if (ui.UpdateSizeBytes > 0)
            {
                double megabytes = ui.UpdateSizeBytes / (1024.0 * 1024.0);
                head.Children.Add(new Text(string.Create(CultureInfo.InvariantCulture, $"{megabytes:0.0} MB")) { Class = "wt-about-release-size" });
            }

            box.Children.Add(head);
            if (!string.IsNullOrWhiteSpace(ui.UpdateNotes))
            {
                box.Children.Add(new Text(ui.UpdateNotes!) { Class = "wt-about-release-notes" });
            }

            if (ui.UpdatePhase == UpdateUiPhase.Ready)
            {
                box.Children.Add(new Text(ui.UpdateIsSigned
                    ? "已通过 Authenticode 签名校验，可重启并安装更新。"
                    : "未签名构建：该更新包未做代码签名，仅通过 GitHub Release 的 SHA-256 校验；点击“重启并更新”即表示确认安装。")
                {
                    Class = ui.UpdateIsSigned ? "wt-about-verify-ok" : "wt-about-verify-warn",
                });
            }

            body.Children.Add(box);
        }

        if (ui.UpdatePhase == UpdateUiPhase.Downloading)
        {
            int percent = Math.Clamp(ui.UpdateProgressPercent, 0, 100);
            var progressRow = new Div { Class = "wt-about-progress-row" };
            var progress = new Div { Class = "wt-about-progress" };
            progress.Children.Add(new Div
            {
                Class = "wt-about-progress-fill",
                Style = string.Create(CultureInfo.InvariantCulture, $"width:{percent}%;"),
            });
            progressRow.Children.Add(progress);
            progressRow.Children.Add(new Text(string.Create(CultureInfo.InvariantCulture, $"{percent}%")) { Class = "wt-about-progress-pct" });
            body.Children.Add(progressRow);
        }

        var footer = new Div { Class = "wt-dialog-footer" };
        switch (ui.UpdatePhase)
        {
            case UpdateUiPhase.Available:
                footer.Children.Add(UiKit.Button("取消", model.CancelUpdatePrompt, "ghost"));
                footer.Children.Add(UiKit.Button("下载并更新", () => _ = model.DownloadUpdateAsync(), "primary", icon: WtIcons.ArrowDown));
                break;
            case UpdateUiPhase.Downloading:
                footer.Children.Add(UiKit.Button("取消下载", model.CancelUpdateAsync, "ghost", icon: WtIcons.X));
                break;
            case UpdateUiPhase.Ready:
                footer.Children.Add(UiKit.Button("稍后", model.CloseUpdatePrompt, "ghost"));
                footer.Children.Add(UiKit.Button("重启并更新", () => _ = model.InstallPreparedUpdateAsync(), "primary", icon: WtIcons.Refresh));
                break;
            case UpdateUiPhase.Failed:
                if (!string.IsNullOrEmpty(ui.UpdateVersion))
                {
                    footer.Children.Add(UiKit.Button("重试下载", () => _ = model.RetryUpdateDownloadAsync(), "primary", icon: WtIcons.Refresh));
                }

                footer.Children.Add(UiKit.Button("关闭", model.CloseUpdatePrompt, "ghost"));
                break;
            case UpdateUiPhase.Installing:
                break;
            default:
                footer.Children.Add(UiKit.Button("关闭", model.CloseUpdatePrompt, "ghost"));
                break;
        }

        var children = new NodeList
        {
            new Div
            {
                Class = "wt-dialog-header",
                Children = [new Text(title) { Class = "wt-dialog-title" }],
            },
            body,
        };
        if (footer.Children.Count > 0)
        {
            children.Add(footer);
        }

        return new Div
        {
            Class = "wt-overlay" + (animateIn ? " wt-motion-in" : string.Empty),
            OnPointerDown = e => e.StopPropagation(),
            Children =
            [
                new Div
                {
                    Class = "wt-dialog",
                    OnPointerDown = e => e.StopPropagation(),
                    Children = children,
                },
            ],
        };
    }

    public static Node BuildConfirm(AppModel model, PendingConfirmation pending, bool animateIn = false)
    {
        return new Div
        {
            Class = "wt-overlay" + (animateIn ? " wt-motion-in" : string.Empty),
            OnPointerDown = e =>
            {
                e.StopPropagation();
                model.CancelConfirm();
            },
            Children =
            [
                new Div
                {
                    Class = "wt-dialog",
                    OnPointerDown = e => e.StopPropagation(),
                    Children =
                    [
                        new Div
                        {
                            Class = "wt-dialog-header",
                            Children =
                            [
                                new Text(pending.Title) { Class = "wt-dialog-title" },
                                new Text(pending.Message) { Class = "wt-dialog-desc" },
                            ],
                        },
                        new Div
                        {
                            Class = "wt-dialog-footer",
                            Children =
                            [
                                UiKit.Button("取消", model.CancelConfirm, "ghost"),
                                UiKit.Button(pending.ConfirmLabel, model.ConfirmPending, pending.Destructive ? "danger" : "primary"),
                            ],
                        },
                    ],
                },
            ],
        };
    }

    public static Node? BuildToast(Notice? toast, AppModel? model = null)
    {
        if (toast is null)
        {
            return null;
        }

        string cls = toast.Kind switch
        {
            NoticeKind.Success => "wt-toast success",
            NoticeKind.Warning => "wt-toast warning",
            NoticeKind.Error => "wt-toast error",
            _ => "wt-toast",
        };
        AwAUI.Svg.SvgDocument icon = toast.Kind switch
        {
            NoticeKind.Success => WtIcons.Check,
            NoticeKind.Warning => WtIcons.Alert,
            NoticeKind.Error => WtIcons.Alert,
            _ => WtIcons.Info,
        };
        var children = new NodeList
        {
            UiKit.Icon(icon, 16),
            new Text(toast.Message),
        };
        if (toast.Action is { } action)
        {
            children.Add(UiKit.Button(action.Label, () => _ = action.Run(), "small wt-toast-action", icon: WtIcons.Folder));
        }

        children.Add(UiKit.IconButton(
            WtIcons.X,
            () =>
            {
                if (model is not null)
                {
                    model.CloseToast(toast);
                }
            },
            "关闭提示",
            tooltip: toast.Kind is NoticeKind.Warning or NoticeKind.Error ? "关闭并停用警告/错误提示横幅" : "关闭提示",
            size: 14));
        return new Div
        {
            Class = "wt-toast-region",
            Children = [new Div { Class = cls, AriaLabel = "通知", Children = children }],
        };
    }
}
