using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Windows;

/// <summary>Launches the one-shot UAC helper for IFEO enable/disable and reads the current state.</summary>
public sealed class WindowsTaskManagerReplacementService : ITaskManagerReplacementService
{
    private const int ErrorCancelled = 1223;

    public bool IsSafeMode() => TaskManagerReplacement.IsSafeMode();

    public TaskManagerReplacementStatus GetStatus() => TaskManagerReplacement.GetState() switch
    {
        TaskManagerReplacementState.Disabled => TaskManagerReplacementStatus.Disabled,
        TaskManagerReplacementState.EnabledByWinTask => TaskManagerReplacementStatus.Enabled,
        TaskManagerReplacementState.Conflict => TaskManagerReplacementStatus.Conflict,
        _ => TaskManagerReplacementStatus.Error,
    };

    public ValueTask<CommandOutcome> EnableAsync(CancellationToken cancellationToken = default) =>
        RunAsync("enable", cancellationToken);

    public ValueTask<CommandOutcome> DisableAsync(CancellationToken cancellationToken = default) =>
        RunAsync("disable", cancellationToken);

    private static async ValueTask<CommandOutcome> RunAsync(string mode, CancellationToken cancellationToken)
    {
        string exePath = Environment.ProcessPath ?? string.Empty;
        if (string.IsNullOrEmpty(exePath))
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, "无法确定程序路径", "ifeo");
        }

        if (WindowsNative.IsProcessElevated())
        {
            return mode == "enable" ? TaskManagerReplacement.Enable(exePath) : TaskManagerReplacement.Disable();
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = "--elevated-helper --ifeo " + mode,
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            using Process? process = Process.Start(startInfo);
            if (process is null)
            {
                return CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, "无法启动提权助手", "ifeo");
            }

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return process.ExitCode switch
            {
                0 => CommandOutcome.Ok(mode == "enable" ? "已启用任务管理器替换" : "已恢复任务管理器默认行为"),
                10 => CommandOutcome.Fail(WinTaskErrorCodes.Cancelled, "用户取消了 UAC 提权", "ifeo"),
                11 => CommandOutcome.Fail(WinTaskErrorCodes.NotSupported, "安全模式下不启用任务管理器替换", "ifeo"),
                12 => CommandOutcome.Fail(WinTaskErrorCodes.InvalidState, "检测到第三方 Debugger 冲突，拒绝覆盖", "ifeo"),
                13 => CommandOutcome.Fail(WinTaskErrorCodes.AccessDenied, "WinTask 需安装到受保护目录且具有有效签名", "ifeo"),
                _ => CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, "任务管理器替换操作失败", "ifeo"),
            };
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.Cancelled, "用户取消了 UAC 提权", "ifeo");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or System.IO.IOException)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.NeedsElevation, "无法执行提权操作", "ifeo");
        }
    }

    /// <summary>Entry point for `--elevated-helper --ifeo enable|disable`; returns a process exit code.</summary>
    public static int RunElevatedIfeoCommand(string mode)
    {
        if (!WindowsNative.IsProcessElevated())
        {
            return 1;
        }

        string exePath = Environment.ProcessPath ?? string.Empty;
        if (mode.Equals("enable", StringComparison.OrdinalIgnoreCase))
        {
            if (!TaskManagerReplacement.IsProtectedDirectory(exePath) || WindowsNative.GetSignatureStatus(exePath) != "有效")
            {
                return 13;
            }

            CommandOutcome outcome = TaskManagerReplacement.Enable(exePath);
            if (outcome.Success)
            {
                return 0;
            }

            return outcome.ErrorCode switch
            {
                WinTaskErrorCodes.NotSupported => 11,
                WinTaskErrorCodes.InvalidState => 12,
                WinTaskErrorCodes.AccessDenied => 13,
                _ => 14,
            };
        }

        if (mode.Equals("disable", StringComparison.OrdinalIgnoreCase))
        {
            return TaskManagerReplacement.Disable().Success ? 0 : 14;
        }

        return 2;
    }
}

/// <summary>HKCU Run adapter for the Engine autostart port.</summary>
public sealed class WindowsAutostartService : IAutostartService
{
    public bool IsEnabled() => AutostartManager.IsEnabled();

    public ValueTask<Result<bool>> SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(AutostartManager.SetEnabled(enabled));
}

/// <summary>
/// Manual update coordinator. Until production manifest URL and public keys are configured at release time,
/// it reports "unsupported" without initiating any network connection (zero telemetry, default offline).
/// </summary>
public sealed class WindowsUpdateCoordinator : IUpdateCoordinator
{
    private readonly Uri? _manifestUri;
    private readonly System.Collections.Generic.IReadOnlyDictionary<string, string> _publicKeys;
    private readonly System.Collections.Generic.IReadOnlySet<string> _revokedKeyIds;
    private readonly UpdateService _service = new();

    public WindowsUpdateCoordinator(
        Uri? manifestUri = null,
        System.Collections.Generic.IReadOnlyDictionary<string, string>? publicKeys = null,
        System.Collections.Generic.IReadOnlySet<string>? revokedKeyIds = null)
    {
        UpdateChannelSettings configured = UpdateChannelConfig.Default;
        _manifestUri = manifestUri ?? configured.ManifestUri;
        _publicKeys = publicKeys ?? configured.PublicKeys;
        _revokedKeyIds = revokedKeyIds ?? configured.RevokedKeyIds;
    }

    public async ValueTask<UpdateCheckResult> CheckForUpdatesAsync(string currentVersion, CancellationToken cancellationToken = default)
    {
        if (_manifestUri is null || _publicKeys.Count == 0)
        {
            return new UpdateCheckResult(false, false, Message: "当前构建未配置更新通道与公钥；仅支持手动 HTTPS 验签更新。");
        }

        Result<VerifiedUpdate> result = await _service.CheckAsync(_manifestUri, currentVersion, _publicKeys, _revokedKeyIds, cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return new UpdateCheckResult(true, false, Message: result.Error?.Message ?? "更新检查失败");
        }

        return new UpdateCheckResult(true, true, result.Value.Manifest.Version, "发现新版本并已通过签名校验；可手动应用更新。", result.Value.PackagePath);
    }
}
