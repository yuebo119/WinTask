using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// Native window behavior for the borderless AwAUI main window. Borderless windows lose
/// WS_MINIMIZEBOX, so the shell's taskbar-button click (WM_SYSCOMMAND SC_MINIMIZE) is handled
/// explicitly to provide the standard "click active taskbar icon to minimize" toggle.
/// </summary>
public static unsafe class WindowsWindowBehavior
{
    private const uint WmSysCommand = 0x0112;
    private const uint WmNcDestroy = 0x0082;
    private const nuint SubclassId = 0x57544248; // WTBH
    private const uint ScMinimize = 0xF020;
    private const uint ScRestore = 0xF120;
    private const int SwMinimize = 6;
    private const int SwRestore = 9;
    private static readonly List<nint> s_applied = [];

    public static void Apply(nint hwnd)
    {
        if (hwnd == 0)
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
    }

    internal static bool IsMinimizeCommand(nuint wParam) => ((uint)wParam & 0xFFF0u) == ScMinimize;

    internal static bool IsRestoreCommand(nuint wParam) => ((uint)wParam & 0xFFF0u) == ScRestore;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint SubclassProc(nint hwnd, uint message, nuint wParam, nint lParam, nuint subclassId, nuint refData)
    {
        if (message == WmSysCommand)
        {
            if (IsMinimizeCommand(wParam))
            {
                NativeMethods.ShowWindow(hwnd, SwMinimize);
                return 0;
            }

            if (IsRestoreCommand(wParam) && NativeMethods.IsIconic(hwnd) != 0)
            {
                NativeMethods.ShowWindow(hwnd, SwRestore);
                return 0;
            }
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
