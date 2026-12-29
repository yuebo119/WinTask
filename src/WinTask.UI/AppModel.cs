using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AwAUI.UI;
using WinTask.Domain;
using WinTask.Engine;

namespace WinTask.UI;

public enum NoticeKind
{
    Info = 0,
    Success = 1,
    Warning = 2,
    Error = 3,
}

public enum CpuChartMode
{
    Overall = 0,
    Logical = 1,
    Numa = 2,
}

public sealed record NoticeAction(string Label, Func<Task> Run);

public sealed record Notice(string Message, NoticeKind Kind, long Id, NoticeAction? Action = null);

public sealed record SnapshotView(
    ProcessRowCollection Rows,
    SystemMetrics System,
    long Sequence,
    long TimestampUnixMs,
    IReadOnlyList<SourceHealth> Health,
    long ReceivedUnixMs)
{
    public static SnapshotView Empty { get; } = new(new ProcessRowCollection(new ProcessColumns(), 0), SystemMetrics.Unavailable, 0, 0, Array.Empty<SourceHealth>(), 0);

    /// <summary>Per-source freshness/timestamps copied from the snapshot side-car (RT-07).</summary>
    public IReadOnlyList<SourceSnapshotState> SourceStates { get; init; } = Array.Empty<SourceSnapshotState>();

    public bool HasData => Sequence > 0;

    public SourceSnapshotState? FindSource(string sourceName)
    {
        for (int i = 0; i < SourceStates.Count; i++)
        {
            if (string.Equals(SourceStates[i].SourceName, sourceName, StringComparison.Ordinal))
            {
                return SourceStates[i];
            }
        }

        return null;
    }
}

public sealed record PendingCommand(ProcessCommand Command, ProcessRow? Target);

public sealed record PendingConfirmation(
    string Title,
    string Message,
    string ConfirmLabel,
    bool Destructive,
    IReadOnlyList<PendingCommand> Commands,
    CommandPolicyContext Context);

public sealed record PendingActionConfirmation(
    string Title,
    string Message,
    string ConfirmLabel,
    bool Destructive,
    Func<Task> Action);

public sealed record ContextMenuItem(
    string Label,
    string? Shortcut = null,
    Action? Invoke = null,
    bool Disabled = false,
    string? DisabledReason = null,
    bool Destructive = false,
    bool Checked = false,
    bool IsSeparator = false,
    IReadOnlyList<ContextMenuItem>? Children = null);

public sealed record ContextMenuModel(
    IReadOnlyList<ContextMenuItem> Items,
    double X = 0,
    double Y = 0,
    string? Title = null);

public enum UpdateUiPhase
{
    Idle,
    Checking,
    UpToDate,
    Available,
    Downloading,
    Ready,
    Installing,
    Failed,
    Unsupported,
}

/// <summary>Engine selected for one of the four GPU engine chart slots on an adapter.</summary>
public readonly record struct GpuEngineSlotChoice(int AdapterIndex, int Slot, string EngineType);

/// <summary>Discrete UI state. Snapshot numbers are kept separately in <see cref="AppModel.Snapshot"/>.</summary>
public sealed record UiState
{
    public AppPage Page { get; init; } = AppPage.Processes;

    public ProcessViewMode ViewMode { get; init; } = ProcessViewMode.Apps;

    public ProcessSort Sort { get; init; } = ProcessSort.Default;

    public string Search { get; init; } = string.Empty;

    public bool Paused { get; init; }

    /// <summary>True when the latest snapshot is older than max(2×interval, 2.5 s) while not paused.</summary>
    public bool DataStale { get; init; }

    public double IntervalSeconds { get; init; } = 1;

    public HashSet<ProcessKey> Selected { get; init; } = [];

    public ProcessKey? Anchor { get; init; }

    public HashSet<string> CollapsedGroups { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Application/background groups explicitly expanded by the user; all other groups default to collapsed.</summary>
    public HashSet<string> ExpandedGroups { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public HashSet<ProcessKey> CollapsedProcesses { get; init; } = [];

    /// <summary>Tree nodes explicitly expanded by the user; tree view defaults to all children collapsed.</summary>
    public HashSet<ProcessKey> ExpandedProcesses { get; init; } = [];

    public bool DetailOpen { get; init; }

    public ProcessKey? DetailKey { get; init; }

    public ProcessMetadata? DetailMetadata { get; init; }

    public string? DetailMetadataError { get; init; }

    public bool PaletteOpen { get; init; }

    public string PaletteQuery { get; init; } = string.Empty;

    public bool AppMenuOpen { get; init; }

    public string? ClassicMenu { get; init; }

    public ContextMenuModel? ContextMenu { get; init; }

    public bool SettingsOpen { get; init; }

    public string SettingsCategory { get; init; } = "appearance";

    public bool SettingsWarningHistoryExpanded { get; init; }

    public LegalDocumentKind? LegalDocument { get; init; }

    public bool ShortcutsOpen { get; init; }

    public bool NewTaskOpen { get; init; }

    public string NewTaskPath { get; init; } = string.Empty;

    public string NewTaskArgs { get; init; } = string.Empty;

    public PendingConfirmation? Confirm { get; init; }

    public Notice? Toast { get; init; }

    public int ResourceIndex { get; init; }

    public bool PerfDetail { get; init; }

    /// <summary>Per-adapter engine choices for the four GPU engine chart slots.</summary>
    public IReadOnlyList<GpuEngineSlotChoice> GpuEngineChoices { get; init; } = [];

    /// <summary>Whether the GPU overview shows one focused engine chart instead of the four-card grid.</summary>
    public bool GpuSingleEngineView { get; init; }

    public int GpuEngineMenuAdapter { get; init; } = -1;

    public int GpuEngineMenuSlot { get; init; } = -1;

    public HashSet<ProcessColumnKey> HiddenColumns { get; init; } = [];

    public Dictionary<ProcessColumnKey, double> ColumnWidths { get; init; } = [];

    public List<ProcessColumnKey> ColumnOrder { get; init; } = [.. ProcessRow.AllColumns];

    public int SettingsRevision { get; init; }

    public TaskManagerReplacementStatus ReplacementStatus { get; init; } = TaskManagerReplacementStatus.Disabled;

    public string UpdateStatus { get; init; } = string.Empty;

    public UpdateUiPhase UpdatePhase { get; init; } = UpdateUiPhase.Idle;

    public string? UpdateVersion { get; init; }

    public string? UpdateReleaseUrl { get; init; }

    public string? UpdateNotes { get; init; }

    public long UpdateSizeBytes { get; init; }

    public string? UpdatePackagePath { get; init; }

    public string? UpdateSha256 { get; init; }

    public bool UpdateIsSigned { get; init; }

    public int UpdateProgressPercent { get; init; }

    public bool UpdatePromptOpen { get; init; }

    public bool SmartHex { get; init; }

    public int PaletteIndex { get; init; }

    public PaletteScope PaletteScope { get; init; } = PaletteScope.All;

    public int PaletteFocusRevision { get; init; }

    public int PaletteDataRevision { get; init; }

    public CpuChartMode CpuChartMode { get; init; } = CpuChartMode.Overall;

    public int IconRevision { get; init; }

    public double PerfStatsWidth { get; init; } = PerformanceSettings.DefaultStatsWidth;

    public double? PerfSidebarWidth { get; init; }

    /// <summary>Row index the table should bring into view; paired with ScrollRevision to re-trigger.</summary>
    public int ScrollToIndex { get; init; } = -1;

    public int ScrollRevision { get; init; }

    /// <summary>Row key the active management list should bring into view; paired with ManagementScrollRevision.</summary>
    public string? ManagementScrollKey { get; init; }

    public int ManagementScrollRevision { get; init; }

    // ---- 0.2.0 services / startup / connections ----
    public string ServiceSearch { get; init; } = string.Empty;

    public ServiceStatusFilter ServiceFilter { get; init; } = ServiceStatusFilter.All;

    public ServiceSortKey ServiceSortKey { get; init; } = ServiceSortKey.Name;

    public bool ServiceSortDescending { get; init; }

    public HashSet<string> SelectedServices { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public string? ServiceDetailName { get; init; }

    public string StartupSearch { get; init; } = string.Empty;

    public StartupStatusFilter StartupStatusFilter { get; init; } = StartupStatusFilter.All;

    public StartupLocationFilter StartupLocationFilter { get; init; } = StartupLocationFilter.All;

    public StartupSortKey StartupSortKey { get; init; } = StartupSortKey.Name;

    public bool StartupSortDescending { get; init; }

    public HashSet<string> SelectedStartup { get; init; } = new(StringComparer.Ordinal);

    public string? StartupDetailId { get; init; }

    public string ConnectionSearch { get; init; } = string.Empty;

    public ConnectionFilter ConnectionFilter { get; init; } = ConnectionFilter.All;

    public ConnectionSortKey ConnectionSortKey { get; init; } = ConnectionSortKey.Process;

    public bool ConnectionSortDescending { get; init; }

    public bool ConnectionGrouped { get; init; }

    public HashSet<string> CollapsedConnectionGroups { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public bool ConnectionHideSystem { get; init; }

    public HashSet<string> SelectedConnections { get; init; } = new(StringComparer.Ordinal);

    public string? ConnectionDetailId { get; init; }

    // ---- 0.2.0 file occupancy ----
    public bool FileOccupancyOpen { get; init; }

    public string FileOccupancyPath { get; init; } = string.Empty;

    public bool FileOccupancyRecursive { get; init; } = true;

    public bool FileOccupancyBusy { get; init; }

    public int FileOccupancyPercent { get; init; }

    public string FileOccupancyStage { get; init; } = string.Empty;

    public FileOccupancyResult? FileOccupancyResult { get; init; }

    public string? FileOccupancyError { get; init; }

    // ---- 0.2.0 columns / resource display / sheet / advanced ops ----
    public bool ColumnDialogOpen { get; init; }

    public string ColumnDialogSearch { get; init; } = string.Empty;

    public string ColumnDialogCategory { get; init; } = "all";

    public ResourceDisplayMode ResourceMode { get; init; } = ResourceDisplayMode.Actual;

    public double DetailSheetWidth { get; init; } = ResizeConstraints.SheetDefaultWidth;

    public double DetailSheetHeightPercent { get; init; } = ResizeConstraints.SheetDefaultHeightPercent;

    public ProcessKey? AdvancedKey { get; init; }

    public ProcessAdvancedOptions? AdvancedOptions { get; init; }

    public string? AdvancedError { get; init; }

    public ulong AdvancedAffinityMask { get; init; }

    public IoPriorityLevel AdvancedIoPriority { get; init; } = IoPriorityLevel.Normal;

    public int AdvancedMemoryPriority { get; init; } = 5;

    public HashSet<int> AdvancedCpuSets { get; init; } = [];

    public bool WindowPickerActive { get; init; }

    public bool ShowKernelTime { get; init; }

    public PendingActionConfirmation? ActionConfirm { get; init; }

    // ---- 0.3.0 history / diagnosis / advanced diagnostics ----
    public HistoryRangePreset HistoryRange { get; init; } = HistoryRangePreset.Hour24;

    public HistoryMetricKind HistoryMetric { get; init; } = HistoryMetricKind.Cpu;

    public bool HistoryCompare { get; init; }

    public long? HistoryReplayAtUnixMs { get; init; }

    public string HistorySearch { get; init; } = string.Empty;

    public bool HistoryWatchedOnly { get; init; }

    public HashSet<string> DismissedDiagnosisRules { get; init; } = new(StringComparer.Ordinal);

    public string? AdvancedDiagnosticsKey { get; init; }

    public bool RuleEditorOpen { get; init; }

    public string RuleDraftName { get; init; } = string.Empty;

    public string RuleDraftPattern { get; init; } = string.Empty;

    public RuleMatchKind RuleDraftMatchKind { get; init; } = RuleMatchKind.Name;

    public RuleActionKind RuleDraftActionKind { get; init; } = RuleActionKind.Priority;

    public ProcessPriorityLevel RuleDraftPriority { get; init; } = ProcessPriorityLevel.BelowNormal;

    public bool RuleDraftEfficiencyEnabled { get; init; } = true;
}

/// <summary>
/// UI state container and command facade. All mutations go through state updates so the AwAUI
/// reconciler refreshes only the affected components.
/// </summary>
public sealed partial class AppModel
{
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private readonly int _uiThreadId = Environment.CurrentManagedThreadId;
    private readonly Lock _refreshGate = new();
    private SnapshotLease? _snapshotLease;
    private SnapshotLease? _retiredSnapshotLease;
    private double _lastGcPauseMs = -1;
    private long _lastHistorySequence = -1;
    private long _noticeSequence;
    private int _disposed;
    private CancellationTokenSource? _updateCancellation;
    private readonly CancellationTokenSource _lifecycleCts = new();
    private long _updateDownloadGeneration;
    private long _updateInstallGeneration;
    private long _settingsSaveGeneration;
    private CancellationTokenSource? _occupancyCancellation;
    private CancellationTokenSource? _windowPickerCancellation;
    private long _windowPickerGeneration;
    private long _advancedQueryId;
    private long _detailMetadataQueryId;
    private UpdateRelease? _pendingRelease;
    private PreparedUpdate? _preparedUpdate;
    private ProcessKey? _detailHistoryKey;
    private string? _detailStructureToken;
    private ProcessKey? _hoveredKey;
    private Dictionary<ViewOrderKey, int>? _frozenOrder;
    private Dictionary<ViewOrderKey, int>? _lastOrder;
    private ProcessViewRow[]? _lastRows;
    private ProcessViewRow[]? _viewFresh;
    private SnapshotView? _viewSnapshot;
    private string? _viewSearch;
    private ProcessSort _viewSort;
    private ProcessViewMode _viewViewMode;
    private ProcessGroupingMode _viewGroupingMode;
    private ProcessPartitionMode _viewPartitionMode;
    private IReadOnlySet<string>? _viewCollapsedGroups;
    private IReadOnlySet<string>? _viewExpandedGroups;
    private IReadOnlySet<ProcessKey>? _viewExpandedProcesses;
    private bool _viewEnglish;
    private ProcessKey[]? _viewInputKeys;
    private Dictionary<ProcessKey, int>? _viewOrderRanks;
    private string? _lastGroupClickKey;
    private long _lastGroupClickTime;
    private ProcessKey? _lastTreeClickKey;
    private long _lastTreeClickTime;
    private ProcessViewLogic.ProcessGroupingModel? _groupingModel;
    private SnapshotView? _groupingModelSnapshot;
    private ProcessGroupingMode _groupingModelMode;

    /// <summary>Number of grouping-model rebuilds; diagnostic guard for snapshot/model caching tests.</summary>
    public int GroupingModelBuildCount { get; private set; }

    /// <summary>Number of snapshots that kept the grouping structure and only refreshed rows.</summary>
    public int GroupingModelReuseCount { get; private set; }

    /// <summary>Number of full filter/sort view rebuilds (diagnostics/Headless assertion).</summary>
    public int ViewRebuildCount { get; private set; }

    /// <summary>Number of List-view refreshes that rebound cached row order without re-sorting.</summary>
    public int ViewOrderReuseCount { get; private set; }

    /// <summary>Rollback/A-B switch for cached List-view order reuse; disabling forces the legacy rebuild path.</summary>
    public bool ListOrderReuseEnabled { get; set; } = true;
    private List<ProcessColumnKey>? _visibleColumns;
    private List<ProcessColumnKey>? _visibleColumnsOrder;
    private HashSet<ProcessColumnKey>? _visibleColumnsHidden;
    private bool _freezeCriteriaSet;
    private ProcessSort _freezeSort;
    private string _freezeSearch = string.Empty;
    private ProcessViewMode _freezeViewMode;
    private ProcessGroupingMode _freezeGroupingMode;
    private ProcessPartitionMode _freezePartitionMode;
    private HashSet<string>? _freezeCollapsedGroups;
    private HashSet<string>? _freezeExpandedGroups;
    private HashSet<ProcessKey>? _freezeExpandedProcesses;
    private long _lastServicesRefreshMs;
    private long _lastConnectionsRefreshMs;
    private int _servicesLoadInFlight;
    private int _startupLoadInFlight;
    private int _connectionsLoadInFlight;
    private long _occupancyQueryId;
    private long _detailSignatureQueryId;
    private long _detailWaitChainQueryId;
    private long _detailVirtualizationQueryId;
    private long _detailServicesQueryId;
    private long _detailWindowsQueryId;
    private ProcessKey? _detailWindowsKey;
    private ProcessKey? _detailServicesKey;
    private readonly Lock _warningHistoryGate = new();
    private readonly HashSet<string> _activeDiagnosisRules = new(StringComparer.Ordinal);

    public AppModel(AppRuntime runtime, AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(settings);
        Runtime = runtime;
        Settings = settings.Normalize();

        ColumnConfig columns = ReadColumns(Settings.ProcessTable);
        var initial = new UiState
        {
            Page = Settings.Startup.DefaultPage is AppPage.Performance ? AppPage.Performance : AppPage.Processes,
            ViewMode = Settings.ProcessTable.ViewMode,
            Sort = new ProcessSort(Settings.ProcessTable.SortKey, Settings.ProcessTable.SortDescending),
            IntervalSeconds = Settings.Refresh.ForegroundIntervalSeconds,
            Paused = Settings.Refresh.Paused == 1,
            ColumnOrder = columns.Order,
            HiddenColumns = columns.Hidden,
            ColumnWidths = columns.Widths,
            PerfStatsWidth = Settings.Performance.StatsWidth,
            PerfSidebarWidth = Settings.Performance.SidebarWidth,
            ReplacementStatus = runtime.TaskManagerReplacement?.GetStatus() ?? TaskManagerReplacementStatus.Disabled,
            ResourceMode = Settings.ProcessTable.ResourceDisplayMode,
            DetailSheetWidth = Settings.ProcessTable.DetailSheetWidth,
            DetailSheetHeightPercent = Settings.ProcessTable.DetailSheetHeightPercent,
            ShowKernelTime = Settings.Refresh.ShowKernelTime,
            ConnectionGrouped = Settings.Connections.Grouped,
            ConnectionHideSystem = Settings.Connections.HideSystem,
            CollapsedConnectionGroups = new HashSet<string>(Settings.Connections.CollapsedGroups, StringComparer.OrdinalIgnoreCase),
        };
        Ui = new State<UiState>(initial);
        WarningHistory.Value = Settings.Diagnosis.History.ToArray();
        Icons = new ProcessIconCache(runtime.Icons);
        Icons.IconsUpdated += OnIconsUpdated;

        Runtime.Sampler.SetForegroundInterval(initial.IntervalSeconds);
        Runtime.Sampler.SetBackgroundInterval(Settings.Startup.BackgroundIntervalSeconds);
        Runtime.Sampler.SetPaused(initial.Paused);
        Runtime.BluetoothSource?.SetActive(initial.Page == AppPage.Performance);
        if (initial.Page == AppPage.Performance)
        {
            _ = EnsureHardwareAsync(forceRefresh: false);
        }
    }

    public AppRuntime Runtime { get; }

    public AppSettings Settings { get; private set; }

    /// <summary>Last settings persistence failure message, or null after a successful save.</summary>
    public string? LastSettingsSaveError { get; private set; }

    public bool AutoSave { get; set; } = true;

    internal bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    private void OnIconsUpdated()
    {
        if (IsDisposed)
        {
            return;
        }

        Ui.Update(state => state with { IconRevision = state.IconRevision + 1 });
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        Icons.IconsUpdated -= OnIconsUpdated;
        Icons.Dispose();
        Interlocked.Increment(ref _updateDownloadGeneration);
        Interlocked.Increment(ref _updateInstallGeneration);
        _lifecycleCts.Cancel();
        _lifecycleCts.Dispose();
        _updateCancellation?.Cancel();
        _updateCancellation?.Dispose();
        _updateCancellation = null;
        _occupancyQueryId++;
        _occupancyCancellation?.Cancel();
        _occupancyCancellation?.Dispose();
        _occupancyCancellation = null;
        _windowPickerGeneration++;
        _windowPickerCancellation?.Cancel();
        _windowPickerCancellation?.Dispose();
        _windowPickerCancellation = null;
        lock (_refreshGate)
        {
            _retiredSnapshotLease?.Dispose();
            _retiredSnapshotLease = null;
            _snapshotLease?.Dispose();
            _snapshotLease = null;
        }
    }

    public State<UiState> Ui { get; }

    public State<SnapshotView> Snapshot { get; } = new(SnapshotView.Empty);

    public State<HardwareOverview> Hardware { get; } = new(HardwareOverview.Empty);

    public State<bool> HardwareLoading { get; } = new(false);

    public State<IReadOnlyList<ServiceInfo>> Services { get; } = new(Array.Empty<ServiceInfo>());

    public State<bool> ServicesLoading { get; } = new(false);

    public State<string?> ServicesError { get; } = new((string?)null);

    public State<IReadOnlyList<StartupItem>> StartupItems { get; } = new(Array.Empty<StartupItem>());

    public State<bool> StartupLoading { get; } = new(false);

    public State<string?> StartupError { get; } = new((string?)null);

    public State<IReadOnlyList<ConnectionInfo>> Connections { get; } = new(Array.Empty<ConnectionInfo>());

    public State<bool> ConnectionsLoading { get; } = new(false);

    public State<string?> ConnectionsError { get; } = new((string?)null);

    public State<IReadOnlyList<WindowInfo>> DetailWindows { get; } = new(Array.Empty<WindowInfo>());

    public State<IReadOnlyList<ServiceInfo>> DetailHostedServices { get; } = new(Array.Empty<ServiceInfo>());

    public ProcessIconCache Icons { get; }

    public PerformanceHistory History { get; } = new();


    public NullableRing DetailCpuHistory { get; } = new();

    /// <summary>Bumped on every snapshot refresh while the process detail sheet is open so bound value text stays live.</summary>
    public State<int> DetailLiveRevision { get; } = new(0);

    /// <summary>Bumped only when detail structure/identity/status inputs change, avoiding a full sheet rebuild each tick.</summary>
    public State<int> DetailStructureRevision { get; } = new(0);

    /// <summary>Latest merged row for the open process detail sheet; updated once per snapshot refresh.</summary>
    internal ProcessRow? DetailLiveRow { get; private set; }

    /// <summary>Number of full process detail tree builds (diagnostics/Headless assertion).</summary>
    public int DetailBuildCount { get; internal set; }

    public Func<string, Task>? CopyTextAsync { get; set; }

    public Func<string, Task>? OpenUriAsync { get; set; }

    public Func<Task>? OpenLogsFolderAction { get; set; }

    public Func<Task>? OpenResourceMonitorAsync { get; set; }

    public Func<Task>? RestartElevatedAsync { get; set; }

    public Func<Task>? OpenServicesConsoleAsync { get; set; }

    public Func<bool, Task<string?>>? PickPathAsync { get; set; }

    public Action? RequestExit { get; set; }

    /// <summary>
    /// Installed by the shell when automatic refresh is active: background refresh requests are
    /// marshalled onto the UI thread. Headless tests leave it null and drive the model directly.
    /// </summary>
    public Action<Action>? PostToUi { get; set; }

    /// <summary>
    /// Raised on the UI thread after a new snapshot view has been published to <see cref="Snapshot"/>.
    /// High-frequency pages use it to refresh bound values and paint surfaces without rebuilding the page tree.
    /// </summary>
    public event Action? SnapshotUiRefreshed;

    public Action<AppSettings>? SettingsChanged { get; set; }

    public int RefreshCount { get; private set; }

    public State<HistoryStatus> HistoryStatusState { get; } = new(HistoryStatus.Empty());

    public State<HistoryViewSource> HistorySourceState { get; } = new(HistoryViewSource.Live);

    public State<IReadOnlyList<HistoryFramePoint>> HistoryFrames { get; } = new(Array.Empty<HistoryFramePoint>());

    public State<IReadOnlyList<HistoryFramePoint>> HistoryCompareFrames { get; } = new(Array.Empty<HistoryFramePoint>());

    public State<IReadOnlyList<HistoryProcessAggregate>> HistoryTopProcesses { get; } = new(Array.Empty<HistoryProcessAggregate>());

    public State<IReadOnlyDictionary<string, IReadOnlyList<double?>>> HistoryTopSparklines { get; } = new(new Dictionary<string, IReadOnlyList<double?>>());

    public State<IReadOnlyList<HistoryEvent>> HistoryEvents { get; } = new(Array.Empty<HistoryEvent>());

    public State<HistoryFramePoint?> HistoryReplayFrame { get; } = new((HistoryFramePoint?)null);

    public State<IReadOnlyList<HistoryProcessAggregate>> HistoryReplayProcesses { get; } = new(Array.Empty<HistoryProcessAggregate>());

    public State<bool> HistoryLoading { get; } = new(false);

    public State<string?> HistoryError { get; } = new((string?)null);

    public State<DiagnosisReport> DiagnosisState { get; } = new(DiagnosisReport.Empty());

    public State<IReadOnlyList<WarningHistoryEntry>> WarningHistory { get; } = new(Array.Empty<WarningHistoryEntry>());

    public State<IReadOnlyList<LeakHint>> LeakHints { get; } = new(Array.Empty<LeakHint>());

    public State<WaitChainResult?> DetailWaitChain { get; } = new((WaitChainResult?)null);

    public State<bool> DetailWaitChainLoading { get; } = new(false);

    public State<string?> DetailWaitChainError { get; } = new((string?)null);

    public State<SignatureInfo?> DetailSignature { get; } = new((SignatureInfo?)null);

    public State<bool> DetailSignatureLoading { get; } = new(false);

    public State<string?> DetailSignatureError { get; } = new((string?)null);

    public State<IReadOnlyList<StartupImpact>> StartupImpactState { get; } = new(Array.Empty<StartupImpact>());

    public State<bool> StartupImpactLoading { get; } = new(false);

    public State<string?> StartupImpactError { get; } = new((string?)null);

    public State<RuleRunSummary?> RuleSummary { get; } = new((RuleRunSummary?)null);

    public State<UacVirtualizationInfo?> DetailVirtualization { get; } = new((UacVirtualizationInfo?)null);

    public State<bool> DetailVirtualizationLoading { get; } = new(false);

    public State<string?> DetailVirtualizationError { get; } = new((string?)null);

    public long LastSnapshotSequence => Snapshot.Peek().Sequence;

    public sealed record ColumnConfig(List<ProcessColumnKey> Order, HashSet<ProcessColumnKey> Hidden, Dictionary<ProcessColumnKey, double> Widths);

    public static ColumnConfig ReadColumns(ProcessTableSettings table)
    {
        var order = new List<ProcessColumnKey>();
        // Columns introduced after a saved settings file was written stay hidden until the user enables them.
        var hidden = DefaultHiddenColumns();
        var widths = new Dictionary<ProcessColumnKey, double>();
        if (table.Columns is { Count: > 0 })
        {
            foreach (ProcessColumnSettings column in table.Columns)
            {
                order.Add(column.Key);
                if (column.Visible)
                {
                    hidden.Remove(column.Key);
                }
                else if (column.Key != ProcessColumnKey.Name)
                {
                    hidden.Add(column.Key);
                }

                if (column.Width is { } width)
                {
                    widths[column.Key] = ProcessColumnLayout.ClampWidth(column.Key, width);
                }
            }
        }

        List<ProcessColumnKey> normalized = ProcessColumnLayout.NormalizeOrder(order);
        if (hidden.Contains(ProcessColumnKey.Name))
        {
            hidden.Remove(ProcessColumnKey.Name);
        }

        return new ColumnConfig(normalized, hidden, widths);
    }

    /// <summary>Optional columns (e.g. CPU Utility) stay hidden until the user enables them in 显示列.</summary>
    private static HashSet<ProcessColumnKey> DefaultHiddenColumns()
    {
        var hidden = new HashSet<ProcessColumnKey>();
        foreach (ProcessColumnKey key in ProcessRow.AllColumns)
        {
            bool isDefault = false;
            foreach (ProcessColumnKey visible in ProcessRow.DefaultColumns)
            {
                if (visible == key)
                {
                    isDefault = true;
                    break;
                }
            }

            if (!isDefault)
            {
                hidden.Add(key);
            }
        }

        return hidden;
    }

    public List<ProcessColumnKey> VisibleColumns()
    {
        UiState state = Ui.Peek();
        if (_visibleColumns is not null
            && ReferenceEquals(_visibleColumnsOrder, state.ColumnOrder)
            && ReferenceEquals(_visibleColumnsHidden, state.HiddenColumns))
        {
            return _visibleColumns;
        }

        var visible = new List<ProcessColumnKey>(state.ColumnOrder.Count);
        foreach (ProcessColumnKey key in state.ColumnOrder)
        {
            if (!state.HiddenColumns.Contains(key) || key == ProcessColumnKey.Name)
            {
                visible.Add(key);
            }
        }

        _visibleColumns = visible;
        _visibleColumnsOrder = state.ColumnOrder;
        _visibleColumnsHidden = state.HiddenColumns;
        return visible;
    }

    // ---- snapshot refresh & sampling cadence ----

    public void RefreshFromSnapshot(bool force = false)
    {
        // Single UI writer: background callers are marshalled by the shell; a lock also guards
        // direct test callers from concurrent re-entry without dropping updates.
        if (PostToUi is { } post && Environment.CurrentManagedThreadId != _uiThreadId)
        {
            post(() => RefreshFromSnapshot(force));
            return;
        }

        lock (_refreshGate)
        {
            RefreshFromSnapshotCore(force);
        }
    }

    private void RefreshFromSnapshotCore(bool force)
    {
        if (IsDisposed)
        {
            return;
        }

        UiState ui = Ui.Peek();
        if (ui.Paused && !force)
        {
            return;
        }

        SnapshotLease? lease = Runtime.Snapshots.AcquireLatest();
        if (lease is null)
        {
            return;
        }

        try
        {
            ProcessSnapshot snapshot = lease.Snapshot;
            if (!force && snapshot.Sequence == Snapshot.Peek().Sequence)
            {
                return;
            }

            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            long timestampFrequency = Runtime.TimeProvider.TimestampFrequency;
            double pickupMonotonicMs = timestampFrequency > 0
                ? Runtime.TimeProvider.GetTimestamp() * 1000d / timestampFrequency
                : 0d;
            int count = Math.Min(snapshot.Count, snapshot.Columns.Count);
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            // Project directly over the immutable published columns (no UI-side table copy). The
            // lease keeps the buffer alive until a later refresh swaps in a newer snapshot.
            ProcessColumns columns = snapshot.Columns;
            IReadOnlyList<SourceHealth> health = snapshot.Sources;

            long received = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (snapshot.Sequence != _lastHistorySequence)
            {
                History.Append(
                    snapshot.System,
                    Runtime.Hardware.Cached.Battery,
                    snapshot.SourceStates,
                    snapshot.TimestampUnixMs,
                    snapshot.Sequence);
                _lastHistorySequence = snapshot.Sequence;
            }
            ProcessGroupingMode groupingMode = Settings.ProcessTable.GroupingMode;
            SnapshotView previousView = Snapshot.Peek();
            ProcessViewLogic.ProcessGroupingModel? oldGroupingModel = previousView.HasData
                && _groupingModel is not null
                && ReferenceEquals(_groupingModelSnapshot, previousView)
                && _groupingModelMode == groupingMode
                    ? _groupingModel
                    : null;
            var view = new SnapshotView(new ProcessRowCollection(columns, count), snapshot.System, snapshot.Sequence, snapshot.TimestampUnixMs, health, received)
            {
                SourceStates = snapshot.SourceStates,
            };
            ProcessViewLogic.ProcessGroupingModel? newGroupingModel = null;
            if (groupingMode == ProcessGroupingMode.AppIdentityTree)
            {
                if (_groupingModel is not null
                    && _groupingModelMode == groupingMode
                    && _groupingModel.TryRebase(view.Rows))
                {
                    newGroupingModel = _groupingModel;
                    GroupingModelReuseCount++;
                }
                else
                {
                    newGroupingModel = ProcessViewLogic.BuildGroupingModel(view.Rows);
                    GroupingModelBuildCount++;
                    _groupingModel = newGroupingModel;
                }

                _groupingModelSnapshot = view;
                _groupingModelMode = groupingMode;
            }
            else
            {
                _groupingModel = null;
                _groupingModelSnapshot = null;
                _groupingModelMode = groupingMode;
            }

            HashSet<string>? migratedExpandedGroups = MigrateExpandedGroupsForSnapshot(oldGroupingModel, newGroupingModel, ui);
            SnapshotLease? oldestLease = _retiredSnapshotLease;
            _retiredSnapshotLease = _snapshotLease;
            _snapshotLease = lease;
            lease = null;
            Snapshot.Value = view;
            oldestLease?.Dispose();
            if (migratedExpandedGroups is not null)
            {
                UpdateUi(s => s with { ExpandedGroups = migratedExpandedGroups });
            }

            bool stale = !ui.Paused
                && view.HasData
                && MetricFormulas.IsStale(Runtime.TimeProvider.GetUtcNow().ToUnixTimeMilliseconds(), view.TimestampUnixMs, Runtime.Sampler.IntervalMilliseconds);
            if (ui.DataStale != stale)
            {
                UpdateUi(s => s with { DataStale = stale });
            }

            RefreshCount++;
            AppendDetailHistory(columns, count, ui);
            PruneSelection(columns, count);
            long refreshAllocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            Runtime.Meters.AddRefreshAllocated(refreshAllocated);
            Runtime.Meters.RefreshAllocationBytes.Add(refreshAllocated);
            Runtime.Meters.UiProjectionMs.Add(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            if (snapshot.PublishMonotonicMs > 0 && pickupMonotonicMs > 0)
            {
                Runtime.Meters.PublishToUiMs.Add(Math.Max(0d, pickupMonotonicMs - snapshot.PublishMonotonicMs));
            }

            if (snapshot.TimestampMonotonicMs > 0 && pickupMonotonicMs > 0)
            {
                Runtime.Meters.DataAgeAtPresentMs.Add(Math.Max(0d, pickupMonotonicMs - snapshot.TimestampMonotonicMs));
            }

            double gcPauseMs = GC.GetTotalPauseDuration().TotalMilliseconds;
            if (_lastGcPauseMs >= 0)
            {
                Runtime.Meters.GcPauseMs.Add(Math.Max(0d, gcPauseMs - _lastGcPauseMs));
            }

            _lastGcPauseMs = gcPauseMs;
            // Complete refresh includes page subscribers (PerformancePage refresh, detail updaters).
            SnapshotUiRefreshed?.Invoke();
            Runtime.Meters.RefreshMs.Add(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
        finally
        {
            lease?.Dispose();
        }
    }

    private HashSet<string>? MigrateExpandedGroupsForSnapshot(
        ProcessViewLogic.ProcessGroupingModel? oldModel,
        ProcessViewLogic.ProcessGroupingModel? newModel,
        UiState ui)
    {
        if (Settings.ProcessTable.GroupingMode != ProcessGroupingMode.AppIdentityTree
            || ui.ExpandedGroups.Count == 0
            || oldModel is null
            || newModel is null
            || ReferenceEquals(oldModel, newModel))
        {
            return null;
        }

        var expanded = new HashSet<string>(ui.ExpandedGroups, StringComparer.OrdinalIgnoreCase);
        var oldKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < oldModel.RowCount; i++)
        {
            ProcessRowView oldRow = oldModel.Rows[i];
            if (!oldModel.TryGetRowGroupKey(oldRow.Key, out string oldKey))
            {
                continue;
            }

            oldKeys.Add(oldKey);
            if (!expanded.Contains(oldKey)
                || !newModel.TryGetRowGroupKey(oldRow.Key, out string newKey)
                || string.Equals(oldKey, newKey, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            expanded.Add(newKey);
        }

        bool changed = false;
        var newKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < newModel.RowCount; i++)
        {
            if (newModel.TryGetRowGroupKey(newModel.Rows[i].Key, out string key))
            {
                newKeys.Add(key);
            }
        }

        foreach (string oldKey in oldKeys)
        {
            if (!newKeys.Contains(oldKey) && expanded.Remove(oldKey))
            {
                changed = true;
            }
        }

        foreach (string key in new List<string>(expanded))
        {
            if (!newKeys.Contains(key) && !key.StartsWith("section:", StringComparison.OrdinalIgnoreCase))
            {
                expanded.Remove(key);
                changed = true;
            }
        }

        return changed ? expanded : null;
    }

    private ProcessViewLogic.ProcessGroupingModel EnsureGroupingModel(SnapshotView snapshot, ProcessGroupingMode groupingMode)
    {
        if (_groupingModel is not null
            && ReferenceEquals(_groupingModelSnapshot, snapshot)
            && _groupingModelMode == groupingMode)
        {
            return _groupingModel;
        }

        _groupingModel = ProcessViewLogic.BuildGroupingModel(snapshot.Rows);
        _groupingModelSnapshot = snapshot;
        _groupingModelMode = groupingMode;
        GroupingModelBuildCount++;
        return _groupingModel;
    }

    /// <summary>Returns the cached grouping model for the current snapshot/mode; used by menus and details.</summary>
    internal ProcessViewLogic.ProcessGroupingModel GetGroupingModel()
    {
        SnapshotView snapshot = Snapshot.Peek();
        ProcessGroupingMode mode = Settings.ProcessTable.GroupingMode;
        return mode == ProcessGroupingMode.AppIdentityTree
            ? EnsureGroupingModel(snapshot, mode)
            : ProcessViewLogic.BuildGroupingModel(snapshot.Rows);
    }

    internal ProcessViewLogic.ProcessGroupMembership? FindGroupMembership(ProcessKey key)
    {
        SnapshotView snapshot = Snapshot.Peek();
        ProcessGroupingMode mode = Settings.ProcessTable.GroupingMode;
        return mode == ProcessGroupingMode.AppIdentityTree
            ? EnsureGroupingModel(snapshot, mode).FindMembership(key)
            : ProcessViewLogic.FindGroupMembership(snapshot.Rows, mode, key);
    }

    internal IReadOnlyList<ProcessViewLogic.ProcessGroupMember> GetGroupMembers(string groupKey)
    {
        SnapshotView snapshot = Snapshot.Peek();
        ProcessGroupingMode mode = Settings.ProcessTable.GroupingMode;
        return mode == ProcessGroupingMode.AppIdentityTree
            ? EnsureGroupingModel(snapshot, mode).GetMembers(groupKey)
            : ProcessViewLogic.GetGroupMembers(snapshot.Rows, mode, groupKey);
    }

    /// <summary>Evaluates snapshot freshness using the documented max(2×interval, 2.5 s) threshold.</summary>
    public bool IsSnapshotStale()
    {
        SnapshotView snapshot = Snapshot.Peek();
        UiState ui = Ui.Peek();
        if (!snapshot.HasData || ui.Paused)
        {
            return false;
        }

        return MetricFormulas.IsStale(
            Runtime.TimeProvider.GetUtcNow().ToUnixTimeMilliseconds(),
            snapshot.TimestampUnixMs,
            Runtime.Sampler.IntervalMilliseconds);
    }

    /// <summary>Called by the shell timer so stale state appears even when sampling stops publishing snapshots.</summary>
    public void TickFreshness()
    {
        bool stale = IsSnapshotStale();
        if (Ui.Peek().DataStale != stale)
        {
            UpdateUi(s => s with { DataStale = stale });
        }
    }

    private void AppendDetailHistory(ProcessColumns columns, int count, UiState ui)
    {
        if (!ui.DetailOpen || ui.DetailKey is not { } detailKey)
        {
            DetailLiveRow = null;
            _detailStructureToken = null;
            return;
        }

        if (_detailHistoryKey != detailKey)
        {
            _detailHistoryKey = detailKey;
            DetailCpuHistory.Reset();
            _detailStructureToken = null;
        }

        double? cpu = null;
        ProcessRow? baseRow = null;
        ProcessKey[] keys = columns.Keys;
        double?[] values = columns.CpuPercents;
        for (int i = 0; i < count; i++)
        {
            if (keys[i].Equals(detailKey))
            {
                cpu = values[i];
                baseRow = columns.Row(i).ToRow();
                break;
            }
        }

        DetailCpuHistory.Add(cpu);
        ProcessRow? displayRow = baseRow is null ? null : UiKit.MergeMetadata(baseRow, ui.DetailMetadata);
        DetailLiveRow = displayRow;
        string structureToken = DetailStructureToken(displayRow);
        if (!string.Equals(structureToken, _detailStructureToken, StringComparison.Ordinal))
        {
            _detailStructureToken = structureToken;
            DetailStructureRevision.Value++;
        }

        DetailLiveRevision.Value++;
    }

    private static string DetailStructureToken(ProcessRow? row)
    {
        if (row is null)
        {
            return "missing";
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{row.Key.Pid}:{row.Key.CreationTime100ns}|{row.Name}|{row.Status}|{row.Is32Bit}|{row.IsElevated}|{row.IsEfficiencyMode}|{row.IsSuspended}|{row.IsProtected}|{row.HasVisibleWindow}|{row.IsCritical}|{row.PriorityClass}|{row.SessionId}|{row.ParentPid}|{row.GroupKey}|{(int)row.IdentitySource}|{row.WorkUnitOwnerPid}|{row.Path}|{row.DisplayName}|{row.ApplicationName}|{row.PackageGroupKey}");
    }

    private void PruneSelection(ProcessColumns columns, int count)
    {
        UiState ui = Ui.Peek();
        if (ui.Selected.Count == 0)
        {
            return;
        }

        var live = new HashSet<ProcessKey>(count);
        ProcessKey[] keys = columns.Keys;
        for (int i = 0; i < count; i++)
        {
            live.Add(keys[i]);
        }

        bool removed = false;
        foreach (ProcessKey key in ui.Selected)
        {
            if (!live.Contains(key))
            {
                removed = true;
                break;
            }
        }

        if (removed)
        {
            var copy = new HashSet<ProcessKey>();
            foreach (ProcessKey key in ui.Selected)
            {
                if (live.Contains(key))
                {
                    copy.Add(key);
                }
            }

            Ui.Value = ui with { Selected = copy };
        }
    }

    public void TogglePause()
    {
        bool paused = !Ui.Peek().Paused;
        Runtime.Sampler.SetPaused(paused);
        UpdateUi(s => s with { Paused = paused, DataStale = paused ? false : s.DataStale });
        Settings.Refresh.Paused = paused ? 1 : 0;
        TickFreshness();
        if (!paused)
        {
            RequestSamplingRefresh();
        }

        _ = SaveSettingsAsync();
    }

    public void SetInterval(double seconds)
    {
        if (seconds is not (0.5 or 1 or 2 or 5))
        {
            seconds = 1;
        }

        Runtime.Sampler.SetForegroundInterval(seconds);
        Settings.Refresh.ForegroundIntervalSeconds = seconds;
        UpdateUi(s => s with { IntervalSeconds = seconds });
        _ = SaveSettingsAsync();
    }

    public void RequestSamplingRefresh()
    {
        _ = RequestSamplingRefreshAsync();
    }

    private async Task RequestSamplingRefreshAsync()
    {
        try
        {
            await Runtime.Sampler.SampleOnceAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Sampling failures are reported via SourceHealth; never crash the UI.
        }
    }

    public void ForceRefresh()
    {
        RequestSamplingRefresh();
        RefreshFromSnapshot(force: true);
        _ = RefreshCurrentPageAsync();
    }

    // ---- discrete navigation & table state ----

    public void UpdateUi(Func<UiState, UiState> updater) => Ui.Update(updater);

    public Action<AppPage>? PageChanged { get; set; }

    private bool _performanceVisible = true;

    /// <summary>
    /// BT-04: the Bluetooth source refreshes only while the performance page is visible and the
    /// main window is not minimized/hidden; leaving the page performs zero platform calls.
    /// </summary>
    public void SetPerformanceVisibility(bool visible)
    {
        _performanceVisible = visible;
        Runtime.BluetoothSource?.SetActive(visible && Ui.Peek().Page == AppPage.Performance);
    }

    public void SetPage(AppPage page)
    {
        AppPage previousPage = Ui.Peek().Page;
        bool leavingHistory = previousPage == AppPage.History && page != AppPage.History;
        UpdateUi(s => s with { Page = page, ContextMenu = null, AppMenuOpen = false, ClassicMenu = null, PaletteOpen = false, GpuEngineMenuAdapter = -1, GpuEngineMenuSlot = -1, HistoryReplayAtUnixMs = leavingHistory ? null : s.HistoryReplayAtUnixMs });
        if (leavingHistory)
        {
            ReleaseHistoryPageState();
        }

        Settings.ProcessTable.SelectedPage = page;
        if (previousPage != page)
        {
            Runtime.BluetoothSource?.SetActive(_performanceVisible && page == AppPage.Performance);
        }

        if (page == AppPage.Performance)
        {
            _ = EnsureHardwareAsync(forceRefresh: false);
        }

        _ = OnPageActivatedAsync(page);
        _ = SaveSettingsAsync();
        if (previousPage != page)
        {
            PageChanged?.Invoke(page);
        }
    }

    public void SetViewMode(ProcessViewMode mode)
    {
        ClearTreeProcessClickTracking();
        UpdateUi(s => s with { ViewMode = mode, ContextMenu = null });
        Settings.ProcessTable.ViewMode = mode;
        _ = SaveSettingsAsync();
    }

    public void SetSort(ProcessSort sort)
    {
        UpdateUi(s => s with { Sort = sort, ContextMenu = null });
        Settings.ProcessTable.SortKey = sort.Key;
        Settings.ProcessTable.SortDescending = sort.Descending;
        _ = SaveSettingsAsync();
    }

    public void ToggleSort(ProcessColumnKey key)
    {
        ProcessSort current = Ui.Peek().Sort;
        ProcessSort next = current.Key == key
            ? new ProcessSort(key, !current.Descending)
            : new ProcessSort(key, key is not (ProcessColumnKey.Name or ProcessColumnKey.Status));
        SetSort(next);
    }

    public void SetSearch(string search) => UpdateUi(s => s with { Search = search ?? string.Empty });

    public void ToggleColumn(ProcessColumnKey key)
    {
        if (key == ProcessColumnKey.Name)
        {
            return;
        }

        UiState ui = Ui.Peek();
        var hidden = new HashSet<ProcessColumnKey>(ui.HiddenColumns);
        if (!hidden.Remove(key))
        {
            hidden.Add(key);
        }

        UpdateUi(s => s with { HiddenColumns = hidden, ContextMenu = null });
        PersistColumns(ui.ColumnOrder, hidden, ui.ColumnWidths);
    }

    public void MoveColumn(ProcessColumnKey key, int direction)
    {
        UiState ui = Ui.Peek();
        List<ProcessColumnKey> order = ProcessColumnLayout.MoveColumn(ui.ColumnOrder, key, direction);
        UpdateUi(s => s with { ColumnOrder = order, ContextMenu = null });
        PersistColumns(order, ui.HiddenColumns, ui.ColumnWidths);
    }

    public void SetColumnWidth(ProcessColumnKey key, double width, bool persist = true)
    {
        UiState ui = Ui.Peek();
        var widths = new Dictionary<ProcessColumnKey, double>(ui.ColumnWidths)
        {
            [key] = ProcessColumnLayout.ClampWidth(key, width),
        };
        Ui.Value = ui with { ColumnWidths = widths };
        if (persist)
        {
            PersistColumns(ui.ColumnOrder, ui.HiddenColumns, widths);
        }
    }

    /// <summary>Replaces all persisted column width overrides (used after resizing the elastic name column).</summary>
    public void ApplyColumnWidths(IReadOnlyDictionary<ProcessColumnKey, double> widths)
    {
        UiState ui = Ui.Peek();
        // Merge into the current complete width map so widths of hidden or non-visible columns
        // survive a drag/commit that only reports the currently laid-out columns.
        var normalized = new Dictionary<ProcessColumnKey, double>(ui.ColumnWidths);
        foreach (KeyValuePair<ProcessColumnKey, double> pair in widths)
        {
            if (double.IsFinite(pair.Value))
            {
                normalized[pair.Key] = ProcessColumnLayout.ClampWidth(pair.Key, pair.Value);
            }
        }

        Ui.Value = ui with { ColumnWidths = normalized };
        PersistColumns(ui.ColumnOrder, ui.HiddenColumns, normalized);
    }

    public void ResetColumnWidth(ProcessColumnKey key)
    {
        UiState ui = Ui.Peek();
        var widths = new Dictionary<ProcessColumnKey, double>(ui.ColumnWidths);
        if (!widths.Remove(key))
        {
            return;
        }

        UpdateUi(s => s with { ColumnWidths = widths, ContextMenu = null });
        PersistColumns(ui.ColumnOrder, ui.HiddenColumns, widths);
    }

    public void ResetColumns()
    {
        var order = ProcessColumnLayout.NormalizeOrder(null);
        var hidden = DefaultHiddenColumns();
        var widths = new Dictionary<ProcessColumnKey, double>();
        UpdateUi(s => s with { ColumnOrder = order, HiddenColumns = hidden, ColumnWidths = widths, Sort = ProcessSort.Default, ContextMenu = null });
        PersistColumns(order, hidden, widths);
        SetSort(ProcessSort.Default);
    }

    public void CommitColumnWidths()
    {
        UiState ui = Ui.Peek();
        PersistColumns(ui.ColumnOrder, ui.HiddenColumns, ui.ColumnWidths);
    }

    private void PersistColumns(List<ProcessColumnKey> order, HashSet<ProcessColumnKey> hidden, Dictionary<ProcessColumnKey, double> widths)
    {
        Settings.ProcessTable.Columns = [];
        foreach (ProcessColumnKey key in ProcessColumnLayout.NormalizeOrder(order))
        {
            Settings.ProcessTable.Columns.Add(new ProcessColumnSettings
            {
                Key = key,
                Visible = key == ProcessColumnKey.Name || !hidden.Contains(key),
                Width = widths.TryGetValue(key, out double width) ? width : null,
            });
        }

        _ = SaveSettingsAsync();
    }

    // ---- selection ----

    public void HandleRowClick(ProcessViewRow[] viewRows, ProcessViewRow clicked, bool ctrl, bool shift)
    {
        if (clicked.IsSection)
        {
            return;
        }

        UiState ui = Ui.Peek();
        ProcessRowCollection all = Snapshot.Peek().Rows;
        if (clicked.IsGroup)
        {
            var selected = ctrl ? new HashSet<ProcessKey>(ui.Selected) : [];
            ProcessGroupingMode mode = Settings.ProcessTable.GroupingMode;
            SelectionLogic.SelectGroup(
                all,
                selected,
                clicked.GroupKey,
                additive: ctrl,
                mode,
                mode == ProcessGroupingMode.AppIdentityTree ? EnsureGroupingModel(Snapshot.Peek(), mode) : null);
            UpdateUi(s => s with { Selected = selected, Anchor = null });
            return;
        }

        var rows = new List<ProcessRowView>(viewRows.Length);
        for (int i = 0; i < viewRows.Length; i++)
        {
            if (viewRows[i].IsProcess)
            {
                rows.Add(viewRows[i].Row);
            }
        }

        var nextSelected = new HashSet<ProcessKey>(ui.Selected);
        ProcessKey? anchor = ui.Anchor;
        SelectionLogic.ApplyClick(rows, nextSelected, ref anchor, clicked.Key, ctrl, shift);
        UpdateUi(s => s with { Selected = nextSelected, Anchor = anchor, ContextMenu = null });
    }

    public void SelectAllVisible(ProcessViewRow[] viewRows)
    {
        var keys = new HashSet<ProcessKey>();
        for (int i = 0; i < viewRows.Length; i++)
        {
            if (viewRows[i].IsProcess)
            {
                keys.Add(viewRows[i].Key);
            }
        }

        UpdateUi(s => s with { Selected = keys });
    }

    /// <summary>Selects the row under a right-click; keeps an existing multi-selection when it already includes the row.</summary>
    public void SelectRowForContext(ProcessViewRow clicked)
    {
        if (clicked.IsSection)
        {
            return;
        }

        UiState ui = Ui.Peek();
        if (clicked.IsGroup)
        {
            var selected = new HashSet<ProcessKey>();
            ProcessGroupingMode mode = Settings.ProcessTable.GroupingMode;
            SelectionLogic.SelectGroup(
                Snapshot.Peek().Rows,
                selected,
                clicked.GroupKey,
                additive: false,
                mode,
                mode == ProcessGroupingMode.AppIdentityTree ? EnsureGroupingModel(Snapshot.Peek(), mode) : null);
            if (!selected.SetEquals(ui.Selected))
            {
                UpdateUi(s => s with { Selected = selected, Anchor = null, ContextMenu = null });
            }

            return;
        }

        if (!ui.Selected.Contains(clicked.Key))
        {
            UpdateUi(s => s with { Selected = [clicked.Key], Anchor = clicked.Key, ContextMenu = null });
        }
    }

    /// <summary>Applies a type-ahead match (process row or app group) and requests the table to scroll it into view.</summary>
    public void SelectTypeAheadRow(ProcessViewRow[] viewRows, int index)
    {
        if (index < 0 || index >= viewRows.Length)
        {
            return;
        }

        ProcessViewRow row = viewRows[index];
        if (row.IsSection)
        {
            return;
        }

        if (row.IsGroup)
        {
            var selected = new HashSet<ProcessKey>();
            ProcessGroupingMode mode = Settings.ProcessTable.GroupingMode;
            SelectionLogic.SelectGroup(
                Snapshot.Peek().Rows,
                selected,
                row.GroupKey,
                additive: false,
                mode,
                mode == ProcessGroupingMode.AppIdentityTree ? EnsureGroupingModel(Snapshot.Peek(), mode) : null);
            UpdateUi(s => s with { Selected = selected, Anchor = null, ScrollToIndex = index, ScrollRevision = s.ScrollRevision + 1, ContextMenu = null });
            return;
        }

        ProcessKey key = row.Key;
        UpdateUi(s => s with { Selected = [key], Anchor = key, ScrollToIndex = index, ScrollRevision = s.ScrollRevision + 1, ContextMenu = null });
    }

    public void ClearSelection() => UpdateUi(s => s with { Selected = [], Anchor = null });

    /// <summary>Tracks group-header double-clicks across UI rebuilds and toggles expansion once.</summary>
    public bool HandleGroupHeaderClick(ProcessViewRow viewRow)
    {
        long now = Environment.TickCount64;
        if (string.Equals(_lastGroupClickKey, viewRow.GroupKey, StringComparison.OrdinalIgnoreCase)
            && now - _lastGroupClickTime >= 0
            && now - _lastGroupClickTime <= 500)
        {
            _lastGroupClickKey = null;
            _lastGroupClickTime = 0;
            ToggleGroupCollapsed(viewRow.GroupKey);
            return true;
        }

        _lastGroupClickKey = viewRow.GroupKey;
        _lastGroupClickTime = now;
        return false;
    }

    public void ClearGroupHeaderClickTracking()
    {
        _lastGroupClickKey = null;
        _lastGroupClickTime = 0;
    }

    /// <summary>Tracks tree-node double-clicks across UI rebuilds and toggles that node once.</summary>
    public bool HandleTreeProcessClick(ProcessViewRow viewRow)
    {
        if (!viewRow.IsProcess || viewRow.ChildCount <= 0)
        {
            return false;
        }

        long now = Environment.TickCount64;
        if (_lastTreeClickKey == viewRow.Key
            && now - _lastTreeClickTime >= 0
            && now - _lastTreeClickTime <= 500)
        {
            _lastTreeClickKey = null;
            _lastTreeClickTime = 0;
            ToggleProcessCollapsed(viewRow.Key);
            return true;
        }

        _lastTreeClickKey = viewRow.Key;
        _lastTreeClickTime = now;
        return false;
    }

    public void ClearTreeProcessClickTracking()
    {
        _lastTreeClickKey = null;
        _lastTreeClickTime = 0;
    }

    public void ToggleGroupCollapsed(string groupKey)
    {
        ClearGroupHeaderClickTracking();
        UiState ui = Ui.Peek();
        if (groupKey.StartsWith("section:", StringComparison.Ordinal))
        {
            var collapsed = new HashSet<string>(ui.CollapsedGroups, StringComparer.OrdinalIgnoreCase);
            bool expanding = collapsed.Remove(groupKey);
            if (!expanding)
            {
                collapsed.Add(groupKey);
            }

            // Collapsing a top-level section also collapses every application/background group inside it;
            // expanding the section later therefore starts with those groups collapsed again.
            var expandedGroups = new HashSet<string>(ui.ExpandedGroups, StringComparer.OrdinalIgnoreCase);
            foreach (string childKey in CollectGroupKeysInSection(ui, groupKey))
            {
                expandedGroups.Remove(childKey);
            }

            UpdateUi(s => s with { CollapsedGroups = collapsed, ExpandedGroups = expandedGroups });
            return;
        }

        var expanded = new HashSet<string>(ui.ExpandedGroups, StringComparer.OrdinalIgnoreCase);
        if (!expanded.Remove(groupKey))
        {
            expanded.Add(groupKey);
        }

        UpdateUi(s => s with { ExpandedGroups = expanded });
    }

    private List<string> CollectGroupKeysInSection(UiState ui, string sectionKey)
    {
        var keys = new List<string>();
        SnapshotView snapshot = Snapshot.Peek();
        ProcessGroupingMode groupingMode = Settings.ProcessTable.GroupingMode;
        ProcessViewLogic.ProcessGroupingModel? groupingModel = groupingMode == ProcessGroupingMode.AppIdentityTree
            ? EnsureGroupingModel(snapshot, groupingMode)
            : null;
        ProcessViewRow[] rows = ProcessViewLogic.BuildView(
            snapshot.Rows,
            null,
            ui.Sort,
            ProcessViewMode.Apps,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            null,
            groupingMode,
            Settings.ProcessTable.PartitionMode,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            null,
            groupingModel);
        string? section = null;
        for (int i = 0; i < rows.Length; i++)
        {
            ProcessViewRow row = rows[i];
            if (row.IsSection)
            {
                section = row.GroupKey;
            }
            else if (row.IsGroup && string.Equals(section, sectionKey, StringComparison.OrdinalIgnoreCase))
            {
                keys.Add(row.GroupKey);
            }
        }

        return keys;
    }

    public void ToggleProcessCollapsed(ProcessKey key)
    {
        ClearTreeProcessClickTracking();
        UiState ui = Ui.Peek();
        var expanded = new HashSet<ProcessKey>(ui.ExpandedProcesses);
        if (!expanded.Remove(key))
        {
            expanded.Add(key);
        }

        UpdateUi(s => s with { ExpandedProcesses = expanded });
    }

    // ---- detail sheet & metadata ----

    public void OpenDetail(ProcessRowView row)
    {
        if (_detailHistoryKey != row.Key)
        {
            _detailHistoryKey = row.Key;
            DetailCpuHistory.Reset();
            DetailCpuHistory.Add(row.CpuPercent);
        }

        DetailLiveRow = row.ToRow();
        _detailStructureToken = DetailStructureToken(DetailLiveRow);
        DetailLiveRevision.Value++;
        UpdateUi(s => s with { DetailOpen = true, DetailKey = row.Key, DetailMetadata = null, DetailMetadataError = null, ContextMenu = null });
        DetailSignature.Value = null;
        DetailSignatureError.Value = null;
        DetailWaitChain.Value = null;
        DetailWaitChainError.Value = null;
        DetailVirtualization.Value = null;
        DetailVirtualizationError.Value = null;
        _ = LoadMetadataAsync(row.Key);
        _ = LoadDetailWindowsAsync(row.Key);
        _ = LoadDetailServicesAsync(row.Key, row.Name);
        _ = LoadDetailSignatureAsync(row.Key);
        if (row.IsSuspended || row.Flags.HasFlag(ProcessFlags.Frozen))
        {
            _ = LoadDetailWaitChainAsync(row.Key);
        }
    }

    public void CloseDetail()
    {
        _detailWindowsKey = null;
        _detailServicesKey = null;
        Interlocked.Increment(ref _detailMetadataQueryId);
        Interlocked.Increment(ref _detailSignatureQueryId);
        Interlocked.Increment(ref _detailWaitChainQueryId);
        Interlocked.Increment(ref _detailVirtualizationQueryId);
        Interlocked.Increment(ref _detailServicesQueryId);
        Interlocked.Increment(ref _detailWindowsQueryId);
        DetailSignatureLoading.Value = false;
        DetailWaitChainLoading.Value = false;
        DetailVirtualizationLoading.Value = false;
        DetailWindows.Value = Array.Empty<WindowInfo>();
        DetailHostedServices.Value = Array.Empty<ServiceInfo>();
        DetailSignature.Value = null;
        DetailSignatureError.Value = null;
        DetailWaitChain.Value = null;
        DetailWaitChainError.Value = null;
        DetailVirtualization.Value = null;
        DetailVirtualizationError.Value = null;
        DetailLiveRow = null;
        _detailStructureToken = null;
        UpdateUi(s => s with { DetailOpen = false, DetailKey = null, DetailMetadata = null, DetailMetadataError = null, ContextMenu = null });
    }

    public async Task LoadMetadataAsync(ProcessKey key)
    {
        long requestId = Interlocked.Increment(ref _detailMetadataQueryId);
        var context = new RequestContext(requestId, 0, key, CancellationToken.None);
        try
        {
            Result<ProcessMetadata> result = await Runtime.Metadata.GetOrResolveAsync(key).ConfigureAwait(false);
            ProcessKey? currentKey = Ui.Peek().DetailKey;
            if (Volatile.Read(ref _detailMetadataQueryId) != requestId
                || !context.IsCurrent(requestId, 0, currentKey)
                || Ui.Peek().DetailKey != key)
            {
                return;
            }

            if (result.IsSuccess)
            {
                ProcessMetadata metadata = result.Value;
                Ui.Update(s => s.DetailKey == key ? s with { DetailMetadata = metadata, DetailMetadataError = null } : s);
            }
            else
            {
                string message = result.Error?.Code == WinTaskErrorCodes.AccessDenied ? "需要管理员权限才能读取该进程的详细信息" : "无法读取详细信息";
                Ui.Update(s => s.DetailKey == key ? s with { DetailMetadataError = message } : s);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (Volatile.Read(ref _detailMetadataQueryId) == requestId && Ui.Peek().DetailKey == key)
            {
                Ui.Update(s => s.DetailKey == key ? s with { DetailMetadataError = "元数据解析失败" } : s);
            }
        }
    }

    // ---- overlays ----

    public void OpenContextMenu(ContextMenuModel menu) =>
        Ui.Update(s => s with { ContextMenu = menu, AppMenuOpen = false, ClassicMenu = null });

    public void CloseMenus() =>
        Ui.Update(s => s with { ContextMenu = null, AppMenuOpen = false, ClassicMenu = null });

    public void ToggleAppMenu() =>
        Ui.Update(s => s with { AppMenuOpen = !s.AppMenuOpen, ContextMenu = null, ClassicMenu = null });

    public void OpenClassicMenu(string menu) =>
        Ui.Update(s => s with { ClassicMenu = s.ClassicMenu == menu ? null : menu, AppMenuOpen = false, ContextMenu = null });

    /// <summary>
    /// Single authoritative reset for mutually exclusive top-level modal surfaces. Every open
    /// path starts from this state so two dialogs/popups can never be visible at the same time;
    /// Esc handling then unwinds exactly the one active modal before falling back to pages.
    /// </summary>
    private static UiState ClearModals(UiState s) => s with
    {
        PaletteOpen = false,
        SettingsOpen = false,
        SettingsWarningHistoryExpanded = false,
        LegalDocument = null,
        ShortcutsOpen = false,
        NewTaskOpen = false,
        ColumnDialogOpen = false,
        FileOccupancyOpen = false,
        FileOccupancyBusy = false,
        AdvancedKey = null,
        AdvancedOptions = null,
        AdvancedError = null,
        UpdatePromptOpen = false,
        Confirm = null,
        ActionConfirm = null,
        WindowPickerActive = false,
        ContextMenu = null,
        AppMenuOpen = false,
        ClassicMenu = null,
    };

    public void OpenSettings(string category = "appearance") =>
        Ui.Update(s => ClearModals(s) with { SettingsOpen = true, SettingsCategory = category });

    public void CloseSettings() => Ui.Update(s => s with { SettingsOpen = false, SettingsWarningHistoryExpanded = false, LegalDocument = null });

    public void SetSettingsCategory(string category) => UpdateUi(s => s with { SettingsCategory = category, LegalDocument = null });

    public async Task RunCleanupNowAsync()
    {
        if (Runtime.LocalDataCleanup is null)
        {
            ShowToast("当前环境不支持本地清理", NoticeKind.Warning);
            return;
        }

        var snapshot = new CleanupSettings
        {
            Trigger = Settings.Cleanup.Trigger,
            StaleTempMinutes = Settings.Cleanup.StaleTempMinutes,
            PeriodicIntervalHours = Settings.Cleanup.PeriodicIntervalHours,
            RemoveOldNativeVersions = Settings.Cleanup.RemoveOldNativeVersions,
        };
        try
        {
            LocalDataCleanupResult result = await DedicatedAsync.RunAsync(WorkDomain.Management, () => Runtime.LocalDataCleanup(snapshot)).ConfigureAwait(false);
            if (result.TotalRemoved == 0)
            {
                ShowToast("没有需要清理的残留文件", NoticeKind.Info);
            }
            else
            {
                ShowToast(
                    $"已清理过期临时文件 {result.TempFilesRemoved} 个、旧原生库目录 {result.NativeVersionsRemoved} 个",
                    NoticeKind.Success);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ShowToast("本地清理失败，请检查目录权限", NoticeKind.Warning);
        }
    }

    public void OpenLegalDocument(LegalDocumentKind document) =>
        Ui.Update(s =>
        {
            // Legal documents are a subordinate dialog of Settings: keep the Settings layer
            // underneath so closing the document returns to the About page.
            bool settingsOpen = s.SettingsOpen;
            string category = s.SettingsCategory;
            bool warningExpanded = s.SettingsWarningHistoryExpanded;
            UiState cleared = ClearModals(s);
            return cleared with
            {
                LegalDocument = document,
                SettingsOpen = settingsOpen,
                SettingsCategory = category,
                SettingsWarningHistoryExpanded = warningExpanded,
            };
        });

    public void CloseLegalDocument() => UpdateUi(s => s with { LegalDocument = null });

    public async Task OpenExternalUrlAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            ShowToast("链接无效", NoticeKind.Warning);
            return;
        }

        if (OpenUriAsync is null)
        {
            ShowToast("当前环境无法打开链接", NoticeKind.Warning);
            return;
        }

        try
        {
            await OpenUriAsync(uri.AbsoluteUri).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ShowToast("无法打开链接", NoticeKind.Warning);
        }
    }

    public async Task OpenLogsFolderAsync()
    {
        if (OpenLogsFolderAction is null)
        {
            ShowToast("当前环境无法打开日志目录", NoticeKind.Warning);
            return;
        }

        try
        {
            await OpenLogsFolderAction().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ShowToast("无法打开日志目录", NoticeKind.Warning);
        }
    }

    public void OpenShortcuts() =>
        Ui.Update(s => ClearModals(s) with { ShortcutsOpen = true });

    public void CloseShortcuts() => UpdateUi(s => s with { ShortcutsOpen = false });

    public void OpenNewTask() =>
        Ui.Update(s => ClearModals(s) with { NewTaskOpen = true, NewTaskPath = string.Empty, NewTaskArgs = string.Empty });

    public void CloseNewTask() => UpdateUi(s => s with { NewTaskOpen = false });

    public void SetNewTaskInput(string path, string args) => UpdateUi(s => s with { NewTaskPath = path, NewTaskArgs = args });

    public void ShowToast(string message, NoticeKind kind = NoticeKind.Info, NoticeAction? action = null)
    {
        if (kind is NoticeKind.Warning or NoticeKind.Error)
        {
            AppendWarningHistory(new WarningHistoryEntry(
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                "toast",
                kind == NoticeKind.Error ? "error" : "warning",
                kind == NoticeKind.Error ? "错误" : "警告",
                message));
            if (!Settings.Diagnosis.ShowToastWarnings)
            {
                return;
            }
        }

        long id = Interlocked.Increment(ref _noticeSequence);
        NoticeAction? wrapped = action is null
            ? null
            : new NoticeAction(action.Label, async () =>
            {
                DismissToast(id);
                try
                {
                    await action.Run().ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    ShowToast("操作失败", NoticeKind.Error);
                }
            });
        Ui.Update(s => s with { Toast = new Notice(message, kind, id, wrapped) });
        int durationMs = action is not null ? 9000 : kind is NoticeKind.Warning or NoticeKind.Error ? 6000 : 3600;
        _ = ClearToastAsync(id, durationMs);
    }

    public void DismissToast(long id) => Ui.Update(s => s.Toast?.Id == id ? s with { Toast = null } : s);

    public void CloseToast(Notice toast)
    {
        ArgumentNullException.ThrowIfNull(toast);
        if (toast.Kind is NoticeKind.Warning or NoticeKind.Error)
        {
            UpdateSettings(s => s.Diagnosis.ShowToastWarnings = false);
        }

        DismissToast(toast.Id);
    }

    private async Task ClearToastAsync(long id, int durationMs)
    {
        await Task.Delay(durationMs).ConfigureAwait(false);
        Ui.Update(s => s.Toast?.Id == id ? s with { Toast = null } : s);
    }

    // ---- settings ----

    public void UpdateSettings(Action<AppSettings> mutate)
    {
        ArgumentNullException.ThrowIfNull(mutate);
        mutate(Settings);
        Settings.Normalize();
        Runtime.Sampler.SetForegroundInterval(Settings.Refresh.ForegroundIntervalSeconds);
        Runtime.Sampler.SetBackgroundInterval(Settings.Startup.BackgroundIntervalSeconds);
        UpdateUi(s => s with
        {
            SettingsRevision = s.SettingsRevision + 1,
            IntervalSeconds = Settings.Refresh.ForegroundIntervalSeconds,
            ResourceMode = Settings.ProcessTable.ResourceDisplayMode,
            DetailSheetWidth = Settings.ProcessTable.DetailSheetWidth,
            DetailSheetHeightPercent = Settings.ProcessTable.DetailSheetHeightPercent,
        });
        SettingsChanged?.Invoke(Settings);
        _ = SaveSettingsAsync();
    }

    public async Task<bool> SaveSettingsAsync(CancellationToken cancellationToken = default)
    {
        if (!AutoSave)
        {
            return true;
        }

        long generation = Interlocked.Increment(ref _settingsSaveGeneration);
        ValueTask<Result<AppSettings>> pending;
        try
        {
            // Capture the immutable snapshot on the caller thread before any await; later UI
            // mutations cannot leak into the snapshot that is about to be written.
            pending = Runtime.SettingsStore.SaveAsync(Settings, cancellationToken);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (generation == Volatile.Read(ref _settingsSaveGeneration))
            {
                LastSettingsSaveError = ex.GetType().Name;
            }

            return false;
        }

        bool success = false;
        await _saveGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            Result<AppSettings> result = await pending.ConfigureAwait(false);
            success = result.IsSuccess;
            if (generation == Volatile.Read(ref _settingsSaveGeneration))
            {
                LastSettingsSaveError = result.IsSuccess ? null : result.Error?.Message ?? "设置保存失败";
            }
        }
        catch (OperationCanceledException)
        {
            if (generation == Volatile.Read(ref _settingsSaveGeneration))
            {
                LastSettingsSaveError = "设置保存已取消";
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Persistence failures are non-fatal; defaults remain in memory and the error is observable.
            if (generation == Volatile.Read(ref _settingsSaveGeneration))
            {
                LastSettingsSaveError = ex.GetType().Name;
            }
        }
        finally
        {
            _saveGate.Release();
        }

        return success;
    }

    /// <summary>
    /// Captures the current settings snapshot and waits up to <paramref name="timeout"/> for it
    /// (and any coalesced earlier save) to reach disk. Returns false on timeout or write failure;
    /// <see cref="LastSettingsSaveError"/> stays observable.
    /// </summary>
    public async Task<bool> FlushSettingsAsync(TimeSpan timeout)
    {
        if (!AutoSave)
        {
            return true;
        }

        TimeSpan bounded = timeout < TimeSpan.Zero ? TimeSpan.Zero : timeout;
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        Task<bool> save = SaveSettingsAsync();
        Task delay = Task.Delay(bounded);
        if (await Task.WhenAny(save, delay).ConfigureAwait(false) != save)
        {
            LastSettingsSaveError = "设置保存超时";
            return false;
        }

        try
        {
            if (!await save.ConfigureAwait(false))
            {
                return false;
            }

            TimeSpan remaining = bounded - stopwatch.Elapsed;
            if (remaining < TimeSpan.Zero)
            {
                remaining = TimeSpan.Zero;
            }

            using var flushCts = new CancellationTokenSource(remaining);
            Task flush = Runtime.SettingsStore.FlushAsync(flushCts.Token);
            Task flushDelay = Task.Delay(remaining);
            if (await Task.WhenAny(flush, flushDelay).ConfigureAwait(false) != flush)
            {
                LastSettingsSaveError = "设置保存超时";
                return false;
            }

            await flush.ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            LastSettingsSaveError = "设置保存超时";
            return false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LastSettingsSaveError = ex.GetType().Name;
            return false;
        }
    }

    public async Task SetAutostartAsync(bool enabled)
    {
        if (Runtime.Autostart is null)
        {
            Settings.Startup.LaunchOnLogin = enabled;
            UpdateSettings(s => s.Startup.LaunchOnLogin = enabled);
            return;
        }

        Result<bool> result = await Runtime.Autostart.SetEnabledAsync(enabled).ConfigureAwait(false);
        if (result.IsSuccess)
        {
            UpdateSettings(s => s.Startup.LaunchOnLogin = enabled);
            ShowToast(enabled ? "已启用登录时启动" : "已关闭登录时启动", NoticeKind.Success);
        }
        else
        {
            UpdateSettings(s => s.Startup.LaunchOnLogin = !enabled);
            ShowToast("无法修改登录启动项", NoticeKind.Error);
        }
    }

    public async Task EnableTaskManagerReplacementAsync()
    {
        if (Runtime.TaskManagerReplacement is null)
        {
            ShowToast("当前环境不支持任务管理器替换", NoticeKind.Warning);
            return;
        }

        CommandOutcome outcome = await Runtime.TaskManagerReplacement.EnableAsync().ConfigureAwait(false);
        if (outcome.Success)
        {
            UpdateSettings(s => s.Permissions.ReplaceTaskManager = true);
        }

        ShowToast(outcome.Message ?? (outcome.Success ? "已启用任务管理器替换" : "启用失败"), outcome.Success ? NoticeKind.Success : NoticeKind.Warning);
        TaskManagerReplacementStatus status = Runtime.TaskManagerReplacement.GetStatus();
        UpdateUi(s => s with { ReplacementStatus = status });
    }

    public async Task DisableTaskManagerReplacementAsync()
    {
        if (Runtime.TaskManagerReplacement is null)
        {
            return;
        }

        CommandOutcome outcome = await Runtime.TaskManagerReplacement.DisableAsync().ConfigureAwait(false);
        if (outcome.Success)
        {
            UpdateSettings(s => s.Permissions.ReplaceTaskManager = false);
        }

        ShowToast(outcome.Message ?? (outcome.Success ? "已恢复任务管理器默认行为" : "恢复失败"), outcome.Success ? NoticeKind.Success : NoticeKind.Warning);
        TaskManagerReplacementStatus status = Runtime.TaskManagerReplacement.GetStatus();
        UpdateUi(s => s with { ReplacementStatus = status });
    }

    public Task CheckForUpdatesAsync() => CheckForUpdatesAsync(fromStartup: false);

    public Task CheckForUpdatesOnStartupAsync() => CheckForUpdatesAsync(fromStartup: true);

    private async Task CheckForUpdatesAsync(bool fromStartup)
    {
        UpdateUiPhase currentPhase = Ui.Peek().UpdatePhase;
        if (currentPhase is UpdateUiPhase.Checking or UpdateUiPhase.Downloading or UpdateUiPhase.Installing)
        {
            return;
        }

        if (fromStartup && (Runtime.Updates is null || !Settings.Update.CheckOnStartup || currentPhase is UpdateUiPhase.Available or UpdateUiPhase.Ready))
        {
            return;
        }

        _updateCancellation?.Dispose();
        _updateCancellation = null;
        _pendingRelease = null;
        _preparedUpdate = null;
        UpdateUi(s => s with
        {
            UpdatePhase = UpdateUiPhase.Checking,
            UpdateStatus = "正在检查 GitHub Releases…",
            UpdateVersion = null,
            UpdateReleaseUrl = null,
            UpdateNotes = null,
            UpdateSizeBytes = 0,
            UpdateProgressPercent = 0,
            UpdatePackagePath = null,
            UpdateSha256 = null,
            UpdateIsSigned = false,
            UpdatePromptOpen = false,
        });

        if (Runtime.Updates is null)
        {
            UpdateUi(s => s with { UpdatePhase = UpdateUiPhase.Unsupported, UpdateStatus = "当前环境不支持更新检查" });
            return;
        }

        try
        {
            UpdateCheckResult result = await Runtime.Updates.CheckForUpdatesAsync(Runtime.Version).ConfigureAwait(false);
            if (result.State == UpdateCheckState.UpdateAvailable && result.Release is not null)
            {
                string version = result.NewVersion ?? result.Release.Version;
                if (fromStartup
                    && !string.IsNullOrEmpty(Settings.Update.DismissedVersion)
                    && string.Equals(Settings.Update.DismissedVersion, version, StringComparison.OrdinalIgnoreCase))
                {
                    UpdateUi(s => s with
                    {
                        UpdatePhase = UpdateUiPhase.UpToDate,
                        UpdateStatus = "已忽略版本 " + version,
                        UpdateVersion = version,
                        UpdatePromptOpen = false,
                    });
                    return;
                }

                _pendingRelease = result.Release;
                UpdateUi(s => s with
                {
                    UpdatePhase = UpdateUiPhase.Available,
                    UpdateStatus = result.Message,
                    UpdateVersion = version,
                    UpdateReleaseUrl = result.Release.ReleaseUrl,
                    UpdateNotes = result.Release.Notes,
                    UpdateSizeBytes = result.Release.SizeBytes,
                    UpdateProgressPercent = 0,
                    UpdatePromptOpen = fromStartup ? false : s.UpdatePromptOpen,
                });
                if (!fromStartup)
                {
                    ShowToast(result.Message, NoticeKind.Success);
                }
            }
            else if (result.State == UpdateCheckState.UpToDate)
            {
                UpdateUi(s => s with { UpdatePhase = UpdateUiPhase.UpToDate, UpdateStatus = result.Message });
                if (!fromStartup)
                {
                    ShowToast(result.Message, NoticeKind.Info);
                }
            }
            else if (result.State == UpdateCheckState.Unsupported)
            {
                UpdateUi(s => s with { UpdatePhase = UpdateUiPhase.Unsupported, UpdateStatus = result.Message });
            }
            else
            {
                UpdateUi(s => s with { UpdatePhase = UpdateUiPhase.Failed, UpdateStatus = result.Message });
                if (!fromStartup)
                {
                    ShowToast(result.Message, NoticeKind.Warning);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            string message = fromStartup ? "启动检查更新失败，可在关于页手动重试" : "检查更新失败，请稍后重试";
            UpdateUi(s => s with { UpdatePhase = UpdateUiPhase.Failed, UpdateStatus = message });
            if (!fromStartup)
            {
                ShowToast(message, NoticeKind.Warning);
            }
        }
    }

    public void ActivateVersionPill()
    {
        UiState state = Ui.Peek();
        switch (state.UpdatePhase)
        {
            case UpdateUiPhase.Available:
                _ = DownloadUpdateAsync();
                break;
            case UpdateUiPhase.Ready:
                if (state.UpdateIsSigned)
                {
                    _ = InstallPreparedUpdateAsync();
                }
                else
                {
                    UpdateUi(s => ClearModals(s) with { UpdatePromptOpen = true });
                }

                break;
            case UpdateUiPhase.Downloading:
                UpdateUi(s => ClearModals(s) with { UpdatePromptOpen = true });
                break;
            case UpdateUiPhase.Failed:
                if (_pendingRelease is not null)
                {
                    _ = RetryUpdateDownloadAsync();
                }
                else
                {
                    _ = CheckForUpdatesAsync();
                }

                break;
            case UpdateUiPhase.Checking:
            case UpdateUiPhase.Installing:
                break;
            default:
                _ = CheckForUpdatesAsync();
                break;
        }
    }

    public async Task DownloadUpdateAsync()
    {
        UpdateRelease? release = _pendingRelease;
        UpdateUiPhase phase = Ui.Peek().UpdatePhase;
        if (release is null || Runtime.Updates is null || phase is not (UpdateUiPhase.Available or UpdateUiPhase.Failed))
        {
            return;
        }

        long requestId = Interlocked.Increment(ref _updateDownloadGeneration);
        _updateCancellation?.Cancel();
        _updateCancellation?.Dispose();
        var cts = new CancellationTokenSource();
        _updateCancellation = cts;
        CancellationToken token = cts.Token;
        UpdateUi(s => s with { UpdatePhase = UpdateUiPhase.Downloading, UpdateProgressPercent = 0, UpdateStatus = "正在下载更新 0%" });
        int lastPercent = -1;
        var progress = new InlineProgress(percent =>
        {
            if (Volatile.Read(ref _updateDownloadGeneration) != requestId || token.IsCancellationRequested)
            {
                return;
            }

            int clamped = Math.Clamp(percent, 0, 100);
            if (clamped == lastPercent)
            {
                return;
            }

            lastPercent = clamped;
            UpdateUi(s => s with
            {
                UpdatePhase = UpdateUiPhase.Downloading,
                UpdateProgressPercent = clamped,
                UpdateStatus = $"正在下载更新 {clamped}%",
            });
        });

        try
        {
            Result<PreparedUpdate> result = await Runtime.Updates.DownloadUpdateAsync(release, progress, token).ConfigureAwait(false);
            if (Volatile.Read(ref _updateDownloadGeneration) != requestId)
            {
                return;
            }

            if (token.IsCancellationRequested || result.Error?.Code == WinTaskErrorCodes.Cancelled)
            {
                UpdateUi(s => s with { UpdatePhase = UpdateUiPhase.Available, UpdateProgressPercent = 0, UpdateStatus = "已取消下载" });
            }
            else if (result.IsSuccess)
            {
                _preparedUpdate = result.Value;
                UpdateUi(s => s with
                {
                    UpdatePhase = UpdateUiPhase.Ready,
                    UpdateProgressPercent = 100,
                    UpdateStatus = $"更新包 v{result.Value.Version} 已下载并通过 SHA-256 校验",
                    UpdateVersion = result.Value.Version,
                    UpdatePackagePath = result.Value.PackagePath,
                    UpdateSha256 = result.Value.Sha256,
                    UpdateIsSigned = result.Value.IsSigned,
                });
                ShowToast("更新已下载并校验完成", NoticeKind.Success);
            }
            else
            {
                string message = result.Error?.Message ?? "更新下载失败";
                UpdateUi(s => s with { UpdatePhase = UpdateUiPhase.Failed, UpdateStatus = message });
                ShowToast(message, NoticeKind.Warning);
            }
        }
        catch (OperationCanceledException)
        {
            if (Volatile.Read(ref _updateDownloadGeneration) == requestId)
            {
                UpdateUi(s => s with { UpdatePhase = UpdateUiPhase.Available, UpdateProgressPercent = 0, UpdateStatus = "已取消下载" });
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (Volatile.Read(ref _updateDownloadGeneration) == requestId)
            {
                UpdateUi(s => s with { UpdatePhase = UpdateUiPhase.Failed, UpdateStatus = "更新下载失败，请稍后重试" });
                ShowToast("更新下载失败，请稍后重试", NoticeKind.Warning);
            }
        }
        finally
        {
            if (ReferenceEquals(_updateCancellation, cts))
            {
                _updateCancellation = null;
            }

            cts.Dispose();
        }
    }

    public void CancelUpdateAsync()
    {
        _updateCancellation?.Cancel();
    }

    public async Task RetryUpdateDownloadAsync()
    {
        if (_pendingRelease is null)
        {
            return;
        }

        UpdateUi(s => s with { UpdatePhase = UpdateUiPhase.Available, UpdateProgressPercent = 0 });
        await DownloadUpdateAsync().ConfigureAwait(false);
    }

    public void DismissUpdatePrompt(bool rememberVersion)
    {
        UiState state = Ui.Peek();
        if (rememberVersion && state.UpdatePhase == UpdateUiPhase.Available && !string.IsNullOrEmpty(state.UpdateVersion))
        {
            string version = state.UpdateVersion!;
            UpdateSettings(s => s.Update.DismissedVersion = version);
        }

        UpdateUi(s => s with { UpdatePromptOpen = false });
    }

    public void CancelUpdatePrompt() => DismissUpdatePrompt(rememberVersion: true);

    public void CloseUpdatePrompt() => DismissUpdatePrompt(rememberVersion: false);

    public void HandleUpdatePromptEscape()
    {
        UiState state = Ui.Peek();
        if (state.UpdatePhase == UpdateUiPhase.Available)
        {
            CancelUpdatePrompt();
        }
        else if (state.UpdatePhase is UpdateUiPhase.Ready or UpdateUiPhase.Failed or UpdateUiPhase.Unsupported or UpdateUiPhase.UpToDate or UpdateUiPhase.Idle)
        {
            CloseUpdatePrompt();
        }
    }

    public bool IsUpdateInstalling => Ui.Peek().UpdatePhase == UpdateUiPhase.Installing;

    public async Task InstallPreparedUpdateAsync()
    {
        PreparedUpdate? prepared = _preparedUpdate;
        if (prepared is null || Runtime.Updates is null || Ui.Peek().UpdatePhase != UpdateUiPhase.Ready || IsDisposed)
        {
            return;
        }

        long generation = Interlocked.Increment(ref _updateInstallGeneration);
        CancellationToken lifecycleToken = _lifecycleCts.Token;
        UpdateUi(s => s with { UpdatePhase = UpdateUiPhase.Installing, UpdateStatus = "正在准备重启并安装更新…" });
        try
        {
            Result<bool> result = await Runtime.Updates.LaunchUpdaterAsync(prepared, lifecycleToken).ConfigureAwait(false);
            if (IsDisposed || generation != Volatile.Read(ref _updateInstallGeneration))
            {
                return;
            }

            if (result.IsSuccess)
            {
                UpdateUi(s => s with { UpdatePhase = UpdateUiPhase.Installing, UpdateStatus = "正在退出并安装更新…" });
                RequestExit?.Invoke();
            }
            else
            {
                string message = result.Error?.Message ?? "无法启动更新程序";
                UpdateUi(s => s with { UpdatePhase = UpdateUiPhase.Ready, UpdateStatus = message });
                ShowToast(message, NoticeKind.Warning);
            }
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed && generation == Volatile.Read(ref _updateInstallGeneration))
            {
                UpdateUi(s => s with { UpdatePhase = UpdateUiPhase.Ready, UpdateStatus = "已取消安装更新" });
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (IsDisposed || generation != Volatile.Read(ref _updateInstallGeneration))
            {
                return;
            }

            UpdateUi(s => s with { UpdatePhase = UpdateUiPhase.Ready, UpdateStatus = "无法启动更新程序" });
            ShowToast("无法启动更新程序", NoticeKind.Warning);
        }
    }

    private sealed class InlineProgress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    // ---- command policy & execution ----

    private bool IsTargetStillPresent(ProcessKey? key)
    {
        if (key is not { } target)
        {
            return true;
        }

        SnapshotView view = Snapshot.Peek();
        if (!view.HasData)
        {
            // Synthetic/unit callers without a published snapshot keep their explicit target check.
            return true;
        }

        ProcessRowCollection rows = view.Rows;
        for (int i = 0; i < rows.Length; i++)
        {
            if (rows[i].Key.Equals(target))
            {
                return true;
            }
        }

        return false;
    }

    private bool AreTargetsStillPresent(IReadOnlyList<ProcessRowView> targets)
    {
        SnapshotView view = Snapshot.Peek();
        if (!view.HasData)
        {
            return true;
        }

        ProcessRowCollection rows = view.Rows;
        for (int t = 0; t < targets.Count; t++)
        {
            ProcessKey key = targets[t].Key;
            bool found = false;
            for (int i = 0; i < rows.Length; i++)
            {
                if (rows[i].Key.Equals(key))
                {
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                return false;
            }
        }

        return true;
    }

    private bool ArePendingTargetsStillPresent(IReadOnlyList<PendingCommand> commands)
    {
        SnapshotView view = Snapshot.Peek();
        if (!view.HasData)
        {
            return true;
        }

        for (int i = 0; i < commands.Count; i++)
        {
            if (!IsTargetStillPresent(commands[i].Command.Target))
            {
                return false;
            }
        }

        return true;
    }

    public async Task RequestCommandAsync(ProcessCommand command, ProcessRow? target, int targetCount = 1, bool treeContainsProtected = false)
    {
        if (!IsTargetStillPresent(command.Target))
        {
            ShowToast("目标进程已退出或目标已变化", NoticeKind.Warning);
            return;
        }

        var context = new CommandPolicyContext(Runtime.SelfPid, Runtime.IsElevated, targetCount, treeContainsProtected);
        CommandPolicyDecision decision = CommandPolicy.Evaluate(command, target, context);
        if (!decision.IsAllowed)
        {
            ShowToast(decision.DenyReason ?? "命令不可用", NoticeKind.Warning);
            return;
        }

        var pending = new List<PendingCommand> { new(command, target) };
        if (decision.Confirmation == ConfirmationRequirement.Required)
        {
            Ui.Update(s => ClearModals(s) with
            {
                Confirm = new PendingConfirmation(
                    ConfirmationTitle(command.Kind),
                    ConfirmationMessage(command, target, targetCount),
                    ConfirmationButton(command.Kind, command.Priority),
                    decision.IsDestructive || command.Priority == ProcessPriorityLevel.Realtime,
                    pending,
                    context),
            });
            return;
        }

        await ExecuteCommandsAsync(pending, context).ConfigureAwait(false);
    }

    public async Task RequestBatchCommandAsync(ProcessCommandKind kind, IReadOnlyList<ProcessRowView> targets, ProcessPriorityLevel? priority = null, bool enableEfficiency = true)
    {
        if (targets.Count == 0)
        {
            ShowToast("请先选择进程", NoticeKind.Info);
            return;
        }

        if (!AreTargetsStillPresent(targets))
        {
            ShowToast("目标进程已退出或目标已变化", NoticeKind.Warning);
            return;
        }

        var context = new CommandPolicyContext(Runtime.SelfPid, Runtime.IsElevated, targets.Count, false);
        var pending = new List<PendingCommand>(targets.Count);
        bool needsConfirmation = false;
        bool destructive = false;
        for (int i = 0; i < targets.Count; i++)
        {
            ProcessRowView view = targets[i];
            ProcessRow target = view.ToRow();
            ProcessCommand command = CreateCommand(kind, view, priority, enableEfficiency);
            CommandPolicyDecision decision = CommandPolicy.Evaluate(command, target, context);
            if (!decision.IsAllowed)
            {
                ShowToast(decision.DenyReason ?? "命令不可用", NoticeKind.Warning);
                return;
            }

            needsConfirmation |= decision.Confirmation == ConfirmationRequirement.Required;
            destructive |= decision.IsDestructive;
            pending.Add(new PendingCommand(command, target));
        }

        if (needsConfirmation)
        {
            string title = targets.Count > 1 ? $"确认{ConfirmationTitle(kind)}（{targets.Count} 个进程）" : ConfirmationTitle(kind);
            string message = targets.Count > 1
                ? $"将对 {targets.Count} 个进程执行“{ConfirmationTitle(kind)}”。" + (kind == ProcessCommandKind.EndProcess ? " 未保存的数据可能丢失。" : string.Empty)
                : ConfirmationMessage(pending[0].Command, pending[0].Target, 1);
            Ui.Update(s => ClearModals(s) with
            {
                Confirm = new PendingConfirmation(title, message, ConfirmationButton(kind, priority), destructive, pending, context),
            });
            return;
        }

        await ExecuteCommandsAsync(pending, context).ConfigureAwait(false);
    }

    public async Task RequestEndTreeAsync(ProcessRowView target)
    {
        List<ProcessRowView> tree = ProcessTreeLogic.CollectTreeViews(Snapshot.Peek().Rows, target.Key);
        bool containsProtected = ProcessTreeLogic.ContainsProtectedViews(tree, Runtime.SelfPid);
        ProcessRow materialized = target.ToRow();
        var command = new ProcessCommand { Kind = ProcessCommandKind.EndProcessTree, Target = target.Key, TargetName = target.Name };
        await RequestCommandAsync(command, materialized, Math.Max(1, tree.Count), containsProtected).ConfigureAwait(false);
    }

    public async Task RequestSetEfficiencyAsync(IReadOnlyList<ProcessRowView> targets, bool enable)
    {
        await RequestBatchCommandAsync(ProcessCommandKind.SetEfficiencyMode, targets, enableEfficiency: enable).ConfigureAwait(false);
    }

    public async Task RequestSuspendResumeAsync(IReadOnlyList<ProcessRowView> targets, bool suspend)
    {
        ProcessCommandKind kind = suspend ? ProcessCommandKind.Suspend : ProcessCommandKind.Resume;
        await RequestBatchCommandAsync(kind, targets).ConfigureAwait(false);
    }

    public async Task RequestRestartExplorerAsync()
    {
        ProcessRowCollection rows = Snapshot.Peek().Rows;
        ProcessRow? explorer = null;
        for (int i = 0; i < rows.Length; i++)
        {
            if (ProcessProtectionPolicy.IsExplorer(rows[i]))
            {
                explorer = rows[i].ToRow();
                break;
            }
        }

        var command = new ProcessCommand { Kind = ProcessCommandKind.RestartExplorer, Target = explorer?.Key, TargetName = explorer?.Name };
        await RequestCommandAsync(command, explorer).ConfigureAwait(false);
    }

    public async Task RequestRunNewTaskAsync(string path, string? args)
    {
        var command = new ProcessCommand { Kind = ProcessCommandKind.RunNewTask, ExecutablePath = path?.Trim(), Arguments = string.IsNullOrWhiteSpace(args) ? null : args };
        await RequestCommandAsync(command, null).ConfigureAwait(false);
        if (Ui.Peek().NewTaskOpen)
        {
            CloseNewTask();
        }
    }

    public static ProcessCommand CreateCommand(ProcessCommandKind kind, ProcessRowView target, ProcessPriorityLevel? priority = null, bool enableEfficiency = true) => new()
    {
        Kind = kind,
        Target = target.Key,
        TargetName = target.Name,
        TargetIsProtected = target.IsProtected,
        Priority = priority,
        EnableEfficiencyMode = enableEfficiency,
        IsFrozen = target.Flags.HasFlag(ProcessFlags.Frozen),
    };

    public void ConfirmPending()
    {
        PendingConfirmation? pending = Ui.Peek().Confirm;
        if (pending is null)
        {
            return;
        }

        if (!ArePendingTargetsStillPresent(pending.Commands))
        {
            Ui.Update(s => s with { Confirm = null });
            ShowToast("目标进程已退出或目标已变化", NoticeKind.Warning);
            return;
        }

        string nonce = CommandDispatcher.CreateConfirmationNonce();
        var commands = new List<PendingCommand>(pending.Commands.Count);
        for (int i = 0; i < pending.Commands.Count; i++)
        {
            PendingCommand item = pending.Commands[i];
            commands.Add(new PendingCommand(item.Command with { ConfirmationNonce = nonce }, item.Target));
        }

        Ui.Update(s => s with { Confirm = null });
        _ = ExecuteCommandsSafeAsync(commands, pending.Context);
    }

    public void CancelConfirm() => UpdateUi(s => s with { Confirm = null });

    private async Task ExecuteCommandsSafeAsync(IReadOnlyList<PendingCommand> commands, CommandPolicyContext context)
    {
        try
        {
            await ExecuteCommandsAsync(commands, context).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ShowToast("操作执行失败", NoticeKind.Error);
        }
    }

    private async Task ExecuteCommandsAsync(IReadOnlyList<PendingCommand> commands, CommandPolicyContext context)
    {
        var outcomes = new List<CommandOutcome>(commands.Count);
        for (int i = 0; i < commands.Count; i++)
        {
            PendingCommand item = commands[i];
            CommandOutcome outcome = await Runtime.Commands.ExecuteAsync(item.Command, item.Target, context).ConfigureAwait(false);
            outcomes.Add(outcome);
        }

        int failures = 0;
        CommandOutcome? firstFailure = null;
        bool needsRefresh = false;
        for (int i = 0; i < outcomes.Count; i++)
        {
            CommandOutcome outcome = outcomes[i];
            needsRefresh |= outcome.NeedsRefresh;
            if (!outcome.Success)
            {
                failures++;
                firstFailure ??= outcome;
            }
        }

        if (failures == 0)
        {
            string message = outcomes.Count == 1 && !string.IsNullOrWhiteSpace(outcomes[0].Message)
                ? outcomes[0].Message!
                : string.Create(CultureInfo.InvariantCulture, $"操作完成（{outcomes.Count} 项）");
            ShowToast(message, NoticeKind.Success);
        }
        else
        {
            string message = firstFailure?.Message ?? "操作失败";
            if (failures > 1)
            {
                message = string.Create(CultureInfo.InvariantCulture, $"{message}（{failures} 项失败）");
            }

            ShowToast(message, NoticeKind.Error);
        }

        if (needsRefresh)
        {
            RequestSamplingRefresh();
        }
    }

    public async Task CopySelectedAsync(ProcessViewRow[] viewRows)
    {
        UiState ui = Ui.Peek();
        ProcessRowCollection rows = Snapshot.Peek().Rows;
        var builder = new StringBuilder();
        builder.AppendLine(Loc.T("名称\t状态\tCPU\t内存\t磁盘\t网络\tGPU\t电源"));
        int copied = 0;
        for (int i = 0; i < rows.Length; i++)
        {
            ProcessRowView row = rows[i];
            if (!ui.Selected.Contains(row.Key))
            {
                continue;
            }

            builder.Append(row.Name).Append('\t')
                .Append(Loc.T(row.Status)).Append('\t')
                .Append(MetricFormatter.FormatPercent(row.CpuPercent)).Append('\t')
                .Append(MetricFormatter.FormatProcessMemory(row.MemoryBytes)).Append('\t')
                .Append(MetricFormatter.FormatBytesPerSecond(row.DiskBytesPerSecond)).Append('\t')
                .Append(MetricFormatter.FormatNetworkRate(row.NetworkMbps)).Append('\t')
                .Append(MetricFormatter.FormatPercent(row.GpuPercent)).Append('\t')
                .AppendLine(Loc.T(MetricFormatter.FormatPowerLevel(row.Power)));
            copied++;
        }

        if (copied == 0)
        {
            ShowToast("没有选中的进程", NoticeKind.Info);
            return;
        }

        await CopyTextAndToastAsync(builder.ToString(), string.Create(CultureInfo.InvariantCulture, $"已复制 {copied} 行"));
    }

    public async Task CopyTextAndToastAsync(string text, string? successMessage = null)
    {
        try
        {
            if (CopyTextAsync is not null)
            {
                await CopyTextAsync(text).ConfigureAwait(false);
            }

            ShowToast(successMessage ?? "已复制", NoticeKind.Success);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ShowToast("复制失败", NoticeKind.Error);
        }
    }

    // ---- performance & hardware ----

    public async Task EnsureHardwareAsync(bool forceRefresh, bool includeDetails = false)
    {
        try
        {
            HardwareOverview cached = Runtime.Hardware.Cached;
            if (!forceRefresh
                && cached.CollectedAtUnixMs != 0
                && (!includeDetails || HasHardwareDetails(cached)))
            {
                Hardware.Value = cached;
                return;
            }

            HardwareLoading.Value = true;
            try
            {
                Hardware.Value = includeDetails
                    ? await Runtime.Hardware.GetAsync(refresh: true).ConfigureAwait(false)
                    : await Runtime.Hardware.GetOverviewAsync(refresh: true).ConfigureAwait(false);
            }
            finally
            {
                HardwareLoading.Value = false;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            HardwareLoading.Value = false;
        }
    }

    private static bool HasHardwareDetails(HardwareOverview overview)
    {
        for (int i = 0; i < overview.Gpus.Count; i++)
        {
            if (!overview.Gpus[i].IsSoftware && string.IsNullOrEmpty(overview.Gpus[i].DirectXVersion))
            {
                return false;
            }
        }

        return true;
    }

    public void SelectResource(int index) => UpdateUi(s => s with { ResourceIndex = Math.Max(0, index), ContextMenu = null, GpuEngineMenuAdapter = -1, GpuEngineMenuSlot = -1 });

    public void SetGpuEngineView(bool single)
    {
        UpdateUi(s => s with
        {
            GpuSingleEngineView = single,
            GpuEngineMenuAdapter = -1,
            GpuEngineMenuSlot = -1,
            ContextMenu = null,
        });
    }

    public void SelectGpuEngine(int adapterIndex, int slot, string engineType)
    {
        UpdateUi(s =>
        {
            var choices = new List<GpuEngineSlotChoice>(s.GpuEngineChoices.Count + 1);
            for (int i = 0; i < s.GpuEngineChoices.Count; i++)
            {
                GpuEngineSlotChoice choice = s.GpuEngineChoices[i];
                if (choice.AdapterIndex != adapterIndex || choice.Slot != slot)
                {
                    choices.Add(choice);
                }
            }

            choices.Add(new GpuEngineSlotChoice(adapterIndex, slot, engineType));
            return s with
            {
                GpuEngineChoices = choices,
                GpuEngineMenuAdapter = -1,
                GpuEngineMenuSlot = -1,
                ContextMenu = null,
            };
        });
    }

    public void ToggleGpuEngineMenu(int adapterIndex, int slot)
    {
        UpdateUi(s =>
        {
            bool open = s.GpuEngineMenuAdapter == adapterIndex && s.GpuEngineMenuSlot == slot;
            return s with
            {
                GpuEngineMenuAdapter = open ? -1 : adapterIndex,
                GpuEngineMenuSlot = open ? -1 : slot,
                ContextMenu = null,
            };
        });
    }

    public void CloseGpuEngineMenu()
    {
        UiState ui = Ui.Peek();
        if (ui.GpuEngineMenuAdapter >= 0 || ui.GpuEngineMenuSlot >= 0)
        {
            UpdateUi(s => s with { GpuEngineMenuAdapter = -1, GpuEngineMenuSlot = -1 });
        }
    }

    public void SetPerformanceDetail(bool detail)
    {
        UpdateUi(s => s with { PerfDetail = detail, ContextMenu = null, GpuEngineMenuAdapter = -1, GpuEngineMenuSlot = -1 });
        if (detail)
        {
            HardwareOverview current = Hardware.Peek();
            if (current.CollectedAtUnixMs == 0 || !HasHardwareDetails(current))
            {
                _ = EnsureHardwareAsync(forceRefresh: false, includeDetails: true);
            }
        }
    }

    public void SetCpuChartMode(CpuChartMode mode) => UpdateUi(s => s with { CpuChartMode = mode, ContextMenu = null });

    public void SetShowKernelTime(bool show)
    {
        UpdateUi(s => s with { ShowKernelTime = show, ContextMenu = null });
        Settings.Refresh.ShowKernelTime = show;
        _ = SaveSettingsAsync();
    }

    public void SetPerformanceStatsWidth(double width)
    {
        double clamped = double.IsFinite(width)
            ? Math.Clamp(width, PerformanceSettings.MinStatsWidth, PerformanceSettings.MaxStatsWidth)
            : PerformanceSettings.DefaultStatsWidth;
        UpdateUi(s => s with { PerfStatsWidth = clamped });
        Settings.Performance.StatsWidth = clamped;
        _ = SaveSettingsAsync();
    }

    /// <summary>Sets the resource sidebar width; null restores the responsive default.</summary>
    public void SetPerformanceSidebarWidth(double? width)
    {
        double? clamped = width is { } requested && double.IsFinite(requested)
            ? ResizeConstraints.ClampSidebarWidth(requested)
            : null;
        UpdateUi(s => s with { PerfSidebarWidth = clamped });
        Settings.Performance.SidebarWidth = clamped;
        _ = SaveSettingsAsync();
    }

    /// <summary>Persists the resource sidebar order; selection follows the dragged resource to its new index.</summary>
    public void SetPerformanceResourceOrder(IReadOnlyList<string> order, int selectedIndex)
    {
        ArgumentNullException.ThrowIfNull(order);
        var normalized = new List<string>(Math.Min(order.Count, PerformanceSettings.MaxResourceOrderEntries));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < order.Count && normalized.Count < PerformanceSettings.MaxResourceOrderEntries; i++)
        {
            string? id = order[i]?.Trim();
            if (!string.IsNullOrEmpty(id) && seen.Add(id))
            {
                normalized.Add(id);
            }
        }

        UpdateSettings(s => s.Performance.ResourceOrder = normalized);
        UpdateUi(s => s with { ResourceIndex = Math.Max(0, selectedIndex), ContextMenu = null, GpuEngineMenuAdapter = -1, GpuEngineMenuSlot = -1 });
    }

    private void RebuildView(
        SnapshotView snapshot,
        UiState ui,
        bool english,
        ProcessGroupingMode groupingMode,
        ProcessPartitionMode partitionMode,
        ProcessViewLogic.ProcessGroupingModel? groupingModel)
    {
        ProcessViewRow[] fresh = ProcessViewLogic.BuildView(
            snapshot.Rows,
            ui.Search,
            ui.Sort,
            ui.ViewMode,
            ui.CollapsedGroups,
            null,
            groupingMode,
            partitionMode,
            ui.ExpandedGroups,
            ui.ExpandedProcesses,
            groupingModel);
        _viewFresh = fresh;
        ViewRebuildCount++;
        if (ui.ViewMode == ProcessViewMode.List && string.IsNullOrWhiteSpace(ui.Search) && snapshot.Rows.Count > 0)
        {
            ProcessRowCollection rows = snapshot.Rows;
            var keys = new ProcessKey[rows.Count];
            for (int i = 0; i < rows.Count; i++)
            {
                keys[i] = rows[i].Key;
            }

            var ranks = new Dictionary<ProcessKey, int>(fresh.Length);
            for (int i = 0; i < fresh.Length; i++)
            {
                ranks[fresh[i].Key] = i;
            }

            _viewInputKeys = keys;
            _viewOrderRanks = ranks;
        }
        else
        {
            _viewInputKeys = null;
            _viewOrderRanks = null;
        }
    }

    /// <summary>
    /// Builds the current flattened view. While a context menu is open or the pointer hovers a row,
    /// the previous visible order is frozen (new rows append at the end) so rows do not jump under the pointer.
    /// </summary>
    public ProcessViewRow[] BuildViewRows()
    {
        SnapshotView snapshot = Snapshot.Value;
        UiState ui = Ui.Value;
        bool english = Loc.IsEnglish;
        ProcessGroupingMode groupingMode = Settings.ProcessTable.GroupingMode;
        ProcessPartitionMode partitionMode = Settings.ProcessTable.PartitionMode;
        ProcessViewLogic.ProcessGroupingModel? groupingModel = groupingMode == ProcessGroupingMode.AppIdentityTree
            ? EnsureGroupingModel(snapshot, groupingMode)
            : null;
        bool criteriaChanged = _viewFresh is null
            || !string.Equals(_viewSearch, ui.Search, StringComparison.Ordinal)
            || _viewSort != ui.Sort
            || _viewViewMode != ui.ViewMode
            || _viewGroupingMode != groupingMode
            || _viewPartitionMode != partitionMode
            || !ReferenceEquals(_viewCollapsedGroups, ui.CollapsedGroups)
            || !ReferenceEquals(_viewExpandedGroups, ui.ExpandedGroups)
            || !ReferenceEquals(_viewExpandedProcesses, ui.ExpandedProcesses)
            || _viewEnglish != english;
        if (criteriaChanged)
        {
            RebuildView(snapshot, ui, english, groupingMode, partitionMode, groupingModel);
            _viewSnapshot = snapshot;
            _viewSearch = ui.Search;
            _viewSort = ui.Sort;
            _viewViewMode = ui.ViewMode;
            _viewGroupingMode = groupingMode;
            _viewPartitionMode = partitionMode;
            _viewCollapsedGroups = ui.CollapsedGroups;
            _viewExpandedGroups = ui.ExpandedGroups;
            _viewExpandedProcesses = ui.ExpandedProcesses;
            _viewEnglish = english;
            _lastOrder = null;
        }
        else if (!ReferenceEquals(_viewSnapshot, snapshot))
        {
            bool reused = false;
            if (ListOrderReuseEnabled
                && ui.ViewMode == ProcessViewMode.List
                && string.IsNullOrWhiteSpace(ui.Search)
                && ProcessViewLogic.TryRebindListRows(
                    snapshot.Rows,
                    _viewFresh,
                    _viewInputKeys,
                    _viewOrderRanks,
                    ui.Sort,
                    groupingMode,
                    out ProcessViewRow[] rebound))
            {
                _viewFresh = rebound;
                ViewOrderReuseCount++;
                reused = true;
            }

            if (!reused)
            {
                RebuildView(snapshot, ui, english, groupingMode, partitionMode, groupingModel);
            }

            _viewSnapshot = snapshot;
            _lastOrder = null;
        }

        ProcessViewRow[] fresh = _viewFresh!;
        bool menuFrozen = ui.ContextMenu is not null || ui.AppMenuOpen || ui.ClassicMenu is not null;
        // Row-hover freezing only protects the current sort/filter/view. An explicit sort,
        // search or view change always wins, otherwise a click on a column header could be
        // swallowed by a stale hover freeze.
        bool hoverFrozen = _hoveredKey is not null && FreezeCriteriaMatch(ui);
        if (!menuFrozen && !hoverFrozen)
        {
            _frozenOrder = null;
            _freezeCriteriaSet = false;
            _lastRows = fresh;
            _lastOrder = null;
            return fresh;
        }

        if (_frozenOrder is null)
        {
            _frozenOrder = _lastOrder ?? BuildOrderMap(_lastRows ?? fresh);
            _lastOrder = null;
            CaptureFreezeCriteria(ui);
        }

        Dictionary<ViewOrderKey, int> order = _frozenOrder;
        ProcessViewRow[] result = new ProcessViewRow[fresh.Length];
        int written = 0;
        if (order.Count > 0)
        {
            // Place known identities into their previous slots, skip exited rows, then append new
            // rows in fresh order: stable, linear, and no per-tick comparison sort.
            var slots = new ProcessViewRow?[order.Count];
            for (int i = 0; i < fresh.Length; i++)
            {
                ProcessViewRow row = fresh[i];
                if (order.TryGetValue(ViewOrderKeyOf(row), out int slot) && (uint)slot < (uint)slots.Length)
                {
                    slots[slot] = row;
                }
            }

            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i] is { } row)
                {
                    result[written++] = row;
                }
            }

            for (int i = 0; i < fresh.Length; i++)
            {
                ProcessViewRow row = fresh[i];
                if (!order.ContainsKey(ViewOrderKeyOf(row)))
                {
                    result[written++] = row;
                }
            }
        }
        else
        {
            Array.Copy(fresh, result, fresh.Length);
            written = fresh.Length;
        }

        if (written != result.Length)
        {
            Array.Resize(ref result, written);
        }

        _lastRows = result;
        _lastOrder = null;
        return result;
    }

    public void RowHoverEnter(ProcessKey key)
    {
        _hoveredKey = key;
        if (_frozenOrder is null)
        {
            _frozenOrder = _lastOrder ?? (_lastRows is { } rows ? BuildOrderMap(rows) : null);
            _lastOrder = null;
            CaptureFreezeCriteria(Ui.Peek());
        }
    }

    public void RowHoverLeave(ProcessKey key)
    {
        if (_hoveredKey is { } current && current.Equals(key))
        {
            ClearRowHover();
        }
    }

    /// <summary>Clears row-hover freezing (pointer left the table body or the table rebuilt).</summary>
    public void ClearRowHover()
    {
        _hoveredKey = null;
        _frozenOrder = null;
        _freezeCriteriaSet = false;
    }

    private void CaptureFreezeCriteria(UiState ui)
    {
        _freezeSort = ui.Sort;
        _freezeSearch = ui.Search;
        _freezeViewMode = ui.ViewMode;
        _freezeGroupingMode = Settings.ProcessTable.GroupingMode;
        _freezePartitionMode = Settings.ProcessTable.PartitionMode;
        _freezeCollapsedGroups = ui.CollapsedGroups;
        _freezeExpandedGroups = ui.ExpandedGroups;
        _freezeExpandedProcesses = ui.ExpandedProcesses;
        _freezeCriteriaSet = true;
    }

    private bool FreezeCriteriaMatch(UiState ui) =>
        !_freezeCriteriaSet
        || (ui.Sort == _freezeSort
            && string.Equals(ui.Search, _freezeSearch, StringComparison.Ordinal)
            && ui.ViewMode == _freezeViewMode
            && _freezeGroupingMode == Settings.ProcessTable.GroupingMode
            && _freezePartitionMode == Settings.ProcessTable.PartitionMode
            && ReferenceEquals(ui.CollapsedGroups, _freezeCollapsedGroups)
            && ReferenceEquals(ui.ExpandedGroups, _freezeExpandedGroups)
            && ReferenceEquals(ui.ExpandedProcesses, _freezeExpandedProcesses));

    private static Dictionary<ViewOrderKey, int> BuildOrderMap(ProcessViewRow[] rows)
    {
        var map = new Dictionary<ViewOrderKey, int>(rows.Length);
        for (int i = 0; i < rows.Length; i++)
        {
            map[ViewOrderKeyOf(rows[i])] = i;
        }

        return map;
    }

    private static ViewOrderKey ViewOrderKeyOf(ProcessViewRow row) =>
        row.IsSection
            ? new ViewOrderKey(2, row.GroupKey, 0, 0)
            : row.IsGroup
                ? new ViewOrderKey(1, row.GroupKey, 0, 0)
                : new ViewOrderKey(0, string.Empty, row.Key.Pid, row.Key.CreationTime100ns);

    private readonly record struct ViewOrderKey(byte Kind, string GroupKey, uint Pid, long CreationTime100ns);

    public void SetSmartHex(bool hex) => UpdateUi(s => s with { SmartHex = hex });

    public void OpenResourceMonitor()
    {
        if (OpenResourceMonitorAsync is not null)
        {
            _ = OpenResourceMonitorSafeAsync();
        }
    }

    private async Task OpenResourceMonitorSafeAsync()
    {
        try
        {
            if (OpenResourceMonitorAsync is not null)
            {
                await OpenResourceMonitorAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ShowToast("无法启动资源监视器", NoticeKind.Warning);
        }
    }

    private static string ConfirmationTitle(ProcessCommandKind kind) => kind switch
    {
        ProcessCommandKind.EndProcess => "结束任务",
        ProcessCommandKind.EndProcessTree => "结束进程树",
        ProcessCommandKind.RestartExplorer => "重新启动 Windows 资源管理器",
        ProcessCommandKind.SetPriority => "设置优先级",
        ProcessCommandKind.Suspend => "暂停进程",
        ProcessCommandKind.Resume => "恢复进程",
        _ => "确认操作",
    };

    private static string ConfirmationButton(ProcessCommandKind kind, ProcessPriorityLevel? priority) =>
        kind == ProcessCommandKind.SetPriority && priority == ProcessPriorityLevel.Realtime ? "设为实时" : "确认" + ConfirmationTitle(kind);

    private static string ConfirmationMessage(ProcessCommand command, ProcessRow? target, int targetCount)
    {
        string name = target?.Name ?? "目标进程";
        return command.Kind switch
        {
            ProcessCommandKind.EndProcess when targetCount > 1 => $"将结束 {targetCount} 个进程，其中包含 {name}。未保存的数据可能丢失。",
            ProcessCommandKind.EndProcess => $"将结束 {name}（PID {target?.Pid}）。未保存的数据可能丢失。",
            ProcessCommandKind.EndProcessTree => $"将结束 {name}（PID {target?.Pid}）及其全部子进程。关键进程会被拒绝。",
            ProcessCommandKind.RestartExplorer => "将结束并重新启动 Windows 资源管理器（explorer.exe）。任务栏会短暂消失。",
            ProcessCommandKind.SetPriority when command.Priority == ProcessPriorityLevel.Realtime => $"将 {name} 设为“实时”优先级可能使系统无响应，请确认。",
            ProcessCommandKind.Suspend => $"将暂停 {name} 的全部线程，直到手动恢复。",
            ProcessCommandKind.Resume => $"将恢复 {name} 的运行。",
            _ => $"对 {name} 执行此操作？",
        };
    }
}
