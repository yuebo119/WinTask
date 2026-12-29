using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using AwAUI.Graphics;
using AwAUI.Scene;
using AwAUI.Text;
using WinTask.Domain;
using WinTask.Engine;
using WinTask.Windows;

namespace WinTask.Desktop;

/// <summary>
/// Options for the real-GUI memory probe (`--probe-output`, `--probe-json`, `--probe-samples`,
/// `--probe-tour=full`, `--probe-no-gc`, `--probe-trim`). Existing `--probe-output` key=value
/// fields stay compatible; enriched fields are appended and structured data goes to JSON.
/// </summary>
internal sealed record DesktopProbeOptions(
    string? OutputPath,
    string? JsonPath,
    string? SamplesPath,
    int Seconds,
    ProbeTourMode TourMode,
    bool ForceGc,
    bool TrimOnExit,
    int SampleIntervalMs)
{
    public bool Active => !string.IsNullOrEmpty(OutputPath) || !string.IsNullOrEmpty(JsonPath) || !string.IsNullOrEmpty(SamplesPath);

    public static DesktopProbeOptions Parse(string[] args)
    {
        string? output = ValueAfter(args, "--probe-output");
        string? json = ValueAfter(args, "--probe-json");
        string? samples = ValueAfter(args, "--probe-samples");
        int seconds = 5;
        if (int.TryParse(ValueAfter(args, "--probe-seconds"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedSeconds)
            && parsedSeconds is >= 1 and <= 86400)
        {
            seconds = parsedSeconds;
        }

        int sampleIntervalMs = 1000;
        if (int.TryParse(ValueAfter(args, "--probe-sample-ms"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedInterval))
        {
            sampleIntervalMs = Math.Clamp(parsedInterval, 100, 60_000);
        }

        ProbeTourMode tour = ProbeTourMode.None;
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (string.Equals(arg, "--probe-tour", StringComparison.OrdinalIgnoreCase))
            {
                string? value = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal)
                    ? args[i + 1]
                    : null;
                tour = ParseTour(value);
            }
            else if (arg.StartsWith("--probe-tour=", StringComparison.OrdinalIgnoreCase))
            {
                tour = ParseTour(arg["--probe-tour=".Length..]);
            }
        }

        bool forceGc = !HasArg(args, "--probe-no-gc") && !HasArg(args, "--probe-skip-gc");
        bool trimOnExit = HasArg(args, "--probe-trim");
        return new DesktopProbeOptions(
            string.IsNullOrWhiteSpace(output) ? null : output,
            string.IsNullOrWhiteSpace(json) ? null : json,
            string.IsNullOrWhiteSpace(samples) ? null : samples,
            seconds,
            tour,
            forceGc,
            trimOnExit,
            sampleIntervalMs);
    }

    private static ProbeTourMode ParseTour(string? value)
    {
        if (value is null
            || string.Equals(value, "basic", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "pages", StringComparison.OrdinalIgnoreCase))
        {
            return ProbeTourMode.Basic;
        }

        if (string.Equals(value, "cycle", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "history-cycle", StringComparison.OrdinalIgnoreCase))
        {
            return ProbeTourMode.Cycle;
        }

        if (string.Equals(value, "perf-return", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "performance-return", StringComparison.OrdinalIgnoreCase))
        {
            return ProbeTourMode.PerformanceReturn;
        }

        return ProbeTourMode.Full;
    }

    internal static bool HasArg(string[] args, string name) =>
        Array.Exists(args, a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));

    private static string? ValueAfter(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}

public enum ProbeTourMode
{
    None = 0,
    Basic = 1,
    Full = 2,
    Cycle = 3,
    PerformanceReturn = 4,
}

internal readonly record struct ProbeMemoryCounters(
    bool Available,
    long WorkingSetBytes,
    long PeakWorkingSetBytes,
    long PrivateBytes,
    long PeakPrivateBytes,
    long PrivateWorkingSetBytes,
    long SharedCommitBytes)
{
    public static ProbeMemoryCounters Capture(Process process)
    {
        if (WindowsProcessResourceProbe.TryGetMemoryCounters(process, out ProcessMemoryCountersSnapshot counters))
        {
            return new ProbeMemoryCounters(
                true,
                counters.WorkingSetBytes,
                counters.PeakWorkingSetBytes,
                counters.PrivateBytes,
                counters.PeakPrivateBytes,
                counters.PrivateWorkingSetBytes,
                counters.SharedCommitBytes);
        }

        try
        {
            return new ProbeMemoryCounters(
                true,
                process.WorkingSet64,
                process.PeakWorkingSet64,
                process.PrivateMemorySize64,
                0,
                0,
                0);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return default;
        }
    }
}

/// <summary>
/// Optional 0.5–1 s in-process sampler writing JSON Lines (one sample per line) for real-GUI
/// time series. Native peak counters are also recorded in the final report; the sampler exists
/// to capture growth steps and page-peak curves, not to perturb normal operation.
/// </summary>
public sealed class ProbeSampler : IDisposable
{
    private readonly Process _process;
    private readonly StreamWriter? _writer;
    private readonly Stopwatch _elapsed = Stopwatch.StartNew();
    private readonly long _startedUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private readonly double _startCpuMs;
    private readonly int _intervalMs;
    private readonly object _writeGate = new();
    private Timer? _timer;
    private int _sampling;
    private int _disposed;
    private long _sampleCount;
    private long _peakWorkingSetBytes;
    private long _peakPrivateBytes;
    private long _peakPrivateWorkingSetBytes;
    private long _peakSharedCommitBytes;
    private long _lastWorkingSetBytes;
    private long _lastPrivateBytes;
    private long _lastThreads;
    private long _lastHandles;

    public ProbeSampler(string? samplesPath, int intervalMs)
    {
        _process = Process.GetCurrentProcess();
        _startCpuMs = _process.TotalProcessorTime.TotalMilliseconds;
        _intervalMs = Math.Clamp(intervalMs, 100, 60_000);
        if (!string.IsNullOrWhiteSpace(samplesPath))
        {
            string fullPath = Path.GetFullPath(samplesPath);
            string? directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            _writer = new StreamWriter(fullPath, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
            {
                AutoFlush = true,
            };
        }
    }

    public string? SamplesPath => _writer?.BaseStream is FileStream stream ? stream.Name : null;

    public long SampleCount => Interlocked.Read(ref _sampleCount);

    public long PeakWorkingSetBytes => Interlocked.Read(ref _peakWorkingSetBytes);

    public long PeakPrivateBytes => Interlocked.Read(ref _peakPrivateBytes);

    public long PeakPrivateWorkingSetBytes => Interlocked.Read(ref _peakPrivateWorkingSetBytes);

    public long PeakSharedCommitBytes => Interlocked.Read(ref _peakSharedCommitBytes);

    public long LastWorkingSetBytes => Interlocked.Read(ref _lastWorkingSetBytes);

    public long LastPrivateBytes => Interlocked.Read(ref _lastPrivateBytes);

    public long LastThreads => Interlocked.Read(ref _lastThreads);

    public long LastHandles => Interlocked.Read(ref _lastHandles);

    /// <summary>Average process CPU (all logical processors = 100%) over this sampler's lifetime.</summary>
    public double AverageCpuPercent
    {
        get
        {
            double elapsed = _elapsed.Elapsed.TotalSeconds;
            if (elapsed <= 0.001d)
            {
                return 0d;
            }

            try
            {
                _process.Refresh();
                double cpuMs = _process.TotalProcessorTime.TotalMilliseconds - _startCpuMs;
                return Math.Max(0d, cpuMs / 1000d / elapsed / Math.Max(1, Environment.ProcessorCount) * 100d);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
            {
                return 0d;
            }
        }
    }

    public void Start()
    {
        if (_disposed != 0)
        {
            return;
        }

        _timer = new Timer(_ => SampleOnce(), null, 0, _intervalMs);
    }

    public void Stop() => _timer?.Dispose();

    public void SampleOnce()
    {
        if (_disposed != 0 || Interlocked.Exchange(ref _sampling, 1) != 0)
        {
            return;
        }

        try
        {
            ProbeMemoryCounters counters = ProbeMemoryCounters.Capture(_process);
            long gcHeap = GC.GetTotalMemory(false);
            bool hasGui = WindowsProcessResourceProbe.TryGetGuiResourceCounts(_process, out uint gdi, out uint user);
            long threads = 0;
            long handles = 0;
            try
            {
                _process.Refresh();
                threads = _process.Threads.Count;
                handles = _process.HandleCount;
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
            {
            }

            Interlocked.Increment(ref _sampleCount);
            UpdatePeak(ref _peakWorkingSetBytes, counters.WorkingSetBytes);
            UpdatePeak(ref _peakPrivateBytes, counters.PrivateBytes);
            UpdatePeak(ref _peakPrivateWorkingSetBytes, counters.PrivateWorkingSetBytes);
            UpdatePeak(ref _peakSharedCommitBytes, counters.SharedCommitBytes);
            Interlocked.Exchange(ref _lastWorkingSetBytes, counters.WorkingSetBytes);
            Interlocked.Exchange(ref _lastPrivateBytes, counters.PrivateBytes);
            Interlocked.Exchange(ref _lastThreads, threads);
            Interlocked.Exchange(ref _lastHandles, handles);
            if (_writer is not null)
            {
                long elapsedMs = (long)_elapsed.Elapsed.TotalMilliseconds;
                long timestampUnixMs = _startedUnixMs + elapsedMs;
                string line = WriteSampleLine(
                    timestampUnixMs,
                    elapsedMs,
                    counters,
                    gcHeap,
                    hasGui,
                    gdi,
                    user,
                    threads,
                    handles);
                lock (_writeGate)
                {
                    try
                    {
                        _writer.WriteLine(line);
                    }
                    catch (IOException)
                    {
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref _sampling, 0);
        }
    }

    private static void UpdatePeak(ref long target, long value)
    {
        while (true)
        {
            long current = Interlocked.Read(ref target);
            if (value <= current)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref target, value, current) == current)
            {
                return;
            }
        }
    }

    private static string WriteSampleLine(
        long timestampUnixMs,
        long elapsedMs,
        ProbeMemoryCounters counters,
        long gcHeap,
        bool hasGui,
        uint gdi,
        uint user,
        long threads,
        long handles)
    {
        var inv = CultureInfo.InvariantCulture;
        return string.Create(
            inv,
            $"{{\"timestampUnixMs\":{timestampUnixMs},\"elapsedMs\":{elapsedMs},\"workingSetBytes\":{counters.WorkingSetBytes},\"peakWorkingSetBytes\":{counters.PeakWorkingSetBytes},\"privateBytes\":{counters.PrivateBytes},\"peakPrivateBytes\":{counters.PeakPrivateBytes},\"privateWorkingSetBytes\":{counters.PrivateWorkingSetBytes},\"sharedCommitBytes\":{counters.SharedCommitBytes},\"gcHeapBytes\":{gcHeap},\"threads\":{threads},\"handles\":{handles},\"gdiHandles\":{(hasGui ? gdi : 0)},\"userHandles\":{(hasGui ? user : 0)},\"guiAvailable\":{(hasGui ? "true" : "false")}}}");
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _timer?.Dispose();
        _timer = null;
        lock (_writeGate)
        {
            _writer?.Dispose();
        }

        _process.Dispose();
    }
}

internal static class DesktopProbe
{
    private const double BytesPerMb = 1048576d;

    public static void MeasureTrim(DesktopBootstrap bootstrap, Action trim)
    {
        using Process process = Process.GetCurrentProcess();
        ProbeMemoryCounters before = ProbeMemoryCounters.Capture(process);
        long started = Stopwatch.GetTimestamp();
        trim();
        double elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        ProbeMemoryCounters after = ProbeMemoryCounters.Capture(process);
        bootstrap.LastTrimMeasured = true;
        bootstrap.LastTrimBeforeWorkingSetMb = before.WorkingSetBytes / BytesPerMb;
        bootstrap.LastTrimBeforePrivateMb = before.PrivateBytes / BytesPerMb;
        bootstrap.LastTrimBeforePrivateWorkingSetMb = before.PrivateWorkingSetBytes / BytesPerMb;
        bootstrap.LastTrimAfterWorkingSetMb = after.WorkingSetBytes / BytesPerMb;
        bootstrap.LastTrimAfterPrivateMb = after.PrivateBytes / BytesPerMb;
        bootstrap.LastTrimAfterPrivateWorkingSetMb = after.PrivateWorkingSetBytes / BytesPerMb;
        bootstrap.LastMemoryTrimMs = elapsedMs;
        bootstrap.MemoryTrimCount++;
    }

    public static void WriteReport(DesktopBootstrap bootstrap)
    {
        if (string.IsNullOrEmpty(bootstrap.ProbeOutput) && string.IsNullOrEmpty(bootstrap.ProbeJsonOutput) && string.IsNullOrEmpty(bootstrap.ProbeSamplesOutput))
        {
            return;
        }

        using Process process = Process.GetCurrentProcess();
        ProbeMemoryCounters before = ProbeMemoryCounters.Capture(process);
        long gcBefore = GC.GetTotalMemory(false);
        GCMemoryInfo gcInfoBefore = GC.GetGCMemoryInfo();
        double lohMb = gcInfoBefore.GenerationInfo.Length > 3
            ? gcInfoBefore.GenerationInfo[3].SizeAfterBytes / BytesPerMb
            : 0d;
        double gcPauseTotalMs = GC.GetTotalPauseDuration().TotalMilliseconds;
        double processUptimeSeconds = Math.Max(1d, (DateTime.Now - process.StartTime).TotalSeconds);
        double allocRateMbPerSec = GC.GetTotalAllocatedBytes(true) / BytesPerMb / processUptimeSeconds;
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
        ShapeCacheStatistics shapeCache = bootstrap.Host?.Pipeline.TextEngine?.ShapeCacheStatistics ?? new ShapeCacheStatistics();
        int iconProcessCount = bootstrap.Model?.Icons.CachedProcessCount ?? 0;
        int iconPathCount = bootstrap.Model?.Icons.CachedPathCount ?? 0;
        int iconPendingRequests = bootstrap.Model?.Icons.PendingRequestCount ?? 0;
        int iconProcessBudget = bootstrap.Model?.Icons.MaxProcessEntries ?? 0;
        int iconPathBudget = bootstrap.Model?.Icons.MaxPathEntries ?? 0;
        int iconRequestBudget = bootstrap.Model?.Icons.RequestQueueCapacity ?? 0;
        int iconSourceCount = bootstrap.Runtime.Icons is WindowsProcessIconSource iconSource ? iconSource.CachedCount : 0;
        ProcessMetadataDiagnostics metadata = CaptureMetadata(bootstrap.Runtime.Metadata);
        SamplingThreadDiagnostics samplingThreads = bootstrap.Runtime.Sampler.GetThreadDiagnostics();
        IReadOnlyList<WorkerDomainDiagnostics> workerDomains = BoundedWorkers.SnapshotCreated();
        ModuleSummary modules = CaptureModules(process);

        ProbeMemoryCounters afterGc = before;
        GCMemoryInfo gcInfoAfter = gcInfoBefore;
        long gcLive = gcBefore;
        if (bootstrap.ProbeForceGc)
        {
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            gcLive = GC.GetTotalMemory(false);
            gcInfoAfter = GC.GetGCMemoryInfo();
            afterGc = ProbeMemoryCounters.Capture(process);
        }

        ProbeSampler? sampler = bootstrap.ProbeSampler;
        long probeSampleCount = sampler?.SampleCount ?? 0;
        double probePeakWorkingSetMb = Math.Max(
            before.PeakWorkingSetBytes,
            sampler?.PeakWorkingSetBytes ?? 0) / BytesPerMb;
        double probePeakPrivateMb = Math.Max(
            before.PeakPrivateBytes,
            sampler?.PeakPrivateBytes ?? 0) / BytesPerMb;

        var inv = CultureInfo.InvariantCulture;
        if (!string.IsNullOrEmpty(bootstrap.ProbeOutput))
        {
            string text = BuildKeyValueReport(
                bootstrap,
                process,
                meters,
                ticks,
                tickMin,
                tickMax,
                cache,
                layerCount,
                scrollLayers,
                effectLayers,
                backdropLayers,
                surfaceLayers,
                layerTextureBytes,
                shapeCache,
                iconProcessCount,
                iconPathCount,
                iconPendingRequests,
                iconProcessBudget,
                iconPathBudget,
                iconRequestBudget,
                iconSourceCount,
                metadata,
                samplingThreads,
                workerDomains,
                modules,
                before,
                afterGc,
                gcBefore,
                gcLive,
                gcInfoBefore,
                gcInfoAfter,
                lohMb,
                gcPauseTotalMs,
                allocRateMbPerSec,
                probeSampleCount,
                probePeakWorkingSetMb,
                probePeakPrivateMb);
            string? directory = Path.GetDirectoryName(Path.GetFullPath(bootstrap.ProbeOutput));
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(bootstrap.ProbeOutput, text);
        }

        if (!string.IsNullOrEmpty(bootstrap.ProbeJsonOutput))
        {
            WriteJsonReport(
                bootstrap,
                process,
                meters,
                cache,
                layerCount,
                scrollLayers,
                effectLayers,
                backdropLayers,
                surfaceLayers,
                layerTextureBytes,
                shapeCache,
                iconProcessCount,
                iconPathCount,
                iconPendingRequests,
                iconProcessBudget,
                iconPathBudget,
                iconRequestBudget,
                iconSourceCount,
                metadata,
                samplingThreads,
                workerDomains,
                modules,
                before,
                afterGc,
                gcBefore,
                gcLive,
                gcInfoBefore,
                gcInfoAfter,
                lohMb,
                gcPauseTotalMs,
                allocRateMbPerSec);
        }
    }

    private static string BuildKeyValueReport(
        DesktopBootstrap bootstrap,
        Process process,
        PerformanceMeters meters,
        double[] ticks,
        double tickMin,
        double tickMax,
        RenderCacheMetrics? cache,
        int layerCount,
        int scrollLayers,
        int effectLayers,
        int backdropLayers,
        int surfaceLayers,
        long layerTextureBytes,
        ShapeCacheStatistics shapeCache,
        int iconProcessCount,
        int iconPathCount,
        int iconPendingRequests,
        int iconProcessBudget,
        int iconPathBudget,
        int iconRequestBudget,
        int iconSourceCount,
        ProcessMetadataDiagnostics metadata,
        SamplingThreadDiagnostics samplingThreads,
        IReadOnlyList<WorkerDomainDiagnostics> workerDomains,
        ModuleSummary modules,
        ProbeMemoryCounters before,
        ProbeMemoryCounters afterGc,
        long gcBefore,
        long gcLive,
        GCMemoryInfo gcInfoBefore,
        GCMemoryInfo gcInfoAfter,
        double lohMb,
        double gcPauseTotalMs,
        double allocRateMbPerSec,
        long probeSampleCount,
        double probePeakWorkingSetMb,
        double probePeakPrivateMb)
    {
        var inv = CultureInfo.InvariantCulture;
        bool hasPrivateWorkingSet = before.Available && before.PrivateWorkingSetBytes >= 0 && (before.PrivateWorkingSetBytes > 0 || before.WorkingSetBytes > 0);
        bool hasGuiResources = WindowsProcessResourceProbe.TryGetGuiResourceCounts(process, out uint gdiHandles, out uint userHandles);
        int totalThreads = process.Threads.Count;
        (int workerThreads, int sourceThreads, int notifyThreads, int otherThreads) = ClassifyThreads(samplingThreads, workerDomains, totalThreads);
        var textBuilder = new StringBuilder(2048);
        if (bootstrap.LastTrimMeasured)
        {
            AppendInvariant(textBuilder, $"workingSetBeforeTrimMb={bootstrap.LastTrimBeforeWorkingSetMb:0.0}\nprivateBeforeTrimMb={bootstrap.LastTrimBeforePrivateMb:0.0}\nprivateWorkingSetBeforeTrimMb={bootstrap.LastTrimBeforePrivateWorkingSetMb:0.0}\nworkingSetAfterTrimMb={bootstrap.LastTrimAfterWorkingSetMb:0.0}\nprivateAfterTrimMb={bootstrap.LastTrimAfterPrivateMb:0.0}\nprivateWorkingSetAfterTrimMb={bootstrap.LastTrimAfterPrivateWorkingSetMb:0.0}\ntrimMeasured=true\n");
        }
        else
        {
            textBuilder.Append("workingSetBeforeTrimMb=0\nprivateBeforeTrimMb=0\nprivateWorkingSetBeforeTrimMb=0\nworkingSetAfterTrimMb=0\nprivateAfterTrimMb=0\nprivateWorkingSetAfterTrimMb=0\ntrimMeasured=false\n");
        }

        AppendInvariant(textBuilder, $"mainToReadyMs={bootstrap.MainToReadyMs:0.00}\n");
        AppendInvariant(textBuilder, $"uiTickP95Ms={meters.UiTickMs.P95:0.00}\nuiTickAvgMs={meters.UiTickMs.Average:0.00}\nuiTickMinMs={tickMin:0.00}\nuiTickMaxMs={tickMax:0.00}\nuiTickCount={meters.UiTickMs.Count}\n");
        AppendInvariant(textBuilder, $"snapshotP95Ms={meters.SnapshotMs.P95:0.00}\n");
        AppendInvariant(textBuilder, $"workingSetMb={before.WorkingSetBytes / BytesPerMb:0.0}\nprivateMb={before.PrivateBytes / BytesPerMb:0.0}\n");
        AppendInvariant(textBuilder, $"privateWorkingSetMb={(hasPrivateWorkingSet ? (before.PrivateWorkingSetBytes / BytesPerMb).ToString("0.0", inv) : "N/A")}\n");
        AppendInvariant(textBuilder, $"peakWorkingSetMb={before.PeakWorkingSetBytes / BytesPerMb:0.0}\npeakPagefileMb={before.PeakPrivateBytes / BytesPerMb:0.0}\nsharedCommitMb={before.SharedCommitBytes / BytesPerMb:0.0}\n");
        AppendInvariant(textBuilder, $"gdiHandles={(hasGuiResources ? gdiHandles.ToString(inv) : "N/A")}\nuserHandles={(hasGuiResources ? userHandles.ToString(inv) : "N/A")}\n");
        AppendInvariant(textBuilder, $"gcLohMb={lohMb:0.0}\ngcPauseTotalMs={gcPauseTotalMs:0.00}\ngcAllocRateMbPerSec={allocRateMbPerSec:0.00}\n");
        AppendInvariant(textBuilder, $"workingSetAfterGcMb={afterGc.WorkingSetBytes / BytesPerMb:0.0}\nprivateAfterGcMb={afterGc.PrivateBytes / BytesPerMb:0.0}\n");
        AppendInvariant(textBuilder, $"gcHeapMb={gcBefore / BytesPerMb:0.0}\ngcLiveMb={gcLive / BytesPerMb:0.0}\n");
        AppendInvariant(textBuilder, $"gcCommittedBeforeMb={gcInfoBefore.TotalCommittedBytes / BytesPerMb:0.0}\ngcCommittedAfterMb={gcInfoAfter.TotalCommittedBytes / BytesPerMb:0.0}\n");
        AppendInvariant(textBuilder, $"gcHeapSizeBeforeMb={gcInfoBefore.HeapSizeBytes / BytesPerMb:0.0}\ngcFragmentationBeforeMb={gcInfoBefore.FragmentedBytes / BytesPerMb:0.0}\ngcPinned={gcInfoBefore.PinnedObjectsCount}\n");
        AppendInvariant(textBuilder, $"gcServer={System.Runtime.GCSettings.IsServerGC}\ngcAllocatedMb={GC.GetTotalAllocatedBytes(true) / BytesPerMb:0.0}\ngcCollections={GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}\nthreads={totalThreads}\nprocessHandles={process.HandleCount}\nmemoryTrimCount={bootstrap.MemoryTrimCount}\nmemoryTrimMs={bootstrap.LastMemoryTrimMs:0.0}\n");
        MemoryReclaimDiagnostics reclaim = bootstrap.ReclaimDiagnostics;
        AppendInvariant(textBuilder, $"memoryReclaimCount={reclaim.Count}\nmemoryReclaimMode={reclaim.Mode}\nlastReclaimAction={reclaim.LastAction}\nlastReclaimReason={reclaim.LastReason}\nlastReclaimMs={reclaim.LastDurationMs:0.00}\nlastReclaimGcCommittedBeforeMb={reclaim.BeforeCommittedMb:0.0}\nlastReclaimGcCommittedAfterMb={reclaim.AfterCommittedMb:0.0}\nlastReclaimHeapBeforeMb={reclaim.BeforeHeapMb:0.0}\nlastReclaimHeapAfterMb={reclaim.AfterHeapMb:0.0}\nlastReclaimFragmentationBeforeMb={reclaim.BeforeFragmentationMb:0.0}\nlastReclaimFragmentationAfterMb={reclaim.AfterFragmentationMb:0.0}\nlastReclaimLohBeforeMb={reclaim.BeforeLohMb:0.0}\nlastReclaimLohAfterMb={reclaim.AfterLohMb:0.0}\nlastReclaimAllocatedBeforeMb={reclaim.BeforeAllocatedMb:0.0}\nlastReclaimAllocatedAfterMb={reclaim.AfterAllocatedMb:0.0}\nlastReclaimGen2Before={reclaim.BeforeGen2}\nlastReclaimGen2After={reclaim.AfterGen2}\n");
        AppendInvariant(textBuilder, $"probeForcedGc={(bootstrap.ProbeForceGc ? "true" : "false")}\nprobeSampleCount={probeSampleCount}\nprobePeakWorkingSetMb={probePeakWorkingSetMb:0.0}\nprobePeakPrivateMb={probePeakPrivateMb:0.0}\nprobeCpuAvgPercent={(bootstrap.ProbeSampler?.AverageCpuPercent ?? 0d):0.000}\n");
        AppendInvariant(textBuilder, $"uiLayoutP95Ms={meters.UiLayoutMs.P95:0.00}\nuiPaintP95Ms={meters.UiPaintMs.P95:0.00}\nframePresentP95Ms={meters.FramePresentMs.P95:0.00}\n");
        AppendInvariant(textBuilder, $"budgetGlyphKb=2048\nbudgetImageKb=4096\nbudgetGpuResourceKb=16384\nbudgetGpuImageKb=8192\nbudgetGpuLayerKb=8192\nbudgetMetadataEntries=1000\nbudgetHotSlots=600\n");
        AppendHotHistoryDiagnostics(textBuilder, bootstrap.Runtime.History);
        AppendInvariant(textBuilder, $"threadGroup.worker={workerThreads}\nthreadGroup.source={sourceThreads}\nthreadGroup.snapshotNotify={notifyThreads}\nthreadGroup.other={otherThreads}\n");
        AppendInvariant(textBuilder, $"sourceWorkersConfigured={samplingThreads.SourceWorkersConfigured}\nsourceWorkersStarted={samplingThreads.SourceWorkersStarted}\nnotifyThreadAlive={(samplingThreads.NotificationThreadAlive ? 1 : 0)}\n");
        textBuilder.Append(FormatWorkerDomains(workerDomains));
        textBuilder.Append(FormatSourceNames(samplingThreads));
        AppendInvariant(textBuilder, $"moduleCount={modules.Count}\nmoduleTotalMb={modules.TotalBytes / BytesPerMb:0.0}\nmoduleTop={FormatTopModules(modules)}\n");
        AppendInvariant(textBuilder, $"metadataCacheCount={metadata.CacheCount}\nmetadataPrefetchQueued={metadata.PrefetchQueued}\nmetadataActiveCandidates={metadata.ActiveCandidates}\nmetadataInFlight={metadata.InFlight}\nmetadataPrefetchCapacity={metadata.PrefetchCapacity}\n");
        AppendInvariant(textBuilder, $"iconPendingRequests={iconPendingRequests}\niconProcessBudget={iconProcessBudget}\niconPathBudget={iconPathBudget}\niconRequestBudget={iconRequestBudget}\n");
        AppendInvariant(textBuilder, $"allocUiMb={meters.UiBuildAllocatedBytes / BytesPerMb:0.00}\nallocTableBuildMb={meters.TableBuildAllocatedBytes / BytesPerMb:0.00}\nallocTablePaintMb={meters.TablePaintAllocatedBytes / BytesPerMb:0.00}\nallocRefreshMb={meters.RefreshAllocatedBytes / BytesPerMb:0.00}\nallocSamplingMb={meters.SamplingAllocatedBytes / BytesPerMb:0.00}\n");
        AppendInvariant(textBuilder, $"shapeCacheCount={shapeCache.Count}\nshapeCacheChars={shapeCache.Characters}\n");
        AppendInvariant(textBuilder, $"iconProcessCount={iconProcessCount}\niconPathCount={iconPathCount}\niconSourceCount={iconSourceCount}\n");
        AppendInvariant(textBuilder, $"backend={bootstrap.Host?.BackendName ?? "-"}\n");
        AppendInvariant(textBuilder, $"layers={layerCount}\nscrollLayers={scrollLayers}\neffectLayers={effectLayers}\nbackdropLayers={backdropLayers}\nsurfaceLayers={surfaceLayers}\nlayerTextureKb={layerTextureBytes / 1024}\n");
        AppendInvariant(textBuilder, $"cacheImageKb={(cache?.ImageCacheBytes ?? 0) / 1024}\ncacheLayerKb={(cache?.RetainedLayerBytes ?? 0) / 1024}\ncacheGlyphKb={(cache?.GlyphCacheBytes ?? 0) / 1024}\ncacheTextureKb={(cache?.TotalTextureBytes ?? 0) / 1024}\n");
        textBuilder.Append(meters.FormatSourceDiagnostics());
        textBuilder.Append(FormatProbeSourceStates(bootstrap.Runtime.Snapshots));
        textBuilder.Append(bootstrap.Runtime.Metadata.FormatManifestRetryDiagnostics());
        textBuilder.Append('\n');
        return textBuilder.ToString();
    }

    private static void AppendInvariant(StringBuilder builder, FormattableString value) =>
        builder.Append(value.ToString(CultureInfo.InvariantCulture));

    private static void WriteJsonReport(
        DesktopBootstrap bootstrap,
        Process process,
        PerformanceMeters meters,
        RenderCacheMetrics? cache,
        int layerCount,
        int scrollLayers,
        int effectLayers,
        int backdropLayers,
        int surfaceLayers,
        long layerTextureBytes,
        ShapeCacheStatistics shapeCache,
        int iconProcessCount,
        int iconPathCount,
        int iconPendingRequests,
        int iconProcessBudget,
        int iconPathBudget,
        int iconRequestBudget,
        int iconSourceCount,
        ProcessMetadataDiagnostics metadata,
        SamplingThreadDiagnostics samplingThreads,
        IReadOnlyList<WorkerDomainDiagnostics> workerDomains,
        ModuleSummary modules,
        ProbeMemoryCounters before,
        ProbeMemoryCounters afterGc,
        long gcBefore,
        long gcLive,
        GCMemoryInfo gcInfoBefore,
        GCMemoryInfo gcInfoAfter,
        double lohMb,
        double gcPauseTotalMs,
        double allocRateMbPerSec)
    {
        string path = Path.GetFullPath(bootstrap.ProbeJsonOutput!);
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        using FileStream stream = File.Create(path);
        using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        int totalThreads = process.Threads.Count;
        (int workerThreads, int sourceThreads, int notifyThreads, int otherThreads) = ClassifyThreads(samplingThreads, workerDomains, totalThreads);
        bool hasGui = WindowsProcessResourceProbe.TryGetGuiResourceCounts(process, out uint gdi, out uint user);
        writer.WriteStartObject();
        writer.WriteNumber("schemaVersion", 1);
        writer.WriteString("timestampUtc", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        writer.WriteString("os", Environment.OSVersion.VersionString);
        writer.WriteString("architecture", System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString());
        writer.WriteNumber("processId", Environment.ProcessId);
        writer.WriteString("appVersion", AppRuntime.DefaultVersion);
        writer.WriteString("backend", bootstrap.Host?.BackendName ?? "-");
        writer.WriteNumber("probeSeconds", bootstrap.ProbeSeconds);
        writer.WriteBoolean("probeForcedGc", bootstrap.ProbeForceGc);
        writer.WriteBoolean("probeTrimMeasured", bootstrap.LastTrimMeasured);
        writer.WriteNumber("probeSampleCount", bootstrap.ProbeSampler?.SampleCount ?? 0);

        writer.WriteStartObject("memory");
        WriteMemory(writer, "before", before);
        WriteMemory(writer, "afterGc", afterGc);
        writer.WriteBoolean("trimMeasured", bootstrap.LastTrimMeasured);
        if (bootstrap.LastTrimMeasured)
        {
            writer.WriteNumber("trimBeforeWorkingSetMb", bootstrap.LastTrimBeforeWorkingSetMb);
            writer.WriteNumber("trimBeforePrivateMb", bootstrap.LastTrimBeforePrivateMb);
            writer.WriteNumber("trimBeforePrivateWorkingSetMb", bootstrap.LastTrimBeforePrivateWorkingSetMb);
            writer.WriteNumber("trimAfterWorkingSetMb", bootstrap.LastTrimAfterWorkingSetMb);
            writer.WriteNumber("trimAfterPrivateMb", bootstrap.LastTrimAfterPrivateMb);
            writer.WriteNumber("trimAfterPrivateWorkingSetMb", bootstrap.LastTrimAfterPrivateWorkingSetMb);
            writer.WriteNumber("trimDurationMs", bootstrap.LastMemoryTrimMs);
        }

        writer.WriteNumber("gcHeapBeforeBytes", gcBefore);
        writer.WriteNumber("gcLiveAfterBytes", gcLive);
        writer.WriteNumber("gcCommittedBeforeBytes", gcInfoBefore.TotalCommittedBytes);
        writer.WriteNumber("gcCommittedAfterBytes", gcInfoAfter.TotalCommittedBytes);
        writer.WriteNumber("gcHeapSizeBeforeBytes", gcInfoBefore.HeapSizeBytes);
        writer.WriteNumber("gcFragmentationBeforeBytes", gcInfoBefore.FragmentedBytes);
        writer.WriteNumber("gcPinnedBefore", gcInfoBefore.PinnedObjectsCount);
        writer.WriteNumber("gcLohMb", lohMb);
        writer.WriteNumber("gcPauseTotalMs", gcPauseTotalMs);
        writer.WriteNumber("gcAllocRateMbPerSec", allocRateMbPerSec);
        writer.WriteNumber("memoryTrimCount", bootstrap.MemoryTrimCount);
        writer.WriteEndObject();

        MemoryReclaimDiagnostics reclaim = bootstrap.ReclaimDiagnostics;
        writer.WriteStartObject("memoryReclaim");
        writer.WriteNumber("count", reclaim.Count);
        writer.WriteString("mode", reclaim.Mode.ToString());
        writer.WriteString("lastAction", reclaim.LastAction.ToString());
        writer.WriteString("lastReason", reclaim.LastReason.ToString());
        writer.WriteNumber("lastDurationMs", reclaim.LastDurationMs);
        writer.WriteNumber("beforeCommittedMb", reclaim.BeforeCommittedMb);
        writer.WriteNumber("afterCommittedMb", reclaim.AfterCommittedMb);
        writer.WriteNumber("beforeHeapMb", reclaim.BeforeHeapMb);
        writer.WriteNumber("afterHeapMb", reclaim.AfterHeapMb);
        writer.WriteNumber("beforeFragmentationMb", reclaim.BeforeFragmentationMb);
        writer.WriteNumber("afterFragmentationMb", reclaim.AfterFragmentationMb);
        writer.WriteNumber("beforeLohMb", reclaim.BeforeLohMb);
        writer.WriteNumber("afterLohMb", reclaim.AfterLohMb);
        writer.WriteNumber("beforeAllocatedMb", reclaim.BeforeAllocatedMb);
        writer.WriteNumber("afterAllocatedMb", reclaim.AfterAllocatedMb);
        writer.WriteNumber("beforeGen2", reclaim.BeforeGen2);
        writer.WriteNumber("afterGen2", reclaim.AfterGen2);
        writer.WriteEndObject();

        writer.WriteStartObject("threads");
        writer.WriteNumber("total", totalThreads);
        writer.WriteNumber("workerGroup", workerThreads);
        writer.WriteNumber("sourceGroup", sourceThreads);
        writer.WriteNumber("notifyGroup", notifyThreads);
        writer.WriteNumber("other", otherThreads);
        writer.WriteNumber("sourceWorkersConfigured", samplingThreads.SourceWorkersConfigured);
        writer.WriteNumber("sourceWorkersStarted", samplingThreads.SourceWorkersStarted);
        writer.WriteBoolean("notificationThreadAlive", samplingThreads.NotificationThreadAlive);
        writer.WriteStartArray("workerDomains");
        for (int i = 0; i < workerDomains.Count; i++)
        {
            WorkerDomainDiagnostics domain = workerDomains[i];
            writer.WriteStartObject();
            writer.WriteString("name", domain.Name);
            writer.WriteNumber("budget", domain.WorkerBudget);
            writer.WriteNumber("started", domain.StartedWorkers);
            writer.WriteNumber("queueDepth", domain.QueueDepth);
            writer.WriteNumber("queueCapacity", domain.QueueCapacity);
            writer.WriteNumber("completed", domain.CompletedTasks);
            writer.WriteNumber("rejected", domain.RejectedTasks);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();

        writer.WriteStartObject("caches");
        writer.WriteNumber("glyphCacheKb", (cache?.GlyphCacheBytes ?? 0) / 1024);
        writer.WriteNumber("imageCacheKb", (cache?.ImageCacheBytes ?? 0) / 1024);
        writer.WriteNumber("layerCacheKb", (cache?.RetainedLayerBytes ?? 0) / 1024);
        writer.WriteNumber("textureCacheKb", (cache?.TotalTextureBytes ?? 0) / 1024);
        writer.WriteNumber("layerTextureKb", layerTextureBytes / 1024);
        writer.WriteNumber("shapeCacheCount", shapeCache.Count);
        writer.WriteNumber("shapeCacheChars", shapeCache.Characters);
        writer.WriteNumber("iconProcessCount", iconProcessCount);
        writer.WriteNumber("iconPathCount", iconPathCount);
        writer.WriteNumber("iconSourceCount", iconSourceCount);
        writer.WriteNumber("iconPendingRequests", iconPendingRequests);
        writer.WriteNumber("iconProcessBudget", iconProcessBudget);
        writer.WriteNumber("iconPathBudget", iconPathBudget);
        writer.WriteNumber("iconRequestBudget", iconRequestBudget);
        writer.WriteNumber("metadataCacheCount", metadata.CacheCount);
        writer.WriteNumber("metadataPrefetchQueued", metadata.PrefetchQueued);
        writer.WriteNumber("metadataActiveCandidates", metadata.ActiveCandidates);
        writer.WriteNumber("metadataInFlight", metadata.InFlight);
        writer.WriteNumber("metadataPrefetchCapacity", metadata.PrefetchCapacity);
        HistoryCacheDiagnostics historyCache = CaptureHistoryCache(bootstrap.Runtime.History);
        writer.WriteNumber("hotRingSlots", historyCache.Slots);
        writer.WriteNumber("hotRingAllocatedArrays", historyCache.AllocatedArrays);
        writer.WriteNumber("hotRingAllocatedSampleCapacity", historyCache.AllocatedCapacity);
        writer.WriteNumber("warmAccumulatorPool", historyCache.WarmAccumulatorPool);
        writer.WriteEndObject();

        writer.WriteStartObject("budgets");
        writer.WriteNumber("glyphCacheKb", 2048);
        writer.WriteNumber("imageCacheKb", 4096);
        writer.WriteNumber("gpuResourceKb", 16384);
        writer.WriteNumber("gpuImageKb", 8192);
        writer.WriteNumber("gpuLayerKb", 8192);
        writer.WriteNumber("metadataEntries", 1000);
        writer.WriteNumber("iconProcesses", 1024);
        writer.WriteNumber("iconPaths", 160);
        writer.WriteNumber("iconRequests", 1024);
        writer.WriteNumber("hotRingSlots", HotHistoryRing.CapacitySeconds);
        writer.WriteNumber("hotRingSamplesPerFrame", HotHistoryRing.MaxSamplesPerFrame);
        writer.WriteEndObject();

        writer.WriteStartObject("ui");
        writer.WriteNumber("uiTickCount", meters.UiTickMs.Count);
        writer.WriteNumber("uiTickAverageMs", meters.UiTickMs.Average);
        writer.WriteNumber("uiTickP95Ms", meters.UiTickMs.P95);
        writer.WriteNumber("snapshotP95Ms", meters.SnapshotMs.P95);
        writer.WriteNumber("layers", layerCount);
        writer.WriteNumber("scrollLayers", scrollLayers);
        writer.WriteNumber("effectLayers", effectLayers);
        writer.WriteNumber("backdropLayers", backdropLayers);
        writer.WriteNumber("surfaceLayers", surfaceLayers);
        if (hasGui)
        {
            writer.WriteNumber("gdiHandles", gdi);
            writer.WriteNumber("userHandles", user);
        }
        else
        {
            writer.WriteNull("gdiHandles");
            writer.WriteNull("userHandles");
        }

        writer.WriteEndObject();

        writer.WriteStartObject("modules");
        writer.WriteNumber("count", modules.Count);
        writer.WriteNumber("totalMemoryBytes", modules.TotalBytes);
        writer.WriteStartArray("top");
        for (int i = 0; i < modules.TopNames.Length; i++)
        {
            writer.WriteStartObject();
            writer.WriteString("name", modules.TopNames[i]);
            writer.WriteNumber("memoryBytes", modules.TopBytes[i]);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    private readonly record struct ModuleSummary(int Count, long TotalBytes, string[] TopNames, long[] TopBytes);

    private static ModuleSummary CaptureModules(Process process)
    {
        try
        {
            ProcessModuleCollection modules = process.Modules;
            int count = modules.Count;
            long total = 0;
            const int TopLimit = 8;
            var topNames = new List<string>(TopLimit);
            var topBytes = new List<long>(TopLimit);
            for (int i = 0; i < count; i++)
            {
                ProcessModule module = modules[i];
                long size = Math.Max(0L, module.ModuleMemorySize);
                total += size;
                string name = module.ModuleName ?? string.Empty;
                if (topNames.Count < TopLimit)
                {
                    topNames.Add(name);
                    topBytes.Add(size);
                    InsertionSortDescending(topBytes, topNames);
                }
                else if (size > topBytes[TopLimit - 1])
                {
                    topNames[TopLimit - 1] = name;
                    topBytes[TopLimit - 1] = size;
                    InsertionSortDescending(topBytes, topNames);
                }
            }

            return new ModuleSummary(count, total, [.. topNames], [.. topBytes]);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return new ModuleSummary(0, 0, [], []);
        }
    }

    private static void InsertionSortDescending(List<long> sizes, List<string> names)
    {
        for (int i = 1; i < sizes.Count; i++)
        {
            long size = sizes[i];
            string name = names[i];
            int j = i - 1;
            while (j >= 0 && sizes[j] < size)
            {
                sizes[j + 1] = sizes[j];
                names[j + 1] = names[j];
                j--;
            }

            sizes[j + 1] = size;
            names[j + 1] = name;
        }
    }

    private static string FormatTopModules(ModuleSummary modules)
    {
        if (modules.TopNames.Length == 0)
        {
            return "none";
        }

        var inv = CultureInfo.InvariantCulture;
        var builder = new StringBuilder(128);
        for (int i = 0; i < modules.TopNames.Length; i++)
        {
            if (i > 0)
            {
                builder.Append(',');
            }

            builder.Append(inv, $"{modules.TopNames[i]}:{modules.TopBytes[i] / 1048576.0:0.0}MB");
        }

        return builder.ToString();
    }

    private readonly record struct HistoryCacheDiagnostics(
        int Slots,
        int AllocatedArrays,
        long AllocatedCapacity,
        int WarmAccumulatorPool);

    private static HistoryCacheDiagnostics CaptureHistoryCache(IHistoryService? history)
    {
        if (history is DeferredHistoryService { Inner: HistoryService service })
        {
            return new HistoryCacheDiagnostics(
                service.HotRingSlots,
                service.HotRingAllocatedArrays,
                service.HotRingAllocatedSampleCapacity,
                service.WarmAccumulatorPoolCount);
        }

        return default;
    }

    private static void AppendHotHistoryDiagnostics(StringBuilder builder, IHistoryService? history)
    {
        HistoryCacheDiagnostics cache = CaptureHistoryCache(history);
        AppendInvariant(builder, $"hotRingSlots={cache.Slots}\nhotRingAllocatedArrays={cache.AllocatedArrays}\nhotRingAllocatedSampleCapacity={cache.AllocatedCapacity}\nwarmAccumulatorPool={cache.WarmAccumulatorPool}\n");
    }

    private static void WriteMemory(Utf8JsonWriter writer, string name, ProbeMemoryCounters memory)
    {
        writer.WriteStartObject(name);
        writer.WriteBoolean("available", memory.Available);
        writer.WriteNumber("workingSetBytes", memory.WorkingSetBytes);
        writer.WriteNumber("peakWorkingSetBytes", memory.PeakWorkingSetBytes);
        writer.WriteNumber("privateBytes", memory.PrivateBytes);
        writer.WriteNumber("peakPrivateBytes", memory.PeakPrivateBytes);
        writer.WriteNumber("privateWorkingSetBytes", memory.PrivateWorkingSetBytes);
        writer.WriteNumber("sharedCommitBytes", memory.SharedCommitBytes);
        writer.WriteEndObject();
    }

    private static (int Worker, int Source, int Notify, int Other) ClassifyThreads(
        SamplingThreadDiagnostics sampling,
        IReadOnlyList<WorkerDomainDiagnostics> workerDomains,
        int totalThreads)
    {
        int worker = 0;
        for (int i = 0; i < workerDomains.Count; i++)
        {
            worker += workerDomains[i].StartedWorkers;
        }

        int source = sampling.SourceWorkersStarted;
        int notify = sampling.NotificationThreadAlive ? 1 : 0;
        // The sampling coordinator thread itself is running whenever this report is written.
        int other = Math.Max(0, totalThreads - worker - source - notify - 1);
        return (worker, source, notify, other);
    }

    private static string FormatWorkerDomains(IReadOnlyList<WorkerDomainDiagnostics> workerDomains)
    {
        if (workerDomains.Count == 0)
        {
            return "workerDomainCount=0\n";
        }

        var inv = CultureInfo.InvariantCulture;
        var builder = new StringBuilder(256);
        builder.Append(inv, $"workerDomainCount={workerDomains.Count}\n");
        for (int i = 0; i < workerDomains.Count; i++)
        {
            WorkerDomainDiagnostics domain = workerDomains[i];
            string key = SanitizeKey(domain.Name);
            builder.Append(inv, $"workerDomain.{key}.started={domain.StartedWorkers}\nworkerDomain.{key}.budget={domain.WorkerBudget}\nworkerDomain.{key}.queueDepth={domain.QueueDepth}\nworkerDomain.{key}.rejected={domain.RejectedTasks}\n");
        }

        return builder.ToString();
    }

    private static string FormatSourceNames(SamplingThreadDiagnostics sampling)
    {
        if (sampling.SourceNames.Count == 0)
        {
            return "sourceWorkerNames=none\n";
        }

        return "sourceWorkerNames=" + string.Join(',', sampling.SourceNames) + "\n";
    }

    private static string SanitizeKey(string name)
    {
        var builder = new StringBuilder(name.Length);
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            builder.Append(char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_');
        }

        return builder.ToString();
    }

    private static ProcessMetadataDiagnostics CaptureMetadata(ProcessMetadataService metadata) =>
        new(
            metadata.Count,
            metadata.PrefetchQueuedCount,
            metadata.ActiveCandidateCount,
            metadata.InFlightCount,
            metadata.PrefetchCapacity);

    private static string FormatProbeSourceStates(SnapshotStore store)
    {
        using SnapshotLease? lease = store.AcquireLatest();
        if (lease is null)
        {
            return "snapshotSourceStates=none\n";
        }

        ProcessSnapshot snapshot = lease.Snapshot;
        var inv = CultureInfo.InvariantCulture;
        var builder = new StringBuilder(512);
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

    private readonly record struct ProcessMetadataDiagnostics(
        int CacheCount,
        int PrefetchQueued,
        int ActiveCandidates,
        int InFlight,
        int PrefetchCapacity);
}
