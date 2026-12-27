using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine.Tests;

public sealed class ProcessTopologyTests
{
    private static ProcessRow Row(uint pid, uint parent, long creation)
    {
        return new ProcessRow(
            new ProcessKey(pid, creation),
            "app" + pid + ".exe",
            "运行中",
            0,
            10,
            0,
            0,
            0,
            ProcessPowerLevel.Medium,
            ParentPid: parent,
            HasVisibleWindow: false);
    }

    [Test]
    public async Task Parent_created_after_child_and_self_parent_are_not_linked_in_views_or_command_trees()
    {
        ProcessRow[] rows =
        [
            Row(1, 0, 2000),   // reused parent PID created after its supposed child
            Row(2, 1, 1000),
            Row(3, 3, 3000),   // self parent
            Row(4, 0, 4000),
            Row(5, 4, 4500),
        ];
        ProcessRowView[] views = rows.Select(r => (ProcessRowView)r).ToArray();

        ProcessViewRow[] tree = ProcessViewLogic.BuildView(views, null, ProcessSort.Default, ProcessViewMode.Tree);
        ProcessViewRow child = tree.Single(r => r.IsProcess && r.Key.Pid == 2);
        await Assert.That(child.Depth).IsEqualTo(0).Because("a parent created later is a PID reuse, not a real parent");
        ProcessViewRow parent = tree.Single(r => r.IsProcess && r.Key.Pid == 1);
        await Assert.That(parent.Depth).IsEqualTo(0);
        ProcessViewRow grandChild = tree.Single(r => r.IsProcess && r.Key.Pid == 5);
        await Assert.That(grandChild.Depth).IsEqualTo(1);

        List<ProcessRowView> collected = ProcessTreeLogic.CollectTreeViews(views, rows[0].Key);
        await Assert.That(collected.Select(r => r.Pid).ToArray()).IsEquivalentTo([1u]);
        List<ProcessRow> legacy = ProcessTreeLogic.CollectTree(rows, rows[0].Key);
        await Assert.That(legacy.Select(r => r.Pid).ToArray()).IsEquivalentTo([1u]);
        List<ProcessRowView> validTree = ProcessTreeLogic.CollectTreeViews(views, rows[3].Key);
        await Assert.That(validTree.Select(r => r.Pid).ToArray()).IsEquivalentTo([4u, 5u]);
    }

    [Test]
    public async Task Deep_and_cyclic_trees_are_traversed_once_in_linear_order()
    {
        const int Count = 2000;
        var views = new ProcessRowView[Count];
        for (int i = 0; i < Count; i++)
        {
            uint pid = (uint)(i + 1);
            uint parent = i == 0 ? 0 : (uint)i;
            views[i] = (ProcessRowView)Row(pid, parent, 10_000 + i);
        }

        ProcessTopologyIndex topology = ProcessTopology.Build(views);
        List<ProcessRowView> subtree = topology.GetSubtree(views[0].Key);
        await Assert.That(subtree.Count).IsEqualTo(Count);
        await Assert.That(subtree[0].Pid).IsEqualTo(1u);
        await Assert.That(subtree[^1].Pid).IsEqualTo((uint)Count);

        // Two-node cycle with identical creation times: both rows are valid children of each other;
        // traversal stays cycle-safe and visits each identity once.
        ProcessRow[] cycleRows = [Row(10, 11, 5000), Row(11, 10, 5000)];
        ProcessRowView[] cycleViews = cycleRows.Select(r => (ProcessRowView)r).ToArray();
        ProcessTopologyIndex cycleIndex = ProcessTopology.Build(cycleViews);
        List<ProcessRowView> cycleSubtree = cycleIndex.GetSubtree(cycleRows[0].Key);
        await Assert.That(cycleSubtree.Select(r => r.Pid).ToArray()).IsEquivalentTo([10u, 11u]);
    }
}
