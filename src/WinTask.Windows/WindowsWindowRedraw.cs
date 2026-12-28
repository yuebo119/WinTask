using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// Requests one asynchronous native paint of the main window. The software renderer keeps its
/// frame in an offscreen surface, and its small sentinel invalidation can leave the visible window
/// on an older frame; invalidating a small interior rect makes the normal message loop deliver
/// WM_PAINT while the renderer still blits only its own dirty damage.
/// </summary>
public static class WindowsWindowRedraw
{
    public static unsafe bool Request(nint hwnd)
    {
        if (hwnd == 0)
        {
            return false;
        }

        NativeMethods.Rect32 rect = new()
        {
            Left = 16,
            Top = 16,
            Right = 24,
            Bottom = 24,
        };
        return NativeMethods.InvalidateRect(hwnd, &rect, 0) != 0;
    }
}
