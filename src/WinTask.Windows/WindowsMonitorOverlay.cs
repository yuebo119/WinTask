using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

public enum MonitorOverlayKind
{
    Desktop = 0,
    Taskbar = 1,
}

/// <summary>Snapshot data rendered by the optional desktop/taskbar monitoring widget.</summary>
public sealed record MonitorOverlayModel(
    string Title,
    string CpuLabel,
    string MemoryLabel,
    double? CpuPercent,
    double? MemoryPercent,
    int WarningThresholdPercent,
    int CriticalThresholdPercent,
    bool Dark);

/// <summary>
/// Optional always-on-top monitoring widget (desktop card or compact taskbar strip). Uses the
/// same GDI palette and rounded surface as the tray hover card; no service or driver is needed.
/// </summary>
public sealed unsafe class WindowsMonitorOverlay : IDisposable
{
    private const uint WindowStylePopup = 0x80000000;
    private const uint WindowExToolWindow = 0x00000080;
    private const uint WindowExNoActivate = 0x08000000;
    private const uint WindowExTopMost = 0x00000008;
    private const int ShowNoActivate = 4;
    private const uint PositionNoActivate = 0x0010;
    private const uint MonitorDefaultToNearest = 0x00000002;
    private const uint BitBltSourceCopy = 0x00CC0020;
    private const int Transparent = 1;
    private const uint DrawSingleLine = 0x0020;
    private const uint DrawTop = 0x0000;
    private const uint DrawNoPrefix = 0x0800;
    private const uint DrawLeft = 0x0000;
    private const uint DrawCenter = 0x0001;
    private const uint DrawVCenter = 0x0004;

    private static readonly Lock s_gate = new();
    private static readonly Dictionary<nint, WindowsMonitorOverlay> s_instances = new();
    private static readonly string s_className = "WinTaskMonitorOverlayWindow";
    private static nint s_classNamePointer;
    private static bool s_classRegistered;

    private readonly nint _instance;
    private readonly nint _window;
    private readonly MonitorOverlayKind _kind;
    private MonitorOverlayModel? _model;
    private bool _visible;
    private bool _disposed;
    private uint _dpi = 96;
    private int _width;
    private int _height;
    private nint _titleFont;
    private nint _valueFont;
    private nint _bodyFont;

    public WindowsMonitorOverlay(MonitorOverlayKind kind)
    {
        _kind = kind;
        _instance = TrayNative.GetModuleHandleW(null);
        EnsureClassRegistered();
        _window = TrayNative.CreateWindowExW(
            WindowExToolWindow | WindowExNoActivate | WindowExTopMost,
            s_className,
            kind == MonitorOverlayKind.Desktop ? "WinTaskDesktopMonitor" : "WinTaskTaskbarMonitor",
            WindowStylePopup,
            0,
            0,
            0,
            0,
            0,
            0,
            _instance,
            0);
        if (_window == 0)
        {
            throw new InvalidOperationException("Unable to create the monitor overlay window.");
        }

        lock (s_gate)
        {
            s_instances[_window] = this;
        }
    }

    public bool IsVisible => _visible;

    internal bool IsVisibleForTest => IsVisible;

    internal nint WindowHandleForTest => _window;

    internal void UpdateForTest(MonitorOverlayModel model) => Update(model);

    internal void HideForTest() => Hide();

    public void Update(MonitorOverlayModel model)
    {
        if (_disposed)
        {
            return;
        }

        _model = model;
        _dpi = _window != 0 ? TrayNative.GetDpiForWindow(_window) : 96;
        if (_dpi == 0)
        {
            _dpi = TrayNative.GetDpiForSystem();
        }

        if (_dpi == 0)
        {
            _dpi = 96;
        }

        EnsureFonts();
        double scale = _dpi / 96d;
        if (_kind == MonitorOverlayKind.Desktop)
        {
            _width = (int)Math.Round(236 * scale);
            _height = (int)Math.Round(116 * scale);
        }
        else
        {
            _width = MeasureTaskbarWidth(scale);
            _height = (int)Math.Round(38 * scale);
        }

        if (_window != 0)
        {
            int radius = (int)Math.Round((_kind == MonitorOverlayKind.Desktop ? 12 : 10) * scale);
            nint region = TrayNative.CreateRoundRectRgn(0, 0, _width + 1, _height + 1, radius, radius);
            if (region != 0 && TrayNative.SetWindowRgn(_window, region, 1) == 0)
            {
                TrayNative.DeleteObject(region);
            }
        }

        Position();
        if (_window != 0)
        {
            _visible = true;
            TrayNative.ShowWindow(_window, ShowNoActivate);
            TrayNative.SetWindowPos(_window, -1, 0, 0, 0, 0, PositionNoActivate | 0x0001 | 0x0002);
            TrayNative.InvalidateRect(_window, null, 0);
        }
    }

    public void Hide()
    {
        if (!_visible)
        {
            return;
        }

        _visible = false;
        if (_window != 0)
        {
            TrayNative.ShowWindow(_window, 0);
        }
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
        }

        if (_window != 0)
        {
            TrayNative.DestroyWindow(_window);
        }

        DeleteFont(ref _titleFont);
        DeleteFont(ref _valueFont);
        DeleteFont(ref _bodyFont);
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
        WindowsMonitorOverlay? self;
        lock (s_gate)
        {
            s_instances.TryGetValue(window, out self);
        }

        if (self is null)
        {
            return TrayNative.DefWindowProcW(window, message, wParam, lParam);
        }

        if (message == 0x000F) // WM_PAINT
        {
            self.Paint();
            return 0;
        }

        if (message == 0x0014) // WM_ERASEBKGND
        {
            return 1;
        }

        if (message == 0x0021) // WM_MOUSEACTIVATE
        {
            return 3; // MA_NOACTIVATE
        }

        return TrayNative.DefWindowProcW(window, message, wParam, lParam);
    }

    private void EnsureFonts()
    {
        if (_titleFont != 0)
        {
            return;
        }

        double scale = _dpi / 96d;
        _titleFont = TrayNative.CreateFontW(-(int)Math.Round(13 * scale), 0, 0, 0, 650, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        _valueFont = TrayNative.CreateFontW(-(int)Math.Round(13 * scale), 0, 0, 0, 700, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        _bodyFont = TrayNative.CreateFontW(-(int)Math.Round(12 * scale), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
    }

    private int MeasureTaskbarWidth(double scale)
    {
        int padding = (int)Math.Round(12 * scale);
        int tile = (int)Math.Round(18 * scale);
        int gap = (int)Math.Round(8 * scale);
        int dot = (int)Math.Round(7 * scale);
        int text = 0;
        nint dc = TrayNative.GetDC(_window);
        if (dc != 0 && _model is { } model)
        {
            nint previous = TrayNative.SelectObject(dc, _bodyFont);
            string cpu = model.CpuLabel + " " + MetricFormatter.FormatPercent(model.CpuPercent);
            string memory = model.MemoryLabel + " " + MetricFormatter.FormatPercent(model.MemoryPercent);
            text = MeasureText(dc, cpu) + MeasureText(dc, memory) + (int)Math.Round(34 * scale);
            TrayNative.SelectObject(dc, previous);
            TrayNative.ReleaseDC(_window, dc);
        }

        int width = (padding * 2) + tile + gap + dot + (int)Math.Round(5 * scale) + text;
        return Math.Clamp(width, (int)Math.Round(184 * scale), (int)Math.Round(300 * scale));
    }

    private void Position()
    {
        if (_window == 0)
        {
            return;
        }

        var origin = new TrayPoint { X = 0, Y = 0 };
        TrayRect work = new() { Left = 0, Top = 0, Right = 1920, Bottom = 1080 };
        nint monitor = TrayNative.MonitorFromPoint(origin, MonitorDefaultToNearest);
        if (monitor != 0)
        {
            var info = new TrayMonitorInfo { Size = (uint)Marshal.SizeOf<TrayMonitorInfo>() };
            if (TrayNative.GetMonitorInfoW(monitor, &info) != 0)
            {
                work = info.Work;
            }
        }

        double scale = _dpi / 96d;
        int margin = (int)Math.Round((_kind == MonitorOverlayKind.Desktop ? 18 : 10) * scale);
        int y = _kind == MonitorOverlayKind.Desktop
            ? work.Top + margin
            : work.Bottom - _height - margin;
        int x = work.Right - _width - margin;
        TrayNative.SetWindowPos(_window, -1, x, y, _width, _height, PositionNoActivate);
    }

    private void Paint()
    {
        if (_window == 0 || _model is not { } model)
        {
            return;
        }

        var paint = default(TrayPaintStruct);
        nint dc = TrayNative.BeginPaint(_window, &paint);
        if (dc == 0)
        {
            return;
        }

        if (TrayNative.GetClientRect(_window, out TrayRect client) == 0)
        {
            TrayNative.EndPaint(_window, &paint);
            return;
        }

        int width = Math.Max(1, client.Right - client.Left);
        int height = Math.Max(1, client.Bottom - client.Top);
        nint memoryDc = TrayNative.CreateCompatibleDC(dc);
        nint bitmap = TrayNative.CreateCompatibleBitmap(dc, width, height);
        nint previousBitmap = TrayNative.SelectObject(memoryDc, bitmap);

        uint background = model.Dark ? Rgb(61, 61, 64) : Rgb(250, 250, 252);
        uint border = model.Dark ? Rgb(85, 85, 90) : Rgb(228, 228, 231);
        uint titleColor = model.Dark ? Rgb(237, 237, 240) : Rgb(24, 24, 27);
        uint bodyColor = model.Dark ? Rgb(212, 212, 217) : Rgb(63, 63, 70);
        uint mutedColor = model.Dark ? Rgb(169, 169, 177) : Rgb(113, 113, 122);
        uint trackColor = model.Dark ? Rgb(85, 85, 90) : Rgb(232, 232, 236);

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
        double scale = _dpi / 96d;
        if (_kind == MonitorOverlayKind.Taskbar)
        {
            PaintTaskbar(memoryDc, model, width, height, scale, titleColor, bodyColor, mutedColor);
        }
        else
        {
            PaintDesktop(memoryDc, model, width, height, scale, titleColor, bodyColor, mutedColor, trackColor);
        }

        TrayNative.BitBlt(dc, 0, 0, width, height, memoryDc, 0, 0, BitBltSourceCopy);
        TrayNative.SelectObject(memoryDc, previousBitmap);
        TrayNative.DeleteObject(bitmap);
        TrayNative.DeleteDC(memoryDc);
        TrayNative.EndPaint(_window, &paint);
    }

    private void PaintTaskbar(
        nint dc,
        MonitorOverlayModel model,
        int width,
        int height,
        double scale,
        uint titleColor,
        uint bodyColor,
        uint mutedColor)
    {
        int padding = (int)Math.Round(12 * scale);
        int tile = (int)Math.Round(18 * scale);
        int tileTop = (height - tile) / 2;
        DrawRoundedRect(dc, padding, tileTop, tile, tile, Rgb(59, 130, 246));
        TrayNative.SelectObject(dc, _titleFont);
        TrayNative.SetTextColor(dc, Rgb(255, 255, 255));
        var tileText = new TrayRect { Left = padding, Top = tileTop, Right = padding + tile, Bottom = tileTop + tile };
        TrayNative.DrawTextW(dc, "W", 1, &tileText, DrawCenter | DrawVCenter | DrawSingleLine);

        int x = padding + tile + (int)Math.Round(8 * scale);
        x = DrawTaskbarMetric(dc, model, model.CpuLabel, model.CpuPercent, x, height, scale, bodyColor, mutedColor);
        DrawTaskbarMetric(dc, model, model.MemoryLabel, model.MemoryPercent, x + (int)Math.Round(8 * scale), height, scale, bodyColor, mutedColor);
    }

    private int DrawTaskbarMetric(
        nint dc,
        MonitorOverlayModel model,
        string label,
        double? percent,
        int x,
        int height,
        double scale,
        uint bodyColor,
        uint mutedColor)
    {
        int dot = (int)Math.Round(7 * scale);
        int dotTop = (height - dot) / 2;
        uint color = ThresholdColor(percent, model.WarningThresholdPercent, model.CriticalThresholdPercent, model.Dark, mutedColor);
        DrawRoundedRect(dc, x, dotTop, dot, dot, color);
        x += dot + (int)Math.Round(5 * scale);

        TrayNative.SelectObject(dc, _bodyFont);
        TrayNative.SetTextColor(dc, bodyColor);
        string text = label + " " + MetricFormatter.FormatPercent(percent);
        var rect = new TrayRect { Left = x, Top = 0, Right = x + 180, Bottom = height };
        TrayNative.DrawTextW(dc, text, text.Length, &rect, DrawLeft | DrawVCenter | DrawSingleLine | DrawNoPrefix);
        return x + MeasureText(dc, text);
    }

    private void PaintDesktop(
        nint dc,
        MonitorOverlayModel model,
        int width,
        int height,
        double scale,
        uint titleColor,
        uint bodyColor,
        uint mutedColor,
        uint trackColor)
    {
        int padding = (int)Math.Round(12 * scale);
        int tile = (int)Math.Round(22 * scale);
        int headerHeight = (int)Math.Round(30 * scale);
        DrawRoundedRect(dc, padding, padding + (int)Math.Round(3 * scale), tile, tile, Rgb(59, 130, 246));
        TrayNative.SelectObject(dc, _titleFont);
        TrayNative.SetTextColor(dc, Rgb(255, 255, 255));
        var tileText = new TrayRect { Left = padding, Top = padding + (int)Math.Round(3 * scale), Right = padding + tile, Bottom = padding + (int)Math.Round(3 * scale) + tile };
        TrayNative.DrawTextW(dc, "W", 1, &tileText, DrawCenter | DrawVCenter | DrawSingleLine);

        TrayNative.SelectObject(dc, _titleFont);
        TrayNative.SetTextColor(dc, titleColor);
        var titleRect = new TrayRect
        {
            Left = padding + tile + (int)Math.Round(8 * scale),
            Top = padding,
            Right = width - padding,
            Bottom = padding + headerHeight,
        };
        TrayNative.DrawTextW(dc, model.Title, model.Title.Length, &titleRect, DrawLeft | DrawVCenter | DrawSingleLine | DrawNoPrefix);

        int dividerY = padding + headerHeight + (int)Math.Round(2 * scale);
        nint dividerBrush = TrayNative.CreateSolidBrush(model.Dark ? Rgb(85, 85, 90) : Rgb(238, 238, 241));
        var divider = new TrayRect { Left = padding, Top = dividerY, Right = width - padding, Bottom = dividerY + 1 };
        TrayNative.FillRect(dc, &divider, dividerBrush);
        TrayNative.DeleteObject(dividerBrush);

        int rowTop = dividerY + (int)Math.Round(9 * scale);
        int rowHeight = (int)Math.Round(35 * scale);
        DrawDesktopMetric(dc, model, model.CpuLabel, model.CpuPercent, padding, rowTop, rowHeight, width, scale, titleColor, bodyColor, mutedColor, trackColor);
        DrawDesktopMetric(dc, model, model.MemoryLabel, model.MemoryPercent, padding, rowTop + rowHeight, rowHeight, width, scale, titleColor, bodyColor, mutedColor, trackColor);
    }

    private void DrawDesktopMetric(
        nint dc,
        MonitorOverlayModel model,
        string label,
        double? percent,
        int padding,
        int top,
        int rowHeight,
        int width,
        double scale,
        uint titleColor,
        uint bodyColor,
        uint mutedColor,
        uint trackColor)
    {
        TrayNative.SelectObject(dc, _bodyFont);
        TrayNative.SetTextColor(dc, bodyColor);
        var labelRect = new TrayRect { Left = padding, Top = top, Right = width - padding, Bottom = top + (int)Math.Round(20 * scale) };
        TrayNative.DrawTextW(dc, label, label.Length, &labelRect, DrawLeft | DrawTop | DrawSingleLine | DrawNoPrefix);

        uint color = ThresholdColor(percent, model.WarningThresholdPercent, model.CriticalThresholdPercent, model.Dark, mutedColor);
        TrayNative.SelectObject(dc, _valueFont);
        TrayNative.SetTextColor(dc, titleColor);
        var valueRect = new TrayRect { Left = padding, Top = top - (int)Math.Round(1 * scale), Right = width - padding, Bottom = top + (int)Math.Round(21 * scale) };
        string value = MetricFormatter.FormatPercent(percent);
        TrayNative.DrawTextW(dc, value, value.Length, &valueRect, 0x00000002 | DrawTop | DrawSingleLine | DrawNoPrefix);

        int barTop = top + (int)Math.Round(21 * scale);
        int barHeight = (int)Math.Round(5 * scale);
        int trackWidth = width - (padding * 2);
        DrawRoundedRect(dc, padding, barTop, trackWidth, barHeight, trackColor);
        if (percent.HasValue)
        {
            double clamped = Math.Clamp(percent.Value, 0d, 100d) / 100d;
            if (clamped > 0)
            {
                int fillWidth = Math.Max(barHeight, (int)Math.Round(trackWidth * clamped));
                DrawRoundedRect(dc, padding, barTop, fillWidth, barHeight, color);
            }
        }
    }

    private static uint ThresholdColor(double? percent, int warningThreshold, int criticalThreshold, bool dark, uint unavailable)
    {
        if (!percent.HasValue)
        {
            return unavailable;
        }

        if (percent.Value >= criticalThreshold)
        {
            return dark ? Rgb(248, 113, 113) : Rgb(239, 68, 68);
        }

        if (percent.Value >= warningThreshold)
        {
            return dark ? Rgb(251, 191, 36) : Rgb(245, 158, 11);
        }

        return dark ? Rgb(74, 222, 128) : Rgb(34, 197, 94);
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

    private static int MeasureText(nint dc, string text)
    {
        if (string.IsNullOrEmpty(text) || TrayNative.GetTextExtentPoint32W(dc, text, text.Length, out TraySize size) == 0)
        {
            return 0;
        }

        return size.Width;
    }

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
