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
        double totalDisk = 0d;
        for (int i = 0; i < snapshot.System.Disks.Count; i++)
        {
            DiskDeviceMetrics disk = snapshot.System.Disks[i];
            totalDisk += (disk.ReadBytesPerSecond.HasValue ? disk.ReadBytesPerSecond.Value : 0d)
                + (disk.WriteBytesPerSecond.HasValue ? disk.WriteBytesPerSecond.Value : 0d);
        }

        double totalNetwork = 0d;
        for (int i = 0; i < snapshot.System.NetworkAdapters.Count; i++)
        {
            NetworkAdapterMetrics adapter = snapshot.System.NetworkAdapters[i];
            totalNetwork += (adapter.SendMbps.HasValue ? adapter.SendMbps.Value : 0d)
                + (adapter.ReceiveMbps.HasValue ? adapter.ReceiveMbps.Value : 0d);
        }

        // The toolbar (and its search box) always stays visible; multi-selection actions live in
        // the right-click menu and keyboard shortcuts like Windows 11 Task Manager.
        Node header = BuildToolbar(model, snapshot, ui);

        var table = new ProcessTable
        {
            Model = model,
            Rows = viewRows,
            Columns = columns,
            Widths = ui.ColumnWidths,
            Selected = ui.Selected,
            RowHeight = rowHeight,
            IconRevision = ui.IconRevision,
            Dark = ShellPage.ResolveDark(model, ui),
            HighContrast = model.Settings.Appearance.HighContrast,
            TotalMemoryBytes = totalMemory,
            ResourcePercentMode = ui.ResourceMode == ResourceDisplayMode.Percent,
            TotalDiskBytesPerSecond = totalDisk,
            TotalNetworkMbps = totalNetwork,
            Summary = TableSummary.FromSystem(snapshot.System),
            RowMenu = (row, x, y) => BuildRowMenu(model, snapshot, row, x, y),
            GroupMenu = (vr, x, y) => BuildGroupMenu(model, snapshot, vr, x, y),
            ColumnMenu = (key, x, y) => BuildColumnMenu(model, snapshot, key, x, y),
        };

        var page = new Div
        {
            Class = "wt-page wt-page-processes",
            AriaLabel = "进程",
            Children =
            [
                header,
                new Div
                {
                    Class = "wt-card",
                    Children = [table],
                },
            ],
        };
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

    private Node BuildToolbar(AppModel model, SnapshotView snapshot, UiState ui)
    {
        var viewSegment = new Div { Class = "wt-seg", Role = Role.Group, AriaLabel = "进程视图" };
        AddSegment(viewSegment, "应用", ProcessViewMode.Apps, ui.ViewMode, model, WtIcons.Apps);
        AddSegment(viewSegment, "树", ProcessViewMode.Tree, ui.ViewMode, model, WtIcons.Tree);
        AddSegment(viewSegment, "列表", ProcessViewMode.List, ui.ViewMode, model, WtIcons.List);

        var searchInput = new Input
        {
            Value = ui.Search,
            Placeholder = "搜索名称、PID 或命令行",
            AriaLabel = "搜索进程",
            Ref = SearchRef,
            OnInput = e => model.SetSearch(e.Value),
            OnSubmit = e =>
            {
                if (string.IsNullOrEmpty(e.Value))
                {
                    model.SetSearch(string.Empty);
                }
            },
        };
        var search = new Div
        {
            Class = "wt-search",
            Children =
            [
                UiKit.Icon(WtIcons.Search, 14, "wt-search-icon"),
                searchInput,
                new Span("Ctrl F") { Class = "wt-kbd" },
            ],
        };

        var columnsButton = new Div
        {
            Class = "wt-btn ghost",
            Role = Role.Button,
            TabIndex = 0,
            AriaLabel = "显示列",
            Children = [UiKit.Icon(WtIcons.Columns, 14), new Text("列")],
        };
        columnsButton.OnClick = e =>
        {
            e.StopPropagation();
            model.OpenColumnDialog();
        };

        var pauseButton = new Div
        {
            Class = "wt-btn ghost icon",
            Role = Role.Button,
            TabIndex = 0,
            AriaLabel = ui.Paused ? "继续刷新" : "暂停刷新",
            Children = [UiKit.Icon(ui.Paused ? WtIcons.Play : WtIcons.Pause, 15)],
        };
        pauseButton.OnClick = e =>
        {
            e.StopPropagation();
            model.TogglePause();
        };
        pauseButton.Attributes["title"] = ui.Paused ? "继续刷新 (Space)" : "暂停刷新 (Space)";

        var intervalButton = new Div
        {
            Class = "wt-btn ghost wt-interval-btn",
            Role = Role.Button,
            TabIndex = 0,
            AriaLabel = "刷新间隔",
            Children =
            [
                new Text(FormatInterval(ui.IntervalSeconds)),
                UiKit.Icon(WtIcons.ChevronDown, 12),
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
                viewSegment,
                search,
                new Div { Class = "wt-toolbar-spacer" },
                columnsButton,
                UiKit.Button("文件占用", () => model.OpenFileOccupancy(), "ghost", ariaLabel: "文件占用", tooltip: "查询文件或文件夹被哪些进程占用（也可拖入文件）", icon: WtIcons.Folder),
                UiKit.Button("运行新任务", model.OpenNewTask, "ghost", icon: WtIcons.Plus),
                UiKit.IconButton(WtIcons.Search, () => _ = model.StartWindowPickerAsync(), "拾取窗口", tooltip: "拾取屏幕窗口定位进程"),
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
            Children = [UiKit.Icon(icon, 13), new Text(label)],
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

    private static List<ContextMenuItem> BuildColumnPickerItems(AppModel model)
    {
        UiState ui = model.Ui.Peek();
        var items = new List<ContextMenuItem>();
        foreach (ProcessColumnKey key in ProcessRow.AllColumns)
        {
            bool isName = key == ProcessColumnKey.Name;
            bool visible = isName || !ui.HiddenColumns.Contains(key);
            items.Add(new ContextMenuItem(
                ProcessColumnLayout.Title(key),
                Checked: visible,
                Disabled: isName,
                DisabledReason: isName ? "名称列固定显示" : null,
                Invoke: isName ? null : () => model.ToggleColumn(key)));
        }

        items.Add(new ContextMenuItem(string.Empty, IsSeparator: true));
        items.Add(new ContextMenuItem("恢复默认列", Invoke: model.ResetColumns));
        return items;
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
            new(
                "切换到窗口",
                Disabled: !row.HasVisibleWindow,
                DisabledReason: row.HasVisibleWindow ? null : "该进程没有可见窗口",
                Invoke: () => _ = model.RequestCommandAsync(new ProcessCommand { Kind = ProcessCommandKind.SwitchToWindow, Target = row.Key, TargetName = row.Name }, row)),
            new(string.Empty, IsSeparator: true),
            new(
                "结束任务",
                "Delete",
                Destructive: true,
                Disabled: isProtected,
                DisabledReason: isProtected ? protectionReason : null,
                Invoke: () => _ = model.RequestCommandAsync(AppModel.CreateCommand(ProcessCommandKind.EndProcess, row), row)),
            new(
                "结束进程树",
                Disabled: isProtected,
                DisabledReason: isProtected ? protectionReason : null,
                Invoke: () => _ = model.RequestEndTreeAsync(row)),
        };
        if (isExplorer)
        {
            items.Add(new ContextMenuItem("重新启动", Destructive: true, Invoke: () => _ = model.RequestRestartExplorerAsync()));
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

        var priorityItems = new List<ContextMenuItem>();
        foreach (ProcessPriorityLevel priority in new[]
                 {
                     ProcessPriorityLevel.Realtime, ProcessPriorityLevel.High, ProcessPriorityLevel.AboveNormal,
                     ProcessPriorityLevel.Normal, ProcessPriorityLevel.BelowNormal, ProcessPriorityLevel.Idle,
                 })
        {
            ProcessPriorityLevel captured = priority;
            priorityItems.Add(new ContextMenuItem(
                PriorityName(captured),
                Checked: row.Priority == captured,
                Disabled: isProtected,
                DisabledReason: isProtected ? protectionReason : null,
                Invoke: () => _ = model.RequestCommandAsync(
                    new ProcessCommand { Kind = ProcessCommandKind.SetPriority, Target = row.Key, TargetName = row.Name, Priority = captured },
                    row)));
        }

        items.Add(new ContextMenuItem("设置优先级", Children: priorityItems));
        items.Add(new ContextMenuItem(
            "窗口操作",
            Disabled: !row.HasVisibleWindow,
            DisabledReason: row.HasVisibleWindow ? null : "该进程没有可见窗口",
            Invoke: row.HasVisibleWindow ? () => _ = model.OpenWindowMenuAsync(row, x, y) : null));
        items.Add(new ContextMenuItem(
            "诊断与高级",
            Children:
            [
                new ContextMenuItem("设置亲和性 / 高级操作…", Disabled: isProtected, DisabledReason: isProtected ? protectionReason : null, Invoke: isProtected ? null : () => model.OpenProcessAdvancedFromContext(row)),
                new ContextMenuItem("I/O 优先级", Children:
                [
                    new ContextMenuItem("低", Invoke: () => model.RequestQuickIoPriority(row, IoPriorityLevel.Low)),
                    new ContextMenuItem("正常", Invoke: () => model.RequestQuickIoPriority(row, IoPriorityLevel.Normal)),
                    new ContextMenuItem("高", Invoke: () => model.RequestQuickIoPriority(row, IoPriorityLevel.High)),
                ]),
                new ContextMenuItem("内存优先级", Children:
                [
                    new ContextMenuItem("1 最低", Invoke: () => model.RequestQuickMemoryPriority(row, 1)),
                    new ContextMenuItem("2 低", Invoke: () => model.RequestQuickMemoryPriority(row, 2)),
                    new ContextMenuItem("3 中", Invoke: () => model.RequestQuickMemoryPriority(row, 3)),
                    new ContextMenuItem("4 低于正常", Invoke: () => model.RequestQuickMemoryPriority(row, 4)),
                    new ContextMenuItem("5 正常", Invoke: () => model.RequestQuickMemoryPriority(row, 5)),
                ]),
                new ContextMenuItem("分析等待链（0.3.0）", Disabled: true, DisabledReason: "0.3.0 开放"),
                new ContextMenuItem("创建转储文件（0.3.0）", Disabled: true, DisabledReason: "0.3.0 开放"),
            ]));
        items.Add(new ContextMenuItem(string.Empty, IsSeparator: true));
        items.Add(new ContextMenuItem("复制", "Ctrl+C", Invoke: () => _ = model.CopyTextAndToastAsync(BuildRowTsv(row), "已复制进程信息")));
        items.Add(new ContextMenuItem(
            "打开文件位置",
            Disabled: string.IsNullOrWhiteSpace(row.Path),
            DisabledReason: string.IsNullOrWhiteSpace(row.Path) ? "缺少可执行文件路径" : null,
            Invoke: () => _ = model.RequestCommandAsync(
                new ProcessCommand { Kind = ProcessCommandKind.OpenFileLocation, Target = row.Key, TargetName = row.Name, ExecutablePath = row.Path },
                row)));

        return new ContextMenuModel(items, x, y);
    }

    private static ContextMenuModel BuildSelectionMenu(AppModel model, SnapshotView snapshot, double x, double y)
    {
        UiState ui = model.Ui.Peek();
        List<ProcessRowView> selectedRows = SelectedRows(snapshot, ui.Selected);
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
        var priorityItems = new List<ContextMenuItem>();
        foreach (ProcessPriorityLevel priority in new[]
                 {
                     ProcessPriorityLevel.Realtime, ProcessPriorityLevel.High, ProcessPriorityLevel.AboveNormal,
                     ProcessPriorityLevel.Normal, ProcessPriorityLevel.BelowNormal, ProcessPriorityLevel.Idle,
                 })
        {
            ProcessPriorityLevel captured = priority;
            priorityItems.Add(new ContextMenuItem(
                PriorityName(captured),
                Disabled: allProtected,
                DisabledReason: allProtected ? protectionReason : null,
                Invoke: () => _ = model.RequestBatchCommandAsync(ProcessCommandKind.SetPriority, selectedRows, captured)));
        }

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
            new("设置优先级", Children: priorityItems),
            new(string.Empty, IsSeparator: true),
            new("复制", "Ctrl+C", Invoke: () => _ = model.CopySelectedAsync(model.BuildViewRows())),
            new("取消选择", Invoke: model.ClearSelection),
        };
        return new ContextMenuModel(items, x, y);
    }

    private static ContextMenuModel BuildGroupMenu(AppModel model, SnapshotView snapshot, ProcessViewRow viewRow, double x, double y)
    {
        var members = new List<ProcessRowView>();
        ProcessRowCollection rows = snapshot.Rows;
        for (int i = 0; i < rows.Length; i++)
        {
            ProcessRowView candidate = rows[i];
            if (string.Equals(ProcessViewLogic.GroupKeyOf(candidate), viewRow.GroupKey, StringComparison.OrdinalIgnoreCase))
            {
                members.Add(candidate);
            }
        }

        ProcessRow? windowTarget = null;
        for (int i = 0; i < members.Count; i++)
        {
            if (members[i].HasVisibleWindow)
            {
                windowTarget = members[i].ToRow();
                break;
            }
        }

        var items = new List<ContextMenuItem>
        {
            new(
                "切换到窗口",
                Disabled: windowTarget is null,
                DisabledReason: windowTarget is null ? "该分组没有可见窗口" : null,
                Invoke: windowTarget is not null ? () => _ = model.RequestCommandAsync(new ProcessCommand { Kind = ProcessCommandKind.SwitchToWindow, Target = windowTarget.Key, TargetName = windowTarget.Name }, windowTarget) : null),
            new(string.Empty, IsSeparator: true),
            new("结束任务", Destructive: true, Invoke: () => _ = model.RequestBatchCommandAsync(ProcessCommandKind.EndProcess, members)),
            new("结束进程树", Destructive: true, Invoke: members.Count > 0 ? () => _ = model.RequestEndTreeAsync(members[0]) : null, Disabled: members.Count == 0),
            new(string.Empty, IsSeparator: true),
            new("复制分组（TSV）", Invoke: () => _ = model.CopyTextAndToastAsync(BuildGroupTsv(members), "已复制分组信息")),
            new(viewRow.IsExpanded ? "折叠分组" : "展开分组", Invoke: () => model.ToggleGroupCollapsed(viewRow.GroupKey)),
        };
        return new ContextMenuModel(items, x, y);
    }

    private static ContextMenuModel BuildColumnMenu(AppModel model, SnapshotView snapshot, ProcessColumnKey key, double x, double y)
    {
        UiState ui = model.Ui.Peek();
        List<ProcessColumnKey> order = ui.ColumnOrder;
        int index = order.IndexOf(key);
        int firstMovable = 1;
        int lastIndex = order.Count - 1;
        var items = new List<ContextMenuItem>
        {
            new("升序排序", Invoke: () => model.SetSort(new ProcessSort(key, Descending: false))),
            new("降序排序", Invoke: () => model.SetSort(new ProcessSort(key, Descending: true))),
            new("恢复默认排序", Invoke: () => model.SetSort(ProcessSort.Default)),
            new(string.Empty, IsSeparator: true),
            new(
                "向左移动",
                Disabled: key == ProcessColumnKey.Name || index <= firstMovable,
                DisabledReason: key == ProcessColumnKey.Name ? "名称列固定在最前" : index <= firstMovable ? "已位于最左" : null,
                Invoke: () => model.MoveColumn(key, -1)),
            new(
                "向右移动",
                Disabled: key == ProcessColumnKey.Name || index < 0 || index >= lastIndex,
                DisabledReason: key == ProcessColumnKey.Name ? "名称列固定在最前" : index >= lastIndex ? "已位于最右" : null,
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
                "资源值显示",
                Children:
                [
                    new ContextMenuItem("实际值", Checked: ui.ResourceMode == ResourceDisplayMode.Actual, Invoke: () => model.SetResourceDisplayMode(ResourceDisplayMode.Actual)),
                    new ContextMenuItem("百分比", Checked: ui.ResourceMode == ResourceDisplayMode.Percent, Invoke: () => model.SetResourceDisplayMode(ResourceDisplayMode.Percent)),
                ]),
            new("恢复默认列", Invoke: model.ResetColumns),
        };
        return new ContextMenuModel(items, x, y);
    }

    private static string PriorityName(ProcessPriorityLevel priority) => ProcessCellFormatter.PriorityText(priority);

    private static string BuildRowTsv(ProcessRow row) =>
        Loc.T("名称\tPID\t状态\tCPU\t内存\t磁盘\t网络\tGPU\t电源\n")
        + string.Join('\t',
            row.Name,
            row.Pid.ToString(CultureInfo.InvariantCulture),
            Loc.T(row.Status),
            MetricFormatter.FormatPercent(row.CpuPercent),
            MetricFormatter.FormatProcessMemory(row.MemoryBytes),
            MetricFormatter.FormatBytesPerSecond(row.DiskBytesPerSecond),
            MetricFormatter.FormatNetworkRate(row.NetworkMbps),
            MetricFormatter.FormatPercent(row.GpuPercent),
            Loc.T(MetricFormatter.FormatPowerLevel(row.Power)));

    private static string BuildGroupTsv(IReadOnlyList<ProcessRowView> members)
    {
        var builder = new System.Text.StringBuilder(Loc.T("名称\tPID\t状态\tCPU\t内存\n"));
        for (int i = 0; i < members.Count; i++)
        {
            ProcessRowView row = members[i];
            builder.Append(row.Name).Append('\t')
                .Append(row.Pid.ToString(CultureInfo.InvariantCulture)).Append('\t')
                .Append(Loc.T(row.Status)).Append('\t')
                .Append(MetricFormatter.FormatPercent(row.CpuPercent)).Append('\t')
                .AppendLine(MetricFormatter.FormatProcessMemory(row.MemoryBytes));
        }

        return builder.ToString();
    }

    /// <summary>Builds the non-modal right-side detail sheet (448 px) for the selected process.</summary>
    public static Node? BuildDetailSheet(AppModel model, UiState ui, SnapshotView snapshot)
    {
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
        var badges = new Div { Class = "wt-sheet-badges" };
        var titleBlock = new Div
        {
            Class = "wt-sheet-title-block",
            Children =
            [
                new Text(displayRow?.Name ?? "进程已退出") { Class = "wt-sheet-title" },
                new Text(baseRow is null ? "该进程已不在当前快照中" : string.Create(CultureInfo.InvariantCulture, $"PID {baseRow.Pid} · {DisplayStatus(baseRow.Status)}")) { Class = "wt-sheet-sub" },
                badges,
            ],
        };
        var headerMain = new Div { Class = "wt-sheet-head-main" };
        if (displayRow is not null)
        {
            ImageSource? detailIcon = model.Icons.GetOrRequest(displayRow.Key, displayRow.Name, displayRow.Path);
            headerMain.Children.Add(UiKit.ProcessIcon(detailIcon, displayRow.Name, ProcessViewLogic.GroupKeyOf(displayRow), large: true));
        }

        headerMain.Children.Add(titleBlock);
        var header = new Div
        {
            Class = "wt-sheet-header",
            Children =
            [
                headerMain,
                UiKit.IconButton(WtIcons.X, model.CloseDetail, "关闭详情", size: 15),
            ],
        };

        if (baseRow is not null && displayRow is not null)
        {
            ProcessRow row = displayRow;
            bool isProtected = ProcessProtectionPolicy.IsHardProtected(row, model.Runtime.SelfPid);
            badges.Children.Add(BuildStatusDisplay(row.Status));
            if (isProtected)
            {
                badges.Children.Add(UiKit.Badge("受保护", "hung"));
            }

            if (row.IsElevated)
            {
                badges.Children.Add(UiKit.Badge("已提升", "efficiency"));
            }

            if (row.IsEfficiencyMode && row.Status != "效率模式")
            {
                badges.Children.Add(UiKit.Badge("效率模式", "efficiency"));
            }

            if (row.IsSuspended && row.Status != "已挂起")
            {
                badges.Children.Add(UiKit.Badge("已挂起", "suspended"));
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
                () => _ = model.CopyTextAndToastAsync(BuildDetailText(model, row, snapshot), "已复制详情"),
                "ghost small",
                icon: WtIcons.Copy));

            // Resource usage cards (2-column grid).
            var resourceSection = new Div { Class = "wt-sheet-section" };
            resourceSection.Children.Add(new Text("资源") { Class = "wt-section-title" });
            var resourceGrid = new Div { Class = "wt-detail-grid" };
            double? diskTotal = row.ReadBytesPerSecond is null && row.WriteBytesPerSecond is null
                ? null
                : (row.ReadBytesPerSecond ?? 0) + (row.WriteBytesPerSecond ?? 0);
            resourceGrid.Children.Add(DetailStat(
                "CPU",
                MetricFormatter.FormatPercent(row.CpuPercent),
                "标准口径 · 旧 TM 口径 " + MetricFormatter.FormatPercent(row.CpuUtilityPercent)));
            resourceGrid.Children.Add(DetailStat(
                "内存 · Private Working Set",
                MetricFormatter.FormatProcessMemory(row.MemoryBytes),
                "工作集 " + MetricFormatter.FormatBytes(row.WorkingSetBytes) + " · 提交 " + MetricFormatter.FormatBytes(row.CommitBytes)));
            resourceGrid.Children.Add(DetailStat(
                "磁盘",
                MetricFormatter.FormatBytesPerSecond(diskTotal),
                "读 " + MetricFormatter.FormatBytesPerSecond(row.ReadBytesPerSecond) + " · 写 " + MetricFormatter.FormatBytesPerSecond(row.WriteBytesPerSecond)));
            resourceGrid.Children.Add(DetailStat(
                "网络",
                MetricFormatter.FormatNetworkRate(row.NetworkMbps),
                row.NetworkMbps is null ? "ETW 按 PID · 当前不可用" : "ETW 按 PID 归属"));
            resourceGrid.Children.Add(DetailStat(
                "GPU · 最忙引擎",
                MetricFormatter.FormatPercent(row.GpuPercent),
                "引擎：" + (row.GpuEngine ?? MetricFormatter.NotAvailable)));
            resourceGrid.Children.Add(new Div
            {
                Class = "wt-detail-stat",
                Children =
                [
                    new Text("电源使用情况（估算）") { Class = "wt-detail-stat-label" },
                    UiKit.PowerBars(row.Power, MetricFormatter.FormatPowerLevel(row.Power)),
                    new Text("非功耗测量") { Class = "wt-detail-stat-sub" },
                ],
            });
            resourceSection.Children.Add(resourceGrid);
            body.Add(resourceSection);

            // CPU sparkline card (last 60 s).
            double?[] ordered = model.DetailCpuHistory.ToOrderedArray();
            int take = Math.Min(60, ordered.Length);
            var cpuSeries = new double?[take];
            Array.Copy(ordered, ordered.Length - take, cpuSeries, 0, take);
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
                    new Div { Class = "wt-detail-spark", Children = [Charts.Area(cpuSeries, null, 100, "#3b82f6", null, 320, 58)] },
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
                identityKv.Children.Add(UiKit.Kv("路径", row.Path ?? ui.DetailMetadataError));
            }

            identityKv.Children.Add(UiKit.Kv("命令行", row.CommandLine ?? "—", "mono"));
            identityKv.Children.Add(UiKit.Kv("父进程", row.ParentPid == 0 ? "—" : FindParentText(snapshot, row.ParentPid)));
            identityKv.Children.Add(UiKit.Kv("用户", row.UserName ?? "—"));
            identityKv.Children.Add(UiKit.Kv("发布者", row.Publisher ?? "—"));
            identityKv.Children.Add(UiKit.Kv("签名", row.Signature ?? "—"));
            identityKv.Children.Add(UiKit.Kv("启动时间", UiKit.FormatStartTime(row.StartTimeUtc)));
            identitySection.Children.Add(identityKv);
            body.Add(identitySection);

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
            detailsKv.Children.Add(UiKit.Kv("线程数", row.ThreadCount.ToString(CultureInfo.InvariantCulture)));
            detailsKv.Children.Add(UiKit.Kv("句柄数", row.HandleCount.ToString(CultureInfo.InvariantCulture)));
            detailsKv.Children.Add(UiKit.Kv("优先级", PriorityName(row.Priority)));
            detailsKv.Children.Add(UiKit.Kv("会话", row.SessionId.ToString(CultureInfo.InvariantCulture)));
            detailsKv.Children.Add(UiKit.Kv("分组", row.GroupName ?? ProcessViewLogic.GroupKeyOf(row)));
            detailsKv.Children.Add(UiKit.Kv("工作集（Private WS）", MetricFormatter.FormatBytes(row.WorkingSetBytes)));
            detailsKv.Children.Add(UiKit.Kv("提交大小", MetricFormatter.FormatBytes(row.CommitBytes)));
            double? sharedBytes = row.WorkingSetBytes is { } ws && row.MemoryBytes is { } pws ? Math.Max(0d, ws - pws) : null;
            detailsKv.Children.Add(UiKit.Kv("共享（近似）", MetricFormatter.FormatBytes(sharedBytes)));
            detailsKv.Children.Add(UiKit.Kv("磁盘读取", MetricFormatter.FormatBytesPerSecond(row.ReadBytesPerSecond)));
            detailsKv.Children.Add(UiKit.Kv("磁盘写入", MetricFormatter.FormatBytesPerSecond(row.WriteBytesPerSecond)));
            detailsKv.Children.Add(UiKit.Kv("网络发送", MetricFormatter.FormatBytesPerSecond(row.NetworkSendBytesPerSecond)));
            detailsKv.Children.Add(UiKit.Kv("网络接收", MetricFormatter.FormatBytesPerSecond(row.NetworkReceiveBytesPerSecond)));
            detailsKv.Children.Add(UiKit.Kv("GPU 引擎", row.GpuEngine));
            detailsKv.Children.Add(UiKit.Kv("GPU 专用内存", MetricFormatter.FormatBytes(row.GpuDedicatedMemoryBytes)));
            detailsKv.Children.Add(UiKit.Kv("创建标识", row.Key.CreationTime100ns.ToString(CultureInfo.InvariantCulture)));
            if (row.UserSid is not null)
            {
                detailsKv.Children.Add(UiKit.Kv("用户 SID", row.UserSid, "mono"));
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

    private static string FindParentText(SnapshotView snapshot, uint parentPid)
    {
        ProcessRowCollection rows = snapshot.Rows;
        for (int i = 0; i < rows.Length; i++)
        {
            if (rows[i].Pid == parentPid)
            {
                return rows[i].Name + string.Create(CultureInfo.InvariantCulture, $"（PID {parentPid}）");
            }
        }

        return string.Create(CultureInfo.InvariantCulture, $"PID {parentPid}（已退出）");
    }

    private static string BuildDetailText(AppModel model, ProcessRow row, SnapshotView snapshot)
    {
        _ = model;
        _ = snapshot;
        double? shared = row.WorkingSetBytes is { } ws && row.MemoryBytes is { } pws ? Math.Max(0d, ws - pws) : null;
        return string.Join('\n',
            Loc.T("名称: ") + row.Name,
            "PID: " + row.Pid.ToString(CultureInfo.InvariantCulture),
            Loc.T("状态: ") + Loc.T(row.Status),
            "CPU: " + MetricFormatter.FormatPercent(row.CpuPercent) + " / CPU Utility " + MetricFormatter.FormatPercent(row.CpuUtilityPercent),
            Loc.T("内存: ") + MetricFormatter.FormatProcessMemory(row.MemoryBytes) + " / 工作集 " + MetricFormatter.FormatBytes(row.WorkingSetBytes) + " / 提交 " + MetricFormatter.FormatBytes(row.CommitBytes) + " / 共享(近似) " + MetricFormatter.FormatBytes(shared),
            Loc.T("磁盘: ") + MetricFormatter.FormatBytesPerSecond(row.DiskBytesPerSecond) + "（读 " + MetricFormatter.FormatBytesPerSecond(row.ReadBytesPerSecond) + " / 写 " + MetricFormatter.FormatBytesPerSecond(row.WriteBytesPerSecond) + "）",
            Loc.T("网络: ") + MetricFormatter.FormatNetworkRate(row.NetworkMbps) + "（发送 " + MetricFormatter.FormatBytesPerSecond(row.NetworkSendBytesPerSecond) + " / 接收 " + MetricFormatter.FormatBytesPerSecond(row.NetworkReceiveBytesPerSecond) + "）",
            "GPU: " + MetricFormatter.FormatPercent(row.GpuPercent) + " / 引擎 " + (row.GpuEngine ?? "—") + " / 专用内存 " + MetricFormatter.FormatBytes(row.GpuDedicatedMemoryBytes),
            Loc.T("电源: ") + Loc.T(MetricFormatter.FormatPowerLevel(row.Power)),
            Loc.T("路径: ") + (row.Path ?? "—"),
            Loc.T("命令行: ") + (row.CommandLine ?? "—"),
            Loc.T("用户: ") + (row.UserName ?? "—"),
            Loc.T("父进程 PID: ") + row.ParentPid.ToString(CultureInfo.InvariantCulture),
            Loc.T("发布者/签名: ") + (row.Publisher ?? "—") + " / " + (row.Signature ?? "—"),
            Loc.T("优先级: ") + PriorityName(row.Priority) + " · 会话 " + row.SessionId.ToString(CultureInfo.InvariantCulture),
            Loc.T("线程/句柄: ") + row.ThreadCount.ToString(CultureInfo.InvariantCulture) + "/" + row.HandleCount.ToString(CultureInfo.InvariantCulture),
            Loc.T("启动时间: ") + UiKit.FormatStartTime(row.StartTimeUtc));
    }

    private static Node DetailStat(string label, string value, string sub) => new Div
    {
        Class = "wt-detail-stat",
        Children =
        [
            new Text(label) { Class = "wt-detail-stat-label" },
            new Text(value) { Class = "wt-detail-stat-value" },
            new Text(sub) { Class = "wt-detail-stat-sub" },
        ],
    };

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

    private static string StatusClass(string status) => status switch
    {
        "已挂起" => "suspended",
        "效率模式" => "efficiency",
        "无响应" => "hung",
        _ => "running",
    };
}
