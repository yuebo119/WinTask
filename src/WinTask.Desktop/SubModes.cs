using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using WinTask.Engine;
using WinTask.Windows;

namespace WinTask.Desktop;

/// <summary>One-shot sub-modes of the single WinTask.exe: elevated helper, launcher, CLI/updater placeholders.</summary>
internal static class SubModes
{
    public static bool TryRun(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (Has(args, "--help") || Has(args, "-h"))
        {
            PrintHelp();
            return true;
        }

        if (Has(args, "--version"))
        {
            Console.WriteLine("WinTask " + AppRuntime.DefaultVersion);
            return true;
        }

        if (Has(args, "--elevated-helper"))
        {
            exitCode = RunElevatedHelper(args);
            return true;
        }

        if (Has(args, "--cli"))
        {
            exitCode = CliRunner.Run(args);
            return true;
        }

        if (Has(args, "--sampling-probe"))
        {
            string? output = ValueAfter(args, "--sampling-probe");
            int seconds = int.TryParse(ValueAfter(args, "--sampling-probe-seconds"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedSeconds)
                ? parsedSeconds
                : 10;
            exitCode = CliRunner.RunSamplingProbe(output, seconds);
            return true;
        }

        if (Has(args, "--bluetooth-probe"))
        {
            exitCode = CliRunner.RunBluetoothProbe(ValueAfter(args, "--bluetooth-probe"));
            return true;
        }

        if (Has(args, "--file-handle-scan"))
        {
            string? target = ValueAfter(args, "--file-handle-scan");
            exitCode = string.IsNullOrWhiteSpace(target) ? 2 : WindowsFileHandleScanner.RunCli(target, Has(args, "--recursive"));
            return true;
        }

        if (Has(args, "--updater"))
        {
            string? package = ValueAfter(args, "--updater");
            string? target = ValueAfter(args, "--target");
            string? sha256 = ValueAfter(args, "--sha256");
            string? waitPidText = ValueAfter(args, "--wait-pid");
            if (string.IsNullOrWhiteSpace(package) || string.IsNullOrWhiteSpace(target) || string.IsNullOrWhiteSpace(sha256))
            {
                exitCode = 2;
                return true;
            }

            int waitPid = int.TryParse(waitPidText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) && parsed > 0
                ? parsed
                : 0;
            exitCode = UpdaterRunner.Run(package, target, sha256, waitPid);
            return true;
        }

        return false;
    }

    /// <summary>Handles `--launcher --task-manager`: high priority, self-check, fallback to native taskmgr.exe.</summary>
    public static bool TryHandleLauncher(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (!Has(args, "--launcher"))
        {
            return false;
        }

        try
        {
            Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.High;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // Priority elevation is best-effort.
        }

        if (!Has(args, "--task-manager"))
        {
            return false;
        }

        string exePath = Environment.ProcessPath ?? string.Empty;
        if (TaskManagerReplacement.IsSafeMode() || !TaskManagerReplacement.LauncherSelfCheck(exePath, requireSignature: true))
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = TaskManagerReplacement.NativeTaskManagerPath(),
                    UseShellExecute = true,
                });
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                // Nothing else to fall back to.
            }

            return true;
        }

        // Self-check passed: continue into the normal GUI (replacement window).
        return false;
    }

    private static int RunElevatedHelper(string[] args)
    {
        string? ifeo = ValueAfter(args, "--ifeo");
        if (ifeo is not null)
        {
            return WindowsTaskManagerReplacementService.RunElevatedIfeoCommand(ifeo);
        }

        string? pipe = ValueAfter(args, "--pipe");
        string? nonce = ValueAfter(args, "--nonce");
        string? request = ValueAfter(args, "--request");
        if (string.IsNullOrWhiteSpace(pipe) || string.IsNullOrWhiteSpace(nonce) || string.IsNullOrWhiteSpace(request))
        {
            return 2;
        }

        return ElevatedHelper.RunAsync(pipe, nonce, request).GetAwaiter().GetResult();
    }

    private static bool Has(string[] args, string flag)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string? ValueAfter(string[] args, string flag)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
            {
                string value = args[i + 1];
                return value.StartsWith("--", StringComparison.Ordinal) ? null : value;
            }
        }

        return null;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("WinTask " + AppRuntime.DefaultVersion);
        Console.WriteLine("  用法: WinTask [--software|--d3d] [--background]");
        Console.WriteLine("        WinTask --elevated-helper --pipe <name> --nonce <nonce> --request <id>");
        Console.WriteLine("        WinTask --elevated-helper --ifeo enable|disable");
        Console.WriteLine("        WinTask --launcher --task-manager");
        Console.WriteLine("        WinTask --updater <package> --target <exe> --sha256 <hash> [--wait-pid <pid>]");
        Console.WriteLine("        WinTask --cli <command> [options] [--json]");
    }
}
