using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// Fail-closed process identity verification shared by action, diagnostics, metadata, signature and
/// advanced-operation adapters. An unreadable or missing creation time is never treated as a match.
/// </summary>
internal static class WindowsProcessIdentity
{
    /// <summary>Returns the verified creation time, or 0 when the identity cannot be confirmed.</summary>
    public static long VerifyCreationTime(nint handle, ProcessKey expected)
    {
        long creation = WindowsNative.QueryCreationTime(handle);
        if (creation == 0 || expected.CreationTime100ns == 0 || creation != expected.CreationTime100ns)
        {
            return 0;
        }

        return creation;
    }

    public static bool IsSelfOrProtected(ProcessKey key, string? name, nint handle = 0)
    {
        if (key.Pid == NativeMethods.GetCurrentProcessId())
        {
            return true;
        }

        if (ProcessProtectionPolicy.IsProtectedName(name))
        {
            return true;
        }

        return handle != 0 && WindowsNative.IsHandleProtected(handle);
    }

    public static string? ProtectedReason(ProcessKey key, string? name)
    {
        if (key.Pid == NativeMethods.GetCurrentProcessId())
        {
            return "不能对 WinTask 自身执行此操作";
        }

        return ProcessProtectionPolicy.IsProtectedName(name) ? "受保护进程，无法执行此操作" : null;
    }
}
