using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Tasks;
using AwAUI.Graphics;
using AwAUI.UI;
using WinTask.Domain;
using WinTask.Engine;
using WinTask.Storage;
using WinTask.UI;
using WinTask.Windows;

namespace WinTask.Desktop;

/// <summary>Services and callbacks shared between the composition root and the AwAUI application instance.</summary>
public sealed class DesktopBootstrap
{
    public DesktopBootstrap(
        AppRuntime runtime,
        AppSettings settings,
        SettingsStore settingsStore,
        RollingLog log,
        WindowsPlatformServices windows)
    {
        Runtime = runtime;
        Settings = settings;
        SettingsStore = settingsStore;
        Log = log;
        Windows = windows;
    }

    public AppRuntime Runtime { get; }

    public AppSettings Settings { get; }

    public SettingsStore SettingsStore { get; }

    public RollingLog Log { get; }

    public WindowsPlatformServices Windows { get; }

    public bool StartMinimized { get; init; }

    public bool UseSoftwareRenderer { get; set; }

    public string? ProbeOutput { get; init; }

    public string? ProbeJsonOutput { get; init; }

    public string? ProbeSamplesOutput { get; init; }

    public int ProbeSeconds { get; init; } = 5;

    public ProbeTourMode ProbeTourMode { get; init; }

    public bool ProbeTour => ProbeTourMode != ProbeTourMode.None;

    public bool ProbeForceGc { get; init; } = true;

    public bool ProbeTrimOnExit { get; init; }

    public int ProbeSampleIntervalMs { get; init; } = 1000;

    public bool ProbeActive => !string.IsNullOrEmpty(ProbeOutput) || !string.IsNullOrEmpty(ProbeJsonOutput) || !string.IsNullOrEmpty(ProbeSamplesOutput);

    public ProbeSampler? ProbeSampler { get; set; }

    public Func<Task>? ProbeTrimAsync { get; set; }

    public double MainToReadyMs { get; set; }

    public int MemoryTrimCount { get; set; }

    public double LastMemoryTrimMs { get; set; }

    public bool LastTrimMeasured { get; set; }

    public double LastTrimBeforeWorkingSetMb { get; set; }

    public double LastTrimBeforePrivateMb { get; set; }

    public double LastTrimBeforePrivateWorkingSetMb { get; set; }

    public double LastTrimAfterWorkingSetMb { get; set; }

    public double LastTrimAfterPrivateMb { get; set; }

    public double LastTrimAfterPrivateWorkingSetMb { get; set; }

    public UIHost? Host { get; set; }

    public RenderBackend? Renderer { get; set; }

    public AppModel? Model { get; private set; }

    public Action? ForceExit { get; set; }

    public Action<AppSettings>? SettingsChanged { get; set; }

    public Action? PageChanged { get; set; }

    public void OnModelCreated(AppModel model)
    {
        Model = model;
        model.SettingsChanged = settings => SettingsChanged?.Invoke(settings);
        model.PageChanged = _ => PageChanged?.Invoke();
        model.RestartElevatedAsync = () =>
        {
            string exePath = Environment.ProcessPath ?? string.Empty;
            if (string.IsNullOrEmpty(exePath))
            {
                throw new InvalidOperationException("无法确定 WinTask 可执行文件路径");
            }

            // Persist before the UAC prompt: the new instance must load the same settings even if
            // the old window closes right after the elevated process is created. Save synchronously
            // so the continuation and ForceExit stay on the UI thread.
            model.SaveSettingsAsync().GetAwaiter().GetResult();
            var startInfo = new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = true,
                Verb = "runas",
                Arguments = "--elevated-restart",
            };
            Process? process;
            try
            {
                process = Process.Start(startInfo);
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                throw new OperationCanceledException("已取消管理员权限请求", ex);
            }

            if (process is null)
            {
                throw new InvalidOperationException("无法启动管理员权限实例");
            }

            process.Dispose();
            ForceExit?.Invoke();
            return Task.CompletedTask;
        };

        model.OpenLogsFolderAction = () =>
        {
            StoragePaths.EnsureLogsDirectory();
            using Process? process = Process.Start(new ProcessStartInfo
            {
                FileName = StoragePaths.LogsDirectory,
                UseShellExecute = true,
            });
            if (process is null)
            {
                throw new InvalidOperationException("Unable to open the logs folder");
            }

            return Task.CompletedTask;
        };

        model.OpenResourceMonitorAsync = () =>
        {
            using Process? process = Process.Start(new ProcessStartInfo
            {
                FileName = "resmon.exe",
                UseShellExecute = true,
            });
            if (process is null)
            {
                throw new InvalidOperationException("Unable to start resmon.exe");
            }

            return Task.CompletedTask;
        };
    }
}

/// <summary>Redacted command audit sink backed by the rolling local log.</summary>
public sealed class LoggingAuditSink : ICommandAuditLog
{
    private readonly RollingLog _log;

    public LoggingAuditSink(RollingLog log) => _log = log;

    public void Record(CommandAuditEntry entry)
    {
        _log.Info(
            "command",
            $"kind={entry.Kind} target={entry.Target?.ToString() ?? "-"} ok={entry.Success} elevated={entry.Elevated} confirmed={entry.WasConfirmed}",
            entry.ErrorCode);
    }
}
