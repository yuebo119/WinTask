using System;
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

    public string? ProbeOutput { get; init; }

    public int ProbeSeconds { get; init; } = 5;

    public double MainToReadyMs { get; set; }

    public int MemoryTrimCount { get; set; }

    public double LastMemoryTrimMs { get; set; }

    public UIHost? Host { get; set; }

    public RenderBackend? Renderer { get; set; }

    public AppModel? Model { get; private set; }

    public Action? ForceExit { get; set; }

    public Action<AppSettings>? SettingsChanged { get; set; }

    public void OnModelCreated(AppModel model)
    {
        Model = model;
        model.SettingsChanged = settings => SettingsChanged?.Invoke(settings);
        model.RestartElevatedAsync = async () =>
        {
            string exePath = Environment.ProcessPath ?? string.Empty;
            if (string.IsNullOrEmpty(exePath))
            {
                return;
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = true,
                Verb = "runas",
            };
            Process? process = Process.Start(startInfo);
            if (process is null)
            {
                return;
            }

            await model.SaveSettingsAsync().ConfigureAwait(false);
            ForceExit?.Invoke();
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
