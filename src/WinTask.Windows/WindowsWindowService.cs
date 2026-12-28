using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>Visible top-level window enumeration, actions and the crosshair window picker.</summary>
public sealed unsafe class WindowsWindowService : IWindowService
{
    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x00000080;
    private const long WsExAppWindow = 0x00040000;
    private const uint GwOwner = 4;
    private const uint DwmwaCloaked = 14;
    private const uint WmClose = 0x0010;
    private const uint WmSetCursor = 0x0020;
    private const uint WmKeyDown = 0x0100;
    private const uint WmLButtonDown = 0x0201;
    private const uint WmRButtonDown = 0x0204;
    private const uint WmMButtonDown = 0x0207;
    private const int SwRestore = 9;
    private const int SwMinimize = 6;
    private const int SwMaximize = 3;
    private const int SwShow = 5;
    private const uint WsPopup = 0x80000000;
    private const uint WsExTopmost = 0x00000008;
    private const uint WsExToolWindowStyle = 0x00000080;
    private const uint WsExLayered = 0x00080000;
    private const int VkEscape = 0x1B;
    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;
    private const int IdcCross = 32515;

    [ThreadStatic]
    private static List<WindowInfo>? t_enumeration;

    [ThreadStatic]
    private static ProcessKey t_enumerationKey;

    [ThreadStatic]
    private static bool t_hasKeyFilter;

    [ThreadStatic]
    private static PickerState? t_pickerState;

    private sealed class PickerState
    {
        private readonly Lock _gate = new();
        private nint _overlay;
        private volatile bool _cancelled;

        public uint SelfPid { get; init; }

        public WindowInfo? Result { get; set; }

        public bool Cancelled => _cancelled;

        public nint OverlayHandle
        {
            get
            {
                lock (_gate)
                {
                    return _overlay;
                }
            }
        }

        public void SetOverlay(nint handle)
        {
            lock (_gate)
            {
                _overlay = handle;
            }
        }

        public void ClearOverlay()
        {
            lock (_gate)
            {
                _overlay = 0;
            }
        }

        public void RequestClose()
        {
            lock (_gate)
            {
                if (_overlay != 0)
                {
                    NativeMethods.PostMessageW(_overlay, WmClose, 0, 0);
                }
            }
        }

        public void Cancel() => _cancelled = true;
    }

    public async ValueTask<Result<IReadOnlyList<WindowInfo>>> QueryForProcessAsync(ProcessKey key, CancellationToken cancellationToken = default)
    {
        try
        {
            return await DedicatedAsync.RunAsync(WorkDomain.Management, () => QueryForProcessCore(key, cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is WorkQueueFullException or ObjectDisposedException)
        {
            return DedicatedAsync.MapFailure<IReadOnlyList<WindowInfo>>(ex, "window-query");
        }
    }

    public async ValueTask<Result<WindowInfo?>> PickWindowAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            WindowInfo? picked = await DedicatedAsync.RunAsync(WorkDomain.WindowPicker, () => PickCore(cancellationToken), cancellationToken).ConfigureAwait(false);
            return Result<WindowInfo?>.Success(picked);
        }
        catch (WorkQueueFullException ex)
        {
            return DedicatedAsync.MapFailure<WindowInfo?>(ex, "picker");
        }
        catch (OperationCanceledException)
        {
            return Result<WindowInfo?>.Failure(WinTaskErrorCodes.Cancelled, "已取消拾取窗口", "picker");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Result<WindowInfo?>.Failure(WinTaskErrorCodes.SourceFailed, "拾取窗口失败", "picker");
        }
    }

    public ValueTask<CommandOutcome> ActAsync(WindowInfo window, WindowActionKind action, CancellationToken cancellationToken = default)
    {
        return ValueTask.FromResult(ActCore(window, action));
    }

    private static Result<IReadOnlyList<WindowInfo>> QueryForProcessCore(ProcessKey key, CancellationToken cancellationToken)
    {
        if (!VerifyProcessKey(key))
        {
            return Result<IReadOnlyList<WindowInfo>>.Success([]);
        }

        var list = new List<WindowInfo>();
        t_enumeration = list;
        t_enumerationKey = key;
        t_hasKeyFilter = true;
        try
        {
            NativeMethods.EnumWindows(&EnumCallback, 0);
        }
        finally
        {
            t_enumeration = null;
            t_hasKeyFilter = false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        return Result<IReadOnlyList<WindowInfo>>.Success(list);
    }

    private static bool VerifyProcessKey(ProcessKey key)
    {
        nint handle = NativeMethods.OpenProcess(WindowsNative.ProcessQueryLimitedInformation, 0, key.Pid);
        if (handle == 0)
        {
            return false;
        }

        try
        {
            if (NativeMethods.GetProcessTimes(handle, out long creation, out _, out _, out _) == 0)
            {
                return false;
            }

            return creation == key.CreationTime100ns;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int EnumCallback(nint hwnd, nint lParam)
    {
        List<WindowInfo>? list = t_enumeration;
        if (list is null)
        {
            return 1;
        }

        uint pid = WindowsNative.GetWindowOwnerPid(hwnd);
        if (t_hasKeyFilter && pid != t_enumerationKey.Pid)
        {
            return 1;
        }

        if (!t_hasKeyFilter && pid == (uint)Environment.ProcessId)
        {
            return 1;
        }

        if (!IsTaskbarWindow(hwnd, out string title))
        {
            return 1;
        }

        ProcessKey ownerKey = t_hasKeyFilter ? t_enumerationKey : BuildProcessKey(pid);
        if (ownerKey.Pid == 0)
        {
            return 1;
        }

        list.Add(new WindowInfo(
            hwnd,
            ownerKey,
            pid,
            title,
            IsVisible: true,
            IsMinimized: NativeMethods.IsIconic(hwnd) != 0,
            IsMaximized: NativeMethods.IsZoomed(hwnd) != 0,
            IsForeground: NativeMethods.GetForegroundWindow() == hwnd));
        return 1;
    }

    private static bool IsTaskbarWindow(nint hwnd, out string title)
    {
        title = string.Empty;
        if (NativeMethods.IsWindowVisible(hwnd) == 0 || WindowsNative.IsCloakedWindow(hwnd))
        {
            return false;
        }

        int length = NativeMethods.GetWindowTextLengthW(hwnd);
        if (length <= 0)
        {
            return false;
        }

        long exStyle = (long)NativeMethods.GetWindowLongPtrW(hwnd, GwlExStyle);
        if ((exStyle & WsExToolWindow) != 0 && (exStyle & WsExAppWindow) == 0)
        {
            return false;
        }

        if ((exStyle & WsExAppWindow) == 0 && NativeMethods.GetWindow(hwnd, GwOwner) != 0)
        {
            return false;
        }

        if (NativeMethods.DwmGetWindowAttribute(hwnd, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
        {
            return false;
        }

        int bufferLength = Math.Clamp(length + 2, 4, 1024);
        char* buffer = stackalloc char[bufferLength];
        int copied = NativeMethods.GetWindowTextW(hwnd, buffer, bufferLength);
        title = copied > 0 ? new string(buffer, 0, copied) : string.Empty;
        return title.Length > 0;
    }

    private static ProcessKey BuildProcessKey(uint pid)
    {
        nint handle = NativeMethods.OpenProcess(WindowsNative.ProcessQueryLimitedInformation, 0, pid);
        if (handle == 0)
        {
            return default;
        }

        try
        {
            if (NativeMethods.GetProcessTimes(handle, out long creation, out _, out _, out _) == 0)
            {
                return default;
            }

            return new ProcessKey(pid, creation);
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private static CommandOutcome ActCore(WindowInfo window, WindowActionKind action)
    {
        if (NativeMethods.IsWindow(window.Handle) == 0)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.ProcessGone, "窗口已关闭", "window");
        }

        uint pid = WindowsNative.GetWindowOwnerPid(window.Handle);
        if (pid != window.OwnerKey.Pid || !VerifyProcessKey(window.OwnerKey))
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.IdentityMismatch, "窗口所属进程已变化，拒绝操作", "window");
        }

        switch (action)
        {
            case WindowActionKind.BringToFront:
                if (NativeMethods.IsIconic(window.Handle) != 0)
                {
                    NativeMethods.ShowWindow(window.Handle, SwRestore);
                }

                NativeMethods.BringWindowToTop(window.Handle);
                NativeMethods.SetForegroundWindow(window.Handle);
                return CommandOutcome.Ok("已将窗口置于前台");
            case WindowActionKind.Restore:
                NativeMethods.ShowWindow(window.Handle, SwRestore);
                return CommandOutcome.Ok("已还原窗口");
            case WindowActionKind.Minimize:
                NativeMethods.ShowWindow(window.Handle, SwMinimize);
                return CommandOutcome.Ok("已最小化窗口");
            case WindowActionKind.Maximize:
                NativeMethods.ShowWindow(window.Handle, SwMaximize);
                return CommandOutcome.Ok("已最大化窗口");
            case WindowActionKind.Close:
                if (NativeMethods.PostMessageW(window.Handle, WmClose, 0, 0) == 0)
                {
                    int error = Marshal.GetLastWin32Error();
                    return error == 5
                        ? CommandOutcome.Fail(WinTaskErrorCodes.NeedsElevation, "需要管理员权限才能关闭该窗口", "window", error)
                        : CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, "关闭窗口失败", "window", error);
                }

                return CommandOutcome.Ok("已请求关闭窗口");
            default:
                return CommandOutcome.Fail(WinTaskErrorCodes.NotSupported, "不支持的窗口操作", "window");
        }
    }

    private static WindowInfo? PickCore(CancellationToken cancellationToken)
    {
        var state = new PickerState { SelfPid = (uint)Environment.ProcessId };
        t_pickerState = state;
        nint hwnd = 0;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            nint instance = NativeMethods.GetModuleHandleW(null);
            string className = "WinTaskWindowPicker" + Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            fixed (char* classNamePtr = className)
            {
                var windowClass = new NativeMethods.WndClassExNative
                {
                    Size = (uint)sizeof(NativeMethods.WndClassExNative),
                    WndProc = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint>)&PickerWndProc,
                    Instance = instance,
                    ClassName = (nint)classNamePtr,
                };
                NativeMethods.RegisterClassExW(&windowClass);
            }

            int x = NativeMethods.GetSystemMetrics(SmXVirtualScreen);
            int y = NativeMethods.GetSystemMetrics(SmYVirtualScreen);
            int width = NativeMethods.GetSystemMetrics(SmCxVirtualScreen);
            int height = NativeMethods.GetSystemMetrics(SmCyVirtualScreen);
            hwnd = NativeMethods.CreateWindowExW(
                WsExTopmost | WsExLayered | WsExToolWindowStyle,
                className,
                null,
                WsPopup,
                x,
                y,
                width,
                height,
                0,
                0,
                instance,
                0);
            if (hwnd == 0)
            {
                return null;
            }

            state.SetOverlay(hwnd);
            NativeMethods.SetLayeredWindowAttributes(hwnd, 0, 60, 2);
            NativeMethods.ShowWindow(hwnd, SwShow);
            NativeMethods.SetForegroundWindow(hwnd);
            using CancellationTokenRegistration registration = cancellationToken.Register(
                static pickerState =>
                {
                    if (pickerState is PickerState state)
                    {
                        state.RequestClose();
                    }
                },
                state);
            if (cancellationToken.IsCancellationRequested)
            {
                state.RequestClose();
            }

            while (NativeMethods.GetMessageW(out NativeMethods.MsgNative message, 0, 0, 0) > 0)
            {
                NativeMethods.TranslateMessage(in message);
                NativeMethods.DispatchMessageW(in message);
            }

            if (state.Cancelled || cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            return state.Result;
        }
        finally
        {
            state.ClearOverlay();
            if (hwnd != 0)
            {
                NativeMethods.DestroyWindow(hwnd);
            }

            t_pickerState = null;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint PickerWndProc(nint hwnd, uint message, nint wParam, nint lParam)
    {
        PickerState? state = t_pickerState;
        if (state is null)
        {
            return NativeMethods.DefWindowProcW(hwnd, message, wParam, lParam);
        }

        switch (message)
        {
            case WmSetCursor:
                NativeMethods.SetCursor(NativeMethods.LoadCursorW(0, (nint)IdcCross));
                return 1;
            case WmLButtonDown:
                state.Result = PickWindowAtCursor(hwnd, state);
                NativeMethods.PostQuitMessage(0);
                return 0;
            case WmRButtonDown:
            case WmMButtonDown:
                state.Cancel();
                NativeMethods.PostQuitMessage(0);
                return 0;
            case WmKeyDown:
                if ((int)wParam == VkEscape)
                {
                    state.Cancel();
                    NativeMethods.PostQuitMessage(0);
                }

                return 0;
            case WmClose:
                NativeMethods.PostQuitMessage(0);
                return 0;
            default:
                return NativeMethods.DefWindowProcW(hwnd, message, wParam, lParam);
        }
    }

    private static WindowInfo? PickWindowAtCursor(nint overlay, PickerState state)
    {
        if (NativeMethods.GetCursorPos(out NativeMethods.PointNative point) == 0)
        {
            return null;
        }

        var list = new List<WindowInfo>();
        t_enumeration = list;
        t_hasKeyFilter = false;
        try
        {
            NativeMethods.EnumWindows(&PickCallback, 0);
        }
        finally
        {
            t_enumeration = null;
        }

        // EnumWindows yields top-level windows in Z order; find the first containing the cursor.
        foreach (WindowInfo info in list)
        {
            if (info.Handle == overlay || info.Pid == state.SelfPid)
            {
                continue;
            }

            if (NativeMethods.GetWindowRect(info.Handle, out NativeMethods.RectNative rect) == 0)
            {
                continue;
            }

            if (point.X >= rect.Left && point.X < rect.Right && point.Y >= rect.Top && point.Y < rect.Bottom)
            {
                return info;
            }
        }

        return null;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int PickCallback(nint hwnd, nint lParam)
    {
        _ = lParam;
        List<WindowInfo>? list = t_enumeration;
        PickerState? state = t_pickerState;
        if (list is null || state is null || hwnd == state.OverlayHandle)
        {
            return 1;
        }

        uint pid = WindowsNative.GetWindowOwnerPid(hwnd);
        if (pid == 0 || pid == state.SelfPid || NativeMethods.IsIconic(hwnd) != 0)
        {
            return 1;
        }

        if (!IsTaskbarWindow(hwnd, out string title))
        {
            return 1;
        }

        ProcessKey key = BuildProcessKey(pid);
        if (key.Pid == 0)
        {
            return 1;
        }

        list.Add(new WindowInfo(
            hwnd,
            key,
            pid,
            title,
            true,
            false,
            NativeMethods.IsZoomed(hwnd) != 0,
            false));
        return 1;
    }
}
