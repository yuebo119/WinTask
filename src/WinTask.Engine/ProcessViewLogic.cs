using System;
using System.Collections.Generic;
using System.Globalization;
using WinTask.Domain;

namespace WinTask.Engine;

public enum ProcessViewRowKind
{
    Process = 0,
    GroupHeader = 1,
}

/// <summary>One flattened row in the current view (process row view or synthesized group header).</summary>
public readonly record struct ProcessViewRow(
    ProcessViewRowKind Kind,
    ProcessRowView Row,
    int Depth,
    int ChildCount,
    bool IsExpanded,
    string GroupKey,
    ProcessKey IconSourceKey = default)
{
    public bool IsGroup => Kind == ProcessViewRowKind.GroupHeader;

    public ProcessKey Key => Row.Key;

    /// <summary>Group headers borrow the first member's process identity for icon lookup.</summary>
    public ProcessKey IconKey => IsGroup && IconSourceKey.Pid != 0 ? IconSourceKey : Row.Key;
}

/// <summary>
/// Pure filtering/sorting/view-building logic shared by UI and tests.
/// N/A values always sort last; sorting is stable; Apps/Tree views flatten to a single row list.
/// Columnar views read fields directly without materializing <see cref="ProcessRow"/> objects.
/// </summary>
public static class ProcessViewLogic
{
    public static ProcessRowView[] FilterAndSort(IReadOnlyList<ProcessRowView> rows, string? search, ProcessSort sort)
    {
        ArgumentNullException.ThrowIfNull(rows);
        List<ProcessRowView> filtered = Filter(rows, search);
        SortRows(filtered, sort);
        return filtered.ToArray();
    }

    /// <summary>Compatibility overload for unit tests/synthetic <see cref="ProcessRow"/> arrays.</summary>
    public static ProcessRow[] FilterAndSort(IReadOnlyList<ProcessRow> rows, string? search, ProcessSort sort)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ProcessRowView[] sorted = FilterAndSort(Wrap(rows), search, sort);
        var result = new ProcessRow[sorted.Length];
        for (int i = 0; i < sorted.Length; i++)
        {
            result[i] = sorted[i].ToRow();
        }

        return result;
    }

    /// <summary>
    /// Builds the flattened visible rows for Apps/Tree/List. Collapsed groups are keyed by group name;
    /// collapsed tree nodes are keyed by <see cref="ProcessKey"/>.
    /// </summary>
    public static ProcessViewRow[] BuildView(
        IReadOnlyList<ProcessRowView> rows,
        string? search,
        ProcessSort sort,
        ProcessViewMode mode,
        IReadOnlySet<string>? collapsedGroups = null,
        IReadOnlySet<ProcessKey>? collapsedProcesses = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        List<ProcessRowView> filtered = Filter(rows, search);
        if (filtered.Count == 0)
        {
            return [];
        }

        return mode switch
        {
            ProcessViewMode.Apps => BuildAppsView(filtered, sort, collapsedGroups),
            ProcessViewMode.Tree => BuildTreeView(filtered, sort, collapsedProcesses),
            _ => BuildListView(filtered, sort),
        };
    }

    /// <summary>Compatibility overload for unit tests/synthetic <see cref="ProcessRow"/> arrays.</summary>
    public static ProcessViewRow[] BuildView(
        IReadOnlyList<ProcessRow> rows,
        string? search,
        ProcessSort sort,
        ProcessViewMode mode,
        IReadOnlySet<string>? collapsedGroups = null,
        IReadOnlySet<ProcessKey>? collapsedProcesses = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return BuildView(Wrap(rows), search, sort, mode, collapsedGroups, collapsedProcesses);
    }

    private static ProcessRowView[] Wrap(IReadOnlyList<ProcessRow> rows)
    {
        var views = new ProcessRowView[rows.Count];
        for (int i = 0; i < rows.Count; i++)
        {
            views[i] = rows[i];
        }

        return views;
    }

    private static ProcessViewRow[] BuildListView(List<ProcessRowView> rows, ProcessSort sort)
    {
        SortRows(rows, sort);
        var result = new ProcessViewRow[rows.Count];
        for (int i = 0; i < rows.Count; i++)
        {
            ProcessRowView row = rows[i];
            result[i] = new ProcessViewRow(ProcessViewRowKind.Process, row, 0, 0, true, GroupKeyOf(row));
        }

        return result;
    }

    private static ProcessViewRow[] BuildAppsView(
        List<ProcessRowView> rows,
        ProcessSort sort,
        IReadOnlySet<string>? collapsedGroups)
    {
        var groups = new Dictionary<string, List<ProcessRowView>>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        for (int i = 0; i < rows.Count; i++)
        {
            ProcessRowView row = rows[i];
            string key = GroupKeyOf(row);
            if (!groups.TryGetValue(key, out List<ProcessRowView>? members))
            {
                members = [];
                groups.Add(key, members);
                order.Add(key);
            }

            members.Add(row);
        }

        var entries = new List<(ProcessRow Aggregate, List<ProcessRowView> Members, int FirstIndex)>(order.Count);
        for (int i = 0; i < order.Count; i++)
        {
            string key = order[i];
            List<ProcessRowView> members = groups[key];
            SortRows(members, sort);
            entries.Add((Aggregate(key, members), members, i));
        }

        SortAggregates(entries, sort);
        var result = new List<ProcessViewRow>(rows.Count + entries.Count);
        foreach ((ProcessRow aggregate, List<ProcessRowView> members, _) in entries)
        {
            string key = aggregate.GroupName ?? aggregate.Name;
            bool expanded = collapsedGroups is null || !collapsedGroups.Contains(key);
            result.Add(new ProcessViewRow(ProcessViewRowKind.GroupHeader, aggregate, 0, members.Count, expanded, key, members[0].Key));
            if (!expanded)
            {
                continue;
            }

            for (int i = 0; i < members.Count; i++)
            {
                ProcessRowView member = members[i];
                result.Add(new ProcessViewRow(ProcessViewRowKind.Process, member, 1, 0, true, key));
            }
        }

        return result.ToArray();
    }

    private static ProcessViewRow[] BuildTreeView(
        List<ProcessRowView> rows,
        ProcessSort sort,
        IReadOnlySet<ProcessKey>? collapsedProcesses)
    {
        var byPid = new Dictionary<uint, ProcessRowView>(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            byPid[rows[i].Key.Pid] = rows[i];
        }

        var childrenByParent = new Dictionary<uint, List<ProcessRowView>>();
        var roots = new List<ProcessRowView>();
        for (int i = 0; i < rows.Count; i++)
        {
            ProcessRowView row = rows[i];
            if (row.ParentPid == row.Key.Pid || !byPid.ContainsKey(row.ParentPid))
            {
                roots.Add(row);
            }
            else
            {
                if (!childrenByParent.TryGetValue(row.ParentPid, out List<ProcessRowView>? children))
                {
                    children = [];
                    childrenByParent.Add(row.ParentPid, children);
                }

                children.Add(row);
            }
        }

        SortRows(roots, sort);
        foreach (List<ProcessRowView> children in childrenByParent.Values)
        {
            SortRows(children, sort);
        }

        var visited = new HashSet<ProcessKey>();
        var result = new List<ProcessViewRow>(rows.Count);
        for (int i = 0; i < roots.Count; i++)
        {
            VisitTree(roots[i], 0, childrenByParent, collapsedProcesses, visited, result);
        }

        // Cycles or detached sub-graphs not reachable from roots are still shown at depth 0.
        for (int i = 0; i < rows.Count; i++)
        {
            ProcessRowView row = rows[i];
            if (!visited.Contains(row.Key))
            {
                VisitTree(row, 0, childrenByParent, collapsedProcesses, visited, result);
            }
        }

        return result.ToArray();
    }

    private static void VisitTree(
        ProcessRowView row,
        int depth,
        Dictionary<uint, List<ProcessRowView>> childrenByParent,
        IReadOnlySet<ProcessKey>? collapsedProcesses,
        HashSet<ProcessKey> visited,
        List<ProcessViewRow> output)
    {
        if (!visited.Add(row.Key))
        {
            return;
        }

        bool hasChildren = childrenByParent.TryGetValue(row.Key.Pid, out List<ProcessRowView>? children) && children.Count > 0;
        bool expanded = collapsedProcesses is null || !collapsedProcesses.Contains(row.Key);
        output.Add(new ProcessViewRow(
            ProcessViewRowKind.Process,
            row,
            depth,
            hasChildren ? children!.Count : 0,
            expanded,
            GroupKeyOf(row)));

        if (!hasChildren)
        {
            return;
        }

        if (!expanded)
        {
            for (int i = 0; i < children!.Count; i++)
            {
                MarkSubtreeVisited(children[i], childrenByParent, visited);
            }

            return;
        }

        for (int i = 0; i < children!.Count; i++)
        {
            VisitTree(children[i], depth + 1, childrenByParent, collapsedProcesses, visited, output);
        }
    }

    private static void MarkSubtreeVisited(
        ProcessRowView row,
        Dictionary<uint, List<ProcessRowView>> childrenByParent,
        HashSet<ProcessKey> visited)
    {
        if (!visited.Add(row.Key))
        {
            return;
        }

        if (!childrenByParent.TryGetValue(row.Key.Pid, out List<ProcessRowView>? children))
        {
            return;
        }

        for (int i = 0; i < children.Count; i++)
        {
            MarkSubtreeVisited(children[i], childrenByParent, visited);
        }
    }

    private static List<ProcessRowView> Filter(IReadOnlyList<ProcessRowView> rows, string? search)
    {
        string? query = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        var filtered = new List<ProcessRowView>(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            ProcessRowView row = rows[i];
            if (query is null || Matches(row, query))
            {
                filtered.Add(row);
            }
        }

        return filtered;
    }

    public static string GroupKeyOf(ProcessRowView row) =>
        string.IsNullOrEmpty(row.GroupName) ? row.Name : row.GroupName!;

    private static ProcessRow Aggregate(string groupName, List<ProcessRowView> members)
    {
        double? cpu = null;
        double? memory = null;
        double? disk = null;
        double? network = null;
        double? gpu = null;
        ProcessPowerLevel? power = null;
        for (int i = 0; i < members.Count; i++)
        {
            ProcessRowView m = members[i];
            cpu = AddNullable(cpu, m.CpuPercent);
            memory = AddNullable(memory, m.MemoryBytes);
            disk = AddNullable(disk, m.DiskBytesPerSecond);
            network = AddNullable(network, m.NetworkMbps);
            gpu = AddNullable(gpu, m.GpuPercent);
            if (m.Power is { } level && (power is null || level > power.Value))
            {
                power = level;
            }
        }

        return new ProcessRow(
            new ProcessKey(0, 0),
            groupName,
            string.Create(CultureInfo.InvariantCulture, $"{members.Count} 个进程"),
            cpu,
            memory,
            disk,
            network,
            gpu,
            power,
            GroupName: groupName);
    }

    private static double? AddNullable(double? sum, double? value)
    {
        if (value is null)
        {
            return sum;
        }

        return (sum ?? 0d) + value.Value;
    }

    private static void SortAggregates(List<(ProcessRow Aggregate, List<ProcessRowView> Members, int FirstIndex)> entries, ProcessSort sort)
    {
        if (entries.Count < 2)
        {
            return;
        }

        int[] indices = new int[entries.Count];
        for (int i = 0; i < indices.Length; i++)
        {
            indices[i] = i;
        }

        Array.Sort(indices, (a, b) => Compare(entries[a].Aggregate, entries[b].Aggregate, sort, entries[a].FirstIndex, entries[b].FirstIndex));

        var copy = new (ProcessRow, List<ProcessRowView>, int)[entries.Count];
        for (int i = 0; i < indices.Length; i++)
        {
            copy[i] = entries[indices[i]];
        }

        entries.Clear();
        entries.AddRange(copy);
    }

    private static void SortRows(List<ProcessRowView> rows, ProcessSort sort)
    {
        if (rows.Count < 2)
        {
            return;
        }

        ProcessRowView[] array = rows.ToArray();
        int[] indices = new int[array.Length];
        for (int i = 0; i < indices.Length; i++)
        {
            indices[i] = i;
        }

        Array.Sort(indices, (a, b) => Compare(array[a], array[b], sort, a, b));

        rows.Clear();
        for (int i = 0; i < indices.Length; i++)
        {
            rows.Add(array[indices[i]]);
        }
    }

    private static bool Matches(ProcessRowView row, string query) =>
        row.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
        || row.Status.Contains(query, StringComparison.OrdinalIgnoreCase)
        || row.Pid.ToString(CultureInfo.InvariantCulture).Contains(query, StringComparison.OrdinalIgnoreCase)
        || (row.Path is not null && row.Path.Contains(query, StringComparison.OrdinalIgnoreCase))
        || (row.CommandLine is not null && row.CommandLine.Contains(query, StringComparison.OrdinalIgnoreCase))
        || (row.GroupName is not null && row.GroupName.Contains(query, StringComparison.OrdinalIgnoreCase));

    private static int Compare(ProcessRowView a, ProcessRowView b, ProcessSort sort, int ai, int bi)
    {
        return sort.Key switch
        {
            ProcessColumnKey.Name => CompareText(a.Name, b.Name, sort.Descending, ai, bi),
            ProcessColumnKey.Status => CompareText(a.Status, b.Status, sort.Descending, ai, bi),
            ProcessColumnKey.Cpu => CompareNumber(a.CpuPercent, b.CpuPercent, sort.Descending, ai, bi),
            ProcessColumnKey.CpuUtility => CompareNumber(a.CpuUtilityPercent, b.CpuUtilityPercent, sort.Descending, ai, bi),
            ProcessColumnKey.Memory => CompareNumber(a.MemoryBytes, b.MemoryBytes, sort.Descending, ai, bi),
            ProcessColumnKey.Disk => CompareNumber(a.DiskBytesPerSecond, b.DiskBytesPerSecond, sort.Descending, ai, bi),
            ProcessColumnKey.Network => CompareNumber(a.NetworkMbps, b.NetworkMbps, sort.Descending, ai, bi),
            ProcessColumnKey.Gpu => CompareNumber(a.GpuPercent, b.GpuPercent, sort.Descending, ai, bi),
            ProcessColumnKey.Power => CompareNumber(a.Power is { } ap ? (int)ap : null, b.Power is { } bp ? (int)bp : null, sort.Descending, ai, bi),
            _ => ai - bi,
        };
    }

    private static int Compare(ProcessRow a, ProcessRow b, ProcessSort sort, int ai, int bi)
    {
        return sort.Key switch
        {
            ProcessColumnKey.Name => CompareText(a.Name, b.Name, sort.Descending, ai, bi),
            ProcessColumnKey.Status => CompareText(a.Status, b.Status, sort.Descending, ai, bi),
            ProcessColumnKey.Cpu => CompareNumber(a.CpuPercent, b.CpuPercent, sort.Descending, ai, bi),
            ProcessColumnKey.CpuUtility => CompareNumber(a.CpuUtilityPercent, b.CpuUtilityPercent, sort.Descending, ai, bi),
            ProcessColumnKey.Memory => CompareNumber(a.MemoryBytes, b.MemoryBytes, sort.Descending, ai, bi),
            ProcessColumnKey.Disk => CompareNumber(a.DiskBytesPerSecond, b.DiskBytesPerSecond, sort.Descending, ai, bi),
            ProcessColumnKey.Network => CompareNumber(a.NetworkMbps, b.NetworkMbps, sort.Descending, ai, bi),
            ProcessColumnKey.Gpu => CompareNumber(a.GpuPercent, b.GpuPercent, sort.Descending, ai, bi),
            ProcessColumnKey.Power => CompareNumber(a.Power is { } ap ? (int)ap : null, b.Power is { } bp ? (int)bp : null, sort.Descending, ai, bi),
            _ => ai - bi,
        };
    }

    private static int CompareText(string a, string b, bool descending, int ai, int bi)
    {
        int cmp = string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        if (cmp == 0)
        {
            return ai - bi;
        }

        return descending ? -cmp : cmp;
    }

    private static int CompareNumber(double? a, double? b, bool descending, int ai, int bi)
    {
        if (a is null && b is null)
        {
            return ai - bi;
        }

        if (a is null)
        {
            return 1;
        }

        if (b is null)
        {
            return -1;
        }

        int cmp = a.Value.CompareTo(b.Value);
        if (cmp == 0)
        {
            return ai - bi;
        }

        return descending ? -cmp : cmp;
    }
}
