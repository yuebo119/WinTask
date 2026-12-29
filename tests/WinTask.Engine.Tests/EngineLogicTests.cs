using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TUnit.Assertions.Enums;
using WinTask.Domain;

namespace WinTask.Engine.Tests;

public sealed class EngineLogicTests
{
    private static ProcessRow Row(
        uint pid,
        string name,
        string? group = null,
        double? cpu = 0,
        double? memory = 0,
        uint parent = 0,
        bool elevated = false,
        bool hasWindow = false,
        string status = "正在运行",
        ProcessFlags flags = ProcessFlags.None,
        string? path = null,
        ProcessPowerLevel? power = ProcessPowerLevel.Low)
    {
        return new ProcessRow(
            new ProcessKey(pid, 10_000 + pid),
            name,
            status,
            cpu,
            memory,
            0,
            0,
            0,
            power,
            path,
            group,
            ParentPid: parent,
            IsElevated: elevated,
            HasVisibleWindow: hasWindow,
            Flags: flags,
            GroupKey: group);
    }

    [Test]
    public async Task Apps_view_groups_rows_sorts_groups_and_respects_collapse()
    {
        ProcessRow[] rows =
        [
            Row(1, "msedge.exe", group: "Microsoft Edge", cpu: 10, memory: 100 * 1024 * 1024, hasWindow: true),
            Row(2, "msedge.exe", group: "Microsoft Edge", cpu: 30, memory: 200 * 1024 * 1024),
            Row(3, "notepad.exe", group: "Notepad", cpu: 50, hasWindow: true),
            Row(4, "explorer.exe", group: "explorer", cpu: null, hasWindow: true),
        ];

        ProcessViewRow[] view = ProcessViewLogic.BuildView(rows, null, ProcessSort.Default, ProcessViewMode.Apps);

        // Task Manager pattern: section header first, single-process app is a plain row (no group header).
        await Assert.That(view[0].Kind).IsEqualTo(ProcessViewRowKind.SectionHeader);
        await Assert.That(view[0].Row.Name).IsEqualTo("应用");
        await Assert.That(view[0].ChildCount).IsEqualTo(3);
        await Assert.That(view[1].Kind).IsEqualTo(ProcessViewRowKind.Process);
        await Assert.That(view[1].Row.Name).IsEqualTo("Notepad");
        await Assert.That(view[1].Depth).IsEqualTo(0);
        await Assert.That(view[1].Row.CpuPercent).IsEqualTo(50);

        // Edge group aggregates CPU/memory to 40 / 300 MB and sorts second; explorer (N/A) is always last.
        ProcessViewRow edgeHeader = view.First(r => r.IsGroup && r.GroupKey == "Microsoft Edge");
        await Assert.That(edgeHeader.Row.CpuPercent).IsEqualTo(40);
        await Assert.That(edgeHeader.Row.MemoryBytes).IsEqualTo(300d * 1024 * 1024);
        await Assert.That(edgeHeader.Row.Status).IsEqualTo("正在运行");
        await Assert.That(edgeHeader.ChildCount).IsEqualTo(2);
        ProcessViewRow explorer = view.Last(r => r.IsProcess && r.GroupKey == "explorer");
        await Assert.That(explorer.Row.Name).IsEqualTo("explorer");
        await Assert.That(explorer.Row.CpuPercent).IsNull();

        ProcessViewRow[] collapsed = ProcessViewLogic.BuildView(
            rows,
            null,
            ProcessSort.Default,
            ProcessViewMode.Apps,
            collapsedGroups: new HashSet<string> { "Microsoft Edge" });
        ProcessViewRow collapsedEdge = collapsed.First(r => r.IsGroup && r.GroupKey == "Microsoft Edge");
        await Assert.That(collapsedEdge.IsExpanded).IsFalse();
        await Assert.That(collapsed.Any(r => r.IsProcess && r.GroupKey == "Microsoft Edge")).IsFalse();

        // Searching expands matches even when the group is collapsed (Task Manager behavior).
        ProcessViewRow[] filtered = ProcessViewLogic.BuildView(
            rows,
            "msedge",
            ProcessSort.Default,
            ProcessViewMode.Apps,
            collapsedGroups: new HashSet<string> { "Microsoft Edge" });
        ProcessViewRow filteredEdge = filtered.First(r => r.IsGroup && r.GroupKey == "Microsoft Edge");
        await Assert.That(filteredEdge.IsExpanded).IsTrue();
        await Assert.That(filtered.Count(r => r.IsProcess && r.GroupKey == "Microsoft Edge")).IsEqualTo(2);

        ProcessViewRow[] notepadFiltered = ProcessViewLogic.BuildView(rows, "notepad", ProcessSort.Default, ProcessViewMode.Apps);
        await Assert.That(notepadFiltered.Count(r => r.IsProcess)).IsEqualTo(1);
        await Assert.That(notepadFiltered.Any(r => r.IsProcess && r.Row.Name == "Notepad")).IsTrue();
    }

    [Test]
    public async Task Apps_view_separates_background_and_windows_processes_without_grouping_them()
    {
        ProcessRow[] rows =
        [
            Row(10, "python.exe", group: "python", path: @"C:\Tools\python.exe"),
            Row(11, "python.exe", group: "python", path: @"C:\Tools\python.exe"),
            Row(12, "svchost.exe", group: "svchost", path: @"C:\Windows\System32\svchost.exe"),
            Row(13, "svchost.exe", group: "svchost", path: @"C:\Windows\System32\svchost.exe"),
            Row(14, "Code.exe", group: "Code", hasWindow: true, path: @"C:\Program Files\VSCode\Code.exe"),
        ];

        ProcessViewRow[] view = ProcessViewLogic.BuildView(rows, null, ProcessSort.Default, ProcessViewMode.Apps);
        string[] sectionNames = view.Where(r => r.IsSection).Select(r => r.Row.Name).ToArray();
        await Assert.That(sectionNames.Length).IsEqualTo(3);
        await Assert.That(sectionNames[0]).IsEqualTo("应用");
        await Assert.That(sectionNames[1]).IsEqualTo("后台进程");
        await Assert.That(sectionNames[2]).IsEqualTo("Windows 进程");
        await Assert.That(view.Any(r => r.IsGroup)).IsFalse();
        await Assert.That(view.Count(r => r.IsProcess && r.GroupKey == "python")).IsEqualTo(2);
        await Assert.That(view.Count(r => r.IsProcess && r.Row.Name == "svchost.exe")).IsEqualTo(2);
    }

    [Test]
    public async Task Type_ahead_finds_visible_rows_by_prefix_skips_sections_and_wraps()
    {
        ProcessRow[] rows =
        [
            Row(1, "msedge.exe", group: "Microsoft Edge", hasWindow: true),
            Row(2, "msedge.exe", group: "Microsoft Edge", hasWindow: true),
            Row(3, "alpha.exe", group: "alpha", hasWindow: true),
            Row(4, "apex.exe", group: "apex", path: @"C:\Tools\apex.exe"),
        ];

        ProcessViewRow[] view = ProcessViewLogic.BuildView(rows, null, ProcessSort.Default, ProcessViewMode.Apps);
        await Assert.That(view[0].IsSection).IsTrue();
        int firstA = SelectionLogic.FindTypeAheadRow(view, "a", 0);
        await Assert.That(view[firstA].Row.Name).IsEqualTo("alpha");
        int nextA = SelectionLogic.FindTypeAheadRow(view, "a", firstA + 1);
        await Assert.That(view[nextA].Row.Name).IsEqualTo("apex.exe");
        await Assert.That(SelectionLogic.FindTypeAheadRow(view, "ape", 0)).IsEqualTo(nextA);
        // Wraps around after the last match.
        int wrap = SelectionLogic.FindTypeAheadRow(view, "a", view.Length);
        await Assert.That(wrap).IsEqualTo(firstA);
        await Assert.That(SelectionLogic.FindTypeAheadRow(view, "zzz", 0)).IsEqualTo(-1);
    }

    [Test]
    public async Task Tree_view_flattens_parent_child_depth_and_handles_orphans_and_cycles()
    {
        ProcessRow[] rows =
        [
            Row(10, "root.exe", cpu: 1, parent: 0),
            Row(11, "child.exe", cpu: 5, parent: 10),
            Row(12, "grandchild.exe", cpu: 9, parent: 11),
            Row(13, "orphan.exe", cpu: 3, parent: 999),
        ];

        ProcessViewRow[] view = ProcessViewLogic.BuildView(rows, null, ProcessSort.Default, ProcessViewMode.Tree);
        ProcessViewRow root = view.First(r => r.Row.Pid == 10);
        ProcessViewRow child = view.First(r => r.Row.Pid == 11);
        ProcessViewRow grandchild = view.First(r => r.Row.Pid == 12);
        ProcessViewRow orphan = view.First(r => r.Row.Pid == 13);
        await Assert.That(root.Depth).IsEqualTo(0);
        await Assert.That(root.ChildCount).IsEqualTo(1);
        await Assert.That(child.Depth).IsEqualTo(1);
        await Assert.That(grandchild.Depth).IsEqualTo(2);
        await Assert.That(orphan.Depth).IsEqualTo(0);
        await Assert.That(view.Length).IsEqualTo(4);

        var collapsed = new HashSet<ProcessKey> { new(10, 10_010) };
        ProcessViewRow[] collapsedView = ProcessViewLogic.BuildView(rows, null, ProcessSort.Default, ProcessViewMode.Tree, collapsedProcesses: collapsed);
        await Assert.That(collapsedView.Any(r => r.Row.Pid == 11)).IsFalse();
        await Assert.That(collapsedView.Any(r => r.Row.Pid == 12)).IsFalse();
        await Assert.That(collapsedView.Any(r => r.Row.Pid == 10)).IsTrue();

        // Cycle guard: two processes whose parents point at each other still render once each.
        ProcessRow[] cycle =
        [
            Row(20, "a.exe", parent: 21),
            Row(21, "b.exe", parent: 20),
        ];
        ProcessViewRow[] cycleView = ProcessViewLogic.BuildView(cycle, null, ProcessSort.Default, ProcessViewMode.Tree);
        await Assert.That(cycleView.Length).IsEqualTo(2);
    }

    [Test]
    public async Task Search_matches_pid_command_line_and_is_case_insensitive()
    {
        ProcessRow[] rows =
        [
            Row(4321, "alpha.exe"),
            new(new ProcessKey(99, 10_099), "beta.exe", "运行中", 0, 0, 0, 0, 0, null, CommandLine: "beta.exe --profile=C:\\Work"),
        ];

        await Assert.That(ProcessViewLogic.FilterAndSort(rows, "4321", ProcessSort.Default).Select(r => r.Name)).IsEquivalentTo(["alpha.exe"], CollectionOrdering.Matching);
        await Assert.That(ProcessViewLogic.FilterAndSort(rows, "PROFILE", ProcessSort.Default).Select(r => r.Name)).IsEquivalentTo(["beta.exe"], CollectionOrdering.Matching);
        await Assert.That(ProcessViewLogic.FilterAndSort(rows, "alpha.exe", ProcessSort.Default)[0].CpuPercent).IsEqualTo(0);
    }

    [Test]
    public async Task Column_layout_clamps_widths_keeps_name_first_and_maps_breakpoints()
    {
        await Assert.That(ProcessColumnLayout.ClampWidth(ProcessColumnKey.Name, 50)).IsEqualTo(160);
        await Assert.That(ProcessColumnLayout.ClampWidth(ProcessColumnKey.Name, 999)).IsEqualTo(460);
        await Assert.That(ProcessColumnLayout.ClampWidth(ProcessColumnKey.Cpu, double.NaN)).IsEqualTo(104);
        await Assert.That(ProcessColumnLayout.ClampWidth(ProcessColumnKey.Power, 10)).IsEqualTo(88);

        List<ProcessColumnKey> order = ProcessColumnLayout.NormalizeOrder([ProcessColumnKey.Cpu, ProcessColumnKey.Memory, ProcessColumnKey.Cpu]);
        await Assert.That(order[0]).IsEqualTo(ProcessColumnKey.Cpu);
        await Assert.That(order[1]).IsEqualTo(ProcessColumnKey.Memory);
        await Assert.That(order[2]).IsEqualTo(ProcessColumnKey.Name);
        await Assert.That(order.Count).IsEqualTo(ProcessRow.AllColumns.Count);

        List<ProcessColumnKey> moved = ProcessColumnLayout.MoveColumn(order, ProcessColumnKey.Memory, -1);
        await Assert.That(moved[0]).IsEqualTo(ProcessColumnKey.Memory);
        await Assert.That(ProcessColumnLayout.MoveColumn(order, ProcessColumnKey.Name, -1)[1]).IsEqualTo(ProcessColumnKey.Name);
        await Assert.That(ProcessColumnLayout.MoveColumn(order, ProcessColumnKey.Cpu, 1)[1]).IsEqualTo(ProcessColumnKey.Cpu);

        await Assert.That(ProcessColumnLayout.BreakpointFor(1280)).IsEqualTo(LayoutBreakpoint.Xl);
        await Assert.That(ProcessColumnLayout.BreakpointFor(1279)).IsEqualTo(LayoutBreakpoint.L);
        await Assert.That(ProcessColumnLayout.BreakpointFor(1080)).IsEqualTo(LayoutBreakpoint.L);
        await Assert.That(ProcessColumnLayout.BreakpointFor(960)).IsEqualTo(LayoutBreakpoint.M);
        await Assert.That(ProcessColumnLayout.BreakpointFor(959)).IsEqualTo(LayoutBreakpoint.S);
        await Assert.That(ProcessColumnLayout.IsCompactHeight(680)).IsTrue();
        await Assert.That(ProcessColumnLayout.IsCompactHeight(681)).IsFalse();
        await Assert.That(ProcessColumnLayout.PerformanceSidebarWidth(LayoutBreakpoint.Xl)).IsEqualTo(300);
        await Assert.That(ProcessColumnLayout.PerformanceSidebarWidth(LayoutBreakpoint.M)).IsEqualTo(300);
        await Assert.That(ProcessColumnLayout.PerformanceSidebarWidth(LayoutBreakpoint.Xl, 999)).IsEqualTo(460);
        await Assert.That(ProcessColumnLayout.DetailSheetWidth()).IsEqualTo(448);
        await Assert.That(ProcessColumnLayout.DetailSheetWidth(999)).IsEqualTo(640);
        await Assert.That(ProcessColumnLayout.KeyboardResizeStep(false)).IsEqualTo(16);
        await Assert.That(ProcessColumnLayout.KeyboardResizeStep(true)).IsEqualTo(48);
    }

    [Test]
    public async Task Resize_constraints_define_one_window_and_panel_minimum_contract()
    {
        await Assert.That(ResizeConstraints.WindowWidthOrDefault(ResizeConstraints.WindowMinWidth - 1)).IsEqualTo(ResizeConstraints.WindowDefaultWidth);
        await Assert.That(ResizeConstraints.WindowHeightOrDefault(ResizeConstraints.WindowMinHeight - 1)).IsEqualTo(ResizeConstraints.WindowDefaultHeight);
        await Assert.That(ResizeConstraints.WindowWidthOrDefault(ResizeConstraints.WindowMinWidth)).IsEqualTo(ResizeConstraints.WindowMinWidth);
        await Assert.That(ResizeConstraints.WindowHeightOrDefault(ResizeConstraints.WindowMinHeight)).IsEqualTo(ResizeConstraints.WindowMinHeight);
        await Assert.That(ResizeConstraints.WindowWidthOrDefault(9000)).IsEqualTo(ResizeConstraints.WindowDefaultWidth);

        await Assert.That(ResizeConstraints.ClampSheetWidth(1)).IsEqualTo(ResizeConstraints.SheetMinWidth);
        await Assert.That(ResizeConstraints.ClampSheetWidth(9999)).IsEqualTo(ResizeConstraints.SheetMaxWidth);
        await Assert.That(ResizeConstraints.ClampSheetHeightPercent(1)).IsEqualTo(ResizeConstraints.SheetMinHeightPercent);
        await Assert.That(ResizeConstraints.ClampSheetHeightPercent(99)).IsEqualTo(ResizeConstraints.SheetMaxHeightPercent);
        await Assert.That(ResizeConstraints.SheetMaxWidthFor(1240)).IsEqualTo(ResizeConstraints.SheetMaxWidth);
        await Assert.That(ResizeConstraints.SheetMaxWidthFor(900)).IsEqualTo(600);
        await Assert.That(ResizeConstraints.SheetMaxWidthFor(500)).IsEqualTo(ResizeConstraints.SheetMinWidth);

        await Assert.That(ResizeConstraints.ClampSidebarWidth(1)).IsEqualTo(ResizeConstraints.SidebarMinWidth);
        await Assert.That(ResizeConstraints.ClampSidebarWidth(9999)).IsEqualTo(ResizeConstraints.SidebarMaxWidth);
        await Assert.That(ResizeConstraints.SidebarMaxWidthFor(924)).IsEqualTo(396);
        await Assert.That(ResizeConstraints.SidebarMaxWidthFor(700)).IsEqualTo(ResizeConstraints.SidebarMinWidth);
        await Assert.That(ResizeConstraints.SidebarMaxWidthFor(2000)).IsEqualTo(ResizeConstraints.SidebarMaxWidth);
    }

    [Test]
    public async Task Selection_logic_supports_single_ctrl_shift_group_and_prune()
    {
        ProcessRow[] rows = [Row(1, "a.exe", group: "A"), Row(2, "b.exe", group: "A"), Row(3, "c.exe", group: "C")];
        var selected = new HashSet<ProcessKey>();
        ProcessKey? anchor = null;

        SelectionLogic.ApplyClick(rows, selected, ref anchor, rows[0].Key, ctrl: false, shift: false);
        await Assert.That(selected).Contains(rows[0].Key);
        SelectionLogic.ApplyClick(rows, selected, ref anchor, rows[2].Key, ctrl: true, shift: false);
        await Assert.That(selected.Count).IsEqualTo(2);
        SelectionLogic.ApplyClick(rows, selected, ref anchor, rows[2].Key, ctrl: true, shift: false);
        await Assert.That(selected.Count).IsEqualTo(1);

        anchor = rows[0].Key;
        SelectionLogic.ApplyClick(rows, selected, ref anchor, rows[2].Key, ctrl: false, shift: true);
        await Assert.That(selected.Count).IsEqualTo(3);

        selected.Clear();
        SelectionLogic.SelectGroup(rows, selected, "A", additive: false);
        await Assert.That(selected.Count).IsEqualTo(2);
        SelectionLogic.SelectGroup(rows, selected, "A", additive: true);
        await Assert.That(selected.Count).IsEqualTo(0);

        SelectionLogic.SelectAll(rows, selected);
        ProcessRow[] shrunk = [rows[0], rows[2]];
        int pruned = SelectionLogic.PruneStale(shrunk, selected);
        await Assert.That(pruned).IsEqualTo(1);
        await Assert.That(selected.Count).IsEqualTo(2);
    }

    [Test]
    public async Task Type_ahead_index_matches_prefix_and_wraps_for_flat_lists()
    {
        string[] names = ["alpha", "Beta", "Alpine", "gamma"];
        await Assert.That(SelectionLogic.FindTypeAheadIndex(names, "a", 0)).IsEqualTo(0);
        await Assert.That(SelectionLogic.FindTypeAheadIndex(names, "a", 1)).IsEqualTo(2);
        await Assert.That(SelectionLogic.FindTypeAheadIndex(names, "b", 3)).IsEqualTo(1);
        await Assert.That(SelectionLogic.FindTypeAheadIndex(names, "al", 0)).IsEqualTo(0);
        await Assert.That(SelectionLogic.FindTypeAheadIndex(names, "zzz", 0)).IsEqualTo(-1);
        await Assert.That(SelectionLogic.FindTypeAheadIndex([], "a", 0)).IsEqualTo(-1);
    }

    [Test]
    public async Task Management_icon_path_extracts_executables_from_service_and_startup_commands()
    {
        await Assert.That(ManagementIconPath.FromCommandLine("\"C:\\Program Files\\My App\\app.exe\" --service")).IsEqualTo(@"C:\Program Files\My App\app.exe");
        await Assert.That(ManagementIconPath.FromCommandLine(@"C:\Program Files\My App\app.exe --startup")).IsEqualTo(@"C:\Program Files\My App\app.exe");
        await Assert.That(ManagementIconPath.FromCommandLine(@"C:\Windows\System32\svchost.exe -k netsvcs -p")).IsEqualTo(@"C:\Windows\System32\svchost.exe");
        await Assert.That(ManagementIconPath.FromCommandLine("svchost.exe -k netsvcs")).IsEqualTo(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "svchost.exe"));
        await Assert.That(ManagementIconPath.FromCommandLine("%SystemRoot%\\System32\\notepad.exe")).IsEqualTo(@"C:\Windows\System32\notepad.exe");
        await Assert.That(ManagementIconPath.FromCommandLine("   ")).IsNull();
        await Assert.That(ManagementIconPath.Resolve(@"C:\Tools\tool.exe", "ignored")).IsEqualTo(@"C:\Tools\tool.exe");
    }

    [Test]
    public async Task Table_summary_uses_system_metrics_formulas()
    {
        var system = new SystemMetrics
        {
            Cpu = new CpuSystemMetrics { TotalPercent = MetricValue<double>.Valid(21.5, MetricSource.NtSnapshot) },
            Memory = new MemorySystemMetrics
            {
                TotalBytes = MetricValue<long>.Valid(1000, MetricSource.Win32),
                AvailableBytes = MetricValue<long>.Valid(580, MetricSource.Win32),
            },
            Disks =
            [
                new DiskDeviceMetrics { ActivityPercent = MetricValue<double>.Valid(3, MetricSource.Win32) },
                new DiskDeviceMetrics { ActivityPercent = MetricValue<double>.Valid(12, MetricSource.Win32) },
            ],
            NetworkAdapters =
            [
                new NetworkAdapterMetrics { IsUp = true, SendMbps = MetricValue<double>.Valid(5, MetricSource.Win32), ReceiveMbps = MetricValue<double>.Valid(5, MetricSource.Win32), LinkSpeedBitsPerSecond = 200_000_000 },
            ],
            Gpus =
            [
                new GpuAdapterMetrics { UtilizationPercent = MetricValue<double>.Valid(30, MetricSource.Pdh) },
                new GpuAdapterMetrics { UtilizationPercent = MetricValue<double>.Unavailable(MetricSource.Pdh) },
            ],
        };

        TableSummary summary = TableSummary.FromSystem(system);
        await Assert.That(summary.CpuPercent).IsEqualTo(21.5);
        await Assert.That(summary.MemoryPercent!.Value).IsCloseTo(42.0, 0.001);
        await Assert.That(summary.DiskPercent).IsEqualTo(12);
        await Assert.That(summary.NetworkPercent!.Value).IsCloseTo(5.0, 0.001);
        await Assert.That(summary.NetworkCapacityMbps).IsEqualTo(200);
        await Assert.That(summary.GpuPercent).IsEqualTo(30);

        TableSummary empty = TableSummary.FromSystem(null);
        await Assert.That(empty.CpuPercent).IsNull();
        await Assert.That(TableSummary.FromSystem(new SystemMetrics()).NetworkPercent).IsNull();
    }

    [Test]
    public async Task Downstream_gpu_metrics_follow_aggregated_adapter_utilization()
    {
        var system = new SystemMetrics
        {
            Gpus =
            [
                new GpuAdapterMetrics
                {
                    Name = "Test GPU",
                    BusiestEngine = "3D",
                    Engines = [new GpuEngineSample("3D", 91)],
                    UtilizationPercent = MetricValue<double>.Valid(91, MetricSource.Pdh),
                },
            ],
        };

        await Assert.That(TableSummary.FromSystem(system).GpuPercent).IsEqualTo(91d).Because("header GPU% reads the adapter aggregate");
        HistoryFramePoint frame = HistoryFramePoint.FromSystemMetrics(1234, system);
        await Assert.That(frame.GpuPercent).IsEqualTo(91d).Because("history frames read the same adapter aggregate");
        await Assert.That(frame.GpuMax).IsEqualTo(91d);
    }

    [Test]
    public async Task Network_utilization_uses_active_physical_capacity_and_keeps_unmeasured_as_na()
    {
        NetworkAdapterMetrics[] adapters =
        [
            new()
            {
                Name = "Ethernet",
                IsUp = true,
                SendMbps = MetricValue<double>.Valid(5, MetricSource.Win32),
                ReceiveMbps = MetricValue<double>.Valid(10, MetricSource.Win32),
                LinkSpeedBitsPerSecond = 1_000_000_000,
            },
            new()
            {
                Name = "vEthernet",
                IsUp = true,
                IsVirtual = true,
                SendMbps = MetricValue<double>.Valid(100, MetricSource.Win32),
                ReceiveMbps = MetricValue<double>.Valid(200, MetricSource.Win32),
                LinkSpeedBitsPerSecond = 10_000_000_000,
            },
            new()
            {
                Name = "Disconnected",
                IsUp = false,
                SendMbps = MetricValue<double>.Valid(100, MetricSource.Win32),
                ReceiveMbps = MetricValue<double>.Valid(100, MetricSource.Win32),
                LinkSpeedBitsPerSecond = 2_500_000_000,
            },
        ];

        NetworkUtilizationSummary physical = NetworkUtilization.FromAdapters(adapters);
        await Assert.That(physical.CapacityMbps).IsEqualTo(1000);
        await Assert.That(physical.TotalMbps!.Value).IsCloseTo(15, 0.001);
        await Assert.That(physical.UtilizationPercent!.Value).IsCloseTo(1.5, 0.001);

        NetworkUtilizationSummary virtualOnly = NetworkUtilization.FromAdapters(
        [
            new()
            {
                IsUp = true,
                IsVirtual = true,
                SendMbps = MetricValue<double>.Valid(2, MetricSource.Win32),
                ReceiveMbps = MetricValue<double>.Valid(2, MetricSource.Win32),
                LinkSpeedBitsPerSecond = 100_000_000,
            },
        ]);
        await Assert.That(virtualOnly.CapacityMbps).IsEqualTo(100);
        await Assert.That(virtualOnly.UtilizationPercent!.Value).IsCloseTo(4, 0.001);

        NetworkUtilizationSummary warming = NetworkUtilization.FromAdapters(
        [
            new()
            {
                IsUp = true,
                SendMbps = MetricValue<double>.Unavailable(MetricSource.Win32),
                ReceiveMbps = MetricValue<double>.Unavailable(MetricSource.Win32),
                LinkSpeedBitsPerSecond = 1_000_000_000,
            },
        ]);
        await Assert.That(warming.CapacityMbps).IsEqualTo(1000);
        await Assert.That(warming.TotalMbps).IsNull();
        await Assert.That(warming.UtilizationPercent).IsNull();

        NetworkUtilizationSummary empty = NetworkUtilization.FromAdapters([]);
        await Assert.That(empty.CapacityMbps).IsEqualTo(0);
        await Assert.That(empty.UtilizationPercent).IsNull();
    }

    [Test]
    public async Task Command_policy_enforces_protection_confirmation_elevation_and_disabled_reasons()
    {
        var self = new CommandPolicyContext(SelfPid: 500, IsElevated: false);
        ProcessRow notepad = Row(100, "notepad.exe", hasWindow: true, path: @"C:\Windows\notepad.exe");
        ProcessRow dwm = Row(200, "dwm.exe", hasWindow: true);
        ProcessRow elevated = Row(300, "admin.exe", elevated: true, hasWindow: true, path: @"C:\admin.exe");
        ProcessRow svchost = Row(400, "svchost.exe", path: @"C:\Windows\System32\svchost.exe");

        CommandPolicyDecision end = CommandPolicy.Evaluate(new ProcessCommand { Kind = ProcessCommandKind.EndProcess, Target = notepad.Key }, notepad, self);
        await Assert.That(end.IsAllowed).IsTrue();
        await Assert.That(end.Confirmation).IsEqualTo(ConfirmationRequirement.None);
        await Assert.That(end.NeedsAdministrator).IsFalse();

        CommandPolicyDecision endDwm = CommandPolicy.Evaluate(new ProcessCommand { Kind = ProcessCommandKind.EndProcess, Target = dwm.Key }, dwm, self);
        await Assert.That(endDwm.IsAllowed).IsFalse();
        await Assert.That(endDwm.DenyCode).IsEqualTo(WinTaskErrorCodes.ProtectedProcess);

        CommandPolicyDecision endSelf = CommandPolicy.Evaluate(new ProcessCommand { Kind = ProcessCommandKind.EndProcess, Target = notepad.Key }, notepad, self with { SelfPid = 100 });
        await Assert.That(endSelf.IsAllowed).IsFalse();

        CommandPolicyDecision batch = CommandPolicy.Evaluate(new ProcessCommand { Kind = ProcessCommandKind.EndProcess, Target = notepad.Key }, notepad, self with { TargetCount = 3 });
        await Assert.That(batch.IsAllowed).IsTrue();
        await Assert.That(batch.Confirmation).IsEqualTo(ConfirmationRequirement.Required);

        CommandPolicyDecision system = CommandPolicy.Evaluate(new ProcessCommand { Kind = ProcessCommandKind.EndProcess, Target = svchost.Key }, svchost, self);
        await Assert.That(system.Confirmation).IsEqualTo(ConfirmationRequirement.Required);

        CommandPolicyDecision elevatedEnd = CommandPolicy.Evaluate(new ProcessCommand { Kind = ProcessCommandKind.EndProcess, Target = elevated.Key }, elevated, self);
        await Assert.That(elevatedEnd.IsAllowed).IsTrue();
        await Assert.That(elevatedEnd.NeedsAdministrator).IsTrue();
        CommandPolicyDecision elevatedActive = CommandPolicy.Evaluate(new ProcessCommand { Kind = ProcessCommandKind.EndProcess, Target = elevated.Key }, elevated, self with { IsElevated = true });
        await Assert.That(elevatedActive.NeedsAdministrator).IsFalse();

        CommandPolicyDecision tree = CommandPolicy.Evaluate(new ProcessCommand { Kind = ProcessCommandKind.EndProcessTree, Target = notepad.Key }, notepad, self with { TreeContainsProtected = true });
        await Assert.That(tree.IsAllowed).IsFalse();
        CommandPolicyDecision treeOk = CommandPolicy.Evaluate(new ProcessCommand { Kind = ProcessCommandKind.EndProcessTree, Target = notepad.Key }, notepad, self);
        await Assert.That(treeOk.Confirmation).IsEqualTo(ConfirmationRequirement.Required);

        CommandPolicyDecision realtime = CommandPolicy.Evaluate(new ProcessCommand { Kind = ProcessCommandKind.SetPriority, Target = notepad.Key, Priority = ProcessPriorityLevel.Realtime }, notepad, self);
        await Assert.That(realtime.Confirmation).IsEqualTo(ConfirmationRequirement.Required);
        CommandPolicyDecision high = CommandPolicy.Evaluate(new ProcessCommand { Kind = ProcessCommandKind.SetPriority, Target = notepad.Key, Priority = ProcessPriorityLevel.High }, notepad, self);
        await Assert.That(high.Confirmation).IsEqualTo(ConfirmationRequirement.None);

        CommandPolicyDecision frozen = CommandPolicy.Evaluate(new ProcessCommand { Kind = ProcessCommandKind.Suspend, Target = notepad.Key }, notepad with { Flags = ProcessFlags.Frozen }, self);
        await Assert.That(frozen.IsAllowed).IsFalse();
        await Assert.That(frozen.DenyCode).IsEqualTo(WinTaskErrorCodes.FrozenProcess);

        CommandPolicyDecision noWindow = CommandPolicy.Evaluate(new ProcessCommand { Kind = ProcessCommandKind.SwitchToWindow, Target = notepad.Key }, Row(101, "bg.exe"), self);
        await Assert.That(noWindow.IsAllowed).IsFalse();
        await Assert.That(noWindow.DenyCode).IsEqualTo(CommandPolicy.NoVisibleWindowCode);

        CommandPolicyDecision noPath = CommandPolicy.Evaluate(new ProcessCommand { Kind = ProcessCommandKind.OpenFileLocation, Target = notepad.Key }, Row(102, "nopath.exe"), self);
        await Assert.That(noPath.IsAllowed).IsFalse();

        CommandPolicyDecision emptyRun = CommandPolicy.Evaluate(new ProcessCommand { Kind = ProcessCommandKind.RunNewTask, ExecutablePath = "  " }, null, self);
        await Assert.That(emptyRun.IsAllowed).IsFalse();
        CommandPolicyDecision run = CommandPolicy.Evaluate(new ProcessCommand { Kind = ProcessCommandKind.RunNewTask, ExecutablePath = "notepad.exe" }, null, self);
        await Assert.That(run.IsAllowed).IsTrue();

        ProcessRow explorer = Row(600, "explorer.exe");
        await Assert.That(CommandPolicy.Evaluate(new ProcessCommand { Kind = ProcessCommandKind.RestartExplorer, Target = explorer.Key }, explorer, self).Confirmation).IsEqualTo(ConfirmationRequirement.Required);
        await Assert.That(CommandPolicy.Evaluate(new ProcessCommand { Kind = ProcessCommandKind.RestartExplorer, Target = notepad.Key }, notepad, self).IsAllowed).IsFalse();
    }

    [Test]
    public async Task Dispatcher_escalates_once_when_standard_action_reports_needs_elevation()
    {
        var actions = new FakeActionService
        {
            Outcome = CommandOutcome.Fail(WinTaskErrorCodes.NeedsElevation, "需要管理员权限才能操作目标进程", "open", 5),
        };
        var privilege = new FakePrivilegeBroker();
        var dispatcher = new CommandDispatcher(actions, privilege);
        ProcessRow notepad = Row(100, "notepad.exe");
        var context = new CommandPolicyContext(SelfPid: 500, IsElevated: false);

        CommandOutcome outcome = await dispatcher.ExecuteAsync(
            new ProcessCommand { Kind = ProcessCommandKind.EndProcess, Target = notepad.Key, TargetName = notepad.Name },
            notepad,
            context);

        await Assert.That(outcome.Success).IsTrue();
        await Assert.That(actions.Executed).HasSingleItem();
        await Assert.That(privilege.Requests).HasSingleItem();
        await Assert.That(privilege.Requests[0].Command.Kind).IsEqualTo(ProcessCommandKind.EndProcess);
        await Assert.That(CommandDispatcher.IsHelperWhitelisted(ProcessCommandKind.EndProcess)).IsTrue();
        await Assert.That(CommandDispatcher.IsHelperWhitelisted(ProcessCommandKind.RunNewTask)).IsFalse();
    }

    [Test]
    public async Task Batch_efficiency_and_priority_require_confirmation()
    {
        ProcessRow notepad = Row(100, "notepad.exe");
        var batch = new CommandPolicyContext(SelfPid: 500, IsElevated: false, TargetCount: 3);
        CommandPolicyDecision efficiency = CommandPolicy.Evaluate(
            new ProcessCommand { Kind = ProcessCommandKind.SetEfficiencyMode, Target = notepad.Key, EnableEfficiencyMode = true },
            notepad,
            batch);
        await Assert.That(efficiency.IsAllowed).IsTrue();
        await Assert.That(efficiency.Confirmation).IsEqualTo(ConfirmationRequirement.Required);

        CommandPolicyDecision priority = CommandPolicy.Evaluate(
            new ProcessCommand { Kind = ProcessCommandKind.SetPriority, Target = notepad.Key, Priority = ProcessPriorityLevel.High },
            notepad,
            batch);
        await Assert.That(priority.Confirmation).IsEqualTo(ConfirmationRequirement.Required);

        CommandPolicyDecision singleHigh = CommandPolicy.Evaluate(
            new ProcessCommand { Kind = ProcessCommandKind.SetPriority, Target = notepad.Key, Priority = ProcessPriorityLevel.High },
            notepad,
            new CommandPolicyContext(500, false));
        await Assert.That(singleHigh.Confirmation).IsEqualTo(ConfirmationRequirement.None);
    }

    [Test]
    public async Task Process_tree_collects_descendants_cycle_safe_and_detects_protected_members()
    {
        ProcessRow[] rows =
        [
            Row(1, "root.exe"),
            Row(2, "child.exe", parent: 1),
            Row(3, "grandchild.exe", parent: 2),
            Row(4, "other.exe"),
            Row(5, "dwm.exe", parent: 2),
        ];

        List<ProcessRow> tree = ProcessTreeLogic.CollectTree(rows, new ProcessKey(1, 10_001));
        await Assert.That(tree.Select(r => r.Pid)).IsEquivalentTo([1u, 2u, 3u, 5u], CollectionOrdering.Matching);
        await Assert.That(ProcessTreeLogic.ContainsProtected(tree, 999)).IsTrue();
        await Assert.That(ProcessTreeLogic.CollectTree(rows, new ProcessKey(404, 1))).IsEmpty();
        await Assert.That(ProcessTreeLogic.ContainsProtected([rows[0]], 999)).IsFalse();
    }

    [Test]
    public async Task Dispatcher_enforces_confirmation_elevation_and_audits_every_attempt()
    {
        var actions = new FakeActionService();
        var privilege = new FakePrivilegeBroker();
        var audit = new ListAuditLog();
        var dispatcher = new CommandDispatcher(actions, privilege, audit);
        ProcessRow notepad = Row(100, "notepad.exe");
        var ctx = new CommandPolicyContext(SelfPid: 500, IsElevated: false);

        // Denied by policy -> no execution, audit failure.
        ProcessRow dwm = Row(200, "dwm.exe");
        CommandOutcome denied = await dispatcher.ExecuteAsync(new ProcessCommand { Kind = ProcessCommandKind.EndProcess, Target = dwm.Key }, dwm, ctx);
        await Assert.That(denied.Success).IsFalse();
        await Assert.That(denied.ErrorCode).IsEqualTo(WinTaskErrorCodes.ProtectedProcess);
        await Assert.That(actions.Executed).IsEmpty();
        await Assert.That(audit.Entries).HasSingleItem();

        // Confirmation required and missing -> blocked.
        CommandOutcome unconfirmed = await dispatcher.ExecuteAsync(new ProcessCommand { Kind = ProcessCommandKind.EndProcess, Target = notepad.Key }, notepad, ctx with { TargetCount = 2 });
        await Assert.That(unconfirmed.Success).IsFalse();
        await Assert.That(unconfirmed.ErrorCode).IsEqualTo(WinTaskErrorCodes.ConfirmationRequired);
        await Assert.That(actions.Executed).IsEmpty();

        // Confirmed -> executes.
        CommandOutcome ok = await dispatcher.ExecuteAsync(
            new ProcessCommand { Kind = ProcessCommandKind.EndProcess, Target = notepad.Key, ConfirmationNonce = CommandDispatcher.CreateConfirmationNonce() },
            notepad,
            ctx with { TargetCount = 2 });
        await Assert.That(ok.Success).IsTrue();
        await Assert.That(actions.Executed).HasSingleItem();

        // Requires admin -> routed through privilege broker.
        ProcessRow elevated = Row(300, "admin.exe", elevated: true);
        CommandOutcome admin = await dispatcher.ExecuteAsync(new ProcessCommand { Kind = ProcessCommandKind.EndProcess, Target = elevated.Key }, elevated, ctx);
        await Assert.That(admin.Success).IsTrue();
        await Assert.That(privilege.Requests).HasSingleItem();
        await Assert.That(privilege.Requests[0].Command.Target).IsEqualTo(elevated.Key);
        await Assert.That(actions.Executed.Count).IsEqualTo(1);

        // Action failure is returned structurally and audited.
        actions.Outcome = CommandOutcome.Fail(WinTaskErrorCodes.AccessDenied, "denied", "execute", 5);
        CommandOutcome failed = await dispatcher.ExecuteAsync(new ProcessCommand { Kind = ProcessCommandKind.EndProcess, Target = notepad.Key }, notepad, ctx);
        await Assert.That(failed.Success).IsFalse();
        await Assert.That(failed.NativeCode).IsEqualTo(5);
        await Assert.That(audit.Entries.Count).IsEqualTo(5);
        await Assert.That(audit.Entries[^1].ErrorCode).IsEqualTo(WinTaskErrorCodes.AccessDenied);
    }

    [Test]
    public async Task Dispatcher_returns_needs_elevation_when_no_privilege_broker_is_available()
    {
        var dispatcher = new CommandDispatcher(new FakeActionService());
        ProcessRow elevated = Row(300, "admin.exe", elevated: true);
        CommandOutcome outcome = await dispatcher.ExecuteAsync(
            new ProcessCommand { Kind = ProcessCommandKind.EndProcess, Target = elevated.Key },
            elevated,
            new CommandPolicyContext(500, IsElevated: false));
        await Assert.That(outcome.Success).IsFalse();
        await Assert.That(outcome.ErrorCode).IsEqualTo(WinTaskErrorCodes.NeedsElevation);
    }

    [Test]
    public async Task Metadata_service_dedupes_inflight_resolves_and_evicts_oldest()
    {
        var resolver = new FakeMetadataResolver();
        var service = new ProcessMetadataService(resolver, maxEntries: 2);
        ProcessKey key = new(10, 10_010);

        Task<Result<ProcessMetadata>> first = service.GetOrResolveAsync(key).AsTask();
        Task<Result<ProcessMetadata>> second = service.GetOrResolveAsync(key).AsTask();
        Result<ProcessMetadata>[] results = await Task.WhenAll(first, second);
        await Assert.That(resolver.Calls).IsEqualTo(1);
        await Assert.That(results[0].IsSuccess).IsTrue();
        await Assert.That(results[1].IsSuccess).IsTrue();
        await Assert.That(service.Count).IsEqualTo(1);

        Result<ProcessMetadata> cached = await service.GetOrResolveAsync(key);
        await Assert.That(cached.IsSuccess).IsTrue();
        await Assert.That(resolver.Calls).IsEqualTo(1);

        await service.GetOrResolveAsync(new ProcessKey(11, 10_011));
        await service.GetOrResolveAsync(new ProcessKey(12, 10_012));
        await Assert.That(service.Count).IsEqualTo(2);
        await Assert.That(service.TryGet(new ProcessKey(10, 10_010))).IsNull();
        await Assert.That(service.TryGet(new ProcessKey(12, 10_012))).IsNotNull();
    }

    [Test]
    public async Task Metadata_prefetch_fills_columns_without_detail_and_prioritizes_visible_and_hot_rows()
    {
        var resolver = new FakeMetadataResolver
        {
            Resolve = key => new ProcessMetadata(key, $@"C:\Windows\System32\p{key.Pid}.exe", "cmd.exe --flag", "User", "S-1-5-21-1", "Microsoft", "有效", IsElevated: false),
        };
        var service = new ProcessMetadataService(resolver, maxEntries: 64);
        var columns = new ProcessColumns(3);
        columns.Keys[0] = new ProcessKey(10, 10_010);
        columns.Keys[1] = new ProcessKey(11, 10_011);
        columns.Keys[2] = new ProcessKey(12, 10_012);
        columns.Flags[0] = ProcessFlags.HasVisibleWindow;
        columns.CpuPercents[2] = 5;
        columns.Count = 3;

        service.RequestPrefetch(columns, 3);
        for (int i = 0; i < 100 && service.Count < 3; i++)
        {
            await Task.Delay(20);
        }

        await Assert.That(service.Count).IsEqualTo(3);
        await Assert.That(service.TryGet(new ProcessKey(11, 10_011))?.Path).IsEqualTo(@"C:\Windows\System32\p11.exe");
        int calls = resolver.Calls;
        service.RequestPrefetch(columns, 3);
        await Task.Delay(50);
        await Assert.That(resolver.Calls).IsEqualTo(calls);
    }

    [Test]
    public async Task Sampling_coordinator_prefetches_metadata_for_grouping_and_columns()
    {
        var time = new ManualTimeProvider();
        var source = new FakeProcessSource();
        source.Processes.Add(new RawProcessSample(
            new ProcessKey(20, 20_020), 0, "worker.exe", null, 1_000, 1, 10, 8, 1, 1024, 2048, 4096, 0, 0, 0, 0, 0, 0, false, false, false, false));
        var store = new SnapshotStore();
        var service = new ProcessMetadataService(new FakeMetadataResolver
        {
            Resolve = key => new ProcessMetadata(key, @"C:\Windows\System32\worker.exe", "worker.exe --bg", "Alice", "S-1-5-21-1", "Contoso", "有效", false, FileDescription: "Worker Service", DisplayName: "Worker Service", ApplicationName: "Worker Service"),
        });
        var sampler = new SamplingCoordinator(new SamplingSources(source), store, time, metadata: service);
        try
        {
            await sampler.SampleOnceAsync();
            for (int i = 0; i < 100 && service.Count < 1; i++)
            {
                await Task.Delay(20);
            }

            await sampler.SampleOnceAsync();
            using SnapshotLease lease = store.AcquireLatest()!;
            ProcessRowView row = lease.Snapshot.Columns.Row(0);
            await Assert.That(row.Path).IsEqualTo(@"C:\Windows\System32\worker.exe");
            await Assert.That(row.CommandLine).IsEqualTo("worker.exe --bg");
            await Assert.That(row.UserName).IsEqualTo("Alice");
            await Assert.That(row.Publisher).IsEqualTo("Contoso");
            await Assert.That(row.Signature).IsEqualTo("有效");
            await Assert.That(row.DisplayName).IsEqualTo("Worker Service");
            await Assert.That(row.ApplicationName).IsEqualTo("Worker Service");
            await Assert.That(ProcessViewLogic.IsWindowsProcess(row)).IsTrue();
        }
        finally
        {
            sampler.Dispose();
        }
    }

    [Test]
    public async Task Hardware_service_returns_cache_and_refreshes_in_background()
    {
        var source = new FakeHardwareSource
        {
            Overview = new HardwareOverview { CollectedAtUnixMs = 123, Cpu = new CpuHardwareInfo { Name = "Test CPU" } },
        };
        var service = new HardwareService(source);
        await Assert.That(service.HasCache).IsFalse();
        await Assert.That((await service.GetAsync()).Cpu.Name).IsNull();

        HardwareOverview first = await service.GetAsync(refresh: true);
        await Assert.That(first.Cpu.Name).IsEqualTo("Test CPU");
        await Assert.That(service.HasCache).IsTrue();
        await Assert.That(source.Calls).IsGreaterThanOrEqualTo(1);

        int callsAfterCollect = source.Calls;
        HardwareOverview cached = await service.GetAsync();
        await Assert.That(cached.CollectedAtUnixMs).IsEqualTo(123);
        await Assert.That(source.Calls).IsEqualTo(callsAfterCollect);

        source.Error = "failed";
        HardwareOverview afterFailure = await service.GetAsync(refresh: true);
        await Assert.That(afterFailure.Cpu.Name).IsEqualTo("Test CPU");
    }

    [Test]
    public async Task Hardware_service_overview_uses_fast_path_and_detailed_read_uses_runtime_probe()
    {
        var source = new FakeHardwareSource
        {
            Overview = new HardwareOverview { CollectedAtUnixMs = 200, Cpu = new CpuHardwareInfo { Name = "Overview CPU" } },
            Detailed = new HardwareOverview
            {
                CollectedAtUnixMs = 300,
                Cpu = new CpuHardwareInfo { Name = "Detailed CPU" },
                Gpus = [new GpuHardwareInfo { Index = 0, Name = "GPU", DirectXVersion = "12 (FL 12.1)" }],
            },
        };
        var service = new HardwareService(source);

        HardwareOverview overview = await service.GetOverviewAsync(refresh: true);
        await Assert.That(overview.Cpu.Name).IsEqualTo("Overview CPU");
        await Assert.That(source.OverviewCalls).IsEqualTo(1);
        await Assert.That(source.Calls).IsEqualTo(0).Because("the performance overview must not run the Direct3D detail probe");
        await Assert.That(service.Cached.CollectedAtUnixMs).IsEqualTo(200);

        HardwareOverview detailed = await service.GetAsync(refresh: true);
        await Assert.That(detailed.Cpu.Name).IsEqualTo("Detailed CPU");
        await Assert.That(source.Calls).IsEqualTo(1);
        await Assert.That(detailed.Gpus[0].DirectXVersion).IsEqualTo("12 (FL 12.1)");
        await Assert.That(service.Cached.CollectedAtUnixMs).IsEqualTo(300);
    }
}
