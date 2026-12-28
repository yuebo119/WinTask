using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>SCM service enumeration and mutations (start/stop/restart/pause/resume/start type/delete).</summary>
public sealed unsafe class WindowsServiceStore : IServiceStore
{
    private const int ErrorAccessDenied = 5;
    private const int ErrorInsufficientBuffer = 122;
    private const int ErrorMoreData = 234;
    private const int ErrorServiceMarkedForDelete = 1072;
    private const int ErrorServiceDoesNotExist = 1060;
    private const int ErrorServiceNotActive = 1062;
    private const int ErrorServiceAlreadyRunning = 1056;
    private const int ErrorServiceCannotAcceptCtrl = 1052;
    private const int ErrorDependentServicesRunning = 1051;

    public async ValueTask<Result<IReadOnlyList<ServiceInfo>>> QueryAllAsync(CancellationToken cancellationToken = default)
    {
        return await DedicatedAsync.RunResultAsync(WorkDomain.Management, () => QueryAllCore(cancellationToken), "scm", cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<CommandOutcome> StartAsync(string name, CancellationToken cancellationToken = default) =>
        await DedicatedAsync.RunOutcomeAsync(WorkDomain.SystemControl, () => ControlCore(name, ServiceAction.Start), "service-control", cancellationToken).ConfigureAwait(false);

    public async ValueTask<CommandOutcome> StopAsync(string name, CancellationToken cancellationToken = default) =>
        await DedicatedAsync.RunOutcomeAsync(WorkDomain.SystemControl, () => ControlCore(name, ServiceAction.Stop), "service-control", cancellationToken).ConfigureAwait(false);

    public async ValueTask<CommandOutcome> RestartAsync(string name, CancellationToken cancellationToken = default) =>
        await DedicatedAsync.RunOutcomeAsync(WorkDomain.SystemControl, () => ControlCore(name, ServiceAction.Restart), "service-control", cancellationToken).ConfigureAwait(false);

    public async ValueTask<CommandOutcome> PauseAsync(string name, CancellationToken cancellationToken = default) =>
        await DedicatedAsync.RunOutcomeAsync(WorkDomain.SystemControl, () => ControlCore(name, ServiceAction.Pause), "service-control", cancellationToken).ConfigureAwait(false);

    public async ValueTask<CommandOutcome> ResumeAsync(string name, CancellationToken cancellationToken = default) =>
        await DedicatedAsync.RunOutcomeAsync(WorkDomain.SystemControl, () => ControlCore(name, ServiceAction.Resume), "service-control", cancellationToken).ConfigureAwait(false);

    public async ValueTask<CommandOutcome> SetStartTypeAsync(string name, ServiceStartTypeOption option, CancellationToken cancellationToken = default) =>
        await DedicatedAsync.RunOutcomeAsync(WorkDomain.SystemControl, () => SetStartTypeCore(name, option), "service-control", cancellationToken).ConfigureAwait(false);

    public async ValueTask<CommandOutcome> DeleteAsync(string name, CancellationToken cancellationToken = default) =>
        await DedicatedAsync.RunOutcomeAsync(WorkDomain.SystemControl, () => DeleteCore(name), "service-control", cancellationToken).ConfigureAwait(false);

    private static Result<IReadOnlyList<ServiceInfo>> QueryAllCore(CancellationToken cancellationToken)
    {
        nint scm = NativeMethods.OpenSCManagerW(null, null, NativeMethods.ScManagerConnect | NativeMethods.ScManagerEnumerateService);
        if (scm == 0)
        {
            int error = Marshal.GetLastWin32Error();
            return Result<IReadOnlyList<ServiceInfo>>.Failure(
                error == ErrorAccessDenied ? WinTaskErrorCodes.AccessDenied : WinTaskErrorCodes.SourceFailed,
                "无法打开服务控制管理器",
                "scm");
        }

        try
        {
            int size = 64 * 1024;
            byte[] buffer = new byte[size];
            for (int attempt = 0; attempt < 6; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                uint resumeHandle = 0;
                int ok;
                uint bytesNeeded;
                uint servicesReturned;
                fixed (byte* ptr = buffer)
                {
                    ok = NativeMethods.EnumServicesStatusExW(
                        scm,
                        NativeMethods.ScEnumProcessInfo,
                        NativeMethods.ServiceWin32,
                        NativeMethods.ServiceStateAll,
                        ptr,
                        (uint)buffer.Length,
                        out bytesNeeded,
                        out servicesReturned,
                        ref resumeHandle,
                        null);
                }

                if (ok != 0)
                {
                    var services = new List<ServiceInfo>((int)servicesReturned);
                    int stride = sizeof(EnumServiceStatusProcess);
                    fixed (byte* ptr = buffer)
                    {
                        for (int i = 0; i < servicesReturned; i++)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            var entry = (EnumServiceStatusProcess*)(ptr + i * stride);
                            string name = ReadString(entry->ServiceName) ?? string.Empty;
                            string displayName = ReadString(entry->DisplayName) ?? name;
                            if (name.Length == 0)
                            {
                                continue;
                            }

                            services.Add(ReadServiceInfo(scm, name, displayName, entry->Status, cancellationToken));
                        }
                    }

                    return Result<IReadOnlyList<ServiceInfo>>.Success(services);
                }

                int error = Marshal.GetLastWin32Error();
                if (error != ErrorMoreData || bytesNeeded <= buffer.Length)
                {
                    return Result<IReadOnlyList<ServiceInfo>>.Failure(
                        WinTaskErrorCodes.SourceFailed,
                        "枚举服务失败（" + error.ToString(System.Globalization.CultureInfo.InvariantCulture) + "）",
                        "scm-enumerate");
                }

                size = checked((int)Math.Min(bytesNeeded + 16 * 1024, 16 * 1024 * 1024));
                buffer = new byte[size];
            }

            return Result<IReadOnlyList<ServiceInfo>>.Failure(WinTaskErrorCodes.SourceFailed, "服务列表超出缓冲上限", "scm-enumerate");
        }
        finally
        {
            NativeMethods.CloseServiceHandle(scm);
        }
    }

    private static ServiceInfo ReadServiceInfo(
        nint scm,
        string name,
        string displayName,
        ServiceStatusProcess status,
        CancellationToken cancellationToken)
    {
        ServiceState state = MapState(status.Status.CurrentState);
        // SERVICE_ACCEPT_PAUSE_CONTINUE is 0x2 (0x10 is SERVICE_ACCEPT_NETBINDCHANGE); never infer
        // the capability from the current state.
        bool canPause = (status.Status.ControlsAccepted & 0x00000002) != 0;
        uint? pid = status.ProcessId != 0 && state == ServiceState.Running ? status.ProcessId : null;
        string? description = null;
        string? account = null;
        string? imagePath = null;
        string? group = null;
        ServiceStartType startType = ServiceStartType.Unknown;
        bool delayed = false;
        var dependencies = new List<string>();
        var dependents = new List<string>();
        nint service = NativeMethods.OpenServiceW(scm, name, NativeMethods.ServiceQueryConfig | NativeMethods.ServiceQueryStatus);
        if (service != 0)
        {
            try
            {
                byte[] configBuffer = new byte[8192];
                fixed (byte* ptr = configBuffer)
                {
                    if (NativeMethods.QueryServiceConfigW(service, ptr, (uint)configBuffer.Length, out uint needed) != 0)
                    {
                        var config = (QueryServiceConfigNative*)ptr;
                        startType = MapStartType(config->StartType);
                        imagePath = ReadString(config->BinaryPathName);
                        group = ReadString(config->LoadOrderGroup);
                        account = ReadString(config->ServiceStartName);
                        dependencies.AddRange(ReadMultiString(config->Dependencies, (int)Math.Min(configBuffer.Length, needed))); // returns list below
                    }
                }

                byte[] small = new byte[1024];
                fixed (byte* ptr = small)
                {
                    if (NativeMethods.QueryServiceConfig2W(service, NativeMethods.ServiceConfigDescription, ptr, (uint)small.Length, out uint needed) != 0)
                    {
                        var desc = (ServiceDescriptionNative*)ptr;
                        description = ReadString(desc->Description);
                    }
                    else if (Marshal.GetLastWin32Error() == ErrorInsufficientBuffer && needed > 0)
                    {
                        byte[] bigger = new byte[Math.Max((int)needed + 16, 1024)];
                        fixed (byte* p2 = bigger)
                        {
                            if (NativeMethods.QueryServiceConfig2W(service, NativeMethods.ServiceConfigDescription, p2, (uint)bigger.Length, out _) != 0)
                            {
                                description = ReadString(((ServiceDescriptionNative*)p2)->Description);
                            }
                        }
                    }

                    var delayedInfo = new ServiceDelayedAutoStartNative();
                    if (NativeMethods.QueryServiceConfig2W(service, NativeMethods.ServiceConfigDelayedAutoStart, (byte*)&delayedInfo, (uint)sizeof(ServiceDelayedAutoStartNative), out _) != 0)
                    {
                        delayed = delayedInfo.DelayedAutostart;
                    }
                }

                byte[] depBuffer = new byte[8192];
                fixed (byte* ptr = depBuffer)
                {
                    if (NativeMethods.EnumDependentServicesW(service, NativeMethods.ServiceStateAll, ptr, (uint)depBuffer.Length, out uint needed, out uint returned) != 0)
                    {
                        int stride = sizeof(EnumDependentServiceNative);
                        for (int i = 0; i < returned; i++)
                        {
                            var dep = (EnumDependentServiceNative*)(ptr + i * stride);
                            string? depName = ReadString(dep->ServiceName);
                            if (!string.IsNullOrEmpty(depName))
                            {
                                dependents.Add(depName!);
                            }
                        }
                    }
                    else if (Marshal.GetLastWin32Error() == ErrorMoreData && needed > depBuffer.Length)
                    {
                        byte[] bigger = new byte[(int)needed + 16];
                        fixed (byte* p2 = bigger)
                        {
                            if (NativeMethods.EnumDependentServicesW(service, NativeMethods.ServiceStateAll, p2, (uint)bigger.Length, out _, out uint returned2) != 0)
                            {
                                int stride = sizeof(EnumDependentServiceNative);
                                for (int i = 0; i < returned2; i++)
                                {
                                    var dep = (EnumDependentServiceNative*)(p2 + i * stride);
                                    string? depName = ReadString(dep->ServiceName);
                                    if (!string.IsNullOrEmpty(depName))
                                    {
                                        dependents.Add(depName!);
                                    }
                                }
                            }
                        }
                    }
                }
            }
            finally
            {
                NativeMethods.CloseServiceHandle(service);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new ServiceInfo(
            name,
            displayName,
            description,
            state,
            startType,
            delayed,
            pid,
            account,
            imagePath,
            group,
            dependencies,
            dependents,
            canPause,
            ManagementProtection.IsProtectedService(name));
    }

    private static CommandOutcome ControlCore(string name, ServiceAction action)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.InvalidArgument, "缺少服务名称", "service");
        }

        if (ManagementProtection.IsProtectedService(name))
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.ProtectedProcess, "受保护的系统服务不能执行启动/停止/暂停操作", "service");
        }

        if (string.Equals(name, "WinTask", StringComparison.OrdinalIgnoreCase))
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.ProtectedProcess, "不能控制 WinTask 自身服务", "service");
        }

        uint access = NativeMethods.ServiceStart | NativeMethods.ServiceStop | NativeMethods.ServicePauseContinue | NativeMethods.ServiceQueryStatus;
        nint scm = NativeMethods.OpenSCManagerW(null, null, NativeMethods.ScManagerConnect);
        if (scm == 0)
        {
            return TranslateError(Marshal.GetLastWin32Error(), action.ToString().ToLowerInvariant());
        }

        try
        {
            nint service = NativeMethods.OpenServiceW(scm, name, access);
            if (service == 0)
            {
                return TranslateError(Marshal.GetLastWin32Error(), action.ToString().ToLowerInvariant());
            }

            try
            {
                return action switch
                {
                    ServiceAction.Start => StartCore(service),
                    ServiceAction.Stop => ControlCore(service, NativeMethods.ServiceControlStop, ServiceState.Stopped, "已停止服务"),
                    ServiceAction.Pause => ControlCore(service, NativeMethods.ServiceControlPause, ServiceState.Paused, "已暂停服务"),
                    ServiceAction.Resume => ControlCore(service, NativeMethods.ServiceControlContinue, ServiceState.Running, "已恢复服务"),
                    ServiceAction.Restart => RestartCore(service),
                    _ => CommandOutcome.Fail(WinTaskErrorCodes.NotSupported, "不支持的服务操作", "service"),
                };
            }
            finally
            {
                NativeMethods.CloseServiceHandle(service);
            }
        }
        finally
        {
            NativeMethods.CloseServiceHandle(scm);
        }
    }

    private static CommandOutcome StartCore(nint service)
    {
        if (NativeMethods.StartServiceW(service, 0, 0) != 0)
        {
            return CommandOutcome.Ok("已发送启动请求");
        }

        int error = Marshal.GetLastWin32Error();
        return error == ErrorServiceAlreadyRunning
            ? CommandOutcome.Ok("服务已在运行")
            : TranslateError(error, "start");
    }

    private static CommandOutcome ControlCore(nint service, uint control, ServiceState targetState, string success)
    {
        if (NativeMethods.ControlService(service, control, out ServiceStatus status) == 0)
        {
            int error = Marshal.GetLastWin32Error();
            return error == ErrorServiceNotActive
                ? CommandOutcome.Fail(WinTaskErrorCodes.InvalidState, "服务当前状态不允许该操作", "service")
                : TranslateError(error, "control");
        }

        if (!WaitForState(service, targetState, 8000))
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.Timeout, "服务未在超时内完成状态切换", "service");
        }

        return CommandOutcome.Ok(success);
    }

    private static CommandOutcome RestartCore(nint service)
    {
        CommandOutcome stop = ControlCore(service, NativeMethods.ServiceControlStop, ServiceState.Stopped, "已停止服务");
        if (!stop.Success && stop.ErrorCode != WinTaskErrorCodes.InvalidState)
        {
            return stop;
        }

        if (!WaitForState(service, ServiceState.Stopped, 8000))
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.Timeout, "等待服务停止超时", "restart");
        }

        return StartCore(service);
    }

    private static bool WaitForState(nint service, ServiceState target, int timeoutMs)
    {
        long deadline = Environment.TickCount64 + timeoutMs;
        while (true)
        {
            ServiceStatusProcess status = default;
            if (NativeMethods.QueryServiceStatusEx(service, NativeMethods.ScStatusProcessInfo, (byte*)&status, (uint)sizeof(ServiceStatusProcess), out _) != 0)
            {
                ServiceState state = MapState(status.Status.CurrentState);
                if (state == target)
                {
                    return true;
                }
            }

            if (Environment.TickCount64 >= deadline)
            {
                return false;
            }

            Thread.Sleep(50);
        }
    }

    private static CommandOutcome SetStartTypeCore(string name, ServiceStartTypeOption option)
    {
        if (ManagementProtection.IsProtectedService(name))
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.ProtectedProcess, "受保护的系统服务不能修改启动类型", "start-type");
        }

        if (string.Equals(name, "WinTask", StringComparison.OrdinalIgnoreCase))
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.ProtectedProcess, "不能修改 WinTask 自身服务的启动类型", "start-type");
        }

        nint scm = NativeMethods.OpenSCManagerW(null, null, NativeMethods.ScManagerConnect);
        if (scm == 0)
        {
            return TranslateError(Marshal.GetLastWin32Error(), "start-type");
        }

        try
        {
            nint service = NativeMethods.OpenServiceW(scm, name, NativeMethods.ServiceChangeConfig | NativeMethods.ServiceQueryConfig);
            if (service == 0)
            {
                return TranslateError(Marshal.GetLastWin32Error(), "start-type");
            }

            try
            {
                uint previousStartType = NativeMethods.ServiceDemandStart;
                byte[] configBuffer = new byte[8192];
                fixed (byte* configPtr = configBuffer)
                {
                    if (NativeMethods.QueryServiceConfigW(service, configPtr, (uint)configBuffer.Length, out _) != 0)
                    {
                        previousStartType = ((QueryServiceConfigNative*)configPtr)->StartType;
                    }
                }

                uint startType = option switch
                {
                    ServiceStartTypeOption.Automatic or ServiceStartTypeOption.AutomaticDelayed => NativeMethods.ServiceAutoStart,
                    ServiceStartTypeOption.Manual => NativeMethods.ServiceDemandStart,
                    ServiceStartTypeOption.Disabled => NativeMethods.ServiceDisabled,
                    _ => NativeMethods.ServiceDemandStart,
                };
                if (NativeMethods.ChangeServiceConfigW(
                    service,
                    NativeMethods.ServiceNoChange,
                    startType,
                    NativeMethods.ServiceNoChange,
                    null,
                    null,
                    0,
                    null,
                    null,
                    null,
                    null) == 0)
                {
                    return TranslateError(Marshal.GetLastWin32Error(), "start-type");
                }

                var delayed = new ServiceDelayedAutoStartNative { DelayedAutostart = option == ServiceStartTypeOption.AutomaticDelayed };
                if (NativeMethods.ChangeServiceConfig2W(service, NativeMethods.ServiceConfigDelayedAutoStart, (byte*)&delayed) == 0)
                {
                    int error = Marshal.GetLastWin32Error();
                    // Roll back the start type when writing the delayed-auto-start flag fails so the
                    // service is never left half-changed.
                    _ = NativeMethods.ChangeServiceConfigW(
                        service,
                        NativeMethods.ServiceNoChange,
                        previousStartType,
                        NativeMethods.ServiceNoChange,
                        null,
                        null,
                        0,
                        null,
                        null,
                        null,
                        null);
                    return TranslateError(error, "start-type");
                }

                return CommandOutcome.Ok("已更新启动类型");
            }
            finally
            {
                NativeMethods.CloseServiceHandle(service);
            }
        }
        finally
        {
            NativeMethods.CloseServiceHandle(scm);
        }
    }

    private static CommandOutcome DeleteCore(string name)
    {
        if (ManagementProtection.IsProtectedService(name))
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.ProtectedProcess, "受保护的系统服务不能删除", "delete");
        }

        if (string.Equals(name, "WinTask", StringComparison.OrdinalIgnoreCase))
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.ProtectedProcess, "不能删除 WinTask 自身", "delete");
        }

        nint scm = NativeMethods.OpenSCManagerW(null, null, NativeMethods.ScManagerConnect);
        if (scm == 0)
        {
            return TranslateError(Marshal.GetLastWin32Error(), "delete");
        }

        try
        {
            nint service = NativeMethods.OpenServiceW(scm, name, NativeMethods.ServiceDelete);
            if (service == 0)
            {
                return TranslateError(Marshal.GetLastWin32Error(), "delete");
            }

            try
            {
                if (NativeMethods.DeleteService(service) == 0)
                {
                    int error = Marshal.GetLastWin32Error();
                    return error switch
                    {
                        ErrorServiceMarkedForDelete => CommandOutcome.Ok("服务已被标记为删除"),
                        ErrorServiceDoesNotExist => CommandOutcome.Fail(WinTaskErrorCodes.InvalidState, "服务不存在", "delete", error),
                        _ => TranslateError(error, "delete"),
                    };
                }

                return CommandOutcome.Ok("服务已标记为删除（运行中的服务将在停止后移除）");
            }
            finally
            {
                NativeMethods.CloseServiceHandle(service);
            }
        }
        finally
        {
            NativeMethods.CloseServiceHandle(scm);
        }
    }

    private static CommandOutcome TranslateError(int error, string stage) => error switch
    {
        ErrorAccessDenied => CommandOutcome.Fail(WinTaskErrorCodes.NeedsElevation, "需要管理员权限才能操作该服务", stage, error),
        ErrorServiceDoesNotExist => CommandOutcome.Fail(WinTaskErrorCodes.ProcessGone, "服务不存在", stage, error),
        ErrorServiceNotActive => CommandOutcome.Fail(WinTaskErrorCodes.InvalidState, "服务当前状态不允许该操作", stage, error),
        ErrorServiceCannotAcceptCtrl => CommandOutcome.Fail(WinTaskErrorCodes.InvalidState, "服务当前不接受该控制请求", stage, error),
        ErrorDependentServicesRunning => CommandOutcome.Fail(WinTaskErrorCodes.InvalidState, "有其他服务依赖此服务，无法停止", stage, error),
        ErrorServiceMarkedForDelete => CommandOutcome.Fail(WinTaskErrorCodes.InvalidState, "服务已被标记为删除", stage, error),
        _ => CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, "服务操作失败（" + error.ToString(System.Globalization.CultureInfo.InvariantCulture) + "）", stage, error),
    };

    private static ServiceState MapState(uint state) => state switch
    {
        1 => ServiceState.Stopped,
        2 => ServiceState.StartPending,
        3 => ServiceState.StopPending,
        4 => ServiceState.Running,
        5 => ServiceState.ContinuePending,
        6 => ServiceState.PausePending,
        7 => ServiceState.Paused,
        _ => ServiceState.Unknown,
    };

    private static ServiceStartType MapStartType(uint startType) => startType switch
    {
        0 => ServiceStartType.Boot,
        1 => ServiceStartType.System,
        2 => ServiceStartType.Automatic,
        3 => ServiceStartType.Manual,
        4 => ServiceStartType.Disabled,
        _ => ServiceStartType.Unknown,
    };

    private static string? ReadString(nint pointer)
    {
        if (pointer == 0)
        {
            return null;
        }

        return new string((char*)pointer);
    }

    private static List<string> ReadMultiString(nint pointer, int maxBytes)
    {
        var result = new List<string>();
        if (pointer == 0)
        {
            return result;
        }

        char* current = (char*)pointer;
        int remaining = Math.Max(2, maxBytes);
        while (remaining >= 2 && *current != '\0')
        {
            string value = new string(current);
            if (value.Length > 0)
            {
                result.Add(value.StartsWith('+') ? value[1..] : value);
            }

            current += value.Length + 1;
            remaining -= (value.Length + 1) * 2;
        }

        return result;
    }

    private enum ServiceAction
    {
        Start,
        Stop,
        Restart,
        Pause,
        Resume,
    }
}
