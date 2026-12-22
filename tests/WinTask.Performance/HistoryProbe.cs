using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using WinTask.Domain;
using WinTask.Engine;
using WinTask.Storage;

namespace WinTask.Performance;

/// <summary>
/// History black-box probe (0.3-013): hot-ring query latency, 7-day store query latency,
/// writer footprint and WAL/database size for a typical synthetic dataset.
/// </summary>
internal static class HistoryProbe
{
    public static string Run(string? outPath)
    {
        var hot = new HotHistoryRing();
        long baseTs = 1_800_000_000_000;
        for (int i = 0; i < 650; i++)
        {
            long ts = baseTs + i * 1000L;
            var samples = new HistoryProcessSample[40];
            for (int p = 0; p < samples.Length; p++)
            {
                samples[p] = new HistoryProcessSample(ts, new ProcessKey((uint)(p + 1), 1000 + p), "proc" + p.ToString(CultureInfo.InvariantCulture), p * 2.5, 1024 * 1024 * (p + 1), 0, 0, 0, null);
            }

            hot.Record(new HistoryFramePoint(ts, 30, 50, 8000, 16000, 10, 2, 0, 1000, 2000, 5, 80), samples);
        }

        double hotFrameAvg = MeasureAverage(() => hot.QueryFrames(baseTs + 50_000L, baseTs + 650_000L), 500, out double hotFrameMax);
        double hotProcAvg = MeasureAverage(() => hot.QueryProcesses(baseTs + 50_000L, baseTs + 650_000L, 20), 500, out double hotProcMax);

        string directory = Path.Combine(Path.GetTempPath(), "WinTaskHistoryProbe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string dbPath = Path.Combine(directory, "history.sqlite");
        long writeMs;
        long queryFramesMs;
        long queryProcessesMs;
        long queryEventsMs;
        long sizeBytes;
        long privateDelta;
        int frameCount;
        try
        {
            Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(dbPath);
            if (!opened.IsSuccess)
            {
                throw new InvalidOperationException(opened.Error?.Message);
            }

            using var process = Process.GetCurrentProcess();
            long privateBefore = process.PrivateMemorySize64;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long gcBefore = GC.GetTotalMemory(true);
            var sw = Stopwatch.StartNew();
            const int framesPerDay = 17_280; // 5 s frames
            const int days = 7;
            var samples = new HistoryProcessSample[20];
            for (int day = 0; day < days; day++)
            {
                for (int i = 0; i < framesPerDay; i++)
                {
                    long ts = baseTs + ((long)day * framesPerDay + i) * 5000L;
                    var frame = new HistoryFramePoint(ts, 25 + (i % 40), 45 + (i % 20), 7_000_000, 16_000_000, 12 + (i % 30), 2 + (i % 5), 0.5, 1_000_000, 500_000, 5 + (i % 20), 80);
                    if (day == days - 1)
                    {
                        for (int p = 0; p < samples.Length; p++)
                        {
                            samples[p] = new HistoryProcessSample(ts, new ProcessKey((uint)(p + 1), 1000 + p), "proc" + p.ToString(CultureInfo.InvariantCulture), p * 1.5, 1024L * 1024 * (p + 1), 1000, 0.5, 0, ProcessPowerLevel.Medium);
                        }

                        opened.Value.TryEnqueue(new HistoryWriteBatch(frame, (HistoryProcessSample[])samples.Clone()));
                    }
                    else
                    {
                        opened.Value.TryEnqueue(new HistoryWriteBatch(Frame: frame));
                    }

                    if (i % 2000 == 0)
                    {
                        opened.Value.FlushAsync().AsTask().GetAwaiter().GetResult();
                    }
                }
            }

            opened.Value.FlushAsync().AsTask().GetAwaiter().GetResult();
            sw.Stop();
            writeMs = sw.ElapsedMilliseconds;
            long privateAfter = process.PrivateMemorySize64;
            privateDelta = privateAfter - privateBefore;
            long gcAfter = GC.GetTotalMemory(true);

            long end = baseTs + ((long)days * framesPerDay * 5000L);
            sw.Restart();
            var framesResult = opened.Value.QueryFramesAsync(new HistoryFrameQuery(end - (7 * 86_400_000L), end, 600)).AsTask().GetAwaiter().GetResult();
            sw.Stop();
            queryFramesMs = sw.ElapsedMilliseconds;
            frameCount = framesResult.IsSuccess ? framesResult.Value.Count : 0;

            sw.Restart();
            var processesResult = opened.Value.QueryProcessesAsync(new HistoryProcessQuery(end - 86_400_000L, end, 20)).AsTask().GetAwaiter().GetResult();
            sw.Stop();
            queryProcessesMs = sw.ElapsedMilliseconds;

            sw.Restart();
            var eventsResult = opened.Value.QueryEventsAsync(new HistoryEventQuery(end - (7 * 86_400_000L), end, 500)).AsTask().GetAwaiter().GetResult();
            sw.Stop();
            queryEventsMs = sw.ElapsedMilliseconds;

            Result<HistoryStatus> status = opened.Value.GetStatusAsync().AsTask().GetAwaiter().GetResult();
            sizeBytes = status.IsSuccess ? status.Value.SizeBytes : 0;
            opened.Value.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        finally
        {
            try
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
            catch (IOException)
            {
                // Best-effort cleanup.
            }
        }

        var report = new HistoryProbeReport(
            DateTimeOffset.UtcNow,
            hotFrameAvg,
            hotFrameMax,
            hotProcAvg,
            hotProcMax,
            writeMs,
            frameCount,
            queryFramesMs,
            queryProcessesMs,
            queryEventsMs,
            sizeBytes,
            privateDelta);
        string json = JsonSerializer.Serialize(report, HistoryProbeJsonContext.Default.HistoryProbeReport);
        if (!string.IsNullOrWhiteSpace(outPath))
        {
            string? outputDirectory = Path.GetDirectoryName(Path.GetFullPath(outPath));
            if (!string.IsNullOrEmpty(outputDirectory))
            {
                Directory.CreateDirectory(outputDirectory);
            }

            File.WriteAllText(outPath, json);
        }

        return json;
    }

    private static double MeasureAverage<T>(Func<T> action, int iterations, out double maxMs)
    {
        for (int i = 0; i < 20; i++)
        {
            _ = action();
        }

        double total = 0;
        maxMs = 0;
        var sw = new Stopwatch();
        for (int i = 0; i < iterations; i++)
        {
            sw.Restart();
            _ = action();
            sw.Stop();
            double ms = sw.Elapsed.TotalMilliseconds;
            total += ms;
            if (ms > maxMs)
            {
                maxMs = ms;
            }
        }

        return total / iterations;
    }
}

internal sealed record HistoryProbeReport(
    DateTimeOffset Timestamp,
    double HotFrameQueryAverageMs,
    double HotFrameQueryMaxMs,
    double HotProcessQueryAverageMs,
    double HotProcessQueryMaxMs,
    long WriteMs,
    int SevenDayFramePoints,
    long SevenDayFrameQueryMs,
    long OneDayProcessQueryMs,
    long SevenDayEventQueryMs,
    long DatabaseSizeBytes,
    long PrivateBytesDelta);

[JsonSerializable(typeof(HistoryProbeReport))]
internal sealed partial class HistoryProbeJsonContext : JsonSerializerContext
{
}
