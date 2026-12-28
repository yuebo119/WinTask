using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.Win32;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>Startup entries from Run keys, Startup folders, packaged apps and non-Microsoft scheduled tasks.</summary>
public sealed unsafe class WindowsStartupStore : IStartupStore
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedRunKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ApprovedRun32Key = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32";
    private const string ApprovedStartupFolderKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder";
    private const string SystemAppDataKey = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData";
    private const string TasksDirectory = @"C:\Windows\System32\Tasks";

    public double? LastBiosSeconds => null;

    public async ValueTask<Result<IReadOnlyList<StartupItem>>> QueryAsync(CancellationToken cancellationToken = default)
    {
        return await DedicatedAsync.RunResultAsync(WorkDomain.Management, () => QueryCore(cancellationToken), "startup", cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<CommandOutcome> SetEnabledAsync(StartupItem item, bool enabled, CancellationToken cancellationToken = default) =>
        await DedicatedAsync.RunOutcomeAsync(WorkDomain.SystemControl, () => SetEnabledCore(item, enabled), "startup-control", cancellationToken).ConfigureAwait(false);

    public async ValueTask<CommandOutcome> DeleteAsync(StartupItem item, CancellationToken cancellationToken = default) =>
        await DedicatedAsync.RunOutcomeAsync(WorkDomain.SystemControl, () => DeleteCore(item), "startup-control", cancellationToken).ConfigureAwait(false);

    private static Result<IReadOnlyList<StartupItem>> QueryCore(CancellationToken cancellationToken)
    {
        try
        {
            var items = new List<StartupItem>();
            QueryRunKey(items, RegistryHive.CurrentUser, RegistryView.Registry64, "HKCU", cancellationToken);
            QueryRunKey(items, RegistryHive.CurrentUser, RegistryView.Registry32, "HKCU", cancellationToken);
            QueryRunKey(items, RegistryHive.LocalMachine, RegistryView.Registry64, "HKLM", cancellationToken);
            QueryRunKey(items, RegistryHive.LocalMachine, RegistryView.Registry32, "HKLM", cancellationToken);
            QueryStartupFolder(items, Environment.GetFolderPath(Environment.SpecialFolder.Startup), StartupLocationKind.StartupFolderUser, cancellationToken);
            QueryStartupFolder(items, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), StartupLocationKind.StartupFolderCommon, cancellationToken);
            QueryPackagedTasks(items, cancellationToken);
            QueryScheduledTasks(items, cancellationToken);
            return Result<IReadOnlyList<StartupItem>>.Success(items);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Result<IReadOnlyList<StartupItem>>.Failure(WinTaskErrorCodes.SourceFailed, "读取启动项失败", "startup");
        }
    }

    private static void QueryRunKey(List<StartupItem> items, RegistryHive hive, RegistryView view, string hiveName, CancellationToken cancellationToken)
    {
        try
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view);
            using RegistryKey? runKey = baseKey.OpenSubKey(RunKey);
            if (runKey is null)
            {
                return;
            }

            using RegistryKey? approvedKey = baseKey.OpenSubKey(view == RegistryView.Registry32 ? ApprovedRun32Key : ApprovedRunKey);
            foreach (string valueName in runKey.GetValueNames())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(valueName))
                {
                    continue;
                }

                string command = runKey.GetValue(valueName)?.ToString() ?? string.Empty;
                if (command.Length == 0)
                {
                    continue;
                }

                string? target = ParseCommandTarget(command);
                bool enabled = ReadApprovedState(approvedKey, valueName);
                string? publisher = null;
                string? signature = null;
                bool invalid = target is null || !File.Exists(target);
                if (!invalid && target is not null)
                {
                    ReadFileMetadata(target, out publisher, out signature);
                }

                bool requiresAdmin = hive == RegistryHive.LocalMachine;
                string locationDetail = hiveName + "\\" + RunKey;
                items.Add(new StartupItem(
                    string.Create(CultureInfo.InvariantCulture, $"run|{hiveName}|{(int)view}|{valueName}"),
                    valueName,
                    publisher,
                    signature,
                    enabled,
                    hive == RegistryHive.CurrentUser ? StartupLocationKind.RegistryCurrentUser : StartupLocationKind.RegistryLocalMachine,
                    command,
                    target,
                    requiresAdmin,
                    invalid,
                    locationDetail,
                    hiveName,
                    RunKey,
                    valueName,
                    RegistryView: view == RegistryView.Registry32 ? 32 : 64));
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // Registry view may be inaccessible; skip this scope without failing the whole page.
        }
    }

    private static void QueryStartupFolder(List<StartupItem> items, string folder, StartupLocationKind kind, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            return;
        }

        bool common = kind == StartupLocationKind.StartupFolderCommon;
        RegistryHive hive = common ? RegistryHive.LocalMachine : RegistryHive.CurrentUser;
        RegistryKey? approvedKey = null;
        try
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            approvedKey = baseKey.OpenSubKey(ApprovedStartupFolderKey);
            foreach (string file in Directory.EnumerateFiles(folder))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string fileName = Path.GetFileName(file);
                if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string? target = null;
                string? arguments = null;
                if (file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                {
                    ShellLinkReader.TryRead(file, out target, out arguments);
                }
                else
                {
                    target = file;
                }

                string command = target is null
                    ? file
                    : string.IsNullOrWhiteSpace(arguments) ? QuoteIfNeeded(target) : QuoteIfNeeded(target) + " " + arguments;
                string? publisher = null;
                string? signature = null;
                bool invalid = target is null || !File.Exists(target);
                if (!invalid && target is not null)
                {
                    ReadFileMetadata(target, out publisher, out signature);
                }

                bool enabled = ReadApprovedState(approvedKey, fileName);
                items.Add(new StartupItem(
                    "folder|" + file,
                    Path.GetFileNameWithoutExtension(file),
                    publisher,
                    signature,
                    enabled,
                    kind,
                    command,
                    target,
                    common,
                    invalid,
                    folder,
                    FilePath: file));
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
        }
        finally
        {
            approvedKey?.Dispose();
        }
    }

    private static void QueryPackagedTasks(List<StartupItem> items, CancellationToken cancellationToken)
    {
        try
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            using RegistryKey? root = baseKey.OpenSubKey(SystemAppDataKey);
            if (root is null)
            {
                return;
            }

            foreach (string packageFamily in root.GetSubKeyNames())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!packageFamily.Contains('_', StringComparison.Ordinal))
                {
                    continue;
                }

                using RegistryKey? packageKey = root.OpenSubKey(packageFamily);
                if (packageKey is null)
                {
                    continue;
                }

                foreach (string taskId in packageKey.GetSubKeyNames())
                {
                    using RegistryKey? taskKey = packageKey.OpenSubKey(taskId);
                    if (taskKey is null)
                    {
                        continue;
                    }

                    object? stateValue = taskKey.GetValue("State");
                    if (stateValue is not int state)
                    {
                        continue;
                    }

                    // StartupTaskState: 0 Disabled, 1 DisabledByUser, 2 Enabled, 3 EnabledByPolicy.
                    bool enabled = state >= 2;
                    string display = taskKey.GetValue("DisplayName") as string ?? taskId;
                    string command = taskKey.GetValue("Command") as string ?? (packageFamily + "!" + taskId);
                    string? target = ParseCommandTarget(command);
                    items.Add(new StartupItem(
                        "package|" + packageFamily + "|" + taskId,
                        display,
                        null,
                        null,
                        enabled,
                        StartupLocationKind.AppPackage,
                        command,
                        target,
                        false,
                        target is not null && !File.Exists(target),
                        packageFamily + " · " + taskId,
                        PackageFamilyName: packageFamily,
                        PackageTaskId: taskId));
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
        }
    }

    private static void QueryScheduledTasks(List<StartupItem> items, CancellationToken cancellationToken)
    {
        try
        {
            if (!Directory.Exists(TasksDirectory))
            {
                return;
            }

            foreach (string file in Directory.EnumerateFiles(TasksDirectory, "*", SearchOption.AllDirectories))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string relative = Path.GetRelativePath(TasksDirectory, file);
                if (relative.StartsWith("Microsoft" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    || relative.Equals("Microsoft", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string taskPath = "\\" + relative.Replace(Path.DirectorySeparatorChar, '\\');
                XDocument document;
                try
                {
                    document = XDocument.Load(file, LoadOptions.None);
                }
                catch (Exception ex) when (ex is System.Xml.XmlException or IOException or UnauthorizedAccessException)
                {
                    continue;
                }

                XElement? root = document.Root;
                if (root is null)
                {
                    continue;
                }

                XNamespace ns = root.Name.Namespace;
                XElement? triggers = root.Element(ns + "Triggers");
                bool hasLogonOrBoot = triggers is not null
                    && (triggers.Element(ns + "LogonTrigger") is not null
                        || triggers.Element(ns + "BootTrigger") is not null);
                if (!hasLogonOrBoot)
                {
                    continue;
                }

                XElement? exec = root.Element(ns + "Actions")?.Element(ns + "Exec");
                if (exec is null)
                {
                    continue;
                }

                string commandPath = exec.Element(ns + "Command")?.Value?.Trim() ?? string.Empty;
                string arguments = exec.Element(ns + "Arguments")?.Value?.Trim() ?? string.Empty;
                if (commandPath.Length == 0)
                {
                    continue;
                }

                string expanded = Environment.ExpandEnvironmentVariables(commandPath);
                string command = string.IsNullOrEmpty(arguments) ? expanded : QuoteIfNeeded(expanded) + " " + arguments;
                string enabledText = root.Element(ns + "Settings")?.Element(ns + "Enabled")?.Value ?? "true";
                bool enabled = !string.Equals(enabledText, "false", StringComparison.OrdinalIgnoreCase);
                string? publisher = null;
                string? signature = null;
                bool invalid = !File.Exists(expanded);
                if (!invalid)
                {
                    ReadFileMetadata(expanded, out publisher, out signature);
                }

                string taskName = Path.GetFileNameWithoutExtension(file);
                string? description = root.Element(ns + "RegistrationInfo")?.Element(ns + "Description")?.Value;
                items.Add(new StartupItem(
                    "task|" + taskPath,
                    string.IsNullOrWhiteSpace(description) ? taskName : description!.Trim(),
                    publisher,
                    signature,
                    enabled,
                    StartupLocationKind.ScheduledTask,
                    command,
                    expanded,
                    true,
                    invalid,
                    taskPath,
                    TaskPath: taskPath));
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
        }
    }

    private static CommandOutcome SetEnabledCore(StartupItem item, bool enabled)
    {
        try
        {
            switch (item.Location)
            {
                case StartupLocationKind.RegistryCurrentUser:
                case StartupLocationKind.RegistryLocalMachine:
                    {
                        RegistryHive hive = item.Location == StartupLocationKind.RegistryCurrentUser ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
                        RegistryView view = item.RegistryView == 32 ? RegistryView.Registry32 : RegistryView.Registry64;
                        using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view);
                        string approvedPath = item.RegistryView == 32 ? ApprovedRun32Key : ApprovedRunKey;
                        using RegistryKey approved = baseKey.CreateSubKey(approvedPath, writable: true);
                        byte[] data = BuildApprovedState(enabled);
                        approved.SetValue(item.ValueName ?? item.Name, data, RegistryValueKind.Binary);
                        return CommandOutcome.Ok(enabled ? "已启用启动项" : "已禁用启动项");
                    }

                case StartupLocationKind.StartupFolderUser:
                case StartupLocationKind.StartupFolderCommon:
                    {
                        RegistryHive hive = item.Location == StartupLocationKind.StartupFolderCommon ? RegistryHive.LocalMachine : RegistryHive.CurrentUser;
                        using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                        using RegistryKey approved = baseKey.CreateSubKey(ApprovedStartupFolderKey, writable: true);
                        approved.SetValue(Path.GetFileName(item.FilePath ?? item.Name), BuildApprovedState(enabled), RegistryValueKind.Binary);
                        return CommandOutcome.Ok(enabled ? "已启用启动项" : "已禁用启动项");
                    }

                case StartupLocationKind.AppPackage:
                    {
                        if (item.PackageFamilyName is null || item.PackageTaskId is null)
                        {
                            return CommandOutcome.Fail(WinTaskErrorCodes.InvalidArgument, "缺少应用包启动任务标识", "startup");
                        }

                        using RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
                        using RegistryKey? taskKey = baseKey.OpenSubKey(SystemAppDataKey + "\\" + item.PackageFamilyName + "\\" + item.PackageTaskId, writable: true);
                        if (taskKey is null)
                        {
                            return CommandOutcome.Fail(WinTaskErrorCodes.ProcessGone, "应用包启动任务已不存在", "startup");
                        }

                        taskKey.SetValue("State", enabled ? 2 : 1, RegistryValueKind.DWord);
                        return CommandOutcome.Ok(enabled ? "已启用启动项" : "已禁用启动项");
                    }

                case StartupLocationKind.ScheduledTask:
                    return RunSchtasks(["/Change", "/TN", item.TaskPath ?? item.LocationDetail ?? item.Name, enabled ? "/ENABLE" : "/DISABLE"]);

                default:
                    return CommandOutcome.Fail(WinTaskErrorCodes.NotSupported, "不支持修改该启动项", "startup");
            }
        }
        catch (UnauthorizedAccessException)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.NeedsElevation, "需要管理员权限才能修改该启动项", "startup");
        }
        catch (System.Security.SecurityException)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.NeedsElevation, "需要管理员权限才能修改该启动项", "startup");
        }
        catch (IOException ex)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, ex.Message, "startup");
        }
    }

    private static CommandOutcome DeleteCore(StartupItem item)
    {
        try
        {
            switch (item.Location)
            {
                case StartupLocationKind.RegistryCurrentUser:
                case StartupLocationKind.RegistryLocalMachine:
                    {
                        string runPath = item.RegistryPath ?? RunKey;
                        if (!string.Equals(runPath, RunKey, StringComparison.OrdinalIgnoreCase)
                            || string.IsNullOrWhiteSpace(item.ValueName ?? item.Name))
                        {
                            return CommandOutcome.Fail(WinTaskErrorCodes.InvalidArgument, "启动项不属于受支持的 Run 容器", "startup");
                        }

                        RegistryHive hive = item.Location == StartupLocationKind.RegistryCurrentUser ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
                        RegistryView view = item.RegistryView == 32 ? RegistryView.Registry32 : RegistryView.Registry64;
                        using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view);
                        using RegistryKey? runKey = baseKey.OpenSubKey(RunKey, writable: true);
                        if (runKey is null)
                        {
                            return CommandOutcome.Fail(WinTaskErrorCodes.ProcessGone, "启动项已不存在", "startup");
                        }

                        string valueName = item.ValueName ?? item.Name;
                        bool valueExists = false;
                        string[] existingNames = runKey.GetValueNames();
                        for (int n = 0; n < existingNames.Length; n++)
                        {
                            if (string.Equals(existingNames[n], valueName, StringComparison.OrdinalIgnoreCase))
                            {
                                valueExists = true;
                                break;
                            }
                        }

                        if (!valueExists)
                        {
                            return CommandOutcome.Fail(WinTaskErrorCodes.ProcessGone, "启动项已不存在", "startup");
                        }

                        runKey.DeleteValue(valueName, throwOnMissingValue: false);
                        return CommandOutcome.Ok("已删除启动项");
                    }

                case StartupLocationKind.StartupFolderUser:
                case StartupLocationKind.StartupFolderCommon:
                    {
                        string? file = item.FilePath;
                        if (string.IsNullOrEmpty(file) || !File.Exists(file) || !Path.IsPathFullyQualified(file))
                        {
                            return CommandOutcome.Fail(WinTaskErrorCodes.ProcessGone, "启动文件夹项已不存在", "startup");
                        }

                        string expectedFolder = Path.GetFullPath(item.Location == StartupLocationKind.StartupFolderCommon
                            ? Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup)
                            : Environment.GetFolderPath(Environment.SpecialFolder.Startup));
                        string fullFile = Path.GetFullPath(file);
                        string folderPrefix = expectedFolder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                        if (!fullFile.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase)
                            || !string.Equals(Path.GetDirectoryName(fullFile), expectedFolder.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                        {
                            return CommandOutcome.Fail(WinTaskErrorCodes.InvalidArgument, "启动项文件不在受支持的启动文件夹", "startup");
                        }

                        return MoveToRecycleBin(fullFile);
                    }

                case StartupLocationKind.AppPackage:
                    return CommandOutcome.Fail(WinTaskErrorCodes.NotSupported, "应用包启动项只能禁用，不能删除", "startup");

                case StartupLocationKind.ScheduledTask:
                    {
                        string taskPath = item.TaskPath ?? item.LocationDetail ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(taskPath)
                            || !taskPath.StartsWith('\\')
                            || taskPath.StartsWith("\\Microsoft\\", StringComparison.OrdinalIgnoreCase))
                        {
                            return CommandOutcome.Fail(WinTaskErrorCodes.InvalidArgument, "计划任务不在可删除的用户任务范围", "startup");
                        }

                        string taskFile = Path.Combine(TasksDirectory, taskPath.TrimStart('\\').Replace('\\', Path.DirectorySeparatorChar));
                        string fullTask = Path.GetFullPath(taskFile);
                        string tasksPrefix = Path.GetFullPath(TasksDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                        if (!fullTask.StartsWith(tasksPrefix, StringComparison.OrdinalIgnoreCase) || !File.Exists(fullTask))
                        {
                            return CommandOutcome.Fail(WinTaskErrorCodes.ProcessGone, "计划任务已不存在", "startup");
                        }

                        return RunSchtasks(["/Delete", "/TN", taskPath, "/F"]);
                    }

                default:
                    return CommandOutcome.Fail(WinTaskErrorCodes.NotSupported, "不支持删除该启动项", "startup");
            }
        }
        catch (UnauthorizedAccessException)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.NeedsElevation, "需要管理员权限才能删除该启动项", "startup");
        }
        catch (System.Security.SecurityException)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.NeedsElevation, "需要管理员权限才能删除该启动项", "startup");
        }
        catch (IOException ex)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, ex.Message, "startup");
        }
    }

    private static CommandOutcome MoveToRecycleBin(string file)
    {
        string from = file + "\0\0";
        fixed (char* fromPtr = from)
        {
            var op = new NativeMethods.ShFileOperationNative
            {
                Func = 0x0003, // FO_DELETE
                From = (nint)fromPtr,
                Flags = 0x0040 | 0x0010 | 0x0004 | 0x0400, // ALLOWUNDO | NOCONFIRMATION | SILENT | NOERRORUI
            };
            int result = NativeMethods.SHFileOperationW(&op);
            if (result != 0 || op.AnyOperationsAborted != 0)
            {
                return CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, "移入回收站失败", "startup");
            }
        }

        return CommandOutcome.Ok("已删除启动项（移至回收站）");
    }

    private static CommandOutcome RunSchtasks(string[] arguments)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (string argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            using Process? process = Process.Start(startInfo);
            if (process is null)
            {
                return CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, "无法启动任务计划程序命令", "startup");
            }

            // Drain both pipes asynchronously so large output can never fill the buffers and deadlock.
            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(10_000))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }

                try
                {
                    Task.WaitAll([stdoutTask, stderrTask], 2000);
                }
                catch (AggregateException)
                {
                }

                return CommandOutcome.Fail(WinTaskErrorCodes.Timeout, "计划任务操作超时", "startup");
            }

            string stderr;
            try
            {
                Task.WaitAll([stdoutTask, stderrTask], 2000);
                stderr = stderrTask.IsCompletedSuccessfully ? stderrTask.Result : string.Empty;
            }
            catch (AggregateException)
            {
                stderr = string.Empty;
            }

            if (process.ExitCode == 0)
            {
                return CommandOutcome.Ok("已更新计划任务启动项");
            }

            bool accessDenied = stderr.Contains("拒绝访问", StringComparison.OrdinalIgnoreCase)
                || stderr.Contains("Access is denied", StringComparison.OrdinalIgnoreCase)
                || stderr.Contains("0x80070005", StringComparison.OrdinalIgnoreCase);
            string code = accessDenied
                ? (WindowsNative.IsProcessElevated() ? WinTaskErrorCodes.AccessDenied : WinTaskErrorCodes.NeedsElevation)
                : WinTaskErrorCodes.SourceFailed;
            return CommandOutcome.Fail(
                code,
                accessDenied ? "需要管理员权限才能修改计划任务" : "计划任务操作失败（退出码 " + process.ExitCode.ToString(CultureInfo.InvariantCulture) + "）",
                "startup",
                    process.ExitCode);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, "计划任务操作失败", "startup");
        }
    }

    private static bool ReadApprovedState(RegistryKey? approvedKey, string valueName)
    {
        if (approvedKey?.GetValue(valueName) is not byte[] data || data.Length == 0)
        {
            return true;
        }

        return data[0] != 3;
    }

    private static byte[] BuildApprovedState(bool enabled)
    {
        byte[] data = new byte[12];
        data[0] = enabled ? (byte)2 : (byte)3;
        long fileTime = DateTime.UtcNow.ToFileTimeUtc();
        BitConverter.TryWriteBytes(data.AsSpan(4), fileTime);
        return data;
    }

    private static string? ParseCommandTarget(string command)
    {
        string trimmed = command.Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }

        string candidate;
        if (trimmed[0] == '"')
        {
            int end = trimmed.IndexOf('"', 1);
            candidate = end > 1 ? trimmed[1..end] : trimmed.Trim('"');
        }
        else
        {
            int space = trimmed.IndexOf(' ');
            candidate = space > 0 ? trimmed[..space] : trimmed;
        }

        candidate = Environment.ExpandEnvironmentVariables(candidate.Trim());
        if (candidate.Length == 0)
        {
            return null;
        }

        if (candidate.Contains('%', StringComparison.Ordinal) || candidate.Contains('\\', StringComparison.Ordinal) || candidate.Contains(':'))
        {
            return candidate;
        }

        return candidate;
    }

    private static void ReadFileMetadata(string path, out string? publisher, out string? signature)
    {
        publisher = null;
        signature = null;
        try
        {
            FileVersionInfo info = FileVersionInfo.GetVersionInfo(path);
            if (!string.IsNullOrWhiteSpace(info.CompanyName))
            {
                publisher = info.CompanyName.Trim();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }

        string status = WindowsNative.GetSignatureStatus(path);
        signature = status is "有效" or "未签名" or "无效" ? status : null;
    }

    private static string QuoteIfNeeded(string path) =>
        path.Contains(' ', StringComparison.Ordinal) && !path.StartsWith('"') ? "\"" + path + "\"" : path;
}

/// <summary>Minimal .lnk reader (LinkInfo local base path + StringData arguments) for Startup folder entries.</summary>
internal static class ShellLinkReader
{
    public static bool TryRead(string linkPath, out string? target, out string? arguments)
    {
        target = null;
        arguments = null;
        try
        {
            byte[] data = File.ReadAllBytes(linkPath);
            if (data.Length < 0x4C || BitConverter.ToInt32(data, 0) != 0x4C)
            {
                return false;
            }

            int flags = BitConverter.ToInt32(data, 20);
            int pos = 0x4C;
            if ((flags & 0x01) != 0)
            {
                if (pos + 2 > data.Length)
                {
                    return false;
                }

                int idListSize = BitConverter.ToUInt16(data, pos);
                pos += 2 + idListSize;
            }

            string? localBase = null;
            if ((flags & 0x02) != 0 && pos + 8 <= data.Length)
            {
                int linkInfoSize = BitConverter.ToInt32(data, pos);
                int linkInfoHeader = BitConverter.ToInt32(data, pos + 4);
                if (linkInfoSize > 0 && pos + linkInfoSize <= data.Length && linkInfoHeader >= 0x1C)
                {
                    int localBaseOffset = BitConverter.ToInt32(data, pos + 16);
                    if (localBaseOffset > 0 && localBaseOffset < linkInfoSize)
                    {
                        localBase = ReadAnsi(data, pos + localBaseOffset, pos + linkInfoSize);
                    }

                    if (linkInfoHeader >= 0x24 && linkInfoSize >= 0x24)
                    {
                        int unicodeOffset = BitConverter.ToInt32(data, pos + 28);
                        if (unicodeOffset > 0 && unicodeOffset < linkInfoSize)
                        {
                            string? unicode = ReadUnicode(data, pos + unicodeOffset, pos + linkInfoSize);
                            if (!string.IsNullOrWhiteSpace(unicode))
                            {
                                localBase = unicode;
                            }
                        }
                    }

                    pos += linkInfoSize;
                }
            }

            bool isUnicode = (flags & 0x80) != 0;
            if ((flags & 0x04) != 0)
            {
                ReadStringData(data, ref pos, isUnicode);
            }

            string? relativePath = null;
            if ((flags & 0x08) != 0)
            {
                relativePath = ReadStringData(data, ref pos, isUnicode);
            }

            if ((flags & 0x10) != 0)
            {
                ReadStringData(data, ref pos, isUnicode);
            }

            if ((flags & 0x20) != 0)
            {
                arguments = ReadStringData(data, ref pos, isUnicode);
            }

            if (string.IsNullOrWhiteSpace(localBase) && !string.IsNullOrWhiteSpace(relativePath))
            {
                string directory = Path.GetDirectoryName(linkPath) ?? string.Empty;
                localBase = Path.GetFullPath(Path.Combine(directory, relativePath));
            }

            target = localBase is null ? null : Environment.ExpandEnvironmentVariables(localBase);
            return target is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or IndexOutOfRangeException)
        {
            return false;
        }
    }

    private static string? ReadStringData(byte[] data, ref int pos, bool isUnicode)
    {
        if (pos + 2 > data.Length)
        {
            return null;
        }

        int charCount = BitConverter.ToUInt16(data, pos);
        pos += 2;
        int byteCount = isUnicode ? charCount * 2 : charCount;
        if (byteCount <= 0 || pos + byteCount > data.Length)
        {
            pos = Math.Min(data.Length, pos + Math.Max(0, byteCount));
            return null;
        }

        string value = isUnicode
            ? Encoding.Unicode.GetString(data, pos, byteCount)
            : Encoding.Latin1.GetString(data, pos, byteCount);
        pos += byteCount;
        return value;
    }

    private static string? ReadAnsi(byte[] data, int offset, int end)
    {
        int stop = offset;
        while (stop < end && data[stop] != 0)
        {
            stop++;
        }

        return stop > offset ? Encoding.Latin1.GetString(data, offset, stop - offset) : null;
    }

    private static string? ReadUnicode(byte[] data, int offset, int end)
    {
        int stop = offset;
        while (stop + 1 < end && (data[stop] != 0 || data[stop + 1] != 0))
        {
            stop += 2;
        }

        return stop > offset ? Encoding.Unicode.GetString(data, offset, stop - offset) : null;
    }
}
