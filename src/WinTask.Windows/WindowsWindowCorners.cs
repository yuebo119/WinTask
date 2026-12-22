using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// Subtle rounded outer window corners. Windows 11 uses DWM corner preferences through AwAUI;
/// Windows 10 lacks that attribute, so a DPI-aware rounded window region is kept in sync via WM_SIZE.
/// </summary>
public static unsafe class WindowsWindowCorners
{
    private const uint WmSize = 0x0005;
    private const uint WmDpiChanged = 0x02E0;
    private const uint WmNcDestroy = 0x0082;
    private const nuint SubclassId = 0x57544352;
    private const double LogicalRadius = 6.0;
    private static readonly List<nint> s_applied = [];

    public static void Apply(nint hwnd)
    {
        if (hwnd == 0 || OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            return;
        }

        lock (s_applied)
        {
            if (s_applied.Contains(hwnd))
            {
                return;
            }

            TrayNative.SetWindowSubclass(hwnd, &SubclassProc, SubclassId, 0);
            s_applied.Add(hwnd);
        }

        UpdateRegion(hwnd);
    }

    private static void UpdateRegion(nint hwnd)
    {
        if (hwnd == 0)
        {
            return;
        }

        if (NativeMethods.IsZoomed(hwnd) != 0)
        {
            TrayNative.SetWindowRgn(hwnd, 0, 1);
            return;
        }

        if (TrayNative.GetWindowRect(hwnd, out TrayRect rect) == 0)
        {
            return;
        }

        int width = rect.Right - rect.Left;
        int height = rect.Bottom - rect.Top;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        uint dpi = TrayNative.GetDpiForWindow(hwnd);
        if (dpi == 0)
        {
            dpi = 96;
        }

        int radius = Math.Max(4, (int)Math.Round(LogicalRadius * dpi / 96.0));
        nint region = TrayNative.CreateRoundRectRgn(0, 0, width + 1, height + 1, radius * 2, radius * 2);
        if (region == 0)
        {
            return;
        }

        if (TrayNative.SetWindowRgn(hwnd, region, 1) == 0)
        {
            TrayNative.DeleteObject(region);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint SubclassProc(nint hwnd, uint message, nuint wParam, nint lParam, nuint subclassId, nuint refData)
    {
        if (message is WmSize or WmDpiChanged)
        {
            UpdateRegion(hwnd);
        }
        else if (message == WmNcDestroy)
        {
            TrayNative.RemoveWindowSubclass(hwnd, &SubclassProc, subclassId);
            lock (s_applied)
            {
                s_applied.Remove(hwnd);
            }
        }

        return TrayNative.DefSubclassProc(hwnd, message, wParam, lParam);
    }
}
