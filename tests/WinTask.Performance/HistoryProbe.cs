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
/// writer footprint and WAL/database size for a deterministic synthetic dataset. Enqueue,
/// flush, drop and final row counts are validated so a degraded run never emits a success report.
/// </summary>
internal static class HistoryProbe
{
    private const long BaseTimestampMs = 1_800_000_000_000;
    private const int FramesPerDay = 17_280; // 5 s frames
    private const int Days = 7;
    private const int ProcessCount = 20;
    private const int QueueCapacity = 2048;
    private const int FlushEvery = 1024;

    public static string Run(string? outPath)
    {
        var hot = new HotHistoryRing();
        for (int i = 0; i < 650; i++)
        {
            long ts = BaseTimestampMs + i * 1000L;
            var samples = new HistoryProcessSample[40];
            for (int p = 0; p < samples.Length; p++)
            {
                samples[p] = new HistoryProcessSample(ts, new ProcessKey((uint)(p + 1), 1000 + p), "proc" + p.ToString(CultureInfo.InvariantCulture), p * 2.5, 1024 * 1024 * (p + 1), 0, 0, 0, null);
            }

            hot.Record(new HistoryFramePoint(ts, 30, 50, 8000, 16000, 10, 2, 0, 1000, 2000, 5, 80), samples);
        }

        double hotFrameAvg = MeasureAverage(() => hot.QueryFrames(BaseTimestampMs + 50_000L, BaseTimestampMs + 650_000L), 500, out double hotFrameMax);
        double hotProcAvg = MeasureAverage(() => hot.QueryProcesses(BaseTimestampMs + 50_000L, BaseTimestampMs + 650_000L, 20), 500, out double hotProcMax);

        string directory = Path.Combine(Path.GetTempPath(), "WinTaskHistoryProbe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string dbPath = Path.Combine(directory, "history.sqlite");
        long writeMs;
        long queryFramesMs;
        long queryProcessesMs;
        long queryEventsMs;
        long sizeBytes;
        long privateDelta;
        long workingSetDelta;
        int frameCount;
        int processSampleCount;
        int eventCount;
        long droppedWrites;
        long failedWrites;
        ResourceSnapshot resources;
        try
        {
            Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(dbPath, QueueCapacity);
            if (!opened.IsSuccess || opened.Value is null)
            {
                throw new InvalidOperationException(opened.Error?.Message ?? "无法打开历史存储");
            }

            using var process = Process.GetCurrentProcess();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            process.Refresh();
            long probeAllocatedBefore = GC.GetTotalAllocatedBytes(true);
            long probeStarted = Stopwatch.GetTimestamp();
            long privateBefore = process.PrivateMemorySize64;
            long workingSetBefore = process.WorkingSet64;
            var sw = Stopwatch.StartNew();
            int expectedFrames = Days * FramesPerDay;
            int expectedSamples = FramesPerDay * ProcessCount;
            int pendingFlush = 0;
            for (int day = 0; day < Days; day++)
            {
                for (int i = 0; i < FramesPerDay; i++)
                {
                    long ts = BaseTimestampMs + ((long)day * FramesPerDay + i) * 5000L;
                    var frame = new HistoryFramePoint(ts, 25 + (i % 40), 45 + (i % 20), 7_000_000, 16_000_000, 12 + (i % 30), 2 + (i % 5), 0.5, 1_000_000, 500_000, 5 + (i % 20), 80);
                    HistoryWriteBatch batch;
                    if (day == Days - 1)
                    {
                        // Each batch owns an independent sample snapshot so later batches never
                        // mutate data already enqueued for the writer.
                        var samples = new HistoryProcessSample[ProcessCount];
                        for (int p = 0; p < samples.Length; p++)
                        {
                            samples[p] = new HistoryProcessSample(ts, new ProcessKey((uint)(p + 1), 1000 + p), "proc" + p.ToString(CultureInfo.InvariantCulture), p * 1.5, 1024L * 1024 * (p + 1), 1000, 0.5, 0, ProcessPowerLevel.Medium);
                        }

                        batch = new HistoryWriteBatch(frame, samples);
                    }
                    else
                    {
                        batch = new HistoryWriteBatch(Frame: frame);
                    }

                    if (!opened.Value.TryEnqueue(batch))
                    {
                        throw new InvalidOperationException(string.Create(
                            CultureInfo.InvariantCulture,
                            $"TryEnqueue 拒绝批次（第 {day} 天第 {i} 帧）；队列容量或关闭状态异常"));
                    }

                    pendingFlush++;
                    if (pendingFlush >= FlushEvery || i == FramesPerDay - 1)
                    {
                        FlushChecked(opened.Value);
                        pendingFlush = 0;
                        if (opened.Value.DroppedWrites != 0)
                        {
                            throw new InvalidOperationException(string.Create(
                                CultureInfo.InvariantCulture,
                                $"写入队列发生丢弃：droppedWrites={opened.Value.DroppedWrites}"));
                        }
                    }
                }
            }

            sw.Stop();
            writeMs = sw.ElapsedMilliseconds;
            process.Refresh();
            privateDelta = process.PrivateMemorySize64 - privateBefore;
            workingSetDelta = process.WorkingSet64 - workingSetBefore;

            long end = BaseTimestampMs + ((long)Days * FramesPerDay * 5000L);
            sw.Restart();
            var framesResult = opened.Value.QueryFramesAsync(new HistoryFrameQuery(end - (7 * 86_400_000L), end, 600)).AsTask().GetAwaiter().GetResult();
            sw.Stop();
            queryFramesMs = sw.ElapsedMilliseconds;
            if (!framesResult.IsSuccess)
            {
                throw new InvalidOperationException(framesResult.Error?.Message ?? "QueryFrames 失败");
            }

            frameCount = framesResult.Value.Count;

            sw.Restart();
            var processesResult = opened.Value.QueryProcessesAsync(new HistoryProcessQuery(end - 86_400_000L, end, 20)).AsTask().GetAwaiter().GetResult();
            sw.Stop();
            queryProcessesMs = sw.ElapsedMilliseconds;
            if (!processesResult.IsSuccess)
            {
                throw new InvalidOperationException(processesResult.Error?.Message ?? "QueryProcesses 失败");
            }

            sw.Restart();
            var eventsResult = opened.Value.QueryEventsAsync(new HistoryEventQuery(end - (7 * 86_400_000L), end, 500)).AsTask().GetAwaiter().GetResult();
            sw.Stop();
            queryEventsMs = sw.ElapsedMilliseconds;
            if (!eventsResult.IsSuccess)
            {
                throw new InvalidOperationException(eventsResult.Error?.Message ?? "QueryEvents 失败");
            }

            eventCount = eventsResult.Value.Count;
            Result<HistoryStatus> status = opened.Value.GetStatusAsync().AsTask().GetAwaiter().GetResult();
            if (!status.IsSuccess || status.Value is null)
            {
                throw new InvalidOperationException(status.Error?.Message ?? "GetStatus 失败");
            }

            sizeBytes = status.Value.SizeBytes;
            processSampleCount = status.Value.SampleCount;
            droppedWrites = status.Value.DroppedWrites;
            failedWrites = status.Value.FailedWrites;
            if (status.Value.FrameCount != expectedFrames)
            {
                throw new InvalidOperationException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"帧计数不一致：写入 {expectedFrames}，数据库 {status.Value.FrameCount}"));
            }

            if (status.Value.SampleCount != expectedSamples)
            {
                throw new InvalidOperationException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"进程样本计数不一致：写入 {expectedSamples}，数据库 {status.Value.SampleCount}"));
            }

            if (droppedWrites != 0 || failedWrites != 0)
            {
                throw new InvalidOperationException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"写入状态异常：dropped={droppedWrites} failed={failedWrites}"));
            }

            resources = ResourceCollector.Capture(
                process,
                probeAllocatedBefore,
                Stopwatch.GetElapsedTime(probeStarted).TotalSeconds,
                notes: "history 7-day dataset + queries");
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
            BaseTimestampMs,
            FramesPerDay,
            Days,
            ProcessCount,
            hotFrameAvg,
            hotFrameMax,
            hotProcAvg,
            hotProcMax,
            writeMs,
            frameCount,
            processSampleCount,
            eventCount,
            queryFramesMs,
            queryProcessesMs,
            queryEventsMs,
            sizeBytes,
            privateDelta,
            workingSetDelta,
            droppedWrites,
            failedWrites,
            resources);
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

    private static void FlushChecked(SqliteHistoryStore store)
    {
        Result<bool> flushed = store.FlushAsync().AsTask().GetAwaiter().GetResult();
        if (!flushed.IsSuccess || !flushed.Value)
        {
            throw new InvalidOperationException(flushed.Error?.Message ?? "FlushAsync 未成功");
        }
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
    long BaseTimestampMs,
    int FramesPerDay,
    int Days,
    int ProcessCount,
    double HotFrameQueryAverageMs,
    double HotFrameQueryMaxMs,
    double HotProcessQueryAverageMs,
    double HotProcessQueryMaxMs,
    long WriteMs,
    int SevenDayFramePoints,
    int SevenDayProcessSamples,
    int SevenDayEvents,
    long SevenDayFrameQueryMs,
    long OneDayProcessQueryMs,
    long SevenDayEventQueryMs,
    long DatabaseSizeBytes,
    long PrivateBytesDelta,
    long WorkingSetBytesDelta,
    long DroppedWrites,
    long FailedWrites,
    ResourceSnapshot Resources);

[JsonSerializable(typeof(HistoryProbeReport))]
internal sealed partial class HistoryProbeJsonContext : JsonSerializerContext
{
}
