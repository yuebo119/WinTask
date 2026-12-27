using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// Executes policy-approved process commands in the current integrity level. Every target is
/// re-verified by creation time (ProcessKey) and protection level before acting.
/// </summary>
public sealed unsafe class WindowsProcessActionService : IProcessActionService, IProcessPriorityReader
{
    private const uint ProcessSetInformation = 0x0200;
    private const uint ProcessSuspendResume = 0x0800;
    private readonly NativeProcessSnapshotSource _snapshotSource;
    private readonly ILatestSnapshotSource? _snapshots;

    public WindowsProcessActionService(NativeProcessSnapshotSource? snapshotSource = null, ILatestSnapshotSource? snapshots = null)
    {
        _snapshotSource = snapshotSource ?? new NativeProcessSnapshotSource();
        _snapshots = snapshots;
    }

    private readonly record struct TreeEntry(ProcessKey Key, uint ParentPid, string Name, bool IsProtected);

    private bool TryReadProcessTree(CancellationToken cancellationToken, out TreeEntry[] entries, out string? error)
    {
        SnapshotLease? lease = _snapshots?.AcquireLatest();
        if (lease is not null)
        {
            using (lease)
            {
                ProcessSnapshot snapshot = lease.Snapshot;
                int count = Math.Min(snapshot.Count, snapshot.Columns.Count);
                entries = new TreeEntry[count];
                for (int i = 0; i < count; i++)
                {
                    ProcessRowView row = snapshot.Columns.Row(i);
                    entries[i] = new TreeEntry(row.Key, row.ParentPid, row.Name ?? string.Empty, row.IsProtected);
                }

                error = null;
                return true;
            }
        }

        Result<RawProcessBatch> batchResult;
        try
        {
            batchResult = _snapshotSource.ReadAsync(cancellationToken).AsTask().GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            entries = [];
            error = "无法读取进程树";
            return false;
        }

        if (!batchResult.IsSuccess)
        {
            entries = [];
            error = "无法读取进程树";
            return false;
        }

        RawProcessSample[] processes = batchResult.Value.Processes;
        int processCount = batchResult.Value.Count;
        entries = new TreeEntry[processCount];
        for (int i = 0; i < processCount; i++)
        {
            RawProcessSample process = processes[i];
            entries[i] = new TreeEntry(process.Key, process.ParentPid, process.Name ?? string.Empty, process.IsProtected);
        }

        error = null;
        return true;
    }

    public async ValueTask<CommandOutcome> ExecuteAsync(ProcessCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        return command.Kind switch
        {
            ProcessCommandKind.EndProcess => TerminateSingle(command),
            ProcessCommandKind.EndProcessTree => await TerminateTreeAsync(command, cancellationToken).ConfigureAwait(false),
            ProcessCommandKind.SetPriority => SetPriority(command),
            ProcessCommandKind.SetEfficiencyMode => SetEfficiencyMode(command),
            ProcessCommandKind.Suspend => SuspendResume(command, suspend: true),
            ProcessCommandKind.Resume => SuspendResume(command, suspend: false),
            ProcessCommandKind.RestartExplorer => await RestartExplorerAsync(cancellationToken).ConfigureAwait(false),
            ProcessCommandKind.SwitchToWindow => SwitchToWindow(command),
            ProcessCommandKind.OpenFileLocation => OpenFileLocation(command),
            ProcessCommandKind.RunNewTask => RunNewTask(command),
            ProcessCommandKind.Copy => CommandOutcome.Ok(),
            _ => CommandOutcome.Fail(WinTaskErrorCodes.NotSupported, "不支持的命令", "execute"),
        };
    }

    private static CommandOutcome TerminateSingle(ProcessCommand command)
    {
        (nint handle, CommandOutcome? error) = OpenVerified(command, WindowsNative.ProcessTerminate);
        if (error is not null)
        {
            return error;
        }

        try
        {
            if (NativeMethods.TerminateProcess(handle, 1) == 0)
            {
                int native = Marshal.GetLastWin32Error();
                return CommandOutcome.Fail(WinTaskErrorCodes.AccessDenied, "结束进程失败", "terminate", native);
            }

            return CommandOutcome.Ok("已结束进程");
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private ValueTask<CommandOutcome> TerminateTreeAsync(ProcessCommand command, CancellationToken cancellationToken)
    {
        if (command.Target is not { } target)
        {
            return ValueTask.FromResult(CommandOutcome.Fail(WinTaskErrorCodes.InvalidArgument, "缺少目标进程", "validate"));
        }

        return ValueTask.FromResult(TerminateTreeCore(target, cancellationToken));
    }

    private CommandOutcome TerminateTreeCore(ProcessKey target, CancellationToken cancellationToken)
    {
        if (!TryReadProcessTree(cancellationToken, out TreeEntry[] entries, out _))
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, "无法读取进程树", "tree");
        }

        TreeEntry root = default;
        bool hasRoot = false;
        var childrenByParent = new Dictionary<uint, List<TreeEntry>>(entries.Length);
        for (int i = 0; i < entries.Length; i++)
        {
            TreeEntry entry = entries[i];
            if (entry.Key.Equals(target))
            {
                root = entry;
                hasRoot = true;
            }
            else if (entry.ParentPid != 0 && entry.ParentPid != entry.Key.Pid)
            {
                if (!childrenByParent.TryGetValue(entry.ParentPid, out List<TreeEntry>? siblings))
                {
                    siblings = [];
                    childrenByParent.Add(entry.ParentPid, siblings);
                }

                siblings.Add(entry);
            }
        }

        if (!hasRoot)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.ProcessGone, "目标进程已退出", "tree");
        }

        var members = new List<ProcessKey>();
        var visited = new HashSet<ProcessKey>();
        var stack = new Stack<TreeEntry>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            TreeEntry current = stack.Pop();
            if (!visited.Add(current.Key))
            {
                continue;
            }

            if (ProcessProtectionPolicy.IsHardProtected(current.Key, current.Name, current.IsProtected, NativeMethods.GetCurrentProcessId()))
            {
                return CommandOutcome.Fail(WinTaskErrorCodes.ProtectedProcess, "进程树包含受保护进程，无法结束", "tree");
            }

            members.Add(current.Key);
            if (childrenByParent.TryGetValue(current.Key.Pid, out List<TreeEntry>? children))
            {
                for (int i = children.Count - 1; i >= 0; i--)
                {
                    TreeEntry child = children[i];
                    if (!visited.Contains(child.Key) && ProcessTopology.IsValidParentLink(current.Key, child.Key))
                    {
                        stack.Push(child);
                    }
                }
            }
        }

        int terminated = 0;
        CommandOutcome? firstFailure = null;
        for (int i = members.Count - 1; i >= 0; i--)
        {
            ProcessKey key = members[i];
            string childName = string.Empty;
            bool childProtected = false;
            for (int e = 0; e < entries.Length; e++)
            {
                if (entries[e].Key.Equals(key))
                {
                    childName = entries[e].Name;
                    childProtected = entries[e].IsProtected;
                    break;
                }
            }

            var childCommand = new ProcessCommand
            {
                Kind = ProcessCommandKind.EndProcess,
                Target = key,
                TargetName = childName,
                TargetIsProtected = childProtected,
            };
            (nint handle, CommandOutcome? error) = OpenVerified(childCommand, WindowsNative.ProcessTerminate);
            if (error is not null)
            {
                if (error.ErrorCode == WinTaskErrorCodes.ProcessGone)
                {
                    continue;
                }

                firstFailure ??= error;
                continue;
            }

            try
            {
                if (NativeMethods.TerminateProcess(handle, 1) != 0)
                {
                    terminated++;
                }
                else
                {
                    int native = Marshal.GetLastWin32Error();
                    firstFailure ??= CommandOutcome.Fail(WinTaskErrorCodes.AccessDenied, "结束进程失败", "terminate", native);
                }
            }
            finally
            {
                NativeMethods.CloseHandle(handle);
            }
        }

        if (firstFailure is not null)
        {
            return firstFailure;
        }

        return CommandOutcome.Ok(string.Create(CultureInfo.InvariantCulture, $"已结束 {terminated} 个进程"));
    }

    public ValueTask<Result<ProcessPriorityLevel>> GetPriorityAsync(
        ProcessKey target,
        string? targetName = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (target.IsEmpty)
        {
            return ValueTask.FromResult(Result<ProcessPriorityLevel>.Failure(WinTaskErrorCodes.InvalidArgument, "缺少目标进程", "read-priority"));
        }

        if (ProcessProtectionPolicy.IsProtectedName(targetName))
        {
            return ValueTask.FromResult(Result<ProcessPriorityLevel>.Failure(WinTaskErrorCodes.ProtectedProcess, "受保护进程，无法读取优先级", "read-priority"));
        }

        if (target.Pid == NativeMethods.GetCurrentProcessId())
        {
            return ValueTask.FromResult(Result<ProcessPriorityLevel>.Failure(WinTaskErrorCodes.ProtectedProcess, "不能对 WinTask 自身执行此操作", "read-priority"));
        }

        nint handle = NativeMethods.OpenProcess(WindowsNative.ProcessQueryLimitedInformation, 0, target.Pid);
        if (handle == 0)
        {
            int native = Marshal.GetLastWin32Error();
            string code = native == WindowsNative.ErrorAccessDenied
                ? (WindowsNative.IsProcessElevated() ? WinTaskErrorCodes.AccessDenied : WinTaskErrorCodes.NeedsElevation)
                : WinTaskErrorCodes.ProcessGone;
            return ValueTask.FromResult(Result<ProcessPriorityLevel>.Failure(code, "无法打开目标进程读取优先级", "read-priority"));
        }

        try
        {
            long creation = WindowsNative.QueryCreationTime(handle);
            if (creation == 0 || target.CreationTime100ns == 0 || creation != target.CreationTime100ns)
            {
                return ValueTask.FromResult(Result<ProcessPriorityLevel>.Failure(WinTaskErrorCodes.IdentityMismatch, "无法确认目标进程身份", "read-priority"));
            }

            uint raw = NativeMethods.GetPriorityClass(handle);
            if (raw == 0)
            {
                int native = Marshal.GetLastWin32Error();
                return ValueTask.FromResult(Result<ProcessPriorityLevel>.Failure(WinTaskErrorCodes.SourceFailed, "无法读取进程优先级类别", "read-priority"));
            }

            return ValueTask.FromResult(Result<ProcessPriorityLevel>.Success(ProcessPriority.FromNativeClass((int)raw)));
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private static CommandOutcome SetPriority(ProcessCommand command)
    {
        if (command.Priority is not { } priority)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.InvalidArgument, "缺少优先级参数", "validate");
        }

        if (!ProcessPriority.TryToNativeClass(priority, out int flag))
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.InvalidArgument, "优先级参数无效", "validate");
        }

        (nint handle, CommandOutcome? error) = OpenVerified(command, ProcessSetInformation);
        if (error is not null)
        {
            return error;
        }

        try
        {
            if (NativeMethods.SetPriorityClass(handle, (uint)flag) == 0)
            {
                int native = Marshal.GetLastWin32Error();
                return CommandOutcome.Fail(native == 5 ? WinTaskErrorCodes.AccessDenied : WinTaskErrorCodes.SourceFailed, "设置优先级失败", "priority", native);
            }

            return CommandOutcome.Ok("已设置优先级");
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private CommandOutcome SetEfficiencyMode(ProcessCommand command)
    {
        (nint handle, CommandOutcome? error) = OpenVerified(command, ProcessSetInformation);
        if (error is not null)
        {
            return error;
        }

        try
        {
            var state = new ProcessPowerThrottlingState
            {
                Version = 1,
                ControlMask = 1,
                StateMask = command.EnableEfficiencyMode ? 1u : 0u,
            };
            if (NativeMethods.SetProcessInformation(handle, WindowsNative.ProcessPowerThrottlingClass, &state, (uint)sizeof(ProcessPowerThrottlingState)) == 0)
            {
                int native = Marshal.GetLastWin32Error();
                string code = native is 5 ? WinTaskErrorCodes.AccessDenied : native is 87 or 50 ? WinTaskErrorCodes.NotSupported : WinTaskErrorCodes.SourceFailed;
                return CommandOutcome.Fail(code, native is 87 or 50 ? "当前系统不支持效率模式" : "切换效率模式失败", "efficiency", native);
            }

            if (command.Target is { } target)
            {
                _snapshotSource.NotifyEfficiencyModeChanged(target, command.EnableEfficiencyMode);
            }

            return CommandOutcome.Ok(command.EnableEfficiencyMode ? "已启用效率模式" : "已退出效率模式");
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private static CommandOutcome SuspendResume(ProcessCommand command, bool suspend)
    {
        if (command.IsFrozen)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.FrozenProcess, "进程已冻结，拒绝暂停或恢复", "policy");
        }

        (nint handle, CommandOutcome? error) = OpenVerified(command, ProcessSuspendResume);
        if (error is not null)
        {
            return error;
        }

        try
        {
            int status = suspend ? NativeMethods.NtSuspendProcess(handle) : NativeMethods.NtResumeProcess(handle);
            if (status != 0)
            {
                return CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, suspend ? "暂停进程失败" : "恢复进程失败", "suspend", status);
            }

            return CommandOutcome.Ok(suspend ? "已暂停进程" : "已恢复进程");
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private ValueTask<CommandOutcome> RestartExplorerAsync(CancellationToken cancellationToken)
    {
        if (!TryReadProcessTree(cancellationToken, out TreeEntry[] entries, out _))
        {
            return ValueTask.FromResult(CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, "无法读取进程列表", "explorer"));
        }

        uint selfPid = NativeMethods.GetCurrentProcessId();
        int terminated = 0;
        for (int i = 0; i < entries.Length; i++)
        {
            TreeEntry process = entries[i];
            if (!process.Name.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) || process.Key.Pid == selfPid)
            {
                continue;
            }

            var command = new ProcessCommand { Kind = ProcessCommandKind.EndProcess, Target = process.Key };
            (nint handle, CommandOutcome? error) = OpenVerified(command, WindowsNative.ProcessTerminate);
            if (error is not null)
            {
                if (error.ErrorCode == WinTaskErrorCodes.ProcessGone)
                {
                    continue;
                }

                return ValueTask.FromResult(error);
            }

            try
            {
                if (NativeMethods.TerminateProcess(handle, 1) != 0)
                {
                    terminated++;
                }
            }
            finally
            {
                NativeMethods.CloseHandle(handle);
            }
        }

        string explorerPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        if (!File.Exists(explorerPath))
        {
            explorerPath = "explorer.exe";
        }

        CommandOutcome start = StartProcess(explorerPath, null, null);
        if (!start.Success)
        {
            return ValueTask.FromResult(start);
        }

        return ValueTask.FromResult(terminated > 0
            ? CommandOutcome.Ok(string.Create(CultureInfo.InvariantCulture, $"已重新启动资源管理器（结束 {terminated} 个旧进程）"))
            : CommandOutcome.Ok("已启动资源管理器"));
    }

    private static CommandOutcome SwitchToWindow(ProcessCommand command)
    {
        if (command.Target is not { } key)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.InvalidArgument, "缺少目标进程", "validate");
        }

        nint verify = NativeMethods.OpenProcess(WindowsNative.ProcessQueryLimitedInformation, 0, key.Pid);
        if (verify == 0)
        {
            int native = Marshal.GetLastWin32Error();
            return CommandOutcome.Fail(native == 5 ? WinTaskErrorCodes.AccessDenied : WinTaskErrorCodes.ProcessGone, "目标进程已退出或不可访问", "window", native);
        }

        try
        {
            if (WindowsProcessIdentity.VerifyCreationTime(verify, key) == 0)
            {
                return CommandOutcome.Fail(WinTaskErrorCodes.IdentityMismatch, "无法确认目标进程身份", "window");
            }

            nint window = WindowsNative.FindVisibleWindowForProcess(key.Pid);
            if (window == 0)
            {
                return CommandOutcome.Fail(ActionErrorCodes.NoVisibleWindowCode, "该进程没有可见窗口", "window");
            }

            if (NativeMethods.IsIconic(window) != 0)
            {
                NativeMethods.ShowWindow(window, 9);
            }

            NativeMethods.SetForegroundWindow(window);
            return CommandOutcome.Ok("已切换到窗口");
        }
        finally
        {
            NativeMethods.CloseHandle(verify);
        }
    }

    private static CommandOutcome OpenFileLocation(ProcessCommand command)
    {
        string? path = command.ExecutablePath;
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || !File.Exists(path) || path.Contains('"', StringComparison.Ordinal))
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.InvalidArgument, "缺少可执行文件路径", "open-location");
        }

        try
        {
            var info = new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = "/select,\"" + path + "\"",
                UseShellExecute = false,
            };
            using Process? process = Process.Start(info);
            return process is null
                ? CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, "无法打开资源管理器", "open-location")
                : CommandOutcome.Ok("已在资源管理器中定位文件");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, "无法打开资源管理器", "open-location");
        }
    }

    private static CommandOutcome RunNewTask(ProcessCommand command)
    {
        string? requested = command.ExecutablePath?.Trim();
        if (string.IsNullOrWhiteSpace(requested))
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.InvalidArgument, "请输入要运行的程序", "run-new-task");
        }

        if (requested.IndexOf('"', StringComparison.Ordinal) >= 0 || requested.IndexOf('\n', StringComparison.Ordinal) >= 0 || requested.IndexOf('\r', StringComparison.Ordinal) >= 0)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.InvalidArgument, "程序路径包含非法字符", "run-new-task");
        }

        string? resolved = ResolveExecutable(requested);
        if (resolved is null)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.InvalidArgument, "找不到要运行的程序", "run-new-task");
        }

        if (!string.IsNullOrWhiteSpace(command.WorkingDirectory) && !Directory.Exists(command.WorkingDirectory))
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.InvalidArgument, "工作目录不存在", "run-new-task");
        }

        return StartProcess(resolved, command.Arguments, command.WorkingDirectory);
    }

    private static string? ResolveExecutable(string requested)
    {
        if (Path.IsPathFullyQualified(requested))
        {
            return File.Exists(requested) ? requested : null;
        }

        if (requested.Contains('\\', StringComparison.Ordinal) || requested.Contains('/', StringComparison.Ordinal))
        {
            return File.Exists(requested) ? Path.GetFullPath(requested) : null;
        }

        Span<char> buffer = stackalloc char[1024];
        fixed (char* ptr = buffer)
        {
            uint length = NativeMethods.SearchPathW(null, requested, ".exe", (uint)buffer.Length, ptr, null);
            if (length == 0 || length >= buffer.Length)
            {
                return null;
            }

            return new string(ptr, 0, (int)length);
        }
    }

    private static CommandOutcome StartProcess(string executablePath, string? arguments, string? workingDirectory)
    {
        var startup = new StartupInfo { Cb = (uint)sizeof(StartupInfo) };
        string commandLine = arguments is null
            ? "\"" + executablePath + "\""
            : "\"" + executablePath + "\" " + arguments;
        char[] mutableCommandLine = (commandLine + "\0").ToCharArray();
        fixed (char* commandLinePtr = mutableCommandLine)
        {
            if (NativeMethods.CreateProcessW(
                executablePath,
                commandLinePtr,
                0,
                0,
                0,
                0,
                0,
                string.IsNullOrWhiteSpace(workingDirectory) ? null : workingDirectory,
                ref startup,
                out ProcessInformation processInfo) == 0)
            {
                int native = Marshal.GetLastWin32Error();
                return CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, "启动进程失败", "run-new-task", native);
            }

            NativeMethods.CloseHandle(processInfo.Thread);
            NativeMethods.CloseHandle(processInfo.Process);
            return CommandOutcome.Ok("已启动新任务");
        }
    }

    private static (nint Handle, CommandOutcome? Error) OpenVerified(ProcessCommand command, uint access)
    {
        if (command.Target is not { } key || key.IsEmpty)
        {
            return (0, CommandOutcome.Fail(WinTaskErrorCodes.InvalidArgument, "缺少目标进程", "validate"));
        }

        if (ProcessProtectionPolicy.IsProtectedName(command.TargetName))
        {
            return (0, CommandOutcome.Fail(WinTaskErrorCodes.ProtectedProcess, "受保护进程，无法执行此操作", "verify"));
        }

        if (key.Pid == NativeMethods.GetCurrentProcessId())
        {
            return (0, CommandOutcome.Fail(WinTaskErrorCodes.ProtectedProcess, "不能对 WinTask 自身执行此操作", "verify"));
        }

        nint handle = NativeMethods.OpenProcess(access | WindowsNative.ProcessQueryLimitedInformation, 0, key.Pid);
        if (handle == 0)
        {
            int native = Marshal.GetLastWin32Error();
            if (native == WindowsNative.ErrorAccessDenied)
            {
                string code = WindowsNative.IsProcessElevated() ? WinTaskErrorCodes.AccessDenied : WinTaskErrorCodes.NeedsElevation;
                return (0, CommandOutcome.Fail(code, "需要管理员权限才能操作目标进程", "open", native));
            }

            return (0, CommandOutcome.Fail(WinTaskErrorCodes.ProcessGone, "目标进程已退出", "open", native));
        }

        if (WindowsProcessIdentity.VerifyCreationTime(handle, key) == 0)
        {
            NativeMethods.CloseHandle(handle);
            return (0, CommandOutcome.Fail(WinTaskErrorCodes.IdentityMismatch, "无法确认目标进程身份", "verify"));
        }

        if (WindowsNative.IsHandleProtected(handle))
        {
            NativeMethods.CloseHandle(handle);
            return (0, CommandOutcome.Fail(WinTaskErrorCodes.ProtectedProcess, "受保护进程，无法执行此操作", "verify"));
        }

        return (handle, null);
    }

}

/// <summary>Error codes shared with Engine's command policy; duplicated here because Windows does not reference Engine.</summary>
internal static class ActionErrorCodes
{
    public const string NoVisibleWindowCode = "E_NO_VISIBLE_WINDOW";
}
