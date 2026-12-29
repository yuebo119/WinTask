using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using AwAUI.Platform;
using AwAUI.UI;
using WinTask.Domain;
using WinTask.Engine;
using AppTheme = WinTask.Domain.AppTheme;

namespace WinTask.UI;

/// <summary>
/// Modern WinTask shell: custom title bar, command entry, six tabs, status bar, pages and overlays.
/// Created on the UI thread in OnMount so reactive states marshal background writes correctly.
/// </summary>
public sealed class ShellPage : Component
{
    private readonly State<int> _revision = new(0);
    private Action? _refreshFromSampler;
    private Action<long>? _samplerHandler;
    private int _refreshQueued;
    private readonly Ref<Element> _searchRef = new();
    private readonly Ref<Element> _paletteRef = new();
    private PaletteOverlay? _paletteOverlay;
    internal int BuildCount { get; private set; }
    internal int PaletteBuildCount => _paletteOverlay?.BuildCount ?? 0;
    internal int PerformanceResourceBuildCount => _performancePage?.ResourceBuildCount ?? 0;
    internal int PerformanceStructureBuildCount => _performancePage?.StructureBuildCount ?? 0;
    internal int PerformanceStatsBuildCount => _performancePage?.StatsCardBuildCount ?? 0;
    internal int PerformanceCoreGridBuildCount => _performancePage?.CoreGridBuildCount ?? 0;
    internal int PerformanceNumaGridBuildCount => _performancePage?.NumaGridBuildCount ?? 0;
    internal bool ProcessPageCached => _processPage is not null;
    internal bool PerformancePageCached => _performancePage is not null;
    internal bool ServicesPageCached => _servicesPage is not null;
    internal bool StartupPageCached => _startupPage is not null;
    internal bool ConnectionsPageCached => _connectionsPage is not null;
    internal bool HistoryPageCached => _historyPage is not null;
    internal PerformancePage? CachedPerformancePage => _performancePage;
    private readonly State<bool> _maximized = new(false);
    private AppModel? _model;
    private Window? _stateWindow;
    private ProcessPage? _processPage;
    private PerformancePage? _performancePage;
    private ServicesPage? _servicesPage;
    private StartupPage? _startupPage;
    private ConnectionsPage? _connectionsPage;
    private HistoryPage? _historyPage;
    private AppPage? _contentPage;
    private SettingsPane? _settingsPane;
    private StatusBarView? _statusBar;
    private DetailSheetHost? _detailHost;
    private Action<Action>? _postToUi;
    private Timer? _freshnessTimer;
    private Timer? _pagesTimer;
    private AppPage _scheduledPage = (AppPage)(-1);
    private bool _scheduledPaused;
    private bool _scheduledStale;
    private bool _scheduledActive;
    private int _scheduledIntervalMs = -1;
    private bool _subscribed;
    private bool _uiTickWarmed;
    private long _lastTitleClickTime;
    private double _lastTitleClickX;
    private double _lastTitleClickY;
    private long _titlePointerId;
    private double _titleDownX;
    private double _titleDownY;
    private bool _titlePointerDown;
    private bool _titleDragStarted;
    private Element? _titleDragTarget;
    private string _typeAheadBuffer = string.Empty;
    private long _typeAheadTimestamp;
    private int _typeAheadLastIndex = -1;
    private string _mgmtTypeAheadBuffer = string.Empty;
    private long _mgmtTypeAheadTimestamp;
    private int _mgmtTypeAheadLastIndex = -1;
    private AppPage _mgmtTypeAheadPage = AppPage.History;
    private readonly HashSet<string> _openOverlays = [];
    private readonly Dictionary<string, long> _overlayOpenedAt = [];
    private AppPage? _lastMotionPage;
    private long _pageMotionStart;

    public AppRuntime? Runtime { get; set; }

    public AppSettings? Settings { get; set; }

    public bool AutoRefresh { get; set; } = true;

    public Action<AppModel>? OnModelCreated { get; set; }

    public Action? ExitHandler { get; set; }

    /// <summary>Optional native present hook used when the renderer does not present on its own.</summary>
    public Action? RequestNativeRedraw { get; set; }

    public AppModel? Model => _model;

    protected override string GlobalStyleSheet => ShellStyles.Css;

    protected override void OnMount()
    {
        base.OnMount();
        if ((_model is null || _model.IsDisposed) && Runtime is not null && Settings is not null)
        {
            _model = new AppModel(Runtime, Settings.Normalize());
            _model.CopyTextAsync = async text =>
            {
                await Platform.Clipboard.SetTextAsync(text).ConfigureAwait(false);
            };
            _model.OpenUriAsync = async uri =>
            {
                bool launched = await Platform.Launcher.LaunchUriAsync(new Uri(uri)).ConfigureAwait(false);
                if (!launched)
                {
                    _model?.ShowToast("无法打开链接", NoticeKind.Warning);
                }
            };
            _model.OpenResourceMonitorAsync = async () =>
            {
                bool launched = await Platform.Launcher.LaunchUriAsync(new Uri("resmon.exe")).ConfigureAwait(false);
                if (!launched)
                {
                    _model?.ShowToast("无法启动资源监视器", NoticeKind.Warning);
                }
            };
            _model.OpenServicesConsoleAsync = async () =>
            {
                bool launched = await Platform.Launcher.LaunchUriAsync(new Uri("services.msc")).ConfigureAwait(false);
                if (!launched)
                {
                    _model?.ShowToast("无法打开服务管理器", NoticeKind.Warning);
                }
            };
            _model.PickPathAsync = async folder =>
            {
                StorageProvider provider = Platform.Files;
                if (folder)
                {
                    PickerResult<StorageFolder> result = await provider.PickFolderAsync(new FilePickerOptions { Title = Loc.T("选择要查询占用的文件夹") }).ConfigureAwait(false);
                    return result.IsOk && result.Value is not null ? result.Value.Path : null;
                }

                PickerResult<IReadOnlyList<StorageFile>> files = await provider.PickFilesAsync(new FilePickerOptions { Title = Loc.T("选择要查询占用的文件"), AllowMultiple = false }).ConfigureAwait(false);
                return files.IsOk && files.Value is { Count: > 0 } ? files.Value[0].Path : null;
            };
            _model.RequestExit = ExitHandler ?? (() => HostWindow?.Close());
            OnModelCreated?.Invoke(_model);
            if (AutoRefresh)
            {
                var dispatcher = Reactive.CurrentThreadDispatcher;
                _postToUi = action =>
                {
                    if (dispatcher is null || dispatcher.CheckAccess())
                    {
                        action();
                    }
                    else
                    {
                        dispatcher.Post(action);
                    }
                };
                _model.PostToUi = _postToUi;
                _refreshFromSampler = RefreshFromSampler;
                _samplerHandler = OnSamplerSnapshotVersionPublished;
                Runtime.Sampler.SnapshotVersionPublished += _samplerHandler;
                // Event-driven UI: snapshot notifications refresh immediately; freshness/pages are
                // one-shot deadlines armed only when the window is visible and not paused.
                _freshnessTimer = new Timer(_ => _postToUi?.Invoke(OnFreshnessTimer), null, Timeout.Infinite, Timeout.Infinite);
                _pagesTimer = new Timer(_ => _postToUi?.Invoke(OnPagesTimer), null, Timeout.Infinite, Timeout.Infinite);
            }

            _model.RefreshFromSnapshot(force: true);
            RearmSchedules();
        }

        if (!_subscribed && Root is { } root)
        {
            root.Input.PreviewKeyDown += OnPreviewKeyDown;
            root.FrameRequested += OnRootFrameRequested;
            _subscribed = true;
        }

        EnsureWindowStateSubscription();
        if (HostWindow is { } window)
        {
            _maximized.Value = window.IsMaximized;
        }

        _revision.Value++;
    }

    protected override void OnUnmount()
    {
        if (_subscribed && Root is { } root)
        {
            root.Input.PreviewKeyDown -= OnPreviewKeyDown;
            root.FrameRequested -= OnRootFrameRequested;
            _subscribed = false;
        }

        if (_stateWindow is not null)
        {
            _stateWindow.StateChanged -= OnHostWindowStateChanged;
            _stateWindow = null;
        }

        if (_samplerHandler is not null && Runtime is not null)
        {
            Runtime.Sampler.SnapshotVersionPublished -= _samplerHandler;
            _samplerHandler = null;
        }

        _freshnessTimer?.Dispose();
        _freshnessTimer = null;
        _pagesTimer?.Dispose();
        _pagesTimer = null;
        _postToUi = null;
        Interlocked.Exchange(ref _refreshQueued, 0);
        _model?.Dispose();
        base.OnUnmount();
    }

    private void EnsureWindowStateSubscription()
    {
        Window? window = HostWindow;
        if (ReferenceEquals(window, _stateWindow))
        {
            return;
        }

        if (_stateWindow is not null)
        {
            _stateWindow.StateChanged -= OnHostWindowStateChanged;
        }

        _stateWindow = window;
        if (window is not null)
        {
            window.StateChanged += OnHostWindowStateChanged;
        }
    }

    private void OnHostWindowStateChanged(Window window)
    {
        _maximized.Value = window.IsMaximized;
        RearmSchedules();
    }

    private void OnSamplerSnapshotVersionPublished(long sequence)
    {
        _ = sequence;
        // Coalesce notifications: the UI always pulls the latest snapshot lease inside
        // RefreshFromSnapshot, so at most one refresh may be queued regardless of publish rate.
        if (Interlocked.Exchange(ref _refreshQueued, 1) != 0)
        {
            return;
        }

        _postToUi?.Invoke(RefreshFromSampler);
    }

    private void OnRootFrameRequested(UIRoot root)
    {
        _ = root;
        RequestNativeRedraw?.Invoke();
    }

    private void RefreshFromSampler()
    {
        Interlocked.Exchange(ref _refreshQueued, 0);
        _model?.RefreshFromSnapshot();
        RearmFreshness();
    }

    /// <summary>Refreshes the UI from the latest published snapshot (used by tests and explicit refresh).</summary>
    public void RefreshNow()
    {
        _model?.RefreshFromSnapshot();
        RearmSchedules();
    }

    private bool IsUiActive()
    {
        Window? window = HostWindow;
        return window is null || (window.IsVisible && window.WindowState != WindowState.Minimized);
    }

    private void RearmSchedules()
    {
        RearmFreshness();
        RearmPages();
    }

    private void RearmFreshness()
    {
        Timer? timer = _freshnessTimer;
        AppModel? model = _model;
        if (timer is null || model is null || !AutoRefresh || !IsUiActive())
        {
            timer?.Change(Timeout.Infinite, Timeout.Infinite);
            return;
        }

        UiState ui = model.Ui.Peek();
        SnapshotView view = model.Snapshot.Peek();
        if (ui.Paused || ui.DataStale || !view.HasData)
        {
            timer.Change(Timeout.Infinite, Timeout.Infinite);
            return;
        }

        long now = model.Runtime.TimeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        long staleAfter = Math.Max(2L * model.Runtime.Sampler.IntervalMilliseconds, 2500L);
        long dueMs = view.TimestampUnixMs + staleAfter - now + 10;
        timer.Change(dueMs <= 0 ? 0 : Math.Min(dueMs, int.MaxValue), Timeout.Infinite);
    }

    private void OnFreshnessTimer()
    {
        _model?.TickFreshness();
        RearmFreshness();
    }

    private void RearmPages()
    {
        Timer? timer = _pagesTimer;
        AppModel? model = _model;
        if (timer is null || model is null || !AutoRefresh || !IsUiActive())
        {
            timer?.Change(Timeout.Infinite, Timeout.Infinite);
            return;
        }

        AppPage page = model.Ui.Peek().Page;
        int delayMs = page switch
        {
            AppPage.Connections => 2_000,
            AppPage.Services => 10_000,
            AppPage.History => 5_000,
            AppPage.Processes or AppPage.Performance => model.Runtime.Diagnosis is null ? -1 : 5_000,
            _ => -1,
        };
        if (delayMs <= 0)
        {
            timer.Change(Timeout.Infinite, Timeout.Infinite);
        }
        else
        {
            timer.Change(delayMs, Timeout.Infinite);
        }
    }

    private void OnPagesTimer()
    {
        _model?.TickPages(Environment.TickCount64);
        RearmPages();
    }

    private void SyncTimerSchedules(UiState ui)
    {
        AppModel? model = _model;
        if (model is null)
        {
            return;
        }

        bool active = IsUiActive();
        int intervalMs = model.Runtime.Sampler.IntervalMilliseconds;
        if (ui.Page != _scheduledPage
            || ui.Paused != _scheduledPaused
            || ui.DataStale != _scheduledStale
            || active != _scheduledActive
            || intervalMs != _scheduledIntervalMs)
        {
            _scheduledPage = ui.Page;
            _scheduledPaused = ui.Paused;
            _scheduledStale = ui.DataStale;
            _scheduledActive = active;
            _scheduledIntervalMs = intervalMs;
            RearmSchedules();
        }
    }

    protected override Node Build()
    {
        BuildCount++;
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        Loc.Use(_model?.Settings.Language.Preference ?? LanguagePreference.SimplifiedChinese);
        Node node = Loc.Apply(BuildCore());
        if (_model is not null && Runtime is not null)
        {
            Runtime.Meters.AddUiBuildAllocated((long)GC.GetAllocatedBytesForCurrentThread() - allocatedBefore);
            // Performance rule: one warmup sample is excluded; P95 is computed over steady-state ticks.
            if (_uiTickWarmed)
            {
                double buildMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                Runtime.Meters.UiTickMs.Add(buildMs);
                Runtime.Meters.UiBuildMs.Add(buildMs);
            }
            else
            {
                _uiTickWarmed = true;
            }
        }

        return node;
    }

    private Node BuildCore()
    {
        _ = _revision.Value;
        AppModel? model = _model;
        if (model is null)
        {
            return new Div
            {
                Class = "wt-app",
                Children = [new Div { Class = "wt-placeholder", Children = [new Text("正在启动 WinTask…") { Class = "wt-placeholder-title" }] }],
            };
        }

        UiState ui = model.Ui.Value;
        SyncTimerSchedules(ui);
        AppSettings settings = model.Settings;

        bool dark = ResolveDark(model, ui);
        bool highContrast = settings.Appearance.HighContrast || Platform.Settings?.HighContrast == true;
        UseEffect(() =>
        {
            AwAUI.UI.AppTheme.Use("shadcn");
            if (Root is { } root)
            {
                // Keep Shadcn semantic theme attributes on the root without loading the full
                // generated Shadcn/Tailwind stylesheet; WinTask styles come from ShellStyles.Css.
                Element rootElement = root.RootElement;
                rootElement.SetAttributeOverride("data-aw-theme", dark ? "dark" : null);
                rootElement.SetAttributeOverride("data-aw-base", "zinc");
                rootElement.SetAttributeOverride("data-aw-accent", AccentName(settings.Appearance.Accent));
            }

            return null;
        }, ui.SettingsRevision, dark);

        UseEffect(() =>
        {
            if (ui.PaletteOpen)
            {
                Root?.RequestAfterLayout(() => _paletteRef.Current?.Focus());
            }

            return null;
        }, ui.PaletteOpen, ui.PaletteFocusRevision);

        var app = new Div
        {
            Class = "wt-app",
            Children =
            [
                BuildTitleBar(model),
                BuildClassicMenuBar(model, ui),
                BuildTabs(model, ui),
                BuildContent(model, ui, ShouldAnimatePage(model, ui)),
            ],
        };
        app.Attributes["data-wt-dark"] = dark ? "true" : null;
        app.Attributes["data-wt-contrast"] = highContrast ? "high" : null;
        app.Attributes["data-wt-accent"] = AccentName(settings.Appearance.Accent);
        app.Attributes["data-wt-reduce-motion"] = settings.Appearance.ReduceMotion ? "true" : null;
        app.Attributes["data-wt-classic-open"] = ui.ClassicMenu is not null ? "true" : null;
        if (settings.Appearance.ShowStatusBar)
        {
            _statusBar ??= new StatusBarView();
            _statusBar.Model = model;
            app.Children.Add(_statusBar);
        }

        Node andScope = BuildOverlays(model, ui);
        app.Children.Add(andScope);
        foreach (Div edge in BuildResizeEdges())
        {
            app.Children.Add(edge);
        }

        if (ui.GpuEngineMenuSlot >= 0)
        {
            app.OnPointerDown = e =>
            {
                if (!IsInsideGpuEngineControl(e.Target))
                {
                    model.CloseGpuEngineMenu();
                }
            };
        }

        return app;
    }

    private static Node BuildVersionPill(AppModel model, UiState ui)
    {
        string current = model.Runtime.Version;
        string? version = ui.UpdateVersion;
        string state = "normal";
        string text = current;
        string tooltip = "当前版本 " + current + " · 点击检查更新";
        AwAUI.Svg.SvgDocument? icon = null;
        bool showProgress = false;
        int percent = Math.Clamp(ui.UpdateProgressPercent, 0, 100);
        switch (ui.UpdatePhase)
        {
            case UpdateUiPhase.Checking:
                state = "checking";
                tooltip = "正在检查更新…";
                break;
            case UpdateUiPhase.Available:
                state = "available";
                text = string.IsNullOrEmpty(version) ? "发现新版本" : "更新 v" + version;
                icon = WtIcons.ArrowDown;
                tooltip = string.IsNullOrEmpty(version)
                    ? "发现新版本 · 点击下载更新"
                    : "发现新版本 v" + version + (ui.UpdateSizeBytes > 0
                        ? string.Create(CultureInfo.InvariantCulture, $"（约 {ui.UpdateSizeBytes / (1024.0 * 1024.0):0.0} MB）")
                        : string.Empty) + " · 点击下载更新";
                break;
            case UpdateUiPhase.Downloading:
                state = "downloading";
                text = string.Create(CultureInfo.InvariantCulture, $"下载 {percent}%");
                icon = WtIcons.ArrowDown;
                tooltip = string.Create(CultureInfo.InvariantCulture, $"正在下载更新 {percent}% · 点击查看详情");
                showProgress = true;
                break;
            case UpdateUiPhase.Ready:
                state = "ready";
                text = "重启更新";
                icon = WtIcons.Refresh;
                tooltip = ui.UpdateIsSigned
                    ? "更新包已通过校验，点击重启并自动完成更新"
                    : "未签名更新包已就绪，点击后确认重启更新";
                break;
            case UpdateUiPhase.Installing:
                state = "installing";
                text = "正在更新…";
                icon = WtIcons.Refresh;
                tooltip = "正在退出并安装更新…";
                break;
            case UpdateUiPhase.Failed when !string.IsNullOrEmpty(version):
                state = "failed";
                text = "重试更新";
                icon = WtIcons.Refresh;
                tooltip = "更新失败：" + ui.UpdateStatus + " · 点击重试下载";
                break;
            case UpdateUiPhase.Failed:
                tooltip = "检查更新失败：" + ui.UpdateStatus + " · 点击重试";
                break;
            case UpdateUiPhase.UpToDate:
                tooltip = "当前版本 " + current + " · 已是最新，点击重新检查";
                break;
            case UpdateUiPhase.Unsupported:
                tooltip = string.IsNullOrEmpty(ui.UpdateStatus) ? "当前环境不支持更新检查" : ui.UpdateStatus;
                break;
        }

        var pill = new Div
        {
            Class = "wt-version-pill is-" + state,
            Role = Role.Button,
            TabIndex = 0,
            AriaLabel = tooltip,
        };
        pill.Attributes["title"] = tooltip;
        pill.Attributes["data-update-state"] = state;
        if (showProgress)
        {
            pill.Children.Add(new Div
            {
                Class = "wt-version-pill-fill",
                Style = string.Create(CultureInfo.InvariantCulture, $"width:{percent}%;"),
            });
        }

        if (icon is not null)
        {
            pill.Children.Add(UiKit.Icon(icon, 11));
        }

        pill.Children.Add(new Text(text) { Class = "wt-version-pill-text" });
        pill.OnClick = e =>
        {
            e.StopPropagation();
            model.ActivateVersionPill();
        };
        pill.OnKeyDown = e =>
        {
            if (e.Key is "Enter" or " ")
            {
                e.PreventDefault();
                e.StopPropagation();
                model.ActivateVersionPill();
            }
        };
        return pill;
    }

    private static bool IsInsideGpuEngineControl(Element? target)
    {
        for (Element? current = target; current is not null; current = current.Parent)
        {
            string? cls = current.GetAttribute("class");
            if (cls is not null
                && (cls.Contains("wt-gpu-engine-menu", StringComparison.Ordinal)
                    || cls.Contains("wt-gpu-engine-select", StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    private Div[] BuildResizeEdges() =>
    [
        ResizeEdge("n", WindowResizeEdge.North),
        ResizeEdge("s", WindowResizeEdge.South),
        ResizeEdge("w", WindowResizeEdge.West),
        ResizeEdge("e", WindowResizeEdge.East),
        ResizeEdge("nw", WindowResizeEdge.NorthWest),
        ResizeEdge("ne", WindowResizeEdge.NorthEast),
        ResizeEdge("sw", WindowResizeEdge.SouthWest),
        ResizeEdge("se", WindowResizeEdge.SouthEast),
    ];

    private Div ResizeEdge(string position, WindowResizeEdge edge)
    {
        var zone = new Div { Class = "wt-resize wt-resize-" + position };
        zone.Attributes["aria-hidden"] = "true";
        zone.OnPointerDown = e =>
        {
            if (e.Button != PointerButtons.Left)
            {
                return;
            }

            e.PreventDefault();
            e.StopPropagation();
            HostWindow?.BeginDragResize(edge);
        };
        return zone;
    }

    internal static bool ResolveDark(AppModel model, UiState ui)
    {
        _ = ui.SettingsRevision;
        AppTheme theme = model.Settings.Appearance.Theme;
        if (theme == AppTheme.Dark)
        {
            return true;
        }

        if (theme == AppTheme.Light)
        {
            return false;
        }

        return SystemPrefersDark;
    }

    private static bool SystemPrefersDark
    {
        get
        {
            try
            {
                return Application.Current?.Platform.Get<IAppearancePreference>()?.PrefersDark ?? false;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    private static string? AccentName(AccentColor accent) => accent switch
    {
        AccentColor.Blue => "blue",
        AccentColor.Indigo => "violet",
        AccentColor.Teal => "green",
        AccentColor.Rose => "rose",
        _ => null,
    };

    private Node BuildTitleBar(AppModel model)
    {
        EnsureWindowStateSubscription();
        bool maximized = _maximized.Value || (HostWindow?.IsMaximized ?? false);
        bool dark = ResolveDark(model, model.Ui.Peek());
        var themeButton = UiKit.IconButton(
            dark ? WtIcons.Sun : WtIcons.Moon,
            () => model.UpdateSettings(s => s.Appearance.Theme = s.Appearance.Theme == AppTheme.Dark ? AppTheme.Light : AppTheme.Dark),
            "切换浅色 / 深色主题",
            tooltip: "切换浅色 / 深色主题",
            size: 17);

        var settingsButton = UiKit.IconButton(WtIcons.Settings, () => model.OpenSettings(), "设置", tooltip: "设置 (Ctrl+,)", size: 17);
        var menuButton = UiKit.IconButton(WtIcons.Ellipsis, model.ToggleAppMenu, "应用菜单", active: model.Ui.Peek().AppMenuOpen, tooltip: "应用菜单", size: 16);

        var cmdButton = UiKit.IconButton(
            WtIcons.Command,
            () => model.OpenPalette(),
            "打开命令面板",
            active: model.Ui.Peek().PaletteOpen,
            tooltip: "打开命令面板 (Ctrl+K)",
            size: 17);

        var titleLeft = new Div
        {
            Class = "wt-title-left",
            Children =
            [
                UiKit.BrandIcon(22),
                new Text("WinTask") { Class = "wt-brand-name" },
                BuildVersionPill(model, model.Ui.Peek()),
            ],
        };

        var drag = new Div { Class = "wt-drag" };
        drag.OnPointerDown = OnTitleDragPointerDown;
        drag.OnPointerMove = OnTitleDragPointerMove;
        drag.OnPointerUp = OnTitleDragPointerUp;
        drag.OnPointerCancel = OnTitleDragPointerCancel;

        Div minimize = WindowButton(WtIcons.Minimize, "最小化", "minimize", () => HostWindow?.Minimize(), close: false);
        Div maximize = WindowButton(
            maximized ? WtIcons.Restore : WtIcons.Square,
            maximized ? "还原" : "最大化",
            "maximize",
            () => HostWindow?.ToggleMaximize(),
            close: false);
        Div close = WindowButton(WtIcons.X, "关闭", "close", () => HostWindow?.Close(), close: true);

        var titlebar = new Div
        {
            Class = "wt-titlebar",
            Children =
            [
                titleLeft,
                drag,
                new Div
                {
                    Class = "wt-title-right",
                    Children =
                    [
                        cmdButton,
                        themeButton,
                        settingsButton,
                        menuButton,
                        new Div { Class = "wt-win-sep" },
                        minimize,
                        maximize,
                        close,
                    ],
                },
            ],
        };
        return titlebar;
    }

    private void OnTitleDragPointerDown(PointerEvent e)
    {
        if (e.Button != PointerButtons.Left)
        {
            return;
        }

        e.PreventDefault();
        e.StopPropagation();
        _titlePointerId = e.PointerId;
        _titleDownX = e.Position.X;
        _titleDownY = e.Position.Y;
        _titlePointerDown = true;
        _titleDragStarted = false;
        _titleDragTarget = e.CurrentTarget;
        _titleDragTarget?.SetPointerCapture(e.PointerId);
    }

    private void OnTitleDragPointerMove(PointerEvent e)
    {
        if (!_titlePointerDown || e.PointerId != _titlePointerId || _titleDragStarted)
        {
            return;
        }

        double dx = e.Position.X - _titleDownX;
        double dy = e.Position.Y - _titleDownY;
        if (!TitleBarClickLogic.IsDragStart(dx, dy))
        {
            return;
        }

        e.PreventDefault();
        _titleDragStarted = true;
        _titlePointerDown = false;
        _lastTitleClickTime = 0;
        _titleDragTarget?.ReleasePointerCapture(e.PointerId);
        HostWindow?.BeginDragMove();
    }

    private void OnTitleDragPointerUp(PointerEvent e)
    {
        if (!_titlePointerDown || e.PointerId != _titlePointerId)
        {
            return;
        }

        _titlePointerDown = false;
        _titleDragTarget?.ReleasePointerCapture(e.PointerId);
        if (_titleDragStarted)
        {
            _titleDragStarted = false;
            return;
        }

        long now = Environment.TickCount64;
        double doubleClickMs = HostWindow?.PlatformSettings?.DoubleClickTime.TotalMilliseconds ?? 500;
        double doubleClickDistance = HostWindow?.PlatformSettings?.DoubleClickDistance ?? 4;
        if (TitleBarClickLogic.IsDoubleClick(
            _lastTitleClickTime,
            _lastTitleClickX,
            _lastTitleClickY,
            now,
            e.Position.X,
            e.Position.Y,
            doubleClickMs,
            doubleClickDistance))
        {
            _lastTitleClickTime = 0;
            HostWindow?.ToggleMaximize();
            return;
        }

        _lastTitleClickTime = now;
        _lastTitleClickX = e.Position.X;
        _lastTitleClickY = e.Position.Y;
    }

    private void OnTitleDragPointerCancel(PointerEvent e)
    {
        if (e.PointerId != _titlePointerId)
        {
            return;
        }

        _titlePointerDown = false;
        _titleDragStarted = false;
        _titleDragTarget?.ReleasePointerCapture(e.PointerId);
    }

    private static Div WindowButton(AwAUI.Svg.SvgDocument icon, string aria, string region, Action onClick, bool close)
    {
        var button = new Div
        {
            Class = "wt-win-btn" + (close ? " close" : string.Empty),
            Role = Role.Button,
            TabIndex = 0,
            AriaLabel = aria,
            Children =
            [
                UiKit.Icon(icon, 16),
                new Div { Class = "wt-tip wt-tip-end", Children = [new Text(aria)] },
            ],
        };
        button.Attributes["data-window-region"] = region;
        button.Attributes["title"] = aria;
        button.OnClick = e =>
        {
            e.StopPropagation();
            onClick();
        };
        return button;
    }

    private static Node? BuildClassicMenuBar(AppModel model, UiState ui) => Overlays.BuildClassicMenuBar(model, ui);

    private Node BuildTabs(AppModel model, UiState ui)
    {
        (AppPage Page, string Label, AwAUI.Svg.SvgDocument Icon, string Shortcut)[] tabs =
        [
            (AppPage.Processes, "进程", WtIcons.Apps, "Ctrl+1"),
            (AppPage.Performance, "性能", WtIcons.Cpu, "Ctrl+2"),
            (AppPage.Services, "服务", WtIcons.Server, "Ctrl+3"),
            (AppPage.Startup, "启动", WtIcons.Rocket, "Ctrl+4"),
            (AppPage.Connections, "连接", WtIcons.Plug, "Ctrl+5"),
            (AppPage.History, "历史", WtIcons.History, "Ctrl+6"),
        ];

        var bar = new Div { Class = "wt-tabs", Role = Role.TabList, AriaLabel = "页面" };
        foreach ((AppPage page, string label, AwAUI.Svg.SvgDocument icon, string shortcut) in tabs)
        {
            AppPage captured = page;
            string tabContext = page == AppPage.Startup ? "nav" : string.Empty;
            string tabLabel = Loc.T(label, tabContext);
            string tipText = Loc.T(label + " (" + shortcut + ")", tabContext);
            var tab = new Div
            {
                Class = "wt-tab" + (ui.Page == page ? " active" : string.Empty),
                Role = Role.Tab,
                TabIndex = 0,
                AriaLabel = tabLabel,
                Children =
                [
                    UiKit.Icon(icon, 16),
                    new Text(tabLabel),
                    new Div { Class = "wt-tip", Children = [new Text(tipText)] },
                ],
            };
            tab.Attributes["title"] = tipText;

            tab.OnClick = e =>
            {
                e.StopPropagation();
                model.SetPage(captured);
            };
            bar.Children.Add(tab);
        }

        bar.Children.Add(new Div
        {
            Class = "wt-sampling",
            Children =
            [
                new Span { Class = "wt-pulse-dot" + (ui.Paused ? " paused" : string.Empty) },
                new Text(ui.Paused ? "已暂停 · 保留最后快照" : string.Create(CultureInfo.InvariantCulture, $"实时采样 · {ui.IntervalSeconds:0.#} 秒")),
            ],
        });
        return bar;
    }

    private bool ShouldAnimatePage(AppModel model, UiState ui)
    {
        bool allowed = AutoRefresh && !model.Settings.Appearance.ReduceMotion;
        long now = Environment.TickCount64;
        if (allowed && _lastMotionPage is { } previous && previous != ui.Page)
        {
            _pageMotionStart = now;
        }

        _lastMotionPage = ui.Page;
        return allowed && _pageMotionStart > 0 && now - _pageMotionStart < 220;
    }

    private Node BuildContent(AppModel model, UiState ui, bool animateIn)
    {
        if (_contentPage is { } previousPage && previousPage != ui.Page)
        {
            ReleasePageCacheFor(ui.Page);
        }

        _contentPage = ui.Page;
        var content = new Div { Class = "wt-content" + (animateIn ? " wt-motion-page" : string.Empty) };
        switch (ui.Page)
        {
            case AppPage.Processes:
                _processPage ??= new ProcessPage { Model = model, SearchRef = _searchRef };
                _processPage.Model = model;
                _processPage.SearchRef = _searchRef;
                content.Children.Add(_processPage);
                break;
            case AppPage.Performance:
                _performancePage ??= new PerformancePage { Model = model };
                _performancePage.Model = model;
                _performancePage.LiveClock = AutoRefresh;
                content.Children.Add(_performancePage);
                break;
            case AppPage.Services:
                _servicesPage ??= new ServicesPage { Model = model, SearchRef = _searchRef };
                _servicesPage.Model = model;
                _servicesPage.SearchRef = _searchRef;
                content.Children.Add(_servicesPage);
                break;
            case AppPage.Startup:
                _startupPage ??= new StartupPage { Model = model, SearchRef = _searchRef };
                _startupPage.Model = model;
                _startupPage.SearchRef = _searchRef;
                content.Children.Add(_startupPage);
                break;
            case AppPage.Connections:
                _connectionsPage ??= new ConnectionsPage { Model = model, SearchRef = _searchRef };
                _connectionsPage.Model = model;
                _connectionsPage.SearchRef = _searchRef;
                content.Children.Add(_connectionsPage);
                break;
            case AppPage.History:
                _historyPage ??= new HistoryPage { Model = model };
                _historyPage.Model = model;
                content.Children.Add(_historyPage);
                break;
            default:
                content.Children.Add(BuildPlaceholder(ui.Page));
                break;
        }

        _detailHost ??= new DetailSheetHost();
        _detailHost.Model = model;
        _detailHost.AllowMotion = AutoRefresh && !model.Settings.Appearance.ReduceMotion;
        content.Children.Add(_detailHost);
        return content;
    }

    private void ReleasePageCacheFor(AppPage currentPage)
    {
        // Keep the process page warm (the most frequent return target); drop every other page
        // component reference once it leaves the tree so its live resources, charts and event
        // subscriptions become collectable (AOT-M-03).
        if (currentPage != AppPage.Performance)
        {
            _performancePage = null;
        }

        if (currentPage != AppPage.History)
        {
            _historyPage = null;
        }

        if (currentPage != AppPage.Services)
        {
            _servicesPage = null;
        }

        if (currentPage != AppPage.Startup)
        {
            _startupPage = null;
        }

        if (currentPage != AppPage.Connections)
        {
            _connectionsPage = null;
        }
    }

    private static Node BuildPlaceholder(AppPage page)
    {
        _ = page;
        return new Div
        {
            Class = "wt-page",
            Children =
            [
                new Div
                {
                    Class = "wt-placeholder",
                    Children =
                    [
                        new Text("页面不可用") { Class = "wt-placeholder-title" },
                        new Text("无法显示此页面，请从顶部标签切换其他页面。") { Class = "wt-notice-box" },
                    ],
                },
            ],
        };
    }

    internal static Node BuildStatusBar(AppModel model, UiState ui, SnapshotView snapshot)
    {
        var left = new Div { Class = "wt-status-group" };
        string liveClass = ui.Paused ? " paused" : ui.DataStale ? " stale" : string.Empty;
        var liveIndicator = new Div
        {
            Class = "wt-live-ind" + liveClass,
            Children =
            [
                new Span { Class = "wt-live-dot" + liveClass },
                new Text(ui.Paused ? "已暂停" : ui.DataStale ? "数据过期" : "实时"),
            ],
        };
        string sourceSummary = BuildSourceFreshnessSummary(snapshot.SourceStates);
        if (!string.IsNullOrEmpty(sourceSummary))
        {
            liveIndicator.AriaLabel = sourceSummary;
            liveIndicator.Attributes["title"] = sourceSummary;
        }

        left.Children.Add(liveIndicator);

        string updated = snapshot.TimestampUnixMs > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds(snapshot.TimestampUnixMs).ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture)
            : "--:--:--";
        Node BuildPrivilegeBadge() => new Div
        {
            Class = "wt-status-badge",
            Children =
            [
                UiKit.Icon(WtIcons.Shield, 14),
                new Text(model.Runtime.IsElevated ? "管理员" : "标准权限"),
            ],
        };

        left.Children.Add(new Div { Class = "wt-status-sep wt-status-extra" });
        left.Children.Add(new Text("最后更新 " + updated) { Class = "wt-status-extra" });

        bool anyHealth = false;
        for (int i = 0; i < snapshot.Health.Count; i++)
        {
            SourceHealth health = snapshot.Health[i];
            bool primary = health.SourceName is SourceNames.Gpu or SourceNames.EtwNetwork;
            if (!primary && health.State == SourceState.Healthy)
            {
                continue;
            }

            anyHealth = true;
            string stateText = health.State == SourceState.Unavailable ? " 不可用" : health.State == SourceState.Healthy ? " 正常" : " 降级";
            left.Children.Add(new Div
            {
                Class = "wt-status-health" + (health.State == SourceState.Unavailable ? " unavailable" : health.State == SourceState.Healthy ? string.Empty : " degraded"),
                Children =
                [
                    new Span { Class = "wt-health-dot" },
                    new Text(HealthLabel(health.SourceName) + stateText),
                ],
            });
        }

        if (!anyHealth)
        {
            left.Children.Add(new Div
            {
                Class = "wt-status-health",
                Children = [new Span { Class = "wt-health-dot" }, new Text("数据源正常")],
            });
        }

        var right = new Div { Class = "wt-status-group" };
        switch (ui.Page)
        {
            case AppPage.Processes:
                right.Children.Add(new Text(string.Create(CultureInfo.InvariantCulture, $"{snapshot.Rows.Length} 个进程")
                    + (ui.Selected.Count > 0 ? string.Create(CultureInfo.InvariantCulture, $" · 已选 {ui.Selected.Count}") : string.Empty)));
                break;
            case AppPage.Performance:
                right.Children.Add(UiKit.Button("打开资源监视器", model.OpenResourceMonitor, "ghost small", icon: WtIcons.External));
                break;
            case AppPage.Services:
                {
                    IReadOnlyList<ServiceInfo> services = model.Services.Value;
                    int running = 0;
                    for (int i = 0; i < services.Count; i++)
                    {
                        if (services[i].Status == ServiceState.Running)
                        {
                            running++;
                        }
                    }

                    right.Children.Add(UiKit.Button("打开服务", model.OpenServicesConsole, "ghost small", icon: WtIcons.External));
                    right.Children.Add(new Text(string.Create(CultureInfo.InvariantCulture, $"{services.Count} 个服务 · {running} 运行中")
                        + (ui.SelectedServices.Count > 0 ? string.Create(CultureInfo.InvariantCulture, $" · 已选 {ui.SelectedServices.Count}") : string.Empty)));
                    break;
                }
            case AppPage.Startup:
                {
                    IReadOnlyList<StartupItem> items = model.StartupItems.Value;
                    int enabled = 0;
                    for (int i = 0; i < items.Count; i++)
                    {
                        if (items[i].IsEnabled)
                        {
                            enabled++;
                        }
                    }

                    right.Children.Add(new Text(string.Create(CultureInfo.InvariantCulture, $"{items.Count} 个启动项 · {enabled} 已启用 · {items.Count - enabled} 已禁用")
                        + (ui.SelectedStartup.Count > 0 ? string.Create(CultureInfo.InvariantCulture, $" · 已选 {ui.SelectedStartup.Count}") : string.Empty)));
                    break;
                }
            case AppPage.Connections:
                {
                    IReadOnlyList<ConnectionInfo> connections = model.Connections.Value;
                    int listen = 0;
                    int established = 0;
                    int udp = 0;
                    for (int i = 0; i < connections.Count; i++)
                    {
                        ConnectionInfo item = connections[i];
                        if (item.Protocol == ConnectionProtocol.Udp)
                        {
                            udp++;
                        }
                        else if (item.State == ConnectionState.Listen)
                        {
                            listen++;
                        }
                        else if (item.State == ConnectionState.Established)
                        {
                            established++;
                        }
                    }

                    right.Children.Add(new Text(string.Create(CultureInfo.InvariantCulture, $"监听 {listen} · 已建立 {established} · UDP {udp}")
                        + (ui.SelectedConnections.Count > 0 ? string.Create(CultureInfo.InvariantCulture, $" · 已选 {ui.SelectedConnections.Count}") : string.Empty)));
                    break;
                }
            default:
                break;
        }

        // The privilege badge is always the rightmost status item on every page;
        // shortcuts and page counts stay to its left so the bottom-right corner is non-interactive.
        right.Children.Add(BuildPrivilegeBadge());

        return new Div
        {
            Class = "wt-statusbar",
            Children = [left, right],
        };
    }

    /// <summary>
    /// Builds the per-source freshness/age detail shown in the status bar live-indicator tooltip
    /// and accessible label. Keeps ADR-0035's visual contract: no banners and no row graying.
    /// </summary>
    private static string BuildSourceFreshnessSummary(IReadOnlyList<SourceSnapshotState> states)
    {
        if (states.Count == 0)
        {
            return string.Empty;
        }

        var inv = CultureInfo.InvariantCulture;
        var builder = new StringBuilder();
        builder.Append(Loc.T("数据源"));
        builder.Append(Loc.IsEnglish ? ": " : "：");
        string freshText = Loc.T("新鲜");
        string staleText = Loc.T("过期");
        string unavailableText = Loc.T("不可用");
        for (int i = 0; i < states.Count; i++)
        {
            SourceSnapshotState state = states[i];
            if (i > 0)
            {
                builder.Append(" · ");
            }

            string status = state.Status == SourceFreshness.Fresh
                ? freshText
                : state.Status == SourceFreshness.Stale ? staleText : unavailableText;
            string label = Loc.T(HealthLabel(state.SourceName));
            builder.Append(inv, $"{label} {status}");
            if (state.Status != SourceFreshness.Unavailable)
            {
                builder.Append(inv, $" ({state.AgeMs} ms)");
            }
        }

        return builder.ToString();
    }

    private static string HealthLabel(string sourceName) => sourceName switch
    {
        SourceNames.NtSnapshot => "NT 快照",
        SourceNames.Gpu => "GPU",
        SourceNames.EtwNetwork => "ETW",
        SourceNames.Disk => "磁盘",
        SourceNames.Network => "网络",
        SourceNames.Battery => "电池",
        SourceNames.WorkUnit => "Work Unit",
        _ => sourceName,
    };

    private bool OverlayEnterMotion(string key, bool open, bool allowMotion)
    {
        if (!open)
        {
            _openOverlays.Remove(key);
            _overlayOpenedAt.Remove(key);
            return false;
        }

        long now = Environment.TickCount64;
        if (_openOverlays.Add(key))
        {
            _overlayOpenedAt[key] = now;
        }

        return allowMotion && _overlayOpenedAt.TryGetValue(key, out long openedAt) && now - openedAt < 240;
    }

    private Node BuildOverlays(AppModel model, UiState ui)
    {
        var layer = new Div { Class = "wt-overlay-layer" };
        bool allowMotion = AutoRefresh && !model.Settings.Appearance.ReduceMotion;
        bool paletteIn = OverlayEnterMotion("palette", ui.PaletteOpen, allowMotion);
        bool settingsIn = OverlayEnterMotion("settings", ui.SettingsOpen, allowMotion);
        bool legalIn = OverlayEnterMotion("legal", ui.LegalDocument is not null, allowMotion);
        bool shortcutsIn = OverlayEnterMotion("shortcuts", ui.ShortcutsOpen, allowMotion);
        bool newTaskIn = OverlayEnterMotion("new-task", ui.NewTaskOpen, allowMotion);
        bool confirmIn = OverlayEnterMotion("confirm", ui.Confirm is not null, allowMotion);
        bool actionConfirmIn = OverlayEnterMotion("action-confirm", ui.ActionConfirm is not null, allowMotion);
        bool columnsIn = OverlayEnterMotion("columns", ui.ColumnDialogOpen, allowMotion);
        bool occupancyIn = OverlayEnterMotion("occupancy", ui.FileOccupancyOpen, allowMotion);
        bool advancedIn = OverlayEnterMotion("advanced", ui.AdvancedKey is not null, allowMotion);
        bool updatePromptIn = OverlayEnterMotion("update-prompt", ui.UpdatePromptOpen, allowMotion);
        bool menuOpen = ui.ContextMenu is not null || ui.AppMenuOpen || ui.ClassicMenu is not null;
        if (menuOpen)
        {
            var backdrop = new Div
            {
                Style = "position:absolute;inset:0;z-index:60;background:transparent;",
                OnPointerDown = e =>
                {
                    e.StopPropagation();
                    model.CloseMenus();
                },
            };
            layer.Children.Add(backdrop);
        }

        if (ui.AppMenuOpen)
        {
            layer.Children.Add(Overlays.BuildAppMenu(model));
        }

        if (ui.ContextMenu is { } contextMenu)
        {
            layer.Children.Add(Overlays.BuildContextMenu(model, contextMenu));
        }

        if (ui.PaletteOpen)
        {
            _paletteOverlay ??= new PaletteOverlay();
            _paletteOverlay.Model = model;
            _paletteOverlay.InputRef = _paletteRef;
            _paletteOverlay.AnimateIn = paletteIn;
            layer.Children.Add(_paletteOverlay);
        }

        if (ui.SettingsOpen)
        {
            _settingsPane ??= new SettingsPane();
            _settingsPane.Model = model;
            _settingsPane.RequestedCategory = ui.SettingsCategory;
            _settingsPane.AnimateIn = settingsIn;
            layer.Children.Add(_settingsPane);
        }

        if (ui.LegalDocument is { } legalDocument)
        {
            layer.Children.Add(Overlays.BuildLegalDocument(model, legalDocument, legalIn));
        }

        if (ui.ShortcutsOpen)
        {
            layer.Children.Add(Overlays.BuildShortcuts(model, shortcutsIn));
        }

        if (ui.NewTaskOpen)
        {
            layer.Children.Add(Overlays.BuildNewTask(model, ui, newTaskIn));
        }

        if (ui.Confirm is { } confirm)
        {
            layer.Children.Add(Overlays.BuildConfirm(model, confirm, confirmIn));
        }

        if (ui.ActionConfirm is { } actionConfirm)
        {
            layer.Children.Add(Overlays.BuildActionConfirm(model, actionConfirm, actionConfirmIn));
        }

        if (ui.ColumnDialogOpen)
        {
            layer.Children.Add(Overlays.BuildColumnDialog(model, ui, columnsIn));
        }

        if (ui.FileOccupancyOpen)
        {
            layer.Children.Add(Overlays.BuildFileOccupancyDialog(model, ui, occupancyIn));
        }

        if (ui.AdvancedKey is not null)
        {
            layer.Children.Add(Overlays.BuildAdvancedDialog(model, ui, advancedIn));
        }

        if (ui.UpdatePromptOpen)
        {
            layer.Children.Add(Overlays.BuildUpdatePrompt(model, ui, updatePromptIn));
        }

        Node? toast = Overlays.BuildToast(ui.Toast, _model);
        if (toast is not null)
        {
            layer.Children.Add(toast);
        }

        return layer;
    }

    // ---- keyboard shortcuts ----

    private void OnPreviewKeyDown(KeyEvent e)
    {
        AppModel? model = _model;
        if (model is null)
        {
            return;
        }

        model.Runtime.Meters.RecordInput();
        UiState ui = model.Ui.Peek();
        bool ctrl = (e.Modifiers & KeyModifiers.Control) != 0;
        bool alt = (e.Modifiers & KeyModifiers.Alt) != 0;
        bool shift = (e.Modifiers & KeyModifiers.Shift) != 0;
        bool editing = e.Target is InputElement;

        if (e.Key == "Escape")
        {
            if (ResizeInteraction.TryCancelActive())
            {
                e.PreventDefault();
                e.StopPropagation();
                return;
            }

            HandleEscape(model, ui);
            e.PreventDefault();
            e.StopPropagation();
            return;
        }

        if (ui.PaletteOpen || ui.SettingsOpen || ui.LegalDocument is not null || ui.ShortcutsOpen || ui.NewTaskOpen || ui.Confirm is not null
            || ui.ActionConfirm is not null || ui.ColumnDialogOpen || ui.FileOccupancyOpen || ui.AdvancedKey is not null
            || ui.UpdatePromptOpen || ui.WindowPickerActive)
        {
            return;
        }

        if (editing)
        {
            if (!ctrl)
            {
                return;
            }

            if (e.Key is "a" or "A" or "c" or "C" or "v" or "V" or "x" or "X" or "z" or "Z")
            {
                return;
            }
        }

        if (ctrl && string.Equals(e.Key, "k", StringComparison.OrdinalIgnoreCase))
        {
            e.PreventDefault();
            model.OpenPalette();
            return;
        }

        if (ctrl && e.Key == ",")
        {
            e.PreventDefault();
            model.OpenSettings();
            return;
        }

        if (ctrl && e.Key == "/")
        {
            e.PreventDefault();
            model.OpenShortcuts();
            return;
        }

        if (ctrl && e.Key is "1" or "2" or "3" or "4" or "5" or "6")
        {
            e.PreventDefault();
            int pageIndex = e.Key[0] - '1';
            if (pageIndex >= 0 && pageIndex < 6)
            {
                model.SetPage((AppPage)pageIndex);
            }

            return;
        }

        if (ctrl && e.Key == "Tab")
        {
            e.PreventDefault();
            int pageIndex = (int)ui.Page + (shift ? -1 : 1);
            pageIndex = (pageIndex % 6 + 6) % 6;
            model.SetPage((AppPage)pageIndex);
            return;
        }

        if (e.Key == "F5")
        {
            e.PreventDefault();
            model.ForceRefresh();
            return;
        }

        if (alt && e.Key is "f" or "F" or "o" or "O" or "v" or "V" or "h" or "H")
        {
            e.PreventDefault();
            if (model.Settings.Appearance.ShowClassicMenuBar)
            {
                string key = e.Key.ToLowerInvariant();
                model.OpenClassicMenu(key switch
                {
                    "f" => "file",
                    "o" => "options",
                    "v" => "view",
                    _ => "help",
                });
            }
            else
            {
                model.ToggleAppMenu();
            }

            return;
        }

        if (ctrl && string.Equals(e.Key, "f", StringComparison.OrdinalIgnoreCase))
        {
            e.PreventDefault();
            if (ui.Page is AppPage.Processes or AppPage.Services or AppPage.Startup or AppPage.Connections)
            {
                _searchRef.Current?.Focus();
            }
            else
            {
                model.SetPage(AppPage.Processes);
                Root?.RequestAfterLayout(() => _searchRef.Current?.Focus());
            }

            return;
        }

        if (e.Key == " " || e.Key == "Space")
        {
            e.PreventDefault();
            model.TogglePause();
            return;
        }

        if (ui.Page != AppPage.Processes)
        {
            HandleManagementPageKey(model, ui, e, ctrl, alt);
            return;
        }

        // Task Manager type-ahead: pressing a letter jumps to the first visible app/process row
        // starting with that letter (typing quickly narrows the prefix; repeating cycles matches).
        if (!ctrl && !alt && !editing && e.Key.Length == 1 && char.IsLetterOrDigit(e.Key[0]))
        {
            HandleTypeAhead(model, e.Key[0]);
            e.PreventDefault();
            e.StopPropagation();
            return;
        }

        if (ctrl && string.Equals(e.Key, "a", StringComparison.OrdinalIgnoreCase))
        {
            e.PreventDefault();
            model.SelectAllVisible(ComputeViewRows(model));
            return;
        }

        if (ctrl && string.Equals(e.Key, "c", StringComparison.OrdinalIgnoreCase))
        {
            if (ui.Selected.Count > 0)
            {
                e.PreventDefault();
                _ = model.CopySelectedAsync(ComputeViewRows(model));
            }

            return;
        }

        if ((e.Key == "Delete" || (alt && string.Equals(e.Key, "e", StringComparison.OrdinalIgnoreCase))) && ui.Selected.Count > 0)
        {
            e.PreventDefault();
            _ = model.RequestBatchCommandAsync(ProcessCommandKind.EndProcess, SelectedRows(model, ui.Selected));
            return;
        }

        if (e.Key == "Enter" && ui.Selected.Count == 1 && ui.ContextMenu is null && ui.AppMenuOpen is false)
        {
            ProcessRowView? row = FindSingleSelected(model, ui.Selected);
            if (row is { } selectedRow)
            {
                e.PreventDefault();
                model.OpenDetail(selectedRow);
            }

            return;
        }

        if (e.Key is "ArrowDown" or "ArrowUp" or "PageDown" or "PageUp" or "Home" or "End")
        {
            e.PreventDefault();
            MoveSelection(model, ui, e.Key);
        }
    }

    private void HandleEscape(AppModel model, UiState ui)
    {
        // Modal surfaces are mutually exclusive (AppModel.ClearModals); this order is the single
        // Esc precedence list: update prompt > confirmations > dialogs > overlays/menus > panels.
        if (ui.UpdatePromptOpen)
        {
            model.HandleUpdatePromptEscape();
        }
        else if (ui.WindowPickerActive)
        {
            model.CancelWindowPicker();
        }
        else if (ui.ActionConfirm is not null)
        {
            model.CancelActionConfirm();
        }
        else if (ui.Confirm is not null)
        {
            model.CancelConfirm();
        }
        else if (ui.ColumnDialogOpen)
        {
            model.CloseColumnDialog();
        }
        else if (ui.FileOccupancyOpen)
        {
            model.CloseFileOccupancyDialog();
        }
        else if (ui.LegalDocument is not null)
        {
            model.CloseLegalDocument();
        }
        else if (ui.PaletteOpen)
        {
            model.ClosePalette();
        }
        else if (ui.SettingsOpen)
        {
            model.CloseSettings();
        }
        else if (ui.ShortcutsOpen)
        {
            model.CloseShortcuts();
        }
        else if (ui.NewTaskOpen)
        {
            model.CloseNewTask();
        }
        else if (ui.AdvancedKey is not null)
        {
            model.CloseAdvancedDialog();
        }
        else if (ui.ContextMenu is not null || ui.AppMenuOpen || ui.ClassicMenu is not null)
        {
            model.CloseMenus();
        }
        else if (ui.DetailOpen)
        {
            model.CloseDetail();
        }
        else if (ui.ServiceDetailName is not null)
        {
            model.CloseServiceDetail();
        }
        else if (ui.StartupDetailId is not null)
        {
            model.CloseStartupDetail();
        }
        else if (ui.ConnectionDetailId is not null)
        {
            model.CloseConnectionDetail();
        }
        else if (ui.GpuEngineMenuSlot >= 0)
        {
            model.CloseGpuEngineMenu();
        }
        else if (!string.IsNullOrEmpty(ui.Search))
        {
            model.SetSearch(string.Empty);
        }
        else if (ui.Selected.Count > 0)
        {
            model.ClearSelection();
        }
    }

    private static ProcessViewRow[] ComputeViewRows(AppModel model) => model.BuildViewRows();

    private static List<ProcessRowView> SelectedRows(AppModel model, HashSet<ProcessKey> selected)
    {
        ProcessRowCollection rows = model.Snapshot.Peek().Rows;
        var result = new List<ProcessRowView>(selected.Count);
        for (int i = 0; i < rows.Length; i++)
        {
            if (selected.Contains(rows[i].Key))
            {
                result.Add(rows[i]);
            }
        }

        return result;
    }

    private static ProcessRowView? FindSingleSelected(AppModel model, HashSet<ProcessKey> selected)
    {
        ProcessRowCollection rows = model.Snapshot.Peek().Rows;
        for (int i = 0; i < rows.Length; i++)
        {
            if (selected.Contains(rows[i].Key))
            {
                return rows[i];
            }
        }

        return null;
    }

    private void HandleManagementPageKey(AppModel model, UiState ui, KeyEvent e, bool ctrl, bool alt)
    {
        if (ui.Page == AppPage.History)
        {
            return;
        }

        if (!ctrl && !alt && e.Key.Length == 1 && char.IsLetterOrDigit(e.Key[0]))
        {
            HandleManagementTypeAhead(model, ui, e.Key[0]);
            e.PreventDefault();
            e.StopPropagation();
            return;
        }

        if (!ctrl && !alt && e.Key is "ArrowDown" or "ArrowUp" or "PageDown" or "PageUp" or "Home" or "End")
        {
            e.PreventDefault();
            MoveManagementSelection(model, ui, e.Key);
            return;
        }

        if (ctrl && string.Equals(e.Key, "a", StringComparison.OrdinalIgnoreCase))
        {
            e.PreventDefault();
            if (ui.Page == AppPage.Services)
            {
                List<ServiceInfo> visible = ServiceViewLogic.Filter(model.Services.Peek(), ui.ServiceSearch, ui.ServiceFilter, ui.ServiceSortKey, ui.ServiceSortDescending);
                model.SelectAllServices(visible);
            }
            else if (ui.Page == AppPage.Startup)
            {
                List<StartupItem> visible = StartupPage.VisibleRows(model, ui);
                model.SelectAllStartup(visible);
            }
            else if (ui.Page == AppPage.Connections)
            {
                List<ConnectionInfo> visible = ConnectionViewLogic.Filter(model.Connections.Peek(), ui.ConnectionSearch, ui.ConnectionFilter);
                model.SelectAllConnections(visible);
            }

            return;
        }

        if (ctrl && string.Equals(e.Key, "c", StringComparison.OrdinalIgnoreCase))
        {
            e.PreventDefault();
            string text = BuildManagementCopyText(model, ui);
            if (text.Length > 0)
            {
                _ = model.CopyTextAndToastAsync(text, "已复制选中项");
            }

            return;
        }

        if (e.Key == "Enter" && ui.ContextMenu is null && ui.AppMenuOpen is false)
        {
            if (ui.Page == AppPage.Services && ui.SelectedServices.Count == 1)
            {
                ServiceInfo? service = FindService(model, ui.SelectedServices);
                if (service is not null)
                {
                    e.PreventDefault();
                    model.OpenServiceDetail(service);
                }
            }
            else if (ui.Page == AppPage.Startup && ui.SelectedStartup.Count == 1)
            {
                StartupItem? item = FindStartup(model, ui.SelectedStartup);
                if (item is not null)
                {
                    e.PreventDefault();
                    model.OpenStartupDetail(item);
                }
            }
            else if (ui.Page == AppPage.Connections && ui.SelectedConnections.Count == 1)
            {
                ConnectionInfo? connection = FindConnection(model, ui.SelectedConnections);
                if (connection is not null)
                {
                    e.PreventDefault();
                    model.OpenConnectionDetail(connection);
                }
            }

            return;
        }

        if ((e.Key == "Delete" || (alt && string.Equals(e.Key, "e", StringComparison.OrdinalIgnoreCase))) && ui.SelectedServices.Count + ui.SelectedStartup.Count + ui.SelectedConnections.Count > 0)
        {
            e.PreventDefault();
            if (ui.Page == AppPage.Services)
            {
                model.RequestServiceBatchAction(ServiceActionKind.Stop, SelectedServices(model, ui.SelectedServices));
            }
            else if (ui.Page == AppPage.Startup)
            {
                model.RequestStartupBatchToggle(false, SelectedStartup(model, ui.SelectedStartup));
            }
            else if (ui.Page == AppPage.Connections)
            {
                model.RequestDisconnectConnections(SelectedConnections(model, ui.SelectedConnections));
            }
        }
    }

    private static ServiceInfo? FindService(AppModel model, HashSet<string> selected)
    {
        IReadOnlyList<ServiceInfo> services = model.Services.Peek();
        for (int i = 0; i < services.Count; i++)
        {
            if (selected.Contains(services[i].Name))
            {
                return services[i];
            }
        }

        return null;
    }

    private static StartupItem? FindStartup(AppModel model, HashSet<string> selected)
    {
        IReadOnlyList<StartupItem> items = model.StartupItems.Peek();
        for (int i = 0; i < items.Count; i++)
        {
            if (selected.Contains(items[i].Id))
            {
                return items[i];
            }
        }

        return null;
    }

    private static ConnectionInfo? FindConnection(AppModel model, HashSet<string> selected)
    {
        IReadOnlyList<ConnectionInfo> connections = model.Connections.Peek();
        for (int i = 0; i < connections.Count; i++)
        {
            if (selected.Contains(connections[i].Id))
            {
                return connections[i];
            }
        }

        return null;
    }

    private static List<ServiceInfo> SelectedServices(AppModel model, HashSet<string> selected)
    {
        var result = new List<ServiceInfo>();
        IReadOnlyList<ServiceInfo> services = model.Services.Peek();
        for (int i = 0; i < services.Count; i++)
        {
            if (selected.Contains(services[i].Name))
            {
                result.Add(services[i]);
            }
        }

        return result;
    }

    private static List<StartupItem> SelectedStartup(AppModel model, HashSet<string> selected)
    {
        var result = new List<StartupItem>();
        IReadOnlyList<StartupItem> items = model.StartupItems.Peek();
        for (int i = 0; i < items.Count; i++)
        {
            if (selected.Contains(items[i].Id))
            {
                result.Add(items[i]);
            }
        }

        return result;
    }

    private static List<ConnectionInfo> SelectedConnections(AppModel model, HashSet<string> selected)
    {
        var result = new List<ConnectionInfo>();
        IReadOnlyList<ConnectionInfo> connections = model.Connections.Peek();
        for (int i = 0; i < connections.Count; i++)
        {
            if (selected.Contains(connections[i].Id))
            {
                result.Add(connections[i]);
            }
        }

        return result;
    }

    private static string BuildManagementCopyText(AppModel model, UiState ui)
    {
        var builder = new StringBuilder();
        if (ui.Page == AppPage.Services)
        {
            foreach (ServiceInfo service in SelectedServices(model, ui.SelectedServices))
            {
                builder.AppendLine(service.DisplayName + "\t" + service.Name + "\t" + ServiceViewLogic.StateText(service.Status) + "\t" + ManagementUi.StartTypeText(service) + "\t" + (service.Pid?.ToString(CultureInfo.InvariantCulture) ?? "—"));
            }
        }
        else if (ui.Page == AppPage.Startup)
        {
            foreach (StartupItem item in SelectedStartup(model, ui.SelectedStartup))
            {
                builder.AppendLine(item.Name + "\t" + (item.IsEnabled ? "已启用" : "已禁用") + "\t" + StartupViewLogic.LocationScopeText(item) + "\t" + SensitiveDisplay.Text(model, item.Command));
            }
        }
        else if (ui.Page == AppPage.Connections)
        {
            foreach (ConnectionInfo item in SelectedConnections(model, ui.SelectedConnections))
            {
                builder.AppendLine(item.ProcessName + "\t" + item.Pid.ToString(CultureInfo.InvariantCulture) + "\t" + ConnectionViewLogic.ProtocolText(item) + "\t"
                    + SensitiveDisplay.Text(model, item.LocalAddress) + "\t" + item.LocalPort.ToString(CultureInfo.InvariantCulture) + "\t"
                    + (item.RemotePort == 0 ? "*" : SensitiveDisplay.Text(model, item.RemoteAddress)) + "\t" + (item.RemotePort == 0 ? "*" : item.RemotePort.ToString(CultureInfo.InvariantCulture)) + "\t"
                    + ConnectionViewLogic.StateText(item));
            }
        }

        return builder.ToString().TrimEnd();
    }

    private static void MoveSelection(AppModel model, UiState ui, string key)
    {
        ProcessViewRow[] viewRows = model.BuildViewRows();
        var indices = new List<int>(viewRows.Length);
        for (int i = 0; i < viewRows.Length; i++)
        {
            if (viewRows[i].IsProcess)
            {
                indices.Add(i);
            }
        }

        if (indices.Count == 0)
        {
            return;
        }

        int current = -1;
        for (int i = 0; i < indices.Count; i++)
        {
            if (ui.Selected.Contains(viewRows[indices[i]].Key))
            {
                current = i;
                break;
            }
        }

        int next = key switch
        {
            "Home" => 0,
            "End" => indices.Count - 1,
            "ArrowDown" => current < 0 ? 0 : Math.Min(indices.Count - 1, current + 1),
            "ArrowUp" => current <= 0 ? 0 : current - 1,
            "PageDown" => current < 0 ? 0 : Math.Min(indices.Count - 1, current + 10),
            "PageUp" => current <= 0 ? 0 : Math.Max(0, current - 10),
            _ => current,
        };

        if (next >= 0)
        {
            model.SelectTypeAheadRow(viewRows, indices[next]);
        }
    }

    private static void MoveManagementSelection(AppModel model, UiState ui, string key)
    {
        if (ui.Page == AppPage.Services)
        {
            List<ServiceInfo> rows = ServiceViewLogic.Filter(model.Services.Peek(), ui.ServiceSearch, ui.ServiceFilter, ui.ServiceSortKey, ui.ServiceSortDescending);
            int current = -1;
            for (int i = 0; i < rows.Count; i++)
            {
                if (ui.SelectedServices.Contains(rows[i].Name))
                {
                    current = i;
                    break;
                }
            }

            int next = NextSelectionIndex(current, rows.Count, key);
            if (next >= 0)
            {
                model.SelectOnlyService(rows[next].Name, ensureVisible: true);
            }

            return;
        }

        if (ui.Page == AppPage.Startup)
        {
            List<StartupItem> rows = StartupPage.VisibleRows(model, ui);
            int current = -1;
            for (int i = 0; i < rows.Count; i++)
            {
                if (ui.SelectedStartup.Contains(rows[i].Id))
                {
                    current = i;
                    break;
                }
            }

            int next = NextSelectionIndex(current, rows.Count, key);
            if (next >= 0)
            {
                model.SelectOnlyStartup(rows[next].Id, ensureVisible: true);
            }

            return;
        }

        if (ui.Page == AppPage.Connections)
        {
            List<ConnectionInfo> rows = ConnectionsPage.VisibleRows(model.Connections.Peek(), ui);
            int current = -1;
            for (int i = 0; i < rows.Count; i++)
            {
                if (ui.SelectedConnections.Contains(rows[i].Id))
                {
                    current = i;
                    break;
                }
            }

            int next = NextSelectionIndex(current, rows.Count, key);
            if (next >= 0)
            {
                model.SelectOnlyConnection(rows[next].Id, ensureVisible: true);
            }
        }
    }

    private static int NextSelectionIndex(int current, int count, string key)
    {
        if (count <= 0)
        {
            return -1;
        }

        return key switch
        {
            "Home" => 0,
            "End" => count - 1,
            "ArrowDown" => current < 0 ? 0 : Math.Min(count - 1, current + 1),
            "ArrowUp" => current <= 0 ? 0 : current - 1,
            "PageDown" => current < 0 ? 0 : Math.Min(count - 1, current + 10),
            "PageUp" => current <= 0 ? 0 : Math.Max(0, current - 10),
            _ => current,
        };
    }

    private void HandleManagementTypeAhead(AppModel model, UiState ui, char pressed)
    {
        long now = Environment.TickCount64;
        if (_mgmtTypeAheadPage != ui.Page || now - _mgmtTypeAheadTimestamp > 1000)
        {
            _mgmtTypeAheadBuffer = string.Empty;
            _mgmtTypeAheadLastIndex = -1;
        }

        _mgmtTypeAheadPage = ui.Page;
        _mgmtTypeAheadTimestamp = now;
        _mgmtTypeAheadBuffer += char.ToLowerInvariant(pressed);

        List<ServiceInfo>? services = null;
        List<StartupItem>? startups = null;
        List<ConnectionInfo>? connections = null;
        var names = new List<string>();
        if (ui.Page == AppPage.Services)
        {
            services = ServiceViewLogic.Filter(model.Services.Peek(), ui.ServiceSearch, ui.ServiceFilter, ui.ServiceSortKey, ui.ServiceSortDescending);
            for (int i = 0; i < services.Count; i++)
            {
                ServiceInfo service = services[i];
                names.Add(string.IsNullOrWhiteSpace(service.DisplayName) ? service.Name : service.DisplayName);
            }
        }
        else if (ui.Page == AppPage.Startup)
        {
            startups = StartupPage.VisibleRows(model, ui);
            for (int i = 0; i < startups.Count; i++)
            {
                names.Add(startups[i].Name);
            }
        }
        else if (ui.Page == AppPage.Connections)
        {
            connections = ConnectionsPage.VisibleRows(model.Connections.Peek(), ui);
            for (int i = 0; i < connections.Count; i++)
            {
                names.Add(ProcessNameUi.ConnectionTitle(connections[i]));
            }
        }

        if (names.Count == 0)
        {
            return;
        }

        bool repeat = _mgmtTypeAheadBuffer.Length > 1 && AllSameChar(_mgmtTypeAheadBuffer);
        string prefix = repeat ? _mgmtTypeAheadBuffer[..1] : _mgmtTypeAheadBuffer;
        int start = repeat ? _mgmtTypeAheadLastIndex + 1 : 0;
        int match = SelectionLogic.FindTypeAheadIndex(names, prefix, start);
        if (match < 0 && !repeat && _mgmtTypeAheadBuffer.Length > 1)
        {
            match = SelectionLogic.FindTypeAheadIndex(names, _mgmtTypeAheadBuffer[^1..], 0);
        }

        if (match < 0)
        {
            return;
        }

        _mgmtTypeAheadLastIndex = match;
        if (services is not null)
        {
            model.SelectOnlyService(services[match].Name, ensureVisible: true);
        }
        else if (startups is not null)
        {
            model.SelectOnlyStartup(startups[match].Id, ensureVisible: true);
        }
        else if (connections is not null)
        {
            model.SelectOnlyConnection(connections[match].Id, ensureVisible: true);
        }
    }

    private void HandleTypeAhead(AppModel model, char pressed)
    {
        long now = Environment.TickCount64;
        if (now - _typeAheadTimestamp > 1000)
        {
            _typeAheadBuffer = string.Empty;
            _typeAheadLastIndex = -1;
        }

        _typeAheadTimestamp = now;
        _typeAheadBuffer += char.ToLowerInvariant(pressed);
        ProcessViewRow[] rows = ComputeViewRows(model);
        bool repeat = _typeAheadBuffer.Length > 1 && AllSameChar(_typeAheadBuffer);
        string prefix = repeat ? _typeAheadBuffer[..1] : _typeAheadBuffer;
        int start = repeat ? _typeAheadLastIndex + 1 : 0;
        int match = SelectionLogic.FindTypeAheadRow(rows, prefix, start);
        if (match < 0 && !repeat && _typeAheadBuffer.Length > 1)
        {
            match = SelectionLogic.FindTypeAheadRow(rows, _typeAheadBuffer[^1..], 0);
        }

        if (match >= 0)
        {
            _typeAheadLastIndex = match;
            model.SelectTypeAheadRow(rows, match);
        }
    }

    private static bool AllSameChar(string text)
    {
        for (int i = 1; i < text.Length; i++)
        {
            if (text[i] != text[0])
            {
                return false;
            }
        }

        return true;
    }
}
