using System;
using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed class ElevatedRequestDto
{
    public int ProtocolVersion { get; set; }

    public string? CommandId { get; set; }

    public string? RequestId { get; set; }

    public string? Nonce { get; set; }

    public ElevatedPayloadDto? Payload { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed class ElevatedPayloadDto
{
    public ElevatedProcessKeyDto? ProcessKey { get; set; }

    public string? TargetName { get; set; }

    public bool? TargetIsProtected { get; set; }

    public int? Priority { get; set; }

    public bool? EnableEfficiencyMode { get; set; }

    public int? TargetCount { get; set; }

    public bool? IsFrozen { get; set; }

    public string? ConfirmationNonce { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed class ElevatedProcessKeyDto
{
    public uint Pid { get; set; }

    public long Birth { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed class ElevatedResponseDto
{
    public string? RequestId { get; set; }

    public bool Ok { get; set; }

    public string? ErrorCode { get; set; }

    public string? Stage { get; set; }

    public int NativeCode { get; set; }

    public string? Message { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ElevatedRequestDto))]
[JsonSerializable(typeof(ElevatedResponseDto))]
internal sealed partial class ElevatedJsonContext : JsonSerializerContext
{
}

/// <summary>Protocol validation and command whitelist for the one-shot UAC helper (docs/wintask-security-ipc-design.md §2).</summary>
internal static class ElevatedProtocol
{
    public const int ProtocolVersion = 1;
    public const int MaxMessageBytes = 64 * 1024;
    public const string PipeNamePrefix = "WinTask.Helper.";

    public static string? CommandIdFor(ProcessCommandKind kind) => kind switch
    {
        ProcessCommandKind.EndProcess => "end-process",
        ProcessCommandKind.EndProcessTree => "end-process-tree",
        ProcessCommandKind.SetPriority => "set-priority",
        ProcessCommandKind.SetEfficiencyMode => "set-efficiency-mode",
        ProcessCommandKind.Suspend => "suspend",
        ProcessCommandKind.Resume => "resume",
        ProcessCommandKind.RestartExplorer => "restart-explorer",
        _ => null,
    };

    public static ElevatedRequestDto CreateRequest(ElevatedCommandRequest request, string pipeNonce)
    {
        string? commandId = CommandIdFor(request.Command.Kind)
            ?? throw new InvalidOperationException("Command is not in the elevated helper whitelist.");
        var dto = new ElevatedRequestDto
        {
            ProtocolVersion = ProtocolVersion,
            CommandId = commandId,
            RequestId = request.RequestId,
            Nonce = pipeNonce,
            Payload = new ElevatedPayloadDto
            {
                ProcessKey = request.Command.Target is { } key ? new ElevatedProcessKeyDto { Pid = key.Pid, Birth = key.CreationTime100ns } : null,
                TargetName = SanitizeName(request.Command.TargetName),
                Priority = request.Command.Priority is { } priority ? (int)priority : null,
                EnableEfficiencyMode = request.Command.Kind == ProcessCommandKind.SetEfficiencyMode ? request.Command.EnableEfficiencyMode : null,
                IsFrozen = request.Command.IsFrozen,
                ConfirmationNonce = request.Command.ConfirmationNonce,
            },
        };
        return dto;
    }

    public static Result<ProcessCommand> ValidateRequest(ElevatedRequestDto dto, string expectedRequestId, string expectedNonce)
    {
        if (dto.ProtocolVersion != ProtocolVersion)
        {
            return Result<ProcessCommand>.Failure(WinTaskErrorCodes.HelperRejected, "协议版本不匹配", "helper-validate");
        }

        if (!string.Equals(dto.RequestId, expectedRequestId, StringComparison.Ordinal)
            || !string.Equals(dto.Nonce, expectedNonce, StringComparison.Ordinal))
        {
            return Result<ProcessCommand>.Failure(WinTaskErrorCodes.HelperRejected, "请求标识或一次性 nonce 不匹配", "helper-validate");
        }

        if (dto.Payload is not { } payload)
        {
            return Result<ProcessCommand>.Failure(WinTaskErrorCodes.HelperRejected, "缺少命令参数", "helper-validate");
        }

        if (payload.TargetName is { Length: > 260 } || payload.ConfirmationNonce is { Length: > 128 })
        {
            return Result<ProcessCommand>.Failure(WinTaskErrorCodes.HelperRejected, "参数字段超出上限", "helper-validate");
        }

        ProcessCommandKind kind;
        switch (dto.CommandId)
        {
            case "end-process":
                kind = ProcessCommandKind.EndProcess;
                break;
            case "end-process-tree":
                kind = ProcessCommandKind.EndProcessTree;
                break;
            case "set-priority":
                kind = ProcessCommandKind.SetPriority;
                break;
            case "set-efficiency-mode":
                kind = ProcessCommandKind.SetEfficiencyMode;
                break;
            case "suspend":
                kind = ProcessCommandKind.Suspend;
                break;
            case "resume":
                kind = ProcessCommandKind.Resume;
                break;
            case "restart-explorer":
                kind = ProcessCommandKind.RestartExplorer;
                break;
            default:
                return Result<ProcessCommand>.Failure(WinTaskErrorCodes.HelperRejected, "命令不在白名单内", "helper-validate");
        }

        ProcessKey? target = null;
        if (kind != ProcessCommandKind.RestartExplorer)
        {
            if (payload.ProcessKey is not { } key || key.Pid == 0 || key.Birth <= 0)
            {
                return Result<ProcessCommand>.Failure(WinTaskErrorCodes.InvalidArgument, "缺少有效的 ProcessKey", "helper-validate");
            }

            target = new ProcessKey(key.Pid, key.Birth);
        }

        ProcessPriorityLevel? priority = null;
        if (kind == ProcessCommandKind.SetPriority)
        {
            if (payload.Priority is not { } rawPriority || rawPriority is < 0 or > 5)
            {
                return Result<ProcessCommand>.Failure(WinTaskErrorCodes.InvalidArgument, "优先级参数无效", "helper-validate");
            }

            priority = (ProcessPriorityLevel)rawPriority;
        }

        bool requiresConfirmation = kind is ProcessCommandKind.EndProcessTree or ProcessCommandKind.RestartExplorer
            || (kind == ProcessCommandKind.SetPriority && priority == ProcessPriorityLevel.Realtime)
            || (kind == ProcessCommandKind.EndProcess && payload.TargetCount is > 1);
        if (requiresConfirmation && string.IsNullOrWhiteSpace(payload.ConfirmationNonce))
        {
            return Result<ProcessCommand>.Failure(WinTaskErrorCodes.ConfirmationRequired, "破坏性命令缺少确认 nonce", "helper-validate");
        }

        var command = new ProcessCommand
        {
            Kind = kind,
            Target = target,
            TargetName = payload.TargetName,
            TargetIsProtected = payload.TargetIsProtected ?? false,
            Priority = priority,
            EnableEfficiencyMode = payload.EnableEfficiencyMode ?? false,
            IsFrozen = payload.IsFrozen ?? false,
            ConfirmationNonce = payload.ConfirmationNonce,
            RequestId = dto.RequestId,
        };
        return Result<ProcessCommand>.Success(command);
    }

    internal static async Task WriteFrameAsync(Stream stream, byte[] payload, CancellationToken cancellationToken)
    {
        if (payload.Length <= 0 || payload.Length > MaxMessageBytes)
        {
            throw new InvalidOperationException("Message exceeds the 64 KiB protocol limit.");
        }

        byte[] header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<byte[]?> ReadFrameAsync(Stream stream, CancellationToken cancellationToken)
    {
        byte[] header = new byte[4];
        if (!await ReadExactAsync(stream, header, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length <= 0 || length > MaxMessageBytes)
        {
            return null;
        }

        byte[] payload = new byte[length];
        return await ReadExactAsync(stream, payload, cancellationToken).ConfigureAwait(false) ? payload : null;
    }

    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(offset), cancellationToken).ConfigureAwait(false);
            if (read <= 0)
            {
                return false;
            }

            offset += read;
        }

        return true;
    }

    private static string? SanitizeName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : name.Length > 260 ? name[..260] : name;
}

/// <summary>Mutual identity checks between the standard-integrity WinTask process and the elevated helper.</summary>
internal static class ElevatedEndpointValidator
{
    public static Result<bool> ValidateClientProcess(nint pipeHandle, string expectedExePath, string expectedUserSid, uint expectedSessionId)
    {
        if (NativeMethods.GetNamedPipeClientProcessId(pipeHandle, out uint clientPid) == 0)
        {
            return Result<bool>.Failure(WinTaskErrorCodes.HelperRejected, "无法读取客户端 PID", "pipe-client");
        }

        return ValidateProcess(clientPid, expectedExePath, expectedUserSid, expectedSessionId, requireElevated: true);
    }

    public static Result<bool> ValidateServerProcess(nint pipeHandle, string expectedExePath, string expectedUserSid, uint expectedSessionId)
    {
        if (NativeMethods.GetNamedPipeServerProcessId(pipeHandle, out uint serverPid) == 0)
        {
            return Result<bool>.Failure(WinTaskErrorCodes.HelperRejected, "无法读取服务端 PID", "pipe-server");
        }

        return ValidateProcess(serverPid, expectedExePath, expectedUserSid, expectedSessionId, requireElevated: false);
    }

    internal static Result<bool> ValidateProcess(uint pid, string expectedExePath, string expectedUserSid, uint expectedSessionId, bool requireElevated)
    {
        nint handle = NativeMethods.OpenProcess(WindowsNative.ProcessQueryLimitedInformation, 0, pid);
        if (handle == 0)
        {
            return Result<bool>.Failure(WinTaskErrorCodes.HelperRejected, "无法打开对端进程", "validate-open");
        }

        try
        {
            string? imagePath = WindowsNative.GetImagePathFromHandle(handle);
            if (string.IsNullOrEmpty(imagePath)
                || !string.Equals(Path.GetFullPath(imagePath), Path.GetFullPath(expectedExePath), StringComparison.OrdinalIgnoreCase))
            {
                return Result<bool>.Failure(WinTaskErrorCodes.HelperRejected, "对端映像路径不匹配", "validate-path");
            }

            NativeMethods.ProcessIdToSessionId(pid, out uint sessionId);
            if (sessionId != expectedSessionId)
            {
                return Result<bool>.Failure(WinTaskErrorCodes.HelperRejected, "对端会话不匹配", "validate-session");
            }

            if (NativeMethods.OpenProcessToken(handle, WindowsNative.TokenQuery, out nint token) == 0)
            {
                return Result<bool>.Failure(WinTaskErrorCodes.HelperRejected, "无法读取对端令牌", "validate-token");
            }

            try
            {
                string? sid = WindowsNative.GetTokenSidString(token);
                if (!string.Equals(sid, expectedUserSid, StringComparison.OrdinalIgnoreCase))
                {
                    return Result<bool>.Failure(WinTaskErrorCodes.HelperRejected, "对端用户 SID 不匹配", "validate-sid");
                }

                if (requireElevated && !WindowsNative.QueryTokenElevation(token))
                {
                    return Result<bool>.Failure(WinTaskErrorCodes.HelperRejected, "对端进程不是高完整性", "validate-elevation");
                }
            }
            finally
            {
                NativeMethods.CloseHandle(token);
            }

            string signature = WindowsNative.GetSignatureStatus(imagePath, allowCatalog: false);
            if (signature != "有效" && !(signature == "未签名" && string.Equals(Path.GetFullPath(imagePath), Path.GetFullPath(expectedExePath), StringComparison.OrdinalIgnoreCase)))
            {
                return Result<bool>.Failure(WinTaskErrorCodes.HelperRejected, "对端可执行文件签名无效", "validate-signature");
            }

            return Result<bool>.Success(true);
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }
}

/// <summary>One-shot elevated helper entry (sub-mode --elevated-helper).</summary>
public static class ElevatedHelper
{
    public static async Task<int> RunAsync(string pipeName, string nonce, string requestId, CancellationToken cancellationToken = default)
    {
        if (!WindowsNative.IsProcessElevated())
        {
            return 3;
        }

        string exePath = Environment.ProcessPath ?? string.Empty;
        string? sid = WindowsNative.GetCurrentUserSidString();
        uint sessionId = WindowsNative.GetCurrentSessionId();
        if (string.IsNullOrEmpty(exePath) || string.IsNullOrEmpty(sid))
        {
            return 4;
        }

        try
        {
            await using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            using var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            connectTimeout.CancelAfter(TimeSpan.FromSeconds(10));
            await client.ConnectAsync(connectTimeout.Token).ConfigureAwait(false);

            nint pipeHandle = client.SafePipeHandle.DangerousGetHandle();
            Result<bool> serverCheck = ElevatedEndpointValidator.ValidateServerProcess(pipeHandle, exePath, sid, sessionId);
            if (!serverCheck.IsSuccess)
            {
                return 5;
            }

            using var ioTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            ioTimeout.CancelAfter(TimeSpan.FromSeconds(10));
            byte[]? payload = await ElevatedProtocol.ReadFrameAsync(client, ioTimeout.Token).ConfigureAwait(false);
            if (payload is null)
            {
                return 6;
            }

            ElevatedRequestDto? request;
            try
            {
                request = JsonSerializer.Deserialize(payload, ElevatedJsonContext.Default.ElevatedRequestDto);
            }
            catch (JsonException)
            {
                return 7;
            }

            if (request is null)
            {
                return 7;
            }

            Result<ProcessCommand> validation = ElevatedProtocol.ValidateRequest(request, requestId, nonce);
            CommandOutcome outcome;
            if (!validation.IsSuccess)
            {
                outcome = CommandOutcome.Fail(validation.Error?.Code ?? WinTaskErrorCodes.HelperRejected, validation.Error?.Message ?? "请求校验失败", "helper-validate");
            }
            else
            {
                // The helper always re-verifies ProcessKey/protection inside the elevated action service.
                var actions = new WindowsProcessActionService();
                outcome = await actions.ExecuteAsync(validation.Value, cancellationToken).ConfigureAwait(false);
            }

            var response = new ElevatedResponseDto
            {
                RequestId = requestId,
                Ok = outcome.Success,
                ErrorCode = outcome.ErrorCode,
                Stage = outcome.Stage,
                NativeCode = outcome.NativeCode,
                Message = outcome.Message,
            };
            byte[] responseBytes = JsonSerializer.SerializeToUtf8Bytes(response, ElevatedJsonContext.Default.ElevatedResponseDto);
            await ElevatedProtocol.WriteFrameAsync(client, responseBytes, ioTimeout.Token).ConfigureAwait(false);
            return outcome.Success ? 0 : 1;
        }
        catch (OperationCanceledException)
        {
            return 8;
        }
        catch (IOException)
        {
            return 9;
        }
    }
}

/// <summary>Standard-side privilege broker: launches the elevated helper through UAC and runs one whitelisted command.</summary>
public sealed class ElevatedPrivilegeBroker : IPrivilegeBroker
{
    private readonly IProcessActionService _localActions;
    private readonly TimeProvider _timeProvider;
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(10);

    public ElevatedPrivilegeBroker(IProcessActionService localActions, TimeProvider? timeProvider = null)
    {
        _localActions = localActions;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public ValueTask<Result<bool>> IsElevatedAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(Result<bool>.Success(WindowsNative.IsProcessElevated()));

    public async ValueTask<CommandOutcome> RunElevatedAsync(ElevatedCommandRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (WindowsNative.IsProcessElevated())
        {
            return await _localActions.ExecuteAsync(request.Command, cancellationToken).ConfigureAwait(false);
        }

        string? commandId = ElevatedProtocol.CommandIdFor(request.Command.Kind);
        if (commandId is null)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.NotSupported, "命令不在提权白名单内", "helper");
        }

        string exePath = Environment.ProcessPath ?? string.Empty;
        string? userSid = WindowsNative.GetCurrentUserSidString();
        if (string.IsNullOrEmpty(exePath) || string.IsNullOrEmpty(userSid))
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, "无法确定当前程序路径或用户身份", "helper");
        }

        string pipeNonce = Guid.NewGuid().ToString("N");
        string pipeName = ElevatedProtocol.PipeNamePrefix + WindowsNative.GetCurrentSessionId().ToString(CultureInfo.InvariantCulture) + "." + pipeNonce;
        ElevatedRequestDto requestDto = ElevatedProtocol.CreateRequest(request, pipeNonce);

        NamedPipeServerStream server;
        try
        {
            string sddl = $"D:P(A;;GA;;;{userSid})(A;;GA;;;SY)(A;;GA;;;BA)";
            var security = new PipeSecurity();
            security.SetSecurityDescriptorSddlForm(sddl);
            server = NamedPipeServerStreamAcl.Create(
                pipeName,
                PipeDirection.InOut,
                1,
                PipeTransmissionMode.Message,
                PipeOptions.Asynchronous,
                64 * 1024,
                64 * 1024,
                security);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, "无法创建提权通信管道", "helper-pipe");
        }

        await using (server)
        {
            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = $"--elevated-helper --pipe {pipeName} --nonce {pipeNonce} --request {request.RequestId}",
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden,
                };
                using Process? helper = Process.Start(startInfo);
                if (helper is null)
                {
                    return CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, "无法启动提权助手", "helper-start");
                }
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == WindowsNative.ErrorCancelled)
            {
                return CommandOutcome.Fail(WinTaskErrorCodes.Cancelled, "用户取消了 UAC 提权", "helper-start");
            }
            catch (Win32Exception ex)
            {
                return CommandOutcome.Fail(WinTaskErrorCodes.NeedsElevation, "无法以管理员身份启动提权助手", "helper-start", ex.NativeErrorCode);
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(s_timeout);
            try
            {
                await server.WaitForConnectionAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return CommandOutcome.Fail(WinTaskErrorCodes.Timeout, "等待提权助手连接超时", "helper-connect");
            }

            nint pipeHandle = server.SafePipeHandle.DangerousGetHandle();
            Result<bool> clientCheck = ElevatedEndpointValidator.ValidateClientProcess(pipeHandle, exePath, userSid, WindowsNative.GetCurrentSessionId());
            if (!clientCheck.IsSuccess)
            {
                return CommandOutcome.Fail(WinTaskErrorCodes.HelperRejected, clientCheck.Error?.Message ?? "调用者校验失败", "helper-validate");
            }

            try
            {
                byte[] requestBytes = JsonSerializer.SerializeToUtf8Bytes(requestDto, ElevatedJsonContext.Default.ElevatedRequestDto);
                await ElevatedProtocol.WriteFrameAsync(server, requestBytes, timeout.Token).ConfigureAwait(false);
                byte[]? responseBytes = await ElevatedProtocol.ReadFrameAsync(server, timeout.Token).ConfigureAwait(false);
                if (responseBytes is null)
                {
                    return CommandOutcome.Fail(WinTaskErrorCodes.Timeout, "提权助手未返回结果", "helper-response");
                }

                ElevatedResponseDto? response = JsonSerializer.Deserialize(responseBytes, ElevatedJsonContext.Default.ElevatedResponseDto);
                if (response is null || !string.Equals(response.RequestId, request.RequestId, StringComparison.Ordinal))
                {
                    return CommandOutcome.Fail(WinTaskErrorCodes.HelperRejected, "提权助手响应不匹配", "helper-response");
                }

                return new CommandOutcome(response.Ok, response.ErrorCode, response.Message, response.Stage, response.NativeCode);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return CommandOutcome.Fail(WinTaskErrorCodes.Timeout, "提权助手响应超时", "helper-response");
            }
            catch (IOException)
            {
                return CommandOutcome.Fail(WinTaskErrorCodes.HelperRejected, "提权通信中断", "helper-pipe");
            }
        }
    }
}
