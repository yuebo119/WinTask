using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine.Tests;

public sealed class SelectionGroupTests
{
    private static ProcessRow Row(
        uint pid,
        string name,
        uint parent = 0,
        string? path = null,
        string? groupName = null,
        string? groupKey = null,
        bool window = false,
        long? creation = null)
    {
        ProcessFlags flags = window ? ProcessFlags.HasVisibleWindow : ProcessFlags.None;
        return new ProcessRow(
            new ProcessKey(pid, creation ?? 10_000 + pid),
            name,
            "运行中",
            0,
            10,
            0,
            0,
            0,
            ProcessPowerLevel.Medium,
            path,
            groupName ?? name,
            ParentPid: parent,
            HasVisibleWindow: window,
            Flags: flags,
            GroupKey: groupKey);
    }

    [Test]
    public async Task Selecting_group_members_does_not_include_single_row_sharing_base_key()
    {
        ProcessRow[] rows =
        [
            Row(500, "python.exe", path: @"C:\Apps\python.exe", groupKey: "exe:python.exe", creation: 5000),
            Row(501, "python.exe", parent: 500, path: @"C:\Apps\python.exe", groupKey: "exe:python.exe", creation: 5001),
            Row(502, "python.exe", path: @"C:\Tools\python.exe", groupKey: "exe:python.exe", creation: 5002),
        ];
        ProcessRowView[] views = rows.Select(r => (ProcessRowView)r).ToArray();
        ProcessViewLogic.ProcessGroupingModel model = ProcessViewLogic.BuildGroupingModel(views);
        ProcessViewLogic.ProcessGroupMembership membership = model.FindMembership(rows[0].Key)!.Value;
        string groupKey = membership.GroupName;

        var selected = new HashSet<ProcessKey>();
        SelectionLogic.SelectGroup(views, selected, groupKey, additive: false, ProcessGroupingMode.AppIdentityTree, model);

        uint[] selectedPids = selected.Select(k => k.Pid).OrderBy(p => p).ToArray();
        await Assert.That(selectedPids).IsEquivalentTo([500u, 501u]);
        await Assert.That(selected.Contains(rows[2].Key)).IsFalse().Because("the independent python.exe single must not be selected by the two-process group");
        await Assert.That(model.GetMembers(groupKey).Count).IsEqualTo(2);
        await Assert.That(model.FindMembership(rows[2].Key)).IsNull();
    }

    [Test]
    public async Task Selecting_executable_group_excludes_windows_processes_and_background_only_groups()
    {
        ProcessRow[] rows =
        [
            Row(100, "app.exe", path: @"C:\Apps\app.exe", groupName: "app.exe", window: true),
            Row(101, "app.exe", path: @"C:\Windows\System32\app.exe", groupName: "app.exe"),
            Row(102, "app.exe", path: @"C:\Apps\app.exe", groupName: "app.exe"),
            Row(200, "bg.exe", path: @"C:\Apps\bg.exe", groupName: "bg.exe"),
        ];
        ProcessRowView[] views = rows.Select(r => (ProcessRowView)r).ToArray();
        var selected = new HashSet<ProcessKey>();
        SelectionLogic.SelectGroup(views, selected, "app.exe", additive: false, ProcessGroupingMode.ExecutableName);
        uint[] selectedPids = selected.Select(k => k.Pid).OrderBy(p => p).ToArray();
        await Assert.That(selectedPids).IsEquivalentTo([100u, 102u]);
        await Assert.That(selected.Contains(rows[1].Key)).IsFalse().Because("Windows hosts are not members of an executable app group");

        var backgroundSelected = new HashSet<ProcessKey>();
        SelectionLogic.SelectGroup(views, backgroundSelected, "bg.exe", additive: false, ProcessGroupingMode.ExecutableName);
        await Assert.That(backgroundSelected).IsEmpty().Because("a background-only group has no app group header or selectable members");
    }
}
