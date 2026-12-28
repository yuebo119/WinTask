using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TUnit.Assertions.Enums;
using WinTask.Domain;

namespace WinTask.Engine.Tests;

public sealed class ProcessGroupingRulesTests
{
    private static RawProcessSample Raw(
        uint pid,
        string name,
        string? path,
        uint parent = 0,
        bool window = false,
        int session = 1,
        long? creation = null)
    {
        long c = creation ?? 10_000 + pid;
        return new RawProcessSample(
            new ProcessKey(pid, c),
            parent,
            name,
            path,
            0,
            4,
            10,
            8,
            session,
            1024,
            2048,
            4096,
            0,
            0,
            0,
            0,
            0,
            0,
            false,
            false,
            false,
            window);
    }

    private static ProcessMetadata Meta(
        uint pid,
        string? path = null,
        string? family = null,
        string? full = null,
        string? aumid = null,
        bool multi = false,
        string? display = null,
        string? app = null,
        bool? critical = null,
        long? creation = null,
        bool manifestKnown = false)
    {
        long c = creation ?? 10_000 + pid;
        return new ProcessMetadata(
            new ProcessKey(pid, c),
            Path: path,
            DisplayName: display,
            ApplicationName: app,
            PackageFullName: full,
            PackageFamilyName: family,
            ApplicationUserModelId: aumid,
            PackageIsMultiApp: multi,
            IsCritical: critical,
            PackageManifestKnown: manifestKnown);
    }

    private static ProcessColumns Track(
        RawProcessSample[] raw,
        ProcessMetadata[]? metadata = null,
        WorkUnitOwnershipBatch? workUnit = null)
    {
        var map = new Dictionary<ProcessKey, ProcessMetadata>();
        if (metadata is not null)
        {
            foreach (ProcessMetadata item in metadata)
            {
                map[item.Key] = item;
            }
        }

        var batch = new RawProcessBatch(raw, CpuSystemMetrics.Unavailable, MemorySystemMetrics.Unavailable, 1, 1);
        var columns = new ProcessColumns(raw.Length);
        new ProcessMetricsTracker().BuildColumns(batch, null, null, map, 0, columns, workUnit);
        return columns;
    }

    private static ProcessViewRow[] BuildView(
        ProcessColumns columns,
        ProcessGroupingMode groupingMode = ProcessGroupingMode.AppIdentityTree,
        string? search = null,
        ProcessSort? sort = null,
        ProcessPartitionMode partition = ProcessPartitionMode.Sections,
        IReadOnlySet<string>? collapsedGroups = null,
        IReadOnlySet<string>? expandedGroups = null,
        ProcessViewLogic.ProcessGroupingModel? model = null)
    {
        return ProcessViewLogic.BuildView(
            new ProcessRowCollection(columns, columns.Count),
            search,
            sort ?? ProcessSort.Default,
            ProcessViewMode.Apps,
            collapsedGroups,
            null,
            groupingMode,
            partition,
            expandedGroups,
            null,
            model);
    }

    private static HashSet<string> AllGroupKeys(ProcessViewLogic.ProcessGroupingModel model, ProcessColumns columns)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < columns.Count; i++)
        {
            ProcessKey key = columns.Keys[i];
            if (model.TryGetRowGroupKey(key, out string groupKey))
            {
                keys.Add(groupKey);
            }
        }

        return keys;
    }

    private static string SectionOf(ProcessViewRow[] view, uint pid)
    {
        string? section = null;
        foreach (ProcessViewRow row in view)
        {
            if (row.IsSection)
            {
                section = row.Row.Name;
            }
            else if (row.IsProcess && row.Row.Pid == pid)
            {
                return section ?? "unified";
            }
        }

        return string.Empty;
    }

    [Test]
    public async Task Work_unit_owner_identity_overrides_package_groups_alive_hosts_and_falls_back_safely()
    {
        const string ownerPath = @"C:\Apps\LenovoApp.exe";
        const string hostPath = @"C:\Program Files\EdgeWebView\msedgewebview2.exe";
        string ownerKey = Grouping.PathKeyFor(ownerPath, 1);
        const string packageFamily = "Microsoft.Win32WebViewHost_8wekyb3d8bbwe";
        string packageKey = "pkg:" + packageFamily;

        RawProcessSample[] rows =
        [
            Raw(1000, "LenovoApp.exe", ownerPath, window: true),
            Raw(1100, "msedgewebview2.exe", hostPath),
            Raw(1101, "msedgewebview2.exe", hostPath),
            Raw(1102, "msedgewebview2.exe", hostPath),
            Raw(1103, "msedgewebview2.exe", hostPath),
            Raw(1104, "svchost.exe", @"C:\Windows\System32\svchost.exe"),
        ];
        ProcessMetadata[] metadata =
        [
            Meta(1000, ownerPath, display: "Lenovo App", app: "Lenovo App"),
            Meta(1100, hostPath, family: packageFamily, aumid: packageFamily + "!App"),
            Meta(1101, hostPath, family: packageFamily, aumid: packageFamily + "!App"),
            Meta(1102, hostPath, family: packageFamily, aumid: packageFamily + "!App"),
            Meta(1103, hostPath, family: packageFamily, aumid: packageFamily + "!App"),
        ];
        var ownership = new WorkUnitOwnershipBatch(new Dictionary<uint, uint>
        {
            [1100] = 1000,
            [1101] = 1000,
            [1102] = 9999,
            [1103] = 1103,
            [1104] = 1000,
        });

        ProcessColumns columns = Track(rows, metadata, ownership);
        ProcessRowView owner = columns.Row(0);
        await Assert.That(owner.GroupKey).IsEqualTo(ownerKey);
        await Assert.That(owner.IdentitySource).IsEqualTo(ProcessIdentitySource.ExecutablePath);
        await Assert.That(owner.WorkUnitOwnerPid).IsEqualTo(0U);

        foreach (int index in new[] { 1, 2 })
        {
            ProcessRowView host = columns.Row(index);
            await Assert.That(host.GroupKey).IsEqualTo(ownerKey);
            await Assert.That(host.IdentitySource).IsEqualTo(ProcessIdentitySource.WorkUnitOwner);
            await Assert.That(host.WorkUnitOwnerPid).IsEqualTo(1000U);
            await Assert.That(host.PackageGroupKey).IsEqualTo(packageKey);
        }

        foreach (int index in new[] { 3, 4 })
        {
            ProcessRowView fallback = columns.Row(index);
            await Assert.That(fallback.GroupKey).IsEqualTo(packageKey);
            await Assert.That(fallback.IdentitySource).IsEqualTo(ProcessIdentitySource.PackageIdentity);
            await Assert.That(fallback.WorkUnitOwnerPid).IsEqualTo(0U);
        }

        ProcessRowView systemHost = columns.Row(5);
        await Assert.That(systemHost.IdentitySource).IsNotEqualTo(ProcessIdentitySource.WorkUnitOwner);
        await Assert.That(systemHost.GroupKey).IsEqualTo(Grouping.PathKeyFor(@"C:\Windows\System32\svchost.exe", 1));

        ProcessViewLogic.ProcessGroupingModel model = ProcessViewLogic.BuildGroupingModel(new ProcessRowCollection(columns, columns.Count));
        ProcessViewLogic.ProcessGroupMembership? hostMembership = model.FindMembership(columns.Row(1).Key);
        await Assert.That(hostMembership).IsNotNull();
        await Assert.That(hostMembership!.Value.GroupName).IsEqualTo(ownerKey);
        await Assert.That(hostMembership.Value.GroupTitle).IsEqualTo("Lenovo App");
        await Assert.That(hostMembership.Value.Reason).IsEqualTo(ProcessGroupReason.WorkUnitOwner);
        await Assert.That(hostMembership.Value.RootPid).IsEqualTo(1000U);

        ProcessViewLogic.ProcessGroupMembership? ownerMembership = model.FindMembership(columns.Row(0).Key);
        await Assert.That(ownerMembership!.Value.Reason).IsEqualTo(ProcessGroupReason.MainWindow);

        ProcessViewRow[] view = BuildView(columns, expandedGroups: AllGroupKeys(model, columns), model: model);
        ProcessViewRow ownerGroup = view.First(r => r.IsGroup && r.GroupKey == ownerKey);
        await Assert.That(ownerGroup.ChildCount).IsEqualTo(3);
        await Assert.That(view.Where(r => r.IsProcess && r.GroupKey == ownerKey).Select(r => (int)r.Row.Pid))
            .IsEquivalentTo([1000, 1100, 1101]);
        await Assert.That(view.Any(r => r.IsProcess && r.Row.Pid == 1100 && r.GroupReason == ProcessGroupReason.WorkUnitOwner)).IsTrue();

        ProcessViewRow packageGroup = view.First(r => r.IsGroup && r.GroupKey == packageKey);
        await Assert.That(packageGroup.ChildCount).IsEqualTo(2);
        await Assert.That(view.Any(r => r.IsProcess && r.Row.Pid == 1102 && r.GroupReason == ProcessGroupReason.GroupRoot)).IsTrue();
        await Assert.That(view.Any(r => r.IsProcess && r.Row.Pid == 1103 && r.GroupReason == ProcessGroupReason.PackageIdentity)).IsTrue();
        await Assert.That(SectionOf(view, 1104)).IsEqualTo("Windows 进程");
    }

    [Test]
    public async Task Work_unit_owner_chain_resolves_owner_identity_and_cycle_is_ignored()
    {
        const string rootPath = @"C:\Apps\RootOwner.exe";
        string rootKey = Grouping.PathKeyFor(rootPath, 1);
        RawProcessSample[] rows =
        [
            Raw(2300, "RootOwner.exe", rootPath, window: true, creation: 10_000),
            Raw(2200, "MidOwner.exe", @"C:\Apps\MidOwner.exe", creation: 10_100),
            Raw(2210, "host.exe", @"C:\Apps\host.exe", creation: 10_200),
            Raw(2400, "CycleA.exe", @"C:\Apps\CycleA.exe"),
            Raw(2401, "CycleB.exe", @"C:\Apps\CycleB.exe"),
        ];
        var ownership = new WorkUnitOwnershipBatch(new Dictionary<uint, uint>
        {
            [2210] = 2200,
            [2200] = 2300,
            [2400] = 2401,
            [2401] = 2400,
        });

        ProcessColumns columns = Track(rows, null, ownership);
        await Assert.That(columns.Row(0).GroupKey).IsEqualTo(rootKey);
        await Assert.That(columns.Row(1).GroupKey).IsEqualTo(rootKey);
        await Assert.That(columns.Row(1).IdentitySource).IsEqualTo(ProcessIdentitySource.WorkUnitOwner);
        await Assert.That(columns.Row(1).WorkUnitOwnerPid).IsEqualTo(2300U);
        await Assert.That(columns.Row(2).GroupKey).IsEqualTo(rootKey);
        await Assert.That(columns.Row(2).IdentitySource).IsEqualTo(ProcessIdentitySource.WorkUnitOwner);
        await Assert.That(columns.Row(2).WorkUnitOwnerPid).IsEqualTo(2200U);

        ProcessViewLogic.ProcessGroupingModel model = ProcessViewLogic.BuildGroupingModel(new ProcessRowCollection(columns, columns.Count));
        await Assert.That(model.FindMembership(columns.Row(2).Key)!.Value.Reason).IsEqualTo(ProcessGroupReason.WorkUnitOwner);
        await Assert.That(model.FindMembership(columns.Row(1).Key)!.Value.RootPid).IsEqualTo(2300U);

        // A cycle does not merge the two processes or loop forever; each keeps its own path fallback key.
        string cycleAKey = Grouping.PathKeyFor(@"C:\Apps\CycleA.exe", 1);
        string cycleBKey = Grouping.PathKeyFor(@"C:\Apps\CycleB.exe", 1);
        await Assert.That(columns.Row(3).GroupKey).IsEqualTo(cycleAKey);
        await Assert.That(columns.Row(4).GroupKey).IsEqualTo(cycleBKey);
        await Assert.That(columns.Row(3).IdentitySource).IsEqualTo(ProcessIdentitySource.ExecutablePath);
        await Assert.That(columns.Row(4).IdentitySource).IsEqualTo(ProcessIdentitySource.ExecutablePath);
    }

    [Test]
    public async Task Work_unit_uses_owner_package_identity_and_host_groups_with_owner_package()
    {
        const string ownerPath = @"C:\Program Files\WindowsApps\Contoso.Owner_1_x\Owner.exe";
        const string hostPath = @"C:\Program Files\EdgeWebView\msedgewebview2.exe";
        const string ownerFamily = "Contoso.Owner_8wekyb3d8bbwe";
        const string hostFamily = "Microsoft.Win32WebViewHost_8wekyb3d8bbwe";
        RawProcessSample[] rows =
        [
            Raw(2000, "Owner.exe", ownerPath, window: true),
            Raw(2100, "msedgewebview2.exe", hostPath),
        ];
        ProcessMetadata[] metadata =
        [
            Meta(2000, ownerPath, family: ownerFamily, aumid: ownerFamily + "!App", display: "Owner App", app: "Owner App"),
            Meta(2100, hostPath, family: hostFamily, aumid: hostFamily + "!App"),
        ];
        var ownership = new WorkUnitOwnershipBatch(new Dictionary<uint, uint> { [2100] = 2000 });
        ProcessColumns columns = Track(rows, metadata, ownership);
        ProcessRowView host = columns.Row(1);
        await Assert.That(host.PackageGroupKey).IsEqualTo("pkg:" + hostFamily);
        await Assert.That(host.GroupKey).IsEqualTo("pkg:" + ownerFamily);
        await Assert.That(host.IdentitySource).IsEqualTo(ProcessIdentitySource.WorkUnitOwner);
        await Assert.That(host.WorkUnitOwnerPid).IsEqualTo(2000U);

        ProcessViewLogic.ProcessGroupingModel model = ProcessViewLogic.BuildGroupingModel(new ProcessRowCollection(columns, columns.Count));
        ProcessViewLogic.ProcessGroupMembership membership = model.FindMembership(host.Key)!.Value;
        await Assert.That(membership.GroupName).IsEqualTo("pkg:" + ownerFamily);
        await Assert.That(membership.GroupTitle).IsEqualTo("Owner App");
        await Assert.That(membership.Reason).IsEqualTo(ProcessGroupReason.WorkUnitOwner);
    }

    [Test]
    public async Task Package_single_multi_and_explicit_aumid_identity_keys_and_reasons()
    {
        var key = new ProcessKey(100, 10_100);
        ProcessMetadata single = new(
            key,
            @"C:\Program Files\WindowsApps\Contoso.Single_1_x\App.exe",
            PackageFamilyName: "Contoso.Single_8wekyb3d8bbwe",
            ApplicationUserModelId: "Contoso.Single_8wekyb3d8bbwe!App",
            PackageIsMultiApp: false);
        ProcessMetadata multi = single with
        {
            PackageFamilyName = "Contoso.Multi_8wekyb3d8bbwe",
            ApplicationUserModelId = "Contoso.Multi_8wekyb3d8bbwe!Main",
            PackageIsMultiApp = true,
        };
        ProcessMetadata explicitAumid = new(new ProcessKey(300, 10_300), @"C:\Apps\Custom.exe", ApplicationUserModelId: "Contoso.Explicit!Tool");
        ProcessMetadata fullOnly = new(key, @"C:\Program Files\WindowsApps\Contoso.Full_1_x\App.exe", PackageFullName: "Contoso.Full_1.0.0.0_x64__8wekyb3d8bbwe");
        await Assert.That(Grouping.PackageKeyFor(single)).IsEqualTo("pkg:Contoso.Single_8wekyb3d8bbwe");
        await Assert.That(Grouping.PackageKeyFor(multi)).IsEqualTo("aumid:Contoso.Multi_8wekyb3d8bbwe!Main");
        await Assert.That(Grouping.PackageKeyFor(explicitAumid)).IsEqualTo("aumid:Contoso.Explicit!Tool");
        await Assert.That(Grouping.PackageKeyFor(fullOnly)).IsEqualTo("pkg:Contoso.Full_8wekyb3d8bbwe");

        RawProcessSample[] rows =
        [
            Raw(100, "App.exe", @"C:\Program Files\WindowsApps\Contoso.Single_1_x\App.exe", window: true),
            Raw(101, "Helper.exe", @"C:\Program Files\WindowsApps\Contoso.Single_1_x\Helper.exe"),
            Raw(200, "Multi.exe", @"C:\Program Files\WindowsApps\Contoso.Multi_1_x\Main.exe", window: true),
            Raw(300, "Custom.exe", @"C:\Apps\Custom.exe", window: true),
            Raw(301, "Custom.exe", @"C:\Apps\Custom.exe"),
        ];
        ProcessMetadata[] metadata =
        [
            single,
            single with { Key = new ProcessKey(101, 10_101) },
            multi with { Key = new ProcessKey(200, 10_200) },
            explicitAumid,
            explicitAumid with { Key = new ProcessKey(301, 10_301) },
        ];
        ProcessColumns columns = Track(rows, metadata);
        await Assert.That(columns.Row(0).GroupKey).IsEqualTo("pkg:Contoso.Single_8wekyb3d8bbwe");
        await Assert.That(columns.Row(0).IdentitySource).IsEqualTo(ProcessIdentitySource.PackageIdentity);
        await Assert.That(columns.Row(2).GroupKey).IsEqualTo("aumid:Contoso.Multi_8wekyb3d8bbwe!Main");
        await Assert.That(columns.Row(2).IdentitySource).IsEqualTo(ProcessIdentitySource.AppUserModelId);
        await Assert.That(columns.Row(3).GroupKey).IsEqualTo("aumid:Contoso.Explicit!Tool");
        await Assert.That(columns.Row(3).IdentitySource).IsEqualTo(ProcessIdentitySource.AppUserModelId);
        await Assert.That(columns.Row(4).GroupKey).IsEqualTo("aumid:Contoso.Explicit!Tool");

        ProcessViewLogic.ProcessGroupingModel model = ProcessViewLogic.BuildGroupingModel(new ProcessRowCollection(columns, columns.Count));
        await Assert.That(model.FindMembership(columns.Row(1).Key)!.Value.Reason).IsEqualTo(ProcessGroupReason.PackageIdentity);
        await Assert.That(model.FindMembership(columns.Row(4).Key)!.Value.Reason).IsEqualTo(ProcessGroupReason.AppUserModelId);
        ProcessViewRow[] view = BuildView(columns, expandedGroups: AllGroupKeys(model, columns), model: model);
        await Assert.That(view.Any(r => r.IsGroup && r.GroupKey == "pkg:Contoso.Single_8wekyb3d8bbwe" && r.ChildCount == 2)).IsTrue();
        await Assert.That(view.Any(r => r.IsProcess && r.Row.Pid == 300 && r.GroupReason == ProcessGroupReason.MainWindow)).IsTrue();
    }

    [Test]
    public async Task Strong_identity_child_is_not_swallowed_and_ordinary_descendants_follow_tree_root()
    {
        RawProcessSample[] rows =
        [
            Raw(100, "ZCode.exe", @"C:\Apps\ZCode.exe", window: true),
            Raw(101, "node.exe", @"C:\Apps\tool\node.exe", parent: 100),
            Raw(102, "Other.exe", @"C:\Apps\Other.exe", parent: 100),
            Raw(103, "OtherHelper.exe", @"C:\Apps\OtherHelper.exe", parent: 102),
            Raw(104, "worker.exe", @"C:\Apps\tool\worker.exe", parent: 101),
            Raw(105, "svchost.exe", @"C:\Windows\System32\svchost.exe", parent: 100),
            Raw(200, "explorer.exe", @"C:\Windows\explorer.exe", window: true),
            Raw(201, "startup.exe", @"C:\Apps\startup.exe", parent: 200),
        ];
        ProcessMetadata[] metadata =
        [
            Meta(102, @"C:\Apps\Other.exe", family: "Contoso.Other_8wekyb3d8bbwe"),
            Meta(103, @"C:\Apps\OtherHelper.exe", family: "Contoso.Other_8wekyb3d8bbwe"),
        ];
        ProcessColumns columns = Track(rows, metadata);
        ProcessViewLogic.ProcessGroupingModel model = ProcessViewLogic.BuildGroupingModel(new ProcessRowCollection(columns, columns.Count));
        ProcessViewRow[] view = BuildView(columns, expandedGroups: AllGroupKeys(model, columns), model: model);

        string zcodeKey = Grouping.PathKeyFor(@"C:\Apps\ZCode.exe", 1);
        ProcessViewRow zcode = view.First(r => r.IsGroup && r.GroupKey == zcodeKey);
        await Assert.That(zcode.ChildCount).IsEqualTo(3);
        await Assert.That(view.Where(r => r.IsProcess && r.GroupKey == zcodeKey).Select(r => (int)r.Row.Pid))
            .IsEquivalentTo([100, 101, 104]);
        await Assert.That(view.Count(r => r.IsProcess && r.Row.Pid == 102 && r.GroupKey == "pkg:Contoso.Other_8wekyb3d8bbwe" && r.GroupReason == ProcessGroupReason.GroupRoot)).IsEqualTo(1);
        await Assert.That(view.Count(r => r.IsProcess && r.Row.Pid == 103 && r.GroupKey == "pkg:Contoso.Other_8wekyb3d8bbwe" && r.GroupReason == ProcessGroupReason.PackageIdentity)).IsEqualTo(1);
        await Assert.That(view.Count(r => r.IsProcess && r.Row.Pid == 102 && r.GroupKey == zcodeKey)).IsEqualTo(0);

        // System hosts stay single Windows rows; Explorer boundary launches are not swallowed.
        await Assert.That(SectionOf(view, 105)).IsEqualTo("Windows 进程");
        ProcessViewRow startup = view.Single(r => r.IsProcess && r.Row.Pid == 201);
        await Assert.That(startup.GroupKey).IsEqualTo(Grouping.PathKeyFor(@"C:\Apps\startup.exe", 1));
        await Assert.That(startup.GroupKey).IsNotEqualTo(Grouping.PathKeyFor(@"C:\Windows\explorer.exe", 1));

        int[] pids = view.Where(r => r.IsProcess).Select(r => (int)r.Row.Pid).OrderBy(pid => pid).ToArray();
        await Assert.That(pids).IsEquivalentTo([100, 101, 102, 103, 104, 105, 200, 201]);
    }

    [Test]
    public async Task Package_root_absorbs_inside_package_children_but_not_outside_children()
    {
        const string packageRoot = @"C:\Program Files\WindowsApps\Contoso.App_1_x";
        const string family = "Contoso.App_8wekyb3d8bbwe";
        RawProcessSample[] rows =
        [
            Raw(300, "App.exe", packageRoot + @"\App.exe", window: true),
            Raw(301, "Helper.exe", packageRoot + @"\Helper.exe", parent: 300),
            Raw(302, "Outside.exe", @"C:\Apps\Outside.exe", parent: 300),
        ];
        ProcessColumns columns = Track(rows, [Meta(300, packageRoot + @"\App.exe", family: family)]);
        ProcessViewLogic.ProcessGroupingModel model = ProcessViewLogic.BuildGroupingModel(new ProcessRowCollection(columns, columns.Count));
        ProcessViewRow[] view = BuildView(columns, expandedGroups: AllGroupKeys(model, columns), model: model);
        ProcessViewRow group = view.First(r => r.IsGroup && r.GroupKey == "pkg:" + family);
        await Assert.That(group.ChildCount).IsEqualTo(2);
        await Assert.That(view.Any(r => r.IsProcess && r.Row.Pid == 301 && r.GroupKey == "pkg:" + family && r.GroupReason == ProcessGroupReason.ChildProcess)).IsTrue();
        await Assert.That(view.Single(r => r.IsProcess && r.Row.Pid == 302).GroupKey)
            .IsEqualTo(Grouping.PathKeyFor(@"C:\Apps\Outside.exe", 1));
    }

    [Test]
    public async Task Path_normalization_and_session_split_same_executable_and_background_trees_never_merge_globally()
    {
        RawProcessSample[] rows =
        [
            Raw(100, "Same.exe", @"C:\Apps\Same.exe", window: true, session: 1),
            Raw(101, "Same.exe", "C:/Apps/./Same.exe", window: true, session: 1),
            Raw(200, "Same.exe", @"C:\Apps\Same.exe", window: true, session: 2),
            Raw(300, "Same.exe", @"C:\Other\Same.exe", window: true, session: 1),
            Raw(400, "bg.exe", @"C:\Apps\bg.exe", session: 1),
            Raw(401, "bg.exe", @"C:\Apps\bg.exe", parent: 400, session: 1),
            Raw(500, "bg.exe", @"C:\Apps\bg.exe", session: 1),
            Raw(501, "bg.exe", @"C:\Apps\bg.exe", parent: 500, session: 1),
            Raw(600, "NoPath.exe", null, window: true, session: 1),
            Raw(601, "NoPath.exe", null, window: true, session: 1),
        ];
        ProcessColumns columns = Track(rows);
        await Assert.That(columns.Row(0).GroupKey).IsEqualTo(Grouping.PathKeyFor(@"C:\Apps\Same.exe", 1));
        await Assert.That(columns.Row(1).GroupKey).IsEqualTo(columns.Row(0).GroupKey);
        await Assert.That(columns.Row(2).GroupKey).IsNotEqualTo(columns.Row(0).GroupKey);
        await Assert.That(columns.Row(3).GroupKey).IsNotEqualTo(columns.Row(0).GroupKey);

        ProcessViewLogic.ProcessGroupingModel model = ProcessViewLogic.BuildGroupingModel(new ProcessRowCollection(columns, columns.Count));
        ProcessViewRow[] view = BuildView(columns, expandedGroups: AllGroupKeys(model, columns), model: model);

        ProcessViewRow sameGroup = view.First(r => r.IsGroup && r.GroupKey == Grouping.PathKeyFor(@"C:\Apps\Same.exe", 1));
        await Assert.That(sameGroup.ChildCount).IsEqualTo(2);
        await Assert.That(model.FindMembership(columns.Row(2).Key)!.Value.RootPid).IsEqualTo(200U);
        await Assert.That(model.FindMembership(columns.Row(3).Key)!.Value.RootPid).IsEqualTo(300U);

        // Two independent windowless background trees with the same exe/path keep separate group keys.
        ProcessViewLogic.ProcessGroupMembership bg1 = model.FindMembership(columns.Row(5).Key)!.Value;
        ProcessViewLogic.ProcessGroupMembership bg2 = model.FindMembership(columns.Row(7).Key)!.Value;
        await Assert.That(bg1.GroupName).IsNotEqualTo(bg2.GroupName);
        await Assert.That(view.First(r => r.IsGroup && r.GroupKey == bg1.GroupName).ChildCount).IsEqualTo(2);
        await Assert.That(view.First(r => r.IsGroup && r.GroupKey == bg2.GroupName).ChildCount).IsEqualTo(2);

        // Missing path never merges separate processes just because their names match.
        ProcessViewRow noPathA = view.Single(r => r.IsProcess && r.Row.Pid == 600);
        ProcessViewRow noPathB = view.Single(r => r.IsProcess && r.Row.Pid == 601);
        await Assert.That(noPathA.GroupKey).IsNotEqualTo(noPathB.GroupKey);
        await Assert.That(Grouping.IsInternalKey(noPathA.GroupKey)).IsTrue();
        await Assert.That(Grouping.IsInternalKey(noPathB.GroupKey)).IsTrue();
    }

    [Test]
    public async Task Partition_rules_classify_apps_windows_and_background_with_critical_package_and_third_party_rules()
    {
        RawProcessSample[] rows =
        [
            Raw(100, "App.exe", @"C:\Apps\App.exe", window: true),
            Raw(101, "core.exe", @"C:\Windows\System32\core.exe"),
            Raw(102, "svchost.exe", @"C:\Windows\System32\svchost.exe"),
            Raw(103, "thirdcrit.exe", @"C:\Apps\thirdcrit.exe"),
            Raw(104, "PkgApp.exe", @"C:\Program Files\WindowsApps\Pkg\PkgApp.exe"),
            Raw(105, "svchost.exe", @"C:\Windows\System32\svchost.exe"),
            Raw(106, "winSxS.exe", @"C:\Windows\WinSxS\winSxS.exe"),
            Raw(107, "svchost.exe", @"C:\Apps\svchost.exe"),
            Raw(108, "explorer.exe", @"C:\Windows\explorer.exe"),
            Raw(109, "packaged.exe", @"C:\Windows\System32\packaged.exe"),
            Raw(110, "StoreApp.exe", @"C:\Program Files\WindowsApps\Store\StoreApp.exe", window: true),
            Raw(111, "CritSvc.exe", null),
        ];
        ProcessMetadata[] metadata =
        [
            Meta(101, @"C:\Windows\System32\core.exe", critical: true),
            Meta(103, @"C:\Apps\thirdcrit.exe", critical: true),
            Meta(104, @"C:\Program Files\WindowsApps\Pkg\PkgApp.exe", family: "Contoso.Pkg_8wekyb3d8bbwe"),
            Meta(105, @"C:\Windows\System32\svchost.exe", family: "Contoso.FakeHost_8wekyb3d8bbwe"),
            Meta(109, @"C:\Windows\System32\packaged.exe", family: "Contoso.Pack_8wekyb3d8bbwe"),
            Meta(110, @"C:\Program Files\WindowsApps\Store\StoreApp.exe", family: "Contoso.Store_8wekyb3d8bbwe"),
            Meta(111, null, critical: true),
        ];
        ProcessColumns columns = Track(rows, metadata);
        ProcessViewLogic.ProcessGroupingModel model = ProcessViewLogic.BuildGroupingModel(new ProcessRowCollection(columns, columns.Count));
        ProcessViewRow[] view = BuildView(columns, expandedGroups: AllGroupKeys(model, columns), model: model);

        await Assert.That(SectionOf(view, 100)).IsEqualTo("应用");
        await Assert.That(SectionOf(view, 101)).IsEqualTo("Windows 进程");
        await Assert.That(SectionOf(view, 102)).IsEqualTo("Windows 进程");
        await Assert.That(SectionOf(view, 103)).IsEqualTo("后台进程");
        await Assert.That(SectionOf(view, 104)).IsEqualTo("后台进程");
        await Assert.That(SectionOf(view, 105)).IsEqualTo("Windows 进程");
        await Assert.That(SectionOf(view, 106)).IsEqualTo("Windows 进程");
        await Assert.That(SectionOf(view, 107)).IsEqualTo("后台进程");
        await Assert.That(SectionOf(view, 108)).IsEqualTo("后台进程");
        await Assert.That(SectionOf(view, 109)).IsEqualTo("后台进程");
        await Assert.That(SectionOf(view, 110)).IsEqualTo("应用");
        await Assert.That(SectionOf(view, 111)).IsEqualTo("Windows 进程");

        await Assert.That(ProcessViewLogic.IsWindowsProcess(columns.Row(8))).IsFalse();
        await Assert.That(ProcessViewLogic.IsWindowsProcess(columns.Row(9))).IsFalse();
        await Assert.That(ProcessViewLogic.IsWindowsProcess(columns.Row(10))).IsFalse();
    }

    [Test]
    public async Task Grouping_is_invariant_across_order_search_sort_fold_partition_and_display_never_exposes_internal_keys()
    {
        const string family = "Contoso.Inv_8wekyb3d8bbwe";
        RawProcessSample[] rows =
        [
            Raw(100, "App.exe", @"C:\Program Files\WindowsApps\Inv\App.exe", window: true),
            Raw(101, "AppHelper.exe", @"C:\Program Files\WindowsApps\Inv\AppHelper.exe", parent: 100),
            Raw(200, "Tool.exe", @"C:\Apps\Tool.exe", window: true),
            Raw(201, "tool-child.exe", @"C:\Apps\tool\child.exe", parent: 200),
            Raw(300, "bg.exe", @"C:\Apps\bg.exe"),
            Raw(301, "bg.exe", @"C:\Apps\bg.exe", parent: 300),
            Raw(400, "svchost.exe", @"C:\Windows\System32\svchost.exe"),
        ];
        ProcessMetadata[] metadata =
        [
            Meta(100, @"C:\Program Files\WindowsApps\Inv\App.exe", family: family, display: "邀请应用", app: "邀请应用"),
            Meta(101, @"C:\Program Files\WindowsApps\Inv\AppHelper.exe", family: family),
            Meta(200, @"C:\Apps\Tool.exe", display: "工具", app: "工具"),
            Meta(301, @"C:\Apps\bg.exe", display: "后台工具", app: "后台工具"),
        ];
        ProcessColumns columns = Track(rows, metadata);
        var collection = new ProcessRowCollection(columns, columns.Count);
        ProcessViewLogic.ProcessGroupingModel model = ProcessViewLogic.BuildGroupingModel(collection);

        var baseline = new Dictionary<uint, (string Group, ProcessGroupReason Reason)>();
        for (int i = 0; i < columns.Count; i++)
        {
            ProcessRowView row = columns.Row(i);
            ProcessViewLogic.ProcessGroupMembership? membership = model.FindMembership(row.Key);
            string rowGroupKey = model.TryGetRowGroupKey(row.Key, out string resolvedKey) ? resolvedKey : row.Name;
            baseline[row.Pid] = membership is { } found
                ? (found.GroupName, found.Reason)
                : (rowGroupKey, ProcessGroupReason.None);
        }

        // Reversed input order yields identical membership, root and reason per ProcessKey.
        ProcessRowView[] reversedRows = Enumerable.Range(0, columns.Count).Reverse().Select(i => columns.Row(i)).ToArray();
        ProcessViewLogic.ProcessGroupingModel reversedModel = ProcessViewLogic.BuildGroupingModel(reversedRows);
        for (int i = 0; i < columns.Count; i++)
        {
            ProcessKey key = columns.Keys[i];
            ProcessRowView reversedRow = reversedRows.First(r => r.Key.Equals(key));
            ProcessViewLogic.ProcessGroupMembership? reversedFound = reversedModel.FindMembership(key);
            string reversedKey = reversedModel.TryGetRowGroupKey(key, out string resolvedReversedKey)
                ? resolvedReversedKey
                : reversedRow.Name;
            string reversedGroup = reversedFound is { } found ? found.GroupName : reversedKey;
            ProcessGroupReason reversedReason = reversedFound is { } foundReason ? foundReason.Reason : ProcessGroupReason.None;
            await Assert.That(reversedGroup).IsEqualTo(baseline[columns.Keys[i].Pid].Group);
            await Assert.That(reversedReason).IsEqualTo(baseline[columns.Keys[i].Pid].Reason);
        }

        // One model is reused by every projection; each process appears exactly once and retains its key.
        HashSet<string> expanded = AllGroupKeys(model, columns);
        ProcessViewRow[] normal = BuildView(columns, expandedGroups: expanded, model: model);
        ProcessViewRow[] searched = BuildView(columns, search: "Tool", expandedGroups: expanded, model: model);
        ProcessViewRow[] sorted = BuildView(columns, sort: new ProcessSort(ProcessColumnKey.Memory, Descending: false), expandedGroups: expanded, model: model);
        ProcessViewRow[] unified = BuildView(columns, partition: ProcessPartitionMode.Unified, expandedGroups: expanded, model: model);
        ProcessViewRow[] collapsed = BuildView(columns, collapsedGroups: new HashSet<string>(expanded, StringComparer.OrdinalIgnoreCase), model: model);

        int[] normalPids = normal.Where(r => r.IsProcess).Select(r => (int)r.Row.Pid).OrderBy(pid => pid).ToArray();
        await Assert.That(normalPids).IsEquivalentTo([100, 101, 200, 201, 300, 301, 400]);
        await Assert.That(sorted.Count(r => r.IsProcess)).IsEqualTo(7);
        await Assert.That(unified.Any(r => r.IsSection)).IsFalse();
        await Assert.That(unified.Count(r => r.IsProcess)).IsEqualTo(7);
        await Assert.That(collapsed.Where(r => r.IsProcess).Select(r => (int)r.Row.Pid).OrderBy(pid => pid).ToArray()).IsEquivalentTo([400]);
        await Assert.That(searched.Where(r => r.IsProcess).Select(r => (int)r.Row.Pid).OrderBy(pid => pid).ToArray()).IsEquivalentTo([200, 201]);

        foreach (ProcessViewRow row in normal)
        {
            if (row.IsSection)
            {
                continue;
            }

            ProcessRowView display = row.Row;
            foreach (string? text in new[] { display.Name, display.DisplayName, display.ApplicationName, display.GroupName })
            {
                if (string.IsNullOrEmpty(text))
                {
                    continue;
                }

                await Assert.That(Grouping.IsInternalKey(text)).IsFalse().Because("internal keys never enter displayed fields");
            }

            if (row.IsProcess)
            {
                await Assert.That(row.GroupKey).IsEqualTo(baseline[row.Row.Pid].Group);
            }
        }
    }

    [Test]
    public async Task Unknown_manifest_multi_app_package_is_inferred_by_distinct_aumids_but_known_manifest_stays_package()
    {
        const string family = "Contoso.Suite_8wekyb3d8bbwe";
        const string full = "Contoso.Suite_1.0.0.0_x64__8wekyb3d8bbwe";
        const string root = @"C:\Program Files\WindowsApps\Contoso.Suite_1.0_x";
        RawProcessSample[] rows =
        [
            Raw(100, "App.exe", root + @"\App.exe", window: true),
            Raw(101, "Tool.exe", root + @"\Tool.exe"),
            Raw(200, "App.exe", root + @"\App.exe", window: true),
            Raw(201, "Tool.exe", root + @"\Tool.exe"),
        ];
        ProcessMetadata[] metadata =
        [
            Meta(100, root + @"\App.exe", family: family, full: full, aumid: family + "!App"),
            Meta(101, root + @"\Tool.exe", family: family, full: full, aumid: family + "!Tool"),
            Meta(200, root + @"\App.exe", family: family, full: full, aumid: family + "!App", manifestKnown: true),
            Meta(201, root + @"\Tool.exe", family: family, full: full, aumid: family + "!Tool", manifestKnown: true),
        ];

        ProcessColumns columns = Track(rows, metadata);

        // Manifest unavailable: two distinct AUMIDs in the snapshot prove the package is multi-app.
        await Assert.That(columns.Row(0).GroupKey).IsEqualTo("aumid:" + family + "!App");
        await Assert.That(columns.Row(0).IdentitySource).IsEqualTo(ProcessIdentitySource.AppUserModelId);
        await Assert.That(columns.Row(1).GroupKey).IsEqualTo("aumid:" + family + "!Tool");
        await Assert.That(columns.Row(1).IdentitySource).IsEqualTo(ProcessIdentitySource.AppUserModelId);

        // A parsed manifest with one visible app is authoritative and keeps the package key.
        await Assert.That(columns.Row(2).GroupKey).IsEqualTo("pkg:" + family);
        await Assert.That(columns.Row(2).IdentitySource).IsEqualTo(ProcessIdentitySource.PackageIdentity);
        await Assert.That(columns.Row(3).GroupKey).IsEqualTo("pkg:" + family);
        await Assert.That(columns.Row(3).IdentitySource).IsEqualTo(ProcessIdentitySource.PackageIdentity);
    }

    [Test]
    public async Task Third_party_same_name_host_is_not_a_system_boundary_while_windows_host_remains_one()
    {
        const string fakeHostPath = @"C:\Apps\svchost.exe";
        const string windowsHostPath = @"C:\Windows\System32\svchost.exe";
        RawProcessSample[] rows =
        [
            Raw(100, "svchost.exe", fakeHostPath, window: true),
            Raw(101, "helper.exe", @"C:\Apps\helper.exe", parent: 100),
            Raw(200, "svchost.exe", windowsHostPath),
            Raw(201, "child.exe", @"C:\Apps\child.exe", parent: 200),
            Raw(300, "Owner.exe", @"C:\Apps\Owner.exe", window: true),
            Raw(301, "svchost.exe", fakeHostPath),
            Raw(400, "taskhostw.exe", @"C:\Windows\System32\taskhostw.exe", window: true),
        ];
        var ownership = new WorkUnitOwnershipBatch(new Dictionary<uint, uint> { [301] = 300 });
        ProcessColumns columns = Track(rows, null, ownership);
        ProcessViewLogic.ProcessGroupingModel model = ProcessViewLogic.BuildGroupingModel(new ProcessRowCollection(columns, columns.Count));
        ProcessViewRow[] view = BuildView(columns, expandedGroups: AllGroupKeys(model, columns), model: model);

        string fakeKey = Grouping.PathKeyFor(fakeHostPath, 1);
        await Assert.That(columns.Row(0).GroupKey).IsEqualTo(fakeKey);
        await Assert.That(model.FindMembership(columns.Row(1).Key)!.Value.GroupName).IsEqualTo(fakeKey);
        await Assert.That(SectionOf(view, 100)).IsEqualTo("应用");
        await Assert.That(view.Any(r => r.IsProcess && r.Row.Pid == 101 && r.GroupKey == fakeKey && r.GroupReason == ProcessGroupReason.ChildProcess)).IsTrue();

        // A Windows-directory host stays a boundary and never swallows children or accepts ownership.
        string windowsKey = Grouping.PathKeyFor(windowsHostPath, 1);
        await Assert.That(columns.Row(2).GroupKey).IsEqualTo(windowsKey);
        await Assert.That(columns.Row(3).GroupKey).IsEqualTo(Grouping.PathKeyFor(@"C:\Apps\child.exe", 1));
        await Assert.That(SectionOf(view, 200)).IsEqualTo("Windows 进程");

        // A third-party binary using a host name may own Work Unit processes like any normal app.
        await Assert.That(columns.Row(5).GroupKey).IsEqualTo(Grouping.PathKeyFor(@"C:\Apps\Owner.exe", 1));
        await Assert.That(columns.Row(5).IdentitySource).IsEqualTo(ProcessIdentitySource.WorkUnitOwner);
        await Assert.That(columns.Row(5).WorkUnitOwnerPid).IsEqualTo(300U);

        // A system-host single that owns a visible window is classified as an app, not background.
        await Assert.That(SectionOf(view, 400)).IsEqualTo("应用");
    }

    [Test]
    public async Task Shared_package_identity_root_prefers_visible_window_then_user_session()
    {
        const string sessionFamily = "Contoso.Session_8wekyb3d8bbwe";
        const string visibleFamily = "Contoso.Visible_8wekyb3d8bbwe";
        string path = @"C:\Program Files\WindowsApps\Shared\App.exe";
        RawProcessSample[] rows =
        [
            Raw(100, "App.exe", path, session: 0),
            Raw(200, "App.exe", path, session: 1),
            Raw(300, "Visible.exe", path, window: true, session: 0),
            Raw(400, "Visible.exe", path, session: 1),
        ];
        ProcessMetadata[] metadata =
        [
            Meta(100, path, family: sessionFamily, aumid: sessionFamily + "!App"),
            Meta(200, path, family: sessionFamily, aumid: sessionFamily + "!App"),
            Meta(300, path, family: visibleFamily, aumid: visibleFamily + "!App"),
            Meta(400, path, family: visibleFamily, aumid: visibleFamily + "!App"),
        ];

        ProcessColumns columns = Track(rows, metadata);
        ProcessViewLogic.ProcessGroupingModel model = ProcessViewLogic.BuildGroupingModel(new ProcessRowCollection(columns, columns.Count));

        // No visible window: the interactive user session wins over Session 0 regardless of PID/time.
        await Assert.That(model.FindMembership(columns.Row(0).Key)!.Value.RootPid).IsEqualTo(200U);
        await Assert.That(model.FindMembership(columns.Row(1).Key)!.Value.RootPid).IsEqualTo(200U);

        // A visible window in Session 0 still outranks the user-session preference.
        await Assert.That(model.FindMembership(columns.Row(2).Key)!.Value.RootPid).IsEqualTo(300U);
        await Assert.That(model.FindMembership(columns.Row(3).Key)!.Value.RootPid).IsEqualTo(300U);
    }

    [Test]
    public async Task Grouping_model_rebases_metric_snapshots_and_rejects_identity_changes()
    {
        const string app = @"C:\Apps\Demo\Demo.exe";
        RawProcessSample[] rows =
        [
            Raw(100, "Demo.exe", app, window: true),
            Raw(101, "Demo.exe", app, parent: 100),
        ];
        ProcessColumns first = Track(rows);
        var collection = new ProcessRowCollection(first, first.Count);
        ProcessViewLogic.ProcessGroupingModel model = ProcessViewLogic.BuildGroupingModel(collection);

        var second = new ProcessColumns(first.Count);
        second.CopyFrom(first, first.Count);
        second.CpuPercents[0] = 12.5;
        second.CpuPercents[1] = 37.5;
        second.MemoryBytes[0] = 40L * 1024 * 1024;
        second.MemoryBytes[1] = 60L * 1024 * 1024;

        await Assert.That(model.TryRebase(new ProcessRowCollection(second, second.Count))).IsTrue();
        await Assert.That(model.Rows[0].CpuPercent).IsEqualTo(12.5);
        ProcessViewRow[] view = BuildView(second, model: model);
        ProcessViewRow group = view.First(row => row.IsGroup);
        await Assert.That(group.ChildCount).IsEqualTo(2);
        await Assert.That(group.Row.CpuPercent).IsEqualTo(50d);
        await Assert.That(group.Row.MemoryBytes).IsEqualTo(100d * 1024 * 1024);

        var identityChanged = new ProcessColumns(first.Count);
        identityChanged.CopyFrom(second, second.Count);
        identityChanged.DisplayNames[0] = "Renamed";
        await Assert.That(model.TryRebase(new ProcessRowCollection(identityChanged, identityChanged.Count))).IsFalse();

        var pathChanged = new ProcessColumns(first.Count);
        pathChanged.CopyFrom(second, second.Count);
        pathChanged.Paths[1] = @"C:\Other\Demo.exe";
        await Assert.That(model.TryRebase(new ProcessRowCollection(pathChanged, pathChanged.Count))).IsFalse();

        var countChanged = new ProcessColumns(1);
        countChanged.CopyFrom(second, 1);
        await Assert.That(model.TryRebase(new ProcessRowCollection(countChanged, 1))).IsFalse();
    }

    [Test]
    public async Task External_grouping_model_from_another_snapshot_is_not_projected_over_new_rows()
    {
        const string app = @"C:\Apps\Fresh\Fresh.exe";
        RawProcessSample[] rows =
        [
            Raw(100, "Fresh.exe", app, window: true),
            Raw(101, "Fresh.exe", app, parent: 100),
        ];
        ProcessColumns staleColumns = Track(rows);
        staleColumns.CpuPercents[0] = 1d;
        staleColumns.CpuPercents[1] = 2d;
        ProcessViewLogic.ProcessGroupingModel staleModel = ProcessViewLogic.BuildGroupingModel(
            new ProcessRowCollection(staleColumns, staleColumns.Count));

        var freshColumns = new ProcessColumns(staleColumns.Count);
        freshColumns.CopyFrom(staleColumns, staleColumns.Count);
        freshColumns.CpuPercents[0] = 70d;
        freshColumns.CpuPercents[1] = 30d;

        ProcessViewRow[] view = BuildView(
            freshColumns,
            expandedGroups: AllGroupKeys(staleModel, staleColumns),
            model: staleModel);
        ProcessViewRow group = view.First(row => row.IsGroup);
        await Assert.That(group.Row.CpuPercent).IsEqualTo(100d);
        double[] memberCpu = view
            .Where(row => row.IsProcess && row.GroupKey == group.GroupKey)
            .Select(row => row.Row.CpuPercent ?? -1d)
            .OrderBy(value => value)
            .ToArray();
        await Assert.That(memberCpu).IsEquivalentTo([30d, 70d], CollectionOrdering.Matching);
        await Assert.That(memberCpu.Sum()).IsEqualTo(100d)
            .Because("a stale model must be rebuilt for the fresh row snapshot instead of showing old metrics");
    }

    [Test]
    public async Task Independent_background_single_rows_keep_unique_internal_keys_without_membership_collision()
    {
        RawProcessSample[] rows =
        [
            Raw(600, "bg.exe", @"C:\Apps\bg.exe"),
            Raw(601, "bg.exe", @"C:\Apps\bg.exe"),
            Raw(700, "NoPath.exe", null),
            Raw(701, "NoPath.exe", null),
        ];
        ProcessColumns columns = Track(rows);
        ProcessViewLogic.ProcessGroupingModel model = ProcessViewLogic.BuildGroupingModel(
            new ProcessRowCollection(columns, columns.Count));
        ProcessViewRow[] view = BuildView(columns, model: model);

        ProcessViewRow[] processes = view.Where(row => row.IsProcess).ToArray();
        await Assert.That(processes.Length).IsEqualTo(4);
        string[] keys = processes.Select(row => row.GroupKey).ToArray();
        await Assert.That(keys.Distinct(StringComparer.OrdinalIgnoreCase).Count()).IsEqualTo(4)
            .Because("independent background singles sharing a path or missing a path must not share a selection key");
        await Assert.That(keys.All(Grouping.IsInternalKey)).IsTrue();
        for (int i = 0; i < columns.Count; i++)
        {
            ProcessKey key = columns.Keys[i];
            await Assert.That(model.FindMembership(key)).IsNull();
            await Assert.That(model.GetMembers(keys[i])).IsEmpty();
            await Assert.That(model.TryGetRowGroupKey(key, out string rowKey)).IsTrue();
            await Assert.That(Grouping.IsInternalKey(rowKey)).IsTrue();
        }
    }

    [Test]
    public async Task Visible_roots_sharing_identity_prefer_earlier_creation_over_smaller_pid_and_remain_deterministic()
    {
        const string app = @"C:\Apps\Same\Same.exe";
        RawProcessSample[] rows =
        [
            Raw(900, "Same.exe", app, window: true, creation: 30_000),
            Raw(800, "Same.exe", app, window: true, creation: 50_000),
        ];
        ProcessColumns columns = Track(rows);
        var collection = new ProcessRowCollection(columns, columns.Count);
        ProcessViewLogic.ProcessGroupingModel model = ProcessViewLogic.BuildGroupingModel(collection);
        string key = Grouping.PathKeyFor(app, 1);
        ProcessViewLogic.ProcessGroupMembership membership = model.FindMembership(columns.Row(0).Key)!.Value;
        await Assert.That(membership.GroupName).IsEqualTo(key);
        await Assert.That(membership.RootPid).IsEqualTo(900U)
            .Because("earlier creation time outranks a smaller PID for a shared visible-window identity");
        ProcessViewRow[] view = BuildView(
            columns,
            expandedGroups: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { key },
            model: model);
        await Assert.That(view.Single(row => row.IsGroup && row.GroupKey == key).ChildCount).IsEqualTo(2);

        var reversed = new[] { columns.Row(1), columns.Row(0) };
        ProcessViewLogic.ProcessGroupingModel reversedModel = ProcessViewLogic.BuildGroupingModel(reversed);
        await Assert.That(reversedModel.FindMembership(columns.Row(0).Key)!.Value.RootPid).IsEqualTo(900U)
            .Because("root selection is independent of input row order");
    }

    [Test]
    public async Task Single_work_unit_host_promotes_into_visible_owner_group_without_splitting_identity()
    {
        const string ownerPath = @"C:\Apps\SingleOwner.exe";
        const string hostPath = @"C:\Program Files\EdgeWebView\msedgewebview2.exe";
        const string family = "Microsoft.Win32WebViewHost_8wekyb3d8bbwe";
        string ownerKey = Grouping.PathKeyFor(ownerPath, 1);
        RawProcessSample[] rows =
        [
            Raw(1000, "SingleOwner.exe", ownerPath, window: true),
            Raw(1001, "Child.exe", @"C:\Apps\Child.exe", parent: 1000),
            Raw(1100, "msedgewebview2.exe", hostPath),
        ];
        ProcessMetadata[] metadata =
        [
            Meta(1000, ownerPath, display: "Single Owner", app: "Single Owner"),
            Meta(1100, hostPath, family: family, aumid: family + "!App"),
        ];
        var ownership = new WorkUnitOwnershipBatch(new Dictionary<uint, uint> { [1100] = 1000 });
        ProcessColumns columns = Track(rows, metadata, ownership);
        await Assert.That(columns.Row(2).IdentitySource).IsEqualTo(ProcessIdentitySource.WorkUnitOwner);

        ProcessViewLogic.ProcessGroupingModel model = ProcessViewLogic.BuildGroupingModel(
            new ProcessRowCollection(columns, columns.Count));
        ProcessViewLogic.ProcessGroupMembership? hostMembership = model.FindMembership(columns.Row(2).Key);
        await Assert.That(hostMembership).IsNotNull();
        await Assert.That(hostMembership!.Value.GroupName).IsEqualTo(ownerKey);
        await Assert.That(hostMembership.Value.RootPid).IsEqualTo(1000U);
        await Assert.That(hostMembership.Value.Reason).IsEqualTo(ProcessGroupReason.WorkUnitOwner);

        ProcessViewRow[] view = BuildView(columns, expandedGroups: AllGroupKeys(model, columns), model: model);
        ProcessViewRow ownerGroup = view.Single(row => row.IsGroup && row.GroupKey == ownerKey);
        await Assert.That(ownerGroup.ChildCount).IsEqualTo(3);
        await Assert.That(view.Where(row => row.IsProcess && row.GroupKey == ownerKey).Select(row => (int)row.Row.Pid))
            .IsEquivalentTo([1000, 1001, 1100], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Existing_multi_host_work_unit_group_keeps_owner_children_in_the_same_group()
    {
        const string ownerPath = @"C:\Apps\MultiOwner.exe";
        const string hostPath = @"C:\Program Files\EdgeWebView\msedgewebview2.exe";
        const string family = "Microsoft.Win32WebViewHost_8wekyb3d8bbwe";
        string ownerKey = Grouping.PathKeyFor(ownerPath, 1);
        RawProcessSample[] rows =
        [
            Raw(1000, "MultiOwner.exe", ownerPath, window: true),
            Raw(1001, "Child.exe", @"C:\Apps\Child.exe", parent: 1000),
            Raw(1100, "msedgewebview2.exe", hostPath),
            Raw(1101, "msedgewebview2.exe", hostPath),
        ];
        ProcessMetadata[] metadata =
        [
            Meta(1000, ownerPath, display: "Multi Owner", app: "Multi Owner"),
            Meta(1100, hostPath, family: family, aumid: family + "!App"),
            Meta(1101, hostPath, family: family, aumid: family + "!App"),
        ];
        var ownership = new WorkUnitOwnershipBatch(new Dictionary<uint, uint>
        {
            [1100] = 1000,
            [1101] = 1000,
        });
        ProcessColumns columns = Track(rows, metadata, ownership);
        ProcessViewLogic.ProcessGroupingModel model = ProcessViewLogic.BuildGroupingModel(
            new ProcessRowCollection(columns, columns.Count));
        ProcessViewRow[] view = BuildView(columns, expandedGroups: AllGroupKeys(model, columns), model: model);
        ProcessViewRow ownerGroup = view.Single(row => row.IsGroup && row.GroupKey == ownerKey);
        await Assert.That(ownerGroup.ChildCount).IsEqualTo(4);
        await Assert.That(view.Where(row => row.IsProcess && row.GroupKey == ownerKey).Select(row => (int)row.Row.Pid))
            .IsEquivalentTo([1000, 1001, 1100, 1101], CollectionOrdering.Matching);
        await Assert.That(view.Any(row => row.IsProcess && row.Row.Pid == 1001
            && row.GroupKey == ownerKey
            && row.GroupReason == ProcessGroupReason.ChildProcess)).IsTrue();
    }

    [Test]
    public async Task Background_single_and_background_group_sharing_path_do_not_share_selection_key()
    {
        const string path = @"C:\Apps\bg.exe";
        RawProcessSample[] rows =
        [
            Raw(300, "bg.exe", path),
            Raw(400, "bg.exe", path),
            Raw(401, "bg.exe", path, parent: 400),
        ];
        ProcessColumns columns = Track(rows);
        var collection = new ProcessRowCollection(columns, columns.Count);
        ProcessViewLogic.ProcessGroupingModel model = ProcessViewLogic.BuildGroupingModel(collection);
        ProcessViewRow[] view = BuildView(columns, expandedGroups: AllGroupKeys(model, columns), model: model);

        string singleKey = view.Single(row => row.IsProcess && row.Row.Pid == 300).GroupKey;
        ProcessViewRow group = view.Single(row => row.IsGroup);
        await Assert.That(singleKey).IsNotEqualTo(group.GroupKey);
        await Assert.That(Grouping.IsInternalKey(singleKey)).IsTrue();
        await Assert.That(Grouping.IsInternalKey(group.GroupKey)).IsTrue();
        await Assert.That(model.FindMembership(columns.Row(0).Key)).IsNull();
        await Assert.That(model.GetMembers(group.GroupKey).Count).IsEqualTo(2);

        var selected = new HashSet<ProcessKey>();
        SelectionLogic.SelectGroup(collection, selected, group.GroupKey, additive: false, ProcessGroupingMode.AppIdentityTree, model);
        await Assert.That(selected.Select(key => (int)key.Pid).OrderBy(pid => pid).ToArray())
            .IsEquivalentTo([400, 401], CollectionOrdering.Matching)
            .Because("selecting a background tree must not pull in a lone process sharing the same executable path");
    }

    [Test]
    public async Task System_host_and_pathless_singletons_get_deterministic_unique_internal_keys()
    {
        RawProcessSample[] rows =
        [
            Raw(100, "svchost.exe", @"C:\Windows\System32\svchost.exe"),
            Raw(101, "svchost.exe", @"C:\Windows\System32\svchost.exe"),
            Raw(200, "svchost.exe", null),
            Raw(201, "svchost.exe", null),
        ];
        ProcessColumns columns = Track(rows);
        ProcessViewLogic.ProcessGroupingModel model = ProcessViewLogic.BuildGroupingModel(
            new ProcessRowCollection(columns, columns.Count));
        ProcessViewRow[] view = BuildView(columns, model: model);
        ProcessViewRow[] processes = view.Where(row => row.IsProcess).ToArray();
        await Assert.That(processes.Length).IsEqualTo(4);
        string[] keys = processes.Select(row => row.GroupKey).ToArray();
        await Assert.That(keys.Distinct(StringComparer.OrdinalIgnoreCase).Count()).IsEqualTo(4);
        await Assert.That(keys.All(Grouping.IsInternalKey)).IsTrue();
        await Assert.That(processes.Any(row => row.Row.Path is null && row.Row.Pid == 200 && row.GroupKey == "svchost.exe")).IsFalse();
        await Assert.That(processes.Any(row => row.Row.Path is null && row.Row.Pid == 201 && row.GroupKey == "svchost.exe")).IsFalse();

        ProcessRowView[] reversedRows = Enumerable.Range(0, columns.Count)
            .Reverse()
            .Select(index => columns.Row(index))
            .ToArray();
        ProcessViewLogic.ProcessGroupingModel reversedModel = ProcessViewLogic.BuildGroupingModel(reversedRows);
        for (int i = 0; i < columns.Count; i++)
        {
            ProcessKey key = columns.Keys[i];
            await Assert.That(model.TryGetRowGroupKey(key, out string forwardKey)).IsTrue();
            await Assert.That(reversedModel.TryGetRowGroupKey(key, out string reversedKey)).IsTrue();
            await Assert.That(reversedKey).IsEqualTo(forwardKey);
        }
    }
}
