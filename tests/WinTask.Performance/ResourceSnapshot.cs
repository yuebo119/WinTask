using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using WinTask.Domain;

namespace WinTask.Performance;

/// <summary>Memory and handle counters captured at a probe boundary for the A05 baseline.</summary>
public sealed record ResourceSnapshot(
    double WorkingSetMb,
    double? PrivateWorkingSetMb,
    double PrivateBytesMb,
    double GcHeapSizeMb,
    double GcCommittedMb,
    double GcLiveMb,
    double? GcLohMb,
    double? AllocationRateMbPerSec,
    double GcPauseTotalMs,
    int ThreadCount,
    int HandleCount,
    uint? GdiHandles,
    uint? UserHandles,
    int? SnapshotOutstanding,
    long? QueueRetainedBytes,
    int? IconCachedProcesses,
    int? IconCachedPaths,
    double? TextureEstimateMb,
    double? SqliteCacheMb,
    string Notes);

public static partial class ResourceCollector
{
    public static ResourceSnapshot Capture(
        Process process,
        long? allocatedBeforeBytes = null,
        double elapsedSeconds = 0,
        SnapshotPool? pool = null,
        int? iconProcesses = null,
        int? iconPaths = null,
        double? textureMb = null,
        double? sqliteCacheMb = null,
        string? notes = null)
    {
        ArgumentNullException.ThrowIfNull(process);
        process.Refresh();
        var noteParts = new System.Collections.Generic.List<string>();
        double? privateWorkingSetMb = null;
        if (TryGetPrivateWorkingSetBytes(process, out long privateWorkingSetBytes))
        {
            privateWorkingSetMb = privateWorkingSetBytes / 1048576d;
        }
        else
        {
            noteParts.Add("privateWorkingSet=unavailable");
        }

        uint? gdi = null;
        uint? user = null;
        if (TryGetGuiResources(process, out uint gdiCount, out uint userCount))
        {
            gdi = gdiCount;
            user = userCount;
        }
        else
        {
            noteParts.Add("gdi/user=unavailable");
        }

        GCMemoryInfo gcInfo = GC.GetGCMemoryInfo();
        long liveBytes = GC.GetTotalMemory(false);
        if (gcInfo.HeapSizeBytes == 0 || gcInfo.TotalCommittedBytes == 0)
        {
            // Before the first GC, GCMemoryInfo may not have populated heap/commit totals yet.
            noteParts.Add("gcMemoryInfoZeroFallbackToGcTotalMemory");
        }

        long heapSizeBytes = gcInfo.HeapSizeBytes > 0 ? (long)gcInfo.HeapSizeBytes : liveBytes;
        long committedBytes = gcInfo.TotalCommittedBytes > 0 ? (long)gcInfo.TotalCommittedBytes : liveBytes;
        double? lohMb = gcInfo.GenerationInfo.Length > 3
            ? gcInfo.GenerationInfo[3].SizeAfterBytes / 1048576d
            : null;
        double? allocationRate = allocatedBeforeBytes.HasValue && elapsedSeconds > 0.0001
            ? Math.Max(0L, GC.GetTotalAllocatedBytes(precise: true) - allocatedBeforeBytes.Value) / 1048576d / elapsedSeconds
            : null;
        if (!allocatedBeforeBytes.HasValue)
        {
            noteParts.Add("allocationRate=requires-before-marker");
        }

        if (sqliteCacheMb is null)
        {
            noteParts.Add("sqliteCache=not-exposed");
        }

        noteParts.Add("queueRetainedBytes=not-instrumented-until-C05");
        if (notes is not null)
        {
            noteParts.Add(notes);
        }

        return new ResourceSnapshot(
            process.WorkingSet64 / 1048576d,
            privateWorkingSetMb,
            process.PrivateMemorySize64 / 1048576d,
            heapSizeBytes / 1048576d,
            committedBytes / 1048576d,
            liveBytes / 1048576d,
            lohMb,
            allocationRate,
            GC.GetTotalPauseDuration().TotalMilliseconds,
            process.Threads.Count,
            process.HandleCount,
            gdi,
            user,
            pool?.Outstanding,
            null,
            iconProcesses,
            iconPaths,
            textureMb,
            sqliteCacheMb,
            string.Join(';', noteParts));
    }

    private static bool TryGetPrivateWorkingSetBytes(Process process, out long bytes)
    {
        bytes = 0;
        try
        {
            nint handle = process.Handle;
            var counters = new ProcessMemoryCountersEx2
            {
                Size = (uint)Marshal.SizeOf<ProcessMemoryCountersEx2>(),
            };
            if (GetProcessMemoryInfo(handle, ref counters, counters.Size) == 0)
            {
                return false;
            }

            bytes = (long)counters.PrivateWorkingSetSize;
            return bytes >= 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return false;
        }
    }

    private static bool TryGetGuiResources(Process process, out uint gdi, out uint user)
    {
        gdi = 0;
        user = 0;
        try
        {
            nint handle = process.Handle;
            gdi = GetGuiResources(handle, 0);
            user = GetGuiResources(handle, 1);
            return gdi != 0 || user != 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessMemoryCountersEx2
    {
        public uint Size;
        public uint PageFaultCount;
        public nuint PeakWorkingSetSize;
        public nuint WorkingSetSize;
        public nuint QuotaPeakPagedPoolUsage;
        public nuint QuotaPagedPoolUsage;
        public nuint QuotaPeakNonPagedPoolUsage;
        public nuint QuotaNonPagedPoolUsage;
        public nuint PagefileUsage;
        public nuint PeakPagefileUsage;
        public nuint PrivateUsage;
        public nuint PrivateWorkingSetSize;
        public ulong SharedCommitUsage;
    }

    [LibraryImport("psapi.dll", SetLastError = true, EntryPoint = "GetProcessMemoryInfo")]
    private static partial int GetProcessMemoryInfo(nint process, ref ProcessMemoryCountersEx2 counters, uint size);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial uint GetGuiResources(nint process, uint flags);
}
