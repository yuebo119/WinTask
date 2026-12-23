using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// Lightweight cached PID → hosted service display-name map built from a single
/// EnumServicesStatusEx call (no per-service config queries). Used only for friendly process names
/// such as "服务主机: Diagnostic Policy Service"; failures degrade to an empty map.
/// </summary>
internal sealed class ServicePidNameIndex
{
    private const long RefreshTtlMs = 15000;
    private readonly Lock _gate = new();
    private Dictionary<uint, (string Name, int Count)> _byPid = new();
    private long _nextRefreshAtMs;

    public (string? Name, int Count) Lookup(uint pid)
    {
        if (pid == 0)
        {
            return (null, 0);
        }

        long now = Environment.TickCount64;
        lock (_gate)
        {
            if (now >= _nextRefreshAtMs)
            {
                _byPid = Build();
                _nextRefreshAtMs = now + RefreshTtlMs;
            }

            return _byPid.TryGetValue(pid, out (string Name, int Count) entry)
                ? (entry.Name, entry.Count)
                : (null, 0);
        }
    }

    private static unsafe Dictionary<uint, (string Name, int Count)> Build()
    {
        var result = new Dictionary<uint, (string Name, int Count)>();
        nint scm = NativeMethods.OpenSCManagerW(null, null, NativeMethods.ScManagerConnect | NativeMethods.ScManagerEnumerateService);
        if (scm == 0)
        {
            return result;
        }

        try
        {
            int size = 64 * 1024;
            byte[] buffer = new byte[size];
            for (int attempt = 0; attempt < 6; attempt++)
            {
                uint resume = 0;
                int ok;
                uint needed;
                uint returned;
                fixed (byte* ptr = buffer)
                {
                    ok = NativeMethods.EnumServicesStatusExW(
                        scm,
                        NativeMethods.ScEnumProcessInfo,
                        NativeMethods.ServiceWin32,
                        NativeMethods.ServiceStateAll,
                        ptr,
                        (uint)buffer.Length,
                        out needed,
                        out returned,
                        ref resume,
                        null);
                }

                if (ok == 0)
                {
                    int error = Marshal.GetLastWin32Error();
                    if ((error == WindowsNative.ErrorInsufficientBuffer || error == 234) && needed > buffer.Length && needed <= 16 * 1024 * 1024)
                    {
                        buffer = new byte[needed + 4096];
                        continue;
                    }

                    return result;
                }

                int stride = sizeof(EnumServiceStatusProcess);
                fixed (byte* ptr = buffer)
                {
                    for (int i = 0; i < returned; i++)
                    {
                        var entry = (EnumServiceStatusProcess*)(ptr + i * stride);
                        uint pid = entry->Status.ProcessId;
                        if (pid == 0 || entry->DisplayName == 0)
                        {
                            continue;
                        }

                        string? displayName = Marshal.PtrToStringUni(entry->DisplayName);
                        if (string.IsNullOrWhiteSpace(displayName))
                        {
                            continue;
                        }

                        displayName = displayName.Trim();
                        if (!result.TryGetValue(pid, out (string Name, int Count) existing))
                        {
                            result[pid] = (displayName, 1);
                        }
                        else if (!string.Equals(existing.Name, displayName, StringComparison.OrdinalIgnoreCase))
                        {
                            result[pid] = (existing.Name, existing.Count + 1);
                        }
                    }
                }

                return result;
            }

            return result;
        }
        finally
        {
            NativeMethods.CloseServiceHandle(scm);
        }
    }
}
