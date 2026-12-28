using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Engine;
using WinTask.Storage;
using WinTask.UI;

namespace WinTask.SettingsExitProbe;

/// <summary>
/// Test helper that changes settings through the real AppModel and SettingsStore exit-flush path
/// in its own process, so the parent test can verify persistence only after process termination.
/// </summary>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        string settingsPath = ValueAfter(args, "--settings") ?? throw new ArgumentException("--settings is required");
        int delayMs = ParseInt(ValueAfter(args, "--write-delay-ms"), 0);
        int timeoutMs = ParseInt(ValueAfter(args, "--timeout-ms"), 2000);
        int interval = ParseInt(ValueAfter(args, "--interval"), 2);
        AppTheme theme = ParseTheme(ValueAfter(args, "--theme"));
        bool flip = ValueAfter(args, "--flip") == "1";

        var store = new SettingsStore(settingsPath) { WriteDelayMs = delayMs };
        AppSettings settings = store.Load();
        var source = new EmptySnapshotSource();
        using var metadata = new ProcessMetadataService(new EmptyMetadataResolver());
        var snapshots = new SnapshotStore();
        using var sampler = new SamplingCoordinator(new SamplingSources(source), snapshots, TimeProvider.System);
        var actions = new EmptyActionService();
        var runtime = new AppRuntime
        {
            Snapshots = snapshots,
            Sampler = sampler,
            Commands = new CommandDispatcher(actions),
            Metadata = metadata,
            Hardware = new HardwareService(new EmptyHardwareSource()),
            SettingsStore = store,
            Actions = actions,
            Privilege = new EmptyPrivilegeBroker(),
            Meters = new PerformanceMeters(),
            SelfPid = 1,
        };
        var model = new AppModel(runtime, settings) { AutoSave = true };
        model.UpdateSettings(s =>
        {
            s.Appearance.Theme = flip ? (theme == AppTheme.Dark ? AppTheme.Light : AppTheme.Dark) : theme;
            s.Window.Left = 120 + interval;
            s.Window.Top = 80 + interval;
            s.Window.Width = 1100 + interval;
            s.Window.Height = 720 + interval;
            s.Refresh.ForegroundIntervalSeconds = interval;
            s.Language.Preference = flip ? LanguagePreference.SimplifiedChinese : LanguagePreference.English;
        });
        bool flushed = await model.FlushSettingsAsync(TimeSpan.FromMilliseconds(timeoutMs)).ConfigureAwait(false);
        model.Dispose();
        return flushed ? 0 : 1;
    }

    private static AppTheme ParseTheme(string? value) => value switch
    {
        "dark" => AppTheme.Dark,
        "light" => AppTheme.Light,
        _ => AppTheme.System,
    };

    private static string? ValueAfter(string[] args, string name)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    private static int ParseInt(string? value, int fallback) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : fallback;

    private sealed class EmptySnapshotSource : IProcessSnapshotSource
    {
        public ValueTask<Result<RawProcessBatch>> ReadAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<RawProcessBatch>.Failure(WinTaskErrorCodes.Unavailable, "not used", "settings-exit-probe"));
    }

    private sealed class EmptyMetadataResolver : IProcessMetadataResolver
    {
        public ValueTask<Result<ProcessMetadata>> ResolveAsync(ProcessKey key, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<ProcessMetadata>.Failure(WinTaskErrorCodes.Unavailable, "not used", "settings-exit-probe"));
    }

    private sealed class EmptyHardwareSource : IHardwareInfoSource
    {
        public ValueTask<Result<HardwareOverview>> ReadAsync(bool refresh, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<HardwareOverview>.Failure(WinTaskErrorCodes.Unavailable, "not used", "settings-exit-probe"));
    }

    private sealed class EmptyActionService : IProcessActionService
    {
        public ValueTask<CommandOutcome> ExecuteAsync(ProcessCommand command, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(CommandOutcome.Fail(WinTaskErrorCodes.NotSupported, "not used", "settings-exit-probe"));
    }

    private sealed class EmptyPrivilegeBroker : IPrivilegeBroker
    {
        public ValueTask<Result<bool>> IsElevatedAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<bool>.Success(false));

        public ValueTask<CommandOutcome> RunElevatedAsync(ElevatedCommandRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(CommandOutcome.Fail(WinTaskErrorCodes.NotSupported, "not used", "settings-exit-probe"));
    }
}
