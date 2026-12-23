using System;
using System.Collections.Generic;
using System.Globalization;
using WinTask.Domain;

namespace WinTask.Engine;

public enum ProcessViewRowKind
{
    Process = 0,
    GroupHeader = 1,
    SectionHeader = 2,
}

/// <summary>One flattened row in the current view (process row, group header or Task Manager style section header).</summary>
public readonly record struct ProcessViewRow(
    ProcessViewRowKind Kind,
    ProcessRowView Row,
    int Depth,
    int ChildCount,
    bool IsExpanded,
    string GroupKey,
    ProcessKey IconSourceKey = default,
    ProcessGroupReason GroupReason = ProcessGroupReason.None)
{
    public bool IsGroup => Kind == ProcessViewRowKind.GroupHeader;

    public bool IsSection => Kind == ProcessViewRowKind.SectionHeader;

    public bool IsProcess => Kind == ProcessViewRowKind.Process;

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
        IReadOnlySet<ProcessKey>? collapsedProcesses = null,
        ProcessGroupingMode groupingMode = ProcessGroupingMode.AppIdentityTree,
        ProcessPartitionMode partitionMode = ProcessPartitionMode.Sections)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (mode == ProcessViewMode.Apps && groupingMode == ProcessGroupingMode.AppIdentityTree)
        {
            return BuildAppIdentityTreeView(rows, search, sort, collapsedGroups, partitionMode);
        }

        List<ProcessRowView> filtered = Filter(rows, search);
        if (filtered.Count == 0)
        {
            return [];
        }

        return mode switch
        {
            ProcessViewMode.Apps => BuildAppsView(filtered, sort, collapsedGroups, !string.IsNullOrWhiteSpace(search), partitionMode),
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
        IReadOnlySet<ProcessKey>? collapsedProcesses = null,
        ProcessGroupingMode groupingMode = ProcessGroupingMode.AppIdentityTree,
        ProcessPartitionMode partitionMode = ProcessPartitionMode.Sections)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return BuildView(Wrap(rows), search, sort, mode, collapsedGroups, collapsedProcesses, groupingMode, partitionMode);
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

    private static readonly HashSet<string> s_windowsProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "System Idle Process", "Registry", "Memory Compression", "Secure System", "System Interrupts",
        "smss.exe", "smss", "csrss.exe", "csrss", "wininit.exe", "wininit", "services.exe", "services",
        "lsass.exe", "lsass", "winlogon.exe", "winlogon", "fontdrvhost.exe", "dwm.exe", "svchost.exe",
        "WUDFHost.exe", "LsaIso.exe", "conhost.exe", "dllhost.exe", "RuntimeBroker.exe", "sihost.exe",
        "taskhostw.exe", "ctfmon.exe", "SearchIndexer.exe", "SearchProtocolHost.exe", "SearchFilterHost.exe",
        "spoolsv.exe", "audiodg.exe", "WmiPrvSE.exe",
    };

    /// <summary>Task Manager style classification: Windows core processes are not grouped with apps.</summary>
    public static bool IsWindowsProcess(ProcessRowView row)
    {
        if (row.HasVisibleWindow)
        {
            return false;
        }

        if (row.Pid is 0 or 4 || s_windowsProcessNames.Contains(row.Name))
        {
            return true;
        }

        string? path = row.Path;
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        return path.Contains(@"\Windows\System32\", StringComparison.OrdinalIgnoreCase)
            || path.Contains(@"\Windows\SysWOW64\", StringComparison.OrdinalIgnoreCase)
            || path.Contains(@"\Windows\WinSxS\", StringComparison.OrdinalIgnoreCase);
    }

    private static ProcessViewRow[] BuildAppsView(
        List<ProcessRowView> rows,
        ProcessSort sort,
        IReadOnlySet<string>? collapsedGroups,
        bool searching,
        ProcessPartitionMode partitionMode)
    {
        // First pass: determine which executable groups own a visible top-level window.
        var groupHasWindow = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < rows.Count; i++)
        {
            ProcessRowView row = rows[i];
            string key = GroupKeyOf(row);
            if (!groupHasWindow.TryGetValue(key, out bool hasWindow))
            {
                hasWindow = false;
            }

            if (row.HasVisibleWindow)
            {
                hasWindow = true;
            }

            groupHasWindow[key] = hasWindow;
        }

        var indexByKey = new Dictionary<ProcessKey, int>(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            indexByKey[rows[i].Key] = i;
        }

        var appGroups = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        var appOrder = new List<string>();
        var backgroundItems = new List<ViewItem>();
        var windowsItems = new List<ViewItem>();
        for (int i = 0; i < rows.Count; i++)
        {
            ProcessRowView row = rows[i];
            string key = GroupKeyOf(row);
            bool isWindows = IsWindowsProcess(row);
            bool isApp = !isWindows && (row.HasVisibleWindow || (groupHasWindow.TryGetValue(key, out bool hasWindow) && hasWindow));
            if (isWindows)
            {
                windowsItems.Add(SingleViewItem(row, i, isWindows: true));
            }
            else if (isApp)
            {
                if (!appGroups.TryGetValue(key, out List<int>? members))
                {
                    members = [];
                    appGroups.Add(key, members);
                    appOrder.Add(key);
                }

                members.Add(i);
            }
            else
            {
                backgroundItems.Add(SingleViewItem(row, i, isWindows: false));
            }
        }

        // Apps: multi-process apps collapse as groups; single-process apps stay a plain row like Task Manager.
        var appItems = new List<ViewItem>(appOrder.Count);
        for (int i = 0; i < appOrder.Count; i++)
        {
            string key = appOrder[i];
            List<int> memberIndices = appGroups[key];
            var members = new List<ProcessRowView>(memberIndices.Count);
            int firstIndex = int.MaxValue;
            for (int m = 0; m < memberIndices.Count; m++)
            {
                ProcessRowView row = rows[memberIndices[m]];
                members.Add(row);
                if (memberIndices[m] < firstIndex)
                {
                    firstIndex = memberIndices[m];
                }
            }

            SortRows(members, sort);
            if (members.Count == 1)
            {
                ProcessRowView member = members[0];
                ProcessRow display = WithApplicationTitle(member, key);
                var displayView = new ProcessRowView(display);
                appItems.Add(new ViewItem
                {
                    SortView = displayView,
                    FirstIndex = firstIndex,
                    IsGroup = false,
                    Aggregate = display,
                    Single = displayView,
                    Key = key,
                    IsWindowApp = true,
                });
            }
            else
            {
                ProcessRow aggregate = Aggregate(key, members);
                var groupMembers = new List<TreeMember>(members.Count);
                for (int m = 0; m < members.Count; m++)
                {
                    groupMembers.Add(new TreeMember(members[m], ProcessGroupReason.SameExecutable, indexByKey[members[m].Key]));
                }

                appItems.Add(new ViewItem
                {
                    SortView = new ProcessRowView(aggregate),
                    FirstIndex = firstIndex,
                    IsGroup = true,
                    Aggregate = aggregate,
                    Key = key,
                    IconKey = members[0].Key,
                    Members = groupMembers,
                    IsWindowApp = true,
                });
            }
        }

        return EmitItems(appItems, backgroundItems, windowsItems, sort, collapsedGroups, searching, partitionMode);
    }

    private static ProcessViewRow SectionHeader(string label, string key, int count)
    {
        var row = new ProcessRow(
            new ProcessKey(0, key.GetHashCode(StringComparison.Ordinal)),
            label,
            string.Empty,
            null,
            null,
            null,
            null,
            null,
            null,
            GroupName: label);
        return new ProcessViewRow(ProcessViewRowKind.SectionHeader, row, 0, count, true, key);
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
        bool all32Bit = members.Count > 0;
        for (int i = 0; i < members.Count; i++)
        {
            ProcessRowView m = members[i];
            cpu = AddNullable(cpu, m.CpuPercent);
            memory = AddNullable(memory, m.MemoryBytes);
            disk = AddNullable(disk, m.DiskBytesPerSecond);
            network = AddNullable(network, m.NetworkMbps);
            gpu = AddNullable(gpu, m.GpuPercent);
            all32Bit &= m.Is32Bit;
            if (m.Power is { } level && (power is null || level > power.Value))
            {
                power = level;
            }
        }

        // Task Manager shows the primary window process status on the group row; the (N)
        // suffix already carries the member count next to the name.
        string status = members.Count > 0 ? members[0].Status : "正在运行";
        (string displayName, string? path) = ResolveFlatGroupIdentity(groupName, members);
        return new ProcessRow(
            new ProcessKey(0, 0),
            groupName,
            status,
            cpu,
            memory,
            disk,
            network,
            gpu,
            power,
            Path: path,
            GroupName: groupName,
            Flags: all32Bit ? ProcessFlags.Is32Bit : ProcessFlags.None,
            DisplayName: displayName,
            ApplicationName: displayName);
    }

    private static string? PickApplicationName(ProcessRowView row)
    {
        if (!string.IsNullOrWhiteSpace(row.ApplicationName))
        {
            return row.ApplicationName;
        }

        return string.IsNullOrWhiteSpace(row.DisplayName) ? null : row.DisplayName;
    }

    private static string FallbackGroupTitle(ProcessRowView primary, string groupName)
    {
        string fallback = Grouping.NameFor(primary.Name, primary.Path);
        return string.IsNullOrWhiteSpace(fallback) ? groupName : fallback;
    }

    private static ProcessRow WithApplicationTitle(ProcessRowView row, string groupName)
    {
        string title = PickApplicationName(row) ?? FallbackGroupTitle(row, groupName);
        return row.ToRow() with
        {
            Name = groupName,
            GroupName = groupName,
            DisplayName = title,
            ApplicationName = title,
        };
    }

    private static bool SameExecutableIdentity(ProcessRowView left, ProcessRowView right) =>
        string.Equals(GroupKeyOf(left), GroupKeyOf(right), StringComparison.OrdinalIgnoreCase);

    private static (string DisplayName, string? Path) ResolveTreeGroupIdentity(TreeGroup group, List<TreeMember> members)
    {
        ProcessRowView primary = group.Root;
        string? displayName = PickApplicationName(primary);
        string? path = string.IsNullOrWhiteSpace(primary.Path) ? null : primary.Path;

        // Main-process metadata can arrive a tick after helper processes. Fill only from members
        // that share the root executable identity and never adopt a role from another helper exe
        // (for example magpie-bun.exe's "Bun" or a renderer's "页面渲染器").
        if (string.IsNullOrEmpty(displayName))
        {
            for (int i = 0; i < members.Count; i++)
            {
                ProcessRowView candidate = members[i].Row;
                if (SameExecutableIdentity(primary, candidate) && !string.IsNullOrWhiteSpace(candidate.ApplicationName))
                {
                    displayName = candidate.ApplicationName;
                    break;
                }
            }
        }

        if (string.IsNullOrEmpty(path))
        {
            for (int i = 0; i < members.Count; i++)
            {
                ProcessRowView candidate = members[i].Row;
                if (SameExecutableIdentity(primary, candidate) && !string.IsNullOrWhiteSpace(candidate.Path))
                {
                    path = candidate.Path;
                    break;
                }
            }
        }

        if (string.IsNullOrEmpty(displayName))
        {
            for (int i = 0; i < members.Count; i++)
            {
                TreeMember candidate = members[i];
                if (SameExecutableIdentity(primary, candidate.Row)
                    && candidate.Reason is ProcessGroupReason.MainWindow or ProcessGroupReason.GroupRoot
                    && !string.IsNullOrWhiteSpace(candidate.Row.DisplayName))
                {
                    displayName = candidate.Row.DisplayName;
                    break;
                }
            }
        }

        return (displayName ?? FallbackGroupTitle(primary, group.Key), path);
    }

    private static (string DisplayName, string? Path) ResolveFlatGroupIdentity(string groupName, List<ProcessRowView> members)
    {
        ProcessRowView primary = members[0];
        for (int i = 0; i < members.Count; i++)
        {
            if (members[i].HasVisibleWindow)
            {
                primary = members[i];
                break;
            }
        }

        string? displayName = PickApplicationName(primary);
        string? path = string.IsNullOrWhiteSpace(primary.Path) ? null : primary.Path;

        if (string.IsNullOrEmpty(displayName))
        {
            for (int i = 0; i < members.Count; i++)
            {
                ProcessRowView candidate = members[i];
                if (SameExecutableIdentity(primary, candidate) && !string.IsNullOrWhiteSpace(candidate.ApplicationName))
                {
                    displayName = candidate.ApplicationName;
                    break;
                }
            }
        }

        if (string.IsNullOrEmpty(path))
        {
            for (int i = 0; i < members.Count; i++)
            {
                ProcessRowView candidate = members[i];
                if (SameExecutableIdentity(primary, candidate) && !string.IsNullOrWhiteSpace(candidate.Path))
                {
                    path = candidate.Path;
                    break;
                }
            }
        }

        return (displayName ?? FallbackGroupTitle(primary, groupName), path);
    }

    private static double? AddNullable(double? sum, double? value)
    {
        if (value is null)
        {
            return sum;
        }

        return (sum ?? 0d) + value.Value;
    }

    public readonly record struct ProcessGroupMembership(string GroupName, ProcessGroupReason Reason, uint RootPid);

    public readonly record struct ProcessGroupMember(ProcessRowView Row, ProcessGroupReason Reason);

    private readonly record struct TreeMember(ProcessRowView Row, ProcessGroupReason Reason, int Index);

    private readonly record struct SingleRowInfo(ProcessRowView Row, int Index);

    private sealed class ViewItem
    {
        public ProcessRowView SortView { get; init; }

        public int FirstIndex { get; init; }

        public bool IsGroup { get; init; }

        public ProcessRow Aggregate { get; init; } = null!;

        public string Key { get; init; } = string.Empty;

        public ProcessKey IconKey { get; init; }

        public List<TreeMember> Members { get; init; } = [];

        public ProcessRowView Single { get; init; }

        public bool IsWindowApp { get; init; }

        public bool IsWindows { get; init; }
    }

    private sealed class TreeGroup
    {
        public string Key { get; init; } = string.Empty;

        public ProcessRowView Root { get; init; }

        public bool IsWindowApp { get; init; }

        public int FirstIndex { get; set; } = int.MaxValue;

        public List<TreeMember> Members { get; } = [];
    }

    private sealed class TreeGroupingModel
    {
        public List<TreeGroup> Groups { get; } = [];

        public List<SingleRowInfo> Singles { get; } = [];

        public Dictionary<ProcessKey, (TreeGroup Group, ProcessGroupReason Reason)> Membership { get; } = [];
    }

    /// <summary>Compatibility overload for unit tests/synthetic <see cref="ProcessRow"/> arrays.</summary>
    public static ProcessGroupMembership? FindGroupMembership(
        IReadOnlyList<ProcessRow> rows,
        ProcessGroupingMode groupingMode,
        ProcessKey key)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return FindGroupMembership(Wrap(rows), groupingMode, key);
    }

    /// <summary>Finds the application group and attribution reason for a process under the selected grouping rule.</summary>
    public static ProcessGroupMembership? FindGroupMembership(
        IReadOnlyList<ProcessRowView> rows,
        ProcessGroupingMode groupingMode,
        ProcessKey key)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (groupingMode == ProcessGroupingMode.ExecutableName)
        {
            ProcessRowView? target = null;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Key.Equals(key))
                {
                    target = rows[i];
                    break;
                }
            }

            if (target is not { } row || IsWindowsProcess(row))
            {
                return null;
            }

            string groupKey = GroupKeyOf(row);
            bool groupHasWindow = false;
            uint rootPid = row.Pid;
            for (int i = 0; i < rows.Count; i++)
            {
                ProcessRowView candidate = rows[i];
                if (!string.Equals(GroupKeyOf(candidate), groupKey, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (candidate.HasVisibleWindow)
                {
                    groupHasWindow = true;
                    rootPid = candidate.Pid;
                    break;
                }
            }

            if (!row.HasVisibleWindow && !groupHasWindow)
            {
                return null;
            }

            return new ProcessGroupMembership(
                groupKey,
                row.HasVisibleWindow ? ProcessGroupReason.MainWindow : ProcessGroupReason.SameExecutable,
                rootPid);
        }

        TreeGroupingModel model = BuildTreeGrouping(rows);
        if (model.Membership.TryGetValue(key, out (TreeGroup Group, ProcessGroupReason Reason) info))
        {
            return new ProcessGroupMembership(info.Group.Key, info.Reason, info.Group.Root.Pid);
        }

        return null;
    }

    /// <summary>Compatibility overload for unit tests/synthetic <see cref="ProcessRow"/> arrays.</summary>
    public static IReadOnlyList<ProcessGroupMember> GetGroupMembers(
        IReadOnlyList<ProcessRow> rows,
        ProcessGroupingMode groupingMode,
        string groupKey)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return GetGroupMembers(Wrap(rows), groupingMode, groupKey);
    }

    /// <summary>Returns the full member list (even when collapsed) for a group header context menu/copy action.</summary>
    public static IReadOnlyList<ProcessGroupMember> GetGroupMembers(
        IReadOnlyList<ProcessRowView> rows,
        ProcessGroupingMode groupingMode,
        string groupKey)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var result = new List<ProcessGroupMember>();
        if (groupingMode == ProcessGroupingMode.ExecutableName)
        {
            bool groupHasWindow = false;
            for (int i = 0; i < rows.Count; i++)
            {
                if (string.Equals(GroupKeyOf(rows[i]), groupKey, StringComparison.OrdinalIgnoreCase) && rows[i].HasVisibleWindow)
                {
                    groupHasWindow = true;
                    break;
                }
            }

            if (!groupHasWindow)
            {
                return result;
            }

            for (int i = 0; i < rows.Count; i++)
            {
                ProcessRowView row = rows[i];
                if (!string.Equals(GroupKeyOf(row), groupKey, StringComparison.OrdinalIgnoreCase) || IsWindowsProcess(row))
                {
                    continue;
                }

                if (row.HasVisibleWindow || groupHasWindow)
                {
                    result.Add(new ProcessGroupMember(
                        row,
                        row.HasVisibleWindow ? ProcessGroupReason.MainWindow : ProcessGroupReason.SameExecutable));
                }
            }

            return result;
        }

        TreeGroupingModel model = BuildTreeGrouping(rows);
        for (int g = 0; g < model.Groups.Count; g++)
        {
            TreeGroup group = model.Groups[g];
            if (!string.Equals(group.Key, groupKey, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            for (int m = 0; m < group.Members.Count; m++)
            {
                TreeMember member = group.Members[m];
                result.Add(new ProcessGroupMember(member.Row, member.Reason));
            }

            break;
        }

        return result;
    }

    private static ProcessViewRow[] BuildAppIdentityTreeView(
        IReadOnlyList<ProcessRowView> rows,
        string? search,
        ProcessSort sort,
        IReadOnlySet<string>? collapsedGroups,
        ProcessPartitionMode partitionMode)
    {
        TreeGroupingModel model = BuildTreeGrouping(rows);
        string? query = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        var appItems = new List<ViewItem>();
        var backgroundItems = new List<ViewItem>();
        var windowsItems = new List<ViewItem>();
        for (int g = 0; g < model.Groups.Count; g++)
        {
            TreeGroup group = model.Groups[g];
            List<TreeMember> members;
            if (query is not null)
            {
                bool whole = group.Key.Contains(query, StringComparison.OrdinalIgnoreCase) || Matches(group.Root, query);
                if (whole)
                {
                    members = [.. group.Members];
                }
                else
                {
                    members = [];
                    for (int m = 0; m < group.Members.Count; m++)
                    {
                        TreeMember member = group.Members[m];
                        if (Matches(member.Row, query))
                        {
                            members.Add(member);
                        }
                    }
                }

                if (members.Count == 0)
                {
                    continue;
                }
            }
            else
            {
                members = [.. group.Members];
            }

            SortTreeMembers(members, sort);

            if (group.IsWindowApp && group.Members.Count == 1)
            {
                TreeMember only = members[0];
                ProcessRow display = WithApplicationTitle(only.Row, group.Key);
                var singleView = new ProcessRowView(display);
                appItems.Add(new ViewItem
                {
                    SortView = singleView,
                    FirstIndex = only.Index,
                    IsGroup = false,
                    Aggregate = display,
                    Single = singleView,
                    Key = group.Key,
                    IsWindowApp = true,
                });
                continue;
            }

            ProcessRowView statusRow = PickStatusRow(group, members);
            ProcessRow aggregate = AggregateTree(group, members, statusRow);
            int firstIndex = int.MaxValue;
            for (int m = 0; m < members.Count; m++)
            {
                if (members[m].Index < firstIndex)
                {
                    firstIndex = members[m].Index;
                }
            }

            var item = new ViewItem
            {
                SortView = new ProcessRowView(aggregate),
                FirstIndex = firstIndex,
                IsGroup = true,
                Aggregate = aggregate,
                Key = group.Key,
                IconKey = PickIconKey(group, members),
                Members = members,
                IsWindowApp = group.IsWindowApp,
            };
            if (group.IsWindowApp)
            {
                appItems.Add(item);
            }
            else if (IsWindowsProcess(group.Root))
            {
                windowsItems.Add(item);
            }
            else
            {
                backgroundItems.Add(item);
            }
        }

        for (int s = 0; s < model.Singles.Count; s++)
        {
            SingleRowInfo single = model.Singles[s];
            if (query is not null && !Matches(single.Row, query))
            {
                continue;
            }

            bool isWindows = IsWindowsProcess(single.Row);
            ViewItem item = SingleViewItem(single.Row, single.Index, isWindows);
            if (isWindows)
            {
                windowsItems.Add(item);
            }
            else
            {
                backgroundItems.Add(item);
            }
        }

        return EmitItems(appItems, backgroundItems, windowsItems, sort, collapsedGroups, query is not null, partitionMode);
    }

    private static void SortTreeMembers(List<TreeMember> members, ProcessSort sort)
    {
        if (members.Count < 2)
        {
            return;
        }

        TreeMember[] array = members.ToArray();
        int[] indices = new int[array.Length];
        for (int i = 0; i < indices.Length; i++)
        {
            indices[i] = i;
        }

        Array.Sort(indices, (a, b) => Compare(array[a].Row, array[b].Row, sort, array[a].Index, array[b].Index));
        members.Clear();
        for (int i = 0; i < indices.Length; i++)
        {
            members.Add(array[indices[i]]);
        }
    }

    private static ProcessRowView PickStatusRow(TreeGroup group, List<TreeMember> members)
    {
        for (int m = 0; m < members.Count; m++)
        {
            if (members[m].Row.Key.Equals(group.Root.Key))
            {
                return members[m].Row;
            }
        }

        for (int m = 0; m < members.Count; m++)
        {
            if (members[m].Row.HasVisibleWindow)
            {
                return members[m].Row;
            }
        }

        return members.Count > 0 ? members[0].Row : group.Root;
    }

    private static ProcessKey PickIconKey(TreeGroup group, List<TreeMember> members)
    {
        for (int m = 0; m < members.Count; m++)
        {
            if (members[m].Row.Key.Equals(group.Root.Key))
            {
                return members[m].Row.Key;
            }
        }

        for (int m = 0; m < members.Count; m++)
        {
            if (members[m].Row.HasVisibleWindow)
            {
                return members[m].Row.Key;
            }
        }

        return members.Count > 0 ? members[0].Row.Key : group.Root.Key;
    }

    private static ProcessRow AggregateTree(TreeGroup group, List<TreeMember> members, ProcessRowView statusRow)
    {
        double? cpu = null;
        double? memory = null;
        double? disk = null;
        double? network = null;
        double? gpu = null;
        ProcessPowerLevel? power = null;
        bool all32Bit = members.Count > 0;
        for (int i = 0; i < members.Count; i++)
        {
            ProcessRowView m = members[i].Row;
            cpu = AddNullable(cpu, m.CpuPercent);
            memory = AddNullable(memory, m.MemoryBytes);
            disk = AddNullable(disk, m.DiskBytesPerSecond);
            network = AddNullable(network, m.NetworkMbps);
            gpu = AddNullable(gpu, m.GpuPercent);
            all32Bit &= m.Is32Bit;
            if (m.Power is { } level && (power is null || level > power.Value))
            {
                power = level;
            }
        }

        string groupName = group.Key;
        (string displayName, string? path) = ResolveTreeGroupIdentity(group, members);
        return new ProcessRow(
            new ProcessKey(0, 0),
            groupName,
            statusRow.Status,
            cpu,
            memory,
            disk,
            network,
            gpu,
            power,
            Path: path,
            GroupName: groupName,
            Flags: all32Bit ? ProcessFlags.Is32Bit : ProcessFlags.None,
            DisplayName: displayName,
            ApplicationName: displayName);
    }

    private static ViewItem SingleViewItem(ProcessRowView row, int index, bool isWindows) => new()
    {
        SortView = row,
        FirstIndex = index,
        IsGroup = false,
        Single = row,
        Key = GroupKeyOf(row),
        IsWindows = isWindows,
    };

    private static ProcessViewRow[] EmitItems(
        List<ViewItem> appItems,
        List<ViewItem> backgroundItems,
        List<ViewItem> windowsItems,
        ProcessSort sort,
        IReadOnlySet<string>? collapsedGroups,
        bool searching,
        ProcessPartitionMode partitionMode)
    {
        var result = new List<ProcessViewRow>(appItems.Count + backgroundItems.Count + windowsItems.Count + 8);
        if (partitionMode == ProcessPartitionMode.Unified)
        {
            var all = new List<ViewItem>(appItems.Count + backgroundItems.Count + windowsItems.Count);
            all.AddRange(appItems);
            all.AddRange(backgroundItems);
            all.AddRange(windowsItems);
            SortViewItems(all, sort);
            AppendViewItems(all, result, collapsedGroups, searching);
            return result.ToArray();
        }

        SortViewItems(appItems, sort);
        if (appItems.Count > 0)
        {
            result.Add(SectionHeader("应用", "section:apps", appItems.Count));
            AppendViewItems(appItems, result, collapsedGroups, searching);
        }

        SortViewItems(backgroundItems, sort);
        if (backgroundItems.Count > 0)
        {
            result.Add(SectionHeader("后台进程", "section:background", backgroundItems.Count));
            AppendViewItems(backgroundItems, result, collapsedGroups, searching);
        }

        SortViewItems(windowsItems, sort);
        if (windowsItems.Count > 0)
        {
            result.Add(SectionHeader("Windows 进程", "section:windows", windowsItems.Count));
            AppendViewItems(windowsItems, result, collapsedGroups, searching);
        }

        return result.ToArray();
    }

    private static void SortViewItems(List<ViewItem> items, ProcessSort sort)
    {
        if (items.Count < 2)
        {
            return;
        }

        int[] indices = new int[items.Count];
        for (int i = 0; i < indices.Length; i++)
        {
            indices[i] = i;
        }

        Array.Sort(indices, (a, b) => Compare(items[a].SortView, items[b].SortView, sort, items[a].FirstIndex, items[b].FirstIndex));
        var copy = new ViewItem[items.Count];
        for (int i = 0; i < indices.Length; i++)
        {
            copy[i] = items[indices[i]];
        }

        items.Clear();
        items.AddRange(copy);
    }

    private static void AppendViewItems(
        List<ViewItem> items,
        List<ProcessViewRow> result,
        IReadOnlySet<string>? collapsedGroups,
        bool searching)
    {
        for (int i = 0; i < items.Count; i++)
        {
            ViewItem item = items[i];
            if (!item.IsGroup)
            {
                result.Add(new ProcessViewRow(ProcessViewRowKind.Process, item.Single, 0, 0, true, GroupKeyOf(item.Single)));
                continue;
            }

            string key = item.Key;
            bool expanded = searching || collapsedGroups is null || !collapsedGroups.Contains(key);
            result.Add(new ProcessViewRow(ProcessViewRowKind.GroupHeader, item.Aggregate, 0, item.Members.Count, expanded, key, item.IconKey));
            if (!expanded)
            {
                continue;
            }

            for (int m = 0; m < item.Members.Count; m++)
            {
                TreeMember member = item.Members[m];
                result.Add(new ProcessViewRow(ProcessViewRowKind.Process, member.Row, 1, 0, true, key, default, member.Reason));
            }
        }
    }

    private static bool IsSystemHostName(string name)
    {
        if (s_windowsProcessNames.Contains(name))
        {
            return true;
        }

        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return s_windowsProcessNames.Contains(name[..^4]);
        }

        return s_windowsProcessNames.Contains(name + ".exe");
    }

    private static bool IsShellBoundaryRoot(ProcessRowView row) =>
        row.Name.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)
        || row.Name.Equals("explorer", StringComparison.OrdinalIgnoreCase);

    private static bool IsValidParentLink(ProcessRowView parent, ProcessRowView child)
    {
        return parent.StartTimeUtc is not { } parentStart
            || child.StartTimeUtc is not { } childStart
            || parentStart <= childStart;
    }

    private static string AllocateTreeGroupKey(Dictionary<string, TreeGroup> groupsByKey, string baseKey, uint rootPid)
    {
        if (!groupsByKey.ContainsKey(baseKey))
        {
            return baseKey;
        }

        string candidate = baseKey + " (" + rootPid.ToString(CultureInfo.InvariantCulture) + ")";
        if (!groupsByKey.ContainsKey(candidate))
        {
            return candidate;
        }

        for (int suffix = 2; ; suffix++)
        {
            string next = candidate + " #" + suffix.ToString(CultureInfo.InvariantCulture);
            if (!groupsByKey.ContainsKey(next))
            {
                return next;
            }
        }
    }

    private static TreeGroupingModel BuildTreeGrouping(IReadOnlyList<ProcessRowView> rows)
    {
        int count = rows.Count;
        var model = new TreeGroupingModel();
        var byPid = new Dictionary<uint, ProcessRowView>(count);
        var indexByKey = new Dictionary<ProcessKey, int>(count);
        for (int i = 0; i < count; i++)
        {
            byPid[rows[i].Key.Pid] = rows[i];
            indexByKey[rows[i].Key] = i;
        }

        var childrenByParent = new Dictionary<uint, List<ProcessRowView>>();
        for (int i = 0; i < count; i++)
        {
            ProcessRowView row = rows[i];
            if (row.ParentPid == 0 || row.ParentPid == row.Pid || !byPid.TryGetValue(row.ParentPid, out ProcessRowView parent))
            {
                continue;
            }

            if (!IsValidParentLink(parent, row))
            {
                continue;
            }

            if (!childrenByParent.TryGetValue(row.ParentPid, out List<ProcessRowView>? children))
            {
                children = [];
                childrenByParent.Add(row.ParentPid, children);
            }

            children.Add(row);
        }

        var consumed = new HashSet<ProcessKey>(count);
        var groupsByKey = new Dictionary<string, TreeGroup>(StringComparer.OrdinalIgnoreCase);

        void AddMember(TreeGroup group, ProcessRowView row, ProcessGroupReason reason, int index)
        {
            if (!consumed.Add(row.Key))
            {
                return;
            }

            group.Members.Add(new TreeMember(row, reason, index));
            if (index < group.FirstIndex)
            {
                group.FirstIndex = index;
            }

            model.Membership[row.Key] = (group, reason);
        }

        void Traverse(TreeGroup group, uint parentPid, HashSet<ProcessKey> seen, bool boundary)
        {
            if (!childrenByParent.TryGetValue(parentPid, out List<ProcessRowView>? children))
            {
                return;
            }

            for (int i = 0; i < children.Count; i++)
            {
                ProcessRowView child = children[i];
                if (!seen.Add(child.Key) || IsSystemHostName(child.Name))
                {
                    continue;
                }

                bool sameKey = string.Equals(GroupKeyOf(child), group.Key, StringComparison.OrdinalIgnoreCase);
                if (child.HasVisibleWindow && !sameKey)
                {
                    // A child that owns an independent visible window is its own application entry.
                    continue;
                }

                if (boundary && !sameKey)
                {
                    // The shell (Explorer) must not swallow apps launched from it.
                    continue;
                }

                if (model.Membership.TryGetValue(child.Key, out (TreeGroup Group, ProcessGroupReason Reason) existing))
                {
                    if (ReferenceEquals(existing.Group, group))
                    {
                        Traverse(group, child.Pid, seen, boundary);
                    }

                    continue;
                }

                if (consumed.Contains(child.Key))
                {
                    continue;
                }

                ProcessGroupReason reason = sameKey ? ProcessGroupReason.SameExecutable : ProcessGroupReason.ChildProcess;
                AddMember(group, child, reason, indexByKey[child.Key]);
                Traverse(group, child.Pid, seen, boundary);
            }
        }

        bool HasAncestorInOtherGroup(ProcessRowView row, TreeGroup group)
        {
            ProcessRowView current = row;
            uint parentPid = current.ParentPid;
            var chain = new HashSet<uint>();
            while (parentPid != 0 && parentPid != current.Pid && chain.Add(parentPid)
                && byPid.TryGetValue(parentPid, out ProcessRowView parent)
                && IsValidParentLink(parent, current))
            {
                if (IsSystemHostName(parent.Name))
                {
                    return false;
                }

                if (model.Membership.TryGetValue(parent.Key, out (TreeGroup Group, ProcessGroupReason Reason) info))
                {
                    if (!ReferenceEquals(info.Group, group))
                    {
                        // Explorer is only a launcher boundary; other apps' descendants stay with their tree.
                        return !IsShellBoundaryRoot(info.Group.Root);
                    }

                    return false;
                }

                current = parent;
                parentPid = parent.ParentPid;
            }

            return false;
        }

        // 1. Visible-window roots establish foreground app groups by application identity.
        for (int i = 0; i < count; i++)
        {
            ProcessRowView row = rows[i];
            if (!row.HasVisibleWindow || IsSystemHostName(row.Name))
            {
                continue;
            }

            string key = GroupKeyOf(row);
            if (!groupsByKey.TryGetValue(key, out TreeGroup? group))
            {
                group = new TreeGroup { Key = key, Root = row, IsWindowApp = true, FirstIndex = i };
                groupsByKey.Add(key, group);
                model.Groups.Add(group);
            }

            AddMember(group, row, ProcessGroupReason.MainWindow, i);
        }

        // 2. Walk each foreground group's process tree once; roots are visited before orphan absorption
        //    so the result never depends on snapshot row order.
        int foregroundGroupCount = model.Groups.Count;
        var seenByGroup = new Dictionary<TreeGroup, HashSet<ProcessKey>>(foregroundGroupCount);
        for (int g = 0; g < foregroundGroupCount; g++)
        {
            TreeGroup group = model.Groups[g];
            var seen = new HashSet<ProcessKey>();
            bool boundary = IsShellBoundaryRoot(group.Root);
            var roots = new List<ProcessRowView>(group.Members.Count);
            for (int m = 0; m < group.Members.Count; m++)
            {
                ProcessRowView root = group.Members[m].Row;
                roots.Add(root);
                seen.Add(root.Key);
            }

            for (int r = 0; r < roots.Count; r++)
            {
                Traverse(group, roots[r].Pid, seen, boundary);
            }

            seenByGroup.Add(group, seen);
        }

        // 3. Attach remaining same-identity processes to foreground groups unless their tree belongs
        //    to another application or they own an independent window (already handled above).
        for (int i = 0; i < count; i++)
        {
            ProcessRowView row = rows[i];
            if (consumed.Contains(row.Key) || IsSystemHostName(row.Name) || row.HasVisibleWindow)
            {
                continue;
            }

            if (!groupsByKey.TryGetValue(GroupKeyOf(row), out TreeGroup? group) || !group.IsWindowApp)
            {
                continue;
            }

            if (HasAncestorInOtherGroup(row, group))
            {
                continue;
            }

            AddMember(group, row, ProcessGroupReason.SameExecutable, i);
            HashSet<ProcessKey> seen = seenByGroup[group];
            seen.Add(row.Key);
            Traverse(group, row.Pid, seen, IsShellBoundaryRoot(group.Root));
        }

        // 4. Remaining non-system process trees become background app groups (or individual background rows).
        bool HasUnconsumedAncestor(ProcessRowView row)
        {
            ProcessRowView current = row;
            uint parentPid = current.ParentPid;
            var chain = new HashSet<uint>();
            while (parentPid != 0 && parentPid != current.Pid && chain.Add(parentPid)
                && byPid.TryGetValue(parentPid, out ProcessRowView parent)
                && IsValidParentLink(parent, current))
            {
                if (consumed.Contains(parent.Key) || IsSystemHostName(parent.Name))
                {
                    return false;
                }

                return true;
            }

            return false;
        }

        for (int i = 0; i < count; i++)
        {
            ProcessRowView row = rows[i];
            if (consumed.Contains(row.Key) || IsSystemHostName(row.Name) || row.HasVisibleWindow || HasUnconsumedAncestor(row))
            {
                continue;
            }

            string rootKey = GroupKeyOf(row);
            var tempMembers = new List<TreeMember> { new(row, ProcessGroupReason.GroupRoot, i) };
            var localSeen = new HashSet<ProcessKey> { row.Key };

            void Collect(uint parentPid)
            {
                if (!childrenByParent.TryGetValue(parentPid, out List<ProcessRowView>? children))
                {
                    return;
                }

                for (int c = 0; c < children.Count; c++)
                {
                    ProcessRowView child = children[c];
                    if (!localSeen.Add(child.Key) || IsSystemHostName(child.Name) || consumed.Contains(child.Key) || child.HasVisibleWindow)
                    {
                        continue;
                    }

                    bool sameKey = string.Equals(GroupKeyOf(child), rootKey, StringComparison.OrdinalIgnoreCase);
                    tempMembers.Add(new TreeMember(child, sameKey ? ProcessGroupReason.SameExecutable : ProcessGroupReason.ChildProcess, indexByKey[child.Key]));
                    Collect(child.Pid);
                }
            }

            Collect(row.Pid);
            if (tempMembers.Count >= 2)
            {
                string key = AllocateTreeGroupKey(groupsByKey, rootKey, row.Pid);
                var group = new TreeGroup { Key = key, Root = row, IsWindowApp = false, FirstIndex = i };
                for (int m = 0; m < tempMembers.Count; m++)
                {
                    TreeMember member = tempMembers[m];
                    consumed.Add(member.Row.Key);
                    group.Members.Add(member);
                    if (member.Index < group.FirstIndex)
                    {
                        group.FirstIndex = member.Index;
                    }

                    model.Membership[member.Row.Key] = (group, member.Reason);
                }

                groupsByKey[key] = group;
                model.Groups.Add(group);
            }
            else
            {
                consumed.Add(row.Key);
                model.Singles.Add(new SingleRowInfo(row, i));
            }
        }

        for (int i = 0; i < count; i++)
        {
            ProcessRowView row = rows[i];
            if (consumed.Contains(row.Key))
            {
                continue;
            }

            consumed.Add(row.Key);
            model.Singles.Add(new SingleRowInfo(row, i));
        }

        return model;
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
        || (row.GroupName is not null && row.GroupName.Contains(query, StringComparison.OrdinalIgnoreCase))
        || (row.DisplayName is not null && row.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase))
        || (row.ApplicationName is not null && row.ApplicationName.Contains(query, StringComparison.OrdinalIgnoreCase))
        || (row.UserName is not null && row.UserName.Contains(query, StringComparison.OrdinalIgnoreCase))
        || (row.Publisher is not null && row.Publisher.Contains(query, StringComparison.OrdinalIgnoreCase))
        || (row.GpuEngine is not null && row.GpuEngine.Contains(query, StringComparison.OrdinalIgnoreCase));

    private static int Compare(ProcessRowView a, ProcessRowView b, ProcessSort sort, int ai, int bi)
    {
        return sort.Key switch
        {
            ProcessColumnKey.Name => CompareText(a.DisplayName ?? a.Name, b.DisplayName ?? b.Name, sort.Descending, ai, bi),
            ProcessColumnKey.Status => CompareText(a.Status, b.Status, sort.Descending, ai, bi),
            ProcessColumnKey.Cpu => CompareNumber(a.CpuPercent, b.CpuPercent, sort.Descending, ai, bi),
            ProcessColumnKey.CpuUtility => CompareNumber(a.CpuUtilityPercent, b.CpuUtilityPercent, sort.Descending, ai, bi),
            ProcessColumnKey.Memory => CompareNumber(a.MemoryBytes, b.MemoryBytes, sort.Descending, ai, bi),
            ProcessColumnKey.Disk => CompareNumber(a.DiskBytesPerSecond, b.DiskBytesPerSecond, sort.Descending, ai, bi),
            ProcessColumnKey.Network => CompareNumber(a.NetworkMbps, b.NetworkMbps, sort.Descending, ai, bi),
            ProcessColumnKey.Gpu => CompareNumber(a.GpuPercent, b.GpuPercent, sort.Descending, ai, bi),
            ProcessColumnKey.Power => CompareNumber(a.Power is { } ap ? (int)ap : null, b.Power is { } bp ? (int)bp : null, sort.Descending, ai, bi),
            ProcessColumnKey.Pid => CompareNumber(a.Pid, b.Pid, sort.Descending, ai, bi),
            ProcessColumnKey.UserName => CompareText(a.UserName ?? string.Empty, b.UserName ?? string.Empty, sort.Descending, ai, bi),
            ProcessColumnKey.SessionId => CompareNumber(a.SessionId, b.SessionId, sort.Descending, ai, bi),
            ProcessColumnKey.Priority => CompareNumber((int?)a.PriorityClass, (int?)b.PriorityClass, sort.Descending, ai, bi),
            ProcessColumnKey.Threads => CompareNumber(a.ThreadCount, b.ThreadCount, sort.Descending, ai, bi),
            ProcessColumnKey.Handles => CompareNumber(a.HandleCount, b.HandleCount, sort.Descending, ai, bi),
            ProcessColumnKey.WorkingSet => CompareNumber(a.WorkingSetBytes, b.WorkingSetBytes, sort.Descending, ai, bi),
            ProcessColumnKey.Commit => CompareNumber(a.CommitBytes, b.CommitBytes, sort.Descending, ai, bi),
            ProcessColumnKey.DiskRead => CompareNumber(a.ReadBytesPerSecond, b.ReadBytesPerSecond, sort.Descending, ai, bi),
            ProcessColumnKey.DiskWrite => CompareNumber(a.WriteBytesPerSecond, b.WriteBytesPerSecond, sort.Descending, ai, bi),
            ProcessColumnKey.NetworkSend => CompareNumber(a.NetworkSendBytesPerSecond, b.NetworkSendBytesPerSecond, sort.Descending, ai, bi),
            ProcessColumnKey.NetworkReceive => CompareNumber(a.NetworkReceiveBytesPerSecond, b.NetworkReceiveBytesPerSecond, sort.Descending, ai, bi),
            ProcessColumnKey.GpuEngine => CompareText(a.GpuEngine ?? string.Empty, b.GpuEngine ?? string.Empty, sort.Descending, ai, bi),
            ProcessColumnKey.GpuMemory => CompareNumber(a.GpuDedicatedMemoryBytes, b.GpuDedicatedMemoryBytes, sort.Descending, ai, bi),
            ProcessColumnKey.StartTime => CompareNumber(a.StartTimeUtc?.ToUnixTimeMilliseconds(), b.StartTimeUtc?.ToUnixTimeMilliseconds(), sort.Descending, ai, bi),
            ProcessColumnKey.CommandLine => CompareText(a.CommandLine ?? string.Empty, b.CommandLine ?? string.Empty, sort.Descending, ai, bi),
            ProcessColumnKey.Publisher => CompareText(a.Publisher ?? string.Empty, b.Publisher ?? string.Empty, sort.Descending, ai, bi),
            ProcessColumnKey.Path => CompareText(a.Path ?? string.Empty, b.Path ?? string.Empty, sort.Descending, ai, bi),
            ProcessColumnKey.ParentPid => CompareNumber(a.ParentPid, b.ParentPid, sort.Descending, ai, bi),
            ProcessColumnKey.Signature => CompareText(a.Signature ?? string.Empty, b.Signature ?? string.Empty, sort.Descending, ai, bi),
            _ => ai - bi,
        };
    }

    private static int Compare(ProcessRow a, ProcessRow b, ProcessSort sort, int ai, int bi)
    {
        return sort.Key switch
        {
            ProcessColumnKey.Name => CompareText(a.DisplayName ?? a.Name, b.DisplayName ?? b.Name, sort.Descending, ai, bi),
            ProcessColumnKey.Status => CompareText(a.Status, b.Status, sort.Descending, ai, bi),
            ProcessColumnKey.Cpu => CompareNumber(a.CpuPercent, b.CpuPercent, sort.Descending, ai, bi),
            ProcessColumnKey.CpuUtility => CompareNumber(a.CpuUtilityPercent, b.CpuUtilityPercent, sort.Descending, ai, bi),
            ProcessColumnKey.Memory => CompareNumber(a.MemoryBytes, b.MemoryBytes, sort.Descending, ai, bi),
            ProcessColumnKey.Disk => CompareNumber(a.DiskBytesPerSecond, b.DiskBytesPerSecond, sort.Descending, ai, bi),
            ProcessColumnKey.Network => CompareNumber(a.NetworkMbps, b.NetworkMbps, sort.Descending, ai, bi),
            ProcessColumnKey.Gpu => CompareNumber(a.GpuPercent, b.GpuPercent, sort.Descending, ai, bi),
            ProcessColumnKey.Power => CompareNumber(a.Power is { } ap ? (int)ap : null, b.Power is { } bp ? (int)bp : null, sort.Descending, ai, bi),
            ProcessColumnKey.Pid => CompareNumber(a.Pid, b.Pid, sort.Descending, ai, bi),
            ProcessColumnKey.UserName => CompareText(a.UserName ?? string.Empty, b.UserName ?? string.Empty, sort.Descending, ai, bi),
            ProcessColumnKey.SessionId => CompareNumber(a.SessionId, b.SessionId, sort.Descending, ai, bi),
            ProcessColumnKey.Priority => CompareNumber((int?)a.PriorityClass, (int?)b.PriorityClass, sort.Descending, ai, bi),
            ProcessColumnKey.Threads => CompareNumber(a.ThreadCount, b.ThreadCount, sort.Descending, ai, bi),
            ProcessColumnKey.Handles => CompareNumber(a.HandleCount, b.HandleCount, sort.Descending, ai, bi),
            ProcessColumnKey.WorkingSet => CompareNumber(a.WorkingSetBytes, b.WorkingSetBytes, sort.Descending, ai, bi),
            ProcessColumnKey.Commit => CompareNumber(a.CommitBytes, b.CommitBytes, sort.Descending, ai, bi),
            ProcessColumnKey.DiskRead => CompareNumber(a.ReadBytesPerSecond, b.ReadBytesPerSecond, sort.Descending, ai, bi),
            ProcessColumnKey.DiskWrite => CompareNumber(a.WriteBytesPerSecond, b.WriteBytesPerSecond, sort.Descending, ai, bi),
            ProcessColumnKey.NetworkSend => CompareNumber(a.NetworkSendBytesPerSecond, b.NetworkSendBytesPerSecond, sort.Descending, ai, bi),
            ProcessColumnKey.NetworkReceive => CompareNumber(a.NetworkReceiveBytesPerSecond, b.NetworkReceiveBytesPerSecond, sort.Descending, ai, bi),
            ProcessColumnKey.GpuEngine => CompareText(a.GpuEngine ?? string.Empty, b.GpuEngine ?? string.Empty, sort.Descending, ai, bi),
            ProcessColumnKey.GpuMemory => CompareNumber(a.GpuDedicatedMemoryBytes, b.GpuDedicatedMemoryBytes, sort.Descending, ai, bi),
            ProcessColumnKey.StartTime => CompareNumber(a.StartTimeUtc?.ToUnixTimeMilliseconds(), b.StartTimeUtc?.ToUnixTimeMilliseconds(), sort.Descending, ai, bi),
            ProcessColumnKey.CommandLine => CompareText(a.CommandLine ?? string.Empty, b.CommandLine ?? string.Empty, sort.Descending, ai, bi),
            ProcessColumnKey.Publisher => CompareText(a.Publisher ?? string.Empty, b.Publisher ?? string.Empty, sort.Descending, ai, bi),
            ProcessColumnKey.Path => CompareText(a.Path ?? string.Empty, b.Path ?? string.Empty, sort.Descending, ai, bi),
            ProcessColumnKey.ParentPid => CompareNumber(a.ParentPid, b.ParentPid, sort.Descending, ai, bi),
            ProcessColumnKey.Signature => CompareText(a.Signature ?? string.Empty, b.Signature ?? string.Empty, sort.Descending, ai, bi),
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
