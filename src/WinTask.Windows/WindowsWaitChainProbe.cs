using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// Wait Chain Traversal wrapper (OpenThreadWaitChainSession/GetThreadWaitChain). Runs on a
/// background task and returns structured errors for access denied, timeout and process exit.
/// </summary>
public sealed unsafe class WindowsWaitChainProbe : IWaitChainProbe
{
    private const uint Th32csSnapThread = 0x00000004;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const int ErrorMoreData = 234;
    private const int ErrorSemTimeout = 121;
    private const int ErrorTimeout = 1460;
    private const int MaxNodes = 16;

    public async ValueTask<Result<WaitChainResult>> QueryAsync(ProcessKey key, uint threadId = 0, CancellationToken cancellationToken = default)
    {
        if (key.Pid <= 4)
        {
            return Result<WaitChainResult>.Failure(WinTaskErrorCodes.ProtectedProcess, "系统进程不支持等待链分析", "wct");
        }

        using var queryCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            Task<Result<WaitChainResult>> task = DedicatedAsync.RunAsync(
                WorkDomain.Management,
                () => QueryCore(key, threadId, queryCts.Token),
                queryCts.Token);
            Task completed = await Task.WhenAny(task, Task.Delay(TimeSpan.FromMilliseconds(2500), cancellationToken)).ConfigureAwait(false);
            if (completed != task)
            {
                queryCts.Cancel();
                cancellationToken.ThrowIfCancellationRequested();
                return Result<WaitChainResult>.Failure(WinTaskErrorCodes.WaitChainTimeout, "等待链查询超时", "wct");
            }

            return await task.ConfigureAwait(false);
        }
        catch (WorkQueueFullException ex)
        {
            return DedicatedAsync.MapFailure<WaitChainResult>(ex, "wct");
        }
        catch (OperationCanceledException)
        {
            return Result<WaitChainResult>.Failure(WinTaskErrorCodes.Cancelled, "等待链查询已取消", "wct");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return Result<WaitChainResult>.Failure(WinTaskErrorCodes.SourceFailed, ex.GetType().Name, "wct");
        }
    }

    private static Result<WaitChainResult> QueryCore(ProcessKey key, uint requestedThreadId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        nint verify = NativeMethods.OpenProcess(ProcessQueryLimitedInformation, 0, key.Pid);
        if (verify == 0)
        {
            int error = Marshal.GetLastWin32Error();
            return Result<WaitChainResult>.Failure(
                error == 5 ? WinTaskErrorCodes.WaitChainAccessDenied : WinTaskErrorCodes.ProcessGone,
                "无法打开目标进程验证身份",
                "wct");
        }

        try
        {
            if (WindowsProcessIdentity.VerifyCreationTime(verify, key) == 0)
            {
                return Result<WaitChainResult>.Failure(WinTaskErrorCodes.IdentityMismatch, "无法确认目标进程身份", "wct");
            }
        }
        finally
        {
            NativeMethods.CloseHandle(verify);
        }

        uint tid = requestedThreadId != 0 ? requestedThreadId : FindThreadId(key.Pid);
        if (tid == 0)
        {
            return Result<WaitChainResult>.Failure(WinTaskErrorCodes.ProcessGone, "无法找到目标进程的活动线程", "wct");
        }

        nint session = NativeMethods.OpenThreadWaitChainSession(0, 0);
        if (session == 0)
        {
            return Result<WaitChainResult>.Failure(WinTaskErrorCodes.SourceFailed, "无法打开等待链会话", "wct");
        }

        try
        {
            uint count = MaxNodes;
            var buffer = new WaitChainNodeInfo[MaxNodes];
            fixed (WaitChainNodeInfo* pointer = buffer)
            {
                int ok = NativeMethods.GetThreadWaitChain(session, 0, 7, tid, ref count, pointer, out int isCycle);
                if (ok == 0)
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error == ErrorMoreData && count > MaxNodes)
                    {
                        count = Math.Min(count, MaxNodes);
                        ok = NativeMethods.GetThreadWaitChain(session, 0, 7, tid, ref count, pointer, out isCycle);
                        error = ok == 0 ? Marshal.GetLastWin32Error() : 0;
                    }

                    // ERROR_MORE_DATA still fills a valid partial chain in NodeInfoArray.
                    if (ok == 0 && error != ErrorMoreData)
                    {
                        if (error == 5 || error == 87 || error == 0)
                        {
                            return Result<WaitChainResult>.Failure(WinTaskErrorCodes.WaitChainAccessDenied, "权限不足或参数无效，无法读取等待链", "wct");
                        }

                        if (error is ErrorSemTimeout or ErrorTimeout)
                        {
                            return Result<WaitChainResult>.Failure(WinTaskErrorCodes.WaitChainTimeout, "等待链查询超时", "wct");
                        }

                        if (error == 1168 || error == 1169)
                        {
                            return Result<WaitChainResult>.Failure(WinTaskErrorCodes.ProcessGone, "进程已退出或线程不存在", "wct");
                        }

                        if (error == 50)
                        {
                            return Result<WaitChainResult>.Failure(WinTaskErrorCodes.NotSupported, "当前系统未提供等待链服务", "wct");
                        }

                        return Result<WaitChainResult>.Failure(
                            WinTaskErrorCodes.SourceFailed,
                            "等待链查询失败（Win32 " + error.ToString(CultureInfo.InvariantCulture) + "）",
                            "wct");
                    }
                }

                var nodes = new List<WaitChainNode>((int)Math.Min(count, MaxNodes));
                int limit = (int)Math.Min(count, MaxNodes);
                for (int i = 0; i < limit; i++)
                {
                    WaitChainNodeInfo info = buffer[i];
                    nodes.Add(ConvertNode(i, info, isCycle != 0 && i == limit - 1));
                }

                bool complete = limit < MaxNodes;
                return Result<WaitChainResult>.Success(new WaitChainResult(key, tid, nodes, complete, TimedOut: false));
            }
        }
        finally
        {
            NativeMethods.CloseThreadWaitChainSession(session);
        }
    }

    private static WaitChainNode ConvertNode(int index, WaitChainNodeInfo info, bool markDeadlock)
    {
        WaitChainNodeKind kind = info.ObjectType switch
        {
            1 => WaitChainNodeKind.CriticalSection,
            2 => WaitChainNodeKind.Unknown,
            3 => WaitChainNodeKind.Mutex,
            4 => WaitChainNodeKind.Alpc,
            5 or 9 => WaitChainNodeKind.Com,
            6 or 8 => WaitChainNodeKind.Thread,
            7 => WaitChainNodeKind.Process,
            _ => WaitChainNodeKind.Unknown,
        };

        string status = info.ObjectStatus switch
        {
            0 => "无访问权限",
            1 => "运行中",
            2 => "阻塞",
            3 => "仅 PID",
            4 => "仅 PID（RPCSS）",
            5 => "已拥有",
            6 => "未拥有",
            7 => "已放弃",
            8 => "未知",
            9 => "错误",
            _ => "未知",
        };
        bool blocked = info.ObjectStatus == 2;
        if (kind is WaitChainNodeKind.Thread or WaitChainNodeKind.Process)
        {
            uint pid = info.Union.ThreadObject.ProcessId;
            uint tid = info.Union.ThreadObject.ThreadId;
            string name = ProcessNameFor(pid);
            if (kind == WaitChainNodeKind.Thread)
            {
                name += " · 线程 " + tid.ToString(CultureInfo.InvariantCulture);
            }

            return new WaitChainNode(index, kind, pid, tid, name, null, markDeadlock, blocked, status);
        }

        string objectName;
        if (info.ObjectType == 2)
        {
            objectName = "SendMessage";
        }
        else if (info.ObjectType is 11 or 12)
        {
            objectName = info.ObjectType == 11 ? "Socket I/O" : "SMB I/O";
        }
        else
        {
            char* namePointer = info.Union.LockObject.ObjectName;
            objectName = namePointer == null ? string.Empty : new string(namePointer);
        }

        string kindName = kind switch
        {
            WaitChainNodeKind.CriticalSection => "临界区",
            WaitChainNodeKind.Mutex => "互斥体",
            WaitChainNodeKind.Alpc => "ALPC",
            WaitChainNodeKind.Com => "COM",
            _ => "对象",
        };
        return new WaitChainNode(index, kind, 0, 0, kindName, string.IsNullOrWhiteSpace(objectName) ? null : objectName, markDeadlock, blocked, status);
    }

    private static uint FindThreadId(uint pid)
    {
        nint snapshot = NativeMethods.CreateToolhelp32Snapshot(Th32csSnapThread, 0);
        if (snapshot == 0 || snapshot == -1)
        {
            return 0;
        }

        try
        {
            var entry = new ThreadEntry32 { Size = (uint)Marshal.SizeOf<ThreadEntry32>() };
            if (NativeMethods.Thread32First(snapshot, ref entry) != 0)
            {
                do
                {
                    if (entry.OwnerProcessId == pid)
                    {
                        return entry.ThreadId;
                    }
                }
                while (NativeMethods.Thread32Next(snapshot, ref entry) != 0);
            }

            return 0;
        }
        finally
        {
            NativeMethods.CloseHandle(snapshot);
        }
    }

    private static string ProcessNameFor(uint pid)
    {
        if (pid == 0)
        {
            return "System Idle Process";
        }

        nint handle = NativeMethods.OpenProcess(WindowsNative.ProcessQueryLimitedInformation, 0, pid);
        string? path = null;
        if (handle != 0)
        {
            try
            {
                path = WindowsNative.GetImagePathFromHandle(handle);
            }
            finally
            {
                NativeMethods.CloseHandle(handle);
            }
        }

        if (!string.IsNullOrEmpty(path))
        {
            return System.IO.Path.GetFileName(path);
        }

        return "PID " + pid.ToString(CultureInfo.InvariantCulture);
    }
}
