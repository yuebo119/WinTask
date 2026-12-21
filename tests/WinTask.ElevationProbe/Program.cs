using System;
using System.Diagnostics;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows;

namespace WinTask.ElevationProbe;

/// <summary>
/// End-to-end probe for the one-shot UAC helper: runs at standard integrity, starts an elevated
/// dummy process, asks the broker to end it through UAC, and verifies the helper executed it.
/// The same executable implements the elevated helper sub-mode so PID/path/session/SID checks pass.
/// </summary>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (Has(args, "--elevated-helper"))
        {
            string? pipe = ValueAfter(args, "--pipe");
            string? nonce = ValueAfter(args, "--nonce");
            string? request = ValueAfter(args, "--request");
            if (pipe is null || nonce is null || request is null)
            {
                return 2;
            }

            return await ElevatedHelper.RunAsync(pipe, nonce, request).ConfigureAwait(false);
        }

        if (ValueAfter(args, "--sleep") is { } secondsText && int.TryParse(secondsText, out int seconds))
        {
            Thread.Sleep(TimeSpan.FromSeconds(Math.Clamp(seconds, 1, 600)));
            return 0;
        }

        return await RunProbeAsync().ConfigureAwait(false);
    }

    private static async Task<int> RunProbeAsync()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        if (principal.IsInRole(WindowsBuiltInRole.Administrator))
        {
            Console.Error.WriteLine("Run this probe from a standard (non-elevated) PowerShell session.");
            return 2;
        }

        int standardHelperExit = await ElevatedHelper.RunAsync("WinTask.Helper.probe", "nonce", "request").ConfigureAwait(false);
        Console.WriteLine($"helper-as-standard-exit={standardHelperExit} (expected 3)");
        bool helperRejectedStandard = standardHelperExit == 3;

        string exe = Environment.ProcessPath ?? throw new InvalidOperationException("Unable to resolve probe executable path.");
        Process? target = null;
        bool started = false;
        bool exited = false;
        CommandOutcome outcome = CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, "target not started", "probe");
        try
        {
            try
            {
                target = Process.Start(new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = "--sleep 120",
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden,
                });
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                Console.Error.WriteLine($"elevation-start-failed native={ex.NativeErrorCode} {ex.Message}");
                return 1;
            }

            if (target is null)
            {
                Console.Error.WriteLine("elevated target did not start");
                return 1;
            }

            started = true;
            Thread.Sleep(400);
            target.Refresh();
            uint pid = (uint)target.Id;
            long birth = target.StartTime.ToUniversalTime().ToFileTimeUtc();
            Console.WriteLine($"elevated-target pid={pid}");
            var command = new ProcessCommand
            {
                Kind = ProcessCommandKind.EndProcess,
                Target = new ProcessKey(pid, birth),
                TargetName = "elevation-probe",
                TargetIsProtected = false,
            };
            var request = new ElevatedCommandRequest(
                command,
                string.Empty,
                Guid.NewGuid().ToString("N"));
            var broker = new ElevatedPrivilegeBroker(new WindowsProcessActionService());
            outcome = await broker.RunElevatedAsync(request).ConfigureAwait(false);
            Console.WriteLine($"helper-outcome success={outcome.Success} code={outcome.ErrorCode ?? "-"} stage={outcome.Stage ?? "-"} message={outcome.Message ?? "-"}");
            exited = target.WaitForExit(5000);
            if (!exited)
            {
                try
                {
                    target.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }
            }
        }
        finally
        {
            target?.Dispose();
        }

        bool ok = helperRejectedStandard && started && outcome.Success && exited;
        Console.WriteLine($"elevation-e2e={(ok ? "PASS" : "FAIL")} started={started} outcomeOk={outcome.Success} targetExited={exited}");
        return ok ? 0 : 1;
    }

    private static bool Has(string[] args, string flag) => Array.IndexOf(args, flag) >= 0;

    private static string? ValueAfter(string[] args, string flag)
    {
        int index = Array.IndexOf(args, flag);
        if (index < 0 || index + 1 >= args.Length)
        {
            return null;
        }

        string value = args[index + 1];
        return value.StartsWith("--", StringComparison.Ordinal) ? null : value;
    }
}
