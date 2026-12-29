using System;
using System.Collections.Generic;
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
            if (privateWorkingSet == 0 && TryReadPrivateWorkingSetFromPdh(process.Id, out long fallbackPrivateWorkingSet))
            {
                privateWorkingSet = fallbackPrivateWorkingSet;
            }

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

    /// <summary>
    /// Fallback for Windows builds before PROCESS_MEMORY_COUNTERS_EX2 support (Windows 10 22H2
    /// without the September 2023 update, Windows Server 2022): read the standard process
    /// performance counter so the private working set stays available and nonzero.
    /// </summary>
    private static bool TryReadPrivateWorkingSetFromPdh(int pid, out long bytes)
    {
        bytes = 0;
        if (NativeMethods.PdhOpenQueryW(null, 0, out nint query) != 0 || query == 0)
        {
            return false;
        }

        try
        {
            if (NativeMethods.PdhAddEnglishCounterW(query, @"\Process(*)\ID Process", 0, out nint idCounter) != 0 || idCounter == 0)
            {
                return false;
            }

            if (NativeMethods.PdhAddEnglishCounterW(query, @"\Process(*)\Working Set - Private", 0, out nint workingSetCounter) != 0 || workingSetCounter == 0)
            {
                return false;
            }

            if (NativeMethods.PdhCollectQueryData(query) != 0)
            {
                return false;
            }

            byte[]? idScratch = null;
            byte[]? workingSetScratch = null;
            List<(string Name, double Value)> ids = PdhUtil.ReadArray(idCounter, ref idScratch);
            List<(string Name, double Value)> workingSets = PdhUtil.ReadArray(workingSetCounter, ref workingSetScratch);
            if (ids.Count == 0 || workingSets.Count == 0)
            {
                return false;
            }

            var byInstance = new Dictionary<string, double>(workingSets.Count, StringComparer.Ordinal);
            for (int i = 0; i < workingSets.Count; i++)
            {
                byInstance[workingSets[i].Name] = workingSets[i].Value;
            }

            for (int i = 0; i < ids.Count; i++)
            {
                if (Math.Abs(ids[i].Value - pid) < 0.5d
                    && byInstance.TryGetValue(ids[i].Name, out double value)
                    && value > 0d
                    && double.IsFinite(value))
                {
                    bytes = (long)Math.Round(value, MidpointRounding.AwayFromZero);
                    return bytes > 0;
                }
            }

            return false;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or ArgumentException)
        {
            return false;
        }
        finally
        {
            NativeMethods.PdhCloseQuery(query);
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
