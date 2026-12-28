using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;

namespace WinTask.StartupProbe;

/// <summary>Values emitted by the application's <c>--probe-output</c> report.</summary>
public sealed record ProbeReportValues(
    double MainToReadyMs,
    double UiTickP95Ms,
    double UiTickCount,
    double SnapshotP95Ms,
    double WorkingSetMb,
    double PrivateMb)
{
    public double? PrivateWorkingSetMb { get; init; }

    public double? PeakWorkingSetMb { get; init; }

    public double? PeakPagefileMb { get; init; }

    public double? SharedCommitMb { get; init; }

    public bool? ProbeForcedGc { get; init; }

    public double? WorkerThreadGroup { get; init; }

    public double? SourceThreadGroup { get; init; }

    public double? MetadataCacheCount { get; init; }

    public double? IconSourceCount { get; init; }

    public double? GcLohMb { get; init; }

    public double? GcPauseTotalMs { get; init; }

    public double? GcAllocRateMbPerSec { get; init; }

    public double? GcAllocatedTotalMb { get; init; }

    public double? GdiHandles { get; init; }

    public double? UserHandles { get; init; }

    public double? Threads { get; init; }

    public double? ProcessHandles { get; init; }

    public double? IconProcessCount { get; init; }

    public double? IconPathCount { get; init; }

    public double? LayerTextureKb { get; init; }

    public double? CacheTextureKb { get; init; }

    public string? Backend { get; init; }
}

public readonly record struct ProbeReportParseResult(bool Success, ProbeReportValues? Values, string Error);

/// <summary>
/// Strict parser for the probe report: missing fields, non-finite numbers and truncated output
/// are failures instead of silently defaulting to zero.
/// </summary>
public static class ProbeReport
{
    public static IReadOnlyList<string> RequiredFields { get; } =
    [
        "mainToReadyMs",
        "uiTickP95Ms",
        "uiTickCount",
        "snapshotP95Ms",
        "workingSetMb",
        "privateMb",
    ];

    public static ProbeReportParseResult Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Fail("探针输出为空");
        }

        if (!text.EndsWith('\n'))
        {
            return Fail("探针输出不完整（缺少结尾换行）");
        }

        var values = new Dictionary<string, double>(StringComparer.Ordinal);
        var textValues = new Dictionary<string, string>(StringComparer.Ordinal);
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length - 1; i++)
        {
            string line = lines[i].TrimEnd('\r');
            if (line.Length == 0)
            {
                continue;
            }

            int equals = line.IndexOf('=');
            if (equals <= 0 || equals == line.Length - 1)
            {
                return Fail("探针输出包含不完整行: " + line);
            }

            string key = line[..equals];
            string raw = line[(equals + 1)..];
            if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double numeric))
            {
                values[key] = numeric;
            }
            else
            {
                textValues[key] = raw;
            }
        }

        foreach (string field in RequiredFields)
        {
            if (!values.TryGetValue(field, out double value))
            {
                return Fail("探针输出缺少必要字段或字段不是数值: " + field);
            }

            if (!double.IsFinite(value) || value < 0)
            {
                return Fail("探针输出字段不是有限非负数: " + field);
            }
        }

        return new ProbeReportParseResult(
            true,
            new ProbeReportValues(
                values["mainToReadyMs"],
                values["uiTickP95Ms"],
                values["uiTickCount"],
                values["snapshotP95Ms"],
                values["workingSetMb"],
                values["privateMb"])
            {
                PrivateWorkingSetMb = Optional(values, "privateWorkingSetMb"),
                PeakWorkingSetMb = Optional(values, "peakWorkingSetMb"),
                PeakPagefileMb = Optional(values, "peakPagefileMb"),
                SharedCommitMb = Optional(values, "sharedCommitMb"),
                ProbeForcedGc = textValues.TryGetValue("probeForcedGc", out string? forcedGc)
                    && bool.TryParse(forcedGc, out bool parsedForcedGc)
                    ? parsedForcedGc
                    : null,
                WorkerThreadGroup = Optional(values, "threadGroup.worker"),
                SourceThreadGroup = Optional(values, "threadGroup.source"),
                MetadataCacheCount = Optional(values, "metadataCacheCount"),
                IconSourceCount = Optional(values, "iconSourceCount"),
                GcLohMb = Optional(values, "gcLohMb"),
                GcPauseTotalMs = Optional(values, "gcPauseTotalMs"),
                GcAllocRateMbPerSec = Optional(values, "gcAllocRateMbPerSec"),
                GcAllocatedTotalMb = Optional(values, "gcAllocatedMb"),
                GdiHandles = Optional(values, "gdiHandles"),
                UserHandles = Optional(values, "userHandles"),
                Threads = Optional(values, "threads"),
                ProcessHandles = Optional(values, "processHandles"),
                IconProcessCount = Optional(values, "iconProcessCount"),
                IconPathCount = Optional(values, "iconPathCount"),
                LayerTextureKb = Optional(values, "layerTextureKb"),
                CacheTextureKb = Optional(values, "cacheTextureKb"),
                Backend = textValues.TryGetValue("backend", out string? backend) ? backend : null,
            },
            string.Empty);
    }

    private static double? Optional(Dictionary<string, double> values, string key) =>
        values.TryGetValue(key, out double value) && double.IsFinite(value) ? value : null;

    private static ProbeReportParseResult Fail(string error) => new(false, null, error);
}

public interface IProbeProcess : IDisposable
{
    bool HasExited { get; }

    IntPtr MainWindowHandle { get; }

    string MainWindowTitle { get; }

    int ExitCode { get; }

    long WorkingSetBytes { get; }

    long PrivateBytes { get; }

    void Refresh();

    bool WaitForInputIdle(int milliseconds);

    bool WaitForExit(int milliseconds);

    void Kill(bool entireProcessTree);
}

internal sealed class RealProbeProcess : IProbeProcess
{
    private readonly Process _process;
    private bool _disposed;

    public RealProbeProcess(Process process)
    {
        _process = process;
    }

    public bool HasExited => _process.HasExited;

    public IntPtr MainWindowHandle => _process.MainWindowHandle;

    public string MainWindowTitle => _process.MainWindowTitle;

    public int ExitCode => _process.ExitCode;

    public long WorkingSetBytes => _process.WorkingSet64;

    public long PrivateBytes => _process.PrivateMemorySize64;

    public void Refresh() => _process.Refresh();

    public bool WaitForInputIdle(int milliseconds) => _process.WaitForInputIdle(milliseconds);

    public bool WaitForExit(int milliseconds) => _process.WaitForExit(milliseconds);

    public void Kill(bool entireProcessTree) => _process.Kill(entireProcessTree);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _process.Dispose();
    }
}

/// <summary>One external sample of the child process captured by the startup probe.</summary>
public sealed record ExternalMemorySample(
    long TimestampUnixMs,
    double ElapsedMs,
    double WorkingSetMb,
    double PrivateMb);

/// <summary>Result of one probe launch; <see cref="Error"/> is non-null on any failure path.</summary>
public sealed record ProbeRunResult(
    int Run,
    double WindowReadyMs,
    double InputIdleMs,
    ProbeReportValues? Values,
    string? Error)
{
    public bool Success => Error is null && Values is not null;

    public double ExternalPeakWorkingSetMb { get; init; }

    public double ExternalPeakPrivateMb { get; init; }

    public int ExternalSampleCount { get; init; }

    public IReadOnlyList<ExternalMemorySample> ExternalSamples { get; init; } = [];
}

/// <summary>
/// Launches the target executable and validates its probe report. All failure paths terminate the
/// child process, remove the temporary report and return a non-zero exit to the caller.
/// </summary>
public static class StartupProbeRunner
{
    private const int InputIdleTimeoutMs = 5000;
    private const int ExitGraceSeconds = 18;
    private const double EarlyExitToleranceMs = 500;

    public static ProbeRunResult RunOnce(
        string exe,
        string[] appArgTokens,
        int probeSeconds,
        int run,
        int windowTimeoutMs = 30000,
        Func<ProcessStartInfo, IProbeProcess?>? processFactory = null,
        int sampleIntervalMs = 0)
    {
        string probeFile = Path.Combine(
            Path.GetTempPath(),
            "wintask-probe-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + "-" + run.ToString(CultureInfo.InvariantCulture) + ".txt");
        var sw = Stopwatch.StartNew();
        IProbeProcess? process = null;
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

            if (processFactory is null)
            {
                Process? started = Process.Start(startInfo);
                if (started is not null)
                {
                    process = new RealProbeProcess(started);
                }
            }
            else
            {
                process = processFactory(startInfo);
            }

            if (process is null)
            {
                return Fail(run, 0, 0, "无法启动目标进程");
            }

            double windowReadyMs = 0;
            double inputIdleMs = 0;
            while (sw.Elapsed.TotalMilliseconds < windowTimeoutMs)
            {
                if (process.HasExited)
                {
                    return Fail(run, 0, 0, $"进程提前退出（退出码 {SafeExitCode(process)}），窗口未出现");
                }

                process.Refresh();
                if (process.MainWindowHandle != IntPtr.Zero && process.MainWindowTitle.Length > 0)
                {
                    windowReadyMs = sw.Elapsed.TotalMilliseconds;
                    try
                    {
                        if (process.WaitForInputIdle(InputIdleTimeoutMs))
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
                Terminate(process);
                return Fail(run, 0, 0, $"窗口未在 {windowTimeoutMs} ms 内出现");
            }

            double sinceWindowReadyMs = sw.Elapsed.TotalMilliseconds - windowReadyMs;
            double remainingMs = (probeSeconds * 1000.0) - sinceWindowReadyMs;
            int waitMs = (int)Math.Clamp(remainingMs + (ExitGraceSeconds * 1000.0), 0, int.MaxValue);
            var externalSamples = new List<ExternalMemorySample>();
            double externalPeakWorkingSetMb = 0;
            double externalPeakPrivateMb = 0;
            if (sampleIntervalMs > 0)
            {
                int intervalMs = Math.Clamp(sampleIntervalMs, 50, 60_000);
                long deadlineMs = sw.ElapsedMilliseconds + waitMs;
                double nextSampleMs = sw.Elapsed.TotalMilliseconds;
                bool exited = false;
                while (sw.ElapsedMilliseconds < deadlineMs)
                {
                    if (process.HasExited)
                    {
                        exited = true;
                        break;
                    }

                    double nowMs = sw.Elapsed.TotalMilliseconds;
                    if (nowMs >= nextSampleMs)
                    {
                        try
                        {
                            process.Refresh();
                            if (!process.HasExited)
                            {
                                double ws = Math.Max(0L, process.WorkingSetBytes) / 1048576d;
                                double priv = Math.Max(0L, process.PrivateBytes) / 1048576d;
                                if (ws > externalPeakWorkingSetMb)
                                {
                                    externalPeakWorkingSetMb = ws;
                                }

                                if (priv > externalPeakPrivateMb)
                                {
                                    externalPeakPrivateMb = priv;
                                }

                                externalSamples.Add(new ExternalMemorySample(
                                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                                    nowMs - windowReadyMs,
                                    ws,
                                    priv));
                            }
                        }
                        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
                        {
                        }

                        nextSampleMs = nowMs + intervalMs;
                    }

                    int remainingToDeadline = (int)Math.Clamp(deadlineMs - sw.ElapsedMilliseconds, 1, int.MaxValue);
                    int slice = Math.Min(remainingToDeadline, Math.Min(intervalMs, 100));
                    if (process.WaitForExit(slice))
                    {
                        exited = true;
                        break;
                    }
                }

                if (!exited)
                {
                    Terminate(process);
                    return Fail(run, windowReadyMs, inputIdleMs, "等待进程退出超时（探针未在时限内完成）");
                }
            }
            else if (!process.WaitForExit(waitMs))
            {
                Terminate(process);
                return Fail(run, windowReadyMs, inputIdleMs, "等待进程退出超时（探针未在时限内完成）");
            }

            int exitCode = SafeExitCode(process);
            if (exitCode != 0)
            {
                return Fail(run, windowReadyMs, inputIdleMs, $"进程退出码非 0（{exitCode}）");
            }

            double uptimeAfterReadyMs = sw.Elapsed.TotalMilliseconds - windowReadyMs;
            if (uptimeAfterReadyMs < (probeSeconds * 1000.0) - EarlyExitToleranceMs)
            {
                return Fail(
                    run,
                    windowReadyMs,
                    inputIdleMs,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"进程提前退出（窗口就绪后仅运行 {uptimeAfterReadyMs:0} ms，少于探针时长 {probeSeconds} s）"));
            }

            if (!File.Exists(probeFile))
            {
                return Fail(run, windowReadyMs, inputIdleMs, "探针输出文件缺失");
            }

            string text;
            try
            {
                text = File.ReadAllText(probeFile);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Fail(run, windowReadyMs, inputIdleMs, "无法读取探针输出文件: " + ex.Message);
            }

            ProbeReportParseResult parsed = ProbeReport.Parse(text);
            if (!parsed.Success || parsed.Values is null)
            {
                return Fail(run, windowReadyMs, inputIdleMs, "探针输出无效: " + parsed.Error);
            }

            return new ProbeRunResult(run, windowReadyMs, inputIdleMs, parsed.Values, null)
            {
                ExternalPeakWorkingSetMb = externalPeakWorkingSetMb,
                ExternalPeakPrivateMb = externalPeakPrivateMb,
                ExternalSampleCount = externalSamples.Count,
                ExternalSamples = externalSamples,
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Win32Exception)
        {
            if (process is not null)
            {
                Terminate(process);
            }

            return Fail(run, 0, 0, "探针运行异常: " + ex.Message);
        }
        finally
        {
            process?.Dispose();
            try
            {
                if (File.Exists(probeFile))
                {
                    File.Delete(probeFile);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static ProbeRunResult Fail(int run, double windowReadyMs, double inputIdleMs, string error) =>
        new(run, windowReadyMs, inputIdleMs, null, error);

    private static int SafeExitCode(IProbeProcess process)
    {
        try
        {
            return process.ExitCode;
        }
        catch (InvalidOperationException)
        {
            return -1;
        }
    }

    private static void Terminate(IProbeProcess process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
        }

        try
        {
            if (!process.HasExited)
            {
                process.WaitForExit(5000);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
        }
    }
}
