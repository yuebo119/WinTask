using System;
using System.Collections.Generic;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>Pure selection math for the process table (single, Ctrl toggle, Shift range, select all).</summary>
public static class SelectionLogic
{
    public static void ApplyClick(
        IReadOnlyList<ProcessRowView> rows,
        HashSet<ProcessKey> selected,
        ref ProcessKey? anchor,
        ProcessKey clicked,
        bool ctrl,
        bool shift)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(selected);

        if (shift && anchor is { } start)
        {
            int from = IndexOf(rows, start);
            int to = IndexOf(rows, clicked);
            if (from >= 0 && to >= 0)
            {
                if (!ctrl)
                {
                    selected.Clear();
                }

                int lo = Math.Min(from, to);
                int hi = Math.Max(from, to);
                for (int i = lo; i <= hi; i++)
                {
                    selected.Add(rows[i].Key);
                }

                return;
            }
        }

        if (ctrl)
        {
            if (!selected.Remove(clicked))
            {
                selected.Add(clicked);
            }
        }
        else
        {
            selected.Clear();
            selected.Add(clicked);
        }

        anchor = clicked;
    }

    /// <summary>Selects a group's member rows; a second click with Ctrl removes the whole group.</summary>
    public static void SelectGroup(
        IReadOnlyList<ProcessRowView> rows,
        HashSet<ProcessKey> selected,
        string groupKey,
        bool additive,
        ProcessGroupingMode groupingMode = ProcessGroupingMode.AppIdentityTree,
        ProcessViewLogic.ProcessGroupingModel? groupingModel = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(selected);
        ProcessViewLogic.ProcessGroupingModel? model = groupingMode == ProcessGroupingMode.AppIdentityTree
            ? groupingModel ?? ProcessViewLogic.BuildGroupingModel(rows)
            : null;

        // Selection must use the same authoritative member list as the group header, context menu
        // and detail sheet. Scanning row group keys can include singles or non-grouped objects
        // (e.g. a lone python.exe sharing the executable base key, or Windows hosts in exe mode).
        IReadOnlyList<ProcessViewLogic.ProcessGroupMember> members = model is not null
            ? model.GetMembers(groupKey)
            : ProcessViewLogic.GetGroupMembers(rows, groupingMode, groupKey);
        if (members.Count == 0)
        {
            if (model is null)
            {
                return;
            }

            // Compatibility for synthetic rows whose GroupKey is not an actual tree group in the
            // unified model: keep the legacy key comparison, which cannot collide for real groups.
            bool LegacyMatches(ProcessRowView row) =>
                model.TryGetRowGroupKey(row.Key, out string key)
                && string.Equals(key, groupKey, StringComparison.OrdinalIgnoreCase);
            bool legacyAll = true;
            bool legacyAny = false;
            for (int i = 0; i < rows.Count; i++)
            {
                if (!LegacyMatches(rows[i]))
                {
                    continue;
                }

                legacyAny = true;
                if (!selected.Contains(rows[i].Key))
                {
                    legacyAll = false;
                    break;
                }
            }

            if (!legacyAny)
            {
                return;
            }

            if (!additive)
            {
                selected.Clear();
            }

            bool legacyRemove = additive && legacyAll;
            for (int i = 0; i < rows.Count; i++)
            {
                if (!LegacyMatches(rows[i]))
                {
                    continue;
                }

                if (legacyRemove)
                {
                    selected.Remove(rows[i].Key);
                }
                else
                {
                    selected.Add(rows[i].Key);
                }
            }

            return;
        }

        bool allSelected = true;
        for (int i = 0; i < members.Count; i++)
        {
            if (!selected.Contains(members[i].Row.Key))
            {
                allSelected = false;
                break;
            }
        }

        if (!additive)
        {
            selected.Clear();
        }

        bool remove = additive && allSelected;
        for (int i = 0; i < members.Count; i++)
        {
            ProcessKey key = members[i].Row.Key;
            if (remove)
            {
                selected.Remove(key);
            }
            else
            {
                selected.Add(key);
            }
        }
    }

    /// <summary>Task Manager style type-ahead: finds the next selectable row whose display name starts with prefix, wrapping around.</summary>
    public static int FindTypeAheadRow(IReadOnlyList<ProcessViewRow> rows, string prefix, int startIndex)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count == 0 || string.IsNullOrEmpty(prefix))
        {
            return -1;
        }

        int count = rows.Count;
        int start = ((startIndex % count) + count) % count;
        for (int step = 0; step < count; step++)
        {
            int index = (start + step) % count;
            ProcessViewRow row = rows[index];
            if (row.IsSection)
            {
                continue;
            }

            if (row.Row.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                || (row.Row.DisplayName is not null && row.Row.DisplayName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                || (row.Row.ApplicationName is not null && row.Row.ApplicationName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>Task Manager style type-ahead for flat named lists (services, startup items, connections).</summary>
    public static int FindTypeAheadIndex(IReadOnlyList<string> names, string prefix, int startIndex)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (names.Count == 0 || string.IsNullOrEmpty(prefix))
        {
            return -1;
        }

        int count = names.Count;
        int start = ((startIndex % count) + count) % count;
        for (int step = 0; step < count; step++)
        {
            int index = (start + step) % count;
            if (names[index].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        return -1;
    }

    public static void SelectAll(IReadOnlyList<ProcessRowView> rows, HashSet<ProcessKey> selected)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(selected);
        for (int i = 0; i < rows.Count; i++)
        {
            selected.Add(rows[i].Key);
        }
    }

    /// <summary>Removes selection entries whose ProcessKey is no longer present (PID reuse safe).</summary>
    public static int PruneStale(IReadOnlyList<ProcessRowView> rows, HashSet<ProcessKey> selected)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(selected);
        var live = new HashSet<ProcessKey>(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            live.Add(rows[i].Key);
        }

        var stale = new List<ProcessKey>();
        foreach (ProcessKey key in selected)
        {
            if (!live.Contains(key))
            {
                stale.Add(key);
            }
        }

        for (int i = 0; i < stale.Count; i++)
        {
            selected.Remove(stale[i]);
        }

        return stale.Count;
    }

    // Compatibility overloads for tests and callers holding ProcessRow arrays.

    public static void ApplyClick(
        IReadOnlyList<ProcessRow> rows,
        HashSet<ProcessKey> selected,
        ref ProcessKey? anchor,
        ProcessKey clicked,
        bool ctrl,
        bool shift) =>
        ApplyClick(Wrap(rows), selected, ref anchor, clicked, ctrl, shift);

    public static void SelectGroup(
        IReadOnlyList<ProcessRow> rows,
        HashSet<ProcessKey> selected,
        string groupKey,
        bool additive) =>
        SelectGroup(Wrap(rows), selected, groupKey, additive);

    public static void SelectAll(IReadOnlyList<ProcessRow> rows, HashSet<ProcessKey> selected) =>
        SelectAll(Wrap(rows), selected);

    public static int PruneStale(IReadOnlyList<ProcessRow> rows, HashSet<ProcessKey> selected) =>
        PruneStale(Wrap(rows), selected);

    private static ProcessRowView[] Wrap(IReadOnlyList<ProcessRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var views = new ProcessRowView[rows.Count];
        for (int i = 0; i < rows.Count; i++)
        {
            views[i] = rows[i];
        }

        return views;
    }

    private static int IndexOf(IReadOnlyList<ProcessRowView> rows, ProcessKey key)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].Key.Equals(key))
            {
                return i;
            }
        }

        return -1;
    }
}
