using System;
using System.Collections.Generic;
using System.Globalization;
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
        AppModel? model = Model;
        if (model is null)
        {
            return new Div { Class = "wt-page" };
        }

        SnapshotView snapshot = model.Snapshot.Value;
        UiState ui = model.Ui.Value;
        ProcessRow[] rows = snapshot.Rows;
        ProcessViewRow[] viewRows = model.BuildViewRows();
        List<ProcessColumnKey> columns = model.VisibleColumns();
        int rowHeight = model.Settings.Appearance.Density == RowDensity.Compact ? 28 : 32;
        double totalMemory = snapshot.System.Memory.TotalBytes.HasValue ? snapshot.System.Memory.TotalBytes.Value : 0d;

        Node header = ui.Selected.Count > 0
            ? BuildSelectionBar(model, snapshot, viewRows, ui)
            : BuildToolbar(model, snapshot, ui);

        var table = new ProcessTable
        {
            Model = model,
            Rows = viewRows,
            Columns = columns,
            Widths = ui.ColumnWidths,
            Selected = ui.Selected,
            RowHeight = rowHeight,
            TotalMemoryBytes = totalMemory,
            Summary = TableSummary.FromSystem(snapshot.System),
            RowMenu = (row, x, y) => BuildRowMenu(model, snapshot, row, x, y),
            GroupMenu = (vr, x, y) => BuildGroupMenu(model, snapshot, vr, x, y),
            ColumnMenu = (key, x, y) => BuildColumnMenu(model, snapshot, key, x, y),
        };

        return new Div
        {
            Class = "wt-page",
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
    }

    private Node BuildToolbar(AppModel model, SnapshotView snapshot, UiState ui)
    {
        var viewSegment = new Div { Class = "wt-seg", Role = Role.Group, AriaLabel = "进程视图" };
        AddSegment(viewSegment, "应用", ProcessViewMode.Apps, ui.ViewMode, model);
        AddSegment(viewSegment, "树", ProcessViewMode.Tree, ui.ViewMode, model);
        AddSegment(viewSegment, "列表", ProcessViewMode.List, ui.ViewMode, model);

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
                new Text("⌕") { Class = "wt-search-icon" },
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
            Children = [new Text("列")],
        };
        columnsButton.OnClick = e =>
        {
            e.StopPropagation();
            model.OpenContextMenu(new ContextMenuModel(BuildColumnPickerItems(model), e.Position.X, e.Position.Y, "显示列"));
        };

        var pauseGlyph = ui.Paused ? "▶" : "⏸";
        var pauseButton = new Div
        {
            Class = "wt-btn ghost icon",
            Role = Role.Button,
            TabIndex = 0,
            AriaLabel = ui.Paused ? "继续刷新" : "暂停刷新",
            Children = [new Text(pauseGlyph)],
        };
        pauseButton.OnClick = e =>
        {
            e.StopPropagation();
            model.TogglePause();
        };
        pauseButton.Attributes["title"] = ui.Paused ? "继续刷新 (Space)" : "暂停刷新 (Space)";

        var intervalButton = new Div
        {
            Class = "wt-btn ghost",
            Role = Role.Button,
            TabIndex = 0,
            AriaLabel = "刷新间隔",
            Children = [new Text(string.Create(CultureInfo.InvariantCulture, $"{ui.IntervalSeconds} 秒 ▾"))],
        };
        intervalButton.OnClick = e =>
        {
            e.StopPropagation();
            int next = ui.IntervalSeconds switch
            {
                1 => 2,
                2 => 5,
                _ => 1,
            };
            model.SetInterval(next);
        };
        intervalButton.Attributes["title"] = "刷新间隔（1/2/5 秒）";

        var toolbar = new Div
        {
            Class = "wt-toolbar",
            Children =
            [
                viewSegment,
                search,
                new Div { Class = "wt-toolbar-spacer" },
                columnsButton,
                UiKit.Button("运行新任务", model.OpenNewTask, "ghost"),
                pauseButton,
                intervalButton,
            ],
        };
        return toolbar;
    }

    private static void AddSegment(Div parent, string label, ProcessViewMode mode, ProcessViewMode current, AppModel model)
    {
        var button = new Div
        {
            Class = "wt-seg-btn" + (mode == current ? " active" : string.Empty),
            Role = Role.Button,
            TabIndex = 0,
            AriaLabel = label + "视图",
            Children = [new Text(label)],
        };
        button.OnClick = e =>
        {
            e.StopPropagation();
            model.SetViewMode(mode);
        };
        parent.Children.Add(button);
    }

    private Node BuildSelectionBar(AppModel model, SnapshotView snapshot, ProcessViewRow[] viewRows, UiState ui)
    {
        List<ProcessRow> selectedRows = SelectedRows(snapshot, ui.Selected);
        bool anySuspended = false;
        for (int i = 0; i < selectedRows.Count; i++)
        {
            if (selectedRows[i].IsSuspended)
            {
                anySuspended = true;
                break;
            }
        }

        var bar = new Div
        {
            Class = "wt-selbar",
            AriaLabel = "已选进程操作",
            Children =
            [
                new Text(string.Create(CultureInfo.InvariantCulture, $"已选择 {ui.Selected.Count} 个进程")) { Class = "wt-sel-count" },
                new Div { Class = "wt-toolbar-spacer" },
            ],
        };
        bar.Children.Add(UiKit.Button("结束任务", () => _ = model.RequestBatchCommandAsync(ProcessCommandKind.EndProcess, selectedRows), "danger-soft small"));
        bar.Children.Add(UiKit.Button("效率模式", () => _ = model.RequestSetEfficiencyAsync(selectedRows, true), "ghost small"));
        bar.Children.Add(UiKit.Button(anySuspended ? "恢复" : "暂停", () => _ = model.RequestSuspendResumeAsync(selectedRows, !anySuspended), "ghost small"));
        var priorityButton = new Div
        {
            Class = "wt-btn ghost small",
            Role = Role.Button,
            TabIndex = 0,
            AriaLabel = "设置优先级",
            Children = [new Text("优先级 ▾")],
        };
        priorityButton.OnClick = e =>
        {
            e.StopPropagation();
            var items = new List<ContextMenuItem>();
            foreach (ProcessPriorityLevel priority in new[]
                     {
                         ProcessPriorityLevel.Realtime, ProcessPriorityLevel.High, ProcessPriorityLevel.AboveNormal,
                         ProcessPriorityLevel.Normal, ProcessPriorityLevel.BelowNormal, ProcessPriorityLevel.Idle,
                     })
            {
                ProcessPriorityLevel captured = priority;
                items.Add(new ContextMenuItem(
                    PriorityName(captured),
                    Disabled: selectedRows.Count > 0 && selectedRows.TrueForAll(r => ProcessProtectionPolicy.IsHardProtected(r, model.Runtime.SelfPid)),
                    DisabledReason: "所选进程均受保护",
                    Invoke: () => _ = model.RequestBatchCommandAsync(ProcessCommandKind.SetPriority, selectedRows, captured)));
            }

            model.OpenContextMenu(new ContextMenuModel(items, e.Position.X, e.Position.Y, "设置优先级"));
        };
        bar.Children.Add(priorityButton);
        bar.Children.Add(UiKit.Button("复制", () => _ = model.CopySelectedAsync(viewRows), "ghost small"));
        bar.Children.Add(UiKit.Button("取消选择", model.ClearSelection, "ghost small"));
        return bar;
    }

    private static List<ProcessRow> SelectedRows(SnapshotView snapshot, HashSet<ProcessKey> selected)
    {
        var result = new List<ProcessRow>(selected.Count);
        if (selected.Count == 0)
        {
            return result;
        }

        for (int i = 0; i < snapshot.Rows.Length; i++)
        {
            ProcessRow row = snapshot.Rows[i];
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
            "诊断与高级",
            Children:
            [
                new ContextMenuItem("设置亲和性（0.2.0）", Disabled: true, DisabledReason: "0.2.0 开放"),
                new ContextMenuItem("资源值显示切换（0.2.0）", Disabled: true, DisabledReason: "0.2.0 开放"),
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

        return new ContextMenuModel(items, x, y, row.Name);
    }

    private static ContextMenuModel BuildGroupMenu(AppModel model, SnapshotView snapshot, ProcessViewRow viewRow, double x, double y)
    {
        var members = new List<ProcessRow>();
        for (int i = 0; i < snapshot.Rows.Length; i++)
        {
            if (string.Equals(ProcessViewLogic.GroupKeyOf(snapshot.Rows[i]), viewRow.GroupKey, StringComparison.OrdinalIgnoreCase))
            {
                members.Add(snapshot.Rows[i]);
            }
        }

        ProcessRow? windowTarget = null;
        for (int i = 0; i < members.Count; i++)
        {
            if (members[i].HasVisibleWindow)
            {
                windowTarget = members[i];
                break;
            }
        }

        var items = new List<ContextMenuItem>
        {
            new(
                "详情",
                Disabled: members.Count != 1,
                DisabledReason: members.Count != 1 ? "分组包含多个进程，请展开后选择具体进程" : null,
                Invoke: members.Count == 1 ? () => model.OpenDetail(members[0]) : null),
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
        return new ContextMenuModel(items, x, y, viewRow.GroupKey);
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
            new("列显示…", Invoke: () => model.OpenContextMenu(new ContextMenuModel(BuildColumnPickerItems(model), x, y, "显示列"))),
            new(
                "重置列宽",
                Disabled: !ui.ColumnWidths.ContainsKey(key),
                DisabledReason: ui.ColumnWidths.ContainsKey(key) ? null : "当前列宽为默认值",
                Invoke: () => model.ResetColumnWidth(key)),
            new("恢复默认列", Invoke: model.ResetColumns),
        };
        return new ContextMenuModel(items, x, y, ProcessColumnLayout.Title(key));
    }

    private static string PriorityName(ProcessPriorityLevel priority) => priority switch
    {
        ProcessPriorityLevel.Realtime => "实时",
        ProcessPriorityLevel.High => "高",
        ProcessPriorityLevel.AboveNormal => "高于正常",
        ProcessPriorityLevel.Normal => "正常",
        ProcessPriorityLevel.BelowNormal => "低于正常",
        ProcessPriorityLevel.Idle => "低",
        _ => "正常",
    };

    private static string BuildRowTsv(ProcessRow row) =>
        "名称\tPID\t状态\tCPU\t内存\t磁盘\t网络\tGPU\t电源\n"
        + string.Join('\t',
            row.Name,
            row.Pid.ToString(CultureInfo.InvariantCulture),
            row.Status,
            MetricFormatter.FormatPercent(row.CpuPercent),
            MetricFormatter.FormatProcessMemory(row.MemoryBytes),
            MetricFormatter.FormatBytesPerSecond(row.DiskBytesPerSecond),
            MetricFormatter.FormatNetworkRate(row.NetworkMbps),
            MetricFormatter.FormatPercent(row.GpuPercent),
            MetricFormatter.FormatPowerLevel(row.Power));

    private static string BuildGroupTsv(List<ProcessRow> members)
    {
        var builder = new System.Text.StringBuilder("名称\tPID\t状态\tCPU\t内存\n");
        for (int i = 0; i < members.Count; i++)
        {
            ProcessRow row = members[i];
            builder.Append(row.Name).Append('\t')
                .Append(row.Pid.ToString(CultureInfo.InvariantCulture)).Append('\t')
                .Append(row.Status).Append('\t')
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
        for (int i = 0; i < snapshot.Rows.Length; i++)
        {
            if (snapshot.Rows[i].Key.Equals(key))
            {
                baseRow = snapshot.Rows[i];
                break;
            }
        }

        var body = new NodeList();
        var titleBlock = new Div
        {
            Class = "wt-sheet-section",
            Children =
            [
                new Text(baseRow?.Name ?? "进程已退出") { Class = "wt-sheet-title" },
                new Text(baseRow is null ? "该进程已不在当前快照中" : string.Create(CultureInfo.InvariantCulture, $"PID {baseRow.Pid} · {baseRow.Status}")) { Class = "wt-sheet-sub" },
            ],
        };
        var header = new Div
        {
            Class = "wt-sheet-header",
            Children =
            [
                titleBlock,
                UiKit.IconButton("✕", model.CloseDetail, "关闭详情"),
            ],
        };

        if (baseRow is not null)
        {
            ProcessRow row = UiKit.MergeMetadata(baseRow, ui.DetailMetadata);
            bool isProtected = ProcessProtectionPolicy.IsHardProtected(row, model.Runtime.SelfPid);
            var badges = new Div { Class = "wt-chip-row" };
            badges.Children.Add(UiKit.Badge(row.Status, StatusClass(row.Status)));
            if (isProtected)
            {
                badges.Children.Add(UiKit.Badge("受保护", "hung"));
            }

            if (row.IsElevated)
            {
                badges.Children.Add(UiKit.Badge("已提升", "efficiency"));
            }

            if (row.IsEfficiencyMode)
            {
                badges.Children.Add(UiKit.Badge("效率模式", "efficiency"));
            }

            if (row.IsSuspended)
            {
                badges.Children.Add(UiKit.Badge("已挂起", "suspended"));
            }

            titleBlock.Children.Add(badges);

            // Resource section
            var resourceSection = new Div { Class = "wt-sheet-section" };
            resourceSection.Children.Add(new Text("资源") { Class = "wt-section-title" });
            var resourceKv = new Div { Class = "wt-kv" };
            resourceKv.Children.Add(UiKit.Kv("CPU（标准）", MetricFormatter.FormatPercent(row.CpuPercent)));
            resourceKv.Children.Add(UiKit.Kv("CPU Utility 近似", MetricFormatter.FormatPercent(row.CpuUtilityPercent) + (row.CpuUtilityPercent is null ? string.Empty : "（估算）")));
            resourceKv.Children.Add(UiKit.Kv("内存（私有工作集）", MetricFormatter.FormatProcessMemory(row.MemoryBytes)));
            resourceKv.Children.Add(UiKit.Kv("工作集", MetricFormatter.FormatBytes(row.WorkingSetBytes)));
            resourceKv.Children.Add(UiKit.Kv("提交 / 私有字节", MetricFormatter.FormatBytes(row.CommitBytes)));
            if (row.WorkingSetBytes is { } ws && row.MemoryBytes is { } pws)
            {
                resourceKv.Children.Add(UiKit.Kv("共享（近似）", MetricFormatter.FormatBytes(Math.Max(0, ws - pws))));
            }

            resourceKv.Children.Add(UiKit.Kv("磁盘读 / 写", MetricFormatter.FormatBytesPerSecond(row.ReadBytesPerSecond) + " / " + MetricFormatter.FormatBytesPerSecond(row.WriteBytesPerSecond)));
            resourceKv.Children.Add(UiKit.Kv("网络 发送 / 接收", row.NetworkMbps is null
                ? "—（需要管理员权限运行 ETW）"
                : MetricFormatter.FormatNetworkRate(row.NetworkSendBytesPerSecond is null ? null : row.NetworkSendBytesPerSecond * 8d / 1_000_000d)
                    + " / " + MetricFormatter.FormatNetworkRate(row.NetworkReceiveBytesPerSecond is null ? null : row.NetworkReceiveBytesPerSecond * 8d / 1_000_000d)));
            resourceKv.Children.Add(UiKit.Kv("GPU", row.GpuPercent is null ? "—" : MetricFormatter.FormatPercent(row.GpuPercent) + (row.GpuEngine is null ? string.Empty : " · " + row.GpuEngine)));
            resourceKv.Children.Add(UiKit.Kv("GPU 专用显存", MetricFormatter.FormatBytes(row.GpuDedicatedMemoryBytes)));
            resourceKv.Children.Add(UiKit.Kv("电源使用情况", MetricFormatter.FormatPowerLevel(row.Power) + (row.Power is null ? string.Empty : "（估算，基于 CPU/GPU/磁盘活动）")));
            resourceSection.Children.Add(resourceKv);

            // CPU mini chart (60 s)
            double?[] cpuHistory = model.DetailCpuHistory.ToOrderedArray();
            var mini = new Div { Class = "wt-mini-chart", AriaLabel = "最近 60 秒 CPU 使用率" };
            for (int i = 0; i < cpuHistory.Length; i++)
            {
                double height = cpuHistory[i] is { } value ? Math.Clamp(value, 0, 100) : 0;
                mini.Children.Add(new Div
                {
                    Class = "wt-mini-bar" + (cpuHistory[i] is null ? " empty" : string.Empty),
                    Style = $"height:{height.ToString("0.#", CultureInfo.InvariantCulture)}%;",
                });
            }

            resourceSection.Children.Add(mini);
            body.Add(resourceSection);

            // Identity section
            var identitySection = new Div { Class = "wt-sheet-section" };
            identitySection.Children.Add(new Text("身份") { Class = "wt-section-title" });
            var identityKv = new Div { Class = "wt-kv" };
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

            // Details section
            var detailsSection = new Div { Class = "wt-sheet-section" };
            detailsSection.Children.Add(new Text("详细信息") { Class = "wt-section-title" });
            var detailsKv = new Div { Class = "wt-kv" };
            detailsKv.Children.Add(UiKit.Kv("线程数", row.ThreadCount.ToString(CultureInfo.InvariantCulture)));
            detailsKv.Children.Add(UiKit.Kv("句柄数", row.HandleCount.ToString(CultureInfo.InvariantCulture)));
            detailsKv.Children.Add(UiKit.Kv("优先级", PriorityName(row.Priority)));
            detailsKv.Children.Add(UiKit.Kv("会话", row.SessionId.ToString(CultureInfo.InvariantCulture)));
            detailsKv.Children.Add(UiKit.Kv("分组", row.GroupName ?? ProcessViewLogic.GroupKeyOf(row)));
            detailsKv.Children.Add(UiKit.Kv("创建标识", row.Key.CreationTime100ns.ToString(CultureInfo.InvariantCulture)));
            if (row.UserSid is not null)
            {
                detailsKv.Children.Add(UiKit.Kv("用户 SID", row.UserSid, "mono"));
            }

            detailsSection.Children.Add(detailsKv);

            var actions = new Div { Class = "wt-toolbar" };
            actions.Children.Add(UiKit.Button(
                "结束任务",
                () => _ = model.RequestCommandAsync(AppModel.CreateCommand(ProcessCommandKind.EndProcess, row), row),
                "danger-soft small",
                disabled: isProtected,
                tooltip: isProtected ? "受保护进程无法结束" : null));
            actions.Children.Add(UiKit.Button(
                "切换到窗口",
                () => _ = model.RequestCommandAsync(new ProcessCommand { Kind = ProcessCommandKind.SwitchToWindow, Target = row.Key, TargetName = row.Name }, row),
                "ghost small",
                disabled: !row.HasVisibleWindow,
                tooltip: row.HasVisibleWindow ? null : "该进程没有可见窗口"));
            actions.Children.Add(UiKit.Button(
                "打开文件位置",
                () => _ = model.RequestCommandAsync(new ProcessCommand { Kind = ProcessCommandKind.OpenFileLocation, Target = row.Key, TargetName = row.Name, ExecutablePath = row.Path }, row),
                "ghost small",
                disabled: string.IsNullOrWhiteSpace(row.Path),
                tooltip: string.IsNullOrWhiteSpace(row.Path) ? "缺少可执行文件路径" : null));
            actions.Children.Add(UiKit.Button("复制详情", () => _ = model.CopyTextAndToastAsync(BuildDetailText(model, row, snapshot), "已复制详情"), "ghost small"));
            detailsSection.Children.Add(actions);
            body.Add(detailsSection);
        }

        return new Div
        {
            Class = "wt-sheet-panel",
            AriaLabel = "进程详情",
            Children =
            [
                header,
                new Div { Class = "wt-sheet-body", Children = body },
            ],
        };
    }

    private static string FindParentText(SnapshotView snapshot, uint parentPid)
    {
        for (int i = 0; i < snapshot.Rows.Length; i++)
        {
            if (snapshot.Rows[i].Pid == parentPid)
            {
                return snapshot.Rows[i].Name + string.Create(CultureInfo.InvariantCulture, $"（PID {parentPid}）");
            }
        }

        return string.Create(CultureInfo.InvariantCulture, $"PID {parentPid}（已退出）");
    }

    private static string BuildDetailText(AppModel model, ProcessRow row, SnapshotView snapshot)
    {
        return string.Join('\n',
            "名称: " + row.Name,
            "PID: " + row.Pid.ToString(CultureInfo.InvariantCulture),
            "状态: " + row.Status,
            "CPU: " + MetricFormatter.FormatPercent(row.CpuPercent),
            "内存: " + MetricFormatter.FormatProcessMemory(row.MemoryBytes),
            "磁盘: " + MetricFormatter.FormatBytesPerSecond(row.DiskBytesPerSecond),
            "网络: " + MetricFormatter.FormatNetworkRate(row.NetworkMbps),
            "GPU: " + MetricFormatter.FormatPercent(row.GpuPercent),
            "电源: " + MetricFormatter.FormatPowerLevel(row.Power),
            "路径: " + (row.Path ?? "—"),
            "命令行: " + (row.CommandLine ?? "—"),
            "用户: " + (row.UserName ?? "—"),
            "线程/句柄: " + row.ThreadCount.ToString(CultureInfo.InvariantCulture) + "/" + row.HandleCount.ToString(CultureInfo.InvariantCulture));
    }

    private static string StatusClass(string status) => status switch
    {
        "已挂起" => "suspended",
        "效率模式" => "efficiency",
        "无响应" => "hung",
        _ => "running",
    };
}
