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

    internal static void FillWindowStates(HashSet<uint> visiblePids, HashSet<uint> hungPids)
    {
        visiblePids.Clear();
        hungPids.Clear();
        var state = new WindowScanState(visiblePids, hungPids);
        GCHandle handle = GCHandle.Alloc(state);
        try
        {
            NativeMethods.EnumWindows(&EnumWindowStateCallback, GCHandle.ToIntPtr(handle));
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

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int EnumWindowStateCallback(nint hwnd, nint lParam)
    {
        if (NativeMethods.IsWindowVisible(hwnd) != 0)
        {
            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid != 0 && GCHandle.FromIntPtr(lParam).Target is WindowScanState state)
            {
                state.VisiblePids.Add(pid);
                if (NativeMethods.IsHungAppWindow(hwnd) != 0)
                {
                    state.HungPids.Add(pid);
                }
            }
        }

        return 1;
    }

    private sealed class WindowScanState(HashSet<uint> visiblePids, HashSet<uint> hungPids)
    {
        public HashSet<uint> VisiblePids { get; } = visiblePids;

        public HashSet<uint> HungPids { get; } = hungPids;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int FindWindowCallback(nint hwnd, nint lParam)
    {
        if (GCHandle.FromIntPtr(lParam).Target is WindowSearch state
            && NativeMethods.IsWindowVisible(hwnd) != 0)
        {
            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == state.Pid)
            {
                state.Found = hwnd;
                return 0;
            }
        }

        return 1;
    }

    /// <summary>Returns "有效", "未签名", "无效" or "不可用" using offline WinVerifyTrust settings.</summary>
    internal static string GetSignatureStatus(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !System.IO.File.Exists(filePath))
        {
            return "不可用";
        }

        Guid action = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        fixed (char* path = filePath)
        {
            var fileInfo = new WintrustFileInfo
            {
                CbStruct = (uint)sizeof(WintrustFileInfo),
                FilePath = path,
                FileHandle = 0,
                KnownSubject = 0,
            };
            var data = new WintrustData
            {
                CbStruct = (uint)sizeof(WintrustData),
                UiChoice = 2,
                RevocationChecks = 0,
                UnionChoice = 1,
                File = &fileInfo,
                StateAction = 0,
                ProvFlags = 0x00001000 | 0x00000010,
            };
            int hr = NativeMethods.WinVerifyTrust(0, &action, &data);
            if (hr == 0)
            {
                return "有效";
            }

            return hr == unchecked((int)0x800B0100) ? "未签名" : "无效";
        }
    }

    private sealed class WindowSearch(uint pid)
    {
        public uint Pid { get; } = pid;

        public nint Found { get; set; }
    }
}
