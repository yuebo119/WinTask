using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace WinTask.StartupProbe;

/// <summary>
/// Launches the published WinTask executable and measures process-start to visible-window time,
/// input-idle time and the app's own startup/UI-tick report. Intended for local benchmark runs.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        string exe = ParseString(args, "--exe") ?? Path.Combine("artifacts", "publish", "win-x64", "WinTask.exe");
        int runs = ParseInt(args, "--runs", 5, 1, 100);
        int probeSeconds = ParseInt(args, "--probe-seconds", 3, 1, 60);
        int sampleIntervalMs = ParseInt(args, "--sample-ms", 500, 0, 60_000);
        string appArgs = ParseString(args, "--app-args") ?? "--software";
        string? outPath = ParseString(args, "--out");
        string? samplesOutPath = ParseString(args, "--samples-out");

        if (!File.Exists(exe))
        {
            Console.Error.WriteLine("WinTask executable not found: " + Path.GetFullPath(exe));
            return 2;
        }

        string[] appArgTokens = appArgs.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var results = new List<ProbeRunResult>(runs);
        for (int run = 1; run <= runs; run++)
        {
            ProbeRunResult result = StartupProbeRunner.RunOnce(exe, appArgTokens, probeSeconds, run, sampleIntervalMs: sampleIntervalMs);
            if (!result.Success || result.Values is null)
            {
                Console.Error.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"Run {run} failed: {result.Error ?? "unknown error"}"));
                return 1;
            }

            results.Add(result);
            ProbeReportValues values = result.Values;
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"run {run}: windowReady={result.WindowReadyMs:0.0}ms inputIdle={result.InputIdleMs:0.0}ms mainToReady={values.MainToReadyMs:0.00}ms uiTickP95={values.UiTickP95Ms:0.00}ms ws={values.WorkingSetMb:0.0}MB externalPeakWs={result.ExternalPeakWorkingSetMb:0.0}MB"));
        }

        double cold = results[0].WindowReadyMs;
        double warmAverage = 0;
        double warmP95 = 0;
        if (results.Count > 1)
        {
            var warm = new List<double>(results.Count - 1);
            for (int i = 1; i < results.Count; i++)
            {
                warm.Add(results[i].WindowReadyMs);
                warmAverage += results[i].WindowReadyMs;
            }

            warmAverage /= warm.Count;
            warm.Sort();
            int index = (int)Math.Ceiling(warm.Count * 0.95) - 1;
            warmP95 = warm[Math.Clamp(index, 0, warm.Count - 1)];
        }

        if (!string.IsNullOrWhiteSpace(samplesOutPath) && results.Count > 0 && results[0].ExternalSamples.Count > 0)
        {
            string? samplesDir = Path.GetDirectoryName(Path.GetFullPath(samplesOutPath));
            if (!string.IsNullOrEmpty(samplesDir))
            {
                Directory.CreateDirectory(samplesDir);
            }

            var samples = new StringBuilder();
            var inv = CultureInfo.InvariantCulture;
            foreach (ExternalMemorySample sample in results[0].ExternalSamples)
            {
                samples.Append(inv, $"{{\"timestampUnixMs\":{sample.TimestampUnixMs},\"elapsedMs\":{sample.ElapsedMs:0.0},\"workingSetMb\":{sample.WorkingSetMb:0.00},\"privateMb\":{sample.PrivateMb:0.00}}}\n");
            }

            File.WriteAllText(samplesOutPath, samples.ToString());
        }

        string json = BuildJson(exe, appArgs, results, cold, warmAverage, warmP95);
        if (!string.IsNullOrWhiteSpace(outPath))
        {
            string? dir = Path.GetDirectoryName(Path.GetFullPath(outPath));
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(outPath, json);
        }

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"cold windowReady={cold:0.0}ms  warm avg={warmAverage:0.0}ms  warm P95={warmP95:0.0}ms"));
        return 0;
    }

    private static string BuildJson(
        string exe,
        string appArgs,
        List<ProbeRunResult> results,
        double coldWindowReadyMs,
        double warmAverageMs,
        double warmP95Ms)
    {
        var builder = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        builder.Append("{\n");
        builder.Append("  \"exe\": \"").Append(JsonEscape(Path.GetFullPath(exe))).Append("\",\n");
        builder.Append("  \"appArgs\": \"").Append(JsonEscape(appArgs)).Append("\",\n");
        builder.Append("  \"runs\": [\n");
        for (int i = 0; i < results.Count; i++)
        {
            ProbeRunResult r = results[i];
            ProbeReportValues v = r.Values!;
            builder.Append(inv, $"    {{\"run\": {r.Run}, \"windowReadyMs\": {r.WindowReadyMs:0.00}, \"inputIdleMs\": {r.InputIdleMs:0.00}, \"mainToReadyMs\": {v.MainToReadyMs:0.00}, \"uiTickP95Ms\": {v.UiTickP95Ms:0.00}, \"uiTickCount\": {(int)v.UiTickCount}, \"snapshotP95Ms\": {v.SnapshotP95Ms:0.00}, \"workingSetMb\": {v.WorkingSetMb:0.0}, \"privateMb\": {v.PrivateMb:0.0}");
            AppendOptional(builder, inv, "privateWorkingSetMb", v.PrivateWorkingSetMb, "0.0");
            AppendOptional(builder, inv, "peakWorkingSetMb", v.PeakWorkingSetMb, "0.0");
            AppendOptional(builder, inv, "peakPagefileMb", v.PeakPagefileMb, "0.0");
            AppendOptional(builder, inv, "sharedCommitMb", v.SharedCommitMb, "0.0");
            if (v.ProbeForcedGc is { } forcedGc)
            {
                builder.Append(inv, $", \"probeForcedGc\": {(forcedGc ? "true" : "false")}");
            }

            AppendOptional(builder, inv, "workerThreadGroup", v.WorkerThreadGroup, "0");
            AppendOptional(builder, inv, "sourceThreadGroup", v.SourceThreadGroup, "0");
            AppendOptional(builder, inv, "metadataCacheCount", v.MetadataCacheCount, "0");
            AppendOptional(builder, inv, "iconSourceCount", v.IconSourceCount, "0");
            if (r.ExternalSampleCount > 0)
            {
                builder.Append(inv, $", \"externalPeakWorkingSetMb\": {r.ExternalPeakWorkingSetMb:0.00}, \"externalPeakPrivateMb\": {r.ExternalPeakPrivateMb:0.00}, \"externalSampleCount\": {r.ExternalSampleCount}");
            }

            AppendOptional(builder, inv, "gcLohMb", v.GcLohMb, "0.0");
            AppendOptional(builder, inv, "gcPauseTotalMs", v.GcPauseTotalMs, "0.00");
            AppendOptional(builder, inv, "gcAllocRateMbPerSec", v.GcAllocRateMbPerSec, "0.00");
            AppendOptional(builder, inv, "gcAllocatedTotalMb", v.GcAllocatedTotalMb, "0.0");
            AppendOptional(builder, inv, "gdiHandles", v.GdiHandles, "0");
            AppendOptional(builder, inv, "userHandles", v.UserHandles, "0");
            AppendOptional(builder, inv, "threads", v.Threads, "0");
            AppendOptional(builder, inv, "processHandles", v.ProcessHandles, "0");
            AppendOptional(builder, inv, "iconProcessCount", v.IconProcessCount, "0");
            AppendOptional(builder, inv, "iconPathCount", v.IconPathCount, "0");
            AppendOptional(builder, inv, "layerTextureKb", v.LayerTextureKb, "0");
            AppendOptional(builder, inv, "cacheTextureKb", v.CacheTextureKb, "0");
            if (!string.IsNullOrEmpty(v.Backend))
            {
                builder.Append(inv, $", \"backend\": \"{JsonEscape(v.Backend)}\"");
            }

            builder.Append("}");
            builder.Append(i + 1 < results.Count ? ",\n" : "\n");
        }

        builder.Append("  ],\n");
        builder.Append(inv, $"  \"coldWindowReadyMs\": {coldWindowReadyMs:0.00},\n");
        builder.Append(inv, $"  \"warmWindowReadyAvgMs\": {warmAverageMs:0.00},\n");
        builder.Append(inv, $"  \"warmWindowReadyP95Ms\": {warmP95Ms:0.00}\n");
        builder.Append("}\n");
        return builder.ToString();
    }

    private static void AppendOptional(StringBuilder builder, CultureInfo inv, string name, double? value, string format)
    {
        if (value is { } v)
        {
            builder.Append(inv, $", \"{name}\": {v.ToString(format, inv)}");
        }
    }

    private static string JsonEscape(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);

    private static string? ParseString(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private static int ParseInt(string[] args, string name, int fallback, int min, int max)
    {
        string? value = ParseString(args, name);
        return value is not null
            && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            && parsed >= min
            && parsed <= max
            ? parsed
            : fallback;
    }
}
