using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// Process minidump creation and UAC file virtualization query/toggle (0.3-044). Both verify
/// process identity first and return structured errors; destructive operations are never retried.
/// </summary>
public sealed unsafe class WindowsProcessDiagnosticsService : IProcessDiagnosticsService
{
    private const uint ProcessQueryInformation = 0x0400;
    private const uint ProcessVmRead = 0x0010;
    private const uint TokenAdjustDefault = 0x0080;
    private const int TokenVirtualizationEnabledClass = 24;
    private const uint MiniDumpNormal = 0x00000000;
    private const uint MiniDumpWithFullMemory = 0x00000002;

    public async ValueTask<Result<ProcessDumpResult>> CreateDumpAsync(ProcessDumpRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(request.OutputPath))
        {
            return Result<ProcessDumpResult>.Failure(WinTaskErrorCodes.InvalidArgument, "转储保存路径为空", "dump");
        }

        return await DedicatedAsync.RunResultAsync(
            WorkDomain.ProcessDump,
            () => CreateDumpCore(request),
            "dump",
            cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<Result<UacVirtualizationInfo>> QueryVirtualizationAsync(ProcessKey key, CancellationToken cancellationToken = default) =>
        await DedicatedAsync.RunResultAsync(
            WorkDomain.Management,
            () => QueryVirtualizationCore(key),
            "uac-virtualization",
            cancellationToken).ConfigureAwait(false);

    public ValueTask<CommandOutcome> SetVirtualizationAsync(ProcessKey key, bool enabled, CancellationToken cancellationToken = default) =>
        new(DedicatedAsync.RunOutcomeAsync(
            WorkDomain.Management,
            () => SetVirtualizationCore(key, enabled),
            "uac-virtualization",
            cancellationToken));

    private static Result<ProcessDumpResult> CreateDumpCore(ProcessDumpRequest request)
    {
        string path = Path.GetFullPath(request.OutputPath);
        if (File.Exists(path))
        {
            return Result<ProcessDumpResult>.Failure(WinTaskErrorCodes.FileExists, "目标转储文件已存在，请选择新文件名", "dump");
        }

        string? directory = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
        {
            return Result<ProcessDumpResult>.Failure(WinTaskErrorCodes.InvalidArgument, "目标转储目录不存在", "dump");
        }

        nint handle = NativeMethods.OpenProcess(ProcessQueryInformation | ProcessVmRead, 0, request.Key.Pid);
        if (handle == 0)
        {
            int error = Marshal.GetLastWin32Error();
            return Result<ProcessDumpResult>.Failure(
                error == WindowsNative.ErrorAccessDenied ? WinTaskErrorCodes.NeedsElevation : WinTaskErrorCodes.ProcessGone,
                error == WindowsNative.ErrorAccessDenied ? "创建转储需要更高权限（管理员）" : "无法打开目标进程",
                "dump-open");
        }

        try
        {
            if (WindowsProcessIdentity.IsSelfOrProtected(request.Key, null, handle))
            {
                return Result<ProcessDumpResult>.Failure(WinTaskErrorCodes.ProtectedProcess, "不能对自身或受保护进程创建转储", "dump-verify");
            }

            if (WindowsProcessIdentity.VerifyCreationTime(handle, request.Key) == 0)
            {
                return Result<ProcessDumpResult>.Failure(WinTaskErrorCodes.IdentityMismatch, "无法确认目标进程身份", "dump-verify");
            }

            using FileStream stream = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024);
            uint dumpType = request.FullMemory ? MiniDumpWithFullMemory : MiniDumpNormal;
            int ok = NativeMethods.MiniDumpWriteDump(
                handle,
                request.Key.Pid,
                stream.SafeFileHandle.DangerousGetHandle(),
                dumpType,
                0,
                0,
                0);
            if (ok == 0)
            {
                int error = Marshal.GetLastWin32Error();
                stream.Close();
                TryDelete(path);
                string code = error switch
                {
                    5 => WindowsNative.IsProcessElevated() ? WinTaskErrorCodes.AccessDenied : WinTaskErrorCodes.NeedsElevation,
                    87 or 1168 => WinTaskErrorCodes.ProcessGone,
                    _ => WinTaskErrorCodes.SourceFailed,
                };
                return Result<ProcessDumpResult>.Failure(code, "创建转储失败（Win32 " + error.ToString(System.Globalization.CultureInfo.InvariantCulture) + "）", "dump-write");
            }

            stream.Flush();
            long size = stream.Length;
            return Result<ProcessDumpResult>.Success(new ProcessDumpResult(true, path, size, null, null));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            TryDelete(path);
            return Result<ProcessDumpResult>.Failure(
                ex is UnauthorizedAccessException ? WinTaskErrorCodes.PermissionDenied : WinTaskErrorCodes.SourceFailed,
                "无法写入转储文件",
                "dump-file");
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private static Result<UacVirtualizationInfo> QueryVirtualizationCore(ProcessKey key)
    {
        nint process = NativeMethods.OpenProcess(WindowsNative.ProcessQueryLimitedInformation, 0, key.Pid);
        if (process == 0)
        {
            int error = Marshal.GetLastWin32Error();
            return Result<UacVirtualizationInfo>.Failure(
                error == WindowsNative.ErrorAccessDenied ? WinTaskErrorCodes.AccessDenied : WinTaskErrorCodes.ProcessGone,
                "无法打开目标进程",
                "uac-virtualization-open");
        }

        try
        {
            if (WindowsProcessIdentity.VerifyCreationTime(process, key) == 0)
            {
                return Result<UacVirtualizationInfo>.Failure(WinTaskErrorCodes.IdentityMismatch, "无法确认目标进程身份", "uac-virtualization-verify");
            }

            if (NativeMethods.OpenProcessToken(process, WindowsNative.TokenQuery, out nint token) == 0)
            {
                int error = Marshal.GetLastWin32Error();
                return Result<UacVirtualizationInfo>.Failure(
                    error == WindowsNative.ErrorAccessDenied ? WinTaskErrorCodes.AccessDenied : WinTaskErrorCodes.SourceFailed,
                    "无法打开进程令牌",
                    "uac-virtualization-token");
            }

            try
            {
                uint enabled = 0;
                if (NativeMethods.GetTokenInformation(token, TokenVirtualizationEnabledClass, &enabled, sizeof(uint), out _) == 0)
                {
                    int error = Marshal.GetLastWin32Error();
                    return Result<UacVirtualizationInfo>.Success(new UacVirtualizationInfo(
                        key,
                        Supported: false,
                        Enabled: null,
                        Error: error == 87 ? "当前系统不支持查询 UAC 文件虚拟化" : "无法查询 UAC 文件虚拟化（Win32 " + error.ToString(System.Globalization.CultureInfo.InvariantCulture) + "）"));
                }

                return Result<UacVirtualizationInfo>.Success(new UacVirtualizationInfo(key, Supported: true, Enabled: enabled != 0));
            }
            finally
            {
                NativeMethods.CloseHandle(token);
            }
        }
        finally
        {
            NativeMethods.CloseHandle(process);
        }
    }

    private static CommandOutcome SetVirtualizationCore(ProcessKey key, bool enabled)
    {
        nint process = NativeMethods.OpenProcess(WindowsNative.ProcessQueryLimitedInformation, 0, key.Pid);
        if (process == 0)
        {
            int error = Marshal.GetLastWin32Error();
            return CommandOutcome.Fail(error == WindowsNative.ErrorAccessDenied ? WinTaskErrorCodes.AccessDenied : WinTaskErrorCodes.ProcessGone, "无法打开目标进程", "uac-virtualization-open", error);
        }

        try
        {
            if (WindowsProcessIdentity.IsSelfOrProtected(key, null, process))
            {
                return CommandOutcome.Fail(WinTaskErrorCodes.ProtectedProcess, "不能对自身或受保护进程切换 UAC 虚拟化", "uac-virtualization-verify");
            }

            if (WindowsProcessIdentity.VerifyCreationTime(process, key) == 0)
            {
                return CommandOutcome.Fail(WinTaskErrorCodes.IdentityMismatch, "无法确认目标进程身份", "uac-virtualization-verify");
            }

            if (NativeMethods.OpenProcessToken(process, WindowsNative.TokenQuery | TokenAdjustDefault, out nint token) == 0)
            {
                int error = Marshal.GetLastWin32Error();
                return CommandOutcome.Fail(
                    error == WindowsNative.ErrorAccessDenied ? WinTaskErrorCodes.NeedsElevation : WinTaskErrorCodes.SourceFailed,
                    error == WindowsNative.ErrorAccessDenied ? "切换 UAC 虚拟化需要管理员权限" : "无法打开进程令牌",
                    "uac-virtualization-token",
                    error);
            }

            try
            {
                uint previous = 0;
                _ = NativeMethods.GetTokenInformation(token, TokenVirtualizationEnabledClass, &previous, sizeof(uint), out _);
                uint value = enabled ? 1u : 0u;
                if (NativeMethods.SetTokenInformation(token, TokenVirtualizationEnabledClass, &value, sizeof(uint)) == 0)
                {
                    int error = Marshal.GetLastWin32Error();
                    string code = error switch
                    {
                        5 => WindowsNative.IsProcessElevated() ? WinTaskErrorCodes.AccessDenied : WinTaskErrorCodes.NeedsElevation,
                        87 => WinTaskErrorCodes.NotSupported,
                        _ => WinTaskErrorCodes.SourceFailed,
                    };
                    string message = error switch
                    {
                        5 => "切换 UAC 虚拟化需要更高权限（SeTcbPrivilege）",
                        87 => "当前系统不支持切换 UAC 虚拟化",
                        _ => "切换 UAC 虚拟化失败（Win32 " + error.ToString(System.Globalization.CultureInfo.InvariantCulture) + "）",
                    };
                    return CommandOutcome.Fail(code, message, "uac-virtualization-set", error);
                }

                return CommandOutcome.Ok(enabled ? "已启用 UAC 文件虚拟化" : "已关闭 UAC 文件虚拟化");
            }
            finally
            {
                NativeMethods.CloseHandle(token);
            }
        }
        finally
        {
            NativeMethods.CloseHandle(process);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup of a partial dump.
        }
    }
}
