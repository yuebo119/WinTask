using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// Forces one synchronous paint of the main window. The software renderer keeps its frame in an
/// offscreen surface, so a state refresh that does not otherwise trigger a native WM_PAINT can
/// leave the visible window on an older frame even though the model already has the new snapshot.
/// </summary>
public static class WindowsWindowRedraw
{
    private const uint RdwInvalidate = 0x0001;
    private const uint RdwAllChildren = 0x0080;
    private const uint RdwUpdateNow = 0x0100;

    public static bool Request(nint hwnd) =>
        hwnd != 0 && NativeMethods.RedrawWindow(hwnd, 0, 0, RdwInvalidate | RdwAllChildren | RdwUpdateNow) != 0;
}
