using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>Affinity, I/O priority, memory priority and CPU set operations verified by ProcessKey.</summary>
public sealed unsafe class WindowsProcessAdvancedService : IProcessAdvancedService
{
    private const uint ProcessSetInformation = 0x0200;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const int ProcessIoPriorityClass = 33;
    private const int ProcessMemoryPriorityClass = 0;
    private const int ErrorInsufficientBuffer = 122;

    public async ValueTask<Result<ProcessAdvancedOptions>> QueryAsync(ProcessKey key, CancellationToken cancellationToken = default) =>
        await DedicatedAsync.RunResultAsync(WorkDomain.Management, () => QueryCore(key), "advanced-query", cancellationToken).ConfigureAwait(false);

    public async ValueTask<CommandOutcome> SetAffinityAsync(ProcessKey key, ulong affinityMask, CancellationToken cancellationToken = default) =>
        await DedicatedAsync.RunOutcomeAsync(WorkDomain.Management, () => SetAffinityCore(key, affinityMask), "affinity", cancellationToken).ConfigureAwait(false);

    public async ValueTask<CommandOutcome> SetIoPriorityAsync(ProcessKey key, IoPriorityLevel level, CancellationToken cancellationToken = default) =>
        await DedicatedAsync.RunOutcomeAsync(WorkDomain.Management, () => SetIoPriorityCore(key, level), "io-priority", cancellationToken).ConfigureAwait(false);

    public async ValueTask<CommandOutcome> SetMemoryPriorityAsync(ProcessKey key, int memoryPriority, CancellationToken cancellationToken = default) =>
        await DedicatedAsync.RunOutcomeAsync(WorkDomain.Management, () => SetMemoryPriorityCore(key, memoryPriority), "memory-priority", cancellationToken).ConfigureAwait(false);

    public async ValueTask<CommandOutcome> SetCpuSetsAsync(ProcessKey key, IReadOnlyList<int> cpuSets, CancellationToken cancellationToken = default) =>
        await DedicatedAsync.RunOutcomeAsync(WorkDomain.Management, () => SetCpuSetsCore(key, cpuSets), "cpu-sets", cancellationToken).ConfigureAwait(false);

    private static Result<ProcessAdvancedOptions> QueryCore(ProcessKey key)
    {
        (nint handle, CommandOutcome? error) = OpenVerified(key, ProcessSetInformation | ProcessQueryLimitedInformation);
        if (error is not null || handle == 0)
        {
            return Result<ProcessAdvancedOptions>.Failure(
                error?.ErrorCode ?? WinTaskErrorCodes.ProcessGone,
                error?.Message ?? "无法打开进程",
                "advanced-query");
        }

        try
        {
            ulong affinity = 0;
            int logical = 0;
            if (NativeMethods.GetProcessAffinityMask(handle, out nuint processMask, out nuint systemMask) != 0)
            {
                affinity = processMask;
                logical = System.Numerics.BitOperations.PopCount(systemMask);
            }

            uint ioPriority = 2;
            NativeMethods.NtQueryInformationProcess(handle, ProcessIoPriorityClass, &ioPriority, sizeof(uint), out int _);
            IoPriorityLevel level = (IoPriorityLevel)Math.Clamp(ioPriority, 0u, 4u);

            uint memoryPriority = 5;
            NativeMethods.GetProcessInformation(handle, ProcessMemoryPriorityClass, &memoryPriority, sizeof(uint));
            if (memoryPriority is < 1 or > 5)
            {
                memoryPriority = 5;
            }

            (List<int> available, bool supported) = QuerySystemCpuSets();
            var processSets = new List<int>();
            if (supported)
            {
                ReadProcessCpuSets(handle, processSets);
            }

            var options = new ProcessAdvancedOptions(
                key,
                affinity,
                Math.Max(1, logical),
                level,
                (int)memoryPriority,
                processSets,
                available,
                supported);
            return Result<ProcessAdvancedOptions>.Success(options);
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private static CommandOutcome SetAffinityCore(ProcessKey key, ulong affinityMask)
    {
        if (affinityMask == 0)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.InvalidArgument, "CPU 亲和性掩码不能为空", "affinity");
        }

        (nint handle, CommandOutcome? error) = OpenVerified(key, ProcessSetInformation | ProcessQueryLimitedInformation);
        if (error is not null)
        {
            return error;
        }

        try
        {
            if (NativeMethods.GetProcessAffinityMask(handle, out _, out nuint systemMask) == 0)
            {
                return TranslateError(Marshal.GetLastWin32Error(), "affinity");
            }

            if ((affinityMask & systemMask) != affinityMask || (affinityMask & systemMask) == 0)
            {
                return CommandOutcome.Fail(WinTaskErrorCodes.InvalidArgument, "CPU 亲和性包含当前系统不可用的处理器", "affinity");
            }

            if (NativeMethods.SetProcessAffinityMask(handle, (nuint)affinityMask) == 0)
            {
                return TranslateError(Marshal.GetLastWin32Error(), "affinity");
            }

            return CommandOutcome.Ok("已更新 CPU 亲和性");
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private static CommandOutcome SetIoPriorityCore(ProcessKey key, IoPriorityLevel level)
    {
        if (!Enum.IsDefined(level))
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.InvalidArgument, "I/O 优先级参数无效", "io-priority");
        }

        (nint handle, CommandOutcome? error) = OpenVerified(key, ProcessSetInformation | ProcessQueryLimitedInformation);
        if (error is not null)
        {
            return error;
        }

        try
        {
            uint value = (uint)level;
            int status = NativeMethods.NtSetInformationProcess(handle, ProcessIoPriorityClass, &value, sizeof(uint));
            return status == 0 ? CommandOutcome.Ok("已更新 I/O 优先级") : TranslateNt(status, "io-priority");
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private static CommandOutcome SetMemoryPriorityCore(ProcessKey key, int memoryPriority)
    {
        if (memoryPriority is < 1 or > 5)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.InvalidArgument, "内存优先级必须在 1–5 之间", "memory-priority");
        }

        (nint handle, CommandOutcome? error) = OpenVerified(key, ProcessSetInformation | ProcessQueryLimitedInformation);
        if (error is not null)
        {
            return error;
        }

        try
        {
            uint value = (uint)memoryPriority;
            if (NativeMethods.SetProcessInformation(handle, ProcessMemoryPriorityClass, &value, sizeof(uint)) == 0)
            {
                return TranslateError(Marshal.GetLastWin32Error(), "memory-priority");
            }

            return CommandOutcome.Ok("已更新内存优先级");
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private static CommandOutcome SetCpuSetsCore(ProcessKey key, IReadOnlyList<int> cpuSets)
    {
        (nint handle, CommandOutcome? error) = OpenVerified(key, ProcessSetInformation | ProcessQueryLimitedInformation);
        if (error is not null)
        {
            return error;
        }

        try
        {
            uint[] ids = new uint[cpuSets.Count];
            for (int i = 0; i < cpuSets.Count; i++)
            {
                if (cpuSets[i] < 0)
                {
                    return CommandOutcome.Fail(WinTaskErrorCodes.InvalidArgument, "CPU 集 ID 无效", "cpu-sets");
                }

                ids[i] = (uint)cpuSets[i];
            }

            fixed (uint* ptr = ids)
            {
                if (NativeMethods.SetProcessDefaultCpuSets(handle, ptr, (uint)ids.Length) == 0)
                {
                    int code = Marshal.GetLastWin32Error();
                    return code == 87 || code == 50
                        ? CommandOutcome.Fail(WinTaskErrorCodes.NotSupported, "当前系统不支持 CPU 集", "cpu-sets", code)
                        : TranslateError(code, "cpu-sets");
                }
            }

            return CommandOutcome.Ok("已更新 CPU 集");
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private static (nint Handle, CommandOutcome? Error) OpenVerified(ProcessKey key, uint access)
    {
        if (key.IsEmpty || key.CreationTime100ns == 0)
        {
            return (0, CommandOutcome.Fail(WinTaskErrorCodes.InvalidArgument, "缺少有效的目标进程身份", "advanced"));
        }

        string? protectedReason = WindowsProcessIdentity.ProtectedReason(key, null);
        if (protectedReason is not null)
        {
            return (0, CommandOutcome.Fail(WinTaskErrorCodes.ProtectedProcess, protectedReason, "advanced"));
        }

        nint handle = NativeMethods.OpenProcess(access, 0, key.Pid);
        if (handle == 0)
        {
            int error = Marshal.GetLastWin32Error();
            if (error == 5)
            {
                string code = WindowsNative.IsProcessElevated() ? WinTaskErrorCodes.AccessDenied : WinTaskErrorCodes.NeedsElevation;
                return (0, CommandOutcome.Fail(code, "需要管理员权限", "advanced", error));
            }

            return (0, CommandOutcome.Fail(WinTaskErrorCodes.ProcessGone, "进程已退出或无法访问", "advanced", error));
        }

        if (WindowsProcessIdentity.IsSelfOrProtected(key, null, handle))
        {
            NativeMethods.CloseHandle(handle);
            return (0, CommandOutcome.Fail(WinTaskErrorCodes.ProtectedProcess, "不能对自身或受保护进程执行高级操作", "advanced"));
        }

        if (WindowsProcessIdentity.VerifyCreationTime(handle, key) == 0)
        {
            NativeMethods.CloseHandle(handle);
            return (0, CommandOutcome.Fail(WinTaskErrorCodes.IdentityMismatch, "进程身份已变化", "advanced"));
        }

        return (handle, null);
    }

    private static (List<int> Available, bool Supported) QuerySystemCpuSets()
    {
        var available = new List<int>();
        if (NativeMethods.GetSystemCpuSetInformation(0, 0, out uint needed, 0, 0) == 0 && needed == 0)
        {
            return (available, false);
        }

        if (needed == 0)
        {
            needed = 8192;
        }

        for (int attempt = 0; attempt < 3; attempt++)
        {
            byte[] buffer = new byte[needed];
            fixed (byte* ptr = buffer)
            {
                if (NativeMethods.GetSystemCpuSetInformation((nint)ptr, (uint)buffer.Length, out needed, 0, 0) == 0)
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error == ErrorInsufficientBuffer && needed > buffer.Length)
                    {
                        continue;
                    }

                    return (available, false);
                }
            }

            int offset = 0;
            while (offset + 8 <= buffer.Length)
            {
                uint size = BitConverter.ToUInt32(buffer, offset);
                uint type = BitConverter.ToUInt32(buffer, offset + 4);
                if (size < 8 || offset + size > buffer.Length)
                {
                    break;
                }

                if (type == 0 && size >= 16)
                {
                    uint id = BitConverter.ToUInt32(buffer, offset + 8);
                    available.Add(unchecked((int)id));
                }

                offset += (int)size;
            }

            available.Sort();
            return (available, available.Count > 0);
        }

        return (available, false);
    }

    private static void ReadProcessCpuSets(nint handle, List<int> output)
    {
        if (NativeMethods.GetProcessDefaultCpuSets(handle, null, 0, out uint required) == 0 && required == 0)
        {
            return;
        }

        if (required == 0 || required > 4096)
        {
            return;
        }

        uint[] ids = new uint[required];
        fixed (uint* ptr = ids)
        {
            if (NativeMethods.GetProcessDefaultCpuSets(handle, ptr, required, out uint count) == 0)
            {
                return;
            }

            for (int i = 0; i < count && i < ids.Length; i++)
            {
                output.Add(unchecked((int)ids[i]));
            }
        }
    }

    private static CommandOutcome TranslateError(int error, string stage) => error switch
    {
        5 => CommandOutcome.Fail(WinTaskErrorCodes.NeedsElevation, "需要管理员权限", stage, error),
        87 => CommandOutcome.Fail(WinTaskErrorCodes.InvalidArgument, "参数无效", stage, error),
        50 => CommandOutcome.Fail(WinTaskErrorCodes.NotSupported, "当前系统不支持该操作", stage, error),
        1168 => CommandOutcome.Fail(WinTaskErrorCodes.ProcessGone, "进程已退出", stage, error),
        _ => CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, "操作失败（" + error.ToString(CultureInfo.InvariantCulture) + "）", stage, error),
    };

    private static CommandOutcome TranslateNt(int status, string stage) => status switch
    {
        unchecked((int)0xC0000022) => CommandOutcome.Fail(WinTaskErrorCodes.NeedsElevation, "需要管理员权限", stage, status),
        unchecked((int)0xC0000023) => CommandOutcome.Fail(WinTaskErrorCodes.NotSupported, "当前系统不支持该操作", stage, status),
        _ => CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, "操作失败（0x" + status.ToString("X8", CultureInfo.InvariantCulture) + "）", stage, status),
    };
}
