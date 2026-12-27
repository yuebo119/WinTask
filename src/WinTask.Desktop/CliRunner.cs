using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Engine;
using WinTask.Storage;
using WinTask.UI;
using WinTask.Windows;

namespace WinTask.Desktop;

/// <summary>
/// Single-exe read-only CLI (`WinTask.exe --cli ...`). Never opens UI, never mutates processes
/// or services; history export can write files only after explicit --output/--overwrite.
/// </summary>
internal static class CliRunner
{
    private const int ExitOk = 0;
    private const int ExitFailure = 1;
    private const int ExitUsage = 2;
    private const int ExitUnavailable = 4;
    private static LanguagePreference s_language = LanguagePreference.System;

    private static string T(string text) => Loc.TranslateFor(s_language, text);

    private static LanguagePreference ResolveLanguageHint(IReadOnlyList<string> args)
    {
        for (int i = 0; i + 1 < args.Count; i++)
        {
            if (!string.Equals(args[i], "--lang", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return (args[i + 1] ?? string.Empty).Trim().ToLowerInvariant() switch
            {
                "zh" or "zh-cn" or "zh-hans" => LanguagePreference.SimplifiedChinese,
                "en" or "en-us" => LanguagePreference.English,
                _ => LanguagePreference.System,
            };
        }

        return LanguagePreference.System;
    }

    /// <summary>Resolves the history database path from --db, configured History.Directory, or the default location.</summary>
    private static string ResolveHistoryDatabasePath(CliOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.DatabasePath))
        {
            return options.DatabasePath!;
        }

        try
        {
            AppSettings settings = new SettingsStore().Load();
            if (!string.IsNullOrWhiteSpace(settings.History.Directory))
            {
                return Path.Combine(settings.History.Directory!, "history.sqlite");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
        }

        return StoragePaths.HistoryDatabaseFile;
    }

    /// <summary>
    /// Local-only sampling probe (`--sampling-probe [file] --sampling-probe-seconds N`): runs the
    /// real Windows source set with the Latest-Truth coordinator for N seconds, then writes
    /// zero-telemetry per-source P50/P95/P99, start lag, fresh age, drop/coalesce/reset counters,
    /// snapshot publish interval and thread count. Local tool only; never changes CLI/MCP schema.
    /// </summary>
    public static int RunSamplingProbe(string? outputPath, int seconds)
    {
        int durationSeconds = Math.Clamp(seconds, 1, 300);
        TimeProvider time = TimeProvider.System;
        var store = new SnapshotStore();
        var meters = new PerformanceMeters();
        using var windows = new WindowsPlatformServices(time, store);
        using var sampler = new SamplingCoordinator(
            new SamplingSources(
                windows.SnapshotSource,
                windows.GpuSource,
                windows.DiskSource,
                windows.NetworkSource,
                windows.EtwNetworkSource,
                windows.BatterySource,
                windows.WorkUnitSource),
            store,
            time,
            new SamplingOptions
            {
                ForegroundIntervalSeconds = 1,
                BackgroundIntervalSeconds = 5,
                PoolCapacity = 4,
            },
            meters: meters);
        var intervals = new TimingRing(240);
        long lastPublished = 0;
        sampler.SnapshotPublished += _ =>
        {
            long now = time.GetTimestamp();
            if (lastPublished != 0)
            {
                intervals.Add(time.GetElapsedTime(lastPublished, now).TotalMilliseconds);
            }

            lastPublished = now;
        };

        using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(durationSeconds)))
        {
            try
            {
                sampler.RunAsync(cts.Token).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
            }
        }

        var inv = CultureInfo.InvariantCulture;
        var builder = new StringBuilder(1024);
        builder.Append(inv, $"samplingProbeSeconds={durationSeconds}\n");
        builder.Append(inv, $"publishCount={store.PublishCount}\n");
        builder.Append(inv, $"snapshotIntervalP50Ms={intervals.P50:0.00}\n");
        builder.Append(inv, $"snapshotIntervalP95Ms={intervals.P95:0.00}\n");
        builder.Append(inv, $"snapshotIntervalP99Ms={intervals.P99:0.00}\n");
        using (Process process = Process.GetCurrentProcess())
        {
            process.Refresh();
            builder.Append(inv, $"threads={process.Threads.Count}\n");
        }

        builder.Append(meters.FormatSourceDiagnostics());
        builder.Append(windows.MetadataResolver.ManifestCacheSummary).Append('\n');
        using (SnapshotLease? lease = store.AcquireLatest())
        {
            if (lease is not null)
            {
                ProcessSnapshot snapshot = lease.Snapshot;
                builder.Append(inv, $"snapshotSequence={snapshot.Sequence}\nsnapshotTimestampUnixMs={snapshot.TimestampUnixMs}\n");
                for (int i = 0; i < snapshot.SourceStates.Count; i++)
                {
                    SourceSnapshotState state = snapshot.SourceStates[i];
                    builder.Append(inv, $"source.{state.SourceName}.status={state.Status}\nsource.{state.SourceName}.ageMs={state.AgeMs}\nsource.{state.SourceName}.sampledAtUnixMs={state.SampledAtUnixMs}\nsource.{state.SourceName}.sequence={state.Sequence}\nsource.{state.SourceName}.errorCode={state.ErrorCode ?? "-"}\n");
                }
            }
        }

        string text = builder.ToString();
        Console.Write(text);
        if (!string.IsNullOrWhiteSpace(outputPath))
        {
            File.WriteAllText(outputPath, text);
        }

        return ExitOk;
    }

    /// <summary>
    /// Local-only read-only Bluetooth probe (`--bluetooth-probe [file]`): performs one real
    /// WindowsBluetoothSource refresh (adapter/Radio/dual selector/AEP + Win32 supplement) and
    /// writes a redacted summary (counts/categories/states only; never names or addresses).
    /// </summary>
    public static int RunBluetoothProbe(string? outputPath)
    {
        using var source = new WindowsBluetoothSource();
        source.SetActive(true);
        long deadline = Environment.TickCount64 + 5000;
        while (source.RefreshCount == 0 && Environment.TickCount64 < deadline)
        {
            Thread.Sleep(25);
        }

        source.SetActive(false);
        Result<BluetoothMetrics> read = source.ReadAsync().GetAwaiter().GetResult();
        BluetoothMetrics metrics = read.IsSuccess && read.Value is not null ? read.Value : BluetoothMetrics.Unavailable;

        var inv = CultureInfo.InvariantCulture;
        var builder = new StringBuilder(512);
        int connected = 0;
        int lowEnergy = 0;
        int unknownAddress = 0;
        int classicOther = 0;
        var connectedBatteryValues = new List<int>();
        Dictionary<BluetoothDeviceCategory, int> categories = new();
        for (int i = 0; i < metrics.Devices.Count; i++)
        {
            BluetoothDeviceMetrics device = metrics.Devices[i];
            if (device.IsConnected == true)
            {
                connected++;
                if (device.BatteryPercent is { } batteryPercent)
                {
                    connectedBatteryValues.Add(batteryPercent);
                }
            }

            if (device.IsLowEnergy)
            {
                lowEnergy++;
            }

            if (string.IsNullOrEmpty(device.Address))
            {
                unknownAddress++;
            }

            if (!device.IsLowEnergy && device.Category == BluetoothDeviceCategory.Other)
            {
                classicOther++;
            }

            categories[device.Category] = categories.TryGetValue(device.Category, out int count) ? count + 1 : 1;
        }

        builder.Append(inv, $"bluetooth.isPresent={metrics.IsPresent}\n");
        builder.Append(inv, $"bluetooth.radioState={metrics.RadioState}\n");
        builder.Append(inv, $"bluetooth.hasAdapterName={!string.IsNullOrWhiteSpace(metrics.AdapterName)}\n");
        builder.Append(inv, $"bluetooth.hasAddress={!string.IsNullOrWhiteSpace(metrics.Address)}\n");
        builder.Append(inv, $"bluetooth.manufacturer={metrics.Manufacturer ?? "-"}\n");
        builder.Append(inv, $"bluetooth.connectable={FormatNullableBool(metrics.Connectable)}\n");
        builder.Append(inv, $"bluetooth.discoverable={FormatNullableBool(metrics.Discoverable)}\n");
        builder.Append(inv, $"bluetooth.deviceCount={metrics.Devices.Count}\n");
        builder.Append(inv, $"bluetooth.connectedCount={connected}\n");
        builder.Append(inv, $"bluetooth.lowEnergyMarked={lowEnergy}\n");
        builder.Append(inv, $"bluetooth.unknownAddressCount={unknownAddress}\n");
        builder.Append(inv, $"bluetooth.classicOtherCount={classicOther}\n");
        connectedBatteryValues.Sort();
        builder.Append(inv, $"bluetooth.connectedBatteryKnownCount={connectedBatteryValues.Count}\n");
        builder.Append(inv, $"bluetooth.connectedBatteryValues={string.Join(",", connectedBatteryValues)}\n");
        foreach (KeyValuePair<BluetoothDeviceCategory, int> pair in categories)
        {
            builder.Append(inv, $"bluetooth.category.{pair.Key}={pair.Value}\n");
        }

        builder.Append(inv, $"bluetooth.isRefreshing={source.IsRefreshing}\n");
        builder.Append(inv, $"bluetooth.refreshCount={source.RefreshCount}\n");
        builder.Append(inv, $"bluetooth.successCount={source.SuccessCount}\n");
        builder.Append(inv, $"bluetooth.failureCount={source.FailureCount}\n");
        builder.Append(inv, $"bluetooth.lastError={source.LastError ?? "-"}\n");

        string text = builder.ToString();
        Console.Write(text);
        if (!string.IsNullOrWhiteSpace(outputPath))
        {
            File.WriteAllText(outputPath, text);
        }

        return ExitOk;
    }

    private static string FormatNullableBool(bool? value) => value is null ? "-" : value.Value ? "true" : "false";

    public static int Run(string[] rawArgs)
    {
        s_language = ResolveLanguageHint(rawArgs);
        var args = new List<string>();
        for (int i = 0; i < rawArgs.Length; i++)
        {
            if (string.Equals(rawArgs[i], "--cli", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            args.Add(rawArgs[i]);
        }

        Result<CliOptions> parsed = CliParser.Parse(args);
        if (!parsed.IsSuccess)
        {
            string command = args.Count > 0 ? args[0] : "cli";
            return Fail(command, parsed.Error!.Code, parsed.Error.Message, parsed.Error.Stage, ExitUsage, json: args.Contains("--json"));
        }

        CliOptions options = parsed.Value;
        s_language = options.Language;
        try
        {
            return options.Command switch
            {
                CliCommand.Help => PrintHelp(),
                CliCommand.Version => PrintVersion(options),
                CliCommand.Processes => RunProcessesAsync(options).GetAwaiter().GetResult(),
                CliCommand.Performance => RunPerformanceAsync(options).GetAwaiter().GetResult(),
                CliCommand.Services => RunServicesAsync(options).GetAwaiter().GetResult(),
                CliCommand.Startup => RunStartupAsync(options).GetAwaiter().GetResult(),
                CliCommand.History => RunHistoryAsync(options).GetAwaiter().GetResult(),
                CliCommand.Diagnosis => RunDiagnosisAsync(options).GetAwaiter().GetResult(),
                CliCommand.Export => RunExportAsync(options).GetAwaiter().GetResult(),
                _ => ExitUsage,
            };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return Fail(CommandName(options.Command), WinTaskErrorCodes.SourceFailed, "CLI 执行失败：" + ex.GetType().Name, "cli", ExitFailure, options.Json);
        }
    }

    private static int PrintHelp()
    {
        Console.WriteLine(T("WinTask CLI（只读，不弹 UI）"));
        Console.WriteLine(T("  用法: WinTask --cli <command> [options] [--json]"));
        Console.WriteLine(T("  命令:"));
        Console.WriteLine(T("    processes              当前进程快照（名称/PID/CPU/内存/磁盘/网络/GPU/电源，无命令行）"));
        Console.WriteLine(T("    performance            系统 CPU/内存/磁盘/网络/GPU/电池"));
        Console.WriteLine(T("    services               服务列表"));
        Console.WriteLine(T("    startup                启动项（含登录时间线影响，如有历史）"));
        Console.WriteLine(T("    history                本地历史（--range 1h|24h|7d 或 --from/--to Unix ms）"));
        Console.WriteLine(T("    diagnosis              Why Slow 本地诊断"));
        Console.WriteLine("    export <history|diagnosis> --output <path> [--format csv|json|wtrace]");
        Console.WriteLine(T("  选项:"));
        Console.WriteLine(T("    --json                 稳定 schemaVersion=1 的 JSON 输出"));
        Console.WriteLine(T("    --lang zh|en|system    输出语言（默认跟随系统）"));
        Console.WriteLine(T("    --range 1h|24h|7d      历史时间范围（默认 24h）"));
        Console.WriteLine(T("    --from/--to <unix ms>  自定义时间范围"));
        Console.WriteLine(T("    --limit <1-500>        Top 进程数量上限（默认 50）"));
        Console.WriteLine(T("    --db <path>            指定历史数据库路径"));
        Console.WriteLine(T("    --format csv|json|wtrace 导出格式（默认 json）"));
        Console.WriteLine(T("    --overwrite            允许覆盖已存在的导出文件"));
        Console.WriteLine(T("    --redact / --no-redact 导出脱敏（默认脱敏）"));
        Console.WriteLine(T("  退出码: 0 成功；2 参数/文件冲突；3 权限不足；4 不可用/未找到；1 其他失败"));
        return ExitOk;
    }

    private static int PrintVersion(CliOptions options)
    {
        if (options.Json)
        {
            Console.WriteLine(CliEnvelope.Success("version", "{\"version\":\"" + AppRuntime.DefaultVersion + "\",\"schemaVersion\":" + CliParser.SchemaVersion + "}", NowMs()));
        }
        else
        {
            Console.WriteLine("WinTask " + AppRuntime.DefaultVersion);
        }

        return ExitOk;
    }

    private static async Task<int> RunProcessesAsync(CliOptions options)
    {
        CliSample sample = await TakeSampleAsync().ConfigureAwait(false);
        try
        {
            List<CliProcessInfo> processes = MapProcesses(sample.Lease.Snapshot);
            if (processes.Count > options.Limit)
            {
                processes.RemoveRange(options.Limit, processes.Count - options.Limit);
            }

            if (options.Json)
            {
                string json = JsonSerializer.Serialize(processes, DomainJsonContext.Default.ListCliProcessInfo);
                Console.WriteLine(CliEnvelope.Success("processes", json, NowMs()));
            }
            else
            {
                Console.WriteLine(T("PID\t名称\tCPU%\t内存\t磁盘B/s\t网络Mbps\tGPU%\t电源"));
                foreach (CliProcessInfo p in processes)
                {
                    Console.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"{p.Pid}\t{p.Name}\t{Fmt(p.CpuPercent, "0.0")}\t{MetricFormatter.FormatBytes(p.MemoryBytes)}\t{Fmt(p.DiskBytesPerSecond, "0")}\t{Fmt(p.NetworkMbps, "0.00")}\t{Fmt(p.GpuPercent, "0.0")}\t{p.Power ?? "—"}"));
                }
            }

            return ExitOk;
        }
        finally
        {
            sample.Dispose();
        }
    }

    private static async Task<int> RunPerformanceAsync(CliOptions options)
    {
        CliSample sample = await TakeSampleAsync().ConfigureAwait(false);
        try
        {
            SystemMetrics system = sample.Lease.Snapshot.System;
            CliPerformanceInfo performance = MapPerformance(system);
            if (options.Json)
            {
                string json = JsonSerializer.Serialize(performance, DomainJsonContext.Default.CliPerformanceInfo);
                Console.WriteLine(CliEnvelope.Success("performance", json, NowMs()));
            }
            else
            {
                Console.WriteLine(T(string.Create(CultureInfo.InvariantCulture, $"CPU: {MetricFormatter.FormatPercent(performance.CpuPercent)}（内核 {MetricFormatter.FormatPercent(performance.KernelPercent)} / 用户 {MetricFormatter.FormatPercent(performance.UserPercent)}）")));
                Console.WriteLine(T(string.Create(CultureInfo.InvariantCulture, $"内存: {MetricFormatter.FormatPercent(performance.MemoryUsedPercent)}，可用 {MetricFormatter.FormatBytes(performance.MemoryAvailableBytes)} / {MetricFormatter.FormatBytes(performance.MemoryTotalBytes)}")));
                Console.WriteLine(T(string.Create(CultureInfo.InvariantCulture, $"磁盘: {performance.Disks.Count} 个；网络: {performance.Networks.Count} 个；GPU: {performance.Gpus.Count} 个")));
                Console.WriteLine(T(string.Create(CultureInfo.InvariantCulture, $"电池: {MetricFormatter.FormatPercent(performance.BatteryPercent)}；NPU: {MetricFormatter.FormatPercent(performance.NpuPercent)}")));
            }

            return ExitOk;
        }
        finally
        {
            sample.Dispose();
        }
    }

    private static async Task<int> RunServicesAsync(CliOptions options)
    {
        var store = new WindowsServiceStore();
        Result<IReadOnlyList<ServiceInfo>> result = await store.QueryAllAsync().ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return Fail("services", result.Error?.Code ?? WinTaskErrorCodes.SourceFailed, result.Error?.Message ?? "读取服务失败", result.Error?.Stage, ExitUnavailable, options.Json);
        }

        var services = new List<CliServiceInfo>(result.Value.Count);
        for (int i = 0; i < result.Value.Count; i++)
        {
            ServiceInfo service = result.Value[i];
            services.Add(new CliServiceInfo(service.Name, service.DisplayName, service.Status.ToString(), service.StartType.ToString(), service.IsProtected));
        }

        if (options.Json)
        {
            string json = JsonSerializer.Serialize(services, DomainJsonContext.Default.ListCliServiceInfo);
            Console.WriteLine(CliEnvelope.Success("services", json, NowMs()));
        }
        else
        {
            Console.WriteLine(T("名称\t显示名\t状态\t启动类型\t受保护"));
            foreach (CliServiceInfo service in services)
            {
                Console.WriteLine($"{service.Name}\t{service.DisplayName}\t{service.Status}\t{service.StartType}\t{T(service.IsProtected ? "是" : "否")}");
            }
        }

        return ExitOk;
    }

    private static async Task<int> RunStartupAsync(CliOptions options)
    {
        var store = new WindowsStartupStore();
        Result<IReadOnlyList<StartupItem>> result = await store.QueryAsync().ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return Fail("startup", result.Error?.Code ?? WinTaskErrorCodes.SourceFailed, result.Error?.Message ?? "读取启动项失败", result.Error?.Stage, ExitUnavailable, options.Json);
        }

        IReadOnlyList<StartupImpact>? impacts = null;
        string historyPath = ResolveHistoryDatabasePath(options);
        if (File.Exists(historyPath))
        {
            Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpenReadOnly(historyPath);
            if (opened.IsSuccess)
            {
                await using SqliteHistoryStore historyStore = opened.Value;
                var settings = new HistorySettings();
                await using var history = new HistoryService(historyStore, null, settings, startMaintenance: false);
                var impactService = new StartupImpactService(store, history);
                Result<IReadOnlyList<StartupImpact>> impactResult = await impactService.AnalyzeAsync().ConfigureAwait(false);
                if (impactResult.IsSuccess)
                {
                    impacts = impactResult.Value;
                }
            }
        }

        var items = new List<CliStartupInfo>(result.Value.Count);
        for (int i = 0; i < result.Value.Count; i++)
        {
            StartupItem item = result.Value[i];
            string? impact = null;
            if (impacts is not null)
            {
                for (int j = 0; j < impacts.Count; j++)
                {
                    if (string.Equals(impacts[j].ItemId, item.Id, StringComparison.Ordinal))
                    {
                        impact = impacts[j].Level switch
                        {
                            StartupImpactLevel.High => "High",
                            StartupImpactLevel.Medium => "Medium",
                            StartupImpactLevel.Low => "Low",
                            _ => null,
                        };
                        break;
                    }
                }
            }

            // Public DTO ids are stable ordinals, never raw internal task/registry paths.
            string publicId = "startup-" + (i + 1).ToString(CultureInfo.InvariantCulture);
            items.Add(new CliStartupInfo(publicId, item.Name, item.Publisher, item.IsEnabled, item.Location.ToString(), impact));
        }

        if (options.Json)
        {
            string json = JsonSerializer.Serialize(items, DomainJsonContext.Default.ListCliStartupInfo);
            Console.WriteLine(CliEnvelope.Success("startup", json, NowMs()));
        }
        else
        {
            Console.WriteLine(T("名称\t状态\t位置\t影响\t发布者"));
            foreach (CliStartupInfo item in items)
            {
                Console.WriteLine($"{item.Name}\t{T(item.IsEnabled ? "已启用" : "已禁用")}\t{item.Location}\t{item.Impact ?? "—"}\t{item.Publisher ?? "—"}");
            }
        }

        return ExitOk;
    }

    private static async Task<int> RunHistoryAsync(CliOptions options)
    {
        string dbPath = ResolveHistoryDatabasePath(options);
        if (!File.Exists(dbPath))
        {
            return Fail("history", WinTaskErrorCodes.HistoryUnavailable, "找不到历史数据库（可能尚未启用本地历史）", "history", ExitUnavailable, options.Json);
        }

        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpenReadOnly(dbPath);
        if (!opened.IsSuccess)
        {
            return Fail("history", opened.Error?.Code ?? WinTaskErrorCodes.HistoryUnavailable, opened.Error?.Message ?? "无法打开历史数据库", "history", ExitUnavailable, options.Json);
        }

        await using SqliteHistoryStore store = opened.Value;
        (long from, long to) = ResolveRange(options);
        CliHistoryResult? data = await QueryHistoryAsync(store, from, to, options.Limit).ConfigureAwait(false);
        if (data is null)
        {
            return Fail("history", WinTaskErrorCodes.SourceFailed, "历史查询失败", "history", ExitFailure, options.Json);
        }

        if (options.Json)
        {
            string json = JsonSerializer.Serialize(data, DomainJsonContext.Default.CliHistoryResult);
            Console.WriteLine(CliEnvelope.Success("history", json, NowMs()));
        }
        else
        {
            Console.WriteLine(T(string.Create(CultureInfo.InvariantCulture, $"历史 {AppModel_FormatTime(from)} – {AppModel_FormatTime(to)}：{data.Frames.Count} 帧，{data.TopProcesses.Count} 个 Top 进程，{data.Events.Count} 个事件")));
            Console.WriteLine(T("时间\tCPU%\t内存%\t磁盘%\t磁盘延迟ms\t网络B/s\tGPU%"));
            foreach (HistoryFramePoint frame in data.Frames)
            {
                Console.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"{AppModel_FormatTime(frame.TimestampUnixMs)}\t{Fmt(frame.CpuPercent, "0.0")}\t{Fmt(frame.MemoryUsedPercent, "0.0")}\t{Fmt(frame.DiskActivityPercent, "0.0")}\t{Fmt(frame.DiskLatencyMs, "0.0")}\t{Fmt(frame.NetworkTotalBytesPerSecond, "0")}\t{Fmt(frame.GpuPercent, "0.0")}"));
            }

            Console.WriteLine(T("Top 进程:"));
            foreach (CliHistoryProcessInfo process in data.TopProcesses)
            {
                Console.WriteLine(T(string.Create(CultureInfo.InvariantCulture, $"  {process.Name} (PID {process.Pid}) 平均 CPU {Fmt(process.AverageCpuPercent, "0.0")}% 峰值 {Fmt(process.PeakCpuPercent, "0.0")}% 样本 {process.SampleCount}")));
            }
        }

        return ExitOk;
    }

    private static async Task<int> RunDiagnosisAsync(CliOptions options)
    {
        CliSample sample = await TakeSampleAsync().ConfigureAwait(false);
        try
        {
            IHistoryService? history = null;
            SqliteHistoryStore? store = null;
            string dbPath = ResolveHistoryDatabasePath(options);
            if (File.Exists(dbPath))
            {
                Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpenReadOnly(dbPath);
                if (opened.IsSuccess)
                {
                    store = opened.Value;
                    history = new HistoryService(store, null, new HistorySettings(), startMaintenance: false);
                }
            }

            try
            {
                var proxyStore = new SnapshotStore();
                sample.Lease.Snapshot.AddRef();
                proxyStore.Publish(sample.Lease.Snapshot);
                try
                {
                    using var diagnosis = new DiagnosisService(
                        proxyStore,
                        history,
                        new WindowsWaitChainProbe(),
                        new HistorySettings());
                    DiagnosisReport report = await diagnosis.AnalyzeAsync().ConfigureAwait(false);
                    var items = new List<CliDiagnosisInfo>(report.Diagnoses.Count);
                    for (int i = 0; i < report.Diagnoses.Count; i++)
                    {
                        Diagnosis d = report.Diagnoses[i];
                        var evidence = new List<CliDiagnosisEvidenceInfo>();
                        if (d.Evidence is not null)
                        {
                            for (int e = 0; e < d.Evidence.Count; e++)
                            {
                                DiagnosisEvidence ev = d.Evidence[e];
                                evidence.Add(new CliDiagnosisEvidenceInfo(T(ev.Label), T(ev.Value), ev.ProcessKey?.Pid, ev.ProcessName));
                            }
                        }

                        items.Add(new CliDiagnosisInfo(d.RuleId, d.RuleVersion, T(d.Title), T(d.Summary), d.Severity.ToString(), d.Confidence, d.Status.ToString(), d.Explanation is null ? null : T(d.Explanation), evidence));
                    }

                    var result = new CliDiagnosisResult(report.IsPartial, report.ElapsedMs, report.TimestampUnixMs, items);
                    if (options.Json)
                    {
                        string json = JsonSerializer.Serialize(result, DomainJsonContext.Default.CliDiagnosisResult);
                        Console.WriteLine(CliEnvelope.Success("diagnosis", json, NowMs()));
                    }
                    else if (items.Count == 0)
                    {
                        Console.WriteLine(T(string.Create(CultureInfo.InvariantCulture, $"没有诊断建议（{report.ElapsedMs:0.0} ms）")));
                    }
                    else
                    {
                        foreach (CliDiagnosisInfo item in items)
                        {
                            Console.WriteLine(T(string.Create(CultureInfo.InvariantCulture, $"[{item.Severity}] {item.Title}：{item.Summary}（置信度 {item.Confidence * 100:0}%）")));
                        }
                    }

                    return ExitOk;
                }
                finally
                {
                    proxyStore.Clear();
                }
            }
            finally
            {
                if (history is IAsyncDisposable asyncDisposable)
                {
                    await asyncDisposable.DisposeAsync().ConfigureAwait(false);
                }
                else if (store is not null)
                {
                    await store.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
        finally
        {
            sample.Dispose();
        }
    }

    private static async Task<int> RunExportAsync(CliOptions options)
    {
        string output = Path.GetFullPath(options.OutputPath!);
        if (File.Exists(output) && !options.Overwrite)
        {
            return Fail("export", WinTaskErrorCodes.FileExists, "输出文件已存在；需要 --overwrite 明确覆盖", "export", ExitUsage, options.Json);
        }

        string format = options.Format ?? "json";
        if (options.ExportSource == "history" && format == "wtrace")
        {
            string dbPath = ResolveHistoryDatabasePath(options);
            if (!File.Exists(dbPath))
            {
                return Fail("export", WinTaskErrorCodes.HistoryUnavailable, "找不到历史数据库", "export", ExitUnavailable, options.Json);
            }

            Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpenReadOnly(dbPath);
            if (!opened.IsSuccess)
            {
                return Fail("export", opened.Error?.Code ?? WinTaskErrorCodes.HistoryUnavailable, opened.Error?.Message ?? "无法打开历史数据库", "export", ExitUnavailable, options.Json);
            }

            await using SqliteHistoryStore store = opened.Value;
            (long from, long to) = ResolveRange(options);
            Result<HistoryExportResult> exported = await store.ExportWtTraceAsync(new HistoryExportRequest(
                output,
                options.FromUnixMs is null && options.ToUnixMs is null ? null : from,
                options.FromUnixMs is null && options.ToUnixMs is null ? null : to,
                options.Redact,
                options.Overwrite)).ConfigureAwait(false);
            if (!exported.IsSuccess || !exported.Value.Success)
            {
                string code = exported.Error?.Code ?? WinTaskErrorCodes.SourceFailed;
                return Fail("export", code, exported.Error?.Message ?? exported.Value?.Error ?? "导出 .wtrace 失败", "export", code == WinTaskErrorCodes.FileExists ? ExitUsage : ExitFailure, options.Json);
            }

            var result = new CliExportResult(true, output, exported.Value.SizeBytes, 0, options.Redact, exported.Value.Sha256);
            WriteExportResult(options, result);
            return ExitOk;
        }

        string? directory = Path.GetDirectoryName(output);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string temp = output + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            CliExportResult exportResult;
            if (options.ExportSource == "history")
            {
                string dbPath = ResolveHistoryDatabasePath(options);
                if (!File.Exists(dbPath))
                {
                    return Fail("export", WinTaskErrorCodes.HistoryUnavailable, "找不到历史数据库", "export", ExitUnavailable, options.Json);
                }

                Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpenReadOnly(dbPath);
                if (!opened.IsSuccess)
                {
                    return Fail("export", opened.Error?.Code ?? WinTaskErrorCodes.HistoryUnavailable, opened.Error?.Message ?? "无法打开历史数据库", "export", ExitUnavailable, options.Json);
                }

                await using SqliteHistoryStore store = opened.Value;
                (long from, long to) = ResolveRange(options);
                CliHistoryResult? data = await QueryHistoryAsync(store, from, to, options.Limit).ConfigureAwait(false);
                if (data is null)
                {
                    return Fail("export", WinTaskErrorCodes.SourceFailed, "历史查询失败", "export", ExitFailure, options.Json);
                }

                int rows;
                if (format == "csv")
                {
                    rows = WriteHistoryCsv(temp, data, options.Redact);
                }
                else
                {
                    rows = WriteHistoryJson(temp, data, options.Redact);
                }

                exportResult = new CliExportResult(true, output, new FileInfo(temp).Length, rows, options.Redact, null);
            }
            else
            {
                CliSample sample = await TakeSampleAsync().ConfigureAwait(false);
                try
                {
                    IHistoryService? history = null;
                    SqliteHistoryStore? store = null;
                    string dbPath = ResolveHistoryDatabasePath(options);
                    if (File.Exists(dbPath))
                    {
                        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpenReadOnly(dbPath);
                        if (opened.IsSuccess)
                        {
                            store = opened.Value;
                            history = new HistoryService(store, null, new HistorySettings(), startMaintenance: false);
                        }
                    }

                    try
                    {
                        var proxyStore = new SnapshotStore();
                        sample.Lease.Snapshot.AddRef();
                        proxyStore.Publish(sample.Lease.Snapshot);
                        int rows;
                        try
                        {
                            using var diagnosis = new DiagnosisService(proxyStore, history, new WindowsWaitChainProbe(), new HistorySettings());
                            DiagnosisReport report = await diagnosis.AnalyzeAsync().ConfigureAwait(false);
                            rows = format == "csv" ? WriteDiagnosisCsv(temp, report) : WriteDiagnosisJson(temp, report);
                        }
                        finally
                        {
                            proxyStore.Clear();
                        }

                        exportResult = new CliExportResult(true, output, new FileInfo(temp).Length, rows, options.Redact, null);
                    }
                    finally
                    {
                        if (history is IAsyncDisposable asyncDisposable)
                        {
                            await asyncDisposable.DisposeAsync().ConfigureAwait(false);
                        }
                        else if (store is not null)
                        {
                            await store.DisposeAsync().ConfigureAwait(false);
                        }
                    }
                }
                finally
                {
                    sample.Dispose();
                }
            }

            File.Move(temp, output, overwrite: true);
            WriteExportResult(options, exportResult);
            return ExitOk;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return Fail("export", ex is UnauthorizedAccessException ? WinTaskErrorCodes.PermissionDenied : WinTaskErrorCodes.SourceFailed, "无法写入导出文件", "export", ExitFailure, options.Json);
        }
        finally
        {
            try
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best-effort temp cleanup.
            }
        }
    }

    private static void WriteExportResult(CliOptions options, CliExportResult result)
    {
        if (options.Json)
        {
            string json = JsonSerializer.Serialize(result, DomainJsonContext.Default.CliExportResult);
            Console.WriteLine(CliEnvelope.Success("export", json, NowMs()));
        }
        else
        {
            Console.WriteLine(T(string.Create(CultureInfo.InvariantCulture, $"已导出 {result.Rows} 行到 {result.OutputPath}（{result.BytesWritten} 字节，脱敏：{(result.Redacted ? "是" : "否")}）")));
        }
    }

    private static async Task<CliHistoryResult?> QueryHistoryAsync(SqliteHistoryStore store, long from, long to, int limit)
    {
        Result<HistoryStatus> statusResult = await store.GetStatusAsync().ConfigureAwait(false);
        Result<IReadOnlyList<HistoryFramePoint>> framesResult = await store.QueryFramesAsync(new HistoryFrameQuery(from, to, 600)).ConfigureAwait(false);
        Result<IReadOnlyList<HistoryProcessAggregate>> processesResult = await store.QueryProcessesAsync(new HistoryProcessQuery(from, to, limit)).ConfigureAwait(false);
        Result<IReadOnlyList<HistoryEvent>> eventsResult = await store.QueryEventsAsync(new HistoryEventQuery(from, to, 500)).ConfigureAwait(false);
        if (!statusResult.IsSuccess || !framesResult.IsSuccess || !processesResult.IsSuccess || !eventsResult.IsSuccess)
        {
            return null;
        }

        HistoryStatus status = statusResult.Value;
        var processes = new List<CliHistoryProcessInfo>(processesResult.Value.Count);
        for (int i = 0; i < processesResult.Value.Count; i++)
        {
            HistoryProcessAggregate p = processesResult.Value[i];
            processes.Add(new CliHistoryProcessInfo(p.Pid, p.Key.CreationTime100ns, p.Name, p.AverageCpuPercent, p.PeakCpuPercent, p.AverageMemoryBytes, p.PeakMemoryBytes, p.NetworkBytes, p.SampleCount));
        }

        return new CliHistoryResult(
            new CliHistoryStatusInfo(status.Enabled, status.SizeBytes, status.EarliestUnixMs, status.LatestUnixMs, status.RetentionDays, status.MaxSizeBytes, status.FrameCount, status.SampleCount, status.EventCount, status.LifecycleCount, status.DroppedWrites, status.LastError),
            from,
            to,
            framesResult.Value,
            processes,
            eventsResult.Value.Select(ev => new HistoryEvent(
                ev.TimestampUnixMs,
                ev.Kind,
                ev.Severity,
                T(ev.Title),
                T(ev.Detail),
                ev.PeakValue,
                ev.TopProcess,
                ev.TopProcessName,
                ev.Id)).ToArray());
    }

    private static int WriteHistoryCsv(string path, CliHistoryResult data, bool redacted)
    {
        using var writer = new StreamWriter(path, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.WriteLine("timestampUnixMs,timeLocal,cpuPercent,memoryUsedPercent,diskActivityPercent,diskLatencyMs,networkTotalBytesPerSecond,gpuPercent,batteryPercent,resolutionMinutes");
        int rows = 0;
        foreach (HistoryFramePoint frame in data.Frames)
        {
            writer.WriteLine(string.Join(',',
                frame.TimestampUnixMs.ToString(CultureInfo.InvariantCulture),
                Csv(AppModel_FormatTime(frame.TimestampUnixMs)),
                CsvNum(frame.CpuPercent),
                CsvNum(frame.MemoryUsedPercent),
                CsvNum(frame.DiskActivityPercent),
                CsvNum(frame.DiskLatencyMs),
                CsvNum(frame.NetworkTotalBytesPerSecond),
                CsvNum(frame.GpuPercent),
                CsvNum(frame.BatteryPercent),
                frame.ResolutionMinutes.ToString(CultureInfo.InvariantCulture)));
            rows++;
        }

        return rows;
    }

    private static int WriteHistoryJson(string path, CliHistoryResult data, bool redacted)
    {
        using FileStream stream = File.Create(path);
        using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false });
        writer.WriteStartObject();
        writer.WriteString("schemaVersion", CliParser.SchemaVersion);
        writer.WriteBoolean("redacted", redacted);
        writer.WriteNumber("fromUnixMs", data.FromUnixMs);
        writer.WriteNumber("toUnixMs", data.ToUnixMs);
        writer.WriteStartArray("frames");
        int rows = 0;
        foreach (HistoryFramePoint frame in data.Frames)
        {
            writer.WriteStartObject();
            writer.WriteNumber("timestampUnixMs", frame.TimestampUnixMs);
            WriteNullable(writer, "cpuPercent", frame.CpuPercent);
            WriteNullable(writer, "memoryUsedPercent", frame.MemoryUsedPercent);
            WriteNullable(writer, "memoryAvailableBytes", frame.MemoryAvailableBytes);
            WriteNullable(writer, "diskActivityPercent", frame.DiskActivityPercent);
            WriteNullable(writer, "diskLatencyMs", frame.DiskLatencyMs);
            WriteNullable(writer, "networkSendBytesPerSecond", frame.NetworkSendBytesPerSecond);
            WriteNullable(writer, "networkReceiveBytesPerSecond", frame.NetworkReceiveBytesPerSecond);
            WriteNullable(writer, "gpuPercent", frame.GpuPercent);
            WriteNullable(writer, "batteryPercent", frame.BatteryPercent);
            writer.WriteNumber("resolutionMinutes", frame.ResolutionMinutes);
            writer.WriteEndObject();
            rows++;
        }

        writer.WriteEndArray();
        writer.WriteStartArray("topProcesses");
        foreach (CliHistoryProcessInfo process in data.TopProcesses)
        {
            writer.WriteStartObject();
            writer.WriteNumber("pid", process.Pid);
            writer.WriteNumber("startTime100ns", process.StartTime100ns);
            writer.WriteString("name", process.Name);
            WriteNullable(writer, "averageCpuPercent", process.AverageCpuPercent);
            WriteNullable(writer, "peakCpuPercent", process.PeakCpuPercent);
            WriteNullable(writer, "averageMemoryBytes", process.AverageMemoryBytes);
            WriteNullable(writer, "peakMemoryBytes", process.PeakMemoryBytes);
            WriteNullable(writer, "networkBytes", process.NetworkBytes);
            writer.WriteNumber("sampleCount", process.SampleCount);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteStartArray("events");
        foreach (HistoryEvent ev in data.Events)
        {
            writer.WriteStartObject();
            writer.WriteNumber("timestampUnixMs", ev.TimestampUnixMs);
            writer.WriteString("kind", ev.Kind.ToString());
            writer.WriteString("severity", ev.Severity.ToString());
            writer.WriteString("title", ev.Title);
            writer.WriteString("detail", ev.Detail);
            WriteNullable(writer, "peakValue", ev.PeakValue);
            writer.WriteEndObject();
            rows++;
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
        return rows;
    }

    private static int WriteDiagnosisCsv(string path, DiagnosisReport report)
    {
        using var writer = new StreamWriter(path, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.WriteLine("ruleId,ruleVersion,severity,confidence,status,title,summary");
        foreach (Diagnosis d in report.Diagnoses)
        {
            writer.WriteLine(string.Join(',', Csv(d.RuleId), Csv(d.RuleVersion), Csv(d.Severity.ToString()), d.Confidence.ToString("0.###", CultureInfo.InvariantCulture), Csv(d.Status.ToString()), Csv(T(d.Title)), Csv(T(d.Summary))));
        }

        return report.Diagnoses.Count;
    }

    private static int WriteDiagnosisJson(string path, DiagnosisReport report)
    {
        using FileStream stream = File.Create(path);
        using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false });
        writer.WriteStartObject();
        writer.WriteString("schemaVersion", CliParser.SchemaVersion);
        writer.WriteBoolean("isPartial", report.IsPartial);
        writer.WriteNumber("elapsedMs", report.ElapsedMs);
        writer.WriteNumber("timestampUnixMs", report.TimestampUnixMs);
        writer.WriteStartArray("diagnoses");
        foreach (Diagnosis d in report.Diagnoses)
        {
            writer.WriteStartObject();
            writer.WriteString("ruleId", d.RuleId);
            writer.WriteString("ruleVersion", d.RuleVersion);
            writer.WriteString("severity", d.Severity.ToString());
            writer.WriteNumber("confidence", d.Confidence);
            writer.WriteString("status", d.Status.ToString());
            writer.WriteString("title", T(d.Title));
            writer.WriteString("summary", T(d.Summary));
            if (d.Explanation is { Length: > 0 } explanation)
            {
                writer.WriteString("explanation", T(explanation));
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
        return report.Diagnoses.Count;
    }

    private static async Task<CliSample> TakeSampleAsync()
    {
        TimeProvider time = TimeProvider.System;
        var store = new SnapshotStore();
        var snapshotSource = new NativeProcessSnapshotSource(time);
        var gpu = new PdhGpuSource(time);
        var disk = new DiskMetricsSource(time);
        var network = new NetworkMetricsSource(time);
        var etwNetwork = new EtwNetworkSource(time);
        var battery = new BatterySource(time);
        var sampler = new SamplingCoordinator(
            new SamplingSources(snapshotSource, gpu, disk, network, etwNetwork, battery),
            store,
            time,
            new SamplingOptions { ForegroundIntervalSeconds = 1, PoolCapacity = 2 });
        try
        {
            await sampler.SampleOnceAsync().ConfigureAwait(false);
            await Task.Delay(250).ConfigureAwait(false);
            await sampler.SampleOnceAsync().ConfigureAwait(false);
            long waitStart = time.GetTimestamp();
            while (!HasPdhSamples(store) && time.GetElapsedTime(waitStart).TotalSeconds < 3.0)
            {
                await Task.Delay(200).ConfigureAwait(false);
                await sampler.SampleOnceAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            sampler.Dispose();
            gpu.Dispose();
            disk.Dispose();
            etwNetwork.Dispose();
            snapshotSource.Dispose();
            throw;
        }

        SnapshotLease? lease = store.AcquireLatest();
        if (lease is null)
        {
            sampler.Dispose();
            gpu.Dispose();
            disk.Dispose();
            etwNetwork.Dispose();
            snapshotSource.Dispose();
            throw new InvalidOperationException("No snapshot available");
        }

        return new CliSample(store, sampler, snapshotSource, gpu, disk, etwNetwork, lease);
    }

    private static bool HasPdhSamples(SnapshotStore store)
    {
        using SnapshotLease? lease = store.AcquireLatest();
        if (lease is null)
        {
            return false;
        }

        SystemMetrics system = lease.Snapshot.System;
        bool disksReady = system.Disks.Count == 0;
        for (int i = 0; i < system.Disks.Count; i++)
        {
            if (system.Disks[i].ActivityPercent.HasValue)
            {
                disksReady = true;
                break;
            }
        }

        bool gpusReady = system.Gpus.Count == 0;
        for (int i = 0; i < system.Gpus.Count; i++)
        {
            if (system.Gpus[i].UtilizationPercent.HasValue)
            {
                gpusReady = true;
                break;
            }
        }

        return disksReady && gpusReady;
    }

    private static List<CliProcessInfo> MapProcesses(ProcessSnapshot snapshot)
    {
        var result = new List<CliProcessInfo>(snapshot.Count);
        ProcessColumns columns = snapshot.Columns;
        for (int i = 0; i < snapshot.Count; i++)
        {
            ProcessRowView row = columns.Row(i);
            if (row.Key.Pid == 0)
            {
                continue;
            }

            result.Add(new CliProcessInfo(
                row.Pid,
                row.Key.CreationTime100ns,
                row.Name,
                T(row.Status),
                row.CpuPercent,
                row.MemoryBytes.HasValue ? (long)row.MemoryBytes.Value : null,
                row.DiskBytesPerSecond,
                row.NetworkMbps,
                row.GpuPercent,
                row.Power?.ToString()));
        }

        result.Sort(static (a, b) => (b.CpuPercent ?? -1).CompareTo(a.CpuPercent ?? -1));
        return result;
    }

    private static CliPerformanceInfo MapPerformance(SystemMetrics system)
    {
        var disks = new List<CliDiskInfo>(system.Disks.Count);
        for (int i = 0; i < system.Disks.Count; i++)
        {
            DiskDeviceMetrics d = system.Disks[i];
            disks.Add(new CliDiskInfo(
                d.Name,
                d.ActivityPercent.HasValue ? d.ActivityPercent.Value : null,
                d.AverageResponseMs.HasValue ? d.AverageResponseMs.Value : null,
                d.QueueLength.HasValue ? d.QueueLength.Value : null,
                d.ReadBytesPerSecond.HasValue ? d.ReadBytesPerSecond.Value : null,
                d.WriteBytesPerSecond.HasValue ? d.WriteBytesPerSecond.Value : null));
        }

        var networks = new List<CliNetworkInfo>(system.NetworkAdapters.Count);
        for (int i = 0; i < system.NetworkAdapters.Count; i++)
        {
            NetworkAdapterMetrics n = system.NetworkAdapters[i];
            networks.Add(new CliNetworkInfo(n.Name, n.IsUp, n.SendBytesPerSecond, n.ReceiveBytesPerSecond, n.LinkSpeedBitsPerSecond));
        }

        var gpus = new List<CliGpuInfo>(system.Gpus.Count);
        for (int i = 0; i < system.Gpus.Count; i++)
        {
            GpuAdapterMetrics g = system.Gpus[i];
            gpus.Add(new CliGpuInfo(g.Name, g.UtilizationPercent.HasValue ? g.UtilizationPercent.Value : null, g.BusiestEngine, g.DedicatedMemoryBytes, g.DedicatedMemoryUsedBytes.HasValue ? g.DedicatedMemoryUsedBytes.Value : null));
        }

        return new CliPerformanceInfo(
            system.Cpu.TotalPercent.HasValue ? system.Cpu.TotalPercent.Value : null,
            system.Cpu.KernelPercent.HasValue ? system.Cpu.KernelPercent.Value : null,
            system.Cpu.UserPercent.HasValue ? system.Cpu.UserPercent.Value : null,
            system.Cpu.LogicalProcessorCount,
            system.Memory.UsedPercent,
            system.Memory.TotalBytes.HasValue ? system.Memory.TotalBytes.Value : null,
            system.Memory.AvailableBytes.HasValue ? system.Memory.AvailableBytes.Value : null,
            disks,
            networks,
            gpus,
            system.Battery.ChargePercent.HasValue ? system.Battery.ChargePercent.Value : null,
            system.Npu.UtilizationPercent.HasValue ? system.Npu.UtilizationPercent.Value : null);
    }

    private static (long From, long To) ResolveRange(CliOptions options)
    {
        long now = NowMs();
        long to = options.ToUnixMs ?? now + 1000;
        long from = options.FromUnixMs ?? options.Range switch
        {
            "1h" => now - 3_600_000L,
            "7d" => now - (7 * 86_400_000L),
            _ => now - 86_400_000L,
        };
        return (from, to);
    }

    private static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private static string AppModel_FormatTime(long unixMs) =>
        DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static string Fmt(double? value, string format) => value.HasValue ? value.Value.ToString(format, CultureInfo.InvariantCulture) : "—";

    private static string Csv(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value.IndexOfAny([',', '"', '\n', '\r']) >= 0
            ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : value;
    }

    private static string CsvNum(double? value) => value.HasValue ? value.Value.ToString("0.###", CultureInfo.InvariantCulture) : string.Empty;

    private static void WriteNullable(Utf8JsonWriter writer, string name, double? value)
    {
        if (value.HasValue)
        {
            writer.WriteNumber(name, value.Value);
        }
        else
        {
            writer.WriteNull(name);
        }
    }

    private static void WriteNullable(Utf8JsonWriter writer, string name, long? value)
    {
        if (value.HasValue)
        {
            writer.WriteNumber(name, value.Value);
        }
        else
        {
            writer.WriteNull(name);
        }
    }

    private static string CommandName(CliCommand command) => command switch
    {
        CliCommand.Processes => "processes",
        CliCommand.Performance => "performance",
        CliCommand.Services => "services",
        CliCommand.Startup => "startup",
        CliCommand.History => "history",
        CliCommand.Diagnosis => "diagnosis",
        CliCommand.Export => "export",
        _ => "cli",
    };

    private static int Fail(string command, string code, string message, string? stage, int exitCode, bool json)
    {
        string localized = T(message);
        if (json)
        {
            Console.WriteLine(CliEnvelope.Failure(command, code, localized, stage));
        }
        else
        {
            Console.WriteLine(T(string.Create(CultureInfo.InvariantCulture, $"错误 [{code}]：{localized}")));
        }

        return exitCode;
    }

    private sealed class CliSample : IDisposable
    {
        private readonly SnapshotStore _store;
        private readonly SamplingCoordinator _sampler;
        private readonly NativeProcessSnapshotSource _snapshotSource;
        private readonly PdhGpuSource _gpu;
        private readonly DiskMetricsSource _disk;
        private readonly EtwNetworkSource _etwNetwork;

        public CliSample(
            SnapshotStore store,
            SamplingCoordinator sampler,
            NativeProcessSnapshotSource snapshotSource,
            PdhGpuSource gpu,
            DiskMetricsSource disk,
            EtwNetworkSource etwNetwork,
            SnapshotLease lease)
        {
            _store = store;
            _sampler = sampler;
            _snapshotSource = snapshotSource;
            _gpu = gpu;
            _disk = disk;
            _etwNetwork = etwNetwork;
            Lease = lease;
        }

        public SnapshotLease Lease { get; }

        public void Dispose()
        {
            Lease.Dispose();
            _store.Clear();
            _sampler.Dispose();
            _snapshotSource.Dispose();
            _gpu.Dispose();
            _disk.Dispose();
            _etwNetwork.Dispose();
        }
    }
}
