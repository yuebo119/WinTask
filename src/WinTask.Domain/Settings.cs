using System;
using System.Collections.Generic;

namespace WinTask.Domain;

public enum AppTheme
{
    System = 0,
    Light = 1,
    Dark = 2,
}

public enum RowDensity
{
    Comfortable = 32,
    Compact = 28,
}

public enum AccentColor
{
    System = 0,
    Blue = 1,
    Indigo = 2,
    Teal = 3,
    Rose = 4,
}

public enum CloseBehavior
{
    Exit = 0,
    MinimizeToTray = 1,
}

public enum LanguagePreference
{
    System = 0,
    SimplifiedChinese = 1,
    English = 2,
}

public enum AppPage
{
    Processes = 0,
    Performance = 1,
    Services = 2,
    Startup = 3,
    Connections = 4,
    History = 5,
}

public enum CleanupTrigger
{
    OnStartup = 0,
    OnExit = 1,
    OnStartupAndExit = 2,
    Periodic = 3,
    Manual = 4,
}

/// <summary>Appearance category (设置 → 外观).</summary>
public sealed class AppearanceSettings
{
    public AppTheme Theme { get; set; } = AppTheme.System;

    public RowDensity Density { get; set; } = RowDensity.Comfortable;

    public AccentColor Accent { get; set; } = AccentColor.System;

    public bool ShowStatusBar { get; set; } = true;

    public bool ShowClassicMenuBar { get; set; }

    public bool ReduceMotion { get; set; }

    public bool HighContrast { get; set; }
}

/// <summary>Startup and background category (设置 → 启动与后台).</summary>
public sealed class StartupSettings
{
    public bool LaunchOnLogin { get; set; }

    public AppPage DefaultPage { get; set; } = AppPage.Processes;

    public CloseBehavior CloseBehavior { get; set; } = CloseBehavior.Exit;

    public int BackgroundIntervalSeconds { get; set; } = 5;

    public bool GlobalHotKeyEnabled { get; set; } = true;

    public bool AlwaysOnTop { get; set; }
}

/// <summary>Tray/monitor thresholds category (设置 → 组件). Desktop/taskbar monitors are 0.2.0+ preview.</summary>
public sealed class ComponentsSettings
{
    public bool TrayIconEnabled { get; set; }

    public bool TrayShowCpu { get; set; } = true;

    public bool TrayHoverCard { get; set; } = true;

    public bool TrayContextMenu { get; set; } = true;

    public bool CloseToTray { get; set; }

    public bool OpenFromTrayToProcesses { get; set; }

    public int WarningThresholdPercent { get; set; } = 70;

    public int CriticalThresholdPercent { get; set; } = 90;

    public bool DesktopMonitorEnabled { get; set; }

    public bool TaskbarMonitorEnabled { get; set; }
}

/// <summary>Refresh category (设置 → 刷新).</summary>
public sealed class RefreshSettings
{
    public double ForegroundIntervalSeconds { get; set; } = 1;

    public int Paused { get; set; }

    public int ChartWindowSeconds { get; set; } = 60;

    public bool ShowKernelTime { get; set; }
}

/// <summary>Permissions category (设置 → 隐私和安全性).</summary>
public sealed class PermissionSettings
{
    public bool ReplaceTaskManager { get; set; }

    public bool UacHelperEnabled { get; set; } = true;
}

/// <summary>Privacy category (设置 → 隐私和安全性).</summary>
public sealed class PrivacySettings
{
    /// <summary>When false, paths, command lines, accounts and addresses are displayed as redacted.</summary>
    public bool ShowSensitiveInfo { get; set; } = true;
}

/// <summary>Language category (设置 → 语言).</summary>
public sealed class LanguageSettings
{
    public LanguagePreference Preference { get; set; } = LanguagePreference.System;
}

/// <summary>About/update category (设置 → 关于).</summary>
public sealed class AboutSettings
{
    public bool FirstRunGuideCompleted { get; set; }

    public string UpdateChannel { get; set; } = "stable";
}

/// <summary>Local temp/native cleanup policy (设置 → 清理).</summary>
public sealed class CleanupSettings
{
    public CleanupTrigger Trigger { get; set; } = CleanupTrigger.OnStartup;

    /// <summary>Stale temp file threshold; supported values: 10, 60, 1440 or 10080 minutes.</summary>
    public int StaleTempMinutes { get; set; } = 60;

    /// <summary>Periodic cleanup interval; supported values: 1, 6 or 24 hours.</summary>
    public int PeriodicIntervalHours { get; set; } = 24;

    public bool RemoveOldNativeVersions { get; set; } = true;
}

/// <summary>Result of one local cleanup pass (counts only).</summary>
public readonly record struct LocalDataCleanupResult(int TempFilesRemoved, int NativeVersionsRemoved)
{
    public int TotalRemoved => TempFilesRemoved + NativeVersionsRemoved;
}

/// <summary>Update discovery policy (设置 → 更新).</summary>
public sealed class UpdateSettings
{
    public bool CheckOnStartup { get; set; } = true;

    /// <summary>Seconds after window ready before the background update check; supported values: 5, 15, 30 or 60.</summary>
    public int StartupCheckDelaySeconds { get; set; } = 15;

    /// <summary>Version the user skipped from startup prompts; manual checks remain available.</summary>
    public string? DismissedVersion { get; set; }
}

/// <summary>Persisted window placement; all values are optional so first launch centers the window.</summary>
public sealed class WindowSettings
{
    public double? Left { get; set; }

    public double? Top { get; set; }

    public double? Width { get; set; }

    public double? Height { get; set; }

    public bool Maximized { get; set; }
}

/// <summary>Persisted process table column state (visibility, order and width overrides).</summary>
public sealed class ProcessColumnSettings
{
    public ProcessColumnKey Key { get; set; }

    public bool Visible { get; set; } = true;

    /// <summary>Null means default/elastic width; otherwise the user-dragged width in DIP.</summary>
    public double? Width { get; set; }
}

/// <summary>Connections page view preferences persisted across restarts.</summary>
public sealed class ConnectionSettings
{
    public bool Grouped { get; set; }

    public bool HideSystem { get; set; }

    public List<string> CollapsedGroups { get; set; } = [];
}

/// <summary>Performance page layout (resizable resource sidebar and statistics panel widths in DIP).</summary>
public sealed class PerformanceSettings
{
    public const double MinStatsWidth = 230;

    public const double DefaultStatsWidth = 336;

    public const double MaxStatsWidth = 420;

    public const double MinSidebarWidth = ResizeConstraints.SidebarMinWidth;

    public const double DefaultSidebarWidth = ResizeConstraints.SidebarDefaultWidth;

    public const double MaxSidebarWidth = ResizeConstraints.SidebarMaxWidth;

    public const int MaxResourceOrderEntries = 64;

    public double StatsWidth { get; set; } = DefaultStatsWidth;

    /// <summary>Custom resource sidebar width; null keeps the responsive CSS default (300 px).</summary>
    public double? SidebarWidth { get; set; }

    /// <summary>Persisted sidebar resource order by stable resource id (cpu, memory, disk-0, net-0, gpu-0, battery, npu).</summary>
    public List<string> ResourceOrder { get; set; } = [];
}

/// <summary>Process table category (columns, sort, view mode, selected page).</summary>
public sealed class ProcessTableSettings
{
    public ProcessViewMode ViewMode { get; set; } = ProcessViewMode.Apps;

    /// <summary>Apps-view grouping rule; defaults to app identity + process tree.</summary>
    public ProcessGroupingMode GroupingMode { get; set; } = ProcessGroupingMode.AppIdentityTree;

    /// <summary>Apps-view partition rule; defaults to a single unified list without section headers.</summary>
    public ProcessPartitionMode PartitionMode { get; set; } = ProcessPartitionMode.Unified;

    public ProcessColumnKey SortKey { get; set; } = ProcessColumnKey.Cpu;

    public bool SortDescending { get; set; } = true;

    public List<ProcessColumnSettings> Columns { get; set; } = [];

    public AppPage SelectedPage { get; set; } = AppPage.Processes;

    public ResourceDisplayMode ResourceDisplayMode { get; set; } = ResourceDisplayMode.Actual;

    public double DetailSheetWidth { get; set; } = ResizeConstraints.SheetDefaultWidth;

    public double DetailSheetHeightPercent { get; set; } = ResizeConstraints.SheetDefaultHeightPercent;
}

/// <summary>Local history black box (0.3.0): 7-day default retention, optional 30-day minute aggregates.</summary>
public sealed class HistorySettings
{
    public const int MinRetentionDays = 7;
    public const int MaxRetentionDays = 30;
    public const long MinMaxSizeBytes = 100L * 1024 * 1024;
    public const long DefaultMaxSizeBytes = 2L * 1024 * 1024 * 1024;
    public const int MaxWatchedProcesses = 50;
    public const int MaxIgnoredLeakKeys = 200;

    public bool Enabled { get; set; } = true;

    public int RetentionDays { get; set; } = MinRetentionDays;

    public long MaxSizeBytes { get; set; } = DefaultMaxSizeBytes;

    /// <summary>20 (default), 40 or 0 for all processes in the 5-second warm layer.</summary>
    public int TopProcessCount { get; set; } = 20;

    public bool MinuteAggregation { get; set; } = true;

    public bool EventsEnabled { get; set; } = true;

    public bool LeakHintsEnabled { get; set; } = true;

    /// <summary>Optional custom history directory; null uses %LOCALAPPDATA%\WinTask\history.</summary>
    public string? Directory { get; set; }

    public List<HistoryWatchEntry> WatchedProcesses { get; set; } = [];

    /// <summary>Process keys (Pid@CreationTime100ns) whose leak hints were dismissed.</summary>
    public List<string> IgnoredLeakKeys { get; set; } = [];
}

/// <summary>Read-only MCP interface (0.3-052): disabled by default, same-user named pipe, whitelisted fields.</summary>
public sealed class McpSettings
{
    public bool Enabled { get; set; }

    public string PipeName { get; set; } = "WinTask-Mcp";
}

/// <summary>One bounded local warning record (diagnosis banner or warning/error toast) for the warning center.</summary>
public sealed record WarningHistoryEntry(
    long TimestampUnixMs,
    string Source,
    string Severity,
    string Title,
    string Summary,
    string? RuleId = null,
    ProcessKey? ProcessKey = null,
    string? ProcessName = null,
    long? ReplayUnixMs = null,
    HistoryMetricKind? Metric = null,
    string? TargetPage = null);

/// <summary>Diagnosis banner visibility and recent warning history (bounded, local, zero telemetry).</summary>
public sealed class DiagnosisSettings
{
    public const int MaxHistoryEntries = 50;

    public bool ShowBanners { get; set; } = true;

    public bool ShowToastWarnings { get; set; } = true;

    public List<WarningHistoryEntry> History { get; set; } = [];
}

/// <summary>Persisted column width overrides (DIP) for the Services / Startup / Connections tables.</summary>
public sealed class ManagementTableSettings
{
    public Dictionary<string, double> Services { get; set; } = [];

    public Dictionary<string, double> Startup { get; set; } = [];

    public Dictionary<string, double> Connections { get; set; } = [];
}

/// <summary>Root settings document persisted to %LOCALAPPDATA%\WinTask\settings.json.</summary>
public sealed class AppSettings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    public AppearanceSettings Appearance { get; set; } = new();

    public StartupSettings Startup { get; set; } = new();

    public ComponentsSettings Components { get; set; } = new();

    public RefreshSettings Refresh { get; set; } = new();

    public PermissionSettings Permissions { get; set; } = new();

    public PrivacySettings Privacy { get; set; } = new();

    public LanguageSettings Language { get; set; } = new();

    public AboutSettings About { get; set; } = new();

    public CleanupSettings Cleanup { get; set; } = new();

    public UpdateSettings Update { get; set; } = new();

    public WindowSettings Window { get; set; } = new();

    public ProcessTableSettings ProcessTable { get; set; } = new();

    public PerformanceSettings Performance { get; set; } = new();

    public ConnectionSettings Connections { get; set; } = new();

    public HistorySettings History { get; set; } = new();

    public McpSettings Mcp { get; set; } = new();

    public DiagnosisSettings Diagnosis { get; set; } = new();

    public ManagementTableSettings Tables { get; set; } = new();

    /// <summary>Normalizes out-of-range or null nested objects after deserialization.</summary>
    public AppSettings Normalize()
    {
        Appearance ??= new AppearanceSettings();
        Startup ??= new StartupSettings();
        Components ??= new ComponentsSettings();
        Refresh ??= new RefreshSettings();
        Permissions ??= new PermissionSettings();
        Privacy ??= new PrivacySettings();
        Language ??= new LanguageSettings();
        About ??= new AboutSettings();
        Cleanup ??= new CleanupSettings();
        Update ??= new UpdateSettings();
        if (!Enum.IsDefined(Appearance.Theme))
        {
            Appearance.Theme = AppTheme.System;
        }

        if (Appearance.Density is not (RowDensity.Comfortable or RowDensity.Compact))
        {
            Appearance.Density = RowDensity.Comfortable;
        }

        if (!Enum.IsDefined(Appearance.Accent))
        {
            Appearance.Accent = AccentColor.System;
        }

        if (!Enum.IsDefined(Startup.DefaultPage))
        {
            Startup.DefaultPage = AppPage.Processes;
        }

        if (!Enum.IsDefined(Startup.CloseBehavior))
        {
            Startup.CloseBehavior = CloseBehavior.Exit;
        }

        if (!Enum.IsDefined(Language.Preference))
        {
            Language.Preference = LanguagePreference.System;
        }
        if (Cleanup.Trigger is not (CleanupTrigger.OnStartup or CleanupTrigger.OnExit or CleanupTrigger.OnStartupAndExit or CleanupTrigger.Periodic or CleanupTrigger.Manual))
        {
            Cleanup.Trigger = CleanupTrigger.OnStartup;
        }

        if (Cleanup.StaleTempMinutes is not (10 or 60 or 1440 or 10080))
        {
            Cleanup.StaleTempMinutes = 60;
        }

        if (Cleanup.PeriodicIntervalHours is not (1 or 6 or 24))
        {
            Cleanup.PeriodicIntervalHours = 24;
        }

        if (Update.StartupCheckDelaySeconds is not (5 or 15 or 30 or 60))
        {
            Update.StartupCheckDelaySeconds = 15;
        }

        Update.DismissedVersion = string.IsNullOrWhiteSpace(Update.DismissedVersion)
            ? null
            : Truncate(Update.DismissedVersion.Trim(), 32);
        Window ??= new WindowSettings();
        ProcessTable ??= new ProcessTableSettings();
        if (ProcessTable.GroupingMode is not (ProcessGroupingMode.AppIdentityTree or ProcessGroupingMode.ExecutableName))
        {
            ProcessTable.GroupingMode = ProcessGroupingMode.AppIdentityTree;
        }

        if (ProcessTable.PartitionMode is not (ProcessPartitionMode.Sections or ProcessPartitionMode.Unified))
        {
            ProcessTable.PartitionMode = ProcessPartitionMode.Unified;
        }

        if (!Enum.IsDefined(ProcessTable.ViewMode))
        {
            ProcessTable.ViewMode = ProcessViewMode.Apps;
        }

        if (!Enum.IsDefined(ProcessTable.SortKey))
        {
            ProcessTable.SortKey = ProcessColumnKey.Cpu;
        }

        if (!Enum.IsDefined(ProcessTable.SelectedPage))
        {
            ProcessTable.SelectedPage = AppPage.Processes;
        }

        Performance ??= new PerformanceSettings();
        Connections ??= new ConnectionSettings();
        History ??= new HistorySettings();
        Mcp ??= new McpSettings();
        Diagnosis ??= new DiagnosisSettings();
        Diagnosis.History = NormalizeWarningHistory(Diagnosis.History);
        Tables ??= new ManagementTableSettings();
        Tables.Services = NormalizeTableWidths(Tables.Services);
        Tables.Startup = NormalizeTableWidths(Tables.Startup);
        Tables.Connections = NormalizeTableWidths(Tables.Connections);
        Connections.CollapsedGroups = NormalizeDistinctStrings(Connections.CollapsedGroups, 200, 256);
        ProcessTable.Columns = NormalizeColumns(ProcessTable.Columns);
        Performance.StatsWidth = double.IsFinite(Performance.StatsWidth)
            ? System.Math.Clamp(Performance.StatsWidth, PerformanceSettings.MinStatsWidth, PerformanceSettings.MaxStatsWidth)
            : PerformanceSettings.DefaultStatsWidth;
        if (Performance.SidebarWidth is { } sidebarWidth && double.IsFinite(sidebarWidth))
        {
            Performance.SidebarWidth = ResizeConstraints.ClampSidebarWidth(sidebarWidth);
        }
        else
        {
            Performance.SidebarWidth = null;
        }

        Performance.ResourceOrder = NormalizeResourceOrder(Performance.ResourceOrder);

        if (Startup.BackgroundIntervalSeconds is not (1 or 2 or 5 or 10))
        {
            Startup.BackgroundIntervalSeconds = 5;
        }

        if (Refresh.ForegroundIntervalSeconds is not (0.5 or 1 or 2 or 5))
        {
            Refresh.ForegroundIntervalSeconds = 1;
        }

        Refresh.ChartWindowSeconds = Refresh.ChartWindowSeconds is 60 or 120 or 300 ? Refresh.ChartWindowSeconds : 60;
        Refresh.Paused = Refresh.Paused is 0 or 1 ? Refresh.Paused : 0;
        Components.CloseToTray = Startup.CloseBehavior == CloseBehavior.MinimizeToTray;
        Components.WarningThresholdPercent = System.Math.Clamp(Components.WarningThresholdPercent, 60, 80);
        Components.CriticalThresholdPercent = System.Math.Clamp(Components.CriticalThresholdPercent, 80, 95);
        if (Components.CriticalThresholdPercent <= Components.WarningThresholdPercent)
        {
            Components.CriticalThresholdPercent = Components.WarningThresholdPercent + 10;
        }

        if (Window.Width is { } windowWidth
            && (!double.IsFinite(windowWidth) || windowWidth < ResizeConstraints.WindowMinWidth || windowWidth > ResizeConstraints.WindowMaxWidth))
        {
            Window.Width = null;
        }

        if (Window.Height is { } windowHeight
            && (!double.IsFinite(windowHeight) || windowHeight < ResizeConstraints.WindowMinHeight || windowHeight > ResizeConstraints.WindowMaxHeight))
        {
            Window.Height = null;
        }

        ProcessTable.ResourceDisplayMode = ProcessTable.ResourceDisplayMode is ResourceDisplayMode.Percent or ResourceDisplayMode.Actual
            ? ProcessTable.ResourceDisplayMode
            : ResourceDisplayMode.Actual;
        ProcessTable.DetailSheetWidth = ResizeConstraints.ClampSheetWidth(ProcessTable.DetailSheetWidth);
        ProcessTable.DetailSheetHeightPercent = ResizeConstraints.ClampSheetHeightPercent(ProcessTable.DetailSheetHeightPercent);

        History.RetentionDays = System.Math.Clamp(History.RetentionDays, HistorySettings.MinRetentionDays, HistorySettings.MaxRetentionDays);
        if (History.MaxSizeBytes < HistorySettings.MinMaxSizeBytes || History.MaxSizeBytes > HistorySettings.DefaultMaxSizeBytes)
        {
            History.MaxSizeBytes = HistorySettings.DefaultMaxSizeBytes;
        }

        if (History.TopProcessCount is not (0 or 20 or 40))
        {
            History.TopProcessCount = 20;
        }

        History.Directory = string.IsNullOrWhiteSpace(History.Directory) ? null : History.Directory.Trim();
        var watched = new List<HistoryWatchEntry>(HistorySettings.MaxWatchedProcesses);
        if (History.WatchedProcesses is not null)
        {
            for (int i = 0; i < History.WatchedProcesses.Count && watched.Count < HistorySettings.MaxWatchedProcesses; i++)
            {
                HistoryWatchEntry? entry = History.WatchedProcesses[i];
                if (entry is null || entry.Key.IsEmpty)
                {
                    continue;
                }

                watched.Add(entry with { Name = Truncate(entry.Name, 128) });
            }
        }

        History.WatchedProcesses = watched;
        History.IgnoredLeakKeys = NormalizeDistinctStrings(History.IgnoredLeakKeys, HistorySettings.MaxIgnoredLeakKeys, 128);
        if (Window.Left is { } left && !double.IsFinite(left))
        {
            Window.Left = null;
        }

        if (Window.Top is { } top && !double.IsFinite(top))
        {
            Window.Top = null;
        }

        Mcp.PipeName = string.IsNullOrWhiteSpace(Mcp.PipeName) ? "WinTask-Mcp" : Mcp.PipeName.Trim();

        SchemaVersion = CurrentSchemaVersion;
        return this;
    }

    private static List<WarningHistoryEntry> NormalizeWarningHistory(List<WarningHistoryEntry>? entries)
    {
        var result = new List<WarningHistoryEntry>(DiagnosisSettings.MaxHistoryEntries);
        if (entries is null)
        {
            return result;
        }

        for (int i = 0; i < entries.Count && result.Count < DiagnosisSettings.MaxHistoryEntries; i++)
        {
            WarningHistoryEntry? entry = entries[i];
            if (entry is null)
            {
                continue;
            }

            string source = entry.Source == "toast" ? "toast" : "diagnosis";
            string severity = entry.Severity switch
            {
                "critical" or "error" or "warning" or "info" => entry.Severity,
                _ => "warning",
            };
            string title = Truncate(entry.Title, 160);
            string summary = Truncate(entry.Summary, 600);
            if (title.Length == 0 && summary.Length == 0)
            {
                continue;
            }

            result.Add(entry with
            {
                Source = source,
                Severity = severity,
                Title = title,
                Summary = summary,
                RuleId = entry.RuleId is null ? null : Truncate(entry.RuleId, 64),
                ProcessName = entry.ProcessName is null ? null : Truncate(entry.ProcessName, 120),
                TargetPage = entry.TargetPage is null ? null : Truncate(entry.TargetPage, 32),
            });
        }

        return result;
    }

    private static string Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        string trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private static Dictionary<string, double> NormalizeTableWidths(Dictionary<string, double>? widths)
    {
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        if (widths is null)
        {
            return result;
        }

        foreach (KeyValuePair<string, double> pair in widths)
        {
            if (result.Count >= 32)
            {
                break;
            }

            string key = pair.Key?.Trim() ?? string.Empty;
            if (key.Length == 0 || key.Length > 64 || !double.IsFinite(pair.Value) || pair.Value <= 0)
            {
                continue;
            }

            result[key] = System.Math.Clamp(pair.Value, 32d, 640d);
        }

        return result;
    }

    private static List<ProcessColumnSettings> NormalizeColumns(List<ProcessColumnSettings>? columns)
    {
        var result = new List<ProcessColumnSettings>();
        if (columns is null)
        {
            return result;
        }

        var seen = new HashSet<ProcessColumnKey>();
        int max = ProcessRow.AllColumns.Count;
        for (int i = 0; i < columns.Count && result.Count < max; i++)
        {
            ProcessColumnSettings? column = columns[i];
            if (column is null || !Enum.IsDefined(column.Key) || !seen.Add(column.Key))
            {
                continue;
            }

            double? width = column.Width is { } value && double.IsFinite(value) && value > 0
                ? System.Math.Clamp(value, 32d, 640d)
                : null;
            result.Add(new ProcessColumnSettings { Key = column.Key, Visible = column.Visible, Width = width });
        }

        return result;
    }

    private static List<string> NormalizeDistinctStrings(List<string>? values, int maxCount, int maxLength)
    {
        var result = new List<string>();
        if (values is null)
        {
            return result;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < values.Count && result.Count < maxCount; i++)
        {
            string? value = values[i]?.Trim();
            if (string.IsNullOrEmpty(value) || value.Length > maxLength || !seen.Add(value))
            {
                continue;
            }

            result.Add(value);
        }

        return result;
    }

    private static List<string> NormalizeResourceOrder(List<string>? order)
    {
        if (order is null || order.Count == 0)
        {
            return [];
        }

        var result = new List<string>(System.Math.Min(order.Count, PerformanceSettings.MaxResourceOrderEntries));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < order.Count && result.Count < PerformanceSettings.MaxResourceOrderEntries; i++)
        {
            string? id = order[i]?.Trim();
            if (!string.IsNullOrEmpty(id) && seen.Add(id))
            {
                result.Add(id);
            }
        }

        return result;
    }
}
