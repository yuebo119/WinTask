using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using WinTask.Domain;

namespace WinTask.Engine;

public enum ProcessViewRowKind
{
    Process = 0,
    GroupHeader = 1,
    SectionHeader = 2,
}

/// <summary>Field that caused a row or group to match the active search query.</summary>
public enum ProcessSearchMatchField
{
    None = 0,
    Name = 1,
    Status = 2,
    Pid = 3,
    Path = 4,
    CommandLine = 5,
    UserName = 6,
    Publisher = 7,
    GpuEngine = 8,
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

    /// <summary>Which search field matched this row; <see cref="ProcessSearchMatchField.None"/> when no search is active or the row is only group context.</summary>
    public ProcessSearchMatchField SearchMatchField { get; init; }

    /// <summary>Process row that supplied the matched value. Group headers point at the group root or primary member.</summary>
    public ProcessRowView SearchMatchSource { get; init; }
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
        ProcessPartitionMode partitionMode = ProcessPartitionMode.Sections,
        IReadOnlySet<string>? expandedGroups = null,
        IReadOnlySet<ProcessKey>? expandedProcesses = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        string? query = NormalizeQuery(search);
        if (mode == ProcessViewMode.Apps && groupingMode == ProcessGroupingMode.AppIdentityTree)
        {
            return BuildAppIdentityTreeView(rows, query, sort, collapsedGroups, expandedGroups, groupingMode, partitionMode);
        }

        List<ProcessRowView> filtered = Filter(rows, query);
        if (filtered.Count == 0)
        {
            return [];
        }

        return mode switch
        {
            ProcessViewMode.Apps => BuildAppsView(filtered, query, sort, collapsedGroups, expandedGroups, groupingMode, partitionMode),
            ProcessViewMode.Tree => BuildTreeView(filtered, sort, collapsedProcesses, expandedProcesses, groupingMode, query),
            _ => BuildListView(filtered, sort, groupingMode, query),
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
        ProcessPartitionMode partitionMode = ProcessPartitionMode.Sections,
        IReadOnlySet<string>? expandedGroups = null,
        IReadOnlySet<ProcessKey>? expandedProcesses = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return BuildView(Wrap(rows), search, sort, mode, collapsedGroups, collapsedProcesses, groupingMode, partitionMode, expandedGroups, expandedProcesses);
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

    private static ProcessViewRow[] BuildListView(List<ProcessRowView> rows, ProcessSort sort, ProcessGroupingMode groupingMode, string? query)
    {
        SortRows(rows, sort);
        var result = new ProcessViewRow[rows.Count];
        for (int i = 0; i < rows.Count; i++)
        {
            ProcessRowView row = rows[i];
            result[i] = new ProcessViewRow(ProcessViewRowKind.Process, row, 0, 0, true, GroupKeyOf(row, groupingMode))
            {
                SearchMatchField = query is null ? ProcessSearchMatchField.None : MatchField(row, query),
                SearchMatchSource = row,
            };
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
        string? query,
        ProcessSort sort,
        IReadOnlySet<string>? collapsedGroups,
        IReadOnlySet<string>? expandedGroups,
        ProcessGroupingMode groupingMode,
        ProcessPartitionMode partitionMode)
    {
        bool searching = query is not null;
        // First pass: determine which executable groups own a visible top-level window.
        var groupHasWindow = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < rows.Count; i++)
        {
            ProcessRowView row = rows[i];
            string key = GroupKeyOf(row, groupingMode);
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
            string key = GroupKeyOf(row, groupingMode);
            bool isWindows = IsWindowsProcess(row);
            bool isApp = !isWindows && (row.HasVisibleWindow || (groupHasWindow.TryGetValue(key, out bool hasWindow) && hasWindow));
            if (isWindows)
            {
                windowsItems.Add(SingleViewItem(row, i, isWindows: true, groupingMode, query));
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
                backgroundItems.Add(SingleViewItem(row, i, isWindows: false, groupingMode, query));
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
                    SearchMatch = query is null ? ProcessSearchMatchField.None : MatchField(member, query),
                    SearchMatchSource = member,
                });
            }
            else
            {
                ProcessRow aggregate = Aggregate(key, members);
                var groupMembers = new List<TreeMember>(members.Count);
                for (int m = 0; m < members.Count; m++)
                {
                    ProcessSearchMatchField memberMatch = query is null ? ProcessSearchMatchField.None : MatchField(members[m], query);
                    groupMembers.Add(new TreeMember(members[m], ProcessGroupReason.SameExecutable, indexByKey[members[m].Key])
                    {
                        SearchMatch = memberMatch,
                    });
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

        return EmitItems(appItems, backgroundItems, windowsItems, sort, collapsedGroups, expandedGroups, searching, groupingMode, partitionMode);
    }

    private static ProcessViewRow SectionHeader(string label, string key, List<ViewItem> items, bool expanded)
    {
        double? cpu = null;
        double? cpuUtility = null;
        double? memory = null;
        double? disk = null;
        double? network = null;
        double? gpu = null;
        ProcessPowerLevel? power = null;
        for (int i = 0; i < items.Count; i++)
        {
            ViewItem item = items[i];
            ProcessRowView row = item.Aggregate is not null ? new ProcessRowView(item.Aggregate) : item.Single;
            cpu = AddNullable(cpu, row.CpuPercent);
            cpuUtility = AddNullable(cpuUtility, row.CpuUtilityPercent);
            memory = AddNullable(memory, row.MemoryBytes);
            disk = AddNullable(disk, row.DiskBytesPerSecond);
            network = AddNullable(network, row.NetworkMbps);
            gpu = AddNullable(gpu, row.GpuPercent);
            if (row.Power is { } level && (power is null || level > power.Value))
            {
                power = level;
            }
        }

        var aggregate = new ProcessRow(
            new ProcessKey(0, key.GetHashCode(StringComparison.Ordinal)),
            label,
            string.Empty,
            cpu,
            memory,
            disk,
            network,
            gpu,
            power,
            GroupName: label,
            CpuUtilityPercent: cpuUtility);
        return new ProcessViewRow(ProcessViewRowKind.SectionHeader, aggregate, 0, items.Count, expanded, key);
    }

    private static ProcessViewRow[] BuildTreeView(
        List<ProcessRowView> rows,
        ProcessSort sort,
        IReadOnlySet<ProcessKey>? collapsedProcesses,
        IReadOnlySet<ProcessKey>? expandedProcesses,
        ProcessGroupingMode groupingMode,
        string? query)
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
            VisitTree(roots[i], 0, childrenByParent, collapsedProcesses, expandedProcesses, groupingMode, visited, result, query);
        }

        // Cycles or detached sub-graphs not reachable from roots are still shown at depth 0.
        for (int i = 0; i < rows.Count; i++)
        {
            ProcessRowView row = rows[i];
            if (!visited.Contains(row.Key))
            {
                VisitTree(row, 0, childrenByParent, collapsedProcesses, expandedProcesses, groupingMode, visited, result, query);
            }
        }

        return result.ToArray();
    }

    private static void VisitTree(
        ProcessRowView row,
        int depth,
        Dictionary<uint, List<ProcessRowView>> childrenByParent,
        IReadOnlySet<ProcessKey>? collapsedProcesses,
        IReadOnlySet<ProcessKey>? expandedProcesses,
        ProcessGroupingMode groupingMode,
        HashSet<ProcessKey> visited,
        List<ProcessViewRow> output,
        string? query)
    {
        if (!visited.Add(row.Key))
        {
            return;
        }

        bool hasChildren = childrenByParent.TryGetValue(row.Key.Pid, out List<ProcessRowView>? children) && children.Count > 0;
        bool expanded = query is not null || (expandedProcesses is not null
            ? expandedProcesses.Contains(row.Key)
            : collapsedProcesses is null || !collapsedProcesses.Contains(row.Key));
        output.Add(new ProcessViewRow(
            ProcessViewRowKind.Process,
            row,
            depth,
            hasChildren ? children!.Count : 0,
            expanded,
            GroupKeyOf(row, groupingMode))
        {
            SearchMatchField = query is null ? ProcessSearchMatchField.None : MatchField(row, query),
            SearchMatchSource = row,
        });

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
            VisitTree(children[i], depth + 1, childrenByParent, collapsedProcesses, expandedProcesses, groupingMode, visited, output, query);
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
        string? query = NormalizeQuery(search);
        var filtered = new List<ProcessRowView>(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            ProcessRowView row = rows[i];
            if (query is null || MatchField(row, query) != ProcessSearchMatchField.None)
            {
                filtered.Add(row);
            }
        }

        return filtered;
    }

    private static string? NormalizeQuery(string? search) =>
        string.IsNullOrWhiteSpace(search) ? null : search.Trim();

    public static string GroupKeyOf(ProcessRowView row) => GroupKeyOf(row, ProcessGroupingMode.AppIdentityTree);

    public static string GroupKeyOf(ProcessRowView row, ProcessGroupingMode groupingMode)
    {
        if (groupingMode == ProcessGroupingMode.AppIdentityTree && !string.IsNullOrEmpty(row.PackageGroupKey))
        {
            return row.PackageGroupKey!;
        }

        return string.IsNullOrEmpty(row.GroupName) ? row.Name : row.GroupName!;
    }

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

        string? packageLogoPath = null;
        for (int i = 0; i < members.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(members[i].PackageLogoPath))
            {
                packageLogoPath = members[i].PackageLogoPath;
                break;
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
            ApplicationName: displayName,
            PackageGroupKey: Grouping.IsPackageKey(groupName) ? groupName : null,
            PackageLogoPath: packageLogoPath);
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

    private static bool SameExecutableIdentity(ProcessRowView left, ProcessRowView right, ProcessGroupingMode groupingMode = ProcessGroupingMode.AppIdentityTree) =>
        string.Equals(GroupKeyOf(left, groupingMode), GroupKeyOf(right, groupingMode), StringComparison.OrdinalIgnoreCase);

    private static (string DisplayName, string? Path) ResolveTreeGroupIdentity(TreeGroup group, List<TreeMember> members)
    {
        ProcessRowView primary = group.Primary.IsValid ? group.Primary : group.Root;
        if (Grouping.IsPackageKey(group.Key))
        {
            string? packageTitle = PickApplicationName(primary);
            if (string.IsNullOrEmpty(packageTitle) && !primary.Key.Equals(group.Root.Key))
            {
                packageTitle = PickApplicationName(group.Root);
            }

            string? packagePath = string.IsNullOrWhiteSpace(primary.Path) ? group.Root.Path : primary.Path;
            return (packageTitle ?? FallbackGroupTitle(primary, group.Key), packagePath);
        }

        string? displayName = PickApplicationName(primary);
        string? path = string.IsNullOrWhiteSpace(primary.Path) ? null : primary.Path;

        // Main-process metadata can arrive a tick after helper processes. Fill only from members
        // that share the primary executable identity and never adopt a role from another helper exe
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

        if (string.IsNullOrEmpty(displayName) && !primary.Key.Equals(group.Root.Key))
        {
            ProcessRowView root = group.Root;
            displayName = PickApplicationName(root);
            if (string.IsNullOrEmpty(displayName))
            {
                for (int i = 0; i < members.Count; i++)
                {
                    ProcessRowView candidate = members[i].Row;
                    if (SameExecutableIdentity(root, candidate) && !string.IsNullOrWhiteSpace(candidate.ApplicationName))
                    {
                        displayName = candidate.ApplicationName;
                        break;
                    }
                }
            }

            if (string.IsNullOrEmpty(path))
            {
                path = string.IsNullOrWhiteSpace(root.Path) ? null : root.Path;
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
                if (SameExecutableIdentity(primary, candidate, ProcessGroupingMode.ExecutableName) && !string.IsNullOrWhiteSpace(candidate.ApplicationName))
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
                if (SameExecutableIdentity(primary, candidate, ProcessGroupingMode.ExecutableName) && !string.IsNullOrWhiteSpace(candidate.Path))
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

    private readonly record struct TreeMember(ProcessRowView Row, ProcessGroupReason Reason, int Index, int Depth = 0)
    {
        public ProcessSearchMatchField SearchMatch { get; init; }
    }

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

        public ProcessSearchMatchField SearchMatch { get; init; }

        public ProcessRowView SearchMatchSource { get; init; }

        public bool IsWindows { get; init; }
    }

    private sealed class TreeGroup
    {
        public string Key { get; init; } = string.Empty;

        public ProcessRowView Root { get; init; }

        public ProcessRowView Primary { get; set; }

        public bool IsWindowApp { get; set; }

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

            string groupKey = GroupKeyOf(row, ProcessGroupingMode.ExecutableName);
            bool groupHasWindow = false;
            uint rootPid = row.Pid;
            for (int i = 0; i < rows.Count; i++)
            {
                ProcessRowView candidate = rows[i];
                if (!string.Equals(GroupKeyOf(candidate, ProcessGroupingMode.ExecutableName), groupKey, StringComparison.OrdinalIgnoreCase))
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

        TreeGroupingModel model = BuildTreeGrouping(rows, groupingMode);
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
                if (string.Equals(GroupKeyOf(rows[i], ProcessGroupingMode.ExecutableName), groupKey, StringComparison.OrdinalIgnoreCase) && rows[i].HasVisibleWindow)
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
                if (!string.Equals(GroupKeyOf(row, ProcessGroupingMode.ExecutableName), groupKey, StringComparison.OrdinalIgnoreCase) || IsWindowsProcess(row))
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

        TreeGroupingModel model = BuildTreeGrouping(rows, groupingMode);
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
        string? query,
        ProcessSort sort,
        IReadOnlySet<string>? collapsedGroups,
        IReadOnlySet<string>? expandedGroups,
        ProcessGroupingMode groupingMode,
        ProcessPartitionMode partitionMode)
    {
        TreeGroupingModel model = BuildTreeGrouping(rows, groupingMode);
        var appItems = new List<ViewItem>();
        var backgroundItems = new List<ViewItem>();
        var windowsItems = new List<ViewItem>();
        for (int g = 0; g < model.Groups.Count; g++)
        {
            TreeGroup group = model.Groups[g];
            List<TreeMember> members;
            ProcessSearchMatchField headerMatch = ProcessSearchMatchField.None;
            ProcessRowView headerSource = default;
            if (query is not null)
            {
                ProcessSearchMatchField wholeField;
                bool whole;
                if (group.Key.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    whole = true;
                    wholeField = ProcessSearchMatchField.Name;
                    headerSource = group.Root;
                }
                else
                {
                    wholeField = MatchField(group.Root, query);
                    whole = wholeField != ProcessSearchMatchField.None;
                    headerSource = group.Root;
                    if (!whole && group.Primary.IsValid)
                    {
                        wholeField = MatchField(group.Primary, query);
                        whole = wholeField != ProcessSearchMatchField.None;
                        headerSource = group.Primary;
                    }
                }

                if (whole)
                {
                    headerMatch = wholeField;
                    members = new List<TreeMember>(group.Members.Count);
                    for (int m = 0; m < group.Members.Count; m++)
                    {
                        TreeMember member = group.Members[m];
                        ProcessSearchMatchField memberMatch = MatchField(member.Row, query);
                        members.Add(memberMatch == ProcessSearchMatchField.None
                            ? member
                            : member with { SearchMatch = memberMatch });
                    }
                }
                else
                {
                    members = [];
                    for (int m = 0; m < group.Members.Count; m++)
                    {
                        TreeMember member = group.Members[m];
                        ProcessSearchMatchField memberMatch = MatchField(member.Row, query);
                        if (memberMatch != ProcessSearchMatchField.None)
                        {
                            members.Add(member with { SearchMatch = memberMatch });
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
                ProcessSearchMatchField singleMatch = query is null
                    ? ProcessSearchMatchField.None
                    : headerMatch != ProcessSearchMatchField.None ? headerMatch : only.SearchMatch;
                appItems.Add(new ViewItem
                {
                    SortView = singleView,
                    FirstIndex = only.Index,
                    IsGroup = false,
                    Aggregate = display,
                    Single = singleView,
                    Key = group.Key,
                    IsWindowApp = true,
                    SearchMatch = singleMatch,
                    SearchMatchSource = headerSource.IsValid ? headerSource : only.Row,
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
                SearchMatch = headerMatch,
                SearchMatchSource = headerSource,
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
            ViewItem item = SingleViewItem(single.Row, single.Index, isWindows, groupingMode, query);
            if (isWindows)
            {
                windowsItems.Add(item);
            }
            else
            {
                backgroundItems.Add(item);
            }
        }

        return EmitItems(appItems, backgroundItems, windowsItems, sort, collapsedGroups, expandedGroups, query is not null, groupingMode, partitionMode);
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
        ProcessKey primaryKey = group.Primary.IsValid ? group.Primary.Key : group.Root.Key;
        for (int m = 0; m < members.Count; m++)
        {
            if (members[m].Row.Key.Equals(primaryKey))
            {
                return members[m].Row;
            }
        }

        for (int m = 0; m < members.Count; m++)
        {
            if (members[m].Row.Key.Equals(group.Root.Key))
            {
                return members[m].Row;
            }
        }

        if (group.Primary.IsValid)
        {
            return group.Primary;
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
        if (group.Primary.IsValid)
        {
            return group.Primary.Key;
        }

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

    private static string NameStem(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;

    private static int CommonPrefixLength(string left, string right)
    {
        int length = Math.Min(left.Length, right.Length);
        int i = 0;
        while (i < length && char.ToUpperInvariant(left[i]) == char.ToUpperInvariant(right[i]))
        {
            i++;
        }

        return i;
    }

    /// <summary>
    /// Picks the process whose name and icon represent an application group. For a normal
    /// user-session app that is the tree root. Session-0 service trees commonly have an
    /// access-protected daemon root (e.g. QQPCRTP.exe) plus a user-session tray/UI process
    /// (QQPCTray.exe); prefer the closest, most similarly named user-facing member so the
    /// group shows the application's friendly main-process name.
    /// </summary>
    private static ProcessRowView PickGroupPrimary(TreeGroup group)
    {
        ProcessRowView root = group.Root;
        if (root.SessionId != 0)
        {
            return root;
        }

        ProcessRowView? best = null;
        bool bestTitled = false;
        int bestDepth = int.MaxValue;
        int bestCommon = -1;
        int bestTitleLength = int.MaxValue;
        int bestPid = int.MaxValue;
        string rootStem = NameStem(root.Name);
        for (int i = 0; i < group.Members.Count; i++)
        {
            TreeMember member = group.Members[i];
            ProcessRowView row = member.Row;
            if (row.SessionId == 0)
            {
                continue;
            }

            string? title = PickApplicationName(row);
            bool titled = !string.IsNullOrWhiteSpace(title);
            int titleLength = titled ? title!.Length : int.MaxValue;
            int common = CommonPrefixLength(rootStem, NameStem(row.Name));
            int pid = (int)row.Pid;
            bool better = best is null
                || (titled != bestTitled
                    ? titled
                    : member.Depth != bestDepth
                        ? member.Depth < bestDepth
                        : common != bestCommon
                            ? common > bestCommon
                            : titleLength != bestTitleLength
                                ? titleLength < bestTitleLength
                                : pid < bestPid);
            if (!better)
            {
                continue;
            }

            best = row;
            bestTitled = titled;
            bestDepth = member.Depth;
            bestCommon = common;
            bestTitleLength = titleLength;
            bestPid = pid;
        }

        return best ?? root;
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
        string? packageLogoPath = null;
        if (IsPackageGroup(group))
        {
            if (!string.IsNullOrWhiteSpace(group.Primary.PackageLogoPath))
            {
                packageLogoPath = group.Primary.PackageLogoPath;
            }
            else if (!string.IsNullOrWhiteSpace(group.Root.PackageLogoPath))
            {
                packageLogoPath = group.Root.PackageLogoPath;
            }
            else
            {
                for (int i = 0; i < members.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(members[i].Row.PackageLogoPath))
                    {
                        packageLogoPath = members[i].Row.PackageLogoPath;
                        break;
                    }
                }
            }
        }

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
            ApplicationName: displayName,
            PackageGroupKey: IsPackageGroup(group) ? groupName : null,
            PackageLogoPath: packageLogoPath);
    }

    private static bool IsPackageGroup(TreeGroup group) => Grouping.IsPackageKey(group.Key);

    private static ViewItem SingleViewItem(ProcessRowView row, int index, bool isWindows, ProcessGroupingMode groupingMode, string? query = null) => new()
    {
        SortView = row,
        FirstIndex = index,
        IsGroup = false,
        Single = row,
        Key = GroupKeyOf(row, groupingMode),
        IsWindows = isWindows,
        SearchMatch = query is null ? ProcessSearchMatchField.None : MatchField(row, query),
        SearchMatchSource = row,
    };

    private static ProcessViewRow[] EmitItems(
        List<ViewItem> appItems,
        List<ViewItem> backgroundItems,
        List<ViewItem> windowsItems,
        ProcessSort sort,
        IReadOnlySet<string>? collapsedGroups,
        IReadOnlySet<string>? expandedGroups,
        bool searching,
        ProcessGroupingMode groupingMode,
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
            AppendViewItems(all, result, collapsedGroups, expandedGroups, searching, groupingMode);
            return result.ToArray();
        }

        static void AppendSection(List<ViewItem> items, string label, string key, List<ProcessViewRow> target, ProcessSort sort,
            IReadOnlySet<string>? collapsedGroups, IReadOnlySet<string>? expandedGroups, bool searching, ProcessGroupingMode groupingMode)
        {
            SortViewItems(items, sort);
            if (items.Count == 0)
            {
                return;
            }

            // Sections stay expanded by default; only section keys in collapsedGroups close them.
            bool expanded = searching || collapsedGroups is null || !collapsedGroups.Contains(key);
            target.Add(SectionHeader(label, key, items, expanded));
            if (expanded)
            {
                AppendViewItems(items, target, collapsedGroups, expandedGroups, searching, groupingMode);
            }
        }

        AppendSection(appItems, "应用", "section:apps", result, sort, collapsedGroups, expandedGroups, searching, groupingMode);
        AppendSection(backgroundItems, "后台进程", "section:background", result, sort, collapsedGroups, expandedGroups, searching, groupingMode);
        AppendSection(windowsItems, "Windows 进程", "section:windows", result, sort, collapsedGroups, expandedGroups, searching, groupingMode);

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
        IReadOnlySet<string>? expandedGroups,
        bool searching,
        ProcessGroupingMode groupingMode)
    {
        for (int i = 0; i < items.Count; i++)
        {
            ViewItem item = items[i];
            if (!item.IsGroup)
            {
                result.Add(new ProcessViewRow(ProcessViewRowKind.Process, item.Single, 0, 0, true, GroupKeyOf(item.Single, groupingMode))
                {
                    SearchMatchField = item.SearchMatch,
                    SearchMatchSource = item.SearchMatchSource,
                });
                continue;
            }

            string key = item.Key;
            bool expanded = searching || (expandedGroups is not null
                ? expandedGroups.Contains(key)
                : collapsedGroups is null || !collapsedGroups.Contains(key));
            result.Add(new ProcessViewRow(ProcessViewRowKind.GroupHeader, item.Aggregate, 0, item.Members.Count, expanded, key, item.IconKey)
            {
                SearchMatchField = item.SearchMatch,
                SearchMatchSource = item.SearchMatchSource,
            });
            if (!expanded)
            {
                continue;
            }

            for (int m = 0; m < item.Members.Count; m++)
            {
                TreeMember member = item.Members[m];
                result.Add(new ProcessViewRow(ProcessViewRowKind.Process, member.Row, 1, 0, true, key, default, member.Reason)
                {
                    SearchMatchField = member.SearchMatch,
                    SearchMatchSource = member.Row,
                });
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

    private static bool PreferAsPackageRoot(ProcessRowView left, ProcessRowView right)
    {
        if (left.HasVisibleWindow != right.HasVisibleWindow)
        {
            return left.HasVisibleWindow;
        }

        bool leftSystem = IsSystemHostName(left.Name);
        bool rightSystem = IsSystemHostName(right.Name);
        if (leftSystem != rightSystem)
        {
            return !leftSystem;
        }

        long leftCreation = left.Key.CreationTime100ns;
        long rightCreation = right.Key.CreationTime100ns;
        if (leftCreation != rightCreation)
        {
            return leftCreation < rightCreation;
        }

        return left.Pid < right.Pid;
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

    private static TreeGroupingModel BuildTreeGrouping(IReadOnlyList<ProcessRowView> rows, ProcessGroupingMode groupingMode)
    {
        int count = rows.Count;
        bool usePackages = groupingMode == ProcessGroupingMode.AppIdentityTree;
        var model = new TreeGroupingModel();
        var byPid = new Dictionary<uint, ProcessRowView>(count);
        var indexByProcessKey = new Dictionary<ProcessKey, int>(count);
        for (int i = 0; i < count; i++)
        {
            byPid[rows[i].Key.Pid] = rows[i];
            indexByProcessKey[rows[i].Key] = i;
        }

        bool IsPackaged(ProcessRowView row) => usePackages && !string.IsNullOrEmpty(row.PackageGroupKey);

        var parentByKey = new Dictionary<ProcessKey, ProcessRowView>(count);
        var childrenByParent = new Dictionary<uint, List<ProcessRowView>>();
        for (int i = 0; i < count; i++)
        {
            ProcessRowView row = rows[i];
            if (row.ParentPid == 0 || row.ParentPid == row.Pid || IsPackaged(row) || !byPid.TryGetValue(row.ParentPid, out ProcessRowView parent))
            {
                continue;
            }

            if (IsPackaged(parent) || !IsValidParentLink(parent, row))
            {
                continue;
            }

            parentByKey[row.Key] = parent;
            if (!childrenByParent.TryGetValue(row.ParentPid, out List<ProcessRowView>? children))
            {
                children = [];
                childrenByParent.Add(row.ParentPid, children);
            }

            children.Add(row);
        }

        var consumed = new HashSet<ProcessKey>(count);
        var groupsByKey = new Dictionary<string, TreeGroup>(StringComparer.OrdinalIgnoreCase);

        void AddMember(TreeGroup group, ProcessRowView row, ProcessGroupReason reason, int index, int depth)
        {
            if (!consumed.Add(row.Key))
            {
                return;
            }

            group.Members.Add(new TreeMember(row, reason, index, depth));
            if (row.HasVisibleWindow)
            {
                group.IsWindowApp = true;
            }

            if (index < group.FirstIndex)
            {
                group.FirstIndex = index;
            }

            model.Membership[row.Key] = (group, reason);
        }

        // Pre-group packaged processes by their stable package identity. Packaged processes never
        // enter ordinary lineage trees: package helpers from different executables still belong to
        // the same application, and their root is selected deterministically independent of row order.
        if (usePackages)
        {
            var packageBuckets = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < count; i++)
            {
                ProcessRowView row = rows[i];
                if (!IsPackaged(row))
                {
                    continue;
                }

                string key = row.PackageGroupKey!;
                if (!packageBuckets.TryGetValue(key, out List<int>? bucket))
                {
                    bucket = [];
                    packageBuckets.Add(key, bucket);
                }

                bucket.Add(i);
            }

            var packageKeys = new List<string>(packageBuckets.Keys);
            packageKeys.Sort(StringComparer.OrdinalIgnoreCase);
            for (int k = 0; k < packageKeys.Count; k++)
            {
                string key = packageKeys[k];
                var packageMembers = new List<ProcessRowView>(packageBuckets[key].Count);
                int firstIndex = int.MaxValue;
                for (int m = 0; m < packageBuckets[key].Count; m++)
                {
                    int index = packageBuckets[key][m];
                    packageMembers.Add(rows[index]);
                    if (index < firstIndex)
                    {
                        firstIndex = index;
                    }
                }

                packageMembers.Sort((a, b) =>
                {
                    if (a.Key.Equals(b.Key))
                    {
                        return 0;
                    }

                    return PreferAsPackageRoot(a, b) ? -1 : 1;
                });
                if (packageMembers.Count == 1 && !packageMembers[0].HasVisibleWindow)
                {
                    // A lone background packaged process stays a plain row, matching unpackaged
                    // background processes instead of hiding it under a one-item collapsed group.
                    ProcessRowView single = packageMembers[0];
                    consumed.Add(single.Key);
                    model.Singles.Add(new SingleRowInfo(single, indexByProcessKey[single.Key]));
                    continue;
                }

                ProcessRowView root = packageMembers[0];
                var group = new TreeGroup { Key = key, Root = root, IsWindowApp = false, FirstIndex = firstIndex };
                for (int m = 0; m < packageMembers.Count; m++)
                {
                    ProcessRowView member = packageMembers[m];
                    ProcessGroupReason reason = member.Key.Equals(root.Key)
                        ? root.HasVisibleWindow ? ProcessGroupReason.MainWindow : ProcessGroupReason.GroupRoot
                        : ProcessGroupReason.SameIdentity;
                    AddMember(group, member, reason, indexByProcessKey[member.Key], 0);
                }

                groupsByKey[key] = group;
                model.Groups.Add(group);
            }
        }

        bool IsTreeRoot(ProcessRowView row)
        {
            if (IsShellBoundaryRoot(row))
            {
                return true;
            }

            if (!parentByKey.TryGetValue(row.Key, out ProcessRowView parent))
            {
                return true;
            }

            // System hosts (services/svchost/...) and Explorer are boundaries: their non-system
            // descendants start independent application trees instead of being swallowed.
            return IsSystemHostName(parent.Name) || IsShellBoundaryRoot(parent);
        }

        void Traverse(TreeGroup group, ProcessRowView parent, HashSet<ProcessKey> seen, bool boundary, int depth)
        {
            if (!childrenByParent.TryGetValue(parent.Pid, out List<ProcessRowView>? children))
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

                bool sameKey = string.Equals(GroupKeyOf(child, groupingMode), group.Key, StringComparison.OrdinalIgnoreCase);
                if (boundary && !sameKey)
                {
                    // Explorer is a launcher boundary; apps launched from it keep their own trees.
                    continue;
                }

                if (consumed.Contains(child.Key))
                {
                    continue;
                }

                ProcessGroupReason reason = sameKey ? ProcessGroupReason.SameExecutable : ProcessGroupReason.ChildProcess;
                AddMember(group, child, reason, indexByProcessKey[child.Key], depth + 1);
                Traverse(group, child, seen, boundary, depth + 1);
            }
        }

        var roots = new List<ProcessRowView>();
        for (int i = 0; i < count; i++)
        {
            ProcessRowView row = rows[i];
            if (!IsSystemHostName(row.Name) && !IsPackaged(row) && IsTreeRoot(row))
            {
                roots.Add(row);
            }
        }

        roots.Sort((a, b) =>
        {
            int pid = a.Key.Pid.CompareTo(b.Key.Pid);
            return pid != 0 ? pid : a.Key.CreationTime100ns.CompareTo(b.Key.CreationTime100ns);
        });

        // 1. Foreground application trees: visible-window roots define app groups by application
        //    identity; every descendant belongs to the same tree, including window-owning children
        //    such as MiniHomePagePro under QQPCTray/QQPCRTP.
        for (int r = 0; r < roots.Count; r++)
        {
            ProcessRowView root = roots[r];
            if (!root.HasVisibleWindow)
            {
                continue;
            }

            string key = GroupKeyOf(root, groupingMode);
            if (!groupsByKey.TryGetValue(key, out TreeGroup? group))
            {
                group = new TreeGroup { Key = key, Root = root, IsWindowApp = true, FirstIndex = indexByProcessKey[root.Key] };
                groupsByKey.Add(key, group);
                model.Groups.Add(group);
            }

            AddMember(group, root, ProcessGroupReason.MainWindow, indexByProcessKey[root.Key], 0);
        }

        int foregroundCount = model.Groups.Count;
        for (int g = 0; g < foregroundCount; g++)
        {
            TreeGroup group = model.Groups[g];
            var seen = new HashSet<ProcessKey>();
            var groupRoots = new List<ProcessRowView>(group.Members.Count);
            for (int m = 0; m < group.Members.Count; m++)
            {
                ProcessRowView root = group.Members[m].Row;
                groupRoots.Add(root);
                seen.Add(root.Key);
            }

            bool boundary = IsShellBoundaryRoot(group.Root);
            for (int r = 0; r < groupRoots.Count; r++)
            {
                Traverse(group, groupRoots[r], seen, boundary, 0);
            }
        }

        // 2. Remaining trees: same-identity trees attach to an existing foreground app group;
        //    other non-system trees become background application groups (or single rows).
        for (int r = 0; r < roots.Count; r++)
        {
            ProcessRowView root = roots[r];
            if (consumed.Contains(root.Key))
            {
                continue;
            }

            int rootIndex = indexByProcessKey[root.Key];
            string rootKey = GroupKeyOf(root, groupingMode);
            if (groupsByKey.TryGetValue(rootKey, out TreeGroup? foreground) && foreground.IsWindowApp)
            {
                AddMember(foreground, root, ProcessGroupReason.SameExecutable, rootIndex, 0);
                var seen = new HashSet<ProcessKey> { root.Key };
                Traverse(foreground, root, seen, IsShellBoundaryRoot(foreground.Root), 0);
                continue;
            }

            var members = new List<TreeMember>();
            var localSeen = new HashSet<ProcessKey> { root.Key };

            void Collect(ProcessRowView parent, int depth)
            {
                if (!childrenByParent.TryGetValue(parent.Pid, out List<ProcessRowView>? children))
                {
                    return;
                }

                for (int c = 0; c < children.Count; c++)
                {
                    ProcessRowView child = children[c];
                    if (!localSeen.Add(child.Key) || IsSystemHostName(child.Name) || consumed.Contains(child.Key))
                    {
                        continue;
                    }

                    bool sameKey = string.Equals(GroupKeyOf(child, groupingMode), rootKey, StringComparison.OrdinalIgnoreCase);
                    members.Add(new TreeMember(child, sameKey ? ProcessGroupReason.SameExecutable : ProcessGroupReason.ChildProcess, indexByProcessKey[child.Key], depth + 1));
                    Collect(child, depth + 1);
                }
            }

            Collect(root, 0);
            if (members.Count >= 1)
            {
                string key = AllocateTreeGroupKey(groupsByKey, rootKey, root.Pid);
                var group = new TreeGroup { Key = key, Root = root, IsWindowApp = false, FirstIndex = rootIndex };
                AddMember(group, root, ProcessGroupReason.GroupRoot, rootIndex, 0);
                for (int m = 0; m < members.Count; m++)
                {
                    TreeMember member = members[m];
                    AddMember(group, member.Row, member.Reason, member.Index, member.Depth);
                }

                groupsByKey[key] = group;
                model.Groups.Add(group);
            }
            else
            {
                consumed.Add(root.Key);
                model.Singles.Add(new SingleRowInfo(root, rootIndex));
            }
        }

        for (int g = 0; g < model.Groups.Count; g++)
        {
            TreeGroup group = model.Groups[g];
            group.Primary = PickGroupPrimary(group);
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
        MatchField(row, query) != ProcessSearchMatchField.None;

    /// <summary>
    /// Returns the matched field's value, collapsed to one line and truncated around the query,
    /// for the search-hit hover card. Returns <c>null</c> when the field has no usable value.
    /// </summary>
    public static string? SearchMatchExcerpt(ProcessRowView row, ProcessSearchMatchField field, string? search)
    {
        string? value = field switch
        {
            ProcessSearchMatchField.Name => row.DisplayName ?? row.ApplicationName ?? row.Name,
            ProcessSearchMatchField.Status => row.Status,
            ProcessSearchMatchField.Pid => row.Pid.ToString(CultureInfo.InvariantCulture),
            ProcessSearchMatchField.Path => row.Path,
            ProcessSearchMatchField.CommandLine => row.CommandLine,
            ProcessSearchMatchField.UserName => row.UserName,
            ProcessSearchMatchField.Publisher => row.Publisher,
            ProcessSearchMatchField.GpuEngine => row.GpuEngine,
            _ => null,
        };
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        const int MaxLength = 150;
        string text = CollapseWhitespace(value);
        string query = NormalizeQuery(search) ?? string.Empty;
        if (text.Length <= MaxLength)
        {
            return text;
        }

        int match = query.Length == 0 ? -1 : text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (match < 0)
        {
            return text[..MaxLength].TrimEnd() + "…";
        }

        int start = Math.Max(0, match - 64);
        if (match + query.Length > start + MaxLength)
        {
            start = Math.Clamp(match + query.Length - MaxLength + 16, 0, text.Length - MaxLength);
        }

        int length = Math.Min(MaxLength, text.Length - start);
        string slice = text.Substring(start, length).Trim();
        return (start > 0 ? "…" : string.Empty) + slice + (start + length < text.Length ? "…" : string.Empty);
    }

    private static string CollapseWhitespace(string value)
    {
        var builder = new StringBuilder(value.Length);
        bool previousWhitespace = false;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (char.IsWhiteSpace(c))
            {
                if (!previousWhitespace)
                {
                    builder.Append(' ');
                    previousWhitespace = true;
                }
            }
            else
            {
                builder.Append(c);
                previousWhitespace = false;
            }
        }

        return builder.ToString().Trim();
    }

    private static ProcessSearchMatchField MatchField(ProcessRowView row, string query)
    {
        if (row.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return ProcessSearchMatchField.Name;
        }

        if (row.Status.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return ProcessSearchMatchField.Status;
        }

        if (row.Pid.ToString(CultureInfo.InvariantCulture).Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return ProcessSearchMatchField.Pid;
        }

        if (row.Path is not null && row.Path.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return ProcessSearchMatchField.Path;
        }

        if (row.CommandLine is not null && row.CommandLine.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return ProcessSearchMatchField.CommandLine;
        }

        if ((row.GroupName is not null && row.GroupName.Contains(query, StringComparison.OrdinalIgnoreCase))
            || (row.DisplayName is not null && row.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase))
            || (row.ApplicationName is not null && row.ApplicationName.Contains(query, StringComparison.OrdinalIgnoreCase)))
        {
            return ProcessSearchMatchField.Name;
        }

        if (row.UserName is not null && row.UserName.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return ProcessSearchMatchField.UserName;
        }

        if (row.Publisher is not null && row.Publisher.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return ProcessSearchMatchField.Publisher;
        }

        if (row.GpuEngine is not null && row.GpuEngine.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return ProcessSearchMatchField.GpuEngine;
        }

        return ProcessSearchMatchField.None;
    }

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
