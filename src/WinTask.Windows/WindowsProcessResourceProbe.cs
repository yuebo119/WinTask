using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>Read-only process memory/GDI resource counters used by local diagnostics and probes.</summary>
public static class WindowsProcessResourceProbe
{
    public static bool TryGetPrivateWorkingSetBytes(Process process, out long bytes)
    {
        ArgumentNullException.ThrowIfNull(process);
        bytes = 0;
        try
        {
            nint handle = process.Handle;
            var counters = new NativeMethods.ProcessMemoryCountersEx2
            {
                Size = (uint)Marshal.SizeOf<NativeMethods.ProcessMemoryCountersEx2>(),
            };
            if (NativeMethods.GetProcessMemoryInfo(handle, ref counters, counters.Size) == 0)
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
            return gdiHandles != 0 || userHandles != 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return false;
        }
    }
}
