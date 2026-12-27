using System;
using System.Collections.Generic;

namespace WinTask.Domain;

/// <summary>
/// Single authoritative parent/child validity rule and reusable per-snapshot topology index.
/// Tree views, application grouping, command tree collection and Windows execution all share it
/// so PID reuse and self-links cannot produce different trees in different layers.
/// </summary>
public static class ProcessTopology
{
    public static bool IsValidParentLink(ProcessKey parentKey, ProcessKey childKey)
    {
        if (parentKey.Pid == childKey.Pid)
        {
            return false;
        }

        long parentCreation = parentKey.CreationTime100ns;
        long childCreation = childKey.CreationTime100ns;
        if (parentCreation > 0 && childCreation > 0 && parentCreation > childCreation)
        {
            return false;
        }

        return true;
    }

    public static bool IsValidParentLink(in ProcessRowView parent, in ProcessRowView child) =>
        IsValidParentLink(parent.Key, child.Key);

    public static bool IsValidParentLink(ProcessRow parent, ProcessRow child) =>
        IsValidParentLink(parent.Key, child.Key);

    public static ProcessTopologyIndex Build(IReadOnlyList<ProcessRowView> rows) =>
        ProcessTopologyIndex.Build(rows, siblingComparison: null);

    public static ProcessTopologyIndex Build(IReadOnlyList<ProcessRowView> rows, Comparison<int>? siblingComparison) =>
        ProcessTopologyIndex.Build(rows, siblingComparison);

    public static ProcessTopologyIndex Build(IReadOnlyList<ProcessRow> rows, Comparison<int>? siblingComparison = null)
    {
        var views = new ProcessRowView[rows.Count];
        for (int i = 0; i < rows.Count; i++)
        {
            views[i] = rows[i];
        }

        return ProcessTopologyIndex.Build(views, siblingComparison);
    }
}

/// <summary>
/// Immutable topology built once per snapshot in O(N): row lookup by ProcessKey, current PID map,
/// validated children lists and roots. Subtree traversal is O(K) for K descendants and cycle-safe.
/// </summary>
public sealed class ProcessTopologyIndex
{
    private readonly ProcessRowView[] _rows;
    private readonly Dictionary<ProcessKey, int> _byKey;
    private readonly Dictionary<uint, int> _byPid;
    private readonly List<int>[] _children;
    private readonly int[] _roots;

    private ProcessTopologyIndex(
        ProcessRowView[] rows,
        Dictionary<ProcessKey, int> byKey,
        Dictionary<uint, int> byPid,
        List<int>[] children,
        int[] roots)
    {
        _rows = rows;
        _byKey = byKey;
        _byPid = byPid;
        _children = children;
        _roots = roots;
    }

    public int Count => _rows.Length;

    public IReadOnlyList<int> RootIndices => _roots;

    public ProcessRowView RowAt(int index) => _rows[index];

    public IReadOnlyList<int> ChildIndices(int rowIndex) => _children[rowIndex];

    public bool TryGetRowIndex(ProcessKey key, out int index) => _byKey.TryGetValue(key, out index);

    public bool TryGetRowByPid(uint pid, out ProcessRowView row)
    {
        if (_byPid.TryGetValue(pid, out int index))
        {
            row = _rows[index];
            return true;
        }

        row = default;
        return false;
    }

    internal static ProcessTopologyIndex Build(IReadOnlyList<ProcessRowView> sourceRows, Comparison<int>? siblingComparison)
    {
        ArgumentNullException.ThrowIfNull(sourceRows);
        int count = sourceRows.Count;
        var rows = new ProcessRowView[count];
        var byKey = new Dictionary<ProcessKey, int>(count);
        var byPid = new Dictionary<uint, int>(count);
        for (int i = 0; i < count; i++)
        {
            ProcessRowView row = sourceRows[i];
            rows[i] = row;
            byKey[row.Key] = i;
            byPid[row.Key.Pid] = i;
        }

        var children = new List<int>[count];
        var roots = new List<int>(count);
        for (int i = 0; i < count; i++)
        {
            ProcessRowView row = rows[i];
            if (row.ParentPid == 0
                || row.ParentPid == row.Key.Pid
                || !byPid.TryGetValue(row.ParentPid, out int parentIndex)
                || !ProcessTopology.IsValidParentLink(rows[parentIndex], row))
            {
                roots.Add(i);
                continue;
            }

            (children[parentIndex] ??= []).Add(i);
        }

        if (siblingComparison is not null)
        {
            roots.Sort(siblingComparison);
            for (int i = 0; i < count; i++)
            {
                children[i]?.Sort(siblingComparison);
            }
        }

        for (int i = 0; i < count; i++)
        {
            children[i] ??= [];
        }

        return new ProcessTopologyIndex(rows, byKey, byPid, children, roots.ToArray());
    }

    /// <summary>Returns the root first, then its valid descendants (parent before children), cycle-safe.</summary>
    public List<ProcessRowView> GetSubtree(ProcessKey rootKey)
    {
        var result = new List<ProcessRowView>();
        if (!_byKey.TryGetValue(rootKey, out int rootIndex))
        {
            return result;
        }

        var visited = new bool[_rows.Length];
        var stack = new Stack<int>();
        stack.Push(rootIndex);
        while (stack.Count > 0)
        {
            int index = stack.Pop();
            if (visited[index])
            {
                continue;
            }

            visited[index] = true;
            result.Add(_rows[index]);
            List<int> children = _children[index];
            for (int i = children.Count - 1; i >= 0; i--)
            {
                if (!visited[children[i]])
                {
                    stack.Push(children[i]);
                }
            }
        }

        return result;
    }
}
