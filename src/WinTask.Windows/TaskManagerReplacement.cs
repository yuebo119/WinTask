using System;
using System.IO;
using Microsoft.Win32;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

public enum TaskManagerReplacementState
{
    Disabled = 0,
    EnabledByWinTask = 1,
    Conflict = 2,
    Error = 3,
}

public enum IfeoEnableDecision
{
    Allowed = 0,
    BlockedSafeMode = 1,
    BlockedConflict = 2,
    BlockedDirectory = 3,
    BlockedSignature = 4,
}

public sealed record IfeoEvaluation(IfeoEnableDecision Decision, string Message);

/// <summary>
/// Safe IFEO-based task manager replacement: opt-in, backed up, never deletes taskmgr.exe,
/// refuses safe mode and conflicting third-party Debugger values (docs/wintask-security-ipc-design.md §4).
/// </summary>
public static class TaskManagerReplacement
{
    public const string IfeoKeyPath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\taskmgr.exe";
    public const string BackupKeyPath = @"SOFTWARE\WinTask";
    public const string DebuggerValueName = "Debugger";
    private const string BackupOriginalValue = "IfeoBackupDebugger";
    private const string BackupExistedValue = "IfeoBackupExisted";

    public static string BuildDebuggerCommand(string exePath) => $"\"{exePath}\" --launcher --task-manager";

    public static bool IsSafeMode() => NativeMethods.GetSystemMetrics(67) != 0;

    public static string NativeTaskManagerPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "taskmgr.exe");

    public static bool IsProtectedDirectory(string exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !Path.IsPathFullyQualified(exePath))
        {
            return false;
        }

        string fullPath = Path.GetFullPath(exePath);
        string[] candidates =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),
        ];
        foreach (string candidate in candidates)
        {
            if (!string.IsNullOrEmpty(candidate))
            {
                string prefix = candidate.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static bool IsOurCommand(string? debuggerValue, string exePath)
    {
        if (string.IsNullOrWhiteSpace(debuggerValue) || string.IsNullOrWhiteSpace(exePath) || !Path.IsPathFullyQualified(exePath))
        {
            return false;
        }

        // Match the exact normalized command for the current WinTask executable; substring or
        // same-filename matches from other directories are third-party values and must be treated
        // as conflicts (GET/Disable must never overwrite or delete them).
        string expected = BuildDebuggerCommand(Path.GetFullPath(exePath));
        return string.Equals(debuggerValue.Trim(), expected, StringComparison.OrdinalIgnoreCase);
    }

    public static IfeoEvaluation EvaluateEnable(
        string? existingDebugger,
        bool safeMode,
        string exePath,
        bool underProtectedDirectory,
        string signatureStatus)
    {
        if (safeMode)
        {
            return new IfeoEvaluation(IfeoEnableDecision.BlockedSafeMode, "安全模式下不启用任务管理器替换");
        }

        if (!string.IsNullOrWhiteSpace(existingDebugger) && !IsOurCommand(existingDebugger, exePath))
        {
            return new IfeoEvaluation(IfeoEnableDecision.BlockedConflict, "检测到第三方或系统已有的 taskmgr.exe Debugger 值，拒绝覆盖");
        }

        if (!underProtectedDirectory)
        {
            return new IfeoEvaluation(IfeoEnableDecision.BlockedDirectory, "WinTask 需安装到 Program Files 等受保护目录后才能替换任务管理器");
        }

        if (!string.Equals(signatureStatus, "有效", StringComparison.Ordinal))
        {
            return new IfeoEvaluation(IfeoEnableDecision.BlockedSignature, "WinTask.exe 必须具有有效的 Authenticode 签名");
        }

        return new IfeoEvaluation(IfeoEnableDecision.Allowed, "允许启用替换");
    }

    public static string? GetExistingDebugger()
    {
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(IfeoKeyPath);
            return key?.GetValue(DebuggerValueName) as string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    public static TaskManagerReplacementState GetState()
    {
        try
        {
            string? existing = GetExistingDebugger();
            if (string.IsNullOrWhiteSpace(existing))
            {
                return TaskManagerReplacementState.Disabled;
            }

            string exePath = Environment.ProcessPath ?? "WinTask.exe";
            return IsOurCommand(existing, exePath)
                ? TaskManagerReplacementState.EnabledByWinTask
                : TaskManagerReplacementState.Conflict;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return TaskManagerReplacementState.Error;
        }
    }

    /// <summary>Must run elevated (Helper sub-mode). Writes the IFEO Debugger value after policy checks and a backup.</summary>
    public static CommandOutcome Enable(string exePath)
    {
        if (!WindowsNative.IsProcessElevated())
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.NeedsElevation, "启用替换任务管理器需要管理员权限", "ifeo");
        }

        string fullPath = Path.GetFullPath(exePath);
        string? existing = GetExistingDebugger();
        IfeoEvaluation evaluation = EvaluateEnable(existing, IsSafeMode(), fullPath, IsProtectedDirectory(fullPath), WindowsNative.GetSignatureStatus(fullPath, allowCatalog: false));
        if (evaluation.Decision != IfeoEnableDecision.Allowed)
        {
            string code = evaluation.Decision switch
            {
                IfeoEnableDecision.BlockedConflict => WinTaskErrorCodes.InvalidState,
                IfeoEnableDecision.BlockedSafeMode => WinTaskErrorCodes.NotSupported,
                _ => WinTaskErrorCodes.AccessDenied,
            };
            return CommandOutcome.Fail(code, evaluation.Message, "ifeo-policy");
        }

        try
        {
            if (!IsOurCommand(existing, fullPath))
            {
                using RegistryKey backup = Registry.LocalMachine.CreateSubKey(BackupKeyPath);
                backup.SetValue(BackupExistedValue, string.IsNullOrWhiteSpace(existing) ? 0 : 1, RegistryValueKind.DWord);
                if (!string.IsNullOrWhiteSpace(existing))
                {
                    backup.SetValue(BackupOriginalValue, existing, RegistryValueKind.String);
                }
                else
                {
                    backup.DeleteValue(BackupOriginalValue, throwOnMissingValue: false);
                }
            }

            using RegistryKey key = Registry.LocalMachine.CreateSubKey(IfeoKeyPath);
            key.SetValue(DebuggerValueName, BuildDebuggerCommand(fullPath), RegistryValueKind.String);
            return CommandOutcome.Ok("已启用任务管理器替换");
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.AccessDenied, "写入 IFEO 注册表失败", "ifeo");
        }
    }

    /// <summary>Restores the previous Debugger value (or removes ours). Never touches taskmgr.exe itself.</summary>
    public static CommandOutcome Disable()
    {
        if (!WindowsNative.IsProcessElevated())
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.NeedsElevation, "恢复任务管理器需要管理员权限", "ifeo");
        }

        try
        {
            string? current = GetExistingDebugger();
            string exePath = Environment.ProcessPath ?? "WinTask.exe";
            if (!string.IsNullOrWhiteSpace(current) && !IsOurCommand(current, exePath))
            {
                return CommandOutcome.Fail(WinTaskErrorCodes.InvalidState, "当前 Debugger 值不属于 WinTask，拒绝修改", "ifeo");
            }

            using (RegistryKey? key = Registry.LocalMachine.OpenSubKey(IfeoKeyPath, writable: true))
            {
                if (key is not null && !string.IsNullOrWhiteSpace(current))
                {
                    string? original = null;
                    bool existed = false;
                    using RegistryKey? backup = Registry.LocalMachine.OpenSubKey(BackupKeyPath);
                    if (backup is not null)
                    {
                        original = backup.GetValue(BackupOriginalValue) as string;
                        existed = backup.GetValue(BackupExistedValue) is int flag && flag != 0;
                    }

                    if (existed && !string.IsNullOrWhiteSpace(original))
                    {
                        key.SetValue(DebuggerValueName, original, RegistryValueKind.String);
                    }
                    else
                    {
                        key.DeleteValue(DebuggerValueName, throwOnMissingValue: false);
                    }
                }
            }

            using (RegistryKey? backup = Registry.LocalMachine.OpenSubKey(BackupKeyPath, writable: true))
            {
                backup?.DeleteValue(BackupOriginalValue, throwOnMissingValue: false);
                backup?.DeleteValue(BackupExistedValue, throwOnMissingValue: false);
            }

            return CommandOutcome.Ok("已恢复任务管理器默认行为");
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.AccessDenied, "恢复 IFEO 注册表失败", "ifeo");
        }
    }

    /// <summary>Launcher self-check; when it fails the launcher starts the native taskmgr.exe instead.</summary>
    public static bool LauncherSelfCheck(string exePath, bool requireSignature = true)
    {
        if (!File.Exists(exePath) || !File.Exists(NativeTaskManagerPath()))
        {
            return false;
        }

        return !requireSignature || WindowsNative.GetSignatureStatus(exePath, allowCatalog: false) == "有效";
    }
}
