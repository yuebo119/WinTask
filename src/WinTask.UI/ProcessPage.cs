using System;
using System.Collections.Generic;
using System.Globalization;
using AwAUI.Platform;
using AwAUI.UI;
using WinTask.Domain;
using WinTask.Engine;

namespace WinTask.UI;

/// <summary>Processes page: toolbar/selection bar, virtualized table, context menus and detail sheet.</summary>
public sealed class ProcessPage : Component
{
    public AppModel? Model { get; set; }

    public Ref<Element>? SearchRef { get; set; }

    private ProcessToolbarView? _toolbar;
    private ProcessTable? _table;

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

        SnapshotView snapshot = model.Snapshot.Value;
        UiState ui = model.Ui.Value;
        ProcessViewRow[] viewRows = model.BuildViewRows();
        List<ProcessColumnKey> columns = model.VisibleColumns();
        int rowHeight = model.Settings.Appearance.Density == RowDensity.Compact ? 28 : 32;
        double totalMemory = snapshot.System.Memory.TotalBytes.HasValue ? snapshot.System.Memory.TotalBytes.Value : 0d;

        TableSummary summary = TableSummary.FromSystem(snapshot.System);

        // The toolbar (and its search box) always stays visible; multi-selection actions live in
        // the right-click menu and keyboard shortcuts like Windows 11 Task Manager.
        _toolbar ??= new ProcessToolbarView();
        _toolbar.Model = model;
        _toolbar.SearchRef = SearchRef;
        Node header = _toolbar;

        ProcessTable table = _table ??= new ProcessTable { Model = model };
        table.RowMenu = (row, x, y) => BuildRowMenu(model, snapshot, row, x, y);
        table.GroupMenu = (vr, x, y) => BuildGroupMenu(model, snapshot, vr, x, y);
        table.ColumnMenu = (key, x, y) => BuildColumnMenu(model, snapshot, key, x, y);
        table.Sync(
            model,
            viewRows,
            ui,
            columns,
            rowHeight,
            summary,
            totalMemory,
            summary.NetworkCapacityMbps,
            ShellPage.ResolveDark(model, ui),
            model.Settings.Appearance.HighContrast,
            model.Settings.Appearance.Accent);

        var page = new Div
        {
            Class = "wt-page wt-page-processes",
            AriaLabel = "进程",
        };
        page.Children.Add(header);
        if (DiagnosisUi.HasVisible(model))
        {
            page.Children.Add(DiagnosisUi.BuildStrip(model, maxCards: 3, compact: true, banner: true));
        }

        page.Children.Add(new Div
        {
            Class = "wt-card",
            Children = [table],
        });
        page.OnDragOver = e =>
        {
            if (e.Data.Files.Count > 0 || (e.Data.Uris.Count > 0 && e.Data.Uris[0].IsFile))
            {
                e.Effect = DragDropEffects.Copy;
                e.PreventDefault();
            }
        };
        page.OnDrop = e =>
        {
            string? path = null;
            if (e.Data.Files.Count > 0)
            {
                path = e.Data.Files[0].Path;
            }
            else if (e.Data.Uris.Count > 0 && e.Data.Uris[0].IsFile)
            {
                path = e.Data.Uris[0].LocalPath;
            }

            if (!string.IsNullOrWhiteSpace(path))
            {
                e.PreventDefault();
                e.StopPropagation();
                model.OpenFileOccupancy(path);
            }
        };
        return page;
    }

    internal static Node BuildToolbar(AppModel model, UiState ui, Ref<Element>? searchRef)
    {
        var viewSegment = new Div { Class = "wt-seg", Role = Role.Group, AriaLabel = "进程视图" };
        AddSegment(viewSegment, "应用", ProcessViewMode.Apps, ui.ViewMode, model, WtIcons.Apps);
        AddSegment(viewSegment, "树", ProcessViewMode.Tree, ui.ViewMode, model, WtIcons.Tree);
        AddSegment(viewSegment, "列表", ProcessViewMode.List, ui.ViewMode, model, WtIcons.List);

        var search = ManagementUi.SearchBox(
            ui.Search,
            "搜索名称、PID 或命令行",
            model.SetSearch,
            searchRef,
            toolbar: true,
            onSubmit: value =>
            {
                if (string.IsNullOrEmpty(value))
                {
                    model.SetSearch(string.Empty);
                }
            });

        var pauseButton = UiKit.IconButton(
            ui.Paused ? WtIcons.Play : WtIcons.Pause,
            model.TogglePause,
            ui.Paused ? "继续刷新" : "暂停刷新",
            tooltip: ui.Paused ? "继续刷新 (Space)" : "暂停刷新 (Space)",
            size: 16);

        var intervalButton = new Div
        {
            Class = "wt-btn ghost wt-interval-btn",
            Role = Role.Button,
            TabIndex = 0,
            AriaLabel = "刷新间隔",
            Children =
            [
                new Text(FormatInterval(ui.IntervalSeconds)),
                UiKit.Icon(WtIcons.ChevronDown, 16),
            ],
        };
        intervalButton.OnClick = e =>
        {
            e.StopPropagation();
            double next = ui.IntervalSeconds switch
            {
                0.5 => 1,
                1 => 2,
                2 => 5,
                _ => 0.5,
            };
            model.SetInterval(next);
        };
        intervalButton.Attributes["title"] = "刷新间隔（0.5/1/2/5 秒）";

        var toolbar = new Div
        {
            Class = "wt-toolbar",
            Children =
            [
                search,
                viewSegment,
                new Div { Class = "wt-toolbar-spacer" },
                UiKit.Button("列", model.OpenColumnDialog, "ghost", ariaLabel: "显示列", tooltip: "显示、隐藏和排序列", icon: WtIcons.Columns, toolbar: true),
                UiKit.Button("文件占用", () => model.OpenFileOccupancy(), "ghost", ariaLabel: "文件占用", tooltip: "查询文件或文件夹被哪些进程占用（也可拖入文件）", icon: WtIcons.Folder, toolbar: true),
                UiKit.Button("运行新任务", model.OpenNewTask, "ghost", ariaLabel: "运行新任务", tooltip: "运行新任务", icon: WtIcons.Plus, toolbar: true),
                UiKit.IconButton(WtIcons.Crosshair, () => _ = model.StartWindowPickerAsync(), "拾取窗口", tooltip: "拾取屏幕窗口定位进程", size: 16),
                pauseButton,
                intervalButton,
            ],
        };
        return toolbar;
    }

    private static string FormatInterval(double seconds) =>
        string.Create(CultureInfo.InvariantCulture, $"{seconds:0.#} 秒");

    private static void AddSegment(Div parent, string label, ProcessViewMode mode, ProcessViewMode current, AppModel model, AwAUI.Svg.SvgDocument icon)
    {
        var button = new Div
        {
            Class = "wt-seg-btn" + (mode == current ? " active" : string.Empty),
            Role = Role.Button,
            TabIndex = 0,
            AriaLabel = label + "视图",
            Children = [UiKit.Icon(icon, 16), new Text(label)],
        };
        button.OnClick = e =>
        {
            e.StopPropagation();
            model.SetViewMode(mode);
        };
        parent.Children.Add(button);
    }

    private static List<ProcessRowView> SelectedRows(SnapshotView snapshot, HashSet<ProcessKey> selected)
    {
        var result = new List<ProcessRowView>(selected.Count);
        if (selected.Count == 0)
        {
            return result;
        }

        ProcessRowCollection rows = snapshot.Rows;
        for (int i = 0; i < rows.Length; i++)
        {
            ProcessRowView row = rows[i];
            if (selected.Contains(row.Key))
            {
                result.Add(row);
            }
        }

        return result;
    }

    private static ContextMenuModel BuildRowMenu(AppModel model, SnapshotView snapshot, ProcessRow row, double x, double y)
    {
        UiState ui = model.Ui.Peek();
        if (ui.Selected.Count > 1 && ui.Selected.Contains(row.Key))
        {
            return BuildSelectionMenu(model, snapshot, x, y);
        }

        bool isProtected = ProcessProtectionPolicy.IsHardProtected(row, model.Runtime.SelfPid);
        bool isExplorer = ProcessProtectionPolicy.IsExplorer(row);
        string protectionReason = "受保护进程无法执行此操作";
        var items = new List<ContextMenuItem>
        {
            new("详情", Invoke: () => model.OpenDetail(row)),
        };
        if (row.HasVisibleWindow)
        {
            items.Add(new ContextMenuItem(
                "切换到窗口",
                Invoke: () => _ = model.RequestCommandAsync(new ProcessCommand { Kind = ProcessCommandKind.SwitchToWindow, Target = row.Key, TargetName = row.Name }, row)));
        }

        items.Add(new ContextMenuItem(string.Empty, IsSeparator: true));
        items.Add(new ContextMenuItem(
            "结束任务",
            "Delete",
            Destructive: true,
            Disabled: isProtected,
            DisabledReason: isProtected ? protectionReason : null,
            Invoke: () => _ = model.RequestCommandAsync(AppModel.CreateCommand(ProcessCommandKind.EndProcess, row), row)));
        items.Add(new ContextMenuItem(
            "结束进程树",
            Disabled: isProtected,
            DisabledReason: isProtected ? protectionReason : null,
            Invoke: () => _ = model.RequestEndTreeAsync(row)));
        if (isExplorer)
        {
            items.Add(new ContextMenuItem("重新启动资源管理器", Destructive: true, Invoke: () => _ = model.RequestRestartExplorerAsync()));
        }

        items.Add(new ContextMenuItem(string.Empty, IsSeparator: true));
        items.Add(new ContextMenuItem(
            row.IsSuspended ? "恢复" : "暂停",
            Disabled: isProtected || row.Flags.HasFlag(ProcessFlags.Frozen),
            DisabledReason: isProtected ? protectionReason : row.Flags.HasFlag(ProcessFlags.Frozen) ? "进程已冻结，拒绝暂停或恢复" : null,
            Invoke: () => _ = model.RequestCommandAsync(
                new ProcessCommand { Kind = row.IsSuspended ? ProcessCommandKind.Resume : ProcessCommandKind.Suspend, Target = row.Key, TargetName = row.Name, IsFrozen = row.Flags.HasFlag(ProcessFlags.Frozen) },
                row)));
        items.Add(new ContextMenuItem(
            row.IsEfficiencyMode ? "退出效率模式" : "效率模式",
            Checked: row.IsEfficiencyMode,
            Disabled: isProtected,
            DisabledReason: isProtected ? protectionReason : null,
            Invoke: () => _ = model.RequestSetEfficiencyAsync([row], !row.IsEfficiencyMode)));

        var singleRow = new List<ProcessRowView>(1) { row };
        var priorityItems = BuildPriorityItems(model, singleRow, row.Priority, isProtected, protectionReason);
        items.Add(new ContextMenuItem(
            "设置优先级…",
            Disabled: isProtected,
            DisabledReason: isProtected ? protectionReason : null,
            Invoke: isProtected ? null : () => model.OpenContextMenu(new ContextMenuModel(priorityItems, x, y, "设置优先级"))));
        if (row.HasVisibleWindow)
        {
            items.Add(new ContextMenuItem("窗口操作…", Invoke: () => _ = model.OpenWindowMenuAsync(row, x, y)));
        }

        items.Add(new ContextMenuItem(
            "高级操作…",
            Disabled: isProtected,
            DisabledReason: isProtected ? protectionReason : null,
            Invoke: isProtected ? null : () => model.OpenProcessAdvancedFromContext(row)));
        items.Add(new ContextMenuItem(string.Empty, IsSeparator: true));
        items.Add(new ContextMenuItem("复制", "Ctrl+C", Invoke: () => _ = model.CopyTextAndToastAsync(BuildRowTsv(row), "已复制进程信息")));
        if (!string.IsNullOrWhiteSpace(row.Path))
        {
            items.Add(new ContextMenuItem(
                "打开文件位置",
                Invoke: () => _ = model.RequestCommandAsync(
                    new ProcessCommand { Kind = ProcessCommandKind.OpenFileLocation, Target = row.Key, TargetName = row.Name, ExecutablePath = row.Path },
                    row)));
        }

        return new ContextMenuModel(items, x, y);
    }

    private static ProcessRowView Materialize(ProcessRowView row) => new(row.ToRow());

    private static List<ProcessRowView> Materialize(List<ProcessRowView> rows)
    {
        var result = new List<ProcessRowView>(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            result.Add(Materialize(rows[i]));
        }

        return result;
    }

    private static ContextMenuModel BuildSelectionMenu(AppModel model, SnapshotView snapshot, double x, double y)
    {
        UiState ui = model.Ui.Peek();
        // Closures invoked after later snapshot refreshes must never read pooled column rows;
        // materialize independent copies up front and re-validate ProcessKey identity on click.
        List<ProcessRowView> selectedRows = Materialize(SelectedRows(snapshot, ui.Selected));
        bool anySuspended = false;
        bool allEfficiency = selectedRows.Count > 0;
        bool allProtected = selectedRows.Count > 0;
        for (int i = 0; i < selectedRows.Count; i++)
        {
            ProcessRowView row = selectedRows[i];
            anySuspended |= row.IsSuspended;
            allEfficiency &= row.IsEfficiencyMode;
            allProtected &= ProcessProtectionPolicy.IsHardProtected(row, model.Runtime.SelfPid);
        }

        string protectionReason = "所选进程均受保护";
        var priorityItems = BuildPriorityItems(model, selectedRows, null, allProtected, protectionReason);
        var items = new List<ContextMenuItem>
        {
            new(
                "结束任务",
                "Delete",
                Destructive: true,
                Disabled: allProtected,
                DisabledReason: allProtected ? protectionReason : null,
                Invoke: () => _ = model.RequestBatchCommandAsync(ProcessCommandKind.EndProcess, selectedRows)),
            new(
                allEfficiency ? "退出效率模式" : "效率模式",
                Checked: allEfficiency,
                Disabled: allProtected,
                DisabledReason: allProtected ? protectionReason : null,
                Invoke: () => _ = model.RequestSetEfficiencyAsync(selectedRows, !allEfficiency)),
            new(
                anySuspended ? "恢复" : "暂停",
                Disabled: allProtected,
                DisabledReason: allProtected ? protectionReason : null,
                Invoke: () => _ = model.RequestSuspendResumeAsync(selectedRows, !anySuspended)),
            new(
                "设置优先级…",
                Disabled: allProtected,
                DisabledReason: allProtected ? protectionReason : null,
                Invoke: allProtected ? null : () => model.OpenContextMenu(new ContextMenuModel(priorityItems, x, y, "设置优先级"))),
            new(string.Empty, IsSeparator: true),
            new("复制", "Ctrl+C", Invoke: () => _ = model.CopySelectedAsync(model.BuildViewRows())),
            new("取消选择", Invoke: model.ClearSelection),
        };
        return new ContextMenuModel(items, x, y);
    }

    private static List<ContextMenuItem> BuildPriorityItems(
        AppModel model,
        List<ProcessRowView> rows,
        ProcessPriorityLevel? current,
        bool allProtected,
        string protectionReason)
    {
        rows = Materialize(rows);
        var result = new List<ContextMenuItem>(6);
        foreach (ProcessPriorityLevel priority in new[]
                 {
                     ProcessPriorityLevel.Realtime, ProcessPriorityLevel.High, ProcessPriorityLevel.AboveNormal,
                     ProcessPriorityLevel.Normal, ProcessPriorityLevel.BelowNormal, ProcessPriorityLevel.Idle,
                 })
        {
            ProcessPriorityLevel captured = priority;
            result.Add(new ContextMenuItem(
                PriorityName(captured),
                Checked: current == captured,
                Disabled: allProtected,
                DisabledReason: allProtected ? protectionReason : null,
                Invoke: () =>
                {
                    if (rows.Count == 1)
                    {
                        ProcessRowView only = rows[0];
                        _ = model.RequestCommandAsync(
                            new ProcessCommand { Kind = ProcessCommandKind.SetPriority, Target = only.Key, TargetName = only.Name, Priority = captured },
                            only.ToRow());
                    }
                    else
                    {
                        _ = model.RequestBatchCommandAsync(ProcessCommandKind.SetPriority, rows, captured);
                    }
                }));
        }

        return result;
    }

    private static ContextMenuModel BuildGroupMenu(AppModel model, SnapshotView snapshot, ProcessViewRow viewRow, double x, double y)
    {
        IReadOnlyList<ProcessViewLogic.ProcessGroupMember> groupMembers = model.GetGroupMembers(viewRow.GroupKey);
        var members = new List<ProcessRowView>(groupMembers.Count);
        ProcessRowView? rootMember = null;
        ProcessRow? windowTarget = null;
        for (int i = 0; i < groupMembers.Count; i++)
        {
            ProcessViewLogic.ProcessGroupMember member = groupMembers[i];
            // Materialize before capturing in menu closures: group members reference the current
            // snapshot's pooled columns and may be recycled before the menu item is clicked.
            ProcessRowView candidate = Materialize(member.Row);
            members.Add(candidate);
            if (windowTarget is null && candidate.HasVisibleWindow)
            {
                windowTarget = candidate.ToRow();
            }

            if (rootMember is null && member.Reason is ProcessGroupReason.MainWindow or ProcessGroupReason.GroupRoot)
            {
                rootMember = candidate;
            }
        }

        var items = new List<ContextMenuItem>();
        if (windowTarget is not null)
        {
            items.Add(new ContextMenuItem(
                "切换到窗口",
                Invoke: () => _ = model.RequestCommandAsync(new ProcessCommand { Kind = ProcessCommandKind.SwitchToWindow, Target = windowTarget.Key, TargetName = windowTarget.Name }, windowTarget)));
            items.Add(new ContextMenuItem(string.Empty, IsSeparator: true));
        }

        items.Add(new ContextMenuItem("结束任务", Destructive: true, Invoke: () => _ = model.RequestBatchCommandAsync(ProcessCommandKind.EndProcess, members)));
        items.Add(new ContextMenuItem(
            "结束进程树",
            Destructive: true,
            Invoke: members.Count > 0 ? () => _ = model.RequestEndTreeAsync(rootMember ?? members[0]) : null,
            Disabled: members.Count == 0));
        items.Add(new ContextMenuItem(string.Empty, IsSeparator: true));
        items.Add(new ContextMenuItem("复制分组信息", Invoke: () => _ = model.CopyTextAndToastAsync(BuildGroupTsv(groupMembers), "已复制分组信息")));
        items.Add(new ContextMenuItem(viewRow.IsExpanded ? "折叠分组" : "展开分组", Invoke: () => model.ToggleGroupCollapsed(viewRow.GroupKey)));
        return new ContextMenuModel(items, x, y);
    }

    private static ContextMenuModel BuildColumnMenu(AppModel model, SnapshotView snapshot, ProcessColumnKey key, double x, double y)
    {
        UiState ui = model.Ui.Peek();
        List<ProcessColumnKey> order = ui.ColumnOrder;
        int index = order.IndexOf(key);
        int lastIndex = order.Count - 1;
        var items = new List<ContextMenuItem>
        {
            new("升序排序", Invoke: () => model.SetSort(new ProcessSort(key, Descending: false))),
            new("降序排序", Invoke: () => model.SetSort(new ProcessSort(key, Descending: true))),
            new("恢复默认排序", Invoke: () => model.SetSort(ProcessSort.Default)),
            new(string.Empty, IsSeparator: true),
            new(
                "向左移动",
                Disabled: index <= 0,
                DisabledReason: index <= 0 ? "已位于最左" : null,
                Invoke: () => model.MoveColumn(key, -1)),
            new(
                "向右移动",
                Disabled: index < 0 || index >= lastIndex,
                DisabledReason: index >= lastIndex ? "已位于最右" : null,
                Invoke: () => model.MoveColumn(key, 1)),
            new("列显示…", Invoke: model.OpenColumnDialog),
            new(
                "自动宽度",
                Invoke: () => model.AutoFitColumn(key)),
            new(
                "重置列宽",
                Disabled: !ui.ColumnWidths.ContainsKey(key),
                DisabledReason: ui.ColumnWidths.ContainsKey(key) ? null : "当前列宽为默认值",
                Invoke: () => model.ResetColumnWidth(key)),
            new(
                "资源值：" + (ui.ResourceMode == ResourceDisplayMode.Percent ? "百分比" : "实际值"),
                Invoke: () => model.SetResourceDisplayMode(ui.ResourceMode == ResourceDisplayMode.Percent ? ResourceDisplayMode.Actual : ResourceDisplayMode.Percent)),
            new("恢复默认列", Invoke: model.ResetColumns),
        };
        return new ContextMenuModel(items, x, y);
    }

    private static string PriorityName(ProcessPriorityLevel priority) => ProcessCellFormatter.PriorityText(priority);

    private static string BuildRowTsv(ProcessRow row) =>
        Loc.T("名称\tPID\t状态\tCPU\t内存\t磁盘\t网络\tGPU\t电源\n")
        + string.Join('\t',
            ProcessNameUi.Title(row),
            row.Pid.ToString(CultureInfo.InvariantCulture),
            Loc.T(row.Status),
            MetricFormatter.FormatPercent(row.CpuPercent),
            MetricFormatter.FormatProcessMemory(row.MemoryBytes),
            MetricFormatter.FormatBytesPerSecond(row.DiskBytesPerSecond),
            MetricFormatter.FormatNetworkRate(row.NetworkMbps),
            MetricFormatter.FormatPercent(row.GpuPercent),
            Loc.T(MetricFormatter.FormatPowerLevel(row.Power)));

    private static string BuildGroupTsv(IReadOnlyList<ProcessViewLogic.ProcessGroupMember> members)
    {
        var builder = new System.Text.StringBuilder(Loc.T("名称\tPID\t状态\tCPU\t内存\t归属原因\n"));
        for (int i = 0; i < members.Count; i++)
        {
            ProcessRowView row = members[i].Row;
            builder.Append(ProcessNameUi.Title(row)).Append('\t')
                .Append(row.Pid.ToString(CultureInfo.InvariantCulture)).Append('\t')
                .Append(Loc.T(row.Status)).Append('\t')
                .Append(MetricFormatter.FormatPercent(row.CpuPercent)).Append('\t')
                .Append(MetricFormatter.FormatProcessMemory(row.MemoryBytes)).Append('\t')
                .AppendLine(Loc.T(GroupReasonFull(members[i].Reason)));
        }

        return builder.ToString();
    }

    internal static string GroupReasonShort(ProcessGroupReason reason) => reason switch
    {
        ProcessGroupReason.MainWindow => "主窗口",
        ProcessGroupReason.GroupRoot => "后台主进程",
        ProcessGroupReason.SameExecutable => "同一程序",
        ProcessGroupReason.ChildProcess => "子进程",
        ProcessGroupReason.SameIdentity => "应用身份",
        ProcessGroupReason.WorkUnitOwner => "Work Unit 归属",
        ProcessGroupReason.PackageIdentity => "包身份",
        ProcessGroupReason.AppUserModelId => "应用标识",
        _ => string.Empty,
    };

    internal static string GroupReasonFull(ProcessGroupReason reason) => reason switch
    {
        ProcessGroupReason.MainWindow => "主窗口进程",
        ProcessGroupReason.GroupRoot => "后台应用主进程",
        ProcessGroupReason.SameExecutable => "同一可执行文件",
        ProcessGroupReason.ChildProcess => "子进程树",
        ProcessGroupReason.SameIdentity => "同一应用身份",
        ProcessGroupReason.WorkUnitOwner => "Work Unit 应用归属",
        ProcessGroupReason.PackageIdentity => "同一应用包身份",
        ProcessGroupReason.AppUserModelId => "同一应用标识（AUMID）",
        _ => string.Empty,
    };

    private static ProcessRow CurrentDetailRow(AppModel model, ProcessRow fallback)
    {
        ProcessRow? live = model.DetailLiveRow;
        return live is not null && live.Key.Equals(fallback.Key) ? live : fallback;
    }

    private static Text DetailBoundText(
        AppModel model,
        State<int>? liveRevision,
        ProcessRow fallback,
        Func<ProcessRow, string> provider,
        string? className = null)
    {
        Text text = liveRevision is null
            ? new Text(provider(fallback))
            : Text.Bind(() =>
            {
                _ = liveRevision.Value;
                return Loc.T(provider(CurrentDetailRow(model, fallback)));
            });
        if (!string.IsNullOrEmpty(className))
        {
            text.Class = className;
        }

        return text;
    }

    private static Div DetailBoundKv(
        AppModel model,
        State<int>? liveRevision,
        ProcessRow fallback,
        string key,
        Func<ProcessRow, string?> provider,
        string extraClass = "")
    {
        return new Div
        {
            Class = "wt-kv-row",
            Children =
            [
                new Text(key) { Class = "wt-kv-key" },
                DetailBoundText(
                    model,
                    liveRevision,
                    fallback,
                    row =>
                    {
                        string? value = provider(row);
                        return string.IsNullOrEmpty(value) ? MetricFormatter.NotAvailable : value;
                    },
                    "wt-kv-value" + (string.IsNullOrEmpty(extraClass) ? string.Empty : " " + extraClass)),
            ],
        };
    }

    private static Div DetailBoundStat(
        AppModel model,
        State<int>? liveRevision,
        ProcessRow fallback,
        string label,
        Func<ProcessRow, string> valueProvider,
        Func<ProcessRow, string> subProvider)
    {
        return new Div
        {
            Class = "wt-detail-stat",
            Children =
            [
                new Text(label) { Class = "wt-detail-stat-label" },
                DetailBoundText(model, liveRevision, fallback, valueProvider, "wt-detail-stat-value"),
                DetailBoundText(model, liveRevision, fallback, subProvider, "wt-detail-stat-sub"),
            ],
        };
    }

    private sealed class DetailPowerView : Component
    {
        public AppModel? Model { get; set; }

        public ProcessRow? FallbackRow { get; set; }

        public State<int>? LiveRevision { get; set; }

        protected override Node Build()
        {
            if (LiveRevision is not null)
            {
                _ = LiveRevision.Value;
            }

            ProcessRow? row = FallbackRow;
            if (Model?.DetailLiveRow is { } live && (row is null || live.Key.Equals(row.Key)))
            {
                row = live;
            }

            return UiKit.PowerBars(row?.Power, Loc.T(MetricFormatter.FormatPowerLevel(row?.Power)));
        }

        protected override bool PropsEqual(Component other) =>
            other is DetailPowerView view
            && ReferenceEquals(Model, view.Model)
            && Equals(FallbackRow, view.FallbackRow)
            && ReferenceEquals(LiveRevision, view.LiveRevision);

        protected override void AdoptProps(Component other)
        {
            if (other is not DetailPowerView view)
            {
                return;
            }

            Model = view.Model;
            FallbackRow = view.FallbackRow;
            LiveRevision = view.LiveRevision;
        }
    }

    /// <summary>Builds the non-modal right-side detail sheet (448 px) for the selected process.</summary>
    public static Node? BuildDetailSheet(AppModel model, UiState ui, SnapshotView snapshot, State<int>? liveRevision = null)
    {
        model.DetailBuildCount++;
        if (!ui.DetailOpen || ui.DetailKey is not { } key)
        {
            return null;
        }

        ProcessRow? baseRow = null;
        ProcessRowCollection rows = snapshot.Rows;
        for (int i = 0; i < rows.Length; i++)
        {
            if (rows[i].Key.Equals(key))
            {
                baseRow = rows[i].ToRow();
                break;
            }
        }

        ProcessRow? displayRow = baseRow is null ? null : UiKit.MergeMetadata(baseRow, ui.DetailMetadata);
        var body = new NodeList();
        var badges = new NodeList();
        string? displayTitle = displayRow is null ? null : ProcessNameUi.Title(displayRow);
        string? displayExe = displayRow is null ? null : ProcessNameUi.ExeHint(displayRow);
        string subText = baseRow is null
            ? "该进程已不在当前快照中"
            : displayExe is null
                ? string.Create(CultureInfo.InvariantCulture, $"PID {baseRow.Pid} · {DisplayStatus(baseRow.Status)}")
                : string.Create(CultureInfo.InvariantCulture, $"PID {baseRow.Pid} · {displayExe} · {DisplayStatus(baseRow.Status)}");
        Node? detailIcon = null;
        if (displayRow is not null)
        {
            string? iconPath = displayRow.PackageLogoPath ?? displayRow.Path;
            ImageSource? detailIconSource = model.Icons.GetOrRequest(displayRow.Key, displayRow.Name, iconPath);
            detailIcon = UiKit.ProcessIcon(detailIconSource, displayTitle ?? displayRow.Name, ProcessViewLogic.GroupKeyOf(displayRow, model.Settings.ProcessTable.GroupingMode), large: true);
        }

        Node header = ManagementUi.SheetHeader(
            Loc.Protected(displayTitle ?? "进程已退出"),
            subText,
            badges,
            model.CloseDetail,
            detailIcon);

        if (baseRow is not null && displayRow is not null)
        {
            ProcessRow row = displayRow;
            bool isProtected = ProcessProtectionPolicy.IsHardProtected(row, model.Runtime.SelfPid);
            badges.Add(BuildStatusDisplay(row.Status));
            if (row.Is32Bit)
            {
                badges.Add(UiKit.Badge(Loc.T("32 位"), "bitness"));
            }

            if (isProtected)
            {
                badges.Add(UiKit.Badge("受保护", "hung"));
            }

            if (row.IsElevated)
            {
                badges.Add(UiKit.Badge("已提升", "efficiency"));
            }

            if (row.IsEfficiencyMode && row.Status != "效率模式")
            {
                badges.Add(UiKit.Badge("效率模式", "efficiency"));
            }

            if (row.IsSuspended && row.Status != "已挂起")
            {
                badges.Add(UiKit.Badge("已挂起", "suspended"));
            }

            var actions = new Div { Class = "wt-sheet-actions" };
            actions.Children.Add(UiKit.Button(
                "结束任务",
                () => _ = model.RequestCommandAsync(AppModel.CreateCommand(ProcessCommandKind.EndProcess, row), row),
                "danger-soft small",
                disabled: isProtected,
                tooltip: isProtected ? "受保护进程无法结束" : null,
                icon: WtIcons.Square));
            bool efficiency = row.IsEfficiencyMode || row.Status == "效率模式";
            actions.Children.Add(UiKit.Button(
                efficiency ? "退出效率模式" : "效率模式",
                () => _ = model.RequestSetEfficiencyAsync([row], !efficiency),
                "small",
                disabled: isProtected,
                tooltip: isProtected ? "受保护进程无法切换效率模式" : null,
                icon: WtIcons.Zap));
            actions.Children.Add(UiKit.Button(
                "打开文件位置",
                () => _ = model.RequestCommandAsync(new ProcessCommand { Kind = ProcessCommandKind.OpenFileLocation, Target = row.Key, TargetName = row.Name, ExecutablePath = row.Path }, row),
                "small",
                disabled: string.IsNullOrWhiteSpace(row.Path),
                tooltip: string.IsNullOrWhiteSpace(row.Path) ? "缺少可执行文件路径" : null,
                icon: WtIcons.Folder));
            actions.Children.Add(UiKit.Button(
                "切换到窗口",
                () => _ = model.RequestCommandAsync(new ProcessCommand { Kind = ProcessCommandKind.SwitchToWindow, Target = row.Key, TargetName = row.Name }, row),
                "ghost small",
                disabled: !row.HasVisibleWindow,
                tooltip: row.HasVisibleWindow ? null : "该进程没有可见窗口",
                icon: WtIcons.External));
            actions.Children.Add(UiKit.Button(
                "高级设置…",
                () => model.OpenProcessAdvancedFromContext(row),
                "ghost small",
                disabled: isProtected,
                tooltip: isProtected ? "受保护进程无法修改高级设置" : "CPU 亲和性、I/O 优先级、内存优先级与 CPU 集",
                icon: WtIcons.Sliders));
            actions.Children.Add(UiKit.Button(
                "复制详情",
                () => _ = model.CopyTextAndToastAsync(BuildDetailText(model, CurrentDetailRow(model, row), model.Snapshot.Peek()), "已复制详情"),
                "ghost small",
                icon: WtIcons.Copy));

            // Resource usage cards (2-column grid).
            var resourceSection = new Div { Class = "wt-sheet-section" };
            resourceSection.Children.Add(new Text("资源") { Class = "wt-section-title" });
            var resourceGrid = new Div { Class = "wt-detail-grid" };
            resourceGrid.Children.Add(DetailBoundStat(
                model,
                liveRevision,
                row,
                "CPU",
                r => MetricFormatter.FormatPercent(r.CpuPercent),
                r => "标准口径 · 旧 TM 口径 " + MetricFormatter.FormatPercent(r.CpuUtilityPercent)));
            resourceGrid.Children.Add(DetailBoundStat(
                model,
                liveRevision,
                row,
                "内存 · Private Working Set",
                r => MetricFormatter.FormatProcessMemory(r.MemoryBytes),
                r => "工作集 " + MetricFormatter.FormatBytes(r.WorkingSetBytes) + " · 提交 " + MetricFormatter.FormatBytes(r.CommitBytes)));
            resourceGrid.Children.Add(DetailBoundStat(
                model,
                liveRevision,
                row,
                "磁盘（读 + 写）",
                r =>
                {
                    double? diskTotal = r.ReadBytesPerSecond is null && r.WriteBytesPerSecond is null
                        ? null
                        : (r.ReadBytesPerSecond ?? 0) + (r.WriteBytesPerSecond ?? 0);
                    return MetricFormatter.FormatBytesPerSecond(diskTotal);
                },
                r =>
                {
                    double? diskTotal = r.ReadBytesPerSecond is null && r.WriteBytesPerSecond is null
                        ? null
                        : (r.ReadBytesPerSecond ?? 0) + (r.WriteBytesPerSecond ?? 0);
                    double? otherIo = r.OtherBytesPerSecond;
                    double? allIo = diskTotal is null && otherIo is null ? null : (diskTotal ?? 0) + (otherIo ?? 0);
                    return "读 " + MetricFormatter.FormatBytesPerSecond(r.ReadBytesPerSecond)
                        + " · 写 " + MetricFormatter.FormatBytesPerSecond(r.WriteBytesPerSecond)
                        + " · 其他 " + MetricFormatter.FormatBytesPerSecond(otherIo)
                        + " · 总计 " + MetricFormatter.FormatBytesPerSecond(allIo);
                }));
            resourceGrid.Children.Add(DetailBoundStat(
                model,
                liveRevision,
                row,
                "网络",
                r => MetricFormatter.FormatNetworkRate(r.NetworkMbps),
                r => r.NetworkMbps is null ? "ETW 按 PID · 当前不可用" : "ETW 按 PID 归属"));
            resourceGrid.Children.Add(DetailBoundStat(
                model,
                liveRevision,
                row,
                "GPU · 最忙引擎",
                r => MetricFormatter.FormatPercent(r.GpuPercent),
                r => "引擎：" + (r.GpuEngine ?? MetricFormatter.NotAvailable)));
            resourceGrid.Children.Add(new Div
            {
                Class = "wt-detail-stat",
                Children =
                [
                    new Text("电源使用情况（估算）") { Class = "wt-detail-stat-label" },
                    new DetailPowerView
                    {
                        Model = model,
                        FallbackRow = row,
                        LiveRevision = liveRevision,
                    },
                    new Text("非功耗测量") { Class = "wt-detail-stat-sub" },
                ],
            });
            resourceSection.Children.Add(resourceGrid);
            body.Add(resourceSection);

            // CPU sparkline card (last 60 s). The ring's zero-copy live view avoids copying arrays each tick.
            body.Add(new Div
            {
                Class = "wt-info-card wt-detail-card",
                Children =
                [
                    new Div
                    {
                        Class = "wt-detail-card-head",
                        Children =
                        [
                            new Text("CPU 使用率") { Class = "wt-detail-card-title" },
                            new Text("最近 60 秒") { Class = "wt-detail-card-sub" },
                        ],
                    },
                    new Div
                    {
                        Class = "wt-detail-spark",
                        Children =
                        [
                            new StaticChartAreaView
                            {
                                SeriesA = model.DetailCpuHistory.Ordered,
                                Max = 100,
                                ColorA = "#3b82f6",
                                Width = 320,
                                Height = 58,
                                Dark = ShellPage.ResolveDark(model, ui),
                                LiveRevision = liveRevision,
                            },
                        ],
                    },
                ],
            });

            // Identity card.
            var identitySection = new Div { Class = "wt-sheet-card" };
            identitySection.Children.Add(new Div
            {
                Class = "wt-detail-card-head",
                Children =
                [
                    new Text("身份") { Class = "wt-detail-card-title" },
                    new Text("按需解析 · 有界缓存") { Class = "wt-detail-card-sub" },
                ],
            });
            var identityKv = new Div { Class = "wt-kv-list" };
            if (ui.DetailMetadata is null && string.IsNullOrEmpty(ui.DetailMetadataError) && string.IsNullOrEmpty(row.Path))
            {
                identityKv.Children.Add(UiKit.Kv("路径", "正在读取…"));
            }
            else
            {
                identityKv.Children.Add(UiKit.Kv("路径", Loc.Protected(SensitiveDisplay.Text(model, row.Path ?? ui.DetailMetadataError))));
            }

            identityKv.Children.Add(UiKit.Kv("命令行", Loc.Protected(SensitiveDisplay.Text(model, row.CommandLine ?? "—")), "mono"));
            identityKv.Children.Add(row.ParentPid == 0
                ? UiKit.Kv("父进程", "—")
                : DetailBoundKv(model, liveRevision, row, "父进程", r => FindParentText(model.Snapshot.Peek(), r.ParentPid)));
            identityKv.Children.Add(UiKit.Kv("用户", Loc.Protected(SensitiveDisplay.Text(model, row.UserName ?? "—"))));
            identityKv.Children.Add(UiKit.Kv("发布者", Loc.Protected(row.Publisher ?? "—")));
            identityKv.Children.Add(UiKit.Kv("签名", Loc.T(row.Signature ?? "—")));
            identityKv.Children.Add(UiKit.Kv("启动时间", UiKit.FormatStartTime(row.StartTimeUtc)));
            identitySection.Children.Add(identityKv);
            body.Add(identitySection);
            body.Add(BuildFileTrustCard(model, row));

            // Details card.
            var detailsSection = new Div { Class = "wt-sheet-card" };
            detailsSection.Children.Add(new Div
            {
                Class = "wt-detail-card-head",
                Children =
                [
                    new Text("详细信息") { Class = "wt-detail-card-title" },
                    new Text("进程快照 · 当前采样") { Class = "wt-detail-card-sub" },
                ],
            });
            var detailsKv = new Div { Class = "wt-kv-list" };
            detailsKv.Children.Add(UiKit.Kv("PID", row.Pid.ToString(CultureInfo.InvariantCulture)));
            detailsKv.Children.Add(UiKit.Kv("可执行文件", Loc.Protected(row.Name)));
            detailsKv.Children.Add(DetailBoundKv(model, liveRevision, row, "线程数", r => r.ThreadCount.ToString(CultureInfo.InvariantCulture)));
            detailsKv.Children.Add(DetailBoundKv(model, liveRevision, row, "句柄数", r => r.HandleCount.ToString(CultureInfo.InvariantCulture)));
            detailsKv.Children.Add(DetailBoundKv(model, liveRevision, row, "优先级", r => PriorityName(r.Priority)));
            detailsKv.Children.Add(DetailBoundKv(model, liveRevision, row, "会话", r => r.SessionId.ToString(CultureInfo.InvariantCulture)));
            ProcessViewLogic.ProcessGroupMembership? membership = model.FindGroupMembership(row.Key);
            string groupDisplay = membership is { GroupTitle.Length: > 0 } titled
                ? titled.GroupTitle
                : !string.IsNullOrWhiteSpace(row.GroupName) && !Grouping.IsInternalKey(row.GroupName)
                    ? row.GroupName!
                    : Grouping.NameFor(row.Name, row.Path);
            detailsKv.Children.Add(UiKit.Kv("分组", Loc.Protected(groupDisplay)));
            if (membership is { } groupInfo && groupInfo.Reason != ProcessGroupReason.None)
            {
                string reasonText = Loc.T(GroupReasonFull(groupInfo.Reason));
                if (groupInfo.Reason == ProcessGroupReason.ChildProcess && row.ParentPid != 0)
                {
                    reasonText += string.Create(CultureInfo.InvariantCulture, $" · PID {row.ParentPid}");
                }

                detailsKv.Children.Add(UiKit.Kv("归属原因", reasonText));
            }
            detailsKv.Children.Add(DetailBoundKv(model, liveRevision, row, "工作集（Private WS）", r => MetricFormatter.FormatBytes(r.WorkingSetBytes)));
            detailsKv.Children.Add(DetailBoundKv(model, liveRevision, row, "提交大小", r => MetricFormatter.FormatBytes(r.CommitBytes)));
            detailsKv.Children.Add(DetailBoundKv(
                model,
                liveRevision,
                row,
                "共享（近似）",
                r => MetricFormatter.FormatBytes(r.WorkingSetBytes is { } ws && r.MemoryBytes is { } pws ? Math.Max(0d, ws - pws) : null)));
            detailsKv.Children.Add(DetailBoundKv(model, liveRevision, row, "磁盘读取", r => MetricFormatter.FormatBytesPerSecond(r.ReadBytesPerSecond)));
            detailsKv.Children.Add(DetailBoundKv(model, liveRevision, row, "磁盘写入", r => MetricFormatter.FormatBytesPerSecond(r.WriteBytesPerSecond)));
            detailsKv.Children.Add(DetailBoundKv(model, liveRevision, row, "其他 I/O", r => MetricFormatter.FormatBytesPerSecond(r.OtherBytesPerSecond)));
            detailsKv.Children.Add(DetailBoundKv(
                model,
                liveRevision,
                row,
                "总 I/O（读 + 写 + 其他）",
                r => MetricFormatter.FormatBytesPerSecond(
                    r.ReadBytesPerSecond is null && r.WriteBytesPerSecond is null && r.OtherBytesPerSecond is null
                        ? null
                        : (r.ReadBytesPerSecond ?? 0) + (r.WriteBytesPerSecond ?? 0) + (r.OtherBytesPerSecond ?? 0))));
            detailsKv.Children.Add(DetailBoundKv(model, liveRevision, row, "读取 IOPS", r => MetricFormatter.FormatIops(r.ReadOperationsPerSecond)));
            detailsKv.Children.Add(DetailBoundKv(model, liveRevision, row, "写入 IOPS", r => MetricFormatter.FormatIops(r.WriteOperationsPerSecond)));
            detailsKv.Children.Add(DetailBoundKv(model, liveRevision, row, "其他 IOPS", r => MetricFormatter.FormatIops(r.OtherOperationsPerSecond)));
            detailsKv.Children.Add(DetailBoundKv(model, liveRevision, row, "网络发送", r => MetricFormatter.FormatBytesPerSecond(r.NetworkSendBytesPerSecond)));
            detailsKv.Children.Add(DetailBoundKv(model, liveRevision, row, "网络接收", r => MetricFormatter.FormatBytesPerSecond(r.NetworkReceiveBytesPerSecond)));
            detailsKv.Children.Add(DetailBoundKv(model, liveRevision, row, "GPU 引擎", r => r.GpuEngine));
            detailsKv.Children.Add(DetailBoundKv(model, liveRevision, row, "GPU 专用内存", r => MetricFormatter.FormatBytes(r.GpuDedicatedMemoryBytes)));
            detailsKv.Children.Add(UiKit.Kv("创建标识", row.Key.CreationTime100ns.ToString(CultureInfo.InvariantCulture)));
            if (row.UserSid is not null)
            {
                detailsKv.Children.Add(UiKit.Kv("用户 SID", Loc.Protected(SensitiveDisplay.Text(model, row.UserSid)), "mono"));
            }

            detailsSection.Children.Add(detailsKv);
            body.Add(detailsSection);

            if (string.Equals(row.Name, "svchost.exe", StringComparison.OrdinalIgnoreCase))
            {
                var hostedCard = new Div { Class = "wt-sheet-card" };
                hostedCard.Children.Add(new Div
                {
                    Class = "wt-detail-card-head",
                    Children =
                    [
                        new Text("承载服务") { Class = "wt-detail-card-title" },
                        new Text("按 PID 关联服务控制管理器") { Class = "wt-detail-card-sub" },
                    ],
                });
                IReadOnlyList<ServiceInfo> hosted = model.DetailHostedServices.Value;
                if (hosted.Count == 0)
                {
                    hostedCard.Children.Add(new Text("未发现承载服务或正在读取") { Class = "wt-field-desc" });
                }
                else
                {
                    var hostedKv = new Div { Class = "wt-kv-list" };
                    for (int i = 0; i < hosted.Count; i++)
                    {
                        ServiceInfo service = hosted[i];
                        hostedKv.Children.Add(UiKit.Kv(service.Name, service.DisplayName));
                    }

                    hostedCard.Children.Add(hostedKv);
                }

                body.Add(hostedCard);
            }

            // Windows owned by this process.
            var windowsCard = new Div { Class = "wt-sheet-card" };
            windowsCard.Children.Add(new Div
            {
                Class = "wt-detail-card-head",
                Children =
                [
                    new Text("窗口") { Class = "wt-detail-card-title" },
                    new Text("仅任务栏窗口 · 校验窗口句柄与进程身份") { Class = "wt-detail-card-sub" },
                ],
            });
            IReadOnlyList<WindowInfo> windows = model.DetailWindows.Value;
            if (windows.Count == 0)
            {
                windowsCard.Children.Add(new Text(row.HasVisibleWindow ? "正在读取窗口或窗口已关闭" : "该进程没有可见窗口") { Class = "wt-field-desc" });
            }
            else
            {
                for (int i = 0; i < windows.Count; i++)
                {
                    WindowInfo window = windows[i];
                    var windowRow = new Div { Class = "wt-window-row" };
                    windowRow.Children.Add(new Text(window.Title) { Class = "wt-window-title" });
                    var windowActions = new Div { Class = "wt-window-actions" };
                    WindowInfo capturedWindow = window;
                    windowActions.Children.Add(UiKit.Button("置前", () => model.RequestWindowAction(capturedWindow, WindowActionKind.BringToFront), "ghost small"));
                    windowActions.Children.Add(UiKit.Button("最小化", () => model.RequestWindowAction(capturedWindow, WindowActionKind.Minimize), "ghost small"));
                    windowActions.Children.Add(UiKit.Button("最大化", () => model.RequestWindowAction(capturedWindow, WindowActionKind.Maximize), "ghost small"));
                    windowActions.Children.Add(UiKit.Button("关闭", () => model.RequestWindowAction(capturedWindow, WindowActionKind.Close), "danger-soft small"));
                    windowRow.Children.Add(windowActions);
                    windowsCard.Children.Add(windowRow);
                }
            }

            body.Add(windowsCard);
            body.Add(BuildDiagnosticsCard(model, ui, row));

            return new DetailSheetPanel
            {
                Model = model,
                AriaLabel = "进程详情",
                Header = header,
                Actions = actions,
                Body = new Div { Class = "wt-sheet-body", Children = body },
            };
        }

        return new DetailSheetPanel
        {
            Model = model,
            AriaLabel = "进程详情",
            Header = header,
            Body = new Div { Class = "wt-sheet-body", Children = body },
        };
    }

    private static Node BuildFileTrustCard(AppModel model, ProcessRowView row)
    {
        _ = row;
        var card = new Div { Class = "wt-sheet-card wt-trust-card" };
        card.Children.Add(new Div
        {
            Class = "wt-detail-card-head",
            Children =
            [
                new Text("文件签名与校验") { Class = "wt-detail-card-title" },
                new Text("只读 · 确认来源与完整性") { Class = "wt-detail-card-sub" },
            ],
        });

        SignatureInfo? signature = model.DetailSignature.Value;
        if (model.DetailSignatureLoading.Value && signature is null)
        {
            card.Children.Add(new Text("正在读取签名与 SHA-256…") { Class = "wt-diag-note" });
        }
        else if (signature is not null)
        {
            string status = signature.IsSigned switch
            {
                true => signature.IsValid ? "已签名 · 有效" : "已签名 · 无效",
                false => "未签名",
                _ => MetricFormatter.NotAvailable,
            };
            var kv = new Div { Class = "wt-kv-list" };
            kv.Children.Add(UiKit.Kv("签名状态", status));
            kv.Children.Add(UiKit.Kv("签名者", signature.Signer));
            kv.Children.Add(UiKit.Kv("SHA-256", signature.HashSha256, "mono"));
            if (!string.IsNullOrEmpty(signature.Reason))
            {
                kv.Children.Add(UiKit.Kv("说明", signature.Reason));
            }

            card.Children.Add(kv);
            if (!string.IsNullOrEmpty(signature.HashSha256))
            {
                string hash = signature.HashSha256!;
                var actions = new Div { Class = "wt-trust-actions" };
                actions.Children.Add(UiKit.Button(
                    "复制 SHA-256",
                    () => _ = model.CopyTextAndToastAsync(hash, "已复制 SHA-256"),
                    "ghost small",
                    tooltip: "复制完整的 SHA-256 校验值"));
                card.Children.Add(actions);
            }
        }
        else if (!string.IsNullOrEmpty(model.DetailSignatureError.Value))
        {
            card.Children.Add(UiKit.Kv("签名状态", model.DetailSignatureError.Value));
        }

        card.Children.Add(new Text("用于确认可执行文件来源与完整性；仅展示签名与哈希，不会修改文件或上传数据。") { Class = "wt-diag-note" });
        return card;
    }

    private static Node BuildToolRow(string title, string description, Node action)
    {
        return new Div
        {
            Class = "wt-detail-tool",
            Children =
            [
                new Div
                {
                    Class = "wt-detail-tool-main",
                    Children =
                    [
                        new Text(title) { Class = "wt-detail-tool-title" },
                        new Text(description) { Class = "wt-detail-tool-desc" },
                    ],
                },
                new Div { Class = "wt-detail-tool-action", Children = [action] },
            ],
        };
    }

    private static Node BuildDiagnosticsCard(AppModel model, UiState ui, ProcessRowView row)
    {
        _ = ui;
        var card = new Div { Class = "wt-sheet-card wt-diag-detail-card" };
        card.Children.Add(new Div
        {
            Class = "wt-detail-card-head",
            Children =
            [
                new Text("诊断与排障") { Class = "wt-detail-card-title" },
                new Text("只读检查与排障工具 · 写入前确认") { Class = "wt-detail-card-sub" },
            ],
        });

        // Wait chain (0.3-030/031): read-only troubleshooting.
        var waitSection = new Div { Class = "wt-diag-section wt-diag-section-first" };
        var waitHead = new Div { Class = "wt-diag-section-head" };
        waitHead.Children.Add(new Text("等待链分析（WCT）") { Class = "wt-diag-section-title" });
        waitHead.Children.Add(UiKit.Button(
            model.DetailWaitChainLoading.Value ? "分析中…" : "分析等待链",
            () => _ = model.LoadDetailWaitChainAsync(row.Key),
            "small",
            disabled: model.DetailWaitChainLoading.Value || model.Runtime.WaitChain is null,
            tooltip: model.Runtime.WaitChain is null ? "当前环境不支持等待链分析（WCT）" : "只读查询线程等待的进程、锁或对象"));
        waitSection.Children.Add(waitHead);
        waitSection.Children.Add(new Text("当进程无响应、长时间未返回或疑似卡顿时，检查线程被哪些进程、锁或对象阻塞。查询只读，不会结束、暂停或修改进程；部分受保护或跨用户进程需要相应权限。") { Class = "wt-diag-note" });
        WaitChainResult? chain = model.DetailWaitChain.Value;
        if (chain is not null)
        {
            if (!chain.IsComplete)
            {
                waitSection.Children.Add(new Text("部分结果：权限不足或链路超出上限，以下信息可能不完整。") { Class = "wt-diag-note" });
            }

            if (chain.Nodes.Count == 0)
            {
                waitSection.Children.Add(new Text("未发现等待链节点。") { Class = "wt-diag-note" });
            }
            else
            {
                var chainList = new Div { Class = "wt-diag-chain" };
                for (int i = 0; i < chain.Nodes.Count; i++)
                {
                    WaitChainNode node = chain.Nodes[i];
                    string kind = Loc.T(node.Kind switch
                    {
                        WaitChainNodeKind.Thread => "线程",
                        WaitChainNodeKind.Process => "进程",
                        WaitChainNodeKind.CriticalSection => "临界区",
                        WaitChainNodeKind.Mutex => "互斥体",
                        WaitChainNodeKind.Semaphore => "信号量",
                        WaitChainNodeKind.Event => "事件",
                        WaitChainNodeKind.Alpc => "ALPC",
                        WaitChainNodeKind.Com => "COM",
                        _ => "对象",
                    }, "waitchain");
                    string text = "#" + (node.Index + 1).ToString(CultureInfo.InvariantCulture) + " " + kind + " · " + node.Name
                        + (string.IsNullOrEmpty(node.ObjectName) ? string.Empty : " · " + node.ObjectName)
                        + (string.IsNullOrEmpty(node.StatusText) ? string.Empty : " · " + Loc.T(node.StatusText))
                        + (node.IsDeadlock ? " · " + Loc.T("死锁") : string.Empty);
                    bool canJump = node.Pid != 0;
                    var nodeRow = new Div
                    {
                        Class = "wt-diag-chain-node" + (node.IsDeadlock ? " deadlock" : string.Empty) + (canJump ? " clickable" : string.Empty),
                        Role = canJump ? Role.Button : Role.None,
                        TabIndex = canJump ? 0 : -1,
                        Children = [new Text(text)],
                    };
                    if (canJump)
                    {
                        WaitChainNode captured = node;
                        nodeRow.OnClick = e =>
                        {
                            e.StopPropagation();
                            model.NavigateToProcess(null, captured.Pid, captured.Name);
                        };
                    }

                    chainList.Children.Add(nodeRow);
                }

                waitSection.Children.Add(chainList);
            }
        }
        else if (!string.IsNullOrEmpty(model.DetailWaitChainError.Value))
        {
            waitSection.Children.Add(new Text(model.DetailWaitChainError.Value!) { Class = "wt-diag-note" });
        }
        else if (!model.DetailWaitChainLoading.Value && row.IsSuspended)
        {
            waitSection.Children.Add(new Text("进程已挂起，可分析等待链定位阻塞对象。") { Class = "wt-diag-note" });
        }

        card.Children.Add(waitSection);

        // Troubleshooting tools: explicit consequences before use.
        var toolsSection = new Div { Class = "wt-diag-section" };
        toolsSection.Children.Add(new Text("排障工具") { Class = "wt-diag-section-title" });
        var tools = new Div { Class = "wt-detail-tools" };
        bool dumpAvailable = model.Runtime.ProcessDiagnostics is not null;
        tools.Children.Add(BuildToolRow(
            "创建进程转储（.dmp）",
            "保存进程内存快照，用于分析崩溃、卡死或异常。转储可能包含敏感数据，仅写入本机默认文档目录；创建前会要求确认，不会自动上传或重试。",
            UiKit.Button(
                "创建转储…",
                () => model.RequestCreateDump(row.Key, row.Name),
                "ghost small",
                disabled: !dumpAvailable,
                tooltip: dumpAvailable ? "选择保存位置并确认后创建用户态转储（仅写入本机）" : "当前环境不支持创建进程转储")));

        bool watched = false;
        if (model.Runtime.History is { } history)
        {
            IReadOnlyList<HistoryWatchEntry> entries = history.WatchedProcesses;
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].Key == row.Key)
                {
                    watched = true;
                    break;
                }
            }

            tools.Children.Add(BuildToolRow(
                "历史观察",
                "在历史页持续保留该进程的采样与事件，便于事后回溯。数据仅保存在本机，受历史保留策略和容量上限限制；可随时停止观察。",
                UiKit.Button(
                    watched ? "停止观察" : "开始观察",
                    () => _ = model.ToggleWatchProcessAsync(row.Key, row.Name),
                    "ghost small",
                    tooltip: watched ? "停止在历史页观察该进程" : "在历史页观察该进程")));
        }
        else
        {
            tools.Children.Add(BuildToolRow(
                "历史观察",
                "当前环境未启用历史记录，无法观察此进程。",
                UiKit.Button(
                    "开始观察",
                    () => { },
                    "ghost small",
                    disabled: true,
                    tooltip: "当前环境未启用历史记录")));
        }

        toolsSection.Children.Add(tools);
        card.Children.Add(toolsSection);

        // Leak hints (0.3-042).
        IReadOnlyList<LeakHint> leakHints = model.LeakHints.Value;
        for (int i = 0; i < leakHints.Count; i++)
        {
            LeakHint hint = leakHints[i];
            if (hint.Key != row.Key)
            {
                continue;
            }

            var leakRow = new Div { Class = "wt-diag-leak" };
            leakRow.Children.Add(new Text("资源泄漏提示") { Class = "wt-diag-section-title" });
            leakRow.Children.Add(new Text(hint.Explanation) { Class = "wt-diag-note" });
            var leakActions = new Div { Class = "wt-diag-actions" };
            leakActions.Children.Add(UiKit.Button("忽略此提示", () =>
            {
                if (!model.Settings.History.IgnoredLeakKeys.Contains(hint.Key.ToString()))
                {
                    model.Settings.History.IgnoredLeakKeys.Add(hint.Key.ToString());
                }

                _ = model.SaveSettingsAsync();
                _ = model.LoadDiagnosisAsync(force: true);
                model.ShowToast("已忽略该进程的泄漏提示（可在 设置 → 历史 中恢复）", NoticeKind.Info);
            }, "ghost small", tooltip: "不再对此进程显示该提示（可在 设置 → 历史 中恢复）"));
            leakRow.Children.Add(leakActions);
            card.Children.Add(leakRow);
        }

        return card;
    }

    private static string FindParentText(SnapshotView snapshot, uint parentPid)
    {
        ProcessRowCollection rows = snapshot.Rows;
        for (int i = 0; i < rows.Length; i++)
        {
            if (rows[i].Pid == parentPid)
            {
                return ProcessNameUi.AccessibleName(rows[i]) + string.Create(CultureInfo.InvariantCulture, $"（PID {parentPid}）");
            }
        }

        return string.Create(CultureInfo.InvariantCulture, $"PID {parentPid}（已退出）");
    }

    internal static string BuildDetailText(AppModel model, ProcessRow row, SnapshotView snapshot)
    {
        _ = snapshot;
        double? shared = row.WorkingSetBytes is { } ws && row.MemoryBytes is { } pws ? Math.Max(0d, ws - pws) : null;
        double? detailTotalIo = row.ReadBytesPerSecond is null && row.WriteBytesPerSecond is null && row.OtherBytesPerSecond is null
            ? null
            : (row.ReadBytesPerSecond ?? 0) + (row.WriteBytesPerSecond ?? 0) + (row.OtherBytesPerSecond ?? 0);
        string friendlyTitle = ProcessNameUi.Title(row);
        var lines = new System.Collections.Generic.List<string>
        {
            Loc.T(string.Create(CultureInfo.InvariantCulture, $"名称: {Loc.Data(friendlyTitle)}")),
        };
        if (!string.Equals(friendlyTitle, row.Name, StringComparison.OrdinalIgnoreCase))
        {
            lines.Add(Loc.T(string.Create(CultureInfo.InvariantCulture, $"可执行文件: {Loc.Data(row.Name)}")));
        }

        lines.AddRange(
        [
            Loc.T(string.Create(CultureInfo.InvariantCulture, $"PID: {row.Pid}")),
            Loc.T(string.Create(CultureInfo.InvariantCulture, $"状态: {Loc.T(DisplayStatus(row.Status))}")),
            Loc.T(string.Create(CultureInfo.InvariantCulture, $"CPU: {MetricFormatter.FormatPercent(row.CpuPercent)} / CPU Utility {MetricFormatter.FormatPercent(row.CpuUtilityPercent)}")),
            Loc.T(string.Create(CultureInfo.InvariantCulture, $"内存: {MetricFormatter.FormatProcessMemory(row.MemoryBytes)} / 工作集 {MetricFormatter.FormatBytes(row.WorkingSetBytes)} / 提交 {MetricFormatter.FormatBytes(row.CommitBytes)} / 共享(近似) {MetricFormatter.FormatBytes(shared)}")),
            Loc.T(string.Create(CultureInfo.InvariantCulture, $"磁盘: {MetricFormatter.FormatBytesPerSecond(row.DiskBytesPerSecond)}（读 {MetricFormatter.FormatBytesPerSecond(row.ReadBytesPerSecond)} / 写 {MetricFormatter.FormatBytesPerSecond(row.WriteBytesPerSecond)} / 其他 {MetricFormatter.FormatBytesPerSecond(row.OtherBytesPerSecond)} / 总 {MetricFormatter.FormatBytesPerSecond(detailTotalIo)} / IOPS 读 {MetricFormatter.FormatIops(row.ReadOperationsPerSecond)} 写 {MetricFormatter.FormatIops(row.WriteOperationsPerSecond)} 其他 {MetricFormatter.FormatIops(row.OtherOperationsPerSecond)}）")),
            Loc.T(string.Create(CultureInfo.InvariantCulture, $"网络: {MetricFormatter.FormatNetworkRate(row.NetworkMbps)}（发送 {MetricFormatter.FormatBytesPerSecond(row.NetworkSendBytesPerSecond)} / 接收 {MetricFormatter.FormatBytesPerSecond(row.NetworkReceiveBytesPerSecond)}）")),
            Loc.T(string.Create(CultureInfo.InvariantCulture, $"GPU: {MetricFormatter.FormatPercent(row.GpuPercent)} / 引擎 {Loc.Data(row.GpuEngine ?? "—")} / 专用内存 {MetricFormatter.FormatBytes(row.GpuDedicatedMemoryBytes)}")),
            Loc.T(string.Create(CultureInfo.InvariantCulture, $"电源: {Loc.T(MetricFormatter.FormatPowerLevel(row.Power))}")),
            Loc.T(string.Create(CultureInfo.InvariantCulture, $"路径: {Loc.Data(SensitiveDisplay.Text(model, row.Path ?? "—"))}")),
            Loc.T(string.Create(CultureInfo.InvariantCulture, $"命令行: {Loc.Data(SensitiveDisplay.Text(model, row.CommandLine ?? "—"))}")),
            Loc.T(string.Create(CultureInfo.InvariantCulture, $"用户: {Loc.Data(SensitiveDisplay.Text(model, row.UserName ?? "—"))}")),
            Loc.T(string.Create(CultureInfo.InvariantCulture, $"父进程 PID: {row.ParentPid}")),
            Loc.T(string.Create(CultureInfo.InvariantCulture, $"发布者/签名: {Loc.Data(row.Publisher ?? "—")} / {Loc.T(row.Signature ?? "—")}")),
            Loc.T(string.Create(CultureInfo.InvariantCulture, $"优先级: {Loc.T(PriorityName(row.Priority))} · 会话 {row.SessionId}")),
            Loc.T(string.Create(CultureInfo.InvariantCulture, $"线程/句柄: {row.ThreadCount}/{row.HandleCount}")),
            Loc.T(string.Create(CultureInfo.InvariantCulture, $"启动时间: {UiKit.FormatStartTime(row.StartTimeUtc)}")),
        ]);
        return string.Join('\n', lines);
    }

    private static Node DetailStat(string label, string value, string sub) => ManagementUi.DetailStat(label, value, sub);

    private static string DisplayStatus(string status) => status is "效率模式" or "已挂起" or "无响应" ? status : "运行中";

    private static Node BuildStatusDisplay(string status)
    {
        string cls = status switch
        {
            "效率模式" => "wt-st eff",
            "已挂起" => "wt-st susp",
            "无响应" => "wt-st hang",
            _ => "wt-st run",
        };
        return new Span(DisplayStatus(status)) { Class = cls };
    }
}
