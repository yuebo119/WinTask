using System;
using System.Buffers;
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

    /// <summary>Display-derived key used for fallback glyph colors so internal group keys do not change app colors.</summary>
    public string? IconColorKey { get; init; }
}

/// <summary>
/// Pure filtering/sorting/view-building logic shared by UI and tests.
/// N/A values always sort last; sorting is stable; Apps/Tree views flatten to a single row list.
/// Columnar views read fields directly without materializing <see cref="ProcessRow"/> objects.
/// </summary>
public static partial class ProcessViewLogic
{
    private static readonly ArrayPool<ProcessRowView> s_rowViewPool = ArrayPool<ProcessRowView>.Shared;
    private static readonly ArrayPool<int> s_indexPool = ArrayPool<int>.Shared;
    private static readonly ArrayPool<ProcessViewRow> s_viewRowPool = ArrayPool<ProcessViewRow>.Shared;
    private static readonly ArrayPool<TreeMember> s_treeMemberPool = ArrayPool<TreeMember>.Shared;

    public static ProcessRowView[] FilterAndSort(IReadOnlyList<ProcessRowView> rows, string? search, ProcessSort sort)
    {
        ArgumentNullException.ThrowIfNull(rows);
        string? query = NormalizeQuery(search);
        int count = rows.Count;
        if (count == 0)
        {
            return [];
        }

        ProcessRowView[] buffer = s_rowViewPool.Rent(count);
        int matched = 0;
        int[]? indices = null;
        try
        {
            if (query is null)
            {
                for (int i = 0; i < count; i++)
                {
                    buffer[matched++] = rows[i];
                }
            }
            else
            {
                for (int i = 0; i < count; i++)
                {
                    ProcessRowView row = rows[i];
                    if (MatchField(row, query) != ProcessSearchMatchField.None)
                    {
                        buffer[matched++] = row;
                    }
                }
            }

            if (matched == 0)
            {
                return [];
            }

            if (matched == 1)
            {
                return [buffer[0]];
            }

            indices = s_indexPool.Rent(matched);
            for (int i = 0; i < matched; i++)
            {
                indices[i] = i;
            }

            Array.Sort(indices, 0, matched, new RowViewIndexComparer(buffer, sort));
            var result = new ProcessRowView[matched];
            for (int i = 0; i < matched; i++)
            {
                result[i] = buffer[indices[i]];
            }

            return result;
        }
        finally
        {
            Array.Clear(buffer, 0, matched);
            s_rowViewPool.Return(buffer);
            if (indices is not null)
            {
                s_indexPool.Return(indices);
            }
        }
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
    /// Reuses a cached List-view row order when the input key order and every sort key are unchanged.
    /// New row views are bound to the fresh snapshot so metrics display updates without re-sorting.
    /// </summary>
    public static bool TryRebindListRows(
        IReadOnlyList<ProcessRowView> rows,
        ProcessViewRow[]? previousSorted,
        ProcessKey[]? previousInputKeys,
        IReadOnlyDictionary<ProcessKey, int>? previousRanks,
        ProcessSort sort,
        ProcessGroupingMode groupingMode,
        out ProcessViewRow[] rebound)
    {
        rebound = [];
        int count = rows.Count;
        if (count == 0
            || previousSorted is null
            || previousSorted.Length != count
            || previousInputKeys is null
            || previousInputKeys.Length != count
            || previousRanks is null
            || previousRanks.Count != count)
        {
            return false;
        }

        for (int i = 0; i < count; i++)
        {
            ProcessRowView row = rows[i];
            if (!row.Key.Equals(previousInputKeys[i])
                || !previousRanks.TryGetValue(row.Key, out int rank)
                || (uint)rank >= (uint)count
                || !previousSorted[rank].IsProcess
                || !SortKeyEquals(previousSorted[rank].Row, row, sort.Key))
            {
                return false;
            }
        }

        var result = new ProcessViewRow[count];
        for (int i = 0; i < count; i++)
        {
            ProcessRowView row = rows[i];
            result[previousRanks[row.Key]] = CreateListRow(row, groupingMode, null);
        }

        rebound = result;
        return true;
    }

    private static bool SortKeyEquals(ProcessRowView a, ProcessRowView b, ProcessColumnKey key)
    {
        return key switch
        {
            ProcessColumnKey.Name => TextEquals(a.DisplayName ?? a.Name, b.DisplayName ?? b.Name),
            ProcessColumnKey.Status => TextEquals(a.Status, b.Status),
            ProcessColumnKey.Cpu => NumberEquals(a.CpuPercent, b.CpuPercent),
            ProcessColumnKey.CpuUtility => NumberEquals(a.CpuUtilityPercent, b.CpuUtilityPercent),
            ProcessColumnKey.Memory => NumberEquals(a.MemoryBytes, b.MemoryBytes),
            ProcessColumnKey.Disk => NumberEquals(a.DiskBytesPerSecond, b.DiskBytesPerSecond),
            ProcessColumnKey.Network => NumberEquals(a.NetworkMbps, b.NetworkMbps),
            ProcessColumnKey.Gpu => NumberEquals(a.GpuPercent, b.GpuPercent),
            ProcessColumnKey.Power => (a.Power is { } ap ? (int)ap : (int?)null) == (b.Power is { } bp ? (int)bp : (int?)null),
            ProcessColumnKey.Pid => a.Pid == b.Pid,
            ProcessColumnKey.UserName => TextEquals(a.UserName, b.UserName),
            ProcessColumnKey.SessionId => a.SessionId == b.SessionId,
            ProcessColumnKey.Priority => a.PriorityClass == b.PriorityClass,
            ProcessColumnKey.Threads => a.ThreadCount == b.ThreadCount,
            ProcessColumnKey.Handles => a.HandleCount == b.HandleCount,
            ProcessColumnKey.WorkingSet => NumberEquals(a.WorkingSetBytes, b.WorkingSetBytes),
            ProcessColumnKey.Commit => NumberEquals(a.CommitBytes, b.CommitBytes),
            ProcessColumnKey.DiskRead => NumberEquals(a.ReadBytesPerSecond, b.ReadBytesPerSecond),
            ProcessColumnKey.DiskWrite => NumberEquals(a.WriteBytesPerSecond, b.WriteBytesPerSecond),
            ProcessColumnKey.NetworkSend => NumberEquals(a.NetworkSendBytesPerSecond, b.NetworkSendBytesPerSecond),
            ProcessColumnKey.NetworkReceive => NumberEquals(a.NetworkReceiveBytesPerSecond, b.NetworkReceiveBytesPerSecond),
            ProcessColumnKey.GpuEngine => TextEquals(a.GpuEngine, b.GpuEngine),
            ProcessColumnKey.GpuMemory => NumberEquals(a.GpuDedicatedMemoryBytes, b.GpuDedicatedMemoryBytes),
            ProcessColumnKey.StartTime => a.StartTimeUtc?.ToUnixTimeMilliseconds() == b.StartTimeUtc?.ToUnixTimeMilliseconds(),
            ProcessColumnKey.CommandLine => TextEquals(a.CommandLine, b.CommandLine),
            ProcessColumnKey.Publisher => TextEquals(a.Publisher, b.Publisher),
            ProcessColumnKey.Path => TextEquals(a.Path, b.Path),
            ProcessColumnKey.ParentPid => a.ParentPid == b.ParentPid,
            ProcessColumnKey.Signature => TextEquals(a.Signature, b.Signature),
            _ => false,
        };
    }

    private static bool TextEquals(string? a, string? b) =>
        string.Equals(a ?? string.Empty, b ?? string.Empty, StringComparison.OrdinalIgnoreCase);

    private static bool NumberEquals(double? a, double? b) =>
        a.HasValue ? b.HasValue && a.Value.Equals(b.Value) : !b.HasValue;

    private static bool NumberEquals(long? a, long? b) => a == b;

    private static bool NumberEquals(uint a, uint b) => a == b;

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
        IReadOnlySet<ProcessKey>? expandedProcesses = null,
        ProcessGroupingModel? groupingModel = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        string? query = NormalizeQuery(search);
        if (mode == ProcessViewMode.Apps && groupingMode == ProcessGroupingMode.AppIdentityTree)
        {
            // A grouping model is only valid for the exact snapshot rows it was built from/rebased
            // onto. Never silently project a stale model over a different row set.
            ProcessGroupingModel model = groupingModel is not null && groupingModel.MatchesRows(rows)
                ? groupingModel
                : BuildGroupingModel(rows);
            return BuildUnifiedAppIdentityTreeView(rows, model, query, sort, collapsedGroups, expandedGroups, partitionMode);
        }

        IReadOnlyList<ProcessRowView> source;
        if (query is null)
        {
            source = rows;
        }
        else
        {
            List<ProcessRowView> filtered = Filter(rows, query);
            if (filtered.Count == 0)
            {
                return [];
            }

            source = filtered;
        }

        if (source.Count == 0)
        {
            return [];
        }

        return mode switch
        {
            ProcessViewMode.Apps => BuildAppsView(source, query, sort, collapsedGroups, expandedGroups, groupingMode, partitionMode),
            ProcessViewMode.Tree => BuildTreeView(source, sort, collapsedProcesses, expandedProcesses, groupingMode, query),
            _ => BuildListView(source, sort, groupingMode, query),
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
        IReadOnlySet<ProcessKey>? expandedProcesses = null,
        ProcessGroupingModel? groupingModel = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return BuildView(Wrap(rows), search, sort, mode, collapsedGroups, collapsedProcesses, groupingMode, partitionMode, expandedGroups, expandedProcesses, groupingModel);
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

    private static ProcessViewRow[] BuildListView(IReadOnlyList<ProcessRowView> rows, ProcessSort sort, ProcessGroupingMode groupingMode, string? query)
    {
        int count = rows.Count;
        if (count == 0)
        {
            return [];
        }

        if (count == 1)
        {
            ProcessRowView only = rows[0];
            return [CreateListRow(only, groupingMode, query)];
        }

        ProcessRowView[] buffer = s_rowViewPool.Rent(count);
        int[] indices = s_indexPool.Rent(count);
        try
        {
            for (int i = 0; i < count; i++)
            {
                buffer[i] = rows[i];
                indices[i] = i;
            }

            Array.Sort(indices, 0, count, new RowViewIndexComparer(buffer, sort));
            var result = new ProcessViewRow[count];
            for (int i = 0; i < count; i++)
            {
                ProcessRowView row = buffer[indices[i]];
                result[i] = CreateListRow(row, groupingMode, query);
            }

            return result;
        }
        finally
        {
            Array.Clear(buffer, 0, count);
            s_rowViewPool.Return(buffer);
            s_indexPool.Return(indices);
        }
    }

    private static ProcessViewRow CreateListRow(ProcessRowView row, ProcessGroupingMode groupingMode, string? query) =>
        new(ProcessViewRowKind.Process, row, 0, 0, true, GroupKeyOf(row, groupingMode))
        {
            SearchMatchField = query is null ? ProcessSearchMatchField.None : MatchField(row, query),
            SearchMatchSource = row,
            IconColorKey = IconColorKeyFor(row),
        };

    /// <summary>
    /// Classifies a process as a Windows process without a real visible app window:
    /// critical/core/system-path rows, excluding packaged user apps, third-party paths and system hosts
    /// that belong to an application expansion.
    /// </summary>
    public static bool IsWindowsProcess(ProcessRowView row)
    {
        if (row.HasVisibleWindow)
        {
            return false;
        }

        if (HasUserPackageIdentity(row) || IsShellBoundaryRoot(row))
        {
            return false;
        }

        string? path = row.Path;
        if (!string.IsNullOrEmpty(path) && !IsUnderWindowsDirectory(path))
        {
            return false;
        }

        return row.IsCritical
            || row.Pid is 0 or 4
            || Grouping.IsSystemHostProcess(row.Name, path)
            || IsWindowsSystemPath(path);
    }

    private static ProcessViewRow[] BuildAppsView(
        IReadOnlyList<ProcessRowView> rows,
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
                var groupMembers = new TreeMember[members.Count];
                for (int m = 0; m < members.Count; m++)
                {
                    ProcessSearchMatchField memberMatch = query is null ? ProcessSearchMatchField.None : MatchField(members[m], query);
                    groupMembers[m] = new TreeMember(members[m], ProcessGroupReason.SameExecutable, indexByKey[members[m].Key])
                    {
                        SearchMatch = memberMatch,
                    };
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
                    MemberCount = groupMembers.Length,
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
        IReadOnlyList<ProcessRowView> rows,
        ProcessSort sort,
        IReadOnlySet<ProcessKey>? collapsedProcesses,
        IReadOnlySet<ProcessKey>? expandedProcesses,
        ProcessGroupingMode groupingMode,
        string? query)
    {
        // One O(N) topology index per build, with the same creation-time/lifetime parent validation
        // used by application grouping and command collection.
        ProcessTopologyIndex topology = ProcessTopology.Build(
            rows,
            (left, right) => Compare(rows[left], rows[right], sort, left, right));

        var visited = new HashSet<ProcessKey>();
        ProcessViewRow[] buffer = s_viewRowPool.Rent(rows.Count);
        int cursor = 0;
        try
        {
            IReadOnlyList<int> rootIndices = topology.RootIndices;
            for (int i = 0; i < rootIndices.Count; i++)
            {
                VisitTree(topology, rootIndices[i], 0, collapsedProcesses, expandedProcesses, groupingMode, visited, buffer, ref cursor, query);
            }

            // Cycles or detached sub-graphs not reachable from roots are still shown at depth 0.
            for (int i = 0; i < rows.Count; i++)
            {
                if (!visited.Contains(topology.RowAt(i).Key))
                {
                    VisitTree(topology, i, 0, collapsedProcesses, expandedProcesses, groupingMode, visited, buffer, ref cursor, query);
                }
            }

            var result = new ProcessViewRow[cursor];
            Array.Copy(buffer, result, cursor);
            return result;
        }
        finally
        {
            Array.Clear(buffer, 0, cursor);
            s_viewRowPool.Return(buffer);
        }
    }

    private static void VisitTree(
        ProcessTopologyIndex topology,
        int rowIndex,
        int depth,
        IReadOnlySet<ProcessKey>? collapsedProcesses,
        IReadOnlySet<ProcessKey>? expandedProcesses,
        ProcessGroupingMode groupingMode,
        HashSet<ProcessKey> visited,
        ProcessViewRow[] output,
        ref int cursor,
        string? query)
    {
        ProcessRowView row = topology.RowAt(rowIndex);
        if (!visited.Add(row.Key))
        {
            return;
        }

        IReadOnlyList<int> children = topology.ChildIndices(rowIndex);
        bool hasChildren = children.Count > 0;
        bool expanded = query is not null || (expandedProcesses is not null
            ? expandedProcesses.Contains(row.Key)
            : collapsedProcesses is null || !collapsedProcesses.Contains(row.Key));
        output[cursor++] = new ProcessViewRow(
            ProcessViewRowKind.Process,
            row,
            depth,
            children.Count,
            expanded,
            GroupKeyOf(row, groupingMode))
        {
            SearchMatchField = query is null ? ProcessSearchMatchField.None : MatchField(row, query),
            SearchMatchSource = row,
            IconColorKey = IconColorKeyFor(row),
        };

        if (!hasChildren)
        {
            return;
        }

        if (!expanded)
        {
            for (int i = 0; i < children.Count; i++)
            {
                MarkSubtreeVisited(topology, children[i], visited);
            }

            return;
        }

        for (int i = 0; i < children.Count; i++)
        {
            VisitTree(topology, children[i], depth + 1, collapsedProcesses, expandedProcesses, groupingMode, visited, output, ref cursor, query);
        }
    }

    private static void MarkSubtreeVisited(
        ProcessTopologyIndex topology,
        int rowIndex,
        HashSet<ProcessKey> visited)
    {
        ProcessRowView row = topology.RowAt(rowIndex);
        if (!visited.Add(row.Key))
        {
            return;
        }

        IReadOnlyList<int> children = topology.ChildIndices(rowIndex);
        for (int i = 0; i < children.Count; i++)
        {
            MarkSubtreeVisited(topology, children[i], visited);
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
        if (groupingMode == ProcessGroupingMode.AppIdentityTree)
        {
            if (row.IdentitySource == ProcessIdentitySource.WorkUnitOwner && !string.IsNullOrEmpty(row.GroupKey))
            {
                return row.GroupKey!;
            }

            if (!string.IsNullOrEmpty(row.PackageGroupKey))
            {
                return row.PackageGroupKey!;
            }

            if (!string.IsNullOrEmpty(row.GroupKey))
            {
                return row.GroupKey!;
            }

            if (!string.IsNullOrWhiteSpace(row.Path))
            {
                return Grouping.PathKeyFor(row.Path!, row.SessionId);
            }

            // Missing path: never collide two pathless processes by display name in the tree identity mode.
            return Grouping.ProcessFallbackKey(row.SessionId, row.Pid, row.Key.CreationTime100ns);
        }

        return string.IsNullOrEmpty(row.GroupName) ? row.Name : row.GroupName!;
    }

    private static ProcessRow Aggregate(string groupName, List<ProcessRowView> members)
    {
        double? cpu = null;
        double? cpuUtility = null;
        double? memory = null;
        double? disk = null;
        double? network = null;
        double? gpu = null;
        ProcessPowerLevel? power = null;
        ProcessRowView primary = PickFlatGroupPrimary(members);
        for (int i = 0; i < members.Count; i++)
        {
            ProcessRowView m = members[i];
            cpu = AddNullable(cpu, m.CpuPercent);
            cpuUtility = AddNullable(cpuUtility, m.CpuUtilityPercent);
            memory = AddNullable(memory, m.MemoryBytes);
            disk = AddNullable(disk, m.DiskBytesPerSecond);
            network = AddNullable(network, m.NetworkMbps);
            gpu = AddNullable(gpu, m.GpuPercent);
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
        // suffix already carries the member count next to the name. The primary is chosen by
        // stable identity order so the status does not drift when the user changes sort column.
        string status = members.Count > 0 ? primary.Status : "正在运行";
        (string displayName, string? path) = ResolveFlatGroupIdentity(groupName, members, primary);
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
            Flags: primary.Is32Bit ? ProcessFlags.Is32Bit : ProcessFlags.None,
            DisplayName: displayName,
            ApplicationName: displayName,
            PackageGroupKey: Grouping.IsPackageKey(groupName) ? groupName : null,
            PackageLogoPath: packageLogoPath,
            CpuUtilityPercent: cpuUtility);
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
        if (!string.IsNullOrWhiteSpace(groupName) && !Grouping.IsInternalKey(groupName))
        {
            return groupName;
        }

        string fallback = Grouping.NameFor(primary.Name, primary.Path);
        if (!string.IsNullOrWhiteSpace(fallback))
        {
            return fallback;
        }

        return Grouping.IsInternalKey(groupName) ? primary.Name : groupName;
    }

    private static ProcessRow WithApplicationTitle(ProcessRowView row, string groupName)
    {
        string displayGroupName = FallbackGroupTitle(row, groupName);
        string title = PickApplicationName(row) ?? displayGroupName;
        return row.ToRow() with
        {
            Name = displayGroupName,
            GroupName = displayGroupName,
            DisplayName = title,
            ApplicationName = title,
        };
    }

    private static string IconColorKeyFor(ProcessRowView row)
    {
        if (!string.IsNullOrEmpty(row.PackageGroupKey))
        {
            string packageKey = row.PackageGroupKey!;
            return packageKey.StartsWith(Grouping.PackageFamilyPrefix, StringComparison.OrdinalIgnoreCase)
                ? Grouping.LegacyPackageFamilyPrefix + packageKey[Grouping.PackageFamilyPrefix.Length..]
                : packageKey;
        }

        return string.IsNullOrEmpty(row.GroupName) ? row.Name : row.GroupName!;
    }

    private static bool SameExecutableIdentity(ProcessRowView left, ProcessRowView right, ProcessGroupingMode groupingMode = ProcessGroupingMode.AppIdentityTree) =>
        string.Equals(GroupKeyOf(left, groupingMode), GroupKeyOf(right, groupingMode), StringComparison.OrdinalIgnoreCase);

    private static (string DisplayName, string? Path) ResolveTreeGroupIdentity(TreeGroup group, List<TreeMember> members) =>
        ResolveTreeGroupIdentity(group, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(members));

    private static (string DisplayName, string? Path) ResolveTreeGroupIdentity(TreeGroup group, ReadOnlySpan<TreeMember> members)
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
            for (int i = 0; i < members.Length; i++)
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
            for (int i = 0; i < members.Length; i++)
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
            for (int i = 0; i < members.Length; i++)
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
                for (int i = 0; i < members.Length; i++)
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

    private static ProcessRowView PickFlatGroupPrimary(List<ProcessRowView> members)
    {
        ProcessRowView? bestVisible = null;
        ProcessRowView? bestAny = null;
        for (int i = 0; i < members.Count; i++)
        {
            ProcessRowView candidate = members[i];
            if (bestAny is null || CompareIdentity(candidate, bestAny.Value) < 0)
            {
                bestAny = candidate;
            }

            if (candidate.HasVisibleWindow && (bestVisible is null || CompareIdentity(candidate, bestVisible.Value) < 0))
            {
                bestVisible = candidate;
            }
        }

        return bestVisible ?? bestAny ?? members[0];
    }

    private static int CompareIdentity(ProcessRowView left, ProcessRowView right)
    {
        int cmp = left.Key.CreationTime100ns.CompareTo(right.Key.CreationTime100ns);
        return cmp != 0 ? cmp : left.Key.Pid.CompareTo(right.Key.Pid);
    }

    private static (string DisplayName, string? Path) ResolveFlatGroupIdentity(
        string groupName,
        List<ProcessRowView> members,
        ProcessRowView primary)
    {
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

    public readonly record struct ProcessGroupMembership(string GroupName, ProcessGroupReason Reason, uint RootPid)
    {
        /// <summary>Friendly display title for the group; GroupName remains the stable internal key.</summary>
        public string GroupTitle { get; init; } = string.Empty;
    }

    public readonly record struct ProcessGroupMember(ProcessRowView Row, ProcessGroupReason Reason);

    internal readonly record struct TreeMember(ProcessRowView Row, ProcessGroupReason Reason, int Index, int Depth = 0)
    {
        public ProcessSearchMatchField SearchMatch { get; init; }
    }

    internal readonly record struct SingleRowInfo(ProcessRowView Row, int Index);

    private static readonly TreeMember[] s_emptyMembers = [];

    private sealed class ViewItem
    {
        public ProcessRowView SortView { get; init; }

        public int FirstIndex { get; init; }

        public bool IsGroup { get; init; }

        public ProcessRow Aggregate { get; init; } = null!;

        public string Key { get; init; } = string.Empty;

        public ProcessKey IconKey { get; init; }

        public TreeMember[] Members { get; init; } = s_emptyMembers;

        public int MemberCount { get; init; }

        public ProcessRowView Single { get; init; }

        public bool IsWindowApp { get; init; }

        public ProcessSearchMatchField SearchMatch { get; init; }

        public ProcessRowView SearchMatchSource { get; init; }

        public bool IsWindows { get; init; }
    }

    internal sealed class TreeGroup
    {
        public string Key { get; init; } = string.Empty;

        public ProcessRowView Root { get; set; }

        public ProcessRowView Primary { get; set; }

        public bool IsWindowApp { get; set; }

        public int FirstIndex { get; set; } = int.MaxValue;

        public List<TreeMember> Members { get; } = [];
    }

    internal sealed class TreeGroupingModel
    {
        public List<TreeGroup> Groups { get; } = [];

        public Dictionary<string, TreeGroup> ByKey { get; } = new(StringComparer.OrdinalIgnoreCase);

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

        if (groupingMode == ProcessGroupingMode.AppIdentityTree)
        {
            return BuildGroupingModel(rows).FindMembership(key);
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

        if (groupingMode == ProcessGroupingMode.AppIdentityTree)
        {
            ArgumentNullException.ThrowIfNull(groupKey);
            return BuildGroupingModel(rows).GetMembers(groupKey);
        }

        return result;
    }

    private static void SortTreeMembers(TreeMember[] members, int count, ProcessSort sort, TreeMemberComparer? comparer = null)
    {
        if (count < 2)
        {
            return;
        }

        comparer ??= new TreeMemberComparer();
        comparer.Sort = sort;
        Array.Sort(members, 0, count, comparer);
    }

    private static ProcessRowView PickStatusRow(TreeGroup group, ReadOnlySpan<TreeMember> members)
    {
        ProcessKey primaryKey = group.Primary.IsValid ? group.Primary.Key : group.Root.Key;
        for (int m = 0; m < members.Length; m++)
        {
            if (members[m].Row.Key.Equals(primaryKey))
            {
                return members[m].Row;
            }
        }

        for (int m = 0; m < members.Length; m++)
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

        for (int m = 0; m < members.Length; m++)
        {
            if (members[m].Row.HasVisibleWindow)
            {
                return members[m].Row;
            }
        }

        return members.Length > 0 ? members[0].Row : group.Root;
    }

    private static ProcessKey PickIconKey(TreeGroup group, ReadOnlySpan<TreeMember> members)
    {
        if (group.Primary.IsValid)
        {
            return group.Primary.Key;
        }

        for (int m = 0; m < members.Length; m++)
        {
            if (members[m].Row.Key.Equals(group.Root.Key))
            {
                return members[m].Row.Key;
            }
        }

        for (int m = 0; m < members.Length; m++)
        {
            if (members[m].Row.HasVisibleWindow)
            {
                return members[m].Row.Key;
            }
        }

        return members.Length > 0 ? members[0].Row.Key : group.Root.Key;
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

    private static ProcessRow AggregateTree(TreeGroup group, ReadOnlySpan<TreeMember> members, ProcessRowView statusRow)
    {
        double? cpu = null;
        double? cpuUtility = null;
        double? memory = null;
        double? disk = null;
        double? network = null;
        double? gpu = null;
        ProcessPowerLevel? power = null;
        for (int i = 0; i < members.Length; i++)
        {
            ProcessRowView m = members[i].Row;
            cpu = AddNullable(cpu, m.CpuPercent);
            cpuUtility = AddNullable(cpuUtility, m.CpuUtilityPercent);
            memory = AddNullable(memory, m.MemoryBytes);
            disk = AddNullable(disk, m.DiskBytesPerSecond);
            network = AddNullable(network, m.NetworkMbps);
            gpu = AddNullable(gpu, m.GpuPercent);
            if (m.Power is { } level && (power is null || level > power.Value))
            {
                power = level;
            }
        }

        ProcessRowView primary = group.Primary.IsValid ? group.Primary : group.Root;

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
                for (int i = 0; i < members.Length; i++)
                {
                    if (!string.IsNullOrWhiteSpace(members[i].Row.PackageLogoPath))
                    {
                        packageLogoPath = members[i].Row.PackageLogoPath;
                        break;
                    }
                }
            }
        }

        (string displayName, string? path) = ResolveTreeGroupIdentity(group, members);
        if (string.IsNullOrWhiteSpace(displayName) || Grouping.IsInternalKey(displayName))
        {
            displayName = FallbackGroupTitle(group.Root, string.Empty);
        }

        return new ProcessRow(
            new ProcessKey(0, 0),
            displayName,
            statusRow.Status,
            cpu,
            memory,
            disk,
            network,
            gpu,
            power,
            Path: path,
            GroupName: displayName,
            Flags: primary.Is32Bit ? ProcessFlags.Is32Bit : ProcessFlags.None,
            DisplayName: displayName,
            ApplicationName: displayName,
            PackageGroupKey: IsPackageGroup(group) ? group.Key : null,
            PackageLogoPath: packageLogoPath,
            GroupKey: group.Key,
            IdentitySource: IsPackageGroup(group) ? Grouping.IdentitySourceForPackageKey(group.Key) : ProcessIdentitySource.None,
            CpuUtilityPercent: cpuUtility);
    }

    private static bool IsPackageGroup(TreeGroup group) => Grouping.IsPackageKey(group.Key);

    private static ViewItem SingleViewItem(ProcessRowView row, int index, bool isWindows, ProcessGroupingMode groupingMode, string? query = null, string? keyOverride = null) => new()
    {
        SortView = row,
        FirstIndex = index,
        IsGroup = false,
        Single = row,
        Key = keyOverride ?? GroupKeyOf(row, groupingMode),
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
        if (partitionMode == ProcessPartitionMode.Unified)
        {
            int totalItems = appItems.Count + backgroundItems.Count + windowsItems.Count;
            if (totalItems == 0)
            {
                return [];
            }

            var all = new List<ViewItem>(totalItems);
            all.AddRange(appItems);
            all.AddRange(backgroundItems);
            all.AddRange(windowsItems);
            var comparer = new ViewItemComparer { Sort = sort };
            all.Sort(comparer);
            int rowCount = 0;
            for (int i = 0; i < all.Count; i++)
            {
                rowCount += VisibleRowCount(all[i], collapsedGroups, expandedGroups, searching);
            }

            var unified = new ProcessViewRow[rowCount];
            int unifiedCursor = 0;
            AppendViewItems(all, unified, ref unifiedCursor, collapsedGroups, expandedGroups, searching, groupingMode);
            return unified;
        }

        var viewComparer = new ViewItemComparer { Sort = sort };
        SortViewItems(appItems, sort, viewComparer);
        SortViewItems(backgroundItems, sort, viewComparer);
        SortViewItems(windowsItems, sort, viewComparer);
        bool appsExpanded = SectionExpanded("section:apps", collapsedGroups, searching);
        bool backgroundExpanded = SectionExpanded("section:background", collapsedGroups, searching);
        bool windowsExpanded = SectionExpanded("section:windows", collapsedGroups, searching);
        int totalRows = SectionRowEstimate(appItems, appsExpanded) + SectionRowEstimate(backgroundItems, backgroundExpanded) + SectionRowEstimate(windowsItems, windowsExpanded);
        if (totalRows == 0)
        {
            return [];
        }

        var result = new ProcessViewRow[totalRows];
        int cursor = 0;
        AppendSection(appItems, "应用", "section:apps", result, ref cursor, collapsedGroups, expandedGroups, searching, groupingMode);
        AppendSection(backgroundItems, "后台进程", "section:background", result, ref cursor, collapsedGroups, expandedGroups, searching, groupingMode);
        AppendSection(windowsItems, "Windows 进程", "section:windows", result, ref cursor, collapsedGroups, expandedGroups, searching, groupingMode);
        return result;

        int SectionRowEstimate(List<ViewItem> items, bool expanded)
        {
            if (items.Count == 0)
            {
                return 0;
            }

            int rows = 1;
            if (!expanded)
            {
                return rows;
            }

            for (int i = 0; i < items.Count; i++)
            {
                rows += VisibleRowCount(items[i], collapsedGroups, expandedGroups, searching);
            }

            return rows;
        }

        static bool SectionExpanded(string key, IReadOnlySet<string>? collapsed, bool searching) =>
            searching || collapsed is null || !collapsed.Contains(key);

        void AppendSection(
            List<ViewItem> items,
            string label,
            string key,
            ProcessViewRow[] target,
            ref int targetCursor,
            IReadOnlySet<string>? collapsed,
            IReadOnlySet<string>? expanded,
            bool searchingNow,
            ProcessGroupingMode mode)
        {
            if (items.Count == 0)
            {
                return;
            }

            // Sections stay expanded by default; only section keys in collapsedGroups close them.
            bool sectionExpanded = SectionExpanded(key, collapsed, searchingNow);
            target[targetCursor++] = SectionHeader(label, key, items, sectionExpanded);
            if (sectionExpanded)
            {
                AppendViewItems(items, target, ref targetCursor, collapsed, expanded, searchingNow, mode);
            }
        }
    }

    private static int VisibleRowCount(
        ViewItem item,
        IReadOnlySet<string>? collapsedGroups,
        IReadOnlySet<string>? expandedGroups,
        bool searching)
    {
        if (!item.IsGroup)
        {
            return 1;
        }

        bool expanded = searching || (expandedGroups is not null
            ? expandedGroups.Contains(item.Key)
            : collapsedGroups is null || !collapsedGroups.Contains(item.Key));
        return expanded ? 1 + item.MemberCount : 1;
    }

    private static void SortViewItems(List<ViewItem> items, ProcessSort sort, ViewItemComparer? comparer = null)
    {
        if (items.Count < 2)
        {
            return;
        }

        comparer ??= new ViewItemComparer();
        comparer.Sort = sort;
        items.Sort(comparer);
    }

    private static void AppendViewItems(
        List<ViewItem> items,
        ProcessViewRow[] result,
        ref int cursor,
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
                string singleKey = string.IsNullOrEmpty(item.Key) ? GroupKeyOf(item.Single, groupingMode) : item.Key;
                result[cursor++] = new ProcessViewRow(ProcessViewRowKind.Process, item.Single, 0, 0, true, singleKey)
                {
                    SearchMatchField = item.SearchMatch,
                    SearchMatchSource = item.SearchMatchSource,
                    IconColorKey = IconColorKeyFor(item.Single),
                };
                continue;
            }

            string key = item.Key;
            bool expanded = searching || (expandedGroups is not null
                ? expandedGroups.Contains(key)
                : collapsedGroups is null || !collapsedGroups.Contains(key));
            string groupColorKey = IconColorKeyFor(item.Aggregate);
            result[cursor++] = new ProcessViewRow(ProcessViewRowKind.GroupHeader, item.Aggregate, 0, item.MemberCount, expanded, key, item.IconKey)
            {
                SearchMatchField = item.SearchMatch,
                SearchMatchSource = item.SearchMatchSource,
                IconColorKey = groupColorKey,
            };
            if (!expanded)
            {
                continue;
            }

            TreeMember[] members = item.Members;
            int memberCount = item.MemberCount;
            for (int m = 0; m < memberCount; m++)
            {
                TreeMember member = members[m];
                result[cursor++] = new ProcessViewRow(ProcessViewRowKind.Process, member.Row, 1, 0, true, key, default, member.Reason)
                {
                    SearchMatchField = member.SearchMatch,
                    SearchMatchSource = member.Row,
                    IconColorKey = groupColorKey,
                };
            }
        }
    }

    private sealed class ViewItemComparer : IComparer<ViewItem>
    {
        public ProcessSort Sort;

        public int Compare(ViewItem? x, ViewItem? y)
        {
            if (ReferenceEquals(x, y))
            {
                return 0;
            }

            if (x is null)
            {
                return -1;
            }

            if (y is null)
            {
                return 1;
            }

            return ProcessViewLogic.Compare(x.SortView, y.SortView, Sort, x.FirstIndex, y.FirstIndex);
        }
    }

    private sealed class TreeMemberComparer : IComparer<TreeMember>
    {
        public ProcessSort Sort;

        public int Compare(TreeMember x, TreeMember y) =>
            ProcessViewLogic.Compare(x.Row, y.Row, Sort, x.Index, y.Index);
    }

    private static bool IsShellBoundaryRoot(ProcessRowView row) =>
        row.Name.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)
        || row.Name.Equals("explorer", StringComparison.OrdinalIgnoreCase);

    private static bool IsValidParentLink(ProcessRowView parent, ProcessRowView child) =>
        ProcessTopology.IsValidParentLink(parent, child);

    private static void SortRows(List<ProcessRowView> rows, ProcessSort sort)
    {
        int count = rows.Count;
        if (count < 2)
        {
            return;
        }

        if (count == 2)
        {
            if (Compare(rows[0], rows[1], sort, 0, 1) > 0)
            {
                (rows[0], rows[1]) = (rows[1], rows[0]);
            }

            return;
        }

        ProcessRowView[] array = s_rowViewPool.Rent(count);
        int[] indices = s_indexPool.Rent(count);
        try
        {
            rows.CopyTo(array);
            for (int i = 0; i < count; i++)
            {
                indices[i] = i;
            }

            Array.Sort(indices, 0, count, new RowViewIndexComparer(array, sort));
            for (int i = 0; i < count; i++)
            {
                rows[i] = array[indices[i]];
            }
        }
        finally
        {
            Array.Clear(array, 0, count);
            s_rowViewPool.Return(array);
            s_indexPool.Return(indices);
        }
    }

    private sealed class RowViewIndexComparer(ProcessRowView[] rows, ProcessSort sort) : IComparer<int>
    {
        public int Compare(int x, int y) => ProcessViewLogic.Compare(rows[x], rows[y], sort, x, y);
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

        Span<char> pidText = stackalloc char[10];
        if (row.Pid.TryFormat(pidText, out int pidLength, default, CultureInfo.InvariantCulture)
            && pidText[..pidLength].IndexOf(query.AsSpan(), StringComparison.OrdinalIgnoreCase) >= 0)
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

    private static int CompareText(string? a, string? b, bool descending, int ai, int bi)
    {
        bool aMissing = string.IsNullOrEmpty(a);
        bool bMissing = string.IsNullOrEmpty(b);
        if (aMissing || bMissing)
        {
            if (aMissing && bMissing)
            {
                return ai - bi;
            }

            // Missing string values are N/A and stay last in both ascending and descending order.
            return aMissing ? 1 : -1;
        }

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
