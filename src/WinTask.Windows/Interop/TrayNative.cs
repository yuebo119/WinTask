using System;
using System.Runtime.InteropServices;

namespace WinTask.Windows.Interop;

[StructLayout(LayoutKind.Sequential)]
internal struct TrayPoint
{
    public int X;
    public int Y;
}

[StructLayout(LayoutKind.Sequential)]
internal struct TrayRect
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;
}

[StructLayout(LayoutKind.Sequential)]
internal struct TrayMonitorInfo
{
    public uint Size;
    public TrayRect Monitor;
    public TrayRect Work;
    public uint Flags;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct TrayWndClassEx
{
    public uint Size;
    public uint Style;
    public void* WndProc;
    public int ClassExtra;
    public int WindowExtra;
    public nint Instance;
    public nint Icon;
    public nint Cursor;
    public nint Background;
    public nint MenuName;
    public nint ClassName;
    public nint SmallIcon;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct TrayNotifyIconData
{
    public uint Size;
    public nint Window;
    public uint Id;
    public uint Flags;
    public uint CallbackMessage;
    public nint Icon;
    public fixed char Tip[128];
    public uint State;
    public uint StateMask;
    public fixed char Info[256];
    public uint Version;
    public fixed char InfoTitle[64];
    public uint InfoFlags;
    public Guid ItemGuid;
    public nint BalloonIcon;
}

[StructLayout(LayoutKind.Sequential)]
internal struct TrayNotifyIconIdentifier
{
    public uint Size;
    public nint Window;
    public uint Id;
    public Guid GuidItem;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct TrayPaintStruct
{
    public nint Hdc;
    public int Erase;
    public TrayRect Paint;
    public int Restore;
    public int IncUpdate;
    public fixed byte Reserved[32];
}

[StructLayout(LayoutKind.Sequential)]
internal struct TrayIconInfo
{
    public int IsIcon;
    public uint HotspotX;
    public uint HotspotY;
    public nint MaskBitmap;
    public nint ColorBitmap;
}

[StructLayout(LayoutKind.Sequential)]
internal struct TraySize
{
    public int Width;
    public int Height;
}

/// <summary>Win32 APIs for the tray host window, hover card and context menu (all AOT-safe P/Invoke).</summary>
internal static unsafe partial class TrayNative
{
    // ---- kernel32 ----
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint GetModuleHandleW(string? moduleName);

    // ---- user32 ----
    [LibraryImport("user32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial ushort RegisterClassExW(TrayWndClassEx* windowClass);

    [LibraryImport("user32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint CreateWindowExW(
        uint exStyle,
        string className,
        string windowName,
        uint style,
        int x,
        int y,
        int width,
        int height,
        nint parent,
        nint menu,
        nint instance,
        nint param);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint DefWindowProcW(nint window, uint message, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    internal static partial int DestroyWindow(nint window);

    [LibraryImport("user32.dll")]
    internal static partial int ShowWindow(nint window, int command);

    [LibraryImport("user32.dll")]
    internal static partial int SetForegroundWindow(nint window);

    [LibraryImport("user32.dll")]
    internal static partial int PostMessageW(nint window, uint message, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    internal static partial int GetCursorPos(out TrayPoint point);

    [LibraryImport("user32.dll")]
    internal static partial int ScreenToClient(nint window, ref TrayPoint point);

    [LibraryImport("user32.dll")]
    internal static partial nint GetCursor();

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint RegisterWindowMessageW(string name);

    [LibraryImport("user32.dll")]
    internal static partial nuint SetTimer(nint window, nuint id, uint elapse, nint timerProc);

    [LibraryImport("user32.dll")]
    internal static partial int KillTimer(nint window, nuint id);

    [LibraryImport("user32.dll")]
    internal static partial int GetWindowRect(nint window, out TrayRect rect);

    [LibraryImport("user32.dll")]
    internal static partial int SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll")]
    internal static partial int SetWindowRgn(nint window, nint region, int redraw);

    [LibraryImport("comctl32.dll", SetLastError = true)]
    internal static partial int SetWindowSubclass(
        nint window,
        delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nuint, nuint, nint> subclassProc,
        nuint subclassId,
        nuint refData);

    [LibraryImport("comctl32.dll")]
    internal static partial int RemoveWindowSubclass(
        nint window,
        delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nuint, nuint, nint> subclassProc,
        nuint subclassId);

    [LibraryImport("comctl32.dll")]
    internal static partial nint DefSubclassProc(nint window, uint message, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    internal static partial nint MonitorFromPoint(TrayPoint point, uint flags);

    [LibraryImport("user32.dll")]
    internal static partial int GetMonitorInfoW(nint monitor, TrayMonitorInfo* info);

    [LibraryImport("user32.dll")]
    internal static partial uint GetDpiForWindow(nint window);

    [LibraryImport("user32.dll")]
    internal static partial uint GetDpiForSystem();

    [LibraryImport("user32.dll")]
    internal static partial nint BeginPaint(nint window, TrayPaintStruct* paint);

    [LibraryImport("user32.dll")]
    internal static partial int EndPaint(nint window, TrayPaintStruct* paint);

    [LibraryImport("user32.dll")]
    internal static partial int InvalidateRect(nint window, TrayRect* rect, int erase);

    [LibraryImport("user32.dll")]
    internal static partial int GetClientRect(nint window, out TrayRect rect);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int DrawTextW(nint dc, string text, int length, TrayRect* rect, uint format);

    [LibraryImport("user32.dll")]
    internal static partial nint CreatePopupMenu();

    [LibraryImport("user32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int AppendMenuW(nint menu, uint flags, nuint id, string? text);

    [LibraryImport("user32.dll")]
    internal static partial int DestroyMenu(nint menu);

    [LibraryImport("user32.dll")]
    internal static partial int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint parameters);

    [LibraryImport("user32.dll")]
    internal static partial int FillRect(nint dc, TrayRect* rect, nint brush);

    [LibraryImport("user32.dll")]
    internal static partial int FrameRect(nint dc, TrayRect* rect, nint brush);

    // ---- shell32 ----
    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int Shell_NotifyIconW(uint message, TrayNotifyIconData* data);

    [LibraryImport("shell32.dll")]
    internal static partial int Shell_NotifyIconGetRect(TrayNotifyIconIdentifier* identifier, out TrayRect rect);

    // ---- gdi32 ----
    [LibraryImport("gdi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint CreateFontW(
        int height,
        int width,
        int escapement,
        int orientation,
        int weight,
        uint italic,
        uint underline,
        uint strikeOut,
        uint charSet,
        uint outputPrecision,
        uint clipPrecision,
        uint quality,
        uint pitchAndFamily,
        string faceName);

    [LibraryImport("gdi32.dll")]
    internal static partial nint SelectObject(nint dc, nint gdiObject);

    [LibraryImport("gdi32.dll")]
    internal static partial int DeleteObject(nint gdiObject);

    [LibraryImport("gdi32.dll")]
    internal static partial int SetBkMode(nint dc, int mode);

    [LibraryImport("gdi32.dll")]
    internal static partial uint SetTextColor(nint dc, uint color);

    [LibraryImport("gdi32.dll")]
    internal static partial nint CreateSolidBrush(uint color);

    [LibraryImport("gdi32.dll")]
    internal static partial nint CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);

    [LibraryImport("gdi32.dll")]
    internal static partial nint CreateCompatibleDC(nint dc);

    [LibraryImport("gdi32.dll")]
    internal static partial int DeleteDC(nint dc);

    [LibraryImport("gdi32.dll")]
    internal static partial nint CreateCompatibleBitmap(nint dc, int width, int height);

    [LibraryImport("gdi32.dll")]
    internal static partial int BitBlt(nint destination, int x, int y, int width, int height, nint source, int sourceX, int sourceY, uint rop);

    [LibraryImport("gdi32.dll", SetLastError = true)]
    internal static partial nint CreateDIBSection(nint dc, BitmapInfo* info, uint usage, void** bits, nint section, uint offset);

    [LibraryImport("gdi32.dll", SetLastError = true)]
    internal static partial nint CreateBitmap(int width, int height, uint planes, uint bitCount, void* bits);

    [LibraryImport("gdi32.dll", SetLastError = true)]
    internal static partial int SetBitmapBits(nint bitmap, uint size, void* bits);

    [LibraryImport("gdi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int GetTextExtentPoint32W(nint dc, string text, int length, out TraySize size);

    [LibraryImport("gdi32.dll")]
    internal static partial int FillRgn(nint dc, nint region, nint brush);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial nint CreateIconIndirect(TrayIconInfo* info);

    [LibraryImport("user32.dll")]
    internal static partial nint GetDC(nint window);

    [LibraryImport("user32.dll")]
    internal static partial int ReleaseDC(nint window, nint dc);
}
