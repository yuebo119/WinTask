using System;
using System.Collections.Generic;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>Pure filtering/sorting logic shared by UI and tests. N/A values always sort last.</summary>
public static class ProcessViewLogic
{
    public static ProcessRow[] FilterAndSort(IReadOnlyList<ProcessRow> rows, string? search, ProcessSort sort)
    {
        ArgumentNullException.ThrowIfNull(rows);

        string? query = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        var filtered = new List<ProcessRow>(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            ProcessRow row = rows[i];
            if (query is not null && !Matches(row, query))
            {
                continue;
            }

            filtered.Add(row);
        }

        ProcessRow[] result = filtered.ToArray();
        if (result.Length < 2)
        {
            return result;
        }

        int[] indices = new int[result.Length];
        for (int i = 0; i < indices.Length; i++)
        {
            indices[i] = i;
        }

        Array.Sort(indices, (a, b) => Compare(result[a], result[b], sort, a, b));

        ProcessRow[] sorted = new ProcessRow[result.Length];
        for (int i = 0; i < indices.Length; i++)
        {
            sorted[i] = result[indices[i]];
        }

        return sorted;
    }

    private static bool Matches(ProcessRow row, string query) =>
        row.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
        || row.Status.Contains(query, StringComparison.OrdinalIgnoreCase)
        || (row.Path is not null && row.Path.Contains(query, StringComparison.OrdinalIgnoreCase))
        || (row.GroupName is not null && row.GroupName.Contains(query, StringComparison.OrdinalIgnoreCase));

    private static int Compare(ProcessRow a, ProcessRow b, ProcessSort sort, int ai, int bi)
    {
        return sort.Key switch
        {
            ProcessColumnKey.Name => CompareText(a.Name, b.Name, sort.Descending, ai, bi),
            ProcessColumnKey.Status => CompareText(a.Status, b.Status, sort.Descending, ai, bi),
            ProcessColumnKey.Cpu => CompareNumber(a.CpuPercent, b.CpuPercent, sort.Descending, ai, bi),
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
