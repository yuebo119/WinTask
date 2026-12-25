using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine.Tests;

public sealed class ProcessGroupingTests
{
    private static ProcessRow TreeRow(
        uint pid,
        string name,
        string? group = null,
        uint parent = 0,
        double? cpu = 0,
        double? memory = 0,
        bool window = false,
        string? path = null,
        ProcessPowerLevel? power = null,
        string status = "运行中",
        long? creation = null,
        int session = 0)
    {
        string groupName = string.IsNullOrEmpty(group) ? name : group;
        return new ProcessRow(
            new ProcessKey(pid, creation ?? 10_000 + pid),
            name,
            status,
            cpu,
            memory,
            0,
            0,
            0,
            power,
            path,
            groupName,
            ParentPid: parent,
            SessionId: session,
            HasVisibleWindow: window,
            Flags: window ? ProcessFlags.HasVisibleWindow : ProcessFlags.None);
    }

    private static ProcessRow[] ApplicationTreeRows() =>
    [
        TreeRow(100, "ZCode.exe", group: "ZCode", cpu: 5, memory: 100, window: true, power: ProcessPowerLevel.VeryLow),
        TreeRow(101, "node.exe", group: "node", parent: 100, cpu: 2, memory: 50, power: ProcessPowerLevel.Medium),
        TreeRow(102, "conhost.exe", group: "conhost", parent: 101, cpu: 0, memory: 5),
        TreeRow(103, "python.exe", group: "python", parent: 100, cpu: 1, memory: 20, power: ProcessPowerLevel.Low),
        TreeRow(200, "magpie.exe", group: "magpie", cpu: 10, memory: 80, window: true, power: ProcessPowerLevel.High),
        TreeRow(201, "magpie-bun.exe", group: "magpie-bun", parent: 200, cpu: 3, memory: 30),
        TreeRow(300, "childapp.exe", group: "ChildApp", parent: 100, cpu: 7, memory: 70, window: true),
        TreeRow(400, "explorer.exe", group: "explorer", cpu: 1, memory: 40, window: true),
        TreeRow(401, "startupapp.exe", group: "StartupApp", parent: 400, cpu: 2, memory: 10),
        TreeRow(500, "svchost.exe", group: "svchost", path: @"C:\Windows\System32\svchost.exe", memory: 12),
    ];

    [Test]
    public async Task App_identity_tree_groups_application_tree_and_excludes_only_system_and_shell_hosts()
    {
        ProcessRow[] rows = ApplicationTreeRows();

        ProcessViewRow[] view = ProcessViewLogic.BuildView(rows, null, ProcessSort.Default, ProcessViewMode.Apps);

        string[] sections = view.Where(r => r.IsSection).Select(r => r.Row.Name).ToArray();
        await Assert.That(sections).IsEquivalentTo(["应用", "后台进程", "Windows 进程"]);
        await Assert.That(view.First(r => r.IsSection && r.Row.Name == "应用").ChildCount).IsEqualTo(3);
        await Assert.That(view.First(r => r.IsSection && r.Row.Name == "后台进程").ChildCount).IsEqualTo(1);
        await Assert.That(view.First(r => r.IsSection && r.Row.Name == "Windows 进程").ChildCount).IsEqualTo(2);

        ProcessViewRow zcode = view.First(r => r.IsGroup && r.GroupKey == "ZCode");
        await Assert.That(zcode.ChildCount).IsEqualTo(4);
        await Assert.That(zcode.Row.CpuPercent).IsEqualTo(15);
        await Assert.That(zcode.Row.MemoryBytes).IsEqualTo(240);
        await Assert.That(zcode.Row.Power).IsEqualTo(ProcessPowerLevel.Medium);
        await Assert.That(zcode.GroupReason).IsEqualTo(ProcessGroupReason.None);

        ProcessViewRow[] zcodeMembers = view.Where(r => r.IsProcess && r.GroupKey == "ZCode").ToArray();
        await Assert.That(zcodeMembers.Select(r => (int)r.Row.Pid)).IsEquivalentTo([100, 101, 103, 300]);
        await Assert.That(zcodeMembers.First(r => r.Row.Pid == 100).GroupReason).IsEqualTo(ProcessGroupReason.MainWindow);
        await Assert.That(zcodeMembers.First(r => r.Row.Pid == 101).GroupReason).IsEqualTo(ProcessGroupReason.ChildProcess);
        await Assert.That(zcodeMembers.First(r => r.Row.Pid == 103).GroupReason).IsEqualTo(ProcessGroupReason.ChildProcess);
        await Assert.That(zcodeMembers.First(r => r.Row.Pid == 300).GroupReason).IsEqualTo(ProcessGroupReason.ChildProcess);

        ProcessViewRow magpie = view.First(r => r.IsGroup && r.GroupKey == "magpie");
        await Assert.That(magpie.ChildCount).IsEqualTo(2);
        await Assert.That(magpie.Row.CpuPercent).IsEqualTo(13);
        await Assert.That(magpie.Row.MemoryBytes).IsEqualTo(110);
        await Assert.That(view.Count(r => r.IsProcess && r.GroupKey == "magpie")).IsEqualTo(2);

        // Process-tree grouping keeps a window-owning child inside its parent application tree.
        await Assert.That(view.Any(r => r.IsGroup && r.GroupKey == "ChildApp")).IsFalse();
        ProcessViewRow childApp = view.First(r => r.IsProcess && r.Row.Pid == 300);
        await Assert.That(childApp.Row.Name).IsEqualTo("childapp.exe");
        await Assert.That(childApp.GroupKey).IsEqualTo("ZCode");

        // Explorer is a boundary: processes launched by the shell are not swallowed into explorer's group.
        ProcessViewRow explorer = view.First(r => r.IsProcess && r.Row.Pid == 400);
        await Assert.That(explorer.GroupKey).IsEqualTo("explorer");
        ProcessViewRow startup = view.First(r => r.IsProcess && r.Row.Pid == 401);
        await Assert.That(startup.GroupKey).IsEqualTo("StartupApp");
        await Assert.That(view.Count(r => r.IsProcess && r.Row.Pid == 401)).IsEqualTo(1);
        ProcessViewRow svchost = view.First(r => r.IsProcess && r.Row.Pid == 500);
        await Assert.That(svchost.Row.Name).IsEqualTo("svchost.exe");

        // System hosts never join an application group: conhost is a standalone Windows process row.
        ProcessViewRow conhost = view.First(r => r.IsProcess && r.Row.Pid == 102);
        await Assert.That(conhost.Row.Name).IsEqualTo("conhost.exe");
        await Assert.That(view.Any(r => r.IsGroup && r.GroupKey == "conhost")).IsFalse();

        // Every snapshot row appears exactly once across the view (no duplicates or losses).
        int[] pids = view.Where(r => r.IsProcess && r.Row.Pid != 0).Select(r => (int)r.Row.Pid).OrderBy(pid => pid).ToArray();
        await Assert.That(pids).IsEquivalentTo([100, 101, 102, 103, 200, 201, 300, 400, 401, 500]);

        ProcessViewLogic.ProcessGroupMembership? nodeMembership = ProcessViewLogic.FindGroupMembership(rows, ProcessGroupingMode.AppIdentityTree, new ProcessKey(101, 10_101));
        await Assert.That(nodeMembership).IsNotNull();
        await Assert.That(nodeMembership!.Value.GroupName).IsEqualTo("ZCode");
        await Assert.That(nodeMembership.Value.Reason).IsEqualTo(ProcessGroupReason.ChildProcess);
        await Assert.That(nodeMembership.Value.RootPid).IsEqualTo(100);

        ProcessViewLogic.ProcessGroupMembership? conhostMembership = ProcessViewLogic.FindGroupMembership(rows, ProcessGroupingMode.AppIdentityTree, new ProcessKey(102, 10_102));
        await Assert.That(conhostMembership).IsNull();

        IReadOnlyList<ProcessViewLogic.ProcessGroupMember> members = ProcessViewLogic.GetGroupMembers(rows, ProcessGroupingMode.AppIdentityTree, "ZCode");
        await Assert.That(members.Select(m => (int)m.Row.Pid)).IsEquivalentTo([100, 101, 103, 300]);
        await Assert.That(members.First(m => m.Row.Pid == 100).Reason).IsEqualTo(ProcessGroupReason.MainWindow);
        await Assert.That(members.First(m => m.Row.Pid == 101).Reason).IsEqualTo(ProcessGroupReason.ChildProcess);
    }

    [Test]
    public async Task Unified_partition_removes_sections_but_keeps_grouping_and_single_membership()
    {
        ProcessRow[] rows = ApplicationTreeRows();

        ProcessViewRow[] unified = ProcessViewLogic.BuildView(
            rows,
            null,
            ProcessSort.Default,
            ProcessViewMode.Apps,
            partitionMode: ProcessPartitionMode.Unified);

        await Assert.That(unified.Any(r => r.IsSection)).IsFalse();
        await Assert.That(unified.Any(r => r.IsGroup && r.GroupKey == "ZCode" && r.ChildCount == 4)).IsTrue();
        await Assert.That(unified.Any(r => r.IsGroup && r.GroupKey == "magpie" && r.ChildCount == 2)).IsTrue();
        int[] pids = unified.Where(r => r.IsProcess && r.Row.Pid != 0).Select(r => (int)r.Row.Pid).OrderBy(pid => pid).ToArray();
        await Assert.That(pids).IsEquivalentTo([100, 101, 102, 103, 200, 201, 300, 400, 401, 500]);
        await Assert.That(unified.First(r => r.IsProcess && r.Row.Pid == 500).Row.Name).IsEqualTo("svchost.exe");
        await Assert.That(unified.First(r => r.IsGroup && r.GroupKey == "ZCode").Row.CpuPercent).IsEqualTo(15);
        await Assert.That(unified.First(r => r.IsGroup && r.GroupKey == "magpie").Row.CpuPercent).IsEqualTo(13);
    }

    [Test]
    public async Task Tree_grouping_respects_collapse_and_search_filters_members()
    {
        ProcessRow[] rows = ApplicationTreeRows();

        ProcessViewRow[] collapsed = ProcessViewLogic.BuildView(
            rows,
            null,
            ProcessSort.Default,
            ProcessViewMode.Apps,
            collapsedGroups: new HashSet<string> { "ZCode" });
        ProcessViewRow collapsedHeader = collapsed.First(r => r.IsGroup && r.GroupKey == "ZCode");
        await Assert.That(collapsedHeader.IsExpanded).IsFalse();
        await Assert.That(collapsed.Any(r => r.IsProcess && r.GroupKey == "ZCode")).IsFalse();

        ProcessViewRow[] filteredMember = ProcessViewLogic.BuildView(
            rows,
            "node",
            ProcessSort.Default,
            ProcessViewMode.Apps,
            collapsedGroups: new HashSet<string> { "ZCode" });
        ProcessViewRow filteredHeader = filteredMember.First(r => r.IsGroup && r.GroupKey == "ZCode");
        await Assert.That(filteredHeader.IsExpanded).IsTrue();
        await Assert.That(filteredHeader.ChildCount).IsEqualTo(1);
        await Assert.That(filteredMember.Count(r => r.IsProcess && r.GroupKey == "ZCode")).IsEqualTo(1);
        await Assert.That(filteredMember.First(r => r.IsProcess && r.GroupKey == "ZCode").Row.Pid).IsEqualTo(101);
        await Assert.That(filteredMember.Any(r => r.Row.Pid == 102)).IsFalse();

        ProcessViewRow[] filteredGroup = ProcessViewLogic.BuildView(
            rows,
            "zcode",
            ProcessSort.Default,
            ProcessViewMode.Apps,
            collapsedGroups: new HashSet<string> { "ZCode" });
        await Assert.That(filteredGroup.Count(r => r.IsProcess && r.GroupKey == "ZCode")).IsEqualTo(4);
        await Assert.That(filteredGroup.Any(r => r.IsProcess && r.Row.Pid == 500)).IsFalse();

        ProcessViewRow[] filteredHost = ProcessViewLogic.BuildView(rows, "conhost", ProcessSort.Default, ProcessViewMode.Apps);
        await Assert.That(filteredHost.Count(r => r.IsProcess)).IsEqualTo(1);
        await Assert.That(filteredHost.First(r => r.IsProcess).Row.Name).IsEqualTo("conhost.exe");
    }

    [Test]
    public async Task Executable_name_grouping_keeps_legacy_flat_name_groups()
    {
        ProcessRow[] rows = ApplicationTreeRows();

        ProcessViewRow[] legacy = ProcessViewLogic.BuildView(
            rows,
            null,
            ProcessSort.Default,
            ProcessViewMode.Apps,
            groupingMode: ProcessGroupingMode.ExecutableName);

        string[] sections = legacy.Where(r => r.IsSection).Select(r => r.Row.Name).ToArray();
        await Assert.That(sections).IsEquivalentTo(["应用", "后台进程", "Windows 进程"]);
        await Assert.That(legacy.Any(r => r.IsGroup)).IsFalse();
        int[] pids = legacy.Where(r => r.IsProcess && r.Row.Pid != 0).Select(r => (int)r.Row.Pid).OrderBy(pid => pid).ToArray();
        await Assert.That(pids).IsEquivalentTo([100, 101, 102, 103, 200, 201, 300, 400, 401, 500]);

        // Legacy grouping only counts same executable names; ZCode no longer absorbs node.exe/python.exe.
        ProcessViewRow zcode = legacy.First(r => r.IsProcess && r.Row.Pid == 100);
        await Assert.That(zcode.Row.CpuPercent).IsEqualTo(5);
        ProcessViewRow magpie = legacy.First(r => r.IsProcess && r.Row.Pid == 200);
        await Assert.That(magpie.Row.CpuPercent).IsEqualTo(10);
        await Assert.That(legacy.Count(r => r.IsProcess && r.GroupKey == "node")).IsEqualTo(1);

        ProcessViewLogic.ProcessGroupMembership? nodeLegacy = ProcessViewLogic.FindGroupMembership(rows, ProcessGroupingMode.ExecutableName, new ProcessKey(101, 10_101));
        await Assert.That(nodeLegacy).IsNull();
        ProcessViewLogic.ProcessGroupMembership? zcodeLegacy = ProcessViewLogic.FindGroupMembership(rows, ProcessGroupingMode.ExecutableName, new ProcessKey(100, 10_100));
        await Assert.That(zcodeLegacy).IsNotNull();
        await Assert.That(zcodeLegacy!.Value.GroupName).IsEqualTo("ZCode");
        await Assert.That(zcodeLegacy.Value.Reason).IsEqualTo(ProcessGroupReason.MainWindow);
        IReadOnlyList<ProcessViewLogic.ProcessGroupMember> zcodeMembers = ProcessViewLogic.GetGroupMembers(rows, ProcessGroupingMode.ExecutableName, "ZCode");
        await Assert.That(zcodeMembers.Select(m => (int)m.Row.Pid)).IsEquivalentTo([100]);

        ProcessViewRow[] legacyUnified = ProcessViewLogic.BuildView(
            rows,
            null,
            ProcessSort.Default,
            ProcessViewMode.Apps,
            groupingMode: ProcessGroupingMode.ExecutableName,
            partitionMode: ProcessPartitionMode.Unified);
        await Assert.That(legacyUnified.Any(r => r.IsSection)).IsFalse();
        await Assert.That(legacyUnified.Count(r => r.IsProcess)).IsEqualTo(10);
    }

    [Test]
    public async Task Background_process_trees_group_with_root_and_child_reasons()
    {
        ProcessRow[] rows =
        [
            TreeRow(500, "python.exe", group: "python", cpu: null, memory: 10, power: ProcessPowerLevel.Low),
            TreeRow(501, "python.exe", group: "python", parent: 500, cpu: 5, memory: null, power: ProcessPowerLevel.High),
            TreeRow(502, "python.exe", group: "python", cpu: 1, memory: 20),
            TreeRow(600, "launcher.exe", group: "launcher", cpu: 2, memory: 30),
            TreeRow(601, "worker.exe", group: "worker", parent: 600, cpu: 4, memory: 40),
        ];

        ProcessViewRow[] view = ProcessViewLogic.BuildView(rows, null, ProcessSort.Default, ProcessViewMode.Apps);

        await Assert.That(view.Where(r => r.IsSection).Select(r => r.Row.Name)).IsEquivalentTo(["后台进程"]);
        ProcessViewRow python = view.First(r => r.IsGroup && r.GroupKey == "python");
        await Assert.That(python.ChildCount).IsEqualTo(2);
        await Assert.That(python.Row.CpuPercent).IsEqualTo(5);
        await Assert.That(python.Row.MemoryBytes).IsEqualTo(10);
        await Assert.That(python.Row.Power).IsEqualTo(ProcessPowerLevel.High);
        await Assert.That(view.Any(r => r.IsProcess && r.Row.Pid == 502)).IsTrue();

        ProcessViewRow launcher = view.First(r => r.IsGroup && r.GroupKey == "launcher");
        await Assert.That(launcher.ChildCount).IsEqualTo(2);

        ProcessViewLogic.ProcessGroupMembership? root = ProcessViewLogic.FindGroupMembership(rows, ProcessGroupingMode.AppIdentityTree, new ProcessKey(500, 10_500));
        await Assert.That(root).IsNotNull();
        await Assert.That(root!.Value.GroupName).IsEqualTo("python");
        await Assert.That(root.Value.Reason).IsEqualTo(ProcessGroupReason.GroupRoot);
        await Assert.That(root.Value.RootPid).IsEqualTo(500);

        ProcessViewLogic.ProcessGroupMembership? worker = ProcessViewLogic.FindGroupMembership(rows, ProcessGroupingMode.AppIdentityTree, new ProcessKey(601, 10_601));
        await Assert.That(worker).IsNotNull();
        await Assert.That(worker!.Value.GroupName).IsEqualTo("launcher");
        await Assert.That(worker.Value.Reason).IsEqualTo(ProcessGroupReason.ChildProcess);
        await Assert.That(worker.Value.RootPid).IsEqualTo(600);

        ProcessViewLogic.ProcessGroupMembership? single = ProcessViewLogic.FindGroupMembership(rows, ProcessGroupingMode.AppIdentityTree, new ProcessKey(502, 10_502));
        await Assert.That(single).IsNull();
        await Assert.That(view.Where(r => r.IsProcess).Select(r => (int)r.Row.Pid).OrderBy(pid => pid).ToArray())
            .IsEquivalentTo([500, 501, 502, 600, 601]);
    }

    [Test]
    public async Task Invalid_parent_creation_order_is_not_used_for_grouping()
    {
        ProcessRow[] rows =
        [
            TreeRow(700, "app.exe", group: "app", cpu: 1, window: true, creation: 900_000),
            TreeRow(701, "stale-child.exe", group: "stale-child", parent: 700, cpu: 2, creation: 100_000),
            TreeRow(702, "child.exe", group: "child", parent: 700, cpu: 3, creation: 950_000),
        ];

        ProcessViewRow[] view = ProcessViewLogic.BuildView(rows, null, ProcessSort.Default, ProcessViewMode.Apps);
        await Assert.That(view.Count(r => r.IsProcess && r.GroupKey == "app")).IsEqualTo(2);
        await Assert.That(view.Any(r => r.IsProcess && r.Row.Pid == 702 && r.GroupReason == ProcessGroupReason.ChildProcess)).IsTrue();
        ProcessViewRow stale = view.First(r => r.IsProcess && r.Row.Pid == 701);
        await Assert.That(stale.GroupKey).IsEqualTo("stale-child");
        await Assert.That(ProcessViewLogic.FindGroupMembership(rows, ProcessGroupingMode.AppIdentityTree, new ProcessKey(701, 100_000))).IsNull();
    }

    [Test]
    public async Task Friendly_display_names_drive_group_titles_sorting_and_search()
    {
        ProcessRow explorer = TreeRow(700, "explorer.exe", group: "explorer", cpu: 1, memory: 40, window: true, path: @"C:\Windows\explorer.exe") with { DisplayName = "Windows 资源管理器" };
        ProcessRow edge = TreeRow(701, "msedge.exe", group: "msedge", cpu: 2, memory: 50, window: true, path: @"C:\Edge\msedge.exe") with { DisplayName = "Microsoft Edge" };
        ProcessRow gpu = TreeRow(702, "msedge.exe", group: "msedge", parent: 701, cpu: 1, memory: 10, path: @"C:\Edge\msedge.exe") with { DisplayName = "GPU 进程" };
        ProcessRow[] rows = [explorer, edge, gpu];

        ProcessViewRow[] view = ProcessViewLogic.BuildView(rows, null, ProcessSort.Default, ProcessViewMode.Apps);
        ProcessViewRow edgeGroup = view.First(r => r.IsGroup && r.GroupKey == "msedge");
        await Assert.That(edgeGroup.Row.DisplayName).IsEqualTo("Microsoft Edge");
        await Assert.That(edgeGroup.Row.Path).IsEqualTo(@"C:\Edge\msedge.exe");
        ProcessViewRow explorerRow = view.First(r => r.IsProcess && r.Row.Pid == 700);
        await Assert.That(explorerRow.Row.Name).IsEqualTo("explorer");
        await Assert.That(explorerRow.Row.DisplayName).IsEqualTo("Windows 资源管理器");
        await Assert.That(explorerRow.Row.Path).IsEqualTo(@"C:\Windows\explorer.exe");

        await Assert.That(ProcessViewLogic.FilterAndSort(rows, "资源管理器", new ProcessSort(ProcessColumnKey.Name, Descending: false)).Select(r => r.Name).ToArray())
            .IsEquivalentTo(["explorer.exe"]);
        await Assert.That(ProcessViewLogic.FilterAndSort(rows, "GPU 进程", new ProcessSort(ProcessColumnKey.Name, Descending: false)).Select(r => r.Pid).ToArray())
            .IsEquivalentTo([702u]);
        ProcessRow[] byName = ProcessViewLogic.FilterAndSort(rows, null, new ProcessSort(ProcessColumnKey.Name, Descending: false));
        await Assert.That(byName.Select(r => r.Name).ToArray()).IsEquivalentTo(["msedge.exe", "msedge.exe", "explorer.exe"]);
    }

    [Test]
    public async Task Group_titles_use_main_application_name_not_child_roles()
    {
        // Reproduces the ZCode/magpie case: main metadata can arrive after helper metadata, and the
        // renderer/Bun child must never become the application group title.
        ProcessRow zcodeMain = TreeRow(100, "ZCode.exe", group: "ZCode", cpu: 1, memory: 80, window: true, path: @"C:\Apps\ZCode.exe");
        ProcessRow zcodeRenderer = TreeRow(101, "ZCode.exe", group: "ZCode", parent: 100, cpu: 30, memory: 20, path: @"C:\Apps\ZCode.exe")
        with
        {
            DisplayName = "页面渲染器",
            ApplicationName = "ZCode",
        };
        ProcessRow magpieMain = TreeRow(200, "magpie.exe", group: "magpie", cpu: 1, memory: 60, window: true, path: @"C:\Apps\magpie.exe");
        ProcessRow bunChild = TreeRow(201, "magpie-bun.exe", group: "magpie-bun", parent: 200, cpu: 25, memory: 15, path: @"C:\Apps\magpie-bun.exe")
        with
        {
            DisplayName = "Bun",
            ApplicationName = "Bun",
        };
        ProcessRow[] pending = [zcodeMain, zcodeRenderer, magpieMain, bunChild];

        ProcessViewRow[] view = ProcessViewLogic.BuildView(pending, null, ProcessSort.Default, ProcessViewMode.Apps);
        ProcessViewRow zcodeGroup = view.First(r => r.IsGroup && r.GroupKey == "ZCode");
        await Assert.That(zcodeGroup.Row.DisplayName).IsEqualTo("ZCode");
        await Assert.That(zcodeGroup.Row.ApplicationName).IsEqualTo("ZCode");
        await Assert.That(zcodeGroup.Row.Path).IsEqualTo(@"C:\Apps\ZCode.exe");
        ProcessViewRow magpieGroup = view.First(r => r.IsGroup && r.GroupKey == "magpie");
        await Assert.That(magpieGroup.Row.DisplayName).IsEqualTo("magpie");
        await Assert.That(magpieGroup.Row.Path).IsEqualTo(@"C:\Apps\magpie.exe");
        await Assert.That(view.First(r => r.IsProcess && r.Row.Pid == 101).Row.DisplayName).IsEqualTo("页面渲染器");
        await Assert.That(view.First(r => r.IsProcess && r.Row.Pid == 201).Row.DisplayName).IsEqualTo("Bun");

        // A role-only child (no ApplicationName) must still not leak into the group title.
        ProcessRow rendererOnly = TreeRow(102, "ZCode.exe", group: "ZCode", parent: 100, cpu: 5, path: @"C:\Apps\ZCode.exe")
        with
        {
            DisplayName = "页面渲染器",
        };
        ProcessViewRow[] roleOnly = ProcessViewLogic.BuildView([zcodeMain, rendererOnly], null, ProcessSort.Default, ProcessViewMode.Apps);
        await Assert.That(roleOnly.First(r => r.IsGroup && r.GroupKey == "ZCode").Row.DisplayName).IsEqualTo("ZCode");

        // Search that matches only a child keeps the group title tied to the main application.
        ProcessViewRow[] filtered = ProcessViewLogic.BuildView(pending, "页面渲染器", ProcessSort.Default, ProcessViewMode.Apps);
        await Assert.That(filtered.First(r => r.IsGroup && r.GroupKey == "ZCode").Row.DisplayName).IsEqualTo("ZCode");
        await Assert.That(filtered.Count(r => r.IsProcess && r.GroupKey == "ZCode")).IsEqualTo(1);

        // Resolved main metadata and a role-free ApplicationName take over the title.
        ProcessRow resolvedMain = zcodeMain with { DisplayName = "ZCode", ApplicationName = "ZCode" };
        ProcessRow roleOnRoot = magpieMain with { DisplayName = "页面渲染器", ApplicationName = "magpie" };
        ProcessViewRow[] resolved = ProcessViewLogic.BuildView([resolvedMain, zcodeRenderer, roleOnRoot, bunChild], null, ProcessSort.Default, ProcessViewMode.Apps);
        await Assert.That(resolved.First(r => r.IsGroup && r.GroupKey == "ZCode").Row.DisplayName).IsEqualTo("ZCode");
        await Assert.That(resolved.First(r => r.IsGroup && r.GroupKey == "magpie").Row.DisplayName).IsEqualTo("magpie");
        await Assert.That(resolved.First(r => r.IsProcess && r.Row.Pid == 201).Row.DisplayName).IsEqualTo("Bun");

        // Legacy ExecutableName grouping follows the same main-process rule.
        ProcessViewRow[] legacy = ProcessViewLogic.BuildView(
            pending,
            null,
            ProcessSort.Default,
            ProcessViewMode.Apps,
            groupingMode: ProcessGroupingMode.ExecutableName);
        ProcessViewRow legacyZcode = legacy.First(r => r.IsGroup && r.GroupKey == "ZCode");
        await Assert.That(legacyZcode.Row.DisplayName).IsEqualTo("ZCode");
        await Assert.That(legacyZcode.Row.Path).IsEqualTo(@"C:\Apps\ZCode.exe");
    }

    [Test]
    public async Task Search_match_reason_identifies_command_line_root_and_keeps_group_visible()
    {
        const string MarkTextExe = @"C:\Users\Demo\AppData\Local\Programs\marktext\marktext.exe";
        ProcessRow markMain = TreeRow(800, "marktext.exe", group: "MarkText", cpu: 1, memory: 100, window: true, path: MarkTextExe) with
        {
            DisplayName = "MarkText",
            ApplicationName = "MarkText",
            CommandLine = "\"" + MarkTextExe + "\" \"C:\\Demo\\projects\\wintask\\README.md\"",
        };
        ProcessRow markRenderer = TreeRow(801, "marktext.exe", group: "MarkText", parent: 800, cpu: 1, memory: 50, path: MarkTextExe) with
        {
            DisplayName = "页面渲染器",
            ApplicationName = "MarkText",
            CommandLine = "\"" + MarkTextExe + "\" --type=renderer",
        };
        ProcessRow winTask = TreeRow(900, "WinTask.exe", group: "WinTask", window: true, path: @"C:\Users\Demo\Downloads\WinTask.exe") with
        {
            DisplayName = "WinTask",
            ApplicationName = "WinTask",
            CommandLine = "\"C:\\Users\\Demo\\Downloads\\WinTask.exe\"",
        };
        ProcessRow[] rows = [markMain, markRenderer, winTask];

        ProcessViewRow[] view = ProcessViewLogic.BuildView(rows, "wintask", ProcessSort.Default, ProcessViewMode.Apps);
        ProcessViewRow group = view.First(r => r.IsGroup && r.GroupKey == "MarkText");
        await Assert.That(group.ChildCount).IsEqualTo(2);
        await Assert.That(group.SearchMatchField).IsEqualTo(ProcessSearchMatchField.CommandLine);
        await Assert.That(group.SearchMatchSource.IsValid).IsTrue();
        await Assert.That(group.SearchMatchSource.Pid).IsEqualTo(800u);
        await Assert.That(ProcessViewLogic.SearchMatchExcerpt(group.SearchMatchSource, group.SearchMatchField, "wintask"))
            .Contains("wintask").WithComparison(StringComparison.OrdinalIgnoreCase);
        await Assert.That(view.First(r => r.IsProcess && r.Row.Pid == 800).SearchMatchField).IsEqualTo(ProcessSearchMatchField.CommandLine);
        await Assert.That(view.First(r => r.IsProcess && r.Row.Pid == 801).SearchMatchField).IsEqualTo(ProcessSearchMatchField.None);
        await Assert.That(view.First(r => r.Row.Pid == 900).SearchMatchField).IsEqualTo(ProcessSearchMatchField.Name);

        ProcessViewRow[] byChild = ProcessViewLogic.BuildView(rows, "--type=renderer", ProcessSort.Default, ProcessViewMode.Apps);
        ProcessViewRow childGroup = byChild.First(r => r.IsGroup && r.GroupKey == "MarkText");
        await Assert.That(childGroup.SearchMatchField).IsEqualTo(ProcessSearchMatchField.None);
        await Assert.That(byChild.First(r => r.IsProcess && r.Row.Pid == 801).SearchMatchField).IsEqualTo(ProcessSearchMatchField.CommandLine);
        await Assert.That(byChild.Count(r => r.IsProcess && r.GroupKey == "MarkText")).IsEqualTo(1);
    }

    [Test]
    public async Task Service_tree_includes_windowed_child_and_uses_user_facing_main_process_name()
    {
        const string QqDir = @"C:\Program Files (x86)\Tencent\QQPCMgr\18.3.31342.208\";
        ProcessRow serviceRoot = TreeRow(3000, "QQPCRTP.exe", group: "QQPCRTP", parent: 1352, cpu: 1, memory: 70, session: 0);
        ProcessRow tray = TreeRow(3001, "QQPCTray.exe", group: "QQPCTray", parent: 3000, cpu: 1, memory: 92, path: QqDir + "QQPCTray.exe", session: 1) with
        {
            DisplayName = "腾讯电脑管家",
            ApplicationName = "腾讯电脑管家",
        };
        ProcessRow home = TreeRow(3002, "MiniHomePagePro.exe", group: "MiniHomePagePro", parent: 3001, cpu: 1, memory: 352, window: true, path: QqDir + "MiniHomePagePro.exe", session: 1) with
        {
            DisplayName = "腾讯电脑管家-电脑实时状态",
            ApplicationName = "腾讯电脑管家-电脑实时状态",
        };
        ProcessRow localModel = TreeRow(3003, "lmg.exe", group: "lmg", parent: 3001, cpu: 1, memory: 30, path: QqDir + "lmg.exe", session: 1) with
        {
            DisplayName = "腾讯电脑管家-本地模型工具",
            ApplicationName = "腾讯电脑管家-本地模型工具",
        };
        ProcessRow ocr = TreeRow(3004, "WeChatOCR.exe", group: "WeChatOCR", parent: 3001, cpu: 1, memory: 27, path: QqDir + "WeChatOCR.exe", session: 1) with
        {
            DisplayName = "TencentOCR",
            ApplicationName = "TencentOCR",
        };
        ProcessRow[] rows = [serviceRoot, tray, home, localModel, ocr];

        ProcessViewRow[] view = ProcessViewLogic.BuildView(rows, null, ProcessSort.Default, ProcessViewMode.Apps);
        ProcessViewRow group = view.First(r => r.IsGroup && r.GroupKey == "QQPCRTP");
        await Assert.That(group.ChildCount).IsEqualTo(5);
        await Assert.That(group.Row.DisplayName).IsEqualTo("腾讯电脑管家");
        await Assert.That(group.Row.Path).IsEqualTo(QqDir + "QQPCTray.exe");
        await Assert.That(group.IconKey).IsEqualTo(tray.Key);

        ProcessViewRow[] members = view.Where(r => r.IsProcess && r.GroupKey == "QQPCRTP").ToArray();
        await Assert.That(members.Select(r => (int)r.Row.Pid).OrderBy(pid => pid).ToArray()).IsEquivalentTo([3000, 3001, 3002, 3003, 3004]);
        await Assert.That(members.First(r => r.Row.Pid == 3000).GroupReason).IsEqualTo(ProcessGroupReason.GroupRoot);
        await Assert.That(members.First(r => r.Row.Pid == 3001).GroupReason).IsEqualTo(ProcessGroupReason.ChildProcess);
        await Assert.That(members.First(r => r.Row.Pid == 3002).GroupReason).IsEqualTo(ProcessGroupReason.ChildProcess);
        await Assert.That(members.First(r => r.Row.Pid == 3002).Row.HasVisibleWindow).IsTrue();
        await Assert.That(view.Any(r => r.IsProcess && r.Row.Pid == 3002 && r.GroupKey == "MiniHomePagePro")).IsFalse();
        await Assert.That(view.First(r => r.IsSection && r.Row.Name == "应用").ChildCount).IsEqualTo(1);
        await Assert.That(view.Any(r => r.IsSection && r.Row.Name == "后台进程")).IsFalse();

        ProcessViewLogic.ProcessGroupMembership? homeMembership = ProcessViewLogic.FindGroupMembership(rows, ProcessGroupingMode.AppIdentityTree, home.Key);
        await Assert.That(homeMembership).IsNotNull();
        await Assert.That(homeMembership!.Value.GroupName).IsEqualTo("QQPCRTP");
        await Assert.That(homeMembership.Value.Reason).IsEqualTo(ProcessGroupReason.ChildProcess);
        await Assert.That(homeMembership.Value.RootPid).IsEqualTo(3000);

        // Searching the friendly application/main-process name shows the whole tree.
        ProcessViewRow[] searched = ProcessViewLogic.BuildView(rows, "腾讯电脑管家", ProcessSort.Default, ProcessViewMode.Apps);
        ProcessViewRow searchedGroup = searched.First(r => r.IsGroup && r.GroupKey == "QQPCRTP");
        await Assert.That(searchedGroup.ChildCount).IsEqualTo(5);
        await Assert.That(searched.Count(r => r.IsProcess && r.GroupKey == "QQPCRTP")).IsEqualTo(5);
    }

    [Test]
    public async Task Grouping_membership_is_independent_of_snapshot_row_order()
    {
        ProcessRow[] rows = ApplicationTreeRows();
        ProcessRow[] reversed = rows.Reverse().ToArray();

        (string Group, ProcessGroupReason Reason, uint RootPid)[] forwardMemberships = rows
            .Select(row => ProcessViewLogic.FindGroupMembership(rows, ProcessGroupingMode.AppIdentityTree, row.Key))
            .Select(m => m is null ? (string.Empty, ProcessGroupReason.None, 0u) : (m.Value.GroupName, m.Value.Reason, m.Value.RootPid))
            .ToArray();
        (string Group, ProcessGroupReason Reason, uint RootPid)[] reverseMemberships = rows
            .Select(row => ProcessViewLogic.FindGroupMembership(reversed, ProcessGroupingMode.AppIdentityTree, row.Key))
            .Select(m => m is null ? (string.Empty, ProcessGroupReason.None, 0u) : (m.Value.GroupName, m.Value.Reason, m.Value.RootPid))
            .ToArray();
        await Assert.That(reverseMemberships).IsEquivalentTo(forwardMemberships);

        ProcessViewRow[] reversedView = ProcessViewLogic.BuildView(reversed, null, ProcessSort.Default, ProcessViewMode.Apps);
        int[] pids = reversedView.Where(r => r.IsProcess && r.Row.Pid != 0).Select(r => (int)r.Row.Pid).OrderBy(pid => pid).ToArray();
        await Assert.That(pids).IsEquivalentTo([100, 101, 102, 103, 200, 201, 300, 400, 401, 500]);
        await Assert.That(reversedView.First(r => r.IsGroup && r.GroupKey == "ZCode").Row.CpuPercent).IsEqualTo(15);
    }

    [Test]
    public async Task Section_headers_aggregate_metrics_and_can_be_collapsed_independently()
    {
        ProcessRow[] rows = ApplicationTreeRows();

        ProcessViewRow[] expanded = ProcessViewLogic.BuildView(rows, null, ProcessSort.Default, ProcessViewMode.Apps);
        ProcessViewRow appSection = expanded.First(r => r.IsSection && r.Row.Name == "应用");
        await Assert.That(appSection.IsExpanded).IsTrue();
        await Assert.That(appSection.Row.CpuPercent).IsEqualTo(29);
        await Assert.That(appSection.Row.MemoryBytes).IsEqualTo(390);
        await Assert.That(appSection.Row.DiskBytesPerSecond).IsEqualTo(0);
        await Assert.That(appSection.Row.Power).IsEqualTo(ProcessPowerLevel.High);

        ProcessViewRow[] collapsed = ProcessViewLogic.BuildView(
            rows,
            null,
            ProcessSort.Default,
            ProcessViewMode.Apps,
            collapsedGroups: new HashSet<string> { "section:apps" });
        ProcessViewRow collapsedApps = collapsed.First(r => r.IsSection && r.Row.Name == "应用");
        await Assert.That(collapsedApps.IsExpanded).IsFalse();
        await Assert.That(collapsedApps.ChildCount).IsEqualTo(3);
        await Assert.That(collapsedApps.Row.CpuPercent).IsEqualTo(29);
        await Assert.That(collapsed.Any(r => r.IsProcess && r.GroupKey == "ZCode")).IsFalse();
        await Assert.That(collapsed.Any(r => r.IsGroup && r.GroupKey == "ZCode")).IsFalse();
        await Assert.That(collapsed.Any(r => r.IsSection && r.Row.Name == "后台进程" && r.IsExpanded)).IsTrue();
        await Assert.That(collapsed.Any(r => r.IsProcess && r.GroupKey == "StartupApp")).IsTrue();

        ProcessViewRow[] searched = ProcessViewLogic.BuildView(
            rows,
            "node",
            ProcessSort.Default,
            ProcessViewMode.Apps,
            collapsedGroups: new HashSet<string> { "section:apps", "ZCode" });
        ProcessViewRow searchedApps = searched.First(r => r.IsSection && r.Row.Name == "应用");
        await Assert.That(searchedApps.IsExpanded).IsTrue().Because("searching expands collapsed sections so hits are visible");
        await Assert.That(searchedApps.ChildCount).IsEqualTo(1);
        await Assert.That(searched.First(r => r.IsGroup && r.GroupKey == "ZCode").IsExpanded).IsTrue();
        await Assert.That(searched.Count(r => r.IsProcess && r.Row.Pid == 101)).IsEqualTo(1);
    }
}
