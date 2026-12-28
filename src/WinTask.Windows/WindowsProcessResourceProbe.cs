using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>Process memory counters read from PROCESS_MEMORY_COUNTERS_EX2 (working set, peak, private and shared commit).</summary>
public readonly record struct ProcessMemoryCountersSnapshot(
    long WorkingSetBytes,
    long PeakWorkingSetBytes,
    long PrivateBytes,
    long PeakPrivateBytes,
    long PrivateWorkingSetBytes,
    long SharedCommitBytes);

/// <summary>Read-only process memory/GDI resource counters used by local diagnostics and probes.</summary>
public static class WindowsProcessResourceProbe
{
    public readonly record struct ProcessResourceCounters(
        int ThreadCount,
        int HandleCount,
        uint GdiHandles,
        uint UserHandles,
        bool HasGuiResources);

    public static bool TryGetResourceCounters(Process process, out ProcessResourceCounters counters)
    {
        ArgumentNullException.ThrowIfNull(process);
        counters = default;
        try
        {
            process.Refresh();
            bool hasGui = TryGetGuiResourceCounts(process, out uint gdi, out uint user);
            counters = new ProcessResourceCounters(process.Threads.Count, process.HandleCount, gdi, user, hasGui);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return false;
        }
    }
    public static bool TryGetMemoryCounters(Process process, out ProcessMemoryCountersSnapshot counters)
    {
        ArgumentNullException.ThrowIfNull(process);
        counters = default;
        try
        {
            nint handle = process.Handle;
            var native = new NativeMethods.ProcessMemoryCountersEx2
            {
                Size = (uint)Marshal.SizeOf<NativeMethods.ProcessMemoryCountersEx2>(),
            };
            if (NativeMethods.GetProcessMemoryInfo(handle, ref native, native.Size) == 0)
            {
                return false;
            }

            long workingSet = (long)native.WorkingSetSize;
            long peakWorkingSet = (long)native.PeakWorkingSetSize;
            long privateBytes = (long)native.PrivateUsage;
            long peakPrivateBytes = (long)native.PeakPagefileUsage;
            long privateWorkingSet = (long)native.PrivateWorkingSetSize;
            long sharedCommit = (long)native.SharedCommitUsage;
            if (workingSet < 0 || peakWorkingSet < 0 || privateBytes < 0 || peakPrivateBytes < 0 || privateWorkingSet < 0 || sharedCommit < 0)
            {
                return false;
            }

            counters = new ProcessMemoryCountersSnapshot(
                workingSet,
                peakWorkingSet,
                privateBytes,
                peakPrivateBytes,
                privateWorkingSet,
                sharedCommit);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return false;
        }
    }

    public static bool TryGetPrivateWorkingSetBytes(Process process, out long bytes)
    {
        if (TryGetMemoryCounters(process, out ProcessMemoryCountersSnapshot counters))
        {
            bytes = counters.PrivateWorkingSetBytes;
            return true;
        }

        bytes = 0;
        return false;
    }

    public static bool TryGetGuiResourceCounts(Process process, out uint gdiHandles, out uint userHandles)
    {
        ArgumentNullException.ThrowIfNull(process);
        gdiHandles = 0;
        userHandles = 0;
        try
        {
            nint handle = process.Handle;
            gdiHandles = NativeMethods.GetGuiResources(handle, 0);
            userHandles = NativeMethods.GetGuiResources(handle, 1);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return false;
        }
    }
}
