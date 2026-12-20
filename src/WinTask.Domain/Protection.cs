using System;
using System.Collections.Generic;

namespace WinTask.Domain;

/// <summary>
/// Built-in hard protection list from docs/wintask-security-ipc-design.md §1.3.
/// Protected processes can never be ended, suspended, efficiency-toggled or re-prioritized.
/// </summary>
public static class ProcessProtectionPolicy
{
    public const string PolicyVersion = "protection-v1";

    private static readonly HashSet<string> s_protectedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "System Idle Process",
        "System",
        "Secure System",
        "Registry",
        "Memory Compression",
        "smss",
        "smss.exe",
        "csrss",
        "csrss.exe",
        "wininit",
        "wininit.exe",
        "services",
        "services.exe",
        "lsass",
        "lsass.exe",
        "winlogon",
        "winlogon.exe",
        "dwm",
        "dwm.exe",
        "WinTask",
        "WinTask.exe",
    };

    public static IReadOnlyCollection<string> ProtectedNames => s_protectedNames;

    public static bool IsProtectedName(string? processName) =>
        !string.IsNullOrEmpty(processName) && s_protectedNames.Contains(processName);

    /// <summary>Hard protection check: name list, PID 0/4, PPL flag, or this application itself.</summary>
    public static bool IsHardProtected(ProcessRow row, uint selfPid)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.IsProtected || row.Key.Pid is 0 or 4)
        {
            return true;
        }

        if (selfPid != 0 && row.Key.Pid == selfPid)
        {
            return true;
        }

        return IsProtectedName(row.Name);
    }

    public static bool IsHardProtected(ProcessKey key, string? name, bool isProtectedFlag, uint selfPid) =>
        isProtectedFlag || key.Pid is 0 or 4 || (selfPid != 0 && key.Pid == selfPid) || IsProtectedName(name);

    public static bool IsExplorer(ProcessRow row) =>
        row.Name.Equals("explorer", StringComparison.OrdinalIgnoreCase)
        || row.Name.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase);
}
