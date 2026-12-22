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
    ProcessKey IconSourceKey = default)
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
            ProcessViewMode.Apps => BuildAppsView(filtered, sort, collapsedGroups, string.IsNullOrWhiteSpace(search) ? false : true),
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

    private static readonly HashSet<string> s_windowsProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "System Idle Process", "Registry", "Memory Compression", "Secure System", "System Interrupts",
        "smss.exe", "csrss.exe", "wininit.exe", "services.exe", "lsass.exe", "winlogon.exe", "fontdrvhost.exe",
        "dwm.exe", "svchost.exe", "WUDFHost.exe", "LsaIso.exe",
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
        bool searching)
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

        var appGroups = new Dictionary<string, List<ProcessRowView>>(StringComparer.OrdinalIgnoreCase);
        var appOrder = new List<string>();
        var background = new List<ProcessRowView>();
        var windows = new List<ProcessRowView>();
        for (int i = 0; i < rows.Count; i++)
        {
            ProcessRowView row = rows[i];
            string key = GroupKeyOf(row);
            bool isWindows = IsWindowsProcess(row);
            bool isApp = !isWindows && (row.HasVisibleWindow || (groupHasWindow.TryGetValue(key, out bool hasWindow) && hasWindow));
            if (isWindows)
            {
                windows.Add(row);
            }
            else if (isApp)
            {
                if (!appGroups.TryGetValue(key, out List<ProcessRowView>? members))
                {
                    members = [];
                    appGroups.Add(key, members);
                    appOrder.Add(key);
                }

                members.Add(row);
            }
            else
            {
                background.Add(row);
            }
        }

        var result = new List<ProcessViewRow>(rows.Count + appOrder.Count + 3);

        // Apps: multi-process apps collapse as groups; single-process apps stay a plain row like Task Manager.
        var appEntries = new List<AppEntry>(appOrder.Count);
        for (int i = 0; i < appOrder.Count; i++)
        {
            string key = appOrder[i];
            List<ProcessRowView> members = appGroups[key];
            SortRows(members, sort);
            if (members.Count == 1)
            {
                ProcessRowView member = members[0];
                ProcessRow display = member.ToRow() with { Name = key, GroupName = key };
                var displayView = new ProcessRowView(display);
                appEntries.Add(new AppEntry(display, displayView, members, IsGroup: false, i));
            }
            else
            {
                appEntries.Add(new AppEntry(Aggregate(key, members), default, members, IsGroup: true, i));
            }
        }

        SortAppEntries(appEntries, sort);
        if (appEntries.Count > 0)
        {
            result.Add(SectionHeader("应用", "section:apps", appEntries.Count));
            for (int i = 0; i < appEntries.Count; i++)
            {
                AppEntry entry = appEntries[i];
                if (!entry.IsGroup)
                {
                    result.Add(new ProcessViewRow(ProcessViewRowKind.Process, entry.Single, 0, 0, true, entry.Aggregate.GroupName ?? entry.Aggregate.Name));
                    continue;
                }

                string key = entry.Aggregate.GroupName ?? entry.Aggregate.Name;
                bool expanded = searching || collapsedGroups is null || !collapsedGroups.Contains(key);
                result.Add(new ProcessViewRow(ProcessViewRowKind.GroupHeader, entry.Aggregate, 0, entry.Members.Count, expanded, key, entry.Members[0].Key));
                if (!expanded)
                {
                    continue;
                }

                for (int m = 0; m < entry.Members.Count; m++)
                {
                    result.Add(new ProcessViewRow(ProcessViewRowKind.Process, entry.Members[m], 1, 0, true, key));
                }
            }
        }

        SortRows(background, sort);
        if (background.Count > 0)
        {
            result.Add(SectionHeader("后台进程", "section:background", background.Count));
            for (int i = 0; i < background.Count; i++)
            {
                result.Add(new ProcessViewRow(ProcessViewRowKind.Process, background[i], 0, 0, true, GroupKeyOf(background[i])));
            }
        }

        SortRows(windows, sort);
        if (windows.Count > 0)
        {
            result.Add(SectionHeader("Windows 进程", "section:windows", windows.Count));
            for (int i = 0; i < windows.Count; i++)
            {
                result.Add(new ProcessViewRow(ProcessViewRowKind.Process, windows[i], 0, 0, true, GroupKeyOf(windows[i])));
            }
        }

        return result.ToArray();
    }

    private readonly record struct AppEntry(
        ProcessRow Aggregate,
        ProcessRowView Single,
        List<ProcessRowView> Members,
        bool IsGroup,
        int FirstIndex);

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

        // Task Manager shows the primary window process status on the group row; the (N)
        // suffix already carries the member count next to the name.
        string status = members.Count > 0 ? members[0].Status : "正在运行";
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

    private static void SortAppEntries(List<AppEntry> entries, ProcessSort sort)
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

        var copy = new AppEntry[entries.Count];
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
        || (row.GroupName is not null && row.GroupName.Contains(query, StringComparison.OrdinalIgnoreCase))
        || (row.UserName is not null && row.UserName.Contains(query, StringComparison.OrdinalIgnoreCase))
        || (row.Publisher is not null && row.Publisher.Contains(query, StringComparison.OrdinalIgnoreCase))
        || (row.GpuEngine is not null && row.GpuEngine.Contains(query, StringComparison.OrdinalIgnoreCase));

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
            ProcessColumnKey.Name => CompareText(a.Name, b.Name, sort.Descending, ai, bi),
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
