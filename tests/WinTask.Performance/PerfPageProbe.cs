using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using AwAUI;
using AwAUI.Text.Testing;
using AwAUI.UI;
using WinTask.Domain;
using WinTask.Engine;
using WinTask.UI;
using AppTheme = WinTask.Domain.AppTheme;

namespace WinTask.Performance;

/// <summary>
/// UI-06 reproducible performance-page benchmark: 600 processes, 300-point history window,
/// 2 disks, 2 network adapters, 2 GPUs with 6 engines total, battery, 32 logical cores,
/// 2 NUMA nodes and Bluetooth. Outputs frame avg/P95, FrameAllocated, structure/resource build
/// counts and resource build time/allocation as JSON for CI smoke and physical-machine gates.
/// </summary>
internal static class PerfPageProbe
{
    public static async Task<string> RunAsync(string[] args)
    {
        PerfPageOptions options = PerfPageOptions.Parse(args);
        int procs = options.Procs;
        int windowSeconds = options.WindowSeconds;
        int iterations = options.Iterations;
        int warmup = options.Warmup;
        int cores = options.Cores;

        var source = new PerfPageProcessSource(procs, full: true, cores);
        var store = new SnapshotStore();
        TimeProvider time = TimeProvider.System;
        var metadata = new ProcessMetadataService(new PerfPageFailingMetadataResolver(), timeProvider: time);
        var actions = new PerfPageActionService();
        var meters = new PerformanceMeters();
        var sources = new SamplingSources(
            source,
            Gpu: new PerfPageGpuSource(),
            Disk: new PerfPageDiskSource(),
            Network: new PerfPageNetworkSource(),
            Battery: new PerfPageBatterySource(),
            Bluetooth: new PerfPageBluetoothSource());
        var sampler = new SamplingCoordinator(
            sources,
            store,
            time,
            new SamplingOptions { SourceBudgetMs = 500, SupplementaryPublishDelayMs = 0 },
            meters: meters);
        var runtime = new AppRuntime
        {
            TimeProvider = time,
            Snapshots = store,
            Sampler = sampler,
            Commands = new CommandDispatcher(actions),
            Icons = null,
            Hardware = new HardwareService(new PerfPageHardwareSource()),
            SettingsStore = new PerfPageSettingsStore(),
            Metadata = metadata,
            Actions = actions,
            Privilege = new PerfPagePrivilegeBroker(),
            Meters = meters,
            SelfPid = 999_999,
            IsElevated = false,
        };

        var settings = new AppSettings();
        settings.Language.Preference = options.Language == "en" ? LanguagePreference.English : LanguagePreference.SimplifiedChinese;
        settings.Startup.DefaultPage = AppPage.Performance;
        settings.Refresh.ChartWindowSeconds = windowSeconds;
        settings.Appearance.Theme = options.Theme switch
        {
            "dark" => AppTheme.Dark,
            _ => AppTheme.Light,
        };
        settings.Appearance.HighContrast = options.Theme == "highcontrast";
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var pipeline = new RenderPipeline(new TestTextEngine());
        pipeline.SetViewport(new Size(options.Width, options.Height), options.Dpi);
        var root = new UIRoot { Pipeline = pipeline };
        root.Mount(page);
        RunFrames(root, 20);

        await sampler.SampleOnceAsync().ConfigureAwait(false);
        await sampler.SampleOnceAsync().ConfigureAwait(false);
        page.RefreshNow();
        AppModel model = page.Model!;
        model.AutoSave = false;
        RunFrames(root, 20);

        // Fill the 300-point chart window once; all scenarios share this history and only vary page/mode.
        for (int i = 0; i < windowSeconds; i++)
        {
            await sampler.SampleOnceAsync().ConfigureAwait(false);
            model.RefreshFromSnapshot();
        }

        RunFrames(root, 20);
        var scenarios = new List<PerfPageScenarioResult>();
        string[] scenarioNames = options.Scenarios.Length > 0
            ? options.Scenarios
            : ["cpu", "memory", "disk", "network", "gpu", "battery", "bluetooth", "cores", "numa", "detail"];
        foreach (string scenario in scenarioNames)
        {
            scenarios.Add(await MeasureScenarioAsync(
                scenario,
                model,
                page,
                root,
                pipeline,
                runtime,
                sampler,
                warmup,
                iterations).ConfigureAwait(false));
        }

        var report = new PerfPageReport(
            DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            Environment.OSVersion.VersionString,
            Environment.Version.ToString(),
            Environment.ProcessorCount,
            GC.GetGCMemoryInfo().TotalAvailableMemoryBytes,
            new PerfPageOptionsReport(
                procs,
                windowSeconds,
                iterations,
                warmup,
                cores,
                options.Theme,
                options.Language,
                options.Width,
                options.Height,
                options.Dpi),
            scenarios.Count,
            scenarios);
        string json = JsonSerializer.Serialize(report, PerfPageJsonContext.Default.PerfPageReport);
        if (!string.IsNullOrWhiteSpace(options.Out))
        {
            string fullPath = Path.GetFullPath(options.Out);
            string? directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(fullPath, json);
        }

        return json;
    }

    private static async Task<PerfPageScenarioResult> MeasureScenarioAsync(
        string scenario,
        AppModel model,
        ShellPage page,
        UIRoot root,
        RenderPipeline pipeline,
        AppRuntime runtime,
        SamplingCoordinator sampler,
        int warmup,
        int iterations)
    {
        SelectPage(model, scenario);
        RunFrames(root, 20);
        var refreshMs = new List<double>(iterations);
        var refreshAlloc = new List<long>(iterations);
        var buildResourcesMs = new List<double>(iterations);
        var buildResourcesAlloc = new List<long>(iterations);
        var frameMs = new List<double>(iterations);
        var frameAlloc = new List<long>(iterations);
        var styleMs = new List<double>(iterations);
        var layoutMs = new List<double>(iterations);
        var paintMs = new List<double>(iterations);
        var commandCounts = new List<int>(iterations);
        var styledCounts = new List<int>(iterations);
        var paragraphCounts = new List<int>(iterations);
        int structureBefore = page.PerformanceStructureBuildCount;
        int resourceBefore = page.PerformanceResourceBuildCount;
        int structureDelta = 0;
        int resourceDelta = 0;
        int frameCountTotal = 0;
        int resourcesCount = 0;
        int chartSvg = 0;
        int miniSvg = 0;
        int coreSvg = 0;
        int coreIndexSvg = 0;
        int overlays = 0;

        for (int i = 0; i < warmup + iterations; i++)
        {
            await sampler.SampleOnceAsync().ConfigureAwait(false);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            long refreshAllocBefore = GC.GetAllocatedBytesForCurrentThread();
            long refreshStart = Stopwatch.GetTimestamp();
            model.RefreshFromSnapshot();
            double refreshElapsed = Stopwatch.GetElapsedTime(refreshStart).TotalMilliseconds;
            long refreshAllocated = GC.GetAllocatedBytesForCurrentThread() - refreshAllocBefore;
            SnapshotView snapshotView = model.Snapshot.Peek();

            long buildAllocBefore = GC.GetAllocatedBytesForCurrentThread();
            long buildStart = Stopwatch.GetTimestamp();
            List<PerformanceResource> built = PerformancePage.BuildResources(model, snapshotView);
            double buildElapsed = Stopwatch.GetElapsedTime(buildStart).TotalMilliseconds;
            long buildAllocated = GC.GetAllocatedBytesForCurrentThread() - buildAllocBefore;

            if (i == warmup)
            {
                resourcesCount = built.Count;
                CountElements(root.RootElement, ref chartSvg, ref miniSvg, ref coreSvg, ref coreIndexSvg, ref overlays);
                structureBefore = page.PerformanceStructureBuildCount;
                resourceBefore = page.PerformanceResourceBuildCount;
            }

            long frameAllocBefore = GC.GetAllocatedBytesForCurrentThread();
            long frameStart = Stopwatch.GetTimestamp();
            int frames = 0;
            int commands = 0;
            int styled = 0;
            int paragraphs = 0;
            double style = 0;
            double layout = 0;
            double paint = 0;
            while (root.NeedsFrame && frames < 20)
            {
                root.RunFrame();
                frames++;
                FrameTimings timings = pipeline.LastTimings;
                commands += timings.CommandCount;
                styled += timings.StyledElements;
                paragraphs += timings.ParagraphsBuilt;
                style += timings.StyleMs;
                layout += timings.LayoutMs;
                paint += timings.PaintMs;
            }

            double frameElapsed = Stopwatch.GetElapsedTime(frameStart).TotalMilliseconds;
            long frameAllocated = GC.GetAllocatedBytesForCurrentThread() - frameAllocBefore;
            if (i >= warmup)
            {
                refreshMs.Add(refreshElapsed);
                refreshAlloc.Add(refreshAllocated);
                buildResourcesMs.Add(buildElapsed);
                buildResourcesAlloc.Add(buildAllocated);
                frameMs.Add(frameElapsed);
                frameAlloc.Add(frameAllocated);
                styleMs.Add(style);
                layoutMs.Add(layout);
                paintMs.Add(paint);
                commandCounts.Add(commands);
                styledCounts.Add(styled);
                paragraphCounts.Add(paragraphs);
                frameCountTotal += frames;
            }
        }

        structureDelta = page.PerformanceStructureBuildCount - structureBefore;
        resourceDelta = page.PerformanceResourceBuildCount - resourceBefore;
        long uiBuildAllocated = runtime.Meters.UiBuildAllocatedBytes;
        return new PerfPageScenarioResult(
            scenario,
            ScenarioPageMode(scenario),
            resourcesCount,
            frameCountTotal,
            Stat(frameMs, frameAlloc),
            Stat(buildResourcesMs, buildResourcesAlloc),
            Stat(refreshMs, refreshAlloc),
            AvgOnly(styleMs),
            AvgOnly(layoutMs),
            AvgOnly(paintMs),
            page.PerformanceStructureBuildCount,
            structureDelta,
            resourceDelta,
            Math.Round((double)uiBuildAllocated, 1),
            AvgInt(commandCounts),
            AvgInt(styledCounts),
            AvgInt(paragraphCounts),
            chartSvg,
            miniSvg,
            coreSvg,
            coreIndexSvg,
            overlays);
    }

    private static void RunFrames(UIRoot root, int max)
    {
        for (int i = 0; i < max && root.NeedsFrame; i++)
        {
            root.RunFrame();
        }
    }

    private static void SelectPage(AppModel model, string pageMode)
    {
        List<PerformanceResource> resources = PerformancePage.BuildResources(model, model.Snapshot.Peek());
        int IndexOf(string id)
        {
            for (int i = 0; i < resources.Count; i++)
            {
                if (string.Equals(resources[i].Id, id, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            return 0;
        }

        model.SetPerformanceDetail(pageMode == "detail");
        switch (pageMode)
        {
            case "memory":
                model.SelectResource(IndexOf("memory"));
                model.SetCpuChartMode(CpuChartMode.Overall);
                break;
            case "disk":
                model.SelectResource(IndexOf("disk-0"));
                model.SetCpuChartMode(CpuChartMode.Overall);
                break;
            case "network":
                model.SelectResource(IndexOf("net-0"));
                model.SetCpuChartMode(CpuChartMode.Overall);
                break;
            case "gpu":
                model.SelectResource(IndexOf("gpu-0"));
                model.SetCpuChartMode(CpuChartMode.Overall);
                break;
            case "battery":
                model.SelectResource(IndexOf("battery"));
                model.SetCpuChartMode(CpuChartMode.Overall);
                break;
            case "bluetooth":
                model.SelectResource(IndexOf("bluetooth"));
                model.SetCpuChartMode(CpuChartMode.Overall);
                break;
            case "cores":
                model.SelectResource(IndexOf("cpu"));
                model.SetCpuChartMode(CpuChartMode.Logical);
                break;
            case "numa":
                model.SelectResource(IndexOf("cpu"));
                model.SetCpuChartMode(CpuChartMode.Numa);
                break;
            default:
                model.SelectResource(IndexOf("cpu"));
                model.SetCpuChartMode(CpuChartMode.Overall);
                break;
        }
    }

    private static string ScenarioPageMode(string scenario) => scenario switch
    {
        "cores" => "cpu-logical",
        "numa" => "cpu-numa",
        "detail" => "cpu-detail",
        _ => scenario,
    };

    private static PerfStat Stat(List<double> ms, List<long> alloc)
    {
        var sortedMs = new double[ms.Count];
        ms.CopyTo(sortedMs);
        Array.Sort(sortedMs);
        var sortedAlloc = new long[alloc.Count];
        alloc.CopyTo(sortedAlloc);
        Array.Sort(sortedAlloc);
        double averageMs = 0;
        double averageAlloc = 0;
        for (int i = 0; i < ms.Count; i++)
        {
            averageMs += ms[i];
            averageAlloc += alloc[i];
        }

        averageMs /= Math.Max(1, ms.Count);
        averageAlloc /= Math.Max(1, alloc.Count);
        int p95Index = Math.Clamp((int)Math.Ceiling(ms.Count * 0.95) - 1, 0, ms.Count - 1);
        return new PerfStat(
            Math.Round(averageMs, 4),
            Math.Round(Percentile(sortedMs, 0.5), 4),
            Math.Round(Percentile(sortedMs, 0.95), 4),
            Math.Round(sortedMs.Length > 0 ? sortedMs[^1] : 0, 4),
            Math.Round(averageAlloc, 1),
            sortedAlloc.Length > 0 ? sortedAlloc[p95Index] : 0,
            ms.Count);
    }

    private static double Percentile(double[] sorted, double percentile)
    {
        if (sorted.Length == 0)
        {
            return 0;
        }

        int index = Math.Clamp((int)Math.Ceiling(sorted.Length * percentile) - 1, 0, sorted.Length - 1);
        return sorted[index];
    }

    private static double AvgOnly(List<double> values)
    {
        double sum = 0;
        for (int i = 0; i < values.Count; i++)
        {
            sum += values[i];
        }

        return Math.Round(sum / Math.Max(1, values.Count), 4);
    }

    private static int AvgInt(List<int> values)
    {
        long sum = 0;
        for (int i = 0; i < values.Count; i++)
        {
            sum += values[i];
        }

        return (int)Math.Round((double)sum / Math.Max(1, values.Count));
    }

    private static void CountElements(Element element, ref int chartSvg, ref int miniSvg, ref int coreSvg, ref int coreIndexSvg, ref int overlays)
    {
        if (element.HasClass("wt-chart-svg"))
        {
            chartSvg++;
        }

        if (element.HasClass("wt-mini-chart-svg"))
        {
            miniSvg++;
        }

        if (element.HasClass("wt-core-chart-svg"))
        {
            coreSvg++;
        }

        if (element.HasClass("wt-core-index-svg"))
        {
            coreIndexSvg++;
        }

        if (element.HasClass("wt-chart-overlay"))
        {
            overlays++;
        }

        for (int i = 0; i < element.Children.Count; i++)
        {
            CountElements(element.Children[i], ref chartSvg, ref miniSvg, ref coreSvg, ref coreIndexSvg, ref overlays);
        }
    }
}

internal sealed class PerfPageOptions
{
    public int Procs { get; private set; } = 600;

    public int WindowSeconds { get; private set; } = 300;

    public int Iterations { get; private set; } = 5;

    public int Warmup { get; private set; } = 1;

    public int Cores { get; private set; } = 32;

    public string Theme { get; private set; } = "light";

    public string Language { get; private set; } = "zh";

    public int Width { get; private set; } = 1240;

    public int Height { get; private set; } = 800;

    public float Dpi { get; private set; } = 1f;

    public string[] Scenarios { get; private set; } = [];

    public string? Out { get; private set; }

    public static PerfPageOptions Parse(string[] args)
    {
        var options = new PerfPageOptions();
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            string Next() => i + 1 < args.Length ? args[++i] : string.Empty;
            switch (arg)
            {
                case "--procs":
                    options.Procs = ParsePositiveInt(Next(), options.Procs);
                    break;
                case "--window":
                    options.WindowSeconds = ParsePositiveInt(Next(), options.WindowSeconds);
                    break;
                case "--iterations":
                    options.Iterations = ParsePositiveInt(Next(), options.Iterations);
                    break;
                case "--warmup":
                    options.Warmup = ParsePositiveInt(Next(), options.Warmup);
                    break;
                case "--cores":
                    options.Cores = ParsePositiveInt(Next(), options.Cores);
                    break;
                case "--theme":
                    options.Theme = Next();
                    break;
                case "--lang":
                    options.Language = Next();
                    break;
                case "--size":
                    string[] parts = Next().Split('x');
                    if (parts.Length == 2
                        && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int width)
                        && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int height))
                    {
                        options.Width = Math.Max(640, width);
                        options.Height = Math.Max(480, height);
                    }

                    break;
                case "--dpi":
                    if (float.TryParse(Next(), NumberStyles.Float, CultureInfo.InvariantCulture, out float dpi) && dpi is > 0f and <= 8f)
                    {
                        options.Dpi = dpi;
                    }

                    break;
                case "--scenarios":
                    options.Scenarios = Next().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    break;
                case "--out":
                    options.Out = Next();
                    break;
            }
        }

        return options;
    }

    private static int ParsePositiveInt(string text, int fallback) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value > 0
            ? value
            : fallback;
}

internal sealed record PerfPageOptionsReport(
    int Procs,
    int WindowSeconds,
    int Iterations,
    int Warmup,
    int Cores,
    string Theme,
    string Language,
    int Width,
    int Height,
    float Dpi);

internal sealed record PerfStat(
    double AvgMs,
    double P50Ms,
    double P95Ms,
    double MaxMs,
    double AvgAllocBytes,
    long P95AllocBytes,
    int Iterations);

internal sealed record PerfPageScenarioResult(
    string Name,
    string Page,
    int Resources,
    int FrameCountTotal,
    PerfStat UiFrame,
    PerfStat BuildResources,
    PerfStat Refresh,
    double StyleMs,
    double LayoutMs,
    double PaintMs,
    int StructureBuildCount,
    int StructureBuildDelta,
    int ResourceBuildDelta,
    double UiBuildAllocatedBytes,
    int Commands,
    int StyledElements,
    int Paragraphs,
    int ChartSvgElements,
    int MiniSvgElements,
    int CoreSvgElements,
    int CoreIndexSvgElements,
    int OverlayElements);

internal sealed record PerfPageReport(
    string Timestamp,
    string Os,
    string Runtime,
    int LogicalProcessors,
    long MemoryBytes,
    PerfPageOptionsReport Options,
    int ScenarioCount,
    IReadOnlyList<PerfPageScenarioResult> Scenarios);

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(PerfPageReport))]
internal sealed partial class PerfPageJsonContext : JsonSerializerContext;

internal sealed class PerfPageFailingMetadataResolver : IProcessMetadataResolver
{
    public ValueTask<Result<ProcessMetadata>> ResolveAsync(ProcessKey key, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(Result<ProcessMetadata>.Failure(WinTaskErrorCodes.ProcessGone, "gone", "metadata"));
}

internal sealed class PerfPageSettingsStore : ISettingsStore
{
    private AppSettings _settings = new();

    public AppSettings Load() => _settings;

    public ValueTask<Result<AppSettings>> SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        _settings = settings;
        return ValueTask.FromResult(Result<AppSettings>.Success(settings));
    }
}

internal sealed class PerfPageActionService : IProcessActionService
{
    public ValueTask<CommandOutcome> ExecuteAsync(ProcessCommand command, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(CommandOutcome.Ok("done"));
}

internal sealed class PerfPagePrivilegeBroker : IPrivilegeBroker
{
    public ValueTask<Result<bool>> IsElevatedAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(Result<bool>.Success(false));

    public ValueTask<CommandOutcome> RunElevatedAsync(ElevatedCommandRequest request, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(CommandOutcome.Ok("elevated"));
}

internal sealed class PerfPageHardwareSource : IHardwareInfoSource
{
    public ValueTask<Result<HardwareOverview>> ReadAsync(bool refresh, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(Result<HardwareOverview>.Success(HardwareOverview.Empty));
}

internal sealed class PerfPageProcessSource : IProcessSnapshotSource
{
    private readonly int _count;
    private readonly bool _full;
    private readonly int _cores;
    private int _calls;

    public PerfPageProcessSource(int count, bool full, int cores)
    {
        _count = count;
        _full = full;
        _cores = cores;
    }

    public ValueTask<Result<RawProcessBatch>> ReadAsync(CancellationToken cancellationToken = default)
    {
        _calls++;
        int call = _calls;
        long tick = call * 1_000_000L;
        var processes = new RawProcessSample[_count];
        for (int i = 0; i < _count; i++)
        {
            uint pid = (uint)(1000 + i);
            uint parent = i < 20 ? 4u : (uint)(1000 + (i < 5 ? 0 : (i / 5) * 5));
            if (parent == pid)
            {
                parent = 4;
            }

            string app = string.Create(CultureInfo.InvariantCulture, $"App{i / 5}");
            bool root = i % 5 == 0;
            string name = root ? app + ".exe" : app + "-helper" + (i % 5).ToString(CultureInfo.InvariantCulture) + ".exe";
            string path = root ? $@"C:\Program Files\Vendor{i / 5}\{app}.exe" : $@"C:\Program Files\Vendor{i / 5}\{name}";
            long cpu = tick * (i % 7 + 1) / 10 + i * 100L + call * (i % 13 + 1) * 10_000L;
            processes[i] = new RawProcessSample(
                new ProcessKey(pid, 80_000_000_000_000_000L + i * 1000L),
                parent,
                name,
                path,
                cpu,
                (i % 8) + 1,
                100 + i,
                8,
                1,
                (i % 17 + 1) * 1024L * 1024,
                (i % 17 + 2) * 1024L * 1024,
                (i % 17 + 3) * 1024L * 1024,
                tick * (i % 5) / 10 + i * 4096L,
                tick * (i % 3) / 10 + i * 2048L,
                tick / 20 + i * 1024L,
                0,
                0,
                0,
                false,
                i % 19 == 0,
                i % 23 == 0,
                root,
                false,
                "User",
                "S-1-5-21-1",
                tick + i * 100L,
                i % 29 == 0,
                i % 17 == 0);
        }

        double cpuTotal = call % 23 == 0 ? 0 : 17.5 + (Math.Sin(call / 7d) * 8d);
        var coreSamples = new CpuCoreSample[_full ? _cores : 0];
        for (int i = 0; i < coreSamples.Length; i++)
        {
            double util = (call + i) % 11 == 0 ? 0 : Math.Clamp(20 + (Math.Sin((call + i) / 5d) * 30d) + i, 0, 100);
            coreSamples[i] = new CpuCoreSample(i, util, call % 17 == 0 ? null : 3200 + (i % 8) * 100);
        }

        CpuNumaNodeSample[] numa = _full
            ?
            [
                new CpuNumaNodeSample(0, call % 19 == 0 ? 0 : 30 + (Math.Sin(call / 9d) * 15d)),
                new CpuNumaNodeSample(1, 25 + (Math.Cos(call / 8d) * 12d)),
            ]
            : [];
        var cpuMetrics = new CpuSystemMetrics
        {
            LogicalProcessorCount = _full ? _cores : 32,
            PhysicalCoreCount = _full ? _cores / 2 : 16,
            TotalPercent = MetricValue<double>.Valid(cpuTotal, MetricSource.NtSnapshot, tick),
            KernelPercent = MetricValue<double>.Valid(4.0 + (Math.Sin(call / 5d) * 2d), MetricSource.NtSnapshot, tick),
            UserPercent = MetricValue<double>.Valid(13.5, MetricSource.NtSnapshot, tick),
            Cores = coreSamples,
            NumaNodes = numa,
            CurrentFrequencyMhz = call % 13 == 0 ? MetricValue<double>.Unavailable(MetricSource.Pdh) : MetricValue<double>.Valid(3800 + (call % 5) * 40, MetricSource.Pdh, tick),
            BaseFrequencyMhz = MetricValue<double>.Valid(3600, MetricSource.Registry, tick),
            ProcessCount = _count,
            ThreadCount = _count * 8,
            HandleCount = _count * 20,
            UptimeSeconds = tick / 1000 + 3600,
        };
        var memory = new MemorySystemMetrics
        {
            TotalBytes = MetricValue<long>.Valid(32L * 1024 * 1024 * 1024, MetricSource.Win32, tick),
            AvailableBytes = MetricValue<long>.Valid(12L * 1024 * 1024 * 1024 + (call % 7) * 1024L * 1024, MetricSource.Win32, tick),
            UsedBytes = MetricValue<long>.Valid(20L * 1024 * 1024 * 1024, MetricSource.Win32, tick),
            CompressedBytes = MetricValue<long>.Valid(256L * 1024 * 1024, MetricSource.Win32, tick),
            ModifiedBytes = MetricValue<long>.Valid(512L * 1024 * 1024, MetricSource.Win32, tick),
            StandbyBytes = MetricValue<long>.Valid(4L * 1024 * 1024 * 1024, MetricSource.Win32, tick),
            FreeBytes = MetricValue<long>.Valid(8L * 1024 * 1024 * 1024, MetricSource.Win32, tick),
            CommitTotalBytes = MetricValue<long>.Valid(24L * 1024 * 1024 * 1024, MetricSource.Win32, tick),
            CommitLimitBytes = MetricValue<long>.Valid(48L * 1024 * 1024 * 1024, MetricSource.Win32, tick),
            CachedBytes = MetricValue<long>.Valid(6L * 1024 * 1024 * 1024, MetricSource.Win32, tick),
            PagedPoolBytes = MetricValue<long>.Valid(900L * 1024 * 1024, MetricSource.Win32, tick),
            NonPagedPoolBytes = MetricValue<long>.Valid(400L * 1024 * 1024, MetricSource.Win32, tick),
            HardwareReservedBytes = MetricValue<long>.Valid(293L * 1024 * 1024, MetricSource.Win32, tick),
        };
        return ValueTask.FromResult(Result<RawProcessBatch>.Success(new RawProcessBatch(processes, cpuMetrics, memory, tick, call * 1000)));
    }
}

internal sealed class PerfPageGpuSource : IGpuSource
{
    private int _calls;

    public ValueTask<Result<GpuBatch>> ReadAsync(CancellationToken cancellationToken = default)
    {
        int call = ++_calls;
        long tick = call * 1_000_000L;
        GpuAdapterMetrics[] adapters =
        [
            new GpuAdapterMetrics
            {
                Index = 0,
                Name = "Contoso RTX 5080",
                DriverVersion = "32.0.15.9999",
                DedicatedMemoryBytes = 16L * 1024 * 1024 * 1024,
                SharedMemoryBytes = 16L * 1024 * 1024 * 1024,
                UtilizationPercent = call % 19 == 0 ? MetricValue<double>.Unavailable(MetricSource.Pdh) : MetricValue<double>.Valid(Math.Clamp(30 + (Math.Sin(call / 6d) * 25d), 0, 100), MetricSource.Pdh, tick),
                DedicatedMemoryUsedBytes = MetricValue<double>.Valid(4L * 1024 * 1024 * 1024 + (call % 11) * 1024L * 1024, MetricSource.Pdh, tick),
                SharedMemoryUsedBytes = MetricValue<double>.Valid(256L * 1024 * 1024 + (call % 5) * 1024L * 1024, MetricSource.Pdh, tick),
                TemperatureCelsius = MetricValue<double>.Valid(58 + (call % 7), MetricSource.D3dkmt, tick),
                Engines =
                [
                    new GpuEngineSample("3D", call % 17 == 0 ? 0 : Math.Clamp(45 + (Math.Sin(call / 5d) * 30d), 0, 100)),
                    new GpuEngineSample("Copy", Math.Clamp(10 + (Math.Cos(call / 4d) * 8d), 0, 100)),
                    new GpuEngineSample("Video Encode", Math.Clamp(5 + (Math.Sin(call / 7d) * 5d), 0, 100)),
                    new GpuEngineSample("Video Decode", call % 13 == 0 ? 0 : Math.Clamp(12 + (Math.Cos(call / 9d) * 10d), 0, 100)),
                ],
            },
            new GpuAdapterMetrics
            {
                Index = 1,
                Name = "Contoso iGPU",
                DriverVersion = "31.0.101.1234",
                DedicatedMemoryBytes = 512L * 1024 * 1024,
                SharedMemoryBytes = 16L * 1024 * 1024 * 1024,
                UtilizationPercent = MetricValue<double>.Valid(Math.Clamp(12 + (Math.Cos(call / 8d) * 10d), 0, 100), MetricSource.Pdh, tick),
                DedicatedMemoryUsedBytes = MetricValue<double>.Valid(128L * 1024 * 1024, MetricSource.Pdh, tick),
                SharedMemoryUsedBytes = MetricValue<double>.Valid(64L * 1024 * 1024, MetricSource.Pdh, tick),
                TemperatureCelsius = MetricValue<double>.Unavailable(MetricSource.D3dkmt),
                Engines =
                [
                    new GpuEngineSample("3D", Math.Clamp(12 + (Math.Sin(call / 6d) * 8d), 0, 100)),
                    new GpuEngineSample("Video Decode", Math.Clamp(6 + (Math.Cos(call / 5d) * 4d), 0, 100)),
                ],
            },
        ];
        return ValueTask.FromResult(Result<GpuBatch>.Success(new GpuBatch(adapters, new Dictionary<uint, ProcessGpuSample>(), NpuMetrics.Unavailable, IsReady: call > 1)));
    }
}

internal sealed class PerfPageDiskSource : IDiskSource
{
    private int _calls;

    public ValueTask<Result<IReadOnlyList<DiskDeviceMetrics>>> ReadAsync(CancellationToken cancellationToken = default)
    {
        int call = ++_calls;
        long tick = call * 1_000_000L;
        static MetricValue<double> V(double value, long tick) => MetricValue<double>.Valid(value, MetricSource.Win32, tick);
        IReadOnlyList<DiskDeviceMetrics> disks =
        [
            new DiskDeviceMetrics
            {
                Name = "磁盘 0 (C:)",
                Model = "Contoso NVMe 1TB",
                MountPoint = "C:",
                ActivityPercent = call % 23 == 0 ? MetricValue<double>.Unavailable(MetricSource.Win32) : V(Math.Clamp(5 + (Math.Sin(call / 4d) * 4d), 0, 100), tick),
                ReadBytesPerSecond = V(Math.Max(0, 80L * 1024 * 1024 + (Math.Sin(call / 3d) * 60L * 1024 * 1024)), tick),
                WriteBytesPerSecond = V(Math.Max(0, 40L * 1024 * 1024 + (Math.Cos(call / 5d) * 30L * 1024 * 1024)), tick),
                AverageResponseMs = V(2.5 + (call % 3) * 0.1, tick),
                QueueLength = V(1.2, tick),
                CapacityBytes = 1024L * 1024 * 1024 * 1024,
                FreeBytes = 400L * 1024 * 1024 * 1024,
                FileSystem = "NTFS",
                IsSystemDisk = true,
                HasPageFile = true,
                MediaType = "SSD",
            },
            new DiskDeviceMetrics
            {
                Name = "磁盘 1 (D:)",
                Model = "Contoso HDD 4TB",
                MountPoint = "D:",
                ActivityPercent = call % 29 == 0 ? V(0, tick) : V(Math.Clamp(12 + (Math.Cos(call / 6d) * 10d), 0, 100), tick),
                ReadBytesPerSecond = V(Math.Max(0, 120L * 1024 * 1024 + (Math.Sin(call / 4d) * 80L * 1024 * 1024)), tick),
                WriteBytesPerSecond = V(Math.Max(0, 90L * 1024 * 1024 + (Math.Cos(call / 7d) * 60L * 1024 * 1024)), tick),
                AverageResponseMs = V(8.5 + (call % 5) * 0.3, tick),
                QueueLength = V(2.4, tick),
                CapacityBytes = 4L * 1024 * 1024 * 1024 * 1024,
                FreeBytes = 2L * 1024 * 1024 * 1024 * 1024,
                FileSystem = "NTFS",
                IsSystemDisk = false,
                HasPageFile = false,
                MediaType = "HDD",
            },
        ];
        return ValueTask.FromResult(Result<IReadOnlyList<DiskDeviceMetrics>>.Success(disks));
    }
}

internal sealed class PerfPageNetworkSource : INetworkSource
{
    private int _calls;

    public ValueTask<Result<IReadOnlyList<NetworkAdapterMetrics>>> ReadAsync(CancellationToken cancellationToken = default)
    {
        int call = ++_calls;
        long tick = call * 1_000_000L;
        static MetricValue<double> V(double value, long tick) => MetricValue<double>.Valid(value, MetricSource.Win32, tick);
        double receive = call % 21 == 0 ? 0 : Math.Max(0, 35d + (Math.Sin(call / 4d) * 30d));
        double send = Math.Max(0, 8d + (Math.Cos(call / 5d) * 6d));
        IReadOnlyList<NetworkAdapterMetrics> adapters =
        [
            new NetworkAdapterMetrics
            {
                Name = "以太网",
                Description = "Contoso 2.5GbE Controller",
                DnsName = "host.contoso.local",
                SendMbps = call % 31 == 0 ? MetricValue<double>.Unavailable(MetricSource.Win32) : V(send, tick),
                ReceiveMbps = V(receive, tick),
                SendBytesPerSecond = (long)(send * 1_000_000 / 8),
                ReceiveBytesPerSecond = (long)(receive * 1_000_000 / 8),
                LinkSpeedBitsPerSecond = 2_500_000_000,
                MacAddress = "00-11-22-33-44-55",
                Mtu = 1500,
                Ipv4 = "192.168.1.20",
                Ipv6 = "2001:db8::20",
                DriverVersion = "1.2.3.4",
                DriverDate = "2026-01-01",
                AdapterType = "Ethernet",
                IsUp = true,
                IsVirtual = false,
            },
            new NetworkAdapterMetrics
            {
                Name = "WLAN",
                Description = "Contoso Wi-Fi 7",
                DnsName = "host.contoso.local",
                SendMbps = V(send * 0.4, tick),
                ReceiveMbps = call % 17 == 0 ? V(0, tick) : V(receive * 0.6, tick),
                SendBytesPerSecond = (long)(send * 0.4 * 1_000_000 / 8),
                ReceiveBytesPerSecond = (long)(receive * 0.6 * 1_000_000 / 8),
                LinkSpeedBitsPerSecond = 2_400_000_000,
                MacAddress = "66-77-88-99-AA-BB",
                Mtu = 1500,
                Ipv4 = "192.168.1.21",
                Ipv6 = "2001:db8::21",
                DriverVersion = "5.6.7.8",
                DriverDate = "2026-02-02",
                AdapterType = "802.11ac",
                IsUp = true,
                IsVirtual = false,
                IsWireless = true,
                HasWirelessStatus = true,
                Ssid = "Contoso-5G",
                SignalQualityPercent = 78,
            },
        ];
        return ValueTask.FromResult(Result<IReadOnlyList<NetworkAdapterMetrics>>.Success(adapters));
    }
}

internal sealed class PerfPageBatterySource : IBatterySource
{
    private int _calls;

    public ValueTask<Result<BatteryMetrics>> ReadAsync(CancellationToken cancellationToken = default)
    {
        int call = ++_calls;
        long tick = call * 1_000_000L;
        var battery = new BatteryMetrics
        {
            IsPresent = true,
            OnAcPower = false,
            IsCharging = false,
            ChargePercent = call % 20 == 0 ? MetricValue<double>.Unavailable(MetricSource.Win32) : MetricValue<double>.Valid(Math.Clamp(85 - (call % 10) * 0.5, 0, 100), MetricSource.Win32, tick),
            VoltageVolts = MetricValue<double>.Valid(11.8, MetricSource.Win32, tick),
            DischargePowerWatts = call % 13 == 0 ? MetricValue<double>.Unavailable(MetricSource.Win32) : MetricValue<double>.Valid(12.5 + (Math.Sin(call / 4d) * 4d), MetricSource.Win32, tick),
            DesignCapacityMwh = MetricValue<double>.Valid(85000, MetricSource.Win32, tick),
            FullChargeCapacityMwh = MetricValue<double>.Valid(80000, MetricSource.Win32, tick),
            CurrentCapacityMwh = MetricValue<double>.Valid(68000, MetricSource.Win32, tick),
            HealthPercent = MetricValue<double>.Valid(94, MetricSource.Win32, tick),
            CycleCount = MetricValue<int>.Valid(123, MetricSource.Win32, tick),
            EstimatedRemainingMinutes = MetricValue<int>.Valid(320, MetricSource.Win32, tick),
            Chemistry = "Li-ion",
            Manufacturer = "Contoso",
            Model = "BAT-9000",
        };
        return ValueTask.FromResult(Result<BatteryMetrics>.Success(battery));
    }
}

internal sealed class PerfPageBluetoothSource : IBluetoothSource
{
    public ValueTask<Result<BluetoothMetrics>> ReadAsync(CancellationToken cancellationToken = default)
    {
        var metrics = new BluetoothMetrics
        {
            IsPresent = true,
            RadioState = BluetoothRadioState.On,
            AdapterName = "Contoso Bluetooth 5.3",
            Address = "AA:BB:CC:DD:EE:FF",
            Manufacturer = "Contoso",
            Connectable = true,
            Discoverable = false,
            Devices =
            [
                new BluetoothDeviceMetrics("Contoso Headphones", "11:22:33:44:55:66", BluetoothDeviceCategory.Audio, false, true, 82),
                new BluetoothDeviceMetrics("Contoso Mouse", "22:33:44:55:66:77", BluetoothDeviceCategory.Peripheral, false, true, null),
                new BluetoothDeviceMetrics("Contoso Phone", "33:44:55:66:77:88", BluetoothDeviceCategory.Phone, false, false, null),
            ],
        };
        return ValueTask.FromResult(Result<BluetoothMetrics>.Success(metrics));
    }

    public void SetActive(bool active)
    {
    }

    public void Dispose()
    {
    }
}
