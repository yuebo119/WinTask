using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using WinTask.Domain;
using WinTask.Engine;

namespace WinTask.Performance;

/// <summary>E05 probe: full List-view sort vs cached-order rebind at 100/1000/3000 rows.</summary>
internal static class ListOrderProbe
{
    public static string Run()
    {
        var lines = new List<string>();
        foreach (int rowCount in new[] { 100, 1000, 3000 })
        {
            ProcessColumns columns = ProcessRowFactory.CreateSyntheticColumns(rowCount);
            var rows = new ProcessRowCollection(columns, columns.Count);
            var sort = new ProcessSort(ProcessColumnKey.Name, Descending: false);
            ProcessViewRow[] baseline = ProcessViewLogic.BuildView(
                rows,
                null,
                sort,
                ProcessViewMode.List,
                null,
                null,
                ProcessGroupingMode.ExecutableName,
                ProcessPartitionMode.Sections,
                null,
                null);
            var keys = new ProcessKey[rows.Count];
            for (int i = 0; i < rows.Count; i++)
            {
                keys[i] = rows[i].Key;
            }

            var ranks = new Dictionary<ProcessKey, int>(baseline.Length);
            for (int i = 0; i < baseline.Length; i++)
            {
                ranks[baseline[i].Key] = i;
            }

            int iterations = rowCount <= 100 ? 200 : rowCount <= 1000 ? 50 : 20;
            for (int i = 0; i < 3; i++)
            {
                GC.KeepAlive(ProcessViewLogic.BuildView(
                    rows, null, sort, ProcessViewMode.List, null, null,
                    ProcessGroupingMode.ExecutableName, ProcessPartitionMode.Sections, null, null));
                if (!ProcessViewLogic.TryRebindListRows(
                    rows, baseline, keys, ranks, sort, ProcessGroupingMode.ExecutableName, out ProcessViewRow[] warm))
                {
                    throw new InvalidOperationException("list order rebind unexpectedly failed");
                }

                GC.KeepAlive(warm);
            }

            long fullAllocBefore = GC.GetAllocatedBytesForCurrentThread();
            long fullStart = Stopwatch.GetTimestamp();
            for (int i = 0; i < iterations; i++)
            {
                ProcessViewRow[] result = ProcessViewLogic.BuildView(
                    rows, null, sort, ProcessViewMode.List, null, null,
                    ProcessGroupingMode.ExecutableName, ProcessPartitionMode.Sections, null, null);
                GC.KeepAlive(result);
            }

            double fullMs = Stopwatch.GetElapsedTime(fullStart).TotalMilliseconds / iterations;
            long fullAlloc = (GC.GetAllocatedBytesForCurrentThread() - fullAllocBefore) / iterations;

            long rebindAllocBefore = GC.GetAllocatedBytesForCurrentThread();
            long rebindStart = Stopwatch.GetTimestamp();
            for (int i = 0; i < iterations; i++)
            {
                if (!ProcessViewLogic.TryRebindListRows(
                    rows, baseline, keys, ranks, sort, ProcessGroupingMode.ExecutableName, out ProcessViewRow[] reused))
                {
                    throw new InvalidOperationException("list order rebind unexpectedly failed");
                }

                GC.KeepAlive(reused);
            }

            double rebindMs = Stopwatch.GetElapsedTime(rebindStart).TotalMilliseconds / iterations;
            long rebindAlloc = (GC.GetAllocatedBytesForCurrentThread() - rebindAllocBefore) / iterations;
            lines.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"rows={rowCount} iterations={iterations} full_ms={fullMs:0.0000} reuse_ms={rebindMs:0.0000} full_alloc_bytes={fullAlloc} reuse_alloc_bytes={rebindAlloc}"));
        }

        return string.Join('\n', lines);
    }
}
