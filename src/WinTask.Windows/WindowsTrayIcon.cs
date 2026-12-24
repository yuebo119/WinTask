using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>One entry of the native tray context menu. A null label renders a separator.</summary>
public sealed record TrayMenuEntry(string? Label, Action? Invoke = null, bool Danger = false)
{
    public static TrayMenuEntry Separator { get; } = new TrayMenuEntry((string?)null, null);

    public bool IsSeparator => Label is null;
}

/// <summary>
/// Win32 tray icon host with live tooltip, native context menu and a custom hover card
/// (AwAUI 0.3.3 TrayIcon exposes no hover event or custom popup surface). The hidden host
/// window lives on the UI thread so AwAUI's message pump dispatches its messages.
/// </summary>
public sealed unsafe class WindowsTrayIcon : IDisposable
{
    private const uint CallbackMessage = 0x8000 + 0x101;
    private const uint MouseMove = 0x0200;
    private const uint LeftButtonUp = 0x0202;
    private const uint LeftButtonDoubleClick = 0x0203;
    private const uint RightButtonUp = 0x0205;
    private const uint ContextMenu = 0x007B;
    private const int ShowNormal = 5;
    private const uint VkEscape = 0x1B;
    private const uint VkUp = 0x26;
    private const uint VkDown = 0x28;
    private const uint VkReturn = 0x0D;
    private const uint TimerShowHover = 1;
    private const uint TimerCheckHover = 2;
    private const uint HoverDelayMs = 420;
    private const uint HoverCheckMs = 120;
    private const uint NotifyAdd = 0;
    private const uint NotifyModify = 1;
    private const uint NotifyDelete = 2;
    private const uint NotifyMessage = 0x00000001;
    private const uint NotifyIcon = 0x00000002;
    private const uint NotifyTip = 0x00000004;
    private const uint WindowStylePopup = 0x80000000;
    private const uint WindowExToolWindow = 0x00000080;
    private const uint WindowExNoActivate = 0x08000000;
    private const uint WindowExTopMost = 0x00000008;
    private const int ShowNoActivate = 4;
    private const uint PositionNoActivate = 0x0010;
    private const uint PositionShowWindow = 0x0040;
    private const uint MonitorDefaultToNearest = 0x00000002;
    private const uint DrawSingleLine = 0x0020;
    private const uint DrawTop = 0x0000;
    private const uint DrawNoPrefix = 0x0800;
    private const uint DrawLeft = 0x0000;
    private const uint BitBltSourceCopy = 0x00CC0020;
    private const int Transparent = 1;

    private static readonly Lock s_gate = new();
    private static readonly Dictionary<nint, WindowsTrayIcon> s_instances = new();
    private static readonly uint s_taskbarCreatedMessage = TrayNative.RegisterWindowMessageW("TaskbarCreated");
    private static readonly string s_className = "WinTaskTrayHostWindow";
    private static nint s_classNamePointer;
    private static bool s_classRegistered;

    private readonly nint _instance;
    private readonly nint _window;
    private nint _hoverWindow;
    private nint _menuWindow;
    private nint _icon;
    private bool _added;
    private bool _visible;
    private bool _disposed;
    private string _toolTip = string.Empty;
    private TrayMenuEntry[] _menu = [];
    private TrayCard? _hoverContent;
    private bool _hoverVisible;
    private bool _hoverDark;
    private uint _hoverDpi = 96;
    private bool _menuVisible;
    private int _menuIndex = -1;
    private bool _menuDark;
    private nint _titleFont;
    private nint _valueFont;
    private nint _bodyFont;
    private nint _itemFont;
    private nint _hintFont;

    public WindowsTrayIcon()
    {
        _instance = TrayNative.GetModuleHandleW(null);
        EnsureClassRegistered();
        _window = TrayNative.CreateWindowExW(0, s_className, "WinTaskTrayHost", 0, 0, 0, 0, 0, 0, 0, _instance, 0);
        if (_window == 0)
        {
            throw new InvalidOperationException("Unable to create the tray host window.");
        }

        lock (s_gate)
        {
            s_instances[_window] = this;
        }
    }

    public event Action? Clicked;

    public event Action? DoubleClicked;

    public Func<TrayCard?>? HoverContentProvider { get; set; }

    public Func<bool>? ThemeDarkProvider { get; set; }

    public string ToolTip
    {
        get => _toolTip;
        set
        {
            _toolTip = value ?? string.Empty;
            if (_added)
            {
                ModifyIcon();
            }
        }
    }

    public bool IsVisible
    {
        get => _visible;
        set
        {
            if (_disposed || _visible == value)
            {
                return;
            }

            _visible = value;
            if (value)
            {
                AddIcon();
            }
            else
            {
                DeleteIcon();
            }
        }
    }

    public void SetMenu(IReadOnlyList<TrayMenuEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var copy = new TrayMenuEntry[entries.Count];
        for (int i = 0; i < entries.Count; i++)
        {
            copy[i] = entries[i];
        }

        _menu = copy;
    }

    /// <summary>Replaces the tray icon from straight-alpha RGBA pixels (square, 16-64 px).</summary>
    public bool SetIcon(ReadOnlySpan<byte> rgba, int width, int height)
    {
        if (_disposed || width <= 0 || height <= 0 || rgba.Length < width * height * 4)
        {
            return false;
        }

        nint next = CreateIconHandle(rgba, width, height);
        if (next == 0)
        {
            return false;
        }

        nint previous = _icon;
        _icon = next;
        if (_added)
        {
            ModifyIcon();
        }

        if (previous != 0)
        {
            NativeMethods.DestroyIcon(previous);
        }

        return true;
    }

    /// <summary>Refreshes the hover card while it is visible (called from the 1 s status timer).</summary>
    public void RefreshHover()
    {
        if (!_hoverVisible || _disposed)
        {
            return;
        }

        TrayCard? content = HoverContentProvider?.Invoke();
        if (content is null)
        {
            HideHover();
            return;
        }

        ShowHover(content);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        lock (s_gate)
        {
            s_instances.Remove(_window);
            if (_hoverWindow != 0)
            {
                s_instances.Remove(_hoverWindow);
            }

            if (_menuWindow != 0)
            {
                s_instances.Remove(_menuWindow);
            }
        }

        TrayNative.KillTimer(_window, TimerShowHover);
        TrayNative.KillTimer(_window, TimerCheckHover);
        DeleteIcon();
        if (_icon != 0)
        {
            NativeMethods.DestroyIcon(_icon);
            _icon = 0;
        }

        if (_hoverWindow != 0)
        {
            TrayNative.DestroyWindow(_hoverWindow);
            _hoverWindow = 0;
        }

        if (_menuWindow != 0)
        {
            TrayNative.DestroyWindow(_menuWindow);
            _menuWindow = 0;
        }

        if (_window != 0)
        {
            TrayNative.DestroyWindow(_window);
        }

        DeleteFont(ref _titleFont);
        DeleteFont(ref _valueFont);
        DeleteFont(ref _bodyFont);
        DeleteFont(ref _itemFont);
        DeleteFont(ref _hintFont);
    }

    internal bool HoverVisibleForTest => _hoverVisible;

    internal bool MenuVisibleForTest => _menuVisible;

    internal nint WindowHandleForTest => _window;

    internal const uint CallbackMessageForTest = CallbackMessage;

    internal void ShowHoverForTest(TrayCard content) => ShowHover(content);

    internal void HideHoverForTest() => HideHover();

    internal void ShowMenuForTest() => ShowMenu();

    internal void ClickMenuForTest(int index) => InvokeMenuEntry(index);

    internal void HideMenuForTest() => HideMenu();

    internal static nint CreateIconHandle(ReadOnlySpan<byte> rgba, int width, int height)
    {
        if (width <= 0 || height <= 0 || (long)width * height > 16 * 1024 * 1024)
        {
            return 0;
        }

        var info = new BitmapInfo
        {
            Header = new BitmapInfoHeader
            {
                Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                Width = width,
                Height = -height,
                Planes = 1,
                BitCount = 32,
                Compression = 0,
                SizeImage = (uint)(width * height * 4),
            },
        };

        void* bits;
        nint colorBitmap = TrayNative.CreateDIBSection(0, &info, 0, &bits, 0, 0);
        if (colorBitmap == 0 || bits is null)
        {
            return 0;
        }

        byte* destination = (byte*)bits;
        for (int i = 0, pixels = width * height; i < pixels; i++)
        {
            int source = i * 4;
            destination[source] = rgba[source + 2];
            destination[source + 1] = rgba[source + 1];
            destination[source + 2] = rgba[source];
            destination[source + 3] = rgba[source + 3];
        }

        int maskStride = (width + 15) / 16 * 2;
        byte[] mask = new byte[maskStride * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (rgba[((y * width) + x) * 4 + 3] == 0)
                {
                    mask[(y * maskStride) + (x >> 3)] |= (byte)(0x80 >> (x & 7));
                }
            }
        }

        nint maskBitmap = TrayNative.CreateBitmap(width, height, 1, 1, null);
        if (maskBitmap == 0)
        {
            TrayNative.DeleteObject(colorBitmap);
            return 0;
        }

        fixed (byte* maskBits = mask)
        {
            TrayNative.SetBitmapBits(maskBitmap, (uint)mask.Length, maskBits);
        }

        var iconInfo = new TrayIconInfo
        {
            IsIcon = 1,
            MaskBitmap = maskBitmap,
            ColorBitmap = colorBitmap,
        };
        nint icon = TrayNative.CreateIconIndirect(&iconInfo);
        TrayNative.DeleteObject(maskBitmap);
        TrayNative.DeleteObject(colorBitmap);
        return icon;
    }

    private static void EnsureClassRegistered()
    {
        if (s_classRegistered)
        {
            return;
        }

        s_classNamePointer = Marshal.StringToHGlobalUni(s_className);
        var windowClass = new TrayWndClassEx
        {
            Size = (uint)Marshal.SizeOf<TrayWndClassEx>(),
            WndProc = (void*)(delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint>)&WndProc,
            Instance = TrayNative.GetModuleHandleW(null),
            ClassName = s_classNamePointer,
        };
        TrayNative.RegisterClassExW(&windowClass);
        s_classRegistered = true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WndProc(nint window, uint message, nuint wParam, nint lParam)
    {
        WindowsTrayIcon? self;
        lock (s_gate)
        {
            s_instances.TryGetValue(window, out self);
        }

        if (self is null)
        {
            return TrayNative.DefWindowProcW(window, message, wParam, lParam);
        }

        if (message == s_taskbarCreatedMessage)
        {
            self._added = false;
            if (self._visible)
            {
                self.AddIcon();
            }

            return 0;
        }

        if (message == CallbackMessage)
        {
            self.HandleTrayCallback((uint)(lParam & 0xFFFF));
            return 0;
        }

        if (message == 0x0113 && window == self._window) // WM_TIMER
        {
            self.HandleTimer(wParam);
            return 0;
        }

        if (message == 0x000F && window == self._hoverWindow) // WM_PAINT
        {
            self.PaintHover();
            return 0;
        }

        if (message == 0x0021 && window == self._hoverWindow) // WM_MOUSEACTIVATE
        {
            return 3; // MA_NOACTIVATE
        }

        if (message == 0x0014 && window == self._hoverWindow) // WM_ERASEBKGND
        {
            return 1;
        }

        if (window == self._menuWindow)
        {
            switch (message)
            {
                case 0x000F: // WM_PAINT
                    self.PaintMenu();
                    return 0;
                case 0x0014: // WM_ERASEBKGND
                    return 1;
                case 0x0021: // WM_MOUSEACTIVATE
                    return 1; // MA_ACTIVATE so keyboard Escape/Enter work
                case 0x0006: // WM_ACTIVATE
                    if (((uint)wParam & 0xFFFF) == 0)
                    {
                        self.HideMenu();
                    }

                    return 0;
                case 0x0100: // WM_KEYDOWN
                    self.HandleMenuKey((uint)wParam);
                    return 0;
                case 0x0200: // WM_MOUSEMOVE
                    self.HandleMenuMouseMove(lParam);
                    return 0;
                case 0x0201: // WM_LBUTTONDOWN
                    return 0;
                case 0x0202: // WM_LBUTTONUP
                    self.HandleMenuClick(lParam);
                    return 0;
                case 0x0205: // WM_RBUTTONUP
                    self.HideMenu();
                    return 0;
            }
        }

        return TrayNative.DefWindowProcW(window, message, wParam, lParam);
    }

    private void HandleTrayCallback(uint mouseMessage)
    {
        if (_disposed)
        {
            return;
        }

        switch (mouseMessage)
        {
            case MouseMove:
                if (!_hoverVisible && !_menuVisible && HoverContentProvider is not null)
                {
                    TrayNative.SetTimer(_window, TimerShowHover, HoverDelayMs, 0);
                }

                break;
            case LeftButtonUp:
                HideHover();
                Clicked?.Invoke();
                break;
            case LeftButtonDoubleClick:
                HideHover();
                DoubleClicked?.Invoke();
                break;
            case RightButtonUp:
            case ContextMenu:
                HideHover();
                ShowMenu();
                break;
        }
    }

    private void HandleTimer(nuint timerId)
    {
        if (timerId == TimerShowHover)
        {
            TrayNative.KillTimer(_window, TimerShowHover);
            if (_hoverVisible || HoverContentProvider is null)
            {
                return;
            }

            if (TrayNative.GetCursorPos(out TrayPoint cursor) != 0 && TryGetIconRect(out TrayRect iconRect))
            {
                if (!Contains(iconRect, cursor, 2))
                {
                    return;
                }
            }

            TrayCard? content = HoverContentProvider();
            if (content is not null)
            {
                ShowHover(content);
            }
        }
        else if (timerId == TimerCheckHover)
        {
            if (!_hoverVisible)
            {
                TrayNative.KillTimer(_window, TimerCheckHover);
                return;
            }

            if (TrayNative.GetCursorPos(out TrayPoint cursor) == 0)
            {
                return;
            }

            bool overIcon = TryGetIconRect(out TrayRect iconRect) && Contains(iconRect, cursor, 3);
            bool overCard = _hoverWindow != 0 && TrayNative.GetWindowRect(_hoverWindow, out TrayRect cardRect) != 0 && Contains(cardRect, cursor, 4);
            if (!overIcon && !overCard)
            {
                HideHover();
            }
        }
    }

    private void ShowHover(TrayCard content)
    {
        _hoverContent = content;
        _hoverDark = ThemeDarkProvider?.Invoke() ?? false;
        _hoverDpi = _window != 0 ? TrayNative.GetDpiForWindow(_window) : 96;
        if (_hoverDpi == 0)
        {
            _hoverDpi = TrayNative.GetDpiForSystem();
        }

        if (_hoverDpi == 0)
        {
            _hoverDpi = 96;
        }

        EnsureHoverWindow();
        EnsureFonts();
        MeasureHover(content, out int width, out int height);
        PositionHover(width, height);

        _hoverVisible = true;
        TrayNative.ShowWindow(_hoverWindow, ShowNoActivate);
        TrayNative.SetWindowPos(_hoverWindow, -1, 0, 0, 0, 0, PositionNoActivate | 0x0001 | 0x0002); // NOSIZE | NOMOVE
        TrayNative.InvalidateRect(_hoverWindow, null, 0);
        TrayNative.SetTimer(_window, TimerCheckHover, HoverCheckMs, 0);
    }

    private void HideHover()
    {
        TrayNative.KillTimer(_window, TimerShowHover);
        TrayNative.KillTimer(_window, TimerCheckHover);
        if (!_hoverVisible)
        {
            return;
        }

        _hoverVisible = false;
        if (_hoverWindow != 0)
        {
            TrayNative.ShowWindow(_hoverWindow, 0);
        }
    }

    private void EnsureHoverWindow()
    {
        if (_hoverWindow != 0)
        {
            return;
        }

        _hoverWindow = TrayNative.CreateWindowExW(
            WindowExToolWindow | WindowExNoActivate | WindowExTopMost,
            s_className,
            "WinTaskTrayHover",
            WindowStylePopup,
            0,
            0,
            0,
            0,
            0,
            0,
            _instance,
            0);
        if (_hoverWindow != 0)
        {
            lock (s_gate)
            {
                s_instances[_hoverWindow] = this;
            }
        }
    }

    private void EnsureFonts()
    {
        if (_titleFont != 0)
        {
            return;
        }

        double scale = _hoverDpi / 96d;
        _titleFont = TrayNative.CreateFontW(-(int)Math.Round(14 * scale), 0, 0, 0, 650, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        _valueFont = TrayNative.CreateFontW(-(int)Math.Round(16 * scale), 0, 0, 0, 700, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        _bodyFont = TrayNative.CreateFontW(-(int)Math.Round(12 * scale), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        _itemFont = TrayNative.CreateFontW(-(int)Math.Round(13 * scale), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        _hintFont = TrayNative.CreateFontW(-(int)Math.Round(11 * scale), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
    }

    private void MeasureHover(TrayCard content, out int width, out int height)
    {
        double scale = _hoverDpi / 96d;
        int padding = (int)Math.Round(14 * scale);
        int headerHeight = (int)Math.Round(32 * scale);
        int hintHeight = content.Hint is { Length: > 0 } ? (int)Math.Round(26 * scale) : 0;
        int metricsHeight = 0;
        for (int i = 0; i < content.Metrics.Count; i++)
        {
            metricsHeight += MetricRowHeight(content.Metrics[i], scale);
        }

        int maxText = (int)Math.Round(236 * scale);
        nint dc = TrayNative.GetDC(_window);
        if (dc != 0)
        {
            nint previous = TrayNative.SelectObject(dc, _titleFont);
            maxText = Math.Max(maxText, MeasureText(dc, content.Title));
            if (content.StatusText is { Length: > 0 } statusText)
            {
                maxText = Math.Max(maxText, (int)Math.Round(78 * scale) + MeasureText(dc, statusText));
            }

            for (int i = 0; i < content.Metrics.Count; i++)
            {
                TrayMetric metric = content.Metrics[i];
                TrayNative.SelectObject(dc, _valueFont);
                int valueWidth = MeasureText(dc, metric.Value);
                TrayNative.SelectObject(dc, _bodyFont);
                int labelWidth = MeasureText(dc, metric.Label);
                TrayNative.SelectObject(dc, _hintFont);
                int detailWidth = metric.Detail is { Length: > 0 } detail ? MeasureText(dc, detail) : 0;
                int rowText = Math.Max(labelWidth + valueWidth + (int)Math.Round(18 * scale), detailWidth);
                maxText = Math.Max(maxText, rowText);
            }

            if (content.Hint is { Length: > 0 } hint)
            {
                TrayNative.SelectObject(dc, _hintFont);
                maxText = Math.Max(maxText, MeasureText(dc, hint));
            }

            TrayNative.SelectObject(dc, previous);
            TrayNative.ReleaseDC(_window, dc);
        }

        int maxWidth = (int)Math.Round(360 * scale);
        width = Math.Clamp(maxText + (padding * 2), (int)Math.Round(260 * scale), maxWidth);
        height = (padding * 2) + headerHeight + metricsHeight + hintHeight + (int)Math.Round(4 * scale);
        if (_hoverWindow != 0)
        {
            nint region = TrayNative.CreateRoundRectRgn(0, 0, width + 1, height + 1, (int)Math.Round(12 * scale), (int)Math.Round(12 * scale));
            TrayNative.SetWindowRgn(_hoverWindow, region, 1);
        }
    }

    private static int MetricRowHeight(TrayMetric metric, double scale) =>
        (int)Math.Round((metric.Ratio.HasValue ? 48 : 38) * scale);

    private void PositionHover(int width, int height)
    {
        if (_hoverWindow == 0)
        {
            return;
        }

        if (!TryGetIconRect(out TrayRect iconRect))
        {
            TrayNative.GetCursorPos(out TrayPoint cursor);
            iconRect = new TrayRect { Left = cursor.X - 16, Right = cursor.X + 16, Top = cursor.Y - 16, Bottom = cursor.Y + 16 };
        }

        var center = new TrayPoint { X = (iconRect.Left + iconRect.Right) / 2, Y = (iconRect.Top + iconRect.Bottom) / 2 };
        TrayRect work = new() { Left = 0, Top = 0, Right = 1920, Bottom = 1080 };
        nint monitor = TrayNative.MonitorFromPoint(center, MonitorDefaultToNearest);
        if (monitor != 0)
        {
            var info = new TrayMonitorInfo { Size = (uint)Marshal.SizeOf<TrayMonitorInfo>() };
            if (TrayNative.GetMonitorInfoW(monitor, &info) != 0)
            {
                work = info.Work;
            }
        }

        double scale = _hoverDpi / 96d;
        int gap = (int)Math.Round(8 * scale);
        int x = center.X - (width / 2);
        int y = iconRect.Top - height - gap;
        if (y < work.Top)
        {
            y = iconRect.Bottom + gap;
        }

        int margin = (int)Math.Round(4 * scale);
        x = Math.Clamp(x, work.Left + margin, Math.Max(work.Left + margin, work.Right - width - margin));
        y = Math.Clamp(y, work.Top + margin, Math.Max(work.Top + margin, work.Bottom - height - margin));
        TrayNative.SetWindowPos(_hoverWindow, -1, x, y, width, height, PositionNoActivate);
    }

    private void PaintHover()
    {
        if (_hoverWindow == 0 || _hoverContent is not { } content)
        {
            return;
        }

        var paint = default(TrayPaintStruct);
        nint dc = TrayNative.BeginPaint(_hoverWindow, &paint);
        if (dc == 0)
        {
            return;
        }

        if (TrayNative.GetClientRect(_hoverWindow, out TrayRect client) == 0)
        {
            TrayNative.EndPaint(_hoverWindow, &paint);
            return;
        }

        int width = Math.Max(1, client.Right - client.Left);
        int height = Math.Max(1, client.Bottom - client.Top);
        nint memoryDc = TrayNative.CreateCompatibleDC(dc);
        nint bitmap = TrayNative.CreateCompatibleBitmap(dc, width, height);
        nint previousBitmap = TrayNative.SelectObject(memoryDc, bitmap);

        uint background = _hoverDark ? Rgb(64, 64, 64) : Rgb(250, 250, 252);
        uint border = _hoverDark ? Rgb(102, 102, 102) : Rgb(228, 228, 231);
        uint divider = _hoverDark ? Rgb(84, 84, 84) : Rgb(238, 238, 241);
        uint titleColor = _hoverDark ? Rgb(240, 240, 240) : Rgb(24, 24, 27);
        uint bodyColor = _hoverDark ? Rgb(212, 212, 212) : Rgb(63, 63, 70);
        uint mutedColor = _hoverDark ? Rgb(168, 168, 168) : Rgb(113, 113, 122);
        uint trackColor = _hoverDark ? Rgb(80, 80, 80) : Rgb(232, 232, 236);

        var full = new TrayRect { Left = 0, Top = 0, Right = width, Bottom = height };
        nint backgroundBrush = TrayNative.CreateSolidBrush(background);
        TrayNative.FillRect(memoryDc, &full, backgroundBrush);
        TrayNative.DeleteObject(backgroundBrush);

        nint borderBrush = TrayNative.CreateSolidBrush(border);
        var edge = new TrayRect();
        edge.Left = 0; edge.Top = 0; edge.Right = width; edge.Bottom = 1;
        TrayNative.FillRect(memoryDc, &edge, borderBrush);
        edge.Top = height - 1; edge.Bottom = height;
        TrayNative.FillRect(memoryDc, &edge, borderBrush);
        edge.Left = 0; edge.Top = 0; edge.Right = 1; edge.Bottom = height;
        TrayNative.FillRect(memoryDc, &edge, borderBrush);
        edge.Left = width - 1; edge.Right = width;
        TrayNative.FillRect(memoryDc, &edge, borderBrush);
        TrayNative.DeleteObject(borderBrush);

        TrayNative.SetBkMode(memoryDc, Transparent);
        double scale = _hoverDpi / 96d;
        int padding = (int)Math.Round(14 * scale);
        int headerHeight = (int)Math.Round(32 * scale);
        int y = padding;

        int tile = (int)Math.Round(22 * scale);
        DrawRoundedRect(memoryDc, padding, y + (int)Math.Round(1 * scale), tile, tile, ParseColor("#3b82f6", Rgb(59, 130, 246)));
        TrayNative.SelectObject(memoryDc, _titleFont);
        TrayNative.SetTextColor(memoryDc, Rgb(255, 255, 255));
        var tileText = new TrayRect { Left = padding, Top = y + (int)Math.Round(2 * scale), Right = padding + tile, Bottom = y + tile + (int)Math.Round(2 * scale) };
        TrayNative.DrawTextW(memoryDc, "W", 1, &tileText, 0x00000001 | 0x00000004 | 0x00000020);
        TrayNative.SetTextColor(memoryDc, titleColor);
        var titleRect = new TrayRect { Left = padding + tile + (int)Math.Round(9 * scale), Top = y, Right = width - padding, Bottom = y + headerHeight };
        TrayNative.DrawTextW(memoryDc, content.Title, content.Title.Length, &titleRect, DrawLeft | 0x00000004 | DrawSingleLine | DrawNoPrefix);

        if (content.StatusText is { Length: > 0 } statusText)
        {
            uint statusColor = content.Status switch
            {
                TrayCardStatus.Paused => Rgb(245, 158, 11),
                TrayCardStatus.Stale => Rgb(239, 68, 68),
                _ => Rgb(34, 197, 94),
            };
            int dotSize = (int)Math.Round(7 * scale);
            int statusTextWidth = 0;
            TrayNative.SelectObject(memoryDc, _hintFont);
            if (TrayNative.GetTextExtentPoint32W(memoryDc, statusText, statusText.Length, out TraySize statusSize) != 0)
            {
                statusTextWidth = statusSize.Width;
            }

            int statusTotal = dotSize + (int)Math.Round(5 * scale) + statusTextWidth;
            int statusLeft = Math.Max(padding + tile + (int)Math.Round(9 * scale) + 40, width - padding - statusTotal);
            DrawRoundedRect(memoryDc, statusLeft, y + (int)Math.Round((headerHeight - dotSize) / 2d), dotSize, dotSize, statusColor);
            TrayNative.SetTextColor(memoryDc, statusColor);
            var statusRect = new TrayRect { Left = statusLeft + dotSize + (int)Math.Round(5 * scale), Top = y, Right = width - padding, Bottom = y + headerHeight };
            TrayNative.DrawTextW(memoryDc, statusText, statusText.Length, &statusRect, DrawLeft | 0x00000004 | DrawSingleLine | DrawNoPrefix);
        }

        y += headerHeight;

        nint dividerBrush = TrayNative.CreateSolidBrush(divider);
        var dividerRect = new TrayRect { Left = padding, Top = y, Right = width - padding, Bottom = y + 1 };
        TrayNative.FillRect(memoryDc, &dividerRect, dividerBrush);
        TrayNative.DeleteObject(dividerBrush);
        y += (int)Math.Round(8 * scale);

        for (int i = 0; i < content.Metrics.Count; i++)
        {
            TrayMetric metric = content.Metrics[i];
            int rowHeight = MetricRowHeight(metric, scale);
            uint accent = ParseColor(metric.AccentColor, _hoverDark ? Rgb(122, 169, 255) : Rgb(59, 130, 246));

            TrayNative.SelectObject(memoryDc, _bodyFont);
            TrayNative.SetTextColor(memoryDc, bodyColor);
            var labelRect = new TrayRect { Left = padding, Top = y, Right = width - padding, Bottom = y + (int)Math.Round(22 * scale) };
            TrayNative.DrawTextW(memoryDc, metric.Label, metric.Label.Length, &labelRect, DrawLeft | DrawTop | DrawSingleLine | DrawNoPrefix);

            TrayNative.SelectObject(memoryDc, _valueFont);
            TrayNative.SetTextColor(memoryDc, titleColor);
            var valueRect = new TrayRect { Left = padding, Top = y - (int)Math.Round(1 * scale), Right = width - padding, Bottom = y + (int)Math.Round(24 * scale) };
            TrayNative.DrawTextW(memoryDc, metric.Value, metric.Value.Length, &valueRect, 0x00000002 | DrawTop | DrawSingleLine | DrawNoPrefix);
            y += (int)Math.Round(22 * scale);

            if (metric.Detail is { Length: > 0 } detail)
            {
                TrayNative.SelectObject(memoryDc, _hintFont);
                TrayNative.SetTextColor(memoryDc, mutedColor);
                var detailRect = new TrayRect { Left = padding, Top = y, Right = width - padding, Bottom = y + (int)Math.Round(16 * scale) };
                TrayNative.DrawTextW(memoryDc, detail, detail.Length, &detailRect, DrawLeft | DrawTop | DrawSingleLine | DrawNoPrefix);
            }

            if (metric.Ratio is { } ratio)
            {
                int barTop = y + (int)Math.Round(18 * scale);
                int barHeight = (int)Math.Round(4 * scale);
                int trackWidth = width - (padding * 2);
                DrawRoundedRect(memoryDc, padding, barTop, trackWidth, barHeight, trackColor);
                double clamped = Math.Clamp(ratio, 0d, 1d);
                if (clamped > 0)
                {
                    int fillWidth = Math.Max(barHeight, (int)Math.Round(trackWidth * clamped));
                    DrawRoundedRect(memoryDc, padding, barTop, fillWidth, barHeight, accent);
                }
            }

            int consumed = (int)Math.Round(22 * scale);
            int remaining = rowHeight - consumed;
            if (remaining > 0)
            {
                y += remaining;
            }
        }

        if (content.Hint is { Length: > 0 } hint)
        {
            nint hintDivider = TrayNative.CreateSolidBrush(divider);
            var hintLine = new TrayRect { Left = padding, Top = y, Right = width - padding, Bottom = y + 1 };
            TrayNative.FillRect(memoryDc, &hintLine, hintDivider);
            TrayNative.DeleteObject(hintDivider);
            y += (int)Math.Round(7 * scale);
            TrayNative.SelectObject(memoryDc, _hintFont);
            TrayNative.SetTextColor(memoryDc, mutedColor);
            var hintRect = new TrayRect { Left = padding, Top = y, Right = width - padding, Bottom = height - padding };
            TrayNative.DrawTextW(memoryDc, hint, hint.Length, &hintRect, DrawLeft | DrawTop | DrawSingleLine | DrawNoPrefix);
        }

        TrayNative.BitBlt(dc, 0, 0, width, height, memoryDc, 0, 0, BitBltSourceCopy);
        TrayNative.SelectObject(memoryDc, previousBitmap);
        TrayNative.DeleteObject(bitmap);
        TrayNative.DeleteDC(memoryDc);
        TrayNative.EndPaint(_hoverWindow, &paint);
    }

    private static void DrawRoundedRect(nint dc, int x, int y, int width, int height, uint color)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        nint brush = TrayNative.CreateSolidBrush(color);
        int radius = Math.Min(width, height);
        nint region = TrayNative.CreateRoundRectRgn(x, y, x + width + 1, y + height + 1, radius, radius);
        if (region != 0)
        {
            TrayNative.FillRgn(dc, region, brush);
            TrayNative.DeleteObject(region);
        }

        TrayNative.DeleteObject(brush);
    }

    private static uint ParseColor(string? hex, uint fallback)
    {
        if (string.IsNullOrEmpty(hex) || hex.Length != 7 || hex[0] != '#')
        {
            return fallback;
        }

        if (uint.TryParse(hex.AsSpan(1), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out uint rgb))
        {
            byte red = (byte)((rgb >> 16) & 0xFF);
            byte green = (byte)((rgb >> 8) & 0xFF);
            byte blue = (byte)(rgb & 0xFF);
            return Rgb(red, green, blue);
        }

        return fallback;
    }

    private void ShowMenu()
    {
        if (_menu.Length == 0 || _disposed)
        {
            return;
        }

        HideHover();
        _menuDark = ThemeDarkProvider?.Invoke() ?? false;
        _hoverDpi = _window != 0 ? TrayNative.GetDpiForWindow(_window) : 96;
        if (_hoverDpi == 0)
        {
            _hoverDpi = TrayNative.GetDpiForSystem();
        }

        if (_hoverDpi == 0)
        {
            _hoverDpi = 96;
        }

        EnsureMenuWindow();
        EnsureFonts();
        _menuIndex = -1;
        MeasureMenu(out int width, out int height);
        PositionMenu(width, height);

        _menuVisible = true;
        TrayNative.ShowWindow(_menuWindow, ShowNormal);
        TrayNative.SetWindowPos(_menuWindow, -1, 0, 0, 0, 0, PositionNoActivate | 0x0001 | 0x0002); // NOSIZE | NOMOVE
        TrayNative.SetForegroundWindow(_menuWindow);
        TrayNative.InvalidateRect(_menuWindow, null, 0);
    }

    private void HideMenu()
    {
        if (!_menuVisible)
        {
            return;
        }

        _menuVisible = false;
        _menuIndex = -1;
        if (_menuWindow != 0)
        {
            TrayNative.ShowWindow(_menuWindow, 0);
        }
    }

    private void EnsureMenuWindow()
    {
        if (_menuWindow != 0)
        {
            return;
        }

        _menuWindow = TrayNative.CreateWindowExW(
            WindowExToolWindow | WindowExTopMost,
            s_className,
            "WinTaskTrayMenu",
            WindowStylePopup,
            0,
            0,
            0,
            0,
            0,
            0,
            _instance,
            0);
        if (_menuWindow != 0)
        {
            lock (s_gate)
            {
                s_instances[_menuWindow] = this;
            }
        }
    }

    private double MenuScale => _hoverDpi / 96d;

    private int MenuPadding => (int)Math.Round(8 * MenuScale);

    private int MenuHeaderHeight => (int)Math.Round(34 * MenuScale);

    private int MenuHeaderDividerY => MenuPadding + MenuHeaderHeight;

    private int MenuItemsTop => MenuHeaderDividerY + 1 + (int)Math.Round(6 * MenuScale);

    private int MenuItemHeight => (int)Math.Round(34 * MenuScale);

    private int MenuSeparatorHeight => (int)Math.Round(9 * MenuScale);

    private int MenuEntryHeight(TrayMenuEntry entry) => entry.IsSeparator ? MenuSeparatorHeight : MenuItemHeight;

    private void MeasureMenu(out int width, out int height)
    {
        double scale = MenuScale;
        int padding = MenuPadding;
        int maxText = (int)Math.Round(160 * scale);
        nint dc = TrayNative.GetDC(_window);
        if (dc != 0)
        {
            nint previous = TrayNative.SelectObject(dc, _itemFont);
            for (int i = 0; i < _menu.Length; i++)
            {
                TrayMenuEntry entry = _menu[i];
                if (!entry.IsSeparator && entry.Label is { Length: > 0 } label)
                {
                    maxText = Math.Max(maxText, MeasureText(dc, label));
                }
            }

            TrayNative.SelectObject(dc, previous);
            TrayNative.ReleaseDC(_window, dc);
        }

        width = Math.Clamp(maxText + (padding * 4) + (int)Math.Round(12 * scale), (int)Math.Round(208 * scale), (int)Math.Round(320 * scale));
        int content = 0;
        for (int i = 0; i < _menu.Length; i++)
        {
            content += MenuEntryHeight(_menu[i]);
        }

        height = MenuItemsTop + content + padding;
        if (_menuWindow != 0)
        {
            nint region = TrayNative.CreateRoundRectRgn(0, 0, width + 1, height + 1, (int)Math.Round(12 * scale), (int)Math.Round(12 * scale));
            TrayNative.SetWindowRgn(_menuWindow, region, 1);
        }
    }

    private void PositionMenu(int width, int height)
    {
        if (_menuWindow == 0)
        {
            return;
        }

        if (!TryGetIconRect(out TrayRect anchor))
        {
            TrayNative.GetCursorPos(out TrayPoint cursor);
            anchor = new TrayRect { Left = cursor.X - 16, Right = cursor.X + 16, Top = cursor.Y - 16, Bottom = cursor.Y + 16 };
        }

        var center = new TrayPoint { X = (anchor.Left + anchor.Right) / 2, Y = (anchor.Top + anchor.Bottom) / 2 };
        TrayRect work = new() { Left = 0, Top = 0, Right = 1920, Bottom = 1080 };
        nint monitor = TrayNative.MonitorFromPoint(center, MonitorDefaultToNearest);
        if (monitor != 0)
        {
            var info = new TrayMonitorInfo { Size = (uint)Marshal.SizeOf<TrayMonitorInfo>() };
            if (TrayNative.GetMonitorInfoW(monitor, &info) != 0)
            {
                work = info.Work;
            }
        }

        double scale = MenuScale;
        int gap = (int)Math.Round(8 * scale);
        int x = center.X - (width / 2);
        int y = anchor.Top - height - gap;
        if (y < work.Top)
        {
            y = anchor.Bottom + gap;
        }

        int margin = (int)Math.Round(4 * scale);
        x = Math.Clamp(x, work.Left + margin, Math.Max(work.Left + margin, work.Right - width - margin));
        y = Math.Clamp(y, work.Top + margin, Math.Max(work.Top + margin, work.Bottom - height - margin));
        TrayNative.SetWindowPos(_menuWindow, -1, x, y, width, height, PositionNoActivate);
    }

    private int HitTestMenu(int x, int y)
    {
        if (TrayNative.GetClientRect(_menuWindow, out TrayRect client) == 0)
        {
            return -1;
        }

        int width = Math.Max(1, client.Right - client.Left);
        int padding = MenuPadding;
        if (x < padding || x > width - padding)
        {
            return -1;
        }

        int top = MenuItemsTop;
        for (int i = 0; i < _menu.Length; i++)
        {
            TrayMenuEntry entry = _menu[i];
            int rowHeight = MenuEntryHeight(entry);
            if (!entry.IsSeparator && y >= top && y < top + rowHeight)
            {
                return i;
            }

            top += rowHeight;
        }

        return -1;
    }

    private static int MouseX(nint lParam) => (short)((long)lParam & 0xFFFF);

    private static int MouseY(nint lParam) => (short)(((long)lParam >> 16) & 0xFFFF);

    private void HandleMenuMouseMove(nint lParam)
    {
        if (!_menuVisible)
        {
            return;
        }

        int index = HitTestMenu(MouseX(lParam), MouseY(lParam));
        if (index != _menuIndex)
        {
            _menuIndex = index;
            TrayNative.InvalidateRect(_menuWindow, null, 0);
        }
    }

    private void HandleMenuClick(nint lParam)
    {
        if (!_menuVisible)
        {
            return;
        }

        int index = HitTestMenu(MouseX(lParam), MouseY(lParam));
        if (index >= 0)
        {
            InvokeMenuEntry(index);
        }
        else
        {
            HideMenu();
        }
    }

    private void HandleMenuKey(uint key)
    {
        if (!_menuVisible)
        {
            return;
        }

        if (key == VkEscape)
        {
            HideMenu();
            return;
        }

        if (key is VkUp or VkDown)
        {
            int step = key == VkDown ? 1 : -1;
            int index = _menuIndex;
            for (int attempt = 0; attempt < _menu.Length; attempt++)
            {
                index = index < 0
                    ? (step > 0 ? 0 : _menu.Length - 1)
                    : (index + step + _menu.Length) % _menu.Length;
                if (!_menu[index].IsSeparator)
                {
                    _menuIndex = index;
                    TrayNative.InvalidateRect(_menuWindow, null, 0);
                    break;
                }
            }

            return;
        }

        if (key == VkReturn && _menuIndex >= 0)
        {
            InvokeMenuEntry(_menuIndex);
        }
    }

    private void InvokeMenuEntry(int index)
    {
        if (index < 0 || index >= _menu.Length)
        {
            return;
        }

        TrayMenuEntry entry = _menu[index];
        if (entry.IsSeparator)
        {
            return;
        }

        HideMenu();
        entry.Invoke?.Invoke();
    }

    private void PaintMenu()
    {
        if (_menuWindow == 0)
        {
            return;
        }

        var paint = default(TrayPaintStruct);
        nint dc = TrayNative.BeginPaint(_menuWindow, &paint);
        if (dc == 0)
        {
            return;
        }

        if (TrayNative.GetClientRect(_menuWindow, out TrayRect client) == 0)
        {
            TrayNative.EndPaint(_menuWindow, &paint);
            return;
        }

        int width = Math.Max(1, client.Right - client.Left);
        int height = Math.Max(1, client.Bottom - client.Top);
        nint memoryDc = TrayNative.CreateCompatibleDC(dc);
        nint bitmap = TrayNative.CreateCompatibleBitmap(dc, width, height);
        nint previousBitmap = TrayNative.SelectObject(memoryDc, bitmap);

        uint background = _menuDark ? Rgb(64, 64, 64) : Rgb(250, 250, 252);
        uint border = _menuDark ? Rgb(102, 102, 102) : Rgb(228, 228, 231);
        uint divider = _menuDark ? Rgb(84, 84, 84) : Rgb(238, 238, 241);
        uint titleColor = _menuDark ? Rgb(240, 240, 240) : Rgb(24, 24, 27);
        uint bodyColor = _menuDark ? Rgb(212, 212, 212) : Rgb(63, 63, 70);
        uint hoverBackground = _menuDark ? Rgb(61, 76, 96) : Rgb(239, 246, 255);
        uint hoverText = _menuDark ? Rgb(157, 193, 255) : Rgb(37, 99, 235);
        uint dangerHoverBackground = _menuDark ? Rgb(63, 31, 35) : Rgb(254, 242, 242);
        uint dangerHoverText = _menuDark ? Rgb(252, 165, 165) : Rgb(220, 38, 38);
        uint dangerText = _menuDark ? Rgb(248, 113, 113) : Rgb(185, 28, 28);

        var full = new TrayRect { Left = 0, Top = 0, Right = width, Bottom = height };
        nint backgroundBrush = TrayNative.CreateSolidBrush(background);
        TrayNative.FillRect(memoryDc, &full, backgroundBrush);
        TrayNative.DeleteObject(backgroundBrush);

        nint borderBrush = TrayNative.CreateSolidBrush(border);
        var edge = new TrayRect();
        edge.Left = 0; edge.Top = 0; edge.Right = width; edge.Bottom = 1;
        TrayNative.FillRect(memoryDc, &edge, borderBrush);
        edge.Top = height - 1; edge.Bottom = height;
        TrayNative.FillRect(memoryDc, &edge, borderBrush);
        edge.Left = 0; edge.Top = 0; edge.Right = 1; edge.Bottom = height;
        TrayNative.FillRect(memoryDc, &edge, borderBrush);
        edge.Left = width - 1; edge.Right = width;
        TrayNative.FillRect(memoryDc, &edge, borderBrush);
        TrayNative.DeleteObject(borderBrush);

        TrayNative.SetBkMode(memoryDc, Transparent);
        double scale = MenuScale;
        int padding = MenuPadding;
        int headerHeight = MenuHeaderHeight;

        // Header matches the hover card: brand tile + WinTask title.
        int tile = (int)Math.Round(22 * scale);
        DrawRoundedRect(memoryDc, padding, padding + (int)Math.Round(5 * scale), tile, tile, Rgb(59, 130, 246));
        TrayNative.SelectObject(memoryDc, _titleFont);
        TrayNative.SetTextColor(memoryDc, Rgb(255, 255, 255));
        var tileText = new TrayRect { Left = padding, Top = padding + (int)Math.Round(6 * scale), Right = padding + tile, Bottom = padding + (int)Math.Round(6 * scale) + tile };
        TrayNative.DrawTextW(memoryDc, "W", 1, &tileText, 0x00000001 | 0x00000004 | 0x00000020);
        TrayNative.SetTextColor(memoryDc, titleColor);
        var titleRect = new TrayRect
        {
            Left = padding + tile + (int)Math.Round(9 * scale),
            Top = padding,
            Right = width - padding,
            Bottom = padding + headerHeight,
        };
        TrayNative.DrawTextW(memoryDc, "WinTask", 7, &titleRect, DrawLeft | 0x00000004 | DrawSingleLine | DrawNoPrefix);

        nint dividerBrush = TrayNative.CreateSolidBrush(divider);
        var headerDivider = new TrayRect { Left = padding, Top = MenuHeaderDividerY, Right = width - padding, Bottom = MenuHeaderDividerY + 1 };
        TrayNative.FillRect(memoryDc, &headerDivider, dividerBrush);

        int y = MenuItemsTop;
        int rowLeft = padding;
        int rowWidth = width - (padding * 2);
        int itemHeight = MenuItemHeight;
        for (int i = 0; i < _menu.Length; i++)
        {
            TrayMenuEntry entry = _menu[i];
            int rowHeight = MenuEntryHeight(entry);
            if (entry.IsSeparator)
            {
                int lineTop = y + (rowHeight / 2);
                var separator = new TrayRect { Left = padding, Top = lineTop, Right = width - padding, Bottom = lineTop + 1 };
                TrayNative.FillRect(memoryDc, &separator, dividerBrush);
                y += rowHeight;
                continue;
            }

            bool hovered = i == _menuIndex;
            if (hovered)
            {
                DrawRoundedRect(memoryDc, rowLeft, y, rowWidth, itemHeight, entry.Danger ? dangerHoverBackground : hoverBackground);
            }

            TrayNative.SelectObject(memoryDc, _itemFont);
            TrayNative.SetTextColor(memoryDc, hovered ? (entry.Danger ? dangerHoverText : hoverText) : (entry.Danger ? dangerText : bodyColor));
            var labelRect = new TrayRect
            {
                Left = rowLeft + (int)Math.Round(12 * scale),
                Top = y,
                Right = width - padding - (int)Math.Round(8 * scale),
                Bottom = y + itemHeight,
            };
            TrayNative.DrawTextW(memoryDc, entry.Label ?? string.Empty, entry.Label?.Length ?? 0, &labelRect, DrawLeft | 0x00000004 | DrawSingleLine | DrawNoPrefix);
            y += rowHeight;
        }

        TrayNative.DeleteObject(dividerBrush);

        TrayNative.BitBlt(dc, 0, 0, width, height, memoryDc, 0, 0, BitBltSourceCopy);
        TrayNative.SelectObject(memoryDc, previousBitmap);
        TrayNative.DeleteObject(bitmap);
        TrayNative.DeleteDC(memoryDc);
        TrayNative.EndPaint(_menuWindow, &paint);
    }

    private void AddIcon()
    {
        if (_disposed || _added)
        {
            return;
        }

        TrayNotifyIconData data = CreateIconData();
        _added = TrayNative.Shell_NotifyIconW(NotifyAdd, &data) != 0;
    }

    private void ModifyIcon()
    {
        if (_disposed || !_added)
        {
            return;
        }

        TrayNotifyIconData data = CreateIconData();
        TrayNative.Shell_NotifyIconW(NotifyModify, &data);
    }

    private void DeleteIcon()
    {
        if (!_added)
        {
            return;
        }

        TrayNotifyIconData data = CreateIconData();
        TrayNative.Shell_NotifyIconW(NotifyDelete, &data);
        _added = false;
    }

    private TrayNotifyIconData CreateIconData()
    {
        uint flags = NotifyMessage | NotifyIcon | (string.IsNullOrEmpty(_toolTip) ? 0u : NotifyTip);
        var data = new TrayNotifyIconData
        {
            Size = (uint)Marshal.SizeOf<TrayNotifyIconData>(),
            Window = _window,
            Id = 1,
            Flags = flags,
            CallbackMessage = CallbackMessage,
            Icon = _icon,
        };
        if ((flags & NotifyTip) != 0)
        {
            CopyFixed(_toolTip, data.Tip, 128);
        }

        return data;
    }

    private bool TryGetIconRect(out TrayRect rect)
    {
        var identifier = new TrayNotifyIconIdentifier
        {
            Size = (uint)Marshal.SizeOf<TrayNotifyIconIdentifier>(),
            Window = _window,
            Id = 1,
        };
        return TrayNative.Shell_NotifyIconGetRect(&identifier, out rect) == 0;
    }

    private static void CopyFixed(string? text, char* destination, int capacity)
    {
        if (string.IsNullOrEmpty(text) || capacity <= 1)
        {
            if (capacity > 0)
            {
                destination[0] = '\0';
            }

            return;
        }

        int count = Math.Min(text.Length, capacity - 1);
        for (int i = 0; i < count; i++)
        {
            destination[i] = text[i];
        }

        destination[count] = '\0';
    }

    private static int MeasureText(nint dc, string text)
    {
        if (string.IsNullOrEmpty(text) || TrayNative.GetTextExtentPoint32W(dc, text, text.Length, out TraySize size) == 0)
        {
            return 0;
        }

        return size.Width;
    }

    private static bool Contains(TrayRect rect, TrayPoint point, int tolerance) =>
        point.X >= rect.Left - tolerance
        && point.X <= rect.Right + tolerance
        && point.Y >= rect.Top - tolerance
        && point.Y <= rect.Bottom + tolerance;

    private static uint Rgb(byte red, byte green, byte blue) => (uint)(red | (green << 8) | (blue << 16));

    private static void DeleteFont(ref nint font)
    {
        if (font != 0)
        {
            TrayNative.DeleteObject(font);
            font = 0;
        }
    }
}
