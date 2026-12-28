using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Storage;

namespace WinTask.Engine.Tests;

public sealed class StorageTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "WinTaskTests-" + Guid.NewGuid().ToString("N"));

    public StorageTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort temp cleanup.
        }
    }

    private string PathFor(string name) => Path.Combine(_directory, name);

    [Test]
    public async Task Missing_settings_file_returns_normalized_defaults()
    {
        var store = new SettingsStore(PathFor("settings.json"));
        AppSettings settings = store.Load();

        await Assert.That(store.LastLoadUsedCorruptFallback).IsFalse();
        await Assert.That(settings.SchemaVersion).IsEqualTo(AppSettings.CurrentSchemaVersion);
        await Assert.That(settings.Appearance.Theme).IsEqualTo(AppTheme.System);
        await Assert.That(settings.Refresh.ForegroundIntervalSeconds).IsEqualTo(1d);
        await Assert.That(settings.Components.WarningThresholdPercent).IsEqualTo(70);
        await Assert.That(settings.ProcessTable.SortKey).IsEqualTo(ProcessColumnKey.Cpu);
        await Assert.That(settings.ProcessTable.SortDescending).IsTrue();
    }

    [Test]
    public async Task Save_and_load_roundtrip_is_atomic_and_keeps_no_temp_files()
    {
        string path = PathFor("settings.json");
        var store = new SettingsStore(path);
        var settings = new AppSettings();
        settings.Appearance.Theme = AppTheme.Dark;
        settings.Appearance.Density = RowDensity.Compact;
        settings.Appearance.Accent = AccentColor.Teal;
        settings.Appearance.ShowClassicMenuBar = true;
        settings.Refresh.ForegroundIntervalSeconds = 2;
        settings.Components.TrayIconEnabled = true;
        settings.ProcessTable.ViewMode = ProcessViewMode.Tree;
        settings.ProcessTable.Columns.Add(new ProcessColumnSettings { Key = ProcessColumnKey.Name, Width = 320 });
        settings.Performance.SidebarWidth = 360;
        settings.Performance.ResourceOrder = ["memory", "cpu", "gpu-0"];
        settings.Window.Width = 1240;
        settings.Window.Height = 800;

        Result<AppSettings> saved = await store.SaveAsync(settings);
        await Assert.That(saved.IsSuccess).IsTrue();
        await Assert.That(File.Exists(path)).IsTrue();
        await Assert.That(Directory.GetFiles(_directory, "*.tmp-*")).IsEmpty();

        AppSettings loaded = store.Load();
        await Assert.That(loaded.Appearance.Theme).IsEqualTo(AppTheme.Dark);
        await Assert.That(loaded.Appearance.Density).IsEqualTo(RowDensity.Compact);
        await Assert.That(loaded.Appearance.Accent).IsEqualTo(AccentColor.Teal);
        await Assert.That(loaded.Appearance.ShowClassicMenuBar).IsTrue();
        await Assert.That(loaded.Refresh.ForegroundIntervalSeconds).IsEqualTo(2);
        await Assert.That(loaded.Components.TrayIconEnabled).IsTrue();
        await Assert.That(loaded.ProcessTable.ViewMode).IsEqualTo(ProcessViewMode.Tree);
        await Assert.That(loaded.ProcessTable.Columns).HasSingleItem();
        await Assert.That(loaded.ProcessTable.Columns[0].Width).IsEqualTo(320);
        await Assert.That(loaded.Performance.SidebarWidth).IsEqualTo(360);
        await Assert.That(string.Join(',', loaded.Performance.ResourceOrder)).IsEqualTo("memory,cpu,gpu-0");
        await Assert.That(loaded.Window.Width).IsEqualTo(1240);

        // Second save replaces the existing file without leaving temp files behind.
        settings.Appearance.Theme = AppTheme.Light;
        await Assert.That((await store.SaveAsync(settings)).IsSuccess).IsTrue();
        await Assert.That(store.Load().Appearance.Theme).IsEqualTo(AppTheme.Light);
        await Assert.That(Directory.GetFiles(_directory, "*.tmp-*")).IsEmpty();
    }

    [Test]
    public async Task Settings_cleanup_and_update_policy_roundtrip_and_normalize()
    {
        string path = PathFor("settings.json");
        var store = new SettingsStore(path);
        var settings = new AppSettings();
        settings.Cleanup.Trigger = CleanupTrigger.Periodic;
        settings.Cleanup.StaleTempMinutes = 1440;
        settings.Cleanup.PeriodicIntervalHours = 6;
        settings.Cleanup.RemoveOldNativeVersions = false;
        settings.Update.CheckOnStartup = false;
        settings.Update.StartupCheckDelaySeconds = 30;
        settings.Update.DismissedVersion = "0.2.0";

        Result<AppSettings> saved = await store.SaveAsync(settings);
        await Assert.That(saved.IsSuccess).IsTrue();
        AppSettings loaded = store.Load();
        await Assert.That(loaded.Cleanup.Trigger).IsEqualTo(CleanupTrigger.Periodic);
        await Assert.That(loaded.Cleanup.StaleTempMinutes).IsEqualTo(1440);
        await Assert.That(loaded.Cleanup.PeriodicIntervalHours).IsEqualTo(6);
        await Assert.That(loaded.Cleanup.RemoveOldNativeVersions).IsFalse();
        await Assert.That(loaded.Update.CheckOnStartup).IsFalse();
        await Assert.That(loaded.Update.StartupCheckDelaySeconds).IsEqualTo(30);
        await Assert.That(loaded.Update.DismissedVersion).IsEqualTo("0.2.0");

        var normalized = new AppSettings();
        normalized.Cleanup.Trigger = (CleanupTrigger)99;
        normalized.Cleanup.StaleTempMinutes = 5;
        normalized.Cleanup.PeriodicIntervalHours = 12;
        normalized.Update.StartupCheckDelaySeconds = 7;
        normalized.Update.DismissedVersion = "   ";
        normalized.Normalize();
        await Assert.That(normalized.Cleanup.Trigger).IsEqualTo(CleanupTrigger.OnStartup);
        await Assert.That(normalized.Cleanup.StaleTempMinutes).IsEqualTo(60);
        await Assert.That(normalized.Cleanup.PeriodicIntervalHours).IsEqualTo(24);
        await Assert.That(normalized.Update.StartupCheckDelaySeconds).IsEqualTo(15);
        await Assert.That(normalized.Update.DismissedVersion).IsNull();
    }

    [Test]
    public async Task Process_grouping_and_partition_settings_roundtrip_and_normalize()
    {
        var defaults = new AppSettings();
        await Assert.That(defaults.ProcessTable.ViewMode).IsEqualTo(ProcessViewMode.Apps);
        await Assert.That(defaults.ProcessTable.GroupingMode).IsEqualTo(ProcessGroupingMode.AppIdentityTree);
        await Assert.That(defaults.ProcessTable.PartitionMode).IsEqualTo(ProcessPartitionMode.Unified);

        string path = PathFor("settings.json");
        var store = new SettingsStore(path);
        var settings = new AppSettings();
        settings.ProcessTable.GroupingMode = ProcessGroupingMode.ExecutableName;
        settings.ProcessTable.PartitionMode = ProcessPartitionMode.Unified;
        await Assert.That((await store.SaveAsync(settings)).IsSuccess).IsTrue();

        AppSettings loaded = store.Load();
        await Assert.That(loaded.ProcessTable.GroupingMode).IsEqualTo(ProcessGroupingMode.ExecutableName);
        await Assert.That(loaded.ProcessTable.PartitionMode).IsEqualTo(ProcessPartitionMode.Unified);

        var normalized = new AppSettings();
        normalized.ProcessTable.GroupingMode = (ProcessGroupingMode)42;
        normalized.ProcessTable.PartitionMode = (ProcessPartitionMode)42;
        normalized.Normalize();
        await Assert.That(normalized.ProcessTable.GroupingMode).IsEqualTo(ProcessGroupingMode.AppIdentityTree);
        await Assert.That(normalized.ProcessTable.PartitionMode).IsEqualTo(ProcessPartitionMode.Unified);
    }

    [Test]
    public async Task Out_of_range_values_are_normalized_on_load_and_save()
    {
        string path = PathFor("settings.json");
        await File.WriteAllTextAsync(path, """
            {
              "schemaVersion": 1,
              "refresh": { "foregroundIntervalSeconds": 99, "chartWindowSeconds": 5, "paused": 7 },
              "startup": { "backgroundIntervalSeconds": 3 },
              "components": { "warningThresholdPercent": 10, "criticalThresholdPercent": 20 },
              "window": { "width": -5 }
            }
            """);
        var store = new SettingsStore(path);
        AppSettings settings = store.Load();
        await Assert.That(settings.Refresh.ForegroundIntervalSeconds).IsEqualTo(1);
        await Assert.That(settings.Refresh.ChartWindowSeconds).IsEqualTo(60);
        await Assert.That(settings.Refresh.Paused).IsEqualTo(0);
        await Assert.That(settings.Startup.BackgroundIntervalSeconds).IsEqualTo(5);
        await Assert.That(settings.Components.WarningThresholdPercent).IsEqualTo(60);
        await Assert.That(settings.Components.CriticalThresholdPercent).IsEqualTo(80);
        await Assert.That(settings.Window.Width).IsNull();
    }

    [Test]
    public async Task Corrupt_settings_fall_back_to_defaults_and_quarantine_copy()
    {
        string path = PathFor("settings.json");
        await File.WriteAllTextAsync(path, "{ not valid json !!!");
        var store = new SettingsStore(path);
        AppSettings settings = store.Load();

        await Assert.That(store.LastLoadUsedCorruptFallback).IsTrue();
        await Assert.That(store.LastCorruptionReason).Contains(WinTaskErrorCodes.SettingsCorrupt);
        await Assert.That(settings.Refresh.ForegroundIntervalSeconds).IsEqualTo(1);
        await Assert.That(File.Exists(path)).IsFalse();
        await Assert.That(File.Exists(path + ".corrupt")).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(path + ".corrupt")).IsEqualTo("{ not valid json !!!");
    }

    [Test]
    public async Task Newer_schema_version_falls_back_instead_of_corrupting_state()
    {
        string path = PathFor("settings.json");
        await File.WriteAllTextAsync(path, """{ "schemaVersion": 999, "appearance": { "theme": 2 } }""");
        var store = new SettingsStore(path);
        AppSettings settings = store.Load();

        await Assert.That(store.LastLoadUsedCorruptFallback).IsTrue();
        await Assert.That(store.LastCorruptionReason).Contains("newer");
        await Assert.That(settings.Appearance.Theme).IsEqualTo(AppTheme.System);
    }

    [Test]
    public async Task Oversized_settings_file_is_treated_as_corrupt()
    {
        string path = PathFor("settings.json");
        await File.WriteAllTextAsync(path, new string(' ', (int)SettingsStore.MaxSettingsBytes + 10));
        var store = new SettingsStore(path);
        AppSettings settings = store.Load();

        await Assert.That(store.LastLoadUsedCorruptFallback).IsTrue();
        await Assert.That(settings.SchemaVersion).IsEqualTo(AppSettings.CurrentSchemaVersion);
    }

    [Test]
    public async Task Legacy_schema_version_zero_migrates_to_current()
    {
        string path = PathFor("settings.json");
        await File.WriteAllTextAsync(path, """{ "appearance": { "theme": 1 }, "refresh": { "foregroundIntervalSeconds": 2 } }""");
        var store = new SettingsStore(path);
        AppSettings settings = store.Load();

        await Assert.That(store.LastLoadUsedCorruptFallback).IsFalse();
        await Assert.That(settings.SchemaVersion).IsEqualTo(AppSettings.CurrentSchemaVersion);
        await Assert.That(settings.Appearance.Theme).IsEqualTo(AppTheme.Light);
        await Assert.That(settings.Refresh.ForegroundIntervalSeconds).IsEqualTo(2d);
        await Assert.That(settings.ProcessTable).IsNotNull();
    }

    [Test]
    public async Task Save_failure_returns_structured_result()
    {
        // A directory path cannot be replaced by a file on Windows; the store reports a structured failure.
        string path = PathFor("blocked.json");
        Directory.CreateDirectory(path);
        var store = new SettingsStore(path);
        Result<AppSettings> result = await store.SaveAsync(new AppSettings());

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).IsNotNull();
        await Assert.That(result.Error!.Stage).IsEqualTo("save");
    }

    [Test]
    public async Task Log_redactor_strips_paths_url_queries_credentials_and_secret_switches()
    {
        string redacted = LogRedactor.Redact(@"open C:\Users\Alice\secret.txt via https://example.com/search?q=secret&token=abc password=hunter2 --token xyz");

        await Assert.That(redacted).DoesNotContain("Alice");
        await Assert.That(redacted).DoesNotContain("secret.txt");
        await Assert.That(redacted).DoesNotContain("hunter2");
        await Assert.That(redacted).DoesNotContain("xyz");
        await Assert.That(redacted).DoesNotContain("q=secret");
        await Assert.That(redacted).Contains("<path>");
        await Assert.That(redacted).Contains("<redacted>");
        await Assert.That(LogRedactor.Redact(@"\\server\share\file.txt")).IsEqualTo("<path>");
        await Assert.That(LogRedactor.Redact("plain message")).IsEqualTo("plain message");
        await Assert.That(LogRedactor.Redact(null)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task Rolling_log_redacts_rotates_and_never_throws()
    {
        string path = PathFor(Path.Combine("logs", "wintask.log"));
        var log = new RollingLog(path, maxBytes: 1024, maxFiles: 3);
        for (int i = 0; i < 40; i++)
        {
            log.Info("command", $@"event {i} path C:\Users\Alice\file{i}.txt password=secret{i}");
        }

        await Assert.That(File.Exists(path)).IsTrue();
        await Assert.That(File.Exists(path + ".1")).IsTrue();
        await Assert.That(File.Exists(path + ".2")).IsTrue();
        await Assert.That(File.Exists(path + ".3")).IsFalse();
        string content = await File.ReadAllTextAsync(path);
        await Assert.That(content).DoesNotContain("Alice");
        await Assert.That(content).DoesNotContain("secret");
        await Assert.That(content).Contains("<path>");

        string line = log.Format(new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.Zero), LogLevel.Warning, "bad category!", "line1\r\nline2", "E_TEST");
        await Assert.That(line).Contains("[Warning]");
        await Assert.That(line).Contains("invalid");
        await Assert.That(line).DoesNotContain("\r");
        await Assert.That(line).Contains("code=E_TEST");
    }

    [Test]
    public async Task Settings_roundtrip_persists_020_preferences_and_normalizes_bounds()
    {
        string path = PathFor("settings.json");
        var store = new SettingsStore(path);
        var settings = new AppSettings();
        settings.Refresh.ForegroundIntervalSeconds = 0.5;
        settings.Refresh.ShowKernelTime = true;
        settings.ProcessTable.ResourceDisplayMode = ResourceDisplayMode.Percent;
        settings.ProcessTable.DetailSheetWidth = 520;
        settings.ProcessTable.DetailSheetHeightPercent = 80;
        settings.ProcessTable.Columns.Add(new ProcessColumnSettings { Key = ProcessColumnKey.Threads, Visible = true, Width = 140 });
        settings.Components.DesktopMonitorEnabled = true;
        settings.Components.TaskbarMonitorEnabled = true;
        settings.Components.WarningThresholdPercent = 75;
        settings.Components.CriticalThresholdPercent = 90;
        settings.Connections.Grouped = true;
        settings.Connections.HideSystem = true;
        settings.Connections.CollapsedGroups.Add("C:\\app.exe");

        Result<AppSettings> saved = await store.SaveAsync(settings);
        await Assert.That(saved.IsSuccess).IsTrue();
        AppSettings loaded = store.Load();
        await Assert.That(loaded.Refresh.ForegroundIntervalSeconds).IsEqualTo(0.5d);
        await Assert.That(loaded.Refresh.ShowKernelTime).IsTrue();
        await Assert.That(loaded.ProcessTable.ResourceDisplayMode).IsEqualTo(ResourceDisplayMode.Percent);
        await Assert.That(loaded.ProcessTable.DetailSheetWidth).IsEqualTo(520d);
        await Assert.That(loaded.ProcessTable.DetailSheetHeightPercent).IsEqualTo(80d);
        await Assert.That(loaded.ProcessTable.Columns[0].Width).IsEqualTo(140d);
        await Assert.That(loaded.Components.DesktopMonitorEnabled).IsTrue();
        await Assert.That(loaded.Components.TaskbarMonitorEnabled).IsTrue();
        await Assert.That(loaded.Connections.Grouped).IsTrue();
        await Assert.That(loaded.Connections.HideSystem).IsTrue();
        await Assert.That(loaded.Connections.CollapsedGroups).Contains("C:\\app.exe");

        settings.ProcessTable.DetailSheetWidth = 9999;
        settings.ProcessTable.DetailSheetHeightPercent = 1;
        settings.Refresh.ForegroundIntervalSeconds = 0.25;
        settings.Window.Width = 700;
        settings.Window.Height = 400;
        settings.Normalize();
        await Assert.That(settings.ProcessTable.DetailSheetWidth).IsEqualTo(640d);
        await Assert.That(settings.ProcessTable.DetailSheetHeightPercent).IsEqualTo(30d);
        await Assert.That(settings.Refresh.ForegroundIntervalSeconds).IsEqualTo(1d);
        await Assert.That(settings.Window.Width).IsNull();
        await Assert.That(settings.Window.Height).IsNull();

        settings.ProcessTable.DetailSheetWidth = 1;
        settings.ProcessTable.DetailSheetHeightPercent = 99;
        settings.Window.Width = 800;
        settings.Window.Height = 520;
        settings.Normalize();
        await Assert.That(settings.ProcessTable.DetailSheetWidth).IsEqualTo(320d);
        await Assert.That(settings.ProcessTable.DetailSheetHeightPercent).IsEqualTo(90d);
        await Assert.That(settings.Window.Width).IsEqualTo(800d);
        await Assert.That(settings.Window.Height).IsEqualTo(520d);
    }

    [Test]
    public async Task Settings_roundtrip_persists_bounded_warning_history()
    {
        string path = PathFor("settings-alerts.json");
        var store = new SettingsStore(path);
        var settings = new AppSettings();
        settings.Diagnosis.ShowBanners = false;
        settings.Diagnosis.History.Add(new WarningHistoryEntry(
            1_700_000_000_000,
            "diagnosis",
            "warning",
            "CPU 高负载",
            "CPU 持续处于高负载",
            "cpu.saturation",
            new ProcessKey(42, 100),
            "demo.exe",
            1_700_000_000_123,
            HistoryMetricKind.Cpu,
            "performance"));
        for (int i = 0; i < 60; i++)
        {
            settings.Diagnosis.History.Add(new WarningHistoryEntry(
                1_700_000_000_000 + i,
                "toast",
                "warning",
                "警告",
                "提示 " + i));
        }

        Result<AppSettings> saved = await store.SaveAsync(settings);
        await Assert.That(saved.IsSuccess).IsTrue();
        AppSettings loaded = store.Load();
        await Assert.That(loaded.Diagnosis.ShowBanners).IsFalse();
        await Assert.That(loaded.Diagnosis.History.Count).IsEqualTo(DiagnosisSettings.MaxHistoryEntries);
        WarningHistoryEntry first = loaded.Diagnosis.History[0];
        await Assert.That(first.RuleId).IsEqualTo("cpu.saturation");
        await Assert.That(first.ProcessKey).IsEqualTo(new ProcessKey(42, 100));
        await Assert.That(first.Metric).IsEqualTo(HistoryMetricKind.Cpu);
        await Assert.That(first.TargetPage).IsEqualTo("performance");

        loaded.Diagnosis.History.Clear();
        loaded.Diagnosis.History.Add(new WarningHistoryEntry(1, "unknown", "bogus", "标题", " ", " "));
        AppSettings normalized = loaded.Normalize();
        await Assert.That(normalized.Diagnosis.History.Count).IsEqualTo(1);
        await Assert.That(normalized.Diagnosis.History[0].Severity).IsEqualTo("warning");
        await Assert.That(normalized.Diagnosis.History[0].Source).IsEqualTo("diagnosis");
        await Assert.That(normalized.Diagnosis.History[0].RuleId).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task Storage_paths_point_to_local_appdata_wintask()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        await Assert.That(StoragePaths.RootDirectory).IsEqualTo(Path.Combine(local, "WinTask"));
        await Assert.That(StoragePaths.SettingsFile).IsEqualTo(Path.Combine(local, "WinTask", "settings.json"));
        await Assert.That(StoragePaths.LogsDirectory).IsEqualTo(Path.Combine(local, "WinTask", "logs"));
        await Assert.That(StoragePaths.HistoryDatabaseFile).Contains("history.sqlite");
    }

    [Test]
    public async Task Storage_embeds_sqlite_native_library_for_single_file_release()
    {
        using Stream? resource = typeof(SqliteHistoryStore).Assembly.GetManifestResourceStream("WinTask.Storage.Native.e_sqlite3.dll");
        await Assert.That(resource).IsNotNull();
        await Assert.That(resource!.Length).IsGreaterThan(1_000_000);
        byte[] header = new byte[2];
        await Assert.That(resource.Read(header, 0, 2)).IsEqualTo(2);
        await Assert.That(header[0]).IsEqualTo((byte)'M');
        await Assert.That(header[1]).IsEqualTo((byte)'Z');
    }

    [Test]
    public async Task Startup_cleanup_removes_stale_temp_files_and_obsolete_native_versions()
    {
        string root = Path.Combine(_directory, "WinTask-root");
        string nativeRoot = Path.Combine(root, "native");
        string currentHash = SqliteNativeLoader.GetEmbeddedHashHex();
        string obsoleteHash = new('a', 64);
        string obsoleteDirectory = Path.Combine(nativeRoot, obsoleteHash);
        string currentDirectory = Path.Combine(nativeRoot, currentHash);
        Directory.CreateDirectory(obsoleteDirectory);
        Directory.CreateDirectory(currentDirectory);

        string obsoleteNativeDll = Path.Combine(obsoleteDirectory, "e_sqlite3.dll");
        string currentNativeDll = Path.Combine(currentDirectory, "e_sqlite3.dll");
        string staleNativeTemp = Path.Combine(currentDirectory, "e_sqlite3.dll.0123456789abcdef0123456789abcdef.tmp");
        string recentNativeTemp = Path.Combine(currentDirectory, "e_sqlite3.dll.abcdef0123456789abcdef0123456789.tmp");
        File.WriteAllText(obsoleteNativeDll, "old");
        File.WriteAllText(currentNativeDll, "current");
        File.WriteAllText(staleNativeTemp, "tmp");
        File.WriteAllText(recentNativeTemp, "tmp");

        string staleSettingsTemp = Path.Combine(root, "settings.json.tmp-" + new string('1', 32));
        string staleRulesTemp = Path.Combine(root, "rules.json.tmp-" + new string('2', 32));
        string recentSettingsTemp = Path.Combine(root, "settings.json.tmp-" + new string('3', 32));
        string settingsFile = Path.Combine(root, "settings.json");
        File.WriteAllText(staleSettingsTemp, "tmp");
        File.WriteAllText(staleRulesTemp, "tmp");
        File.WriteAllText(recentSettingsTemp, "tmp");
        File.WriteAllText(settingsFile, "settings");

        string unrelatedDirectory = Path.Combine(nativeRoot, "keep-me");
        Directory.CreateDirectory(unrelatedDirectory);
        string unrelatedFile = Path.Combine(unrelatedDirectory, "note.txt");
        File.WriteAllText(unrelatedFile, "keep");

        string foreignOldHash = new('b', 64);
        string foreignDirectory = Path.Combine(nativeRoot, foreignOldHash);
        Directory.CreateDirectory(foreignDirectory);
        string foreignDll = Path.Combine(foreignDirectory, "e_sqlite3.dll");
        string foreignNote = Path.Combine(foreignDirectory, "user-note.txt");
        File.WriteAllText(foreignDll, "old");
        File.WriteAllText(foreignNote, "keep");

        string nestedOldHash = new('c', 64);
        string nestedDirectory = Path.Combine(nativeRoot, nestedOldHash);
        Directory.CreateDirectory(Path.Combine(nestedDirectory, "keep-subdir"));
        File.WriteAllText(Path.Combine(nestedDirectory, "e_sqlite3.dll"), "old");

        // Near-miss names that look similar but are not generated by WinTask must stay untouched.
        string nearMissRoot = Path.Combine(root, "settings.json.tmp-not-a-guid");
        string nearMissPrefix = Path.Combine(root, "notes.tmp-" + new string('1', 32));
        string nearMissUpper = Path.Combine(root, "settings.json.tmp-" + new string('A', 32));
        string nearMissNative = Path.Combine(currentDirectory, "e_sqlite3.dll.not-a-guid.tmp");
        File.WriteAllText(nearMissRoot, "keep");
        File.WriteAllText(nearMissPrefix, "keep");
        File.WriteAllText(nearMissUpper, "keep");
        File.WriteAllText(nearMissNative, "keep");

        DateTime utcNow = new(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);
        DateTime staleTime = utcNow - TimeSpan.FromHours(25);
        DateTime recentTime = utcNow - TimeSpan.FromMinutes(30);
        File.SetLastWriteTimeUtc(obsoleteNativeDll, staleTime);
        File.SetLastWriteTimeUtc(staleNativeTemp, staleTime);
        File.SetLastWriteTimeUtc(staleSettingsTemp, staleTime);
        File.SetLastWriteTimeUtc(staleRulesTemp, staleTime);
        File.SetLastWriteTimeUtc(settingsFile, staleTime);
        File.SetLastWriteTimeUtc(foreignDll, staleTime);
        File.SetLastWriteTimeUtc(foreignNote, staleTime);
        File.SetLastWriteTimeUtc(nearMissRoot, staleTime);
        File.SetLastWriteTimeUtc(nearMissPrefix, staleTime);
        File.SetLastWriteTimeUtc(nearMissUpper, staleTime);
        File.SetLastWriteTimeUtc(nearMissNative, staleTime);
        File.SetLastWriteTimeUtc(currentNativeDll, recentTime);
        File.SetLastWriteTimeUtc(recentNativeTemp, recentTime);
        File.SetLastWriteTimeUtc(recentSettingsTemp, recentTime);

        LocalDataCleanupResult cleaned = LocalDataCleanup.Run(root, utcNow, TimeSpan.FromHours(1), removeOldNativeVersions: true);

        await Assert.That(cleaned.TempFilesRemoved).IsEqualTo(3);
        await Assert.That(cleaned.NativeVersionsRemoved).IsEqualTo(1);
        await Assert.That(Directory.Exists(obsoleteDirectory)).IsFalse();
        await Assert.That(File.Exists(obsoleteNativeDll)).IsFalse();
        await Assert.That(Directory.Exists(currentDirectory)).IsTrue();
        await Assert.That(File.Exists(currentNativeDll)).IsTrue();
        await Assert.That(File.Exists(staleNativeTemp)).IsFalse();
        await Assert.That(File.Exists(recentNativeTemp)).IsTrue();
        await Assert.That(File.Exists(staleSettingsTemp)).IsFalse();
        await Assert.That(File.Exists(staleRulesTemp)).IsFalse();
        await Assert.That(File.Exists(recentSettingsTemp)).IsTrue();
        await Assert.That(File.Exists(settingsFile)).IsTrue();
        await Assert.That(Directory.Exists(unrelatedDirectory)).IsTrue();
        await Assert.That(File.Exists(unrelatedFile)).IsTrue();
        await Assert.That(Directory.Exists(foreignDirectory)).IsTrue();
        await Assert.That(File.Exists(foreignDll)).IsTrue();
        await Assert.That(File.Exists(foreignNote)).IsTrue();
        await Assert.That(Directory.Exists(nestedDirectory)).IsTrue();
        await Assert.That(Directory.Exists(Path.Combine(nestedDirectory, "keep-subdir"))).IsTrue();
        await Assert.That(File.Exists(nearMissRoot)).IsTrue();
        await Assert.That(File.Exists(nearMissPrefix)).IsTrue();
        await Assert.That(File.Exists(nearMissUpper)).IsTrue();
        await Assert.That(File.Exists(nearMissNative)).IsTrue();
    }

    [Test]
    public async Task Concurrent_settings_saves_coalesce_and_latest_snapshot_wins()
    {
        string path = PathFor("concurrent-settings.json");
        var store = new SettingsStore(path);
        var tasks = new List<Task<Result<AppSettings>>>();
        double lastWidth = PerformanceSettings.DefaultStatsWidth;
        for (int i = 0; i < 24; i++)
        {
            var settings = new AppSettings();
            lastWidth = PerformanceSettings.MinStatsWidth + (i * 4);
            settings.Performance.StatsWidth = lastWidth;
            settings.Appearance.Theme = i % 2 == 0 ? AppTheme.Dark : AppTheme.Light;
            tasks.Add(store.SaveAsync(settings).AsTask());
        }

        Result<AppSettings>[] results = await Task.WhenAll(tasks);
        foreach (Result<AppSettings> result in results)
        {
            await Assert.That(result.IsSuccess).IsTrue();
        }

        AppSettings loaded = store.Load();
        await Assert.That(loaded.Performance.StatsWidth).IsEqualTo(lastWidth);
        await Assert.That(Directory.GetFiles(_directory, "*.tmp-*")).IsEmpty();
        await Assert.That(store.WritesCompleted).IsBetween(1L, 24L);
    }

    [Test]
    public async Task Oversized_settings_save_leaves_previous_file_intact()
    {
        string path = PathFor("settings-size-guard.json");
        var store = new SettingsStore(path);
        var original = new AppSettings();
        original.Appearance.Theme = AppTheme.Dark;
        await Assert.That((await store.SaveAsync(original)).IsSuccess).IsTrue();

        var huge = new AppSettings();
        huge.Mcp.PipeName = new string('x', (int)SettingsStore.MaxSettingsBytes + 1024);
        Result<AppSettings> result = await store.SaveAsync(huge);
        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error!.Code).IsEqualTo(WinTaskErrorCodes.InvalidArgument);
        await Assert.That(store.Load().Appearance.Theme).IsEqualTo(AppTheme.Dark);
        await Assert.That(Directory.GetFiles(_directory, "*.tmp-*")).IsEmpty();
    }

    [Test]
    public async Task Settings_store_flush_waits_latest_snapshot_and_cancel_only_stops_observer()
    {
        string path = PathFor("settings-flush.json");
        var store = new SettingsStore(path) { WriteDelayMs = 120 };
        var settings = new AppSettings();
        settings.Appearance.Theme = AppTheme.Dark;
        ValueTask<Result<AppSettings>> first = store.SaveAsync(settings);
        await Task.Delay(10);
        settings.Appearance.Theme = AppTheme.Light;
        ValueTask<Result<AppSettings>> second = store.SaveAsync(settings);
        await store.FlushAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That((await first).IsSuccess).IsTrue();
        await Assert.That((await second).IsSuccess).IsTrue();
        await Assert.That(store.Load().Appearance.Theme).IsEqualTo(AppTheme.Light);
        await Assert.That(Directory.GetFiles(_directory, "*.tmp-*")).IsEmpty();

        string cancelPath = PathFor("settings-flush-cancel.json");
        var cancelStore = new SettingsStore(cancelPath) { WriteDelayMs = 250 };
        var secondSettings = new AppSettings();
        ValueTask<Result<AppSettings>> pendingSave = cancelStore.SaveAsync(secondSettings);
        using var cancellation = new CancellationTokenSource(25);
        bool canceled = false;
        try
        {
            await cancelStore.FlushAsync(cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            canceled = true;
        }

        await Assert.That(canceled).IsTrue();
        Result<AppSettings> saved = await pendingSave.AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That(saved.IsSuccess).IsTrue();
        await cancelStore.FlushAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That(File.Exists(cancelPath)).IsTrue();
    }

    [Test]
    public async Task Settings_exit_probe_flushes_slow_save_across_process_exit_and_reloads()
    {
        string helper = FindSettingsExitProbe();
        string path = PathFor("exit-probe-settings.json");
        var initialStore = new SettingsStore(path);
        var initial = new AppSettings();
        initial.Appearance.Theme = AppTheme.Light;
        await Assert.That((await initialStore.SaveAsync(initial)).IsSuccess).IsTrue();

        int exitCode = await RunSettingsExitProbeAsync(helper, path, writeDelayMs: 150, timeoutMs: 2000, theme: "dark", interval: 2, flip: false);
        await Assert.That(exitCode).IsEqualTo(0);
        AppSettings reloaded = new SettingsStore(path).Load();
        await Assert.That(reloaded.Appearance.Theme).IsEqualTo(AppTheme.Dark);
        await Assert.That(reloaded.Window.Left).IsEqualTo(122d);
        await Assert.That(reloaded.Window.Width).IsEqualTo(1102d);
        await Assert.That(reloaded.Refresh.ForegroundIntervalSeconds).IsEqualTo(2d);
        await Assert.That(reloaded.Language.Preference).IsEqualTo(LanguagePreference.English);
        await Assert.That(Directory.GetFiles(_directory, "*.tmp-*")).IsEmpty();

        // A second process rewrites the same file on a slow disk and the next instance reads it back.
        int secondExit = await RunSettingsExitProbeAsync(helper, path, writeDelayMs: 120, timeoutMs: 2000, theme: "dark", interval: 5, flip: true);
        await Assert.That(secondExit).IsEqualTo(0);
        AppSettings reloadedAgain = new SettingsStore(path).Load();
        await Assert.That(reloadedAgain.Appearance.Theme).IsEqualTo(AppTheme.Light);
        await Assert.That(reloadedAgain.Window.Left).IsEqualTo(125d);
        await Assert.That(reloadedAgain.Refresh.ForegroundIntervalSeconds).IsEqualTo(5d);
        await Assert.That(reloadedAgain.Language.Preference).IsEqualTo(LanguagePreference.SimplifiedChinese);
        await Assert.That(Directory.GetFiles(_directory, "*.tmp-*")).IsEmpty();
    }

    private static string FindSettingsExitProbe()
    {
        string? directory = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(directory))
        {
            string slnx = Path.Combine(directory, "WinTask.slnx");
            if (File.Exists(slnx))
            {
                string configuration = AppContext.BaseDirectory.Contains("\\Debug\\", StringComparison.OrdinalIgnoreCase) ? "Debug" : "Release";
                string helper = Path.Combine(directory, "tests", "WinTask.SettingsExitProbe", "bin", configuration, "net11.0", "WinTask.SettingsExitProbe.exe");
                if (!File.Exists(helper))
                {
                    throw new FileNotFoundException("Settings exit probe helper was not built", helper);
                }

                return helper;
            }

            directory = Path.GetDirectoryName(directory);
        }

        throw new DirectoryNotFoundException("WinTask.slnx not found from test output directory");
    }

    private static async Task<int> RunSettingsExitProbeAsync(
        string helper,
        string settingsPath,
        int writeDelayMs,
        int timeoutMs,
        string theme,
        int interval,
        bool flip)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = helper,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add("--settings");
        startInfo.ArgumentList.Add(settingsPath);
        startInfo.ArgumentList.Add("--write-delay-ms");
        startInfo.ArgumentList.Add(writeDelayMs.ToString(System.Globalization.CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add("--timeout-ms");
        startInfo.ArgumentList.Add(timeoutMs.ToString(System.Globalization.CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add("--theme");
        startInfo.ArgumentList.Add(theme);
        startInfo.ArgumentList.Add("--interval");
        startInfo.ArgumentList.Add(interval.ToString(System.Globalization.CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add("--flip");
        startInfo.ArgumentList.Add(flip ? "1" : "0");
        using Process? process = Process.Start(startInfo);
        if (process is null)
        {
            throw new InvalidOperationException("Failed to start settings exit probe");
        }

        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await process.WaitForExitAsync(timeout.Token);
        string error = await stderr;
        _ = await stdout;
        if (!string.IsNullOrWhiteSpace(error))
        {
            Console.Error.WriteLine(error);
        }

        return process.ExitCode;
    }

    [Test]
    public async Task Cleanup_removes_stale_owned_imports_and_exports_and_respects_quota()
    {
        string root = Path.Combine(_directory, "archive-root");
        string imports = Path.Combine(root, "imports");
        string exports = Path.Combine(root, "exports");
        Directory.CreateDirectory(imports);
        Directory.CreateDirectory(exports);
        DateTime utcNow = new(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);
        DateTime stale = utcNow - TimeSpan.FromHours(2);
        DateTime recent = utcNow - TimeSpan.FromMinutes(10);

        string staleImport = Path.Combine(imports, "imported-20260101-120000-abcdef12.db");
        string freshImport = Path.Combine(imports, "imported-20260102-120000-abcdef13.db");
        string foreignImport = Path.Combine(imports, "user.db");
        string staleExport = Path.Combine(exports, "history-20260101-120000.wtrace");
        string freshExport = Path.Combine(exports, "history-20260102-120000.wtrace");
        string foreignExport = Path.Combine(exports, "notes.wtrace");
        File.WriteAllText(staleImport, "stale import");
        File.SetLastWriteTimeUtc(staleImport, stale);
        File.SetAttributes(staleImport, File.GetAttributes(staleImport) | FileAttributes.ReadOnly);
        File.WriteAllText(freshImport, "fresh import");
        File.SetLastWriteTimeUtc(freshImport, recent);
        File.WriteAllText(foreignImport, "foreign");
        File.SetLastWriteTimeUtc(foreignImport, stale);
        File.WriteAllText(staleExport, "stale export");
        File.SetLastWriteTimeUtc(staleExport, stale);
        File.WriteAllText(freshExport, "fresh export");
        File.SetLastWriteTimeUtc(freshExport, recent);
        File.WriteAllText(foreignExport, "foreign");
        File.SetLastWriteTimeUtc(foreignExport, stale);

        LocalDataCleanupResult cleaned = LocalDataCleanup.Run(root, utcNow, TimeSpan.FromHours(1), removeOldNativeVersions: false);
        await Assert.That(cleaned.TempFilesRemoved).IsEqualTo(2);
        await Assert.That(File.Exists(staleImport)).IsFalse().Because("stale read-only imported copies are WinTask-owned and reclaimable");
        await Assert.That(File.Exists(staleExport)).IsFalse();
        await Assert.That(File.Exists(freshImport)).IsTrue();
        await Assert.That(File.Exists(freshExport)).IsTrue();
        await Assert.That(File.Exists(foreignImport)).IsTrue();
        await Assert.That(File.Exists(foreignExport)).IsTrue();

        string quotaRoot = Path.Combine(_directory, "quota-root");
        string quotaImports = Path.Combine(quotaRoot, "imports");
        Directory.CreateDirectory(quotaImports);
        for (int i = 0; i < 10; i++)
        {
            string path = Path.Combine(quotaImports, "imported-20260101-120000-000000" + i.ToString("X2", System.Globalization.CultureInfo.InvariantCulture) + ".db");
            File.WriteAllText(path, "import " + i);
            File.SetLastWriteTimeUtc(path, utcNow - TimeSpan.FromMinutes(30 - i));
        }

        LocalDataCleanupResult quotaCleaned = LocalDataCleanup.Run(quotaRoot, utcNow, TimeSpan.FromHours(1), removeOldNativeVersions: false);
        await Assert.That(quotaCleaned.TempFilesRemoved).IsEqualTo(2);
        await Assert.That(Directory.GetFiles(quotaImports).Length).IsEqualTo(8);
    }
}
