using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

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
        string appArgs = ParseString(args, "--app-args") ?? "--software";
        string? outPath = ParseString(args, "--out");

        if (!File.Exists(exe))
        {
            Console.Error.WriteLine("WinTask executable not found: " + Path.GetFullPath(exe));
            return 2;
        }

        string[] appArgTokens = appArgs.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var results = new List<RunResult>(runs);
        for (int run = 1; run <= runs; run++)
        {
            RunResult? result = RunOnce(exe, appArgTokens, probeSeconds, run);
            if (result is null)
            {
                Console.Error.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Run {run} failed: window did not appear"));
                return 1;
            }

            results.Add(result);
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"run {run}: windowReady={result.WindowReadyMs:0.0}ms inputIdle={result.InputIdleMs:0.0}ms mainToReady={result.MainToReadyMs:0.0}ms uiTickP95={result.UiTickP95Ms:0.00}ms ws={result.WorkingSetMb:0.0}MB"));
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

    private static RunResult? RunOnce(string exe, string[] appArgTokens, int probeSeconds, int run)
    {
        string probeFile = Path.Combine(Path.GetTempPath(), "wintask-probe-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + "-" + run.ToString(CultureInfo.InvariantCulture) + ".txt");
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = false,
            };
            foreach (string token in appArgTokens)
            {
                startInfo.ArgumentList.Add(token);
            }

            startInfo.ArgumentList.Add("--probe-output");
            startInfo.ArgumentList.Add(probeFile);
            startInfo.ArgumentList.Add("--probe-seconds");
            startInfo.ArgumentList.Add(probeSeconds.ToString(CultureInfo.InvariantCulture));

            var sw = new Stopwatch();
            sw.Restart();
            using Process? process = Process.Start(startInfo);
            if (process is null)
            {
                return null;
            }

            double windowReadyMs = 0;
            double inputIdleMs = 0;
            while (sw.Elapsed.TotalSeconds < 30)
            {
                if (process.HasExited)
                {
                    break;
                }

                process.Refresh();
                if (process.MainWindowHandle != IntPtr.Zero && process.MainWindowTitle.Length > 0)
                {
                    windowReadyMs = sw.Elapsed.TotalMilliseconds;
                    try
                    {
                        if (process.WaitForInputIdle(5000))
                        {
                            inputIdleMs = sw.Elapsed.TotalMilliseconds;
                        }
                        else
                        {
                            inputIdleMs = windowReadyMs;
                        }
                    }
                    catch (InvalidOperationException)
                    {
                        inputIdleMs = windowReadyMs;
                    }

                    break;
                }

                Thread.Sleep(5);
            }

            if (windowReadyMs <= 0)
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }
                }
                catch (InvalidOperationException)
                {
                }

                return null;
            }

            if (!process.WaitForExit((probeSeconds + 18) * 1000))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }
            }

            var values = new Dictionary<string, double>(StringComparer.Ordinal);
            if (File.Exists(probeFile))
            {
                foreach (string line in File.ReadAllLines(probeFile))
                {
                    int equals = line.IndexOf('=');
                    if (equals <= 0)
                    {
                        continue;
                    }

                    if (double.TryParse(line[(equals + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
                    {
                        values[line[..equals]] = value;
                    }
                }
            }

            return new RunResult(
                run,
                windowReadyMs,
                inputIdleMs,
                values.GetValueOrDefault("mainToReadyMs"),
                values.GetValueOrDefault("uiTickP95Ms"),
                values.GetValueOrDefault("uiTickCount"),
                values.GetValueOrDefault("snapshotP95Ms"),
                values.GetValueOrDefault("workingSetMb"),
                values.GetValueOrDefault("privateMb"));
        }
        finally
        {
            try
            {
                if (File.Exists(probeFile))
                {
                    File.Delete(probeFile);
                }
            }
            catch (IOException)
            {
            }
        }
    }

    private static string BuildJson(
        string exe,
        string appArgs,
        List<RunResult> results,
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
            RunResult r = results[i];
            builder.Append(inv, $"    {{\"run\": {r.Run}, \"windowReadyMs\": {r.WindowReadyMs:0.00}, \"inputIdleMs\": {r.InputIdleMs:0.00}, \"mainToReadyMs\": {r.MainToReadyMs:0.00}, \"uiTickP95Ms\": {r.UiTickP95Ms:0.00}, \"uiTickCount\": {(int)r.UiTickCount}, \"snapshotP95Ms\": {r.SnapshotP95Ms:0.00}, \"workingSetMb\": {r.WorkingSetMb:0.0}, \"privateMb\": {r.PrivateMb:0.0}}}");
            builder.Append(i + 1 < results.Count ? ",\n" : "\n");
        }

        builder.Append("  ],\n");
        builder.Append(inv, $"  \"coldWindowReadyMs\": {coldWindowReadyMs:0.00},\n");
        builder.Append(inv, $"  \"warmWindowReadyAvgMs\": {warmAverageMs:0.00},\n");
        builder.Append(inv, $"  \"warmWindowReadyP95Ms\": {warmP95Ms:0.00}\n");
        builder.Append("}\n");
        return builder.ToString();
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

    private sealed record RunResult(
        int Run,
        double WindowReadyMs,
        double InputIdleMs,
        double MainToReadyMs,
        double UiTickP95Ms,
        double UiTickCount,
        double SnapshotP95Ms,
        double WorkingSetMb,
        double PrivateMb);
}
