using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>Shared Win32 helpers for identity, tokens, windows, signatures and process metadata.</summary>
internal static unsafe class WindowsNative
{
    internal const uint ProcessQueryLimitedInformation = 0x1000;
    internal const uint ProcessTerminate = 0x0001;
    internal const uint ProcessSuspendResume = 0x0800;
    internal const uint ProcessSetInformation = 0x0200;
    internal const uint Synchronize = 0x00100000;
    internal const uint TokenQuery = 0x0008;
    internal const int TokenUserClass = 1;
    internal const int TokenElevationClass = 20;
    internal const int ProcessPowerThrottlingClass = 4;
    internal const int ProcessPowerThrottlingStateClass = 77;
    internal const int ProcessProtectionLevelClass = 7;
    internal const int StatusSuccess = 0;
    internal const int ErrorAccessDenied = 5;
    internal const int ErrorInsufficientBuffer = 122;
    internal const int ErrorCancelled = 1223;
    private const uint DwmwaCloaked = 14;
    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x00000080;
    private const long WsExAppWindow = 0x00040000;
    private const uint GwOwner = 4;
    private const string ApplicationFrameWindowClass = "ApplicationFrameWindow";
    private const string CoreWindowClass = "Windows.UI.Core.CoreWindow";
    private const long WindowStateMaxAgeMs = 2000;
    private static readonly Lazy<WindowStateCache> s_windowStates = new(CreateWindowStateCache);

    internal static string? GetProcessImagePath(uint pid)
    {
        nint handle = NativeMethods.OpenProcess(ProcessQueryLimitedInformation, 0, pid);
        if (handle == 0)
        {
            return null;
        }

        try
        {
            return GetImagePathFromHandle(handle);
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    internal static string? GetImagePathFromHandle(nint processHandle)
    {
        Span<char> buffer = stackalloc char[1024];
        uint size = (uint)buffer.Length;
        fixed (char* ptr = buffer)
        {
            if (NativeMethods.QueryFullProcessImageNameW(processHandle, 0, ptr, ref size) == 0)
            {
                return null;
            }

            return new string(ptr, 0, (int)size);
        }
    }

    internal static bool? IsProcessCritical(nint processHandle)
    {
        if (processHandle == 0)
        {
            return null;
        }

        return NativeMethods.IsProcessCritical(processHandle, out int critical) != 0
            ? critical != 0
            : null;
    }

    internal static bool IsProcessElevated()
    {
        nint token = 0;
        if (NativeMethods.OpenProcessToken(NativeMethods.GetCurrentProcess(), TokenQuery, out token) == 0)
        {
            return false;
        }

        try
        {
            uint elevated = 0;
            uint returned = 0;
            if (NativeMethods.GetTokenInformation(token, TokenElevationClass, &elevated, sizeof(uint), out returned) == 0)
            {
                return false;
            }

            return elevated != 0;
        }
        finally
        {
            NativeMethods.CloseHandle(token);
        }
    }

    internal static string? GetCurrentUserSidString()
    {
        nint token = 0;
        if (NativeMethods.OpenProcessToken(NativeMethods.GetCurrentProcess(), TokenQuery, out token) == 0)
        {
            return null;
        }

        try
        {
            return GetTokenSidString(token);
        }
        finally
        {
            NativeMethods.CloseHandle(token);
        }
    }

    internal static string? GetTokenSidString(nint token)
    {
        uint needed = 0;
        NativeMethods.GetTokenInformation(token, TokenUserClass, null, 0, out needed);
        if (needed == 0 || needed > 1024)
        {
            return null;
        }

        byte* buffer = stackalloc byte[(int)needed];
        if (NativeMethods.GetTokenInformation(token, TokenUserClass, buffer, needed, out _) == 0)
        {
            return null;
        }

        nint sid = *(nint*)buffer;
        return SidToString(sid);
    }

    internal static string? SidToString(nint sid)
    {
        if (sid == 0 || NativeMethods.ConvertSidToStringSidW(sid, out nint stringSid) == 0)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUni(stringSid);
        }
        finally
        {
            NativeMethods.LocalFree(stringSid);
        }
    }

    internal static string? LookupAccountName(nint sid)
    {
        if (sid == 0)
        {
            return null;
        }

        Span<char> name = stackalloc char[256];
        Span<char> domain = stackalloc char[256];
        uint nameSize = (uint)name.Length;
        uint domainSize = (uint)domain.Length;
        fixed (char* namePtr = name)
        fixed (char* domainPtr = domain)
        {
            if (NativeMethods.LookupAccountSidW(null, sid, namePtr, ref nameSize, domainPtr, ref domainSize, out _) == 0)
            {
                return null;
            }

            return new string(namePtr, 0, (int)nameSize);
        }
    }

    internal static string? QueryTokenUserName(nint token)
    {
        uint needed = 0;
        NativeMethods.GetTokenInformation(token, TokenUserClass, null, 0, out needed);
        if (needed == 0 || needed > 1024)
        {
            return null;
        }

        byte* buffer = stackalloc byte[(int)needed];
        if (NativeMethods.GetTokenInformation(token, TokenUserClass, buffer, needed, out _) == 0)
        {
            return null;
        }

        return LookupAccountName(*(nint*)buffer);
    }

    internal static bool QueryTokenElevation(nint token)
    {
        uint elevated = 0;
        uint returned = 0;
        return NativeMethods.GetTokenInformation(token, TokenElevationClass, &elevated, sizeof(uint), out returned) != 0 && elevated != 0;
    }

    internal static bool IsHandleProtected(nint processHandle)
    {
        // PROTECTION_LEVEL_NONE is 0xFFFFFFFE (WinBase.h); any other value means PPL/protected.
        uint level = 0;
        if (NativeMethods.GetProcessInformation(processHandle, ProcessProtectionLevelClass, &level, sizeof(uint)) == 0)
        {
            return false;
        }

        return level != 0xFFFFFFFE;
    }

    internal static long QueryCreationTime(nint processHandle)
    {
        return NativeMethods.GetProcessTimes(processHandle, out long creation, out _, out _, out _) != 0 ? creation : 0;
    }

    internal static uint GetCurrentSessionId()
    {
        NativeMethods.ProcessIdToSessionId(NativeMethods.GetCurrentProcessId(), out uint sessionId);
        return sessionId;
    }

    internal static HashSet<uint> GetVisibleWindowPids()
    {
        var pids = new HashSet<uint>();
        FillVisibleWindowPids(pids);
        return pids;
    }

    internal static void FillVisibleWindowPids(HashSet<uint> pids)
    {
        FillWindowStates(pids, new HashSet<uint>());
    }

    internal static void FillWindowStates(HashSet<uint> visiblePids, HashSet<uint> hungPids) =>
        s_windowStates.Value.Fill(visiblePids, hungPids);

    private static WindowStateCache CreateWindowStateCache()
    {
        var cache = new WindowStateCache(
            ScanVisibleWindows,
            static hwnd => NativeMethods.IsHungAppWindow(hwnd) != 0,
            static () => Environment.TickCount64,
            static () => WindowEventMonitor.IsActive,
            WindowStateMaxAgeMs);
        WindowEventMonitor.EnsureStarted(cache.Invalidate);
        return cache;
    }

    private static void ScanVisibleWindows(List<VisibleWindowEntry> entries)
    {
        GCHandle handle = GCHandle.Alloc(entries);
        try
        {
            NativeMethods.EnumWindows(&EnumVisibleWindowCallback, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }
    }

    internal static nint FindVisibleWindowForProcess(uint pid)
    {
        nint found = 0;
        GCHandle handle = GCHandle.Alloc(new WindowSearch(pid));
        try
        {
            NativeMethods.EnumWindows(&FindWindowCallback, GCHandle.ToIntPtr(handle));
            var search = (WindowSearch)handle.Target!;
            found = search.Found;
        }
        finally
        {
            handle.Free();
        }

        return found;
    }

    /// <summary>
    /// Resolves the application process that visually owns a top-level window. Packaged UWP apps
    /// render inside an ApplicationFrameHost-owned <c>ApplicationFrameWindow</c>; the visible top-level
    /// window belongs to the child <c>Windows.UI.Core.CoreWindow</c> process. Win32 windows keep their PID.
    /// </summary>
    internal static uint GetWindowOwnerPid(nint hwnd)
    {
        NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0)
        {
            return 0;
        }

        char* className = stackalloc char[64];
        int classLength = NativeMethods.GetClassNameW(hwnd, className, 64);
        if (!ClassNameEquals(className, classLength, ApplicationFrameWindowClass))
        {
            return pid;
        }

        nint child = 0;
        while ((child = NativeMethods.FindWindowExW(hwnd, child, CoreWindowClass, null)) != 0)
        {
            NativeMethods.GetWindowThreadProcessId(child, out uint childPid);
            uint owner = SelectOwnerPid(pid, childPid);
            if (owner != pid)
            {
                return owner;
            }
        }

        return SelectOwnerPid(pid, 0);
    }

    internal static uint SelectOwnerPid(uint windowPid, uint childPid) =>
        windowPid != 0 && childPid != 0 && childPid != windowPid ? childPid : windowPid;

    internal static bool IsCloakedWindow(nint hwnd) =>
        NativeMethods.DwmGetWindowAttribute(hwnd, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    /// <summary>
    /// User-facing top-level window check: visible, not cloaked, not an unowned tool window,
    /// not a hidden owned helper window, and not a zero-size non-minimized window.
    /// Minimized windows are kept because minimized apps still count as having a window.
    /// </summary>
    internal static bool IsVisibleAppWindow(nint hwnd)
    {
        if (NativeMethods.IsWindowVisible(hwnd) == 0 || IsCloakedWindow(hwnd))
        {
            return false;
        }

        long exStyle = NativeMethods.GetWindowLongPtrW(hwnd, GwlExStyle);
        if ((exStyle & WsExToolWindow) != 0 && (exStyle & WsExAppWindow) == 0)
        {
            return false;
        }

        if ((exStyle & WsExAppWindow) == 0 && NativeMethods.GetWindow(hwnd, GwOwner) != 0)
        {
            return false;
        }

        if (NativeMethods.IsIconic(hwnd) == 0
            && NativeMethods.GetWindowRect(hwnd, out NativeMethods.RectNative rect) != 0
            && (rect.Right <= rect.Left || rect.Bottom <= rect.Top))
        {
            return false;
        }

        return true;
    }

    private static bool ClassNameEquals(char* buffer, int length, string expected)
    {
        if (length != expected.Length)
        {
            return false;
        }

        for (int i = 0; i < length; i++)
        {
            if (char.ToUpperInvariant(buffer[i]) != char.ToUpperInvariant(expected[i]))
            {
                return false;
            }
        }

        return true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int EnumVisibleWindowCallback(nint hwnd, nint lParam)
    {
        if (IsVisibleAppWindow(hwnd)
            && GCHandle.FromIntPtr(lParam).Target is List<VisibleWindowEntry> entries)
        {
            uint pid = GetWindowOwnerPid(hwnd);
            if (pid != 0)
            {
                entries.Add(new VisibleWindowEntry(hwnd, pid));
            }
        }

        return 1;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int FindWindowCallback(nint hwnd, nint lParam)
    {
        if (GCHandle.FromIntPtr(lParam).Target is WindowSearch state
            && IsVisibleAppWindow(hwnd))
        {
            uint pid = GetWindowOwnerPid(hwnd);
            if (pid == state.Pid)
            {
                state.Found = hwnd;
                return 0;
            }
        }

        return 1;
    }

    /// <summary>
    /// Returns "有效", "未签名", "无效" or "不可用". Embedded Authenticode is verified first;
    /// catalog-signed files are recognized only when <paramref name="allowCatalog"/> is true.
    /// Security-sensitive callers (update/IFEO/elevation) keep the stricter embedded-only policy.
    /// </summary>
    internal static string GetSignatureStatus(string? filePath, bool allowCatalog = true)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !System.IO.File.Exists(filePath))
        {
            return "不可用";
        }

        FileTrustResult trust = WindowsFileTrust.Verify(filePath, allowCatalog);
        if (trust.IsSigned == true && trust.IsValid)
        {
            return "有效";
        }

        if (trust.Kind == FileTrustKind.Unknown)
        {
            return "不可用";
        }

        return trust.IsSigned == false ? "未签名" : "无效";
    }

    private sealed class WindowSearch(uint pid)
    {
        public uint Pid { get; } = pid;

        public nint Found { get; set; }
    }
}
