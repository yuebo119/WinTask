using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime;
using System.Threading;
using System.Threading.Tasks;
using AwAUI;
using AwAUI.Desktop;
using AwAUI.Graphics;
using AwAUI.Imaging;
using AwAUI.Platform;
using AwAUI.Render;
using AwAUI.Scene;
using AwAUI.UI;
using WinTask.Domain;
using WinTask.Engine;
using WinTask.Storage;
using WinTask.UI;
using WinTask.Windows;
using AppTheme = WinTask.Domain.AppTheme;
using static WinTask.Desktop.Program;

namespace WinTask.Desktop;

public static class Program
{
    private static long s_startTimestamp;

    [STAThread]
    public static int Main(string[] args)
    {
        s_startTimestamp = Stopwatch.GetTimestamp();
        if (SubModes.TryRun(args, out int exitCode))
        {
            return exitCode;
        }

        if (SubModes.TryHandleLauncher(args, out exitCode))
        {
            return exitCode;
        }

        // Elevated restart hands off from the current instance to a new elevated process.
        // The old instance still holds the single-instance mutex until it closes right after
        // UAC consent, so the replacement waits briefly to take over the guard instead of
        // exiting immediately (or running without single-instance protection).
        bool elevatedRestart = Array.Exists(args, a => string.Equals(a, "--elevated-restart", StringComparison.OrdinalIgnoreCase));
        using WinTask.Windows.SingleInstanceGuard? guard = elevatedRestart
            ? AcquireElevatedRestartGuard()
            : WinTask.Windows.SingleInstanceGuard.Acquire();
        if (guard is { IsPrimary: false })
        {
            WinTask.Windows.SingleInstanceGuard.ActivateExistingWindow("WinTask");
            return 0;
        }

        bool startMinimized = Array.Exists(args, a => string.Equals(a, "--background", StringComparison.OrdinalIgnoreCase));
        return RunGui(args, startMinimized);
    }

    private static WinTask.Windows.SingleInstanceGuard? AcquireElevatedRestartGuard()
    {
        for (int attempt = 0; attempt < 100; attempt++)
        {
            WinTask.Windows.SingleInstanceGuard candidate = WinTask.Windows.SingleInstanceGuard.Acquire();
            if (candidate.IsPrimary)
            {
                return candidate;
            }

            candidate.Dispose();
            Thread.Sleep(50);
        }

        return null;
    }

    internal static double StartupElapsedMs() => Stopwatch.GetElapsedTime(s_startTimestamp).TotalMilliseconds;

    internal static Task RunOnDispatcherAsync(Action action)
    {
        var dispatcher = Reactive.CurrentThreadDispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return Task.CompletedTask;
        }

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        dispatcher.Post(() =>
        {
            try
            {
                action();
                completion.TrySetResult();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                completion.TrySetException(ex);
            }
        });
        return completion.Task;
    }

    private static string? ValueAfter(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    /// <summary>
    /// Opens and initializes local history off the UI/startup path, then swaps the initialized
    /// service into the deferred placeholder. Disposal waits for the startup attempt and tears
    /// down the recorder/service in the documented order.
    /// </summary>
    private sealed class DeferredHistoryInitializer : IDisposable
    {
        private readonly SamplingCoordinator _sampler;
        private readonly AppSettings _settings;
        private readonly IProcessLifecycleSource _lifecycleSource;
        private readonly TimeProvider _timeProvider;
        private readonly PerformanceMeters _meters;
        private readonly RollingLog _log;
        private readonly DeferredHistoryService _deferred;
        private readonly object _gate = new();
        private Task? _task;
        private HistoryRecorder? _recorder;
        private HistoryService? _service;

        public DeferredHistoryInitializer(
            SamplingCoordinator sampler,
            AppSettings settings,
            IProcessLifecycleSource lifecycleSource,
            TimeProvider timeProvider,
            PerformanceMeters meters,
            RollingLog log,
            DeferredHistoryService deferred)
        {
            _sampler = sampler;
            _settings = settings;
            _lifecycleSource = lifecycleSource;
            _timeProvider = timeProvider;
            _meters = meters;
            _log = log;
            _deferred = deferred;
        }

        public void Start()
        {
            lock (_gate)
            {
                _task ??= DedicatedAsync.RunAsync(WorkDomain.Management, Initialize);
            }
        }

        private void Initialize()
        {
            string historyDirectory = _settings.History.Directory ?? StoragePaths.HistoryDirectory;
            Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(Path.Combine(historyDirectory, "history.sqlite"));
            if (!opened.IsSuccess)
            {
                _log.Warning("history", opened.Error?.Message ?? "历史数据库打开失败", opened.Error?.Code);
                return;
            }

            SqliteHistoryStore store = opened.Value;
            store.QueryTimingObserver = milliseconds => _meters.SqliteQueryMs.Add(milliseconds);
            store.WriteTimingObserver = milliseconds => _meters.SqliteWriteMs.Add(milliseconds);
            var recorder = new HistoryRecorder(store, _settings.History, _lifecycleSource, _meters);
            recorder.Attach(_sampler);
            var service = new HistoryService(store, recorder, _settings.History, _timeProvider, meters: _meters);
            lock (_gate)
            {
                _recorder = recorder;
                _service = service;
            }

            _deferred.SetInner(service);
            WinTaskApp.Bootstrap?.Model?.OnHistoryServiceReady();
        }

        public void Dispose()
        {
            Task? task;
            lock (_gate)
            {
                task = _task;
            }

            if (task is not null)
            {
                try
                {
                    task.Wait(TimeSpan.FromSeconds(5));
                }
                catch (Exception ex) when (ex is AggregateException or TimeoutException)
                {
                    // Best-effort shutdown wait for the background open.
                }
            }

            HistoryRecorder? recorder;
            HistoryService? service;
            lock (_gate)
            {
                recorder = _recorder;
                service = _service;
                _recorder = null;
                _service = null;
            }

            recorder?.Dispose();
            if (service is not null)
            {
                try
                {
                    service.DisposeAsync().AsTask().GetAwaiter().GetResult();
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _log.Warning("history", "关闭历史存储失败", "E_HISTORY_CLOSE");
                }
            }
        }
    }

    private static int RunGui(string[] args, bool startMinimized)
    {
        StoragePaths.EnsureRootDirectory();
        LocalDataSecurity.EnsureUserOnlyDirectory(StoragePaths.RootDirectory);
        LocalDataSecurity.EnsureUserOnlyDirectory(StoragePaths.LogsDirectory);

        var log = new RollingLog();
        LocalDataCleanupResult RunCleanup(CleanupSettings cleanupSettings)
        {
            LocalDataCleanupResult result = LocalDataCleanup.Run(cleanupSettings);
            if (result.TempFilesRemoved > 0 || result.NativeVersionsRemoved > 0)
            {
                log.Info(
                    "cleanup",
                    "已清理过期临时文件 " + result.TempFilesRemoved.ToString(CultureInfo.InvariantCulture)
                    + " 个、旧原生库目录 " + result.NativeVersionsRemoved.ToString(CultureInfo.InvariantCulture) + " 个");
            }

            return result;
        }

        var settingsStore = new SettingsStore();
        AppSettings settings = settingsStore.Load();
        if (settingsStore.LastLoadUsedCorruptFallback)
        {
            log.Warning("settings", "settings.json 损坏或版本不兼容，已回退默认值", WinTaskErrorCodes.SettingsCorrupt);
        }

        log.Info("app", "WinTask 启动");

        TimeProvider timeProvider = TimeProvider.System;
        var store = new SnapshotStore();
        var meters = new PerformanceMeters();
        var windows = new WindowsPlatformServices(timeProvider, store);
        var metadata = new ProcessMetadataService(windows.MetadataResolver, timeProvider: timeProvider);
        var sampler = new SamplingCoordinator(
            new SamplingSources(
                windows.SnapshotSource,
                windows.GpuSource,
                windows.DiskSource,
                windows.NetworkSource,
                windows.EtwNetworkSource,
                windows.BatterySource,
                windows.WorkUnitSource,
                windows.BluetoothSource),
            store,
            timeProvider,
            new SamplingOptions
            {
                ForegroundIntervalSeconds = settings.Refresh.ForegroundIntervalSeconds,
                BackgroundIntervalSeconds = settings.Startup.BackgroundIntervalSeconds,
                SourceBudgetMs = 2000,
                PoolCapacity = 4,
            },
            meters: meters,
            metadata: metadata);
        var audit = new LoggingAuditSink(log);
        var dispatcher = new CommandDispatcher(windows.ActionService, windows.PrivilegeBroker, audit, timeProvider);
        var hardware = new HardwareService(windows.HardwareInfoSource);

        // Opening/migrating the SQLite history store (WAL checkpoint, schema validation) can take
        // noticeable time on cold disks; show the UI first and open history on a background task.
        var deferredHistory = new DeferredHistoryService();
        var historyInit = new DeferredHistoryInitializer(
            sampler,
            settings,
            windows.ProcessLifecycleSource,
            timeProvider,
            meters,
            log,
            deferredHistory);

        var ruleService = new RuleService(
            new JsonRuleStore(),
            windows.ActionService,
            store,
            timeProvider,
            dispatcher,
            (uint)Environment.ProcessId);
        var diagnosisService = new DiagnosisService(store, deferredHistory, windows.WaitChainProbe, settings.History, timeProvider);
        var startupImpactService = new StartupImpactService(windows.StartupStore, deferredHistory, timeProvider);

        using var cts = new CancellationTokenSource();
        var runtime = new AppRuntime
        {
            Snapshots = store,
            Sampler = sampler,
            Commands = dispatcher,
            Metadata = metadata,
            Icons = windows.IconSource,
            BluetoothSource = windows.BluetoothSource,
            Hardware = hardware,
            SettingsStore = settingsStore,
            Actions = windows.ActionService,
            Privilege = windows.PrivilegeBroker,
            Meters = meters,
            TaskManagerReplacement = new WindowsTaskManagerReplacementService(),
            Autostart = new WindowsAutostartService(),
            Updates = new WindowsUpdateCoordinator(AppRuntime.DefaultGitHubUrl),
            LocalDataCleanup = RunCleanup,
            Services = windows.ServiceStore,
            Startup = windows.StartupStore,
            Connections = windows.ConnectionStore,
            FileOccupancy = windows.FileOccupancyProbe,
            Windows = windows.WindowService,
            ProcessAdvanced = windows.AdvancedProcessService,
            History = deferredHistory,
            OpenHistoryCopy = dbPath =>
            {
                Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpenReadOnly(dbPath);
                if (!opened.IsSuccess)
                {
                    return ValueTask.FromResult(Result<IHistoryService>.Failure(
                        opened.Error?.Code ?? WinTaskErrorCodes.HistoryUnavailable,
                        opened.Error?.Message ?? "无法打开导入的历史副本",
                        "history-copy"));
                }

                IHistoryService copy = new HistoryService(opened.Value, null, settings.History, timeProvider, startMaintenance: false);
                return ValueTask.FromResult(Result<IHistoryService>.Success(copy));
            },
            Diagnosis = diagnosisService,
            WaitChain = windows.WaitChainProbe,
            Signatures = windows.SignatureService,
            Rules = ruleService,
            StartupImpact = startupImpactService,
            ProcessDiagnostics = windows.ProcessDiagnosticsService,
            TimeProvider = timeProvider,
            SelfPid = (uint)Environment.ProcessId,
            IsElevated = windows.IsElevated,
            GitHubUrl = AppRuntime.DefaultGitHubUrl,
            StoppingToken = cts.Token,
        };

        var samplerThread = new Thread(() =>
        {
            try
            {
                sampler.RunAsync(cts.Token).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                // Normal shutdown.
            }
            catch (Exception ex)
            {
                log.Error("sampler", ex.GetType().Name);
            }
        })
        {
            IsBackground = true,
            Name = "WinTask-Sampler",
            Priority = ThreadPriority.Normal,
        };
        samplerThread.Start();

        async Task ApplyRulesAtStartupAsync()
        {
            try
            {
                await ruleService.LoadAsync(cts.Token).ConfigureAwait(false);
                await Task.Delay(2500, cts.Token).ConfigureAwait(false);
                await ruleService.ApplyAtStartupAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Normal shutdown.
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                log.Warning("rules", "启动时应用规则失败", "E_RULES_STARTUP");
            }
        }

        _ = ApplyRulesAtStartupAsync();
        historyInit.Start();

        DesktopProbeOptions probeOptions = DesktopProbeOptions.Parse(args);

        WinTaskApp.Bootstrap = new DesktopBootstrap(runtime, settings, settingsStore, log, windows)
        {
            StartMinimized = startMinimized,
            ProbeOutput = probeOptions.OutputPath,
            ProbeJsonOutput = probeOptions.JsonPath,
            ProbeSamplesOutput = probeOptions.SamplesPath,
            ProbeSeconds = probeOptions.Seconds,
            ProbeTourMode = probeOptions.TourMode,
            ProbeForceGc = probeOptions.ForceGc,
            ProbeTrimOnExit = probeOptions.TrimOnExit,
            ProbeSampleIntervalMs = probeOptions.SampleIntervalMs,
        };

        try
        {
            AwAppBuilder builder = AwAppBuilder.Create();
            string? rendererEnv = Environment.GetEnvironmentVariable("AWAUI_RENDERER");
            bool softwareRequested = Array.Exists(args, a => string.Equals(a, "--software", StringComparison.OrdinalIgnoreCase))
                || string.Equals(rendererEnv, "software", StringComparison.OrdinalIgnoreCase);
            bool d3dRequested = Array.Exists(args, a => string.Equals(a, "--d3d", StringComparison.OrdinalIgnoreCase))
                || string.Equals(rendererEnv, "d3d", StringComparison.OrdinalIgnoreCase)
                || string.Equals(rendererEnv, "d3d11", StringComparison.OrdinalIgnoreCase)
                || string.Equals(rendererEnv, "gpu", StringComparison.OrdinalIgnoreCase)
                || string.Equals(rendererEnv, "hardware", StringComparison.OrdinalIgnoreCase);
            if (softwareRequested || !d3dRequested)
            {
                // ADR-0063: default to the single-thread software renderer; it lowers 60 s steady-state
                // WS/private commit substantially and keeps UI tick low. --d3d / AWAUI_RENDERER=d3d
                // preserves the real Direct3D 11 validation path.
                builder.UseRenderer(new SoftwareRenderBackend { RasterThreads = 1 });
                if (WinTaskApp.Bootstrap is { } softwareBootstrap)
                {
                    softwareBootstrap.UseSoftwareRenderer = true;
                }
            }

            builder.UseRenderCacheOptions(options =>
            {
                options.MaxGlyphCacheBytes = 2L * 1024 * 1024;
                options.MaxRasterImageCacheBytes = 4L * 1024 * 1024;
                options.MaxGradientRowCacheBytes = 4L * 1024 * 1024;
                options.MaxGpuResourceBytes = 16L * 1024 * 1024;
                options.MaxGpuImageCacheBytes = 8L * 1024 * 1024;
                options.MaxGpuLayerCacheBytes = 8L * 1024 * 1024;
            });
            builder.UseTextEngine(TextEngineFactory.Create());

            return builder
                .ConfigureHost((host, context) =>
                {
                    if (WinTaskApp.Bootstrap is { } hostBootstrap)
                    {
                        hostBootstrap.Host = host;
                        hostBootstrap.Renderer = context.Renderer;
                        long lastFrameTimestamp = 0;
                        host.FrameCompleted += completed =>
                        {
                            long now = Stopwatch.GetTimestamp();
                            AwAUI.UI.FrameTimings timings = completed.Pipeline.LastTimings;
                            PerformanceMeters meters = hostBootstrap.Runtime.Meters;
                            meters.UiLayoutMs.Add(timings.LayoutMs);
                            meters.UiPaintMs.Add(timings.PaintMs);
                            meters.RecordFramePresented(
                                lastFrameTimestamp == 0 ? 0d : Stopwatch.GetElapsedTime(lastFrameTimestamp, now).TotalMilliseconds);
                            lastFrameTimestamp = now;
                        };
                        if (hostBootstrap.ProbeTrimOnExit)
                        {
                            hostBootstrap.ProbeTrimAsync = () => RunOnDispatcherAsync(
                                () => DesktopProbe.MeasureTrim(hostBootstrap, () => host.TrimMemory(aggressive: true)));
                        }
                    }
                })
                .Run<WinTaskApp>(args);
        }
        finally
        {
            cts.Cancel();
            try
            {
                if (settings.Cleanup.Trigger is CleanupTrigger.OnExit or CleanupTrigger.OnStartupAndExit)
                {
                    RunCleanup(settings.Cleanup);
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                log.Warning("cleanup", "退出清理失败", "E_CLEANUP");
            }

            try
            {
                Task flush = settingsStore.FlushAsync();
                if (!flush.Wait(TimeSpan.FromSeconds(2)))
                {
                    log.Warning("settings", "退出设置刷新超时");
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                log.Warning("settings", "退出设置刷新失败: " + ex.GetType().Name);
            }

            sampler.Dispose();
            historyInit.Dispose();

            windows.Dispose();
            log.Info("app", "WinTask 退出");
        }
    }
}

public sealed class WinTaskApp : Application
{
    private Window? _mainWindow;
    private WindowsTrayIcon? _tray;
    private GlobalHotKeyRegistration? _hotkey;
    private Bitmap? _icon;
    private Bitmap? _trayIcon;
    private Bitmap? _trayDynamicIcon;
    private Timer? _trayTimer;
    private Timer? _monitorTimer;
    private WindowsMonitorOverlay? _desktopMonitor;
    private WindowsMonitorOverlay? _taskbarMonitor;
    private McpPipeServer? _mcpServer;
    private string? _mcpPipeName;
    private int _trayIconCpu = -1;
    private bool _trayIconDark;
    private bool _forceExit;
    private Task? _exitSaveTask;
    private Timer? _memoryTrimTimer;
    private Timer? _activeTrimTimer;
    private Timer? _pageReclaimTimer;
    private readonly MemoryReclaimPolicy _reclaimPolicy = CreateReclaimPolicy();
    private int _memoryTrimPending;
    private long _lastTrimAllocatedBytes;
    private Timer? _startupCleanupTimer;
    private Timer? _periodicCleanupTimer;
    private Timer? _updateCheckTimer;
    private int _cleanupRunning;
    private long _lastPeriodicCleanupUtcTicks;
    private volatile bool _windowClosed;

    public static DesktopBootstrap? Bootstrap { get; set; }

    protected override Node? CreateMainView()
    {
        DesktopBootstrap bootstrap = Bootstrap ?? throw new InvalidOperationException("WinTask bootstrap is not initialized.");
        return new ShellPage
        {
            Runtime = bootstrap.Runtime,
            Settings = bootstrap.Settings,
            AutoRefresh = true,
            OnModelCreated = bootstrap.OnModelCreated,
            ExitHandler = () =>
            {
                _forceExit = true;
                _mainWindow?.Close();
            },
            RequestNativeRedraw = () =>
            {
                if (bootstrap.UseSoftwareRenderer
                    && _mainWindow is { IsVisible: true } window
                    && window.WindowState != WindowState.Minimized
                    && window.TryGetPlatformHandle() is { IsValid: true } handle)
                {
                    WindowsWindowRedraw.Request(handle.Handle);
                }
            },
        };
    }

    protected override void ConfigureMainWindow(WindowOptions options)
    {
        DesktopBootstrap bootstrap = Bootstrap ?? throw new InvalidOperationException("WinTask bootstrap is not initialized.");
        _icon ??= LoadBitmap("WinTask.Desktop.wintask-icon.png");
        double width = bootstrap.Settings.Window.Width is { } savedWidth
            ? ResizeConstraints.WindowWidthOrDefault(savedWidth)
            : ResizeConstraints.WindowDefaultWidth;
        double height = bootstrap.Settings.Window.Height is { } savedHeight
            ? ResizeConstraints.WindowHeightOrDefault(savedHeight)
            : ResizeConstraints.WindowDefaultHeight;
        options.Title = "WinTask";
        options.Size = new Size((float)width, (float)height);
        options.MinWidth = ResizeConstraints.WindowMinWidth;
        options.MinHeight = ResizeConstraints.WindowMinHeight;
        // Win11 uses Mica; Win10 falls back to a plain themed surface (no backdrop layer).
        options.Backdrop = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)
            ? WindowBackdrop.Mica
            : WindowBackdrop.None;
        // Borderless WS_POPUP window: native caption buttons can never appear above our
        // self-drawn title bar. The shell drives custom title drag/double-click handling and
        // the edge hit zones drive BeginDragResize for borderless resizing.
        options.Decorations = WindowDecorations.None;
        options.CornerPreference = WindowCornerPreference.RoundSmall;
        options.Resizable = true;
        options.Icon = _icon;
        options.Topmost = bootstrap.Settings.Startup.AlwaysOnTop;
        if (bootstrap.Settings.Window.Left is { } left && bootstrap.Settings.Window.Top is { } top)
        {
            options.Position = new Point((float)left, (float)top);
        }

        if (bootstrap.Settings.Window.Maximized)
        {
            options.State = WindowState.Maximized;
        }
        else if (bootstrap.StartMinimized)
        {
            options.State = WindowState.Minimized;
        }
    }

    public override void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted();
        DesktopBootstrap bootstrap = Bootstrap ?? throw new InvalidOperationException("WinTask bootstrap is not initialized.");
        if (Lifetime is DesktopApplicationLifetime desktop && desktop.MainWindow is { } window)
        {
            _mainWindow = window;
            bootstrap.ForceExit = () =>
            {
                _forceExit = true;
                window.Close();
            };
            window.Closing += () =>
            {
                // An updater launch/install is in flight: block ordinary window close so the
                // hand-off is not interrupted; RequestExit sets _forceExit once the updater starts.
                if (!_forceExit && bootstrap.Model?.IsUpdateInstalling == true)
                {
                    return false;
                }

                if (!_forceExit
                    && bootstrap.Settings.Startup.CloseBehavior == CloseBehavior.MinimizeToTray
                    && bootstrap.Settings.Components.TrayIconEnabled
                    && _tray is not null)
                {
                    window.Hide();
                    UpdateSamplingForeground(window, bootstrap);
                    return false;
                }

                return true;
            };
            window.Closed += OnWindowClosed;
            window.Opened += _ =>
            {
                if (window.TryGetPlatformHandle() is { IsValid: true } handle)
                {
                    WindowsWindowCorners.Apply(handle.Handle);
                    WindowsWindowBehavior.Apply(handle.Handle);
                }
            };
            window.StateChanged += _ =>
            {
                UpdateSamplingForeground(window, bootstrap);
                if (window.WindowState == WindowState.Minimized)
                {
                    ScheduleIdleTrim(window, bootstrap, 1000, onlyWhenInactive: true);
                }
            };
            window.Activated += _ => UpdateSamplingForeground(window, bootstrap);
            window.Deactivated += _ =>
            {
                UpdateSamplingForeground(window, bootstrap);
                ScheduleIdleTrim(window, bootstrap, 1500, onlyWhenInactive: true);
            };
            SyncTray(window, bootstrap, bootstrap.Settings);
            SyncMonitors(bootstrap, bootstrap.Settings);
            SyncMcp(bootstrap, bootstrap.Settings);
            SyncHotKey(window, bootstrap, bootstrap.Settings);
            bootstrap.SettingsChanged = settings => ApplyRuntimeSettings(window, bootstrap, settings);
            // Never run a blocking full GC for an active foreground window: trimming is limited to
            // minimized/inactive windows and conditional memory-pressure checks. Leaving the
            // performance/history pages also schedules a controlled reclaim (AOT-M-02).
            bootstrap.PageChanged = (previous, page) =>
            {
                if (IsHeavyMemoryPage(previous) && !IsHeavyMemoryPage(page))
                {
                    SchedulePageLeaveReclaim(window, bootstrap, 3000);
                }

                ScheduleIdleTrim(window, bootstrap, 2200, onlyWhenInactive: true);
            };
            UpdateSamplingForeground(window, bootstrap);
            ScheduleIdleTrim(window, bootstrap, 2000, onlyWhenInactive: true);
            StartActiveTrimMonitor(window, bootstrap);
            StartCleanupScheduler(bootstrap);
            ScheduleStartupUpdateCheck(bootstrap);
            bootstrap.MainToReadyMs = Program.StartupElapsedMs();
            if (bootstrap.ProbeActive)
            {
                window.Activate();
                bootstrap.Runtime.Sampler.SetForeground(true);
                if (!string.IsNullOrEmpty(bootstrap.ProbeSamplesOutput))
                {
                    bootstrap.ProbeSampler = new ProbeSampler(bootstrap.ProbeSamplesOutput, bootstrap.ProbeSampleIntervalMs);
                    bootstrap.ProbeSampler.Start();
                }

                if (bootstrap.ProbeTour)
                {
                    StartProbeTour(bootstrap);
                }

                StartProbeExit(bootstrap);
            }
        }
    }

    private void StartActiveTrimMonitor(Window window, DesktopBootstrap bootstrap)
    {
        _lastTrimAllocatedBytes = GC.GetTotalAllocatedBytes(precise: false);
        _activeTrimTimer?.Dispose();
        _activeTrimTimer = new Timer(_ =>
        {
            if (_windowClosed || Volatile.Read(ref _memoryTrimPending) == 1)
            {
                return;
            }

            // Active windows never trigger a blocking GC based on accumulated allocation; only a
            // minimized/hidden window may release caches/GC under memory pressure.
            if (window.IsVisible && window.WindowState != WindowState.Minimized && window.IsActive)
            {
                return;
            }

            long allocated = GC.GetTotalAllocatedBytes(precise: false);
            long sinceTrim = allocated - Volatile.Read(ref _lastTrimAllocatedBytes);
            if (sinceTrim >= 28L * 1024 * 1024 || _reclaimPolicy.IsReclaimDue(Environment.TickCount64, allocated))
            {
                ScheduleIdleTrim(window, bootstrap, 0, onlyWhenInactive: true);
            }
        }, null, 15000, 15000);
    }

    private static MemoryReclaimPolicy CreateReclaimPolicy()
    {
        var policy = new MemoryReclaimPolicy
        {
            Mode = MemoryReclaimPolicy.ParseMode(Environment.GetEnvironmentVariable("WT_MEMORY_RECLAIM")),
        };
        policy.ResetBaseline(Environment.TickCount64, GC.GetTotalAllocatedBytes(precise: false));
        return policy;
    }

    private static bool IsHeavyMemoryPage(AppPage page) => page is AppPage.Performance or AppPage.History;

    private void StartCleanupScheduler(DesktopBootstrap bootstrap)
    {
        _lastPeriodicCleanupUtcTicks = DateTime.UtcNow.Ticks;
        CleanupSettings initial = bootstrap.Settings.Cleanup;
        if (initial.Trigger is CleanupTrigger.OnStartup or CleanupTrigger.OnStartupAndExit)
        {
            _startupCleanupTimer?.Dispose();
            _startupCleanupTimer = new Timer(_ =>
            {
                _startupCleanupTimer?.Dispose();
                _startupCleanupTimer = null;
                if (_windowClosed)
                {
                    return;
                }

                CleanupSettings current = bootstrap.Settings.Cleanup;
                if (current.Trigger is CleanupTrigger.OnStartup or CleanupTrigger.OnStartupAndExit)
                {
                    RunCleanupInBackground(bootstrap, current);
                }
            }, null, 1500, Timeout.Infinite);
        }

        _periodicCleanupTimer?.Dispose();
        _periodicCleanupTimer = new Timer(_ =>
        {
            if (_windowClosed || Volatile.Read(ref _cleanupRunning) == 1)
            {
                return;
            }

            CleanupSettings current = bootstrap.Settings.Cleanup;
            if (current.Trigger != CleanupTrigger.Periodic)
            {
                return;
            }

            DateTime now = DateTime.UtcNow;
            if (now.Ticks - Volatile.Read(ref _lastPeriodicCleanupUtcTicks) < TimeSpan.FromHours(current.PeriodicIntervalHours).Ticks)
            {
                return;
            }

            Volatile.Write(ref _lastPeriodicCleanupUtcTicks, now.Ticks);
            RunCleanupInBackground(bootstrap, current);
        }, null, 15000, 15000);
    }

    private void RunCleanupInBackground(DesktopBootstrap bootstrap, CleanupSettings cleanup)
    {
        if (Interlocked.Exchange(ref _cleanupRunning, 1) == 1)
        {
            return;
        }

        var snapshot = new CleanupSettings
        {
            Trigger = cleanup.Trigger,
            StaleTempMinutes = cleanup.StaleTempMinutes,
            PeriodicIntervalHours = cleanup.PeriodicIntervalHours,
            RemoveOldNativeVersions = cleanup.RemoveOldNativeVersions,
        };
        _ = RunCleanupCoreAsync(bootstrap, snapshot);
    }

    private async Task RunCleanupCoreAsync(DesktopBootstrap bootstrap, CleanupSettings snapshot)
    {
        try
        {
            if (bootstrap.Runtime.LocalDataCleanup is { } cleanup)
            {
                await DedicatedAsync.RunAsync(WorkDomain.Management, () => cleanup(snapshot)).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            bootstrap.Log.Warning("cleanup", "后台清理失败", "E_CLEANUP");
        }
        finally
        {
            Interlocked.Exchange(ref _cleanupRunning, 0);
        }
    }

    private void ScheduleStartupUpdateCheck(DesktopBootstrap bootstrap)
    {
        _updateCheckTimer?.Dispose();
        _updateCheckTimer = null;
        if (bootstrap.ProbeActive || !bootstrap.Settings.Update.CheckOnStartup)
        {
            return;
        }

        int delaySeconds = Math.Clamp(bootstrap.Settings.Update.StartupCheckDelaySeconds, 5, 60);
        _updateCheckTimer = new Timer(_ =>
        {
            _updateCheckTimer?.Dispose();
            _updateCheckTimer = null;
            if (_windowClosed || !bootstrap.Settings.Update.CheckOnStartup)
            {
                return;
            }

            void Start()
            {
                if (!_windowClosed && bootstrap.Settings.Update.CheckOnStartup && bootstrap.Model is { } model)
                {
                    _ = model.CheckForUpdatesOnStartupAsync();
                }
            }

            var dispatcher = Reactive.CurrentThreadDispatcher;
            if (dispatcher is null || dispatcher.CheckAccess())
            {
                Start();
            }
            else
            {
                dispatcher.Post(Start);
            }
        }, null, delaySeconds * 1000, Timeout.Infinite);
    }

    private void ScheduleIdleTrim(Window window, DesktopBootstrap bootstrap, int delayMs, bool onlyWhenInactive)
    {
        if (_windowClosed || Interlocked.Exchange(ref _memoryTrimPending, 1) == 1)
        {
            return;
        }

        _memoryTrimTimer?.Dispose();
        _memoryTrimTimer = new Timer(_ =>
        {
            _memoryTrimTimer?.Dispose();
            _memoryTrimTimer = null;
            UIHost? host = bootstrap.Host;
            if (_windowClosed || host?.Dispatcher is not { } dispatcher)
            {
                Interlocked.Exchange(ref _memoryTrimPending, 0);
                return;
            }

            void Apply()
            {
                try
                {
                    if (!_windowClosed && (!onlyWhenInactive || !window.IsActive))
                    {
                        ApplyIdleTrim(window, host, bootstrap);
                    }
                }
                catch (Exception)
                {
                    // Memory trimming is best-effort and must never affect the UI.
                }
                finally
                {
                    Interlocked.Exchange(ref _memoryTrimPending, 0);
                }
            }

            if (dispatcher.CheckAccess())
            {
                Apply();
            }
            else
            {
                dispatcher.Post(Apply);
            }
        }, null, delayMs, Timeout.Infinite);
    }

    private void ApplyIdleTrim(Window window, UIHost host, DesktopBootstrap bootstrap)
    {
        // Release render/binding caches only; blocking full GC and finalizer waits on the UI
        // dispatcher are deliberately not performed (E01). The controlled reclaim below runs its
        // GC on a dedicated background thread and only uses a blocking compacting collection when
        // the window is inactive/minimized/hidden.
        DesktopProbe.MeasureTrim(bootstrap, () => host.TrimMemory(aggressive: true));
        _lastTrimAllocatedBytes = GC.GetTotalAllocatedBytes(precise: false);
        ApplyMemoryReclaim(window, host, bootstrap, MemoryReclaimReason.IdleInactive, trimAlreadyDone: true);
    }

    private void SchedulePageLeaveReclaim(Window window, DesktopBootstrap bootstrap, int delayMs)
    {
        if (_windowClosed)
        {
            return;
        }

        _pageReclaimTimer?.Dispose();
        _pageReclaimTimer = new Timer(_ =>
        {
            _pageReclaimTimer?.Dispose();
            _pageReclaimTimer = null;
            UIHost? host = bootstrap.Host;
            if (_windowClosed || host?.Dispatcher is not { } dispatcher)
            {
                return;
            }

            void Apply()
            {
                try
                {
                    if (!_windowClosed)
                    {
                        ApplyMemoryReclaim(window, host, bootstrap, MemoryReclaimReason.PageLeft, trimAlreadyDone: false);
                    }
                }
                catch (Exception)
                {
                    // Memory reclaim is best-effort and must never affect the UI.
                }
            }

            if (dispatcher.CheckAccess())
            {
                Apply();
            }
            else
            {
                dispatcher.Post(Apply);
            }
        }, null, delayMs, Timeout.Infinite);
    }

    private void ApplyMemoryReclaim(
        Window window,
        UIHost host,
        DesktopBootstrap bootstrap,
        MemoryReclaimReason reason,
        bool trimAlreadyDone)
    {
        if (_windowClosed)
        {
            return;
        }

        AppModel? model = bootstrap.Model;
        if (model is null)
        {
            return;
        }

        UiState ui = model.Ui.Peek();
        bool blocked = _forceExit
            || model.IsUpdateInstalling
            || ui.SettingsOpen
            || ui.PaletteOpen
            || ui.AppMenuOpen
            || ui.ClassicMenu is not null
            || ui.ContextMenu is not null
            || ui.Confirm is not null
            || ui.ActionConfirm is not null
            || ui.ShortcutsOpen
            || ui.NewTaskOpen
            || ui.LegalDocument is not null;
        bool active = window.IsVisible && window.WindowState != WindowState.Minimized && window.IsActive;
        long allocated = GC.GetTotalAllocatedBytes(precise: false);
        MemoryReclaimDecision decision = _reclaimPolicy.TryAcquire(Environment.TickCount64, allocated, reason, blocked, active);
        if (!decision.ShouldReclaim)
        {
            return;
        }

        if (!trimAlreadyDone)
        {
            try
            {
                DesktopProbe.MeasureTrim(bootstrap, () => host.TrimMemory(aggressive: true));
                _lastTrimAllocatedBytes = GC.GetTotalAllocatedBytes(precise: false);
            }
            catch (Exception)
            {
                // Release render caches best-effort; the collection step still proceeds.
            }
        }

        StartMemoryReclaimCollection(bootstrap, decision);
    }

    private void StartMemoryReclaimCollection(DesktopBootstrap bootstrap, MemoryReclaimDecision decision)
    {
        var thread = new Thread(() => ExecuteMemoryReclaimCollection(bootstrap, decision))
        {
            IsBackground = true,
            Name = "WinTask.MemoryReclaim",
        };
        thread.Start();
    }

    private void ExecuteMemoryReclaimCollection(DesktopBootstrap bootstrap, MemoryReclaimDecision decision)
    {
        GCMemoryInfo before = GC.GetGCMemoryInfo();
        long heapBefore = GC.GetTotalMemory(false);
        long allocatedBefore = GC.GetTotalAllocatedBytes(precise: false);
        int gen2Before = GC.CollectionCount(2);
        long started = Stopwatch.GetTimestamp();
        try
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            switch (decision.Action)
            {
                case MemoryReclaimAction.BackgroundNonBlocking:
                    GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: false, compacting: true);
                    break;
                case MemoryReclaimAction.CompactingBlocking:
                    GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
                    break;
                case MemoryReclaimAction.AggressiveCompacting:
                    GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                    break;
                default:
                    return;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            try
            {
                bootstrap.Log.Warning("memory", "内存回收失败: " + ex.GetType().Name);
            }
            catch (Exception)
            {
            }
        }

        double elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        GCMemoryInfo after = GC.GetGCMemoryInfo();
        long heapAfter = GC.GetTotalMemory(false);
        long allocatedAfter = GC.GetTotalAllocatedBytes(precise: false);
        int gen2After = GC.CollectionCount(2);
        const double Mb = 1024d * 1024d;
        bootstrap.RecordMemoryReclaim(new MemoryReclaimDiagnostics(
            0,
            _reclaimPolicy.Mode,
            decision.Action,
            decision.Reason,
            elapsedMs,
            before.TotalCommittedBytes / Mb,
            after.TotalCommittedBytes / Mb,
            heapBefore / Mb,
            heapAfter / Mb,
            before.FragmentedBytes / Mb,
            after.FragmentedBytes / Mb,
            LohBytes(before) / Mb,
            LohBytes(after) / Mb,
            allocatedBefore / Mb,
            allocatedAfter / Mb,
            gen2Before,
            gen2After));
    }

    private static long LohBytes(GCMemoryInfo info) =>
        info.GenerationInfo.Length > 3 ? info.GenerationInfo[3].SizeAfterBytes : 0;

    private void StartProbeTour(DesktopBootstrap bootstrap) => _ = RunProbeTourAsync(bootstrap);

    private static async Task RunProbeTourAsync(DesktopBootstrap bootstrap)
    {
        for (int i = 0; i < 100 && bootstrap.Model is null; i++)
        {
            await Task.Delay(100).ConfigureAwait(false);
        }

        if (bootstrap.Model is not { } model)
        {
            return;
        }

        model.AutoSave = false;
        await Task.Delay(2500).ConfigureAwait(false);
        if (bootstrap.ProbeTourMode == ProbeTourMode.PerformanceReturn)
        {
            // P0 scenario: visit the performance page, return to processes, then stay idle so
            // the report captures the post-leave reclaim state (use --probe-seconds 24).
            await RunOnDispatcherAsync(() => model.SetPage(AppPage.Performance)).ConfigureAwait(false);
            await Task.Delay(5000).ConfigureAwait(false);
            await RunOnDispatcherAsync(() => model.SetPage(AppPage.Processes)).ConfigureAwait(false);
            return;
        }

        if (bootstrap.ProbeTourMode == ProbeTourMode.Basic)
        {
            (AppPage Page, int WaitMs)[] steps =
            [
                (AppPage.Performance, 5000),
                (AppPage.Services, 4500),
                (AppPage.Startup, 3500),
                (AppPage.Connections, 4500),
                (AppPage.History, 4500),
                (AppPage.Processes, 3000),
            ];
            foreach ((AppPage page, int waitMs) in steps)
            {
                await RunOnDispatcherAsync(() => model.SetPage(page)).ConfigureAwait(false);
                await Task.Delay(waitMs).ConfigureAwait(false);
            }

            return;
        }

        if (bootstrap.ProbeTourMode == ProbeTourMode.Cycle)
        {
            // Repeatedly enter and leave the history/performance pages to exercise page-payload
            // release, reload and cache churn for M3/M4 without blocking the UI thread.
            (AppPage Page, int WaitMs)[] cycle =
            [
                (AppPage.History, 2500),
                (AppPage.Performance, 1200),
                (AppPage.Processes, 800),
                (AppPage.History, 2500),
                (AppPage.Processes, 1200),
            ];
            await RunOnDispatcherAsync(() => model.SetPage(AppPage.Processes)).ConfigureAwait(false);
            await Task.Delay(1500).ConfigureAwait(false);
            for (int round = 0; round < 3; round++)
            {
                foreach ((AppPage page, int waitMs) in cycle)
                {
                    await RunOnDispatcherAsync(() => model.SetPage(page)).ConfigureAwait(false);
                    await Task.Delay(waitMs).ConfigureAwait(false);
                }
            }

            return;
        }

        // Full tour: processes + hover + detail + palette, management pages, history compare/replay,
        // settings categories, then back to processes. Every step is individually bounded so a
        // slow or unavailable subsystem still leaves a reproducible tour record.
        ProcessRowView detailRow = default;
        ProcessKey hoverKey = default;
        bool hasDetail = false;
        await RunOnDispatcherAsync(() => model.SetPage(AppPage.Processes)).ConfigureAwait(false);
        await Task.Delay(2000).ConfigureAwait(false);
        await RunOnDispatcherAsync(() =>
        {
            ProcessViewRow[] rows = model.BuildViewRows();
            for (int i = 0; i < rows.Length; i++)
            {
                if (rows[i].IsProcess)
                {
                    detailRow = rows[i].Row;
                    hoverKey = rows[i].Key;
                    hasDetail = true;
                    model.RowHoverEnter(hoverKey);
                    break;
                }
            }
        }).ConfigureAwait(false);
        await Task.Delay(1500).ConfigureAwait(false);
        await RunOnDispatcherAsync(() =>
        {
            if (hasDetail)
            {
                model.RowHoverLeave(hoverKey);
                model.OpenDetail(detailRow);
            }
        }).ConfigureAwait(false);
        await Task.Delay(2000).ConfigureAwait(false);
        await RunOnDispatcherAsync(() =>
        {
            model.CloseDetail();
            model.OpenPalette();
            model.SetPaletteQuery("explorer");
        }).ConfigureAwait(false);
        await Task.Delay(1500).ConfigureAwait(false);
        await RunOnDispatcherAsync(() => model.ClosePalette()).ConfigureAwait(false);
        await Task.Delay(300).ConfigureAwait(false);
        (AppPage Page, int WaitMs)[] pageSteps =
        [
            (AppPage.Performance, 5000),
            (AppPage.Services, 4000),
            (AppPage.Startup, 3000),
            (AppPage.Connections, 4000),
        ];
        foreach ((AppPage page, int waitMs) in pageSteps)
        {
            await RunOnDispatcherAsync(() => model.SetPage(page)).ConfigureAwait(false);
            await Task.Delay(waitMs).ConfigureAwait(false);
        }

        await RunOnDispatcherAsync(() => model.SetPage(AppPage.History)).ConfigureAwait(false);
        await Task.Delay(4500).ConfigureAwait(false);
        await RunOnDispatcherAsync(() => model.ToggleHistoryCompare()).ConfigureAwait(false);
        await Task.Delay(3000).ConfigureAwait(false);
        await RunOnDispatcherAsync(() =>
        {
            IReadOnlyList<HistoryFramePoint> frames = model.HistoryFrames.Value;
            if (frames.Count > 0)
            {
                _ = model.ReplayHistoryAsync(frames[frames.Count - 1].TimestampUnixMs);
            }
        }).ConfigureAwait(false);
        await Task.Delay(2500).ConfigureAwait(false);
        await RunOnDispatcherAsync(() =>
        {
            model.CloseHistoryReplay();
            model.ToggleHistoryCompare();
        }).ConfigureAwait(false);
        await Task.Delay(1500).ConfigureAwait(false);
        await RunOnDispatcherAsync(() => model.OpenSettings("appearance")).ConfigureAwait(false);
        await Task.Delay(1500).ConfigureAwait(false);
        string[] categories =
        [
            "process", "startup", "components", "refresh", "permissions", "history",
            "cleanup", "alerts", "rules", "language", "update", "about",
        ];
        foreach (string category in categories)
        {
            await RunOnDispatcherAsync(() => model.SetSettingsCategory(category)).ConfigureAwait(false);
            await Task.Delay(350).ConfigureAwait(false);
        }

        await RunOnDispatcherAsync(() =>
        {
            model.CloseSettings();
            model.SetPage(AppPage.Processes);
        }).ConfigureAwait(false);
        await Task.Delay(2000).ConfigureAwait(false);
    }

    private void StartProbeExit(DesktopBootstrap bootstrap) => _ = RunProbeExitAsync(bootstrap);

    private static async Task RunProbeExitAsync(DesktopBootstrap bootstrap)
    {
        await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(bootstrap.ProbeSeconds, 1, 86400))).ConfigureAwait(false);
        try
        {
            if (bootstrap.ProbeSampler is { } sampler)
            {
                sampler.SampleOnce();
                sampler.Stop();
            }

            if (bootstrap.ProbeTrimOnExit && bootstrap.ProbeTrimAsync is { } trim)
            {
                await trim().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            }

            DesktopProbe.WriteReport(bootstrap);
        }
        catch (Exception ex)
        {
            bootstrap.Log.Warning("probe", ex.GetType().Name);
        }
        finally
        {
            bootstrap.ProbeSampler?.Dispose();
            bootstrap.ProbeSampler = null;
        }

        void Exit() => bootstrap.ForceExit?.Invoke();
        var dispatcher = Reactive.CurrentThreadDispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            Exit();
        }
        else
        {
            dispatcher.Post(Exit);
        }
    }

    private static void WriteProbeReport(DesktopBootstrap bootstrap)
    {
        if (string.IsNullOrEmpty(bootstrap.ProbeOutput))
        {
            return;
        }

        using Process process = Process.GetCurrentProcess();
        PerformanceMeters meters = bootstrap.Runtime.Meters;
        double[] ticks = meters.UiTickMs.Snapshot();
        double tickMin = 0;
        double tickMax = 0;
        if (ticks.Length > 0)
        {
            tickMin = ticks[0];
            tickMax = ticks[0];
            for (int i = 1; i < ticks.Length; i++)
            {
                tickMin = Math.Min(tickMin, ticks[i]);
                tickMax = Math.Max(tickMax, ticks[i]);
            }
        }

        RenderCacheMetrics? cache = bootstrap.Renderer?.GetCacheMetrics();
        int layerCount = 0;
        int scrollLayers = 0;
        int effectLayers = 0;
        int backdropLayers = 0;
        int surfaceLayers = 0;
        if (bootstrap.Host?.Pipeline.LayerDescriptionTree is { } layerTree)
        {
            CountLayers(layerTree, ref layerCount, ref scrollLayers, ref effectLayers, ref backdropLayers, ref surfaceLayers);
        }

        long layerTextureBytes = bootstrap.Host?.Pipeline.LastLayerTreeResult?.EstimatedTextureBytes ?? 0;
        AwAUI.Text.ShapeCacheStatistics shapeCache = bootstrap.Host?.Pipeline.TextEngine?.ShapeCacheStatistics
            ?? new AwAUI.Text.ShapeCacheStatistics();
        int iconProcessCount = bootstrap.Model?.Icons.CachedProcessCount ?? 0;
        int iconPathCount = bootstrap.Model?.Icons.CachedPathCount ?? 0;
        int iconSourceCount = bootstrap.Runtime.Icons is WindowsProcessIconSource iconSource ? iconSource.CachedCount : 0;
        bool hasPrivateWorkingSet = WindowsProcessResourceProbe.TryGetPrivateWorkingSetBytes(process, out long privateWorkingSetBytes);
        bool hasGuiResources = WindowsProcessResourceProbe.TryGetGuiResourceCounts(process, out uint gdiHandles, out uint userHandles);
        long workingSetBeforeGc = process.WorkingSet64;
        long privateBeforeGc = process.PrivateMemorySize64;
        long gcBefore = GC.GetTotalMemory(false);
        GCMemoryInfo gcInfoBefore = GC.GetGCMemoryInfo();
        double lohMb = gcInfoBefore.GenerationInfo.Length > 3
            ? gcInfoBefore.GenerationInfo[3].SizeAfterBytes / 1048576.0
            : 0d;
        double gcPauseTotalMs = GC.GetTotalPauseDuration().TotalMilliseconds;
        double processUptimeSeconds = Math.Max(1d, (DateTime.Now - process.StartTime).TotalSeconds);
        double allocRateMbPerSec = GC.GetTotalAllocatedBytes(true) / 1048576.0 / processUptimeSeconds;
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        long gcLive = GC.GetTotalMemory(false);
        GCMemoryInfo gcInfoAfter = GC.GetGCMemoryInfo();
        process.Refresh();
        long workingSetAfterGc = process.WorkingSet64;
        long privateAfterGc = process.PrivateMemorySize64;
        var inv = CultureInfo.InvariantCulture;
        string text = string.Create(
            inv,
            $"mainToReadyMs={bootstrap.MainToReadyMs:0.00}\n"
            + $"uiTickP95Ms={meters.UiTickMs.P95:0.00}\nuiTickAvgMs={meters.UiTickMs.Average:0.00}\nuiTickMinMs={tickMin:0.00}\nuiTickMaxMs={tickMax:0.00}\nuiTickCount={meters.UiTickMs.Count}\n"
            + $"snapshotP95Ms={meters.SnapshotMs.P95:0.00}\n"
            + $"workingSetMb={workingSetBeforeGc / 1048576.0:0.0}\nprivateMb={privateBeforeGc / 1048576.0:0.0}\n"
            + $"privateWorkingSetMb={(hasPrivateWorkingSet ? (privateWorkingSetBytes / 1048576.0).ToString("0.0", inv) : "N/A")}\n"
            + $"gdiHandles={(hasGuiResources ? gdiHandles.ToString(inv) : "N/A")}\nuserHandles={(hasGuiResources ? userHandles.ToString(inv) : "N/A")}\n"
            + $"gcLohMb={lohMb:0.0}\ngcPauseTotalMs={gcPauseTotalMs:0.00}\ngcAllocRateMbPerSec={allocRateMbPerSec:0.00}\n"
            + $"workingSetAfterGcMb={workingSetAfterGc / 1048576.0:0.0}\nprivateAfterGcMb={privateAfterGc / 1048576.0:0.0}\n"
            + $"gcHeapMb={gcBefore / 1048576.0:0.0}\ngcLiveMb={gcLive / 1048576.0:0.0}\n"
            + $"gcCommittedBeforeMb={gcInfoBefore.TotalCommittedBytes / 1048576.0:0.0}\ngcCommittedAfterMb={gcInfoAfter.TotalCommittedBytes / 1048576.0:0.0}\n"
            + $"gcHeapSizeBeforeMb={gcInfoBefore.HeapSizeBytes / 1048576.0:0.0}\ngcFragmentationBeforeMb={gcInfoBefore.FragmentedBytes / 1048576.0:0.0}\ngcPinned={gcInfoBefore.PinnedObjectsCount}\n"
            + $"gcServer={System.Runtime.GCSettings.IsServerGC}\ngcAllocatedMb={GC.GetTotalAllocatedBytes(true) / 1048576.0:0.0}\ngcCollections={GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}\nthreads={process.Threads.Count}\nprocessHandles={process.HandleCount}\nmemoryTrimCount={bootstrap.MemoryTrimCount}\nmemoryTrimMs={bootstrap.LastMemoryTrimMs:0.0}\n"
            + $"allocUiMb={meters.UiBuildAllocatedBytes / 1048576.0:0.00}\nallocTableBuildMb={meters.TableBuildAllocatedBytes / 1048576.0:0.00}\nallocTablePaintMb={meters.TablePaintAllocatedBytes / 1048576.0:0.00}\nallocRefreshMb={meters.RefreshAllocatedBytes / 1048576.0:0.00}\nallocSamplingMb={meters.SamplingAllocatedBytes / 1048576.0:0.00}\n"
            + $"shapeCacheCount={shapeCache.Count}\nshapeCacheChars={shapeCache.Characters}\n"
            + $"iconProcessCount={iconProcessCount}\niconPathCount={iconPathCount}\niconSourceCount={iconSourceCount}\n"
            + $"backend={bootstrap.Host?.BackendName ?? "-"}\n"
            + $"layers={layerCount}\nscrollLayers={scrollLayers}\neffectLayers={effectLayers}\nbackdropLayers={backdropLayers}\nsurfaceLayers={surfaceLayers}\nlayerTextureKb={layerTextureBytes / 1024}\n"
            + $"cacheImageKb={(cache?.ImageCacheBytes ?? 0) / 1024}\ncacheLayerKb={(cache?.RetainedLayerBytes ?? 0) / 1024}\ncacheGlyphKb={(cache?.GlyphCacheBytes ?? 0) / 1024}\ncacheTextureKb={(cache?.TotalTextureBytes ?? 0) / 1024}\n");
        text += meters.FormatSourceDiagnostics()
            + FormatProbeSourceStates(bootstrap.Runtime.Snapshots)
            + bootstrap.Runtime.Metadata.FormatManifestRetryDiagnostics() + "\n";
        File.WriteAllText(bootstrap.ProbeOutput, text);
    }

    private static string FormatProbeSourceStates(SnapshotStore store)
    {
        using SnapshotLease? lease = store.AcquireLatest();
        if (lease is null)
        {
            return "snapshotSourceStates=none\n";
        }

        ProcessSnapshot snapshot = lease.Snapshot;
        var inv = CultureInfo.InvariantCulture;
        var builder = new System.Text.StringBuilder(512);
        builder.Append(inv, $"snapshotSequence={snapshot.Sequence}\nsnapshotTimestampUnixMs={snapshot.TimestampUnixMs}\n");
        for (int i = 0; i < snapshot.SourceStates.Count; i++)
        {
            SourceSnapshotState state = snapshot.SourceStates[i];
            builder.Append(inv, $"source.{state.SourceName}.status={state.Status}\nsource.{state.SourceName}.ageMs={state.AgeMs}\nsource.{state.SourceName}.sampledAtUnixMs={state.SampledAtUnixMs}\nsource.{state.SourceName}.sequence={state.Sequence}\nsource.{state.SourceName}.errorCode={state.ErrorCode ?? "-"}\n");
        }

        return builder.ToString();
    }

    private static void CountLayers(
        LayerDescription layer,
        ref int total,
        ref int scroll,
        ref int effect,
        ref int backdrop,
        ref int surface)
    {
        total++;
        if (layer is ScrollLayerDescription)
        {
            scroll++;
        }
        else if (layer is EffectLayerDescription)
        {
            effect++;
        }
        else if (layer is BackdropLayerDescription)
        {
            backdrop++;
        }
        else if (layer is SurfaceLayerDescription)
        {
            surface++;
        }

        for (int i = 0; i < layer.Children.Count; i++)
        {
            CountLayers(layer.Children[i], ref total, ref scroll, ref effect, ref backdrop, ref surface);
        }
    }

    private static void UpdateSamplingForeground(Window window, DesktopBootstrap bootstrap)
    {
        // 只要窗口可见且未最小化就保持前台实时节拍（默认 1 s）：被其他窗口遮挡或未激活时
        // 数据、曲线与相对时间仍应实时刷新；只有最小化或隐藏到托盘才进入后台间隔。
        bool visible = window.IsVisible && window.WindowState != WindowState.Minimized;
        bootstrap.Runtime.Sampler.SetForeground(visible);
        bootstrap.Model?.SetPerformanceVisibility(visible);
    }

    private void ApplyRuntimeSettings(Window window, DesktopBootstrap bootstrap, AppSettings settings)
    {
        window.Topmost = settings.Startup.AlwaysOnTop;
        SyncTray(window, bootstrap, settings);
        SyncMonitors(bootstrap, settings);
        SyncMcp(bootstrap, settings);
        SyncHotKey(window, bootstrap, settings);
    }

    private void SyncMonitors(DesktopBootstrap bootstrap, AppSettings settings)
    {
        if (settings.Components.DesktopMonitorEnabled)
        {
            if (_desktopMonitor is null)
            {
                try
                {
                    _desktopMonitor = new WindowsMonitorOverlay(MonitorOverlayKind.Desktop);
                }
                catch (Exception ex)
                {
                    bootstrap.Log.Warning("monitor", "桌面监控创建失败: " + ex.GetType().Name);
                }
            }
        }
        else if (_desktopMonitor is not null)
        {
            _desktopMonitor.Dispose();
            _desktopMonitor = null;
        }

        if (settings.Components.TaskbarMonitorEnabled)
        {
            if (_taskbarMonitor is null)
            {
                try
                {
                    _taskbarMonitor = new WindowsMonitorOverlay(MonitorOverlayKind.Taskbar);
                }
                catch (Exception ex)
                {
                    bootstrap.Log.Warning("monitor", "任务栏监控创建失败: " + ex.GetType().Name);
                }
            }
        }
        else if (_taskbarMonitor is not null)
        {
            _taskbarMonitor.Dispose();
            _taskbarMonitor = null;
        }

        if (_desktopMonitor is null && _taskbarMonitor is null)
        {
            _monitorTimer?.Dispose();
            _monitorTimer = null;
            return;
        }

        _monitorTimer ??= new Timer(_ => RefreshMonitors(bootstrap), null, 1000, 1000);
        RefreshMonitors(bootstrap);
    }

    private void RefreshMonitors(DesktopBootstrap bootstrap)
    {
        if (_desktopMonitor is null && _taskbarMonitor is null)
        {
            return;
        }

        AppSettings settings = bootstrap.Settings;
        using SnapshotLease? lease = bootstrap.Runtime.Snapshots.AcquireLatest();
        ProcessSnapshot? snapshot = lease?.Snapshot;
        double? cpu = snapshot is not null && snapshot.System.Cpu.TotalPercent.HasValue
            ? snapshot.System.Cpu.TotalPercent.Value
            : null;
        double? memory = snapshot?.System.Memory.UsedPercent;
        var model = new MonitorOverlayModel(
            Loc.TranslateFor(settings.Language.Preference, "桌面监控"),
            Loc.TranslateFor(settings.Language.Preference, "CPU"),
            Loc.TranslateFor(settings.Language.Preference, "内存"),
            cpu,
            memory,
            settings.Components.WarningThresholdPercent,
            settings.Components.CriticalThresholdPercent,
            ResolveTrayDark(settings));
        void Apply()
        {
            try
            {
                _desktopMonitor?.Update(model);
                _taskbarMonitor?.Update(model);
            }
            catch (Exception ex)
            {
                bootstrap.Log.Warning("monitor", "监控组件更新失败: " + ex.GetType().Name);
            }
        }

        var dispatcher = Reactive.CurrentThreadDispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            Apply();
        }
        else
        {
            dispatcher.Post(Apply);
        }
    }

    private void SyncMcp(DesktopBootstrap bootstrap, AppSettings settings)
    {
        if (!settings.Mcp.Enabled)
        {
            DisposeMcp(bootstrap);
            return;
        }

        string pipeName = settings.Mcp.PipeName;
        if (_mcpServer is not null && string.Equals(_mcpPipeName, pipeName, StringComparison.Ordinal))
        {
            return;
        }

        DisposeMcp(bootstrap);
        try
        {
            _mcpServer = new McpPipeServer(
                pipeName,
                new RuntimeMcpDataSource(
                    bootstrap.Runtime.Snapshots,
                    bootstrap.Runtime.History,
                    bootstrap.Runtime.Diagnosis,
                    bootstrap.Runtime.Services,
                    bootstrap.Runtime.Startup));
            _mcpServer.Start();
            _mcpPipeName = pipeName;
            bootstrap.Log.Info("mcp", "MCP 只读接口已启动（同用户命名管道）");
        }
        catch (Exception ex)
        {
            _mcpServer = null;
            _mcpPipeName = null;
            bootstrap.Log.Warning("mcp", "MCP 接口启动失败: " + ex.GetType().Name);
        }
    }

    private void DisposeMcp(DesktopBootstrap? bootstrap)
    {
        McpPipeServer? server = _mcpServer;
        _mcpServer = null;
        _mcpPipeName = null;
        if (server is null)
        {
            return;
        }

        try
        {
            server.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            bootstrap?.Log.Warning("mcp", "关闭 MCP 接口失败", "E_MCP_CLOSE");
        }
    }

    private void SyncTray(Window window, DesktopBootstrap bootstrap, AppSettings settings)
    {
        if (!settings.Components.TrayIconEnabled)
        {
            _trayTimer?.Dispose();
            _trayTimer = null;
            _tray?.Dispose();
            _tray = null;
            DisposeTrayDynamicIcon();
            return;
        }

        _trayIcon ??= LoadBitmap("WinTask.Desktop.tray.png");
        TrayMenuEntry[] menu = settings.Components.TrayContextMenu ? BuildTrayMenu(window, bootstrap) : [];
        if (_tray is not null)
        {
            _tray.SetMenu(menu);
            RefreshTrayStatus(bootstrap, forceIcon: true);
            return;
        }

        try
        {
            _tray = new WindowsTrayIcon
            {
                HoverContentProvider = () => BuildTrayHoverCard(bootstrap),
                ThemeDarkProvider = () => ResolveTrayDark(bootstrap.Settings),
            };
            _tray.SetMenu(menu);
            _tray.Clicked += () => ShowFromTray(window, bootstrap);
            _tray.DoubleClicked += () => ShowFromTray(window, bootstrap);
            _tray.IsVisible = true;
            _trayTimer ??= new Timer(_ => RefreshTrayStatus(bootstrap), null, 1000, 1000);
            RefreshTrayStatus(bootstrap, forceIcon: true);
        }
        catch (Exception ex)
        {
            bootstrap.Log.Warning("tray", ex.GetType().Name);
            _trayTimer?.Dispose();
            _trayTimer = null;
            _tray?.Dispose();
            _tray = null;
            DisposeTrayDynamicIcon();
        }
    }

    private void RefreshTrayStatus(DesktopBootstrap bootstrap, bool forceIcon = false)
    {
        if (_tray is null)
        {
            return;
        }

        AppSettings settings = bootstrap.Settings;
        using SnapshotLease? lease = bootstrap.Runtime.Snapshots.AcquireLatest();
        ProcessSnapshot? snapshot = lease?.Snapshot;
        bool dark = ResolveTrayDark(settings);
        double? cpu = settings.Components.TrayShowCpu && snapshot is not null && snapshot.System.Cpu.TotalPercent.HasValue
            ? Math.Clamp(snapshot.System.Cpu.TotalPercent.Value, 0d, 100d)
            : null;
        int? roundedCpu = cpu is null ? null : (int)Math.Round(cpu.Value, MidpointRounding.AwayFromZero);
        bool useDynamic = roundedCpu is not null;
        bool iconChanged;
        Bitmap? nextDynamic = null;
        if (useDynamic)
        {
            iconChanged = forceIcon || _trayDynamicIcon is null || _trayIconCpu != roundedCpu!.Value || _trayIconDark != dark;
            if (iconChanged)
            {
                nextDynamic = TrayIconRenderer.Render(32, roundedCpu, dark, settings.Components.WarningThresholdPercent, settings.Components.CriticalThresholdPercent);
            }
        }
        else
        {
            iconChanged = forceIcon || _trayDynamicIcon is not null;
        }

        Bitmap? staticIcon = _trayIcon;
        void Apply()
        {
            WindowsTrayIcon? tray = _tray;
            if (tray is null)
            {
                nextDynamic?.Dispose();
                return;
            }

            try
            {
                if (iconChanged)
                {
                    Bitmap? previous = _trayDynamicIcon;
                    if (nextDynamic is not null)
                    {
                        ApplyTrayBitmap(tray, nextDynamic);
                        _trayDynamicIcon = nextDynamic;
                        _trayIconCpu = roundedCpu ?? -1;
                        _trayIconDark = dark;
                    }
                    else
                    {
                        if (staticIcon is not null)
                        {
                            ApplyTrayBitmap(tray, staticIcon);
                        }

                        _trayDynamicIcon = null;
                        _trayIconCpu = -1;
                    }

                    if (previous is not null)
                    {
                        previous.Dispose();
                    }
                }

                tray.RefreshHover();
            }
            catch (Exception)
            {
                nextDynamic?.Dispose();
                if (ReferenceEquals(_trayDynamicIcon, nextDynamic))
                {
                    _trayDynamicIcon = null;
                    _trayIconCpu = -1;
                }
            }
        }

        var dispatcher = Reactive.CurrentThreadDispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            Apply();
        }
        else
        {
            dispatcher.Post(Apply);
        }
    }

    private static bool ResolveTrayDark(AppSettings settings)
    {
        if (settings.Appearance.Theme == AppTheme.Dark)
        {
            return true;
        }

        if (settings.Appearance.Theme == AppTheme.Light)
        {
            return false;
        }

        try
        {
            return Application.Current?.Platform.Get<IAppearancePreference>()?.PrefersDark ?? false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void DisposeTrayDynamicIcon()
    {
        _trayDynamicIcon?.Dispose();
        _trayDynamicIcon = null;
        _trayIconCpu = -1;
    }

    private TrayMenuEntry[] BuildTrayMenu(Window window, DesktopBootstrap bootstrap)
    {
        Loc.Use(bootstrap.Settings.Language.Preference);
        return
        [
            new TrayMenuEntry(Loc.T("打开 WinTask"), () => ShowFromTray(window, bootstrap)),
            TrayMenuEntry.Separator,
            new TrayMenuEntry(Loc.T("退出"), () =>
            {
                _forceExit = true;
                window.Close();
            }, Danger: true),
        ];
    }

    private static TrayCard? BuildTrayHoverCard(DesktopBootstrap bootstrap)
    {
        AppSettings settings = bootstrap.Settings;
        if (!settings.Components.TrayHoverCard)
        {
            return null;
        }

        using SnapshotLease? lease = bootstrap.Runtime.Snapshots.AcquireLatest();
        ProcessSnapshot? snapshot = lease?.Snapshot;
        if (snapshot is null)
        {
            return null;
        }

        return TrayStatusText.BuildCard(snapshot.System, snapshot.ProcessCountExcludingIdle, settings.Language.Preference);
    }

    private static void ApplyTrayBitmap(WindowsTrayIcon tray, Bitmap bitmap)
    {
        int width = bitmap.Width;
        int height = bitmap.Height;
        byte[] pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            bitmap.GetRow(y).CopyTo(pixels.AsSpan(y * width * 4, width * 4));
        }

        tray.SetIcon(pixels, width, height);
    }

    private static void ShowFromTray(Window window, DesktopBootstrap bootstrap)
    {
        ShowWindow(window);
        if (bootstrap.Settings.Components.OpenFromTrayToProcesses)
        {
            bootstrap.Model?.SetPage(AppPage.Processes);
        }

        UpdateSamplingForeground(window, bootstrap);
    }

    private void SyncHotKey(Window window, DesktopBootstrap bootstrap, AppSettings settings)
    {
        if (!settings.Startup.GlobalHotKeyEnabled || !Platform.HotKeys.IsSupported)
        {
            _hotkey?.Dispose();
            _hotkey = null;
            return;
        }

        if (_hotkey is not null)
        {
            return;
        }

        try
        {
            _hotkey = Platform.HotKeys.Register(
                new GlobalHotKeyGesture(PhysicalKey.Escape, KeyModifiers.Control | KeyModifiers.Alt),
                () =>
                {
                    if (window.IsVisible && window.WindowState != WindowState.Minimized)
                    {
                        window.Hide();
                    }
                    else
                    {
                        ShowWindow(window);
                    }

                    UpdateSamplingForeground(window, bootstrap);
                });
            if (_hotkey is null)
            {
                bootstrap.Log.Warning("hotkey", "全局热键 Ctrl+Alt+Esc 注册失败（可能已被占用）");
            }
        }
        catch (Exception ex)
        {
            bootstrap.Log.Warning("hotkey", ex.GetType().Name);
        }
    }

    public override void OnExit(int exitCode)
    {
        Task? exitSave = _exitSaveTask;
        if (exitSave is not null)
        {
            try
            {
                exitSave.Wait(TimeSpan.FromSeconds(3));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
            }
        }

        DisposeShellServices();
        base.OnExit(exitCode);
    }

    private static void ShowWindow(Window window)
    {
        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        if (!window.IsVisible)
        {
            window.Show();
        }

        window.Activate();
    }

    private void OnWindowClosed(Window window)
    {
        _windowClosed = true;
        _memoryTrimTimer?.Dispose();
        _memoryTrimTimer = null;
        _activeTrimTimer?.Dispose();
        _activeTrimTimer = null;
        _pageReclaimTimer?.Dispose();
        _pageReclaimTimer = null;
        _startupCleanupTimer?.Dispose();
        _startupCleanupTimer = null;
        _periodicCleanupTimer?.Dispose();
        _periodicCleanupTimer = null;
        _updateCheckTimer?.Dispose();
        _updateCheckTimer = null;
        DesktopBootstrap? bootstrap = Bootstrap;
        if (bootstrap is not null)
        {
            try
            {
                if (window.WindowState == WindowState.Normal)
                {
                    bootstrap.Settings.Window.Left = window.Position.X;
                    bootstrap.Settings.Window.Top = window.Position.Y;
                    bootstrap.Settings.Window.Width = window.ClientSize.Width;
                    bootstrap.Settings.Window.Height = window.ClientSize.Height;
                    bootstrap.Settings.Window.Maximized = false;
                }
                else
                {
                    bootstrap.Settings.Window.Maximized = window.WindowState == WindowState.Maximized;
                }

                _exitSaveTask = bootstrap.Model is { } model
                    ? FlushExitSettingsAsync(model, bootstrap)
                    : SaveExitSettingsAsync(bootstrap);
            }
            catch (Exception ex)
            {
                bootstrap.Log.Warning("settings", "保存窗口尺寸失败: " + ex.GetType().Name);
            }
        }

        DisposeShellServices();
    }

    private static async Task FlushExitSettingsAsync(AppModel model, DesktopBootstrap bootstrap)
    {
        try
        {
            bool flushed = await model.FlushSettingsAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            if (!flushed)
            {
                bootstrap.Log.Warning("settings", "退出设置保存失败或超时: " + (model.LastSettingsSaveError ?? "unknown"));
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            bootstrap.Log.Warning("settings", "退出设置保存异常: " + ex.GetType().Name);
        }
    }

    private static async Task SaveExitSettingsAsync(DesktopBootstrap bootstrap)
    {
        try
        {
            Result<AppSettings> result = await bootstrap.SettingsStore.SaveAsync(bootstrap.Settings).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                bootstrap.Log.Warning("settings", "保存窗口尺寸失败: " + (result.Error?.Code ?? "unknown"));
                return;
            }

            await bootstrap.SettingsStore.FlushAsync().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            bootstrap.Log.Warning("settings", "保存窗口尺寸失败: " + ex.GetType().Name);
        }
    }

    private void DisposeShellServices()
    {
        try
        {
            Bootstrap?.Model?.Dispose();
            Bootstrap?.Runtime?.Metadata.Dispose();
            _trayTimer?.Dispose();
            _trayTimer = null;
            _monitorTimer?.Dispose();
            _monitorTimer = null;
            _desktopMonitor?.Dispose();
            _desktopMonitor = null;
            _taskbarMonitor?.Dispose();
            _taskbarMonitor = null;
            DisposeMcp(Bootstrap);
            _hotkey?.Dispose();
            _hotkey = null;
            _tray?.Dispose();
            _tray = null;
            DisposeTrayDynamicIcon();
            _trayIcon?.Dispose();
            _trayIcon = null;
            _icon?.Dispose();
            _icon = null;
        }
        catch (Exception)
        {
            // Shutdown cleanup is best-effort.
        }
    }

    private static Bitmap? LoadBitmap(string resourceName)
    {
        using Stream? stream = typeof(WinTaskApp).Assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return PngCodec.Decode(buffer.ToArray());
    }
}
