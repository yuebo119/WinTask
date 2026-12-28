using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using WinTask.Domain;
using WinTask.Storage;

namespace WinTask.Engine.Tests;

public sealed class HistoryStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "WinTaskHistoryTests-" + Guid.NewGuid().ToString("N"));

    public HistoryStoreTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_directory))
            {
                foreach (string file in Directory.GetFiles(_directory, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(_directory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort temp cleanup.
        }
    }

    private string DbPath => Path.Combine(_directory, "history.sqlite");

    private static ProcessKey Key(uint pid, long start = 10_000) => new(pid, start);

    private static HistoryWriteBatch Batch(long ts, uint pid, string name, double? cpu, long? memory, double? net = null)
    {
        HistoryFramePoint frame = new(ts, cpu ?? null, 40, 8_000, 16_000, 12, 4, 0.5, 1000, 2000, 5, 80);
        HistoryProcessSample sample = new(ts, Key(pid), name, cpu, memory, 100, net, 1, ProcessPowerLevel.Medium);
        return new HistoryWriteBatch(frame, [sample]);
    }

    [Test]
    public async Task Store_writes_and_queries_frames_samples_lifecycle_and_events()
    {
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath);
        await Assert.That(opened.IsSuccess).IsTrue();
        await using SqliteHistoryStore store = opened.Value;
        long baseTs = 1_800_000_000_000;
        for (int i = 0; i < 6; i++)
        {
            long ts = baseTs + i * 5_000;
            var frame = new HistoryFramePoint(ts, i * 10, 50 + i, 8_000, 16_000, 20, 3, 1, 100, 200, 10, 90 - i);
            var sample = new HistoryProcessSample(ts, Key(1), "alpha", i * 5, 1000 + i, 10, 1.5, 2, ProcessPowerLevel.Low);
            var sample2 = new HistoryProcessSample(ts, Key(2), "beta", null, 500, null, null, null, null);
            await store.AppendAsync(new HistoryWriteBatch(frame, [sample, sample2]));
        }

        await store.AppendAsync(new HistoryWriteBatch(
            Lifecycle:
            [
                new HistoryProcessLifecycle(Key(1), "alpha", baseTs, baseTs + 20_000, 4, @"C:\alpha.exe", "alpha --password=secret", "USER", IsRedacted: true),
            ],
            Events: [new HistoryEvent(baseTs + 10_000, HistoryEventKind.CpuHigh, HistoryEventSeverity.Warning, "CPU 高", "持续高负载", 92.5, Key(1), "alpha")]));

        Result<IReadOnlyList<HistoryFramePoint>> frames = await store.QueryFramesAsync(new HistoryFrameQuery(baseTs, baseTs + 30_000, MaxPoints: 600));
        await Assert.That(frames.IsSuccess).IsTrue();
        await Assert.That(frames.Value.Count).IsEqualTo(6);
        await Assert.That(frames.Value[0].CpuPercent).IsEqualTo(0d);
        await Assert.That(frames.Value[0].CpuMin).IsEqualTo(0d);
        await Assert.That(frames.Value[5].CpuMax).IsEqualTo(50d);
        await Assert.That(frames.Value[0].ResolutionMinutes).IsEqualTo(0);

        Result<IReadOnlyList<HistoryProcessAggregate>> processes = await store.QueryProcessesAsync(new HistoryProcessQuery(baseTs, baseTs + 30_000, 10));
        await Assert.That(processes.IsSuccess).IsTrue();
        await Assert.That(processes.Value.Count).IsEqualTo(2);
        await Assert.That(processes.Value[0].Name).IsEqualTo("alpha");
        await Assert.That(processes.Value[0].AverageCpuPercent).IsEqualTo(12.5d);
        await Assert.That(processes.Value[0].PeakCpuPercent).IsEqualTo(25d);
        await Assert.That(processes.Value[0].SampleCount).IsEqualTo(6);
        await Assert.That(processes.Value[0].CpuTrendPercent!.Value).IsGreaterThan(0);
        await Assert.That(processes.Value[1].AverageCpuPercent).IsNull();

        Result<IReadOnlyList<HistoryProcessSample>> samples = await store.QueryProcessSamplesAsync(new HistoryProcessSamplesQuery(Key(1), baseTs, baseTs + 30_000));
        await Assert.That(samples.IsSuccess).IsTrue();
        await Assert.That(samples.Value.Count).IsEqualTo(6);
        await Assert.That(samples.Value[0].TimestampUnixMs).IsEqualTo(baseTs);

        Result<IReadOnlyList<HistoryProcessLifecycle>> lifecycle = await store.QueryLifecycleAsync(new HistoryLifecycleQuery(baseTs - 1000, baseTs + 30_000));
        await Assert.That(lifecycle.IsSuccess).IsTrue();
        await Assert.That(lifecycle.Value.Count).IsEqualTo(1);
        await Assert.That(lifecycle.Value[0].EndUnixMs).IsEqualTo(baseTs + 20_000);

        Result<IReadOnlyList<HistoryEvent>> events = await store.QueryEventsAsync(new HistoryEventQuery(baseTs, baseTs + 30_000));
        await Assert.That(events.IsSuccess).IsTrue();
        await Assert.That(events.Value.Count).IsEqualTo(1);
        await Assert.That(events.Value[0].TopProcessKey).IsEqualTo(Key(1));

        Result<HistoryStatus> status = await store.GetStatusAsync();
        await Assert.That(status.IsSuccess).IsTrue();
        await Assert.That(status.Value.FrameCount).IsEqualTo(6);
        await Assert.That(status.Value.EventCount).IsEqualTo(1);
    }

    [Test]
    public async Task Query_processes_returns_limited_top_rows_by_average_cpu_then_memory()
    {
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath);
        await Assert.That(opened.IsSuccess).IsTrue();
        await using SqliteHistoryStore store = opened.Value;
        long baseTs = 1_800_100_000_000;
        await store.AppendAsync(new HistoryWriteBatch(
            new HistoryFramePoint(baseTs, 20, 50, 8_000, 16_000, 10, 2, 0, 1000, 500, 15, 80),
            [
                new HistoryProcessSample(baseTs, Key(1), "alpha", 10, 1000, 100, 1.5, 2, ProcessPowerLevel.Low),
                new HistoryProcessSample(baseTs, Key(2), "beta", 30, 500, 200, 2.5, 3, ProcessPowerLevel.Medium),
                new HistoryProcessSample(baseTs, Key(3), "gamma", 30, 900, 300, 3.5, 4, ProcessPowerLevel.High),
                new HistoryProcessSample(baseTs, Key(4), "delta", null, 2000, null, null, null, null),
            ]));
        await store.AppendAsync(new HistoryWriteBatch(
            new HistoryFramePoint(baseTs + 5_000, 30, 60, 9_000, 16_000, 12, 3, 0, 1500, 700, 20, 79),
            [
                new HistoryProcessSample(baseTs + 5_000, Key(1), "alpha", 20, 3000, 200, 2.5, 3, ProcessPowerLevel.Medium),
                new HistoryProcessSample(baseTs + 5_000, Key(2), "beta", 30, 1000, 300, 3.5, 4, ProcessPowerLevel.High),
                new HistoryProcessSample(baseTs + 5_000, Key(3), "gamma", 30, 1000, 400, 4.5, 5, ProcessPowerLevel.High),
                new HistoryProcessSample(baseTs + 5_000, Key(4), "delta", null, 4000, null, null, null, null),
            ]));

        Result<IReadOnlyList<HistoryProcessAggregate>> top = await store.QueryProcessesAsync(new HistoryProcessQuery(baseTs, baseTs + 10_000, 2));
        await Assert.That(top.IsSuccess).IsTrue();
        await Assert.That(top.Value.Count).IsEqualTo(2);
        await Assert.That(top.Value[0].Name).IsEqualTo("gamma");
        await Assert.That(top.Value[0].AverageCpuPercent).IsEqualTo(30d);
        await Assert.That(top.Value[0].PeakCpuPercent).IsEqualTo(30d);
        await Assert.That(top.Value[0].AverageMemoryBytes).IsEqualTo(950L);
        await Assert.That(top.Value[0].SampleCount).IsEqualTo(2);
        await Assert.That(top.Value[1].Name).IsEqualTo("beta");
        await Assert.That(top.Value[1].AverageCpuPercent).IsEqualTo(30d);
        await Assert.That(top.Value[1].AverageMemoryBytes).IsEqualTo(750L);

        Result<IReadOnlyList<HistoryProcessAggregate>> all = await store.QueryProcessesAsync(new HistoryProcessQuery(baseTs, baseTs + 10_000, 10));
        await Assert.That(all.IsSuccess).IsTrue();
        await Assert.That(all.Value.Count).IsEqualTo(4);
        await Assert.That(all.Value[^1].Name).IsEqualTo("delta");
        await Assert.That(all.Value[^1].AverageCpuPercent).IsNull();
    }

    [Test]
    public async Task Query_processes_includes_focus_keys_beyond_top_limit_and_deduplicates()
    {
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath);
        await Assert.That(opened.IsSuccess).IsTrue();
        await using SqliteHistoryStore store = opened.Value;
        long baseTs = 1_800_200_000_000;
        await store.AppendAsync(new HistoryWriteBatch(
            new HistoryFramePoint(baseTs, 20, 50, 8_000, 16_000, 10, 2, 0, 1000, 500, 15, 80),
            [
                new HistoryProcessSample(baseTs, Key(1), "alpha", 10, 1000, 100, 1.5, 2, ProcessPowerLevel.Low),
                new HistoryProcessSample(baseTs, Key(2), "beta", 30, 500, 200, 2.5, 3, ProcessPowerLevel.Medium),
                new HistoryProcessSample(baseTs, Key(3), "gamma", 30, 900, 300, 3.5, 4, ProcessPowerLevel.High),
                new HistoryProcessSample(baseTs, Key(4), "watched-low-cpu", 0.5, 100, null, null, null, null),
            ]));

        Result<IReadOnlyList<HistoryProcessAggregate>> result = await store.QueryProcessesAsync(
            new HistoryProcessQuery(baseTs - 1000, baseTs + 5000, 2, [Key(2), Key(4), Key(4)]));
        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value.Count).IsEqualTo(3);
        await Assert.That(result.Value.Count(p => p.Name == "watched-low-cpu")).IsEqualTo(1);
        await Assert.That(result.Value.Any(p => p.Name == "beta")).IsTrue();
        await Assert.That(result.Value.Any(p => p.Name == "watched-low-cpu")).IsTrue();
        await Assert.That(result.Value.Select(p => p.Key).Distinct().Count()).IsEqualTo(3);
    }

    [Test]
    public async Task Status_query_reuses_cache_until_data_changes()
    {
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath);
        await Assert.That(opened.IsSuccess).IsTrue();
        await using SqliteHistoryStore store = opened.Value;
        long baseTs = 1_800_300_000_000;
        await store.AppendAsync(new HistoryWriteBatch(
            new HistoryFramePoint(baseTs, 10, 40, 8000, 16000, 0, 0, 0, 0, 0, 0, 100),
            [new HistoryProcessSample(baseTs, Key(1), "alpha", 10, 100, 0, 0, 0, ProcessPowerLevel.Low, 1.0)]));

        Result<HistoryStatus> first = await store.GetStatusAsync();
        await Assert.That(first.IsSuccess).IsTrue();
        long afterFirst = store.StatusQueryCount;
        await Assert.That(afterFirst).IsEqualTo(1L);

        Result<HistoryStatus> second = await store.GetStatusAsync();
        await Assert.That(second.IsSuccess).IsTrue();
        await Assert.That(store.StatusQueryCount).IsEqualTo(1L).Because("unchanged status queries are served from the short cache");
        await Assert.That(second.Value.SampleCount).IsEqualTo(first.Value.SampleCount);
        await Assert.That(second.Value.FrameCount).IsEqualTo(first.Value.FrameCount);

        await store.AppendAsync(new HistoryWriteBatch(
            new HistoryFramePoint(baseTs + 1_000, 12, 41, 8000, 16000, 0, 0, 0, 0, 0, 0, 100),
            [new HistoryProcessSample(baseTs + 1_000, Key(1), "alpha", 12, 100, 0, 0, 0, ProcessPowerLevel.Low, 1.0)]));
        Result<HistoryStatus> third = await store.GetStatusAsync();
        await Assert.That(store.StatusQueryCount).IsEqualTo(2L);
        await Assert.That(third.Value.SampleCount).IsEqualTo(2);
        await Assert.That(third.Value.FrameCount).IsEqualTo(2);
    }

    [Test]
    public async Task Batch_process_samples_match_individual_queries_and_limit_per_key()
    {
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath);
        await Assert.That(opened.IsSuccess).IsTrue();
        await using SqliteHistoryStore store = opened.Value;
        long baseTs = 1_800_400_000_000;
        for (int i = 0; i < 3; i++)
        {
            long ts = baseTs + (i * 1000);
            await store.AppendAsync(new HistoryWriteBatch(ProcessSamples:
            [
                new HistoryProcessSample(ts, Key(1), "alpha", 10 + i, 100 + i, 5 + i, 1 + i, 2, ProcessPowerLevel.Low, 1.0),
                new HistoryProcessSample(ts, Key(2), "beta", 20 + i, 200 + i, 6 + i, 2 + i, 3, ProcessPowerLevel.High, 1.0),
            ]));
        }

        Result<IReadOnlyDictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>> batch = await store.QueryProcessSamplesBatchAsync(
            new HistoryProcessSamplesBatchQuery([Key(1), Key(2), Key(9), Key(1)], baseTs, baseTs + 3000, LimitPerKey: 10));
        await Assert.That(batch.IsSuccess).IsTrue();
        await Assert.That(batch.Value.Count).IsEqualTo(3);
        foreach (ProcessKey key in new[] { Key(1), Key(2) })
        {
            Result<IReadOnlyList<HistoryProcessSample>> single = await store.QueryProcessSamplesAsync(
                new HistoryProcessSamplesQuery(key, baseTs, baseTs + 3000, 10));
            await Assert.That(single.IsSuccess).IsTrue();
            await Assert.That(batch.Value[key].Count).IsEqualTo(single.Value.Count);
            for (int i = 0; i < single.Value.Count; i++)
            {
                await Assert.That(batch.Value[key][i].TimestampUnixMs).IsEqualTo(single.Value[i].TimestampUnixMs);
                await Assert.That(batch.Value[key][i].CpuPercent).IsEqualTo(single.Value[i].CpuPercent);
            }
        }

        await Assert.That(batch.Value[Key(9)].Count).IsEqualTo(0);
        Result<IReadOnlyDictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>> limited = await store.QueryProcessSamplesBatchAsync(
            new HistoryProcessSamplesBatchQuery([Key(1)], baseTs, baseTs + 3000, LimitPerKey: 1));
        await Assert.That(limited.IsSuccess).IsTrue();
        await Assert.That(limited.Value[Key(1)].Count).IsEqualTo(1);
        await Assert.That(limited.Value[Key(1)][0].TimestampUnixMs).IsEqualTo(baseTs + 2000);
    }

    [Test]
    public async Task Queue_reports_closed_state_and_writer_isolates_poison_batch()
    {
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath, queueCapacity: 8);
        await Assert.That(opened.IsSuccess).IsTrue();
        SqliteHistoryStore store = opened.Value;
        long baseTs = 1_800_500_000_000;
        HistoryWriteBatch good1 = new(new HistoryFramePoint(baseTs, 10, 40, 8000, 16000, 0, 0, 0, 0, 0, 0, 100));
        HistoryWriteBatch poison = new(
            new HistoryFramePoint(baseTs + 1000, 11, 41, 8000, 16000, 0, 0, 0, 0, 0, 0, 100),
            [new HistoryProcessSample(baseTs + 1000, Key(1), "poison", 10, 100, 0, 0, 0, null)]);
        HistoryWriteBatch good2 = new(new HistoryFramePoint(baseTs + 2000, 12, 42, 8000, 16000, 0, 0, 0, 0, 0, 0, 100));
        await using (var control = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = DbPath,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false,
        }.ToString()))
        {
            control.Open();
            using SqliteCommand trigger = control.CreateCommand();
            trigger.CommandText = "CREATE TRIGGER fail_poison BEFORE INSERT ON process_samples WHEN NEW.name = 'poison' BEGIN SELECT RAISE(ABORT, 'injected'); END;";
            trigger.ExecuteNonQuery();
        }

        await Assert.That(store.TryEnqueueWithResult(good1).Accepted).IsTrue();
        await Assert.That(store.TryEnqueueWithResult(poison).Accepted).IsTrue();
        await Assert.That(store.TryEnqueueWithResult(good2).Accepted).IsTrue();
        Result<bool> flush = await store.FlushAsync();
        await Assert.That(flush.IsSuccess).IsFalse().Because("the poison batch must be reported instead of silently succeeding");

        Result<HistoryStatus> status = await store.GetStatusAsync();
        await Assert.That(status.IsSuccess).IsTrue();
        await Assert.That(status.Value.FrameCount).IsEqualTo(2).Because("good batches before and after the poison batch are both committed");
        await Assert.That(status.Value.FailedWrites).IsEqualTo(1L);
        await Assert.That(status.Value.LastError).IsNotNull();
        await Assert.That(status.Value.WriteFaulted).IsTrue();

        await using (var control = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = DbPath,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false,
        }.ToString()))
        {
            control.Open();
            using SqliteCommand drop = control.CreateCommand();
            drop.CommandText = "DROP TRIGGER fail_poison;";
            drop.ExecuteNonQuery();
        }

        await store.AppendAsync(good2 with { Frame = good2.Frame! with { TimestampUnixMs = baseTs + 3000 } });
        Result<HistoryStatus> recovered = await store.GetStatusAsync();
        await Assert.That(recovered.IsSuccess).IsTrue();
        await Assert.That(recovered.Value.LastError).IsNotNull().Because("cumulative error remains observable");
        await Assert.That(recovered.Value.WriteFaulted).IsFalse().Because("the current write path has recovered");
        await Assert.That(recovered.Value.FailedWrites).IsEqualTo(1L).Because("cumulative failure count survives recovery");

        await store.DisposeAsync();
        HistoryEnqueueResult closed = store.TryEnqueueWithResult(good1);
        await Assert.That(closed.Outcome).IsEqualTo(HistoryEnqueueOutcome.Closed);
        await Assert.That(closed.Accepted).IsFalse();
    }

    [Test]
    public async Task Store_downsamples_wide_ranges_and_marks_resolution()
    {
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath);
        await using SqliteHistoryStore store = opened.Value;
        long baseTs = 1_800_000_000_000;
        var frames = new List<HistoryFramePoint>();
        for (int i = 0; i < 120; i++)
        {
            frames.Add(new HistoryFramePoint(baseTs + i * 60_000L, i % 2 == 0 ? 10 : 30, 50, 8000, 16000, 10, 2, 0, 0, 0, 0, 100));
        }

        await store.AppendAsync(new HistoryWriteBatch(ProcessSamples: [], Frame: null));
        foreach (HistoryFramePoint frame in frames)
        {
            await store.AppendAsync(new HistoryWriteBatch(Frame: frame));
        }

        Result<IReadOnlyList<HistoryFramePoint>> points = await store.QueryFramesAsync(new HistoryFrameQuery(baseTs, baseTs + 120 * 60_000L, MaxPoints: 60));
        await Assert.That(points.IsSuccess).IsTrue();
        await Assert.That(points.Value.Count).IsLessThanOrEqualTo(60);
        await Assert.That(points.Value.Count).IsGreaterThan(0);
        await Assert.That(points.Value[0].TimestampUnixMs % 60_000).IsEqualTo(0);
        await Assert.That(points.Value[0].CpuMax!.Value).IsGreaterThanOrEqualTo(30d);
    }

    [Test]
    public async Task Store_recovers_wal_after_reopen_and_rejects_corrupt_database()
    {
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath);
        await Assert.That(opened.IsSuccess).IsTrue();
        SqliteHistoryStore store = opened.Value;
        long ts = 1_800_000_000_000;
        await store.AppendAsync(Batch(ts, 7, "wal-proc", 42, 2048));
        await store.DisposeAsync();

        Result<SqliteHistoryStore> reopened = SqliteHistoryStore.TryOpen(DbPath);
        await Assert.That(reopened.IsSuccess).IsTrue();
        await using SqliteHistoryStore second = reopened.Value;
        Result<IReadOnlyList<HistoryFramePoint>> frames = await second.QueryFramesAsync(new HistoryFrameQuery(ts - 1000, ts + 1000));
        await Assert.That(frames.IsSuccess).IsTrue();
        await Assert.That(frames.Value.Count).IsEqualTo(1);
        await Assert.That(frames.Value[0].CpuPercent).IsEqualTo(42d);
        await Assert.That(frames.Value[0].CpuMax).IsEqualTo(42d);

        string corruptPath = Path.Combine(_directory, "corrupt.sqlite");
        await File.WriteAllBytesAsync(corruptPath, "not a sqlite database"u8.ToArray());
        Result<SqliteHistoryStore> corrupt = SqliteHistoryStore.TryOpen(corruptPath);
        await Assert.That(corrupt.IsSuccess).IsFalse();
        await Assert.That(corrupt.Error!.Code).IsEqualTo(WinTaskErrorCodes.HistoryCorrupt);
    }

    [Test]
    public async Task Retention_deletes_old_rows_and_aggregates_beyond_seven_days()
    {
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath);
        await using SqliteHistoryStore store = opened.Value;
        long now = 1_800_000_000_000;
        long oldTs = now - 10 * 86_400_000L;
        for (int i = 0; i < 5; i++)
        {
            long ts = oldTs + i * 5_000;
            await store.AppendAsync(new HistoryWriteBatch(
                new HistoryFramePoint(ts, 20 + i, 50, 8000, 16000, 10, 2, 0, 0, 0, 0, 100),
                [new HistoryProcessSample(ts, Key(1), "oldproc", 25 + i, 1000, 0, 0, 0, null)]));
        }

        long recentTs = now - 3600_000;
        await store.AppendAsync(new HistoryWriteBatch(new HistoryFramePoint(recentTs, 10, 40, 9000, 16000, 5, 1, 0, 0, 0, 0, 100)));

        Result<HistoryRetentionResult> retention = await store.ApplyRetentionAsync(new HistoryRetentionRequest(now, RetentionDays: 30, MaxSizeBytes: HistorySettings.DefaultMaxSizeBytes, AggregateMinutes: true));
        await Assert.That(retention.IsSuccess).IsTrue().Because(retention.Error?.Message ?? retention.Error?.Code ?? "aggregation failed");
        await Assert.That(retention.Value.AggregatedFrames).IsGreaterThanOrEqualTo(1);
        await Assert.That(retention.Value.AggregatedProcesses).IsGreaterThanOrEqualTo(1);

        Result<IReadOnlyList<HistoryFramePoint>> all = await store.QueryFramesAsync(new HistoryFrameQuery(now - 30 * 86_400_000L, now + 1000, MaxPoints: 5000));
        await Assert.That(all.IsSuccess).IsTrue();
        await Assert.That(all.Value.Any(p => p.ResolutionMinutes >= 1)).IsTrue();
        await Assert.That(all.Value.Any(p => p.TimestampUnixMs == recentTs)).IsTrue();
        Result<IReadOnlyList<HistoryProcessAggregate>> procs = await store.QueryProcessesAsync(new HistoryProcessQuery(oldTs - 1000, oldTs + 86_400_000L, 10));
        await Assert.That(procs.IsSuccess).IsTrue();
        await Assert.That(procs.Value.Count).IsEqualTo(1);
        await Assert.That(procs.Value[0].Name).IsEqualTo("oldproc");

        // Retention of 7 days prunes older raw + minute rows.
        await store.AppendAsync(new HistoryWriteBatch(new HistoryFramePoint(now - 20 * 86_400_000L, 99, 50, 8000, 16000, 0, 0, 0, 0, 0, 0, 100)));
        Result<HistoryRetentionResult> shortRetention = await store.ApplyRetentionAsync(new HistoryRetentionRequest(now, 7, HistorySettings.DefaultMaxSizeBytes, true));
        await Assert.That(shortRetention.IsSuccess).IsTrue();
        Result<IReadOnlyList<HistoryFramePoint>> after = await store.QueryFramesAsync(new HistoryFrameQuery(now - 30 * 86_400_000L, now + 1000, MaxPoints: 5000));
        await Assert.That(after.Value.Any(p => p.CpuPercent == 99d)).IsFalse();
    }

    [Test]
    public async Task F03_minute_aggregation_merges_split_batches_preserves_peaks_counts_and_complete_buckets_only()
    {
        long baseTs = 1_800_000_000_000L;
        AssertAlignedMinute(baseTs);
        ProcessKey keyA = new(700, 7000);
        ProcessKey keyB = new(701, 7001);

        HistoryWriteBatch RawBatch(int second, double? cpu, long? mem, double? net)
        {
            long ts = baseTs + (second * 1000L);
            var frame = new HistoryFramePoint(
                ts,
                cpu,
                mem is null ? null : mem / 2d,
                8000,
                16000,
                10,
                2,
                0,
                net,
                net,
                5,
                80,
                IntervalSeconds: 5d);
            var sample = new HistoryProcessSample(ts, keyA, "split.exe", cpu, mem, 4, net, 1, null, 5d);
            var reuse = new HistoryProcessSample(ts, keyB, "reuse.exe", cpu is null ? null : cpu + 1, mem is null ? null : mem + 50, 2, net, 1, null, 5d);
            return new HistoryWriteBatch(frame, [sample, reuse]);
        }

        await using SqliteHistoryStore split = SqliteHistoryStore.TryOpen(DbPath).Value;
        await split.AppendAsync(RawBatch(0, 10, 100, 10));
        await split.AppendAsync(RawBatch(10, 30, 300, 30));
        await split.AppendAsync(RawBatch(20, 20, null, null));
        await split.AppendAsync(RawBatch(40, null, 50, null));
        await split.AppendAsync(RawBatch(60, 50, 500, 5));
        await split.AppendAsync(RawBatch(90, 70, 700, 7));

        // Only the complete first minute is in (base, base+60s); bucket 1 raw rows stay untouched.
        Result<(int Frames, int Processes)> first = await split.AggregateMinutesAsync(baseTs + 60_000, baseTs);
        await Assert.That(first.IsSuccess).IsTrue();
        await Assert.That(first.Value.Frames).IsEqualTo(1);
        await Assert.That(first.Value.Processes).IsEqualTo(2);

        // A later raw sample in the same closed minute must merge into the existing minute row.
        await split.AppendAsync(RawBatch(30, 40, 400, 20));
        Result<(int Frames, int Processes)> merged = await split.AggregateMinutesAsync(baseTs + 60_000, baseTs);
        await Assert.That(merged.IsSuccess).IsTrue();
        await Assert.That(merged.Value.Frames).IsEqualTo(1);
        await Assert.That(merged.Value.Processes).IsEqualTo(2);

        string wholePath = Path.Combine(_directory, "f03-whole.sqlite");
        await using SqliteHistoryStore whole = SqliteHistoryStore.TryOpen(wholePath).Value;
        foreach ((int second, double? cpu, long? mem, double? net) in new (int, double?, long?, double?)[]
        {
            (0, 10, 100, 10), (10, 30, 300, 30), (20, 20, null, null), (30, 40, 400, 20), (40, null, 50, null),
            (60, 50, 500, 5), (90, 70, 700, 7),
        })
        {
            await whole.AppendAsync(RawBatch(second, cpu, mem, net));
        }

        Result<(int Frames, int Processes)> wholeAggregate = await whole.AggregateMinutesAsync(baseTs + 60_000, baseTs);
        await Assert.That(wholeAggregate.IsSuccess).IsTrue();
        await Assert.That(wholeAggregate.Value.Frames).IsEqualTo(1);

        var frameQuery = new HistoryFrameQuery(baseTs, baseTs + 60_000, 600);
        Result<IReadOnlyList<HistoryFramePoint>> splitFrames = await split.QueryFramesAsync(frameQuery);
        Result<IReadOnlyList<HistoryFramePoint>> wholeFrames = await whole.QueryFramesAsync(frameQuery);
        await Assert.That(splitFrames.IsSuccess).IsTrue();
        await Assert.That(wholeFrames.IsSuccess).IsTrue();
        await Assert.That(splitFrames.Value).HasSingleItem();
        await Assert.That(wholeFrames.Value).HasSingleItem();
        HistoryFramePoint sf = splitFrames.Value[0];
        HistoryFramePoint wf = wholeFrames.Value[0];
        await Assert.That(sf.ResolutionMinutes).IsEqualTo(1);
        await Assert.That(wf.ResolutionMinutes).IsEqualTo(1);
        AssertClose(sf.CpuPercent, 25d);
        AssertClose(wf.CpuPercent, 25d);
        AssertClose(sf.CpuMinPercent, 10d);
        AssertClose(sf.CpuMaxPercent, 40d);
        AssertClose(sf.MemoryUsedPercent, 106.25d);
        AssertClose(sf.MemoryUsedMaxPercent, 200d);
        await Assert.That(sf.SampleCount).IsEqualTo(5);
        await Assert.That(sf.MissingCount).IsEqualTo(1);
        AssertClose(sf.NetworkSendBytes, 300d);
        AssertClose(sf.NetworkReceiveBytes, 300d);
        await Assert.That(sf.FirstUnixMs).IsEqualTo(baseTs);
        await Assert.That(sf.LastUnixMs).IsEqualTo(baseTs + 40_000);
        AssertClose(sf.CpuPercent, wf.CpuPercent);
        AssertClose(sf.CpuMinPercent, wf.CpuMinPercent);
        AssertClose(sf.CpuMaxPercent, wf.CpuMaxPercent);
        AssertClose(sf.MemoryUsedPercent, wf.MemoryUsedPercent);
        AssertClose(sf.MemoryUsedMaxPercent, wf.MemoryUsedMaxPercent);
        await Assert.That(sf.SampleCount).IsEqualTo(wf.SampleCount);
        await Assert.That(sf.MissingCount).IsEqualTo(wf.MissingCount);
        AssertClose(sf.NetworkSendBytes, wf.NetworkSendBytes);

        Result<IReadOnlyList<HistoryProcessAggregate>> splitProcesses = await split.QueryProcessesAsync(new HistoryProcessQuery(baseTs, baseTs + 60_000, 10));
        Result<IReadOnlyList<HistoryProcessAggregate>> wholeProcesses = await whole.QueryProcessesAsync(new HistoryProcessQuery(baseTs, baseTs + 60_000, 10));
        await Assert.That(splitProcesses.IsSuccess).IsTrue();
        await Assert.That(wholeProcesses.IsSuccess).IsTrue();
        await Assert.That(splitProcesses.Value.Count).IsEqualTo(2);
        await Assert.That(wholeProcesses.Value.Count).IsEqualTo(2);
        HistoryProcessAggregate sa = splitProcesses.Value.First(p => p.Key == keyA);
        HistoryProcessAggregate wa = wholeProcesses.Value.First(p => p.Key == keyA);
        AssertClose(sa.AverageCpuPercent, 25d);
        AssertClose(wa.AverageCpuPercent, 25d);
        AssertClose(sa.PeakCpuPercent, 40d);
        AssertClose(wa.PeakCpuPercent, 40d);
        AssertClose(sa.AverageMemoryBytes, 212d);
        AssertClose(wa.AverageMemoryBytes, 212d);
        await Assert.That(sa.PeakMemoryBytes).IsEqualTo(400L);
        await Assert.That(wa.PeakMemoryBytes).IsEqualTo(400L);
        AssertClose(sa.NetworkBytes, 37_500_000d);
        AssertClose(wa.NetworkBytes, 37_500_000d);
        await Assert.That(sa.SampleCount).IsEqualTo(5);
        await Assert.That(sa.SampleCount).IsEqualTo(wa.SampleCount);
        await Assert.That(splitProcesses.Value.Any(p => p.Key == keyB && p.Name == "reuse.exe")).IsTrue();
        await Assert.That(wholeProcesses.Value.Any(p => p.Key == keyB && p.Name == "reuse.exe")).IsTrue();

        // The second closed minute still exists as raw rows in the split store (complete-bucket isolation).
        Result<IReadOnlyList<HistoryFramePoint>> rawSecond = await split.QueryFramesAsync(
            new HistoryFrameQuery(baseTs + 60_000, baseTs + 120_000, 600, IncludeMinuteAggregates: false));
        await Assert.That(rawSecond.IsSuccess).IsTrue();
        await Assert.That(rawSecond.Value.Count).IsEqualTo(2);
        await Assert.That(rawSecond.Value.All(f => f.ResolutionMinutes == 0)).IsTrue();
    }

    [Test]
    public async Task F02_varying_sampling_intervals_missing_segments_peaks_and_serialization_merge_equivalently()
    {
        const long baseTs = 1_800_000_000_000L;
        AssertAlignedMinute(baseTs);
        var key = new ProcessKey(750, 7500);
        HistoryWriteBatch Batch(int second, double? cpu, long? mem, double? net, double intervalSeconds)
        {
            long ts = baseTs + (second * 1000L);
            var frame = new HistoryFramePoint(
                ts,
                cpu,
                50,
                8000,
                16000,
                5,
                2,
                1,
                net,
                net,
                null,
                80,
                IntervalSeconds: intervalSeconds);
            var sample = new HistoryProcessSample(ts, key, "f02.exe", cpu, mem, 2, net, null, null, intervalSeconds);
            return new HistoryWriteBatch(frame, [sample]);
        }

        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath);
        await Assert.That(opened.IsSuccess).IsTrue();
        await using SqliteHistoryStore store = opened.Value;
        await store.AppendAsync(Batch(0, 10, 100, 2, 1d));
        await store.AppendAsync(Batch(5, 40, 300, null, 2d));
        Result<(int Frames, int Processes)> first = await store.AggregateMinutesAsync(baseTs + 60_000, baseTs);
        await Assert.That(first.IsSuccess).IsTrue();
        await Assert.That(first.Value.Frames).IsEqualTo(1);

        // The remaining samples in the same closed minute arrive with different intervals and a
        // missing CPU/network segment, then merge into the existing minute aggregate.
        await store.AppendAsync(Batch(10, null, 50, null, 5d));
        await store.AppendAsync(Batch(35, 20, 500, 4, 2d));
        Result<(int Frames, int Processes)> merged = await store.AggregateMinutesAsync(baseTs + 60_000, baseTs);
        await Assert.That(merged.IsSuccess).IsTrue();

        async Task AssertAggregateAsync(SqliteHistoryStore target)
        {
            Result<IReadOnlyList<HistoryFramePoint>> frames = await target.QueryFramesAsync(
                new HistoryFrameQuery(baseTs, baseTs + 60_000, 600));
            await Assert.That(frames.IsSuccess).IsTrue();
            HistoryFramePoint frame = await Assert.That(frames.Value).HasSingleItem();
            await Assert.That(frame.ResolutionMinutes).IsEqualTo(1);
            AssertClose(frame.CpuPercent, 26d); // (10*1 + 40*2 + 20*2) / (1 + 2 + 2); missing row excluded
            AssertClose(frame.CpuMinPercent, 10d);
            AssertClose(frame.CpuMaxPercent, 40d);
            AssertClose(frame.NetworkSendBytesPerSecond, 10d / 3d); // (2*1 + 4*2) / (1 + 2)
            await Assert.That(frame.GpuPercent).IsNull();
            await Assert.That(frame.SampleCount).IsEqualTo(4);
            await Assert.That(frame.MissingCount).IsEqualTo(1);
            await Assert.That(frame.FirstUnixMs).IsEqualTo(baseTs);
            await Assert.That(frame.LastUnixMs).IsEqualTo(baseTs + 35_000L);

            Result<IReadOnlyList<HistoryProcessAggregate>> processes = await target.QueryProcessesAsync(
                new HistoryProcessQuery(baseTs, baseTs + 60_000, 10));
            await Assert.That(processes.IsSuccess).IsTrue();
            HistoryProcessAggregate process = await Assert.That(processes.Value).HasSingleItem();
            AssertClose(process.AverageCpuPercent, 26d);
            AssertClose(process.PeakCpuPercent, 40d);
            await Assert.That(process.AverageMemoryBytes).IsEqualTo(195L); // (100*1 + 300*2 + 50*5 + 500*2) / 10
            await Assert.That(process.PeakMemoryBytes).IsEqualTo(500L);
            await Assert.That(process.SampleCount).IsEqualTo(4);
            await Assert.That(process.NetworkBytes).IsNotNull();
            AssertClose(process.NetworkBytes, 1_250_000d); // 2 Mbps*1 s + 4 Mbps*2 s, in bytes (1000-base)
        }

        await AssertAggregateAsync(store);

        string exportPath = Path.Combine(_directory, "f02-interval.wtrace");
        Result<HistoryExportResult> exported = await store.ExportWtTraceAsync(
            new HistoryExportRequest(exportPath, null, null, RedactSensitive: true, Overwrite: true));
        await Assert.That(exported.IsSuccess).IsTrue();
        await Assert.That(exported.Value.Success).IsTrue();
        string extracted = Path.Combine(_directory, "f02-extracted.sqlite");
        using (ZipArchive archive = ZipFile.OpenRead(exportPath))
        {
            archive.GetEntry("history.db")!.ExtractToFile(extracted, overwrite: true);
        }

        Result<SqliteHistoryStore> importedOpen = SqliteHistoryStore.TryOpen(extracted);
        await Assert.That(importedOpen.IsSuccess).IsTrue();
        await using SqliteHistoryStore imported = importedOpen.Value;
        await AssertAggregateAsync(imported);
    }

    private static void AssertAlignedMinute(long timestampUnixMs) =>
        _ = timestampUnixMs % 60_000L == 0 ? 0 : throw new InvalidOperationException("test base timestamp must be minute aligned");

    [Test]
    public async Task History_schema_v1_migrates_with_backup_and_data_preserved()
    {
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath);
        await Assert.That(opened.IsSuccess).IsTrue();
        long ts = 1_800_000_000_000;
        await using (SqliteHistoryStore store = opened.Value)
        {
            await store.AppendAsync(new HistoryWriteBatch(
                new HistoryFramePoint(ts, 10, 40, 8000, 16000, 0, 0, 0, 0, 0, 0, 100),
                [new HistoryProcessSample(ts, Key(1), "alpha", 10, 1000, 0, 0, 0, null)],
                Lifecycle: [new HistoryProcessLifecycle(Key(1), "alpha", ts, null, 0, @"C:\alpha.exe", "alpha", "User", IsRedacted: true)]));
        }

        using (var legacy = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DbPath, Pooling = false }.ToString()))
        {
            legacy.Open();
            using SqliteCommand command = legacy.CreateCommand();
            command.CommandText = """
                ALTER TABLE process_samples DROP COLUMN interval_seconds;
                ALTER TABLE process_samples_minute DROP COLUMN interval_seconds;
                PRAGMA user_version=1;
                UPDATE meta SET value='1' WHERE key='schema_version';
                """;
            command.ExecuteNonQuery();
        }

        Result<SqliteHistoryStore> migratedResult = SqliteHistoryStore.TryOpen(DbPath);
        await Assert.That(migratedResult.IsSuccess).IsTrue();
        await using SqliteHistoryStore migrated = migratedResult.Value;
        Result<IReadOnlyList<HistoryFramePoint>> frames = await migrated.QueryFramesAsync(new HistoryFrameQuery(ts - 1000, ts + 1000, 10));
        await Assert.That(frames.IsSuccess).IsTrue();
        await Assert.That(frames.Value.Count).IsEqualTo(1);
        Result<IReadOnlyList<HistoryProcessLifecycle>> lifecycle = await migrated.QueryLifecycleAsync(new HistoryLifecycleQuery(ts - 1000, ts + 1000, 10));
        await Assert.That(lifecycle.IsSuccess).IsTrue();
        await Assert.That(lifecycle.Value.Count).IsEqualTo(1);
        await Assert.That(Directory.GetFiles(_directory, "*.migrate-*.bak")).IsEmpty();

        using var verify = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DbPath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        verify.Open();
        await Assert.That(ScalarLongForTest(verify, "PRAGMA user_version;")).IsEqualTo((long)SqliteHistoryStore.SchemaVersion);
        await Assert.That(ScalarLongForTest(verify, "SELECT CAST(value AS INTEGER) FROM meta WHERE key='schema_version';")).IsEqualTo((long)SqliteHistoryStore.SchemaVersion);
    }

    [Test]
    public async Task History_open_rejects_newer_meta_schema_and_corrupt_files_without_modification()
    {
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath);
        await using (SqliteHistoryStore store = opened.Value)
        {
            await store.AppendAsync(new HistoryWriteBatch(new HistoryFramePoint(1_800_000_000_000, 10, 40, 8000, 16000, 0, 0, 0, 0, 0, 0, 100)));
        }

        using (var newer = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DbPath, Pooling = false }.ToString()))
        {
            newer.Open();
            using SqliteCommand command = newer.CreateCommand();
            command.CommandText = "UPDATE meta SET value='4' WHERE key='schema_version';";
            command.ExecuteNonQuery();
        }

        Result<SqliteHistoryStore> rejected = SqliteHistoryStore.TryOpen(DbPath);
        await Assert.That(rejected.IsSuccess).IsFalse();
        await Assert.That(rejected.Error!.Code).IsEqualTo(WinTaskErrorCodes.HistoryIncompatible);
        Result<SqliteHistoryStore> rejectedReadOnly = SqliteHistoryStore.TryOpenReadOnly(DbPath);
        await Assert.That(rejectedReadOnly.IsSuccess).IsFalse();
        await Assert.That(rejectedReadOnly.Error!.Code).IsEqualTo(WinTaskErrorCodes.HistoryIncompatible);

        string corruptPath = Path.Combine(_directory, "corrupt-history.sqlite");
        byte[] corruptBytes = "this is not a sqlite database file"u8.ToArray();
        await File.WriteAllBytesAsync(corruptPath, corruptBytes);
        Result<SqliteHistoryStore> corrupt = SqliteHistoryStore.TryOpen(corruptPath);
        await Assert.That(corrupt.IsSuccess).IsFalse();
        await Assert.That(File.ReadAllBytes(corruptPath)).IsEquivalentTo(corruptBytes);
        await Assert.That(Directory.GetFiles(_directory, "*.migrate-*.bak")).IsEmpty();
    }

    private static long ScalarLongForTest(SqliteConnection connection, string sql)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        object? value = command.ExecuteScalar();
        return value is null or DBNull ? 0L : Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    [Test]
    public async Task Export_and_import_wtrace_validates_manifest_hash_and_redaction()
    {
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath);
        await using SqliteHistoryStore store = opened.Value;
        long ts = 1_800_000_000_000;
        await store.AppendAsync(new HistoryWriteBatch(
            new HistoryFramePoint(ts, 10, 40, 8000, 16000, 0, 0, 0, 0, 0, 0, 100),
            [new HistoryProcessSample(ts, Key(1), "alpha", 10, 1000, 0, 0, 0, null)],
            [new HistoryProcessLifecycle(Key(1), "alpha", ts, null, 1, @"C:\secret\path.exe", "alpha --token=abc", "DOMAIN\\User", IsRedacted: false)]));

        string exportPath = Path.Combine(_directory, "export.wtrace");
        Result<HistoryExportResult> exported = await store.ExportWtTraceAsync(new HistoryExportRequest(exportPath, null, null, RedactSensitive: true));
        await Assert.That(exported.IsSuccess).IsTrue();
        await Assert.That(exported.Value.Success).IsTrue();
        await Assert.That(File.Exists(exportPath)).IsTrue();
        await Assert.That(exported.Value.Sha256!.Length).IsEqualTo(64);

        Result<HistoryExportResult> duplicate = await store.ExportWtTraceAsync(new HistoryExportRequest(exportPath, null, null, true, Overwrite: false));
        await Assert.That(duplicate.IsSuccess).IsFalse();
        await Assert.That(duplicate.Error!.Code).IsEqualTo(WinTaskErrorCodes.FileExists);

        using (ZipArchive archive = ZipFile.OpenRead(exportPath))
        {
            ZipArchiveEntry? manifestEntry = archive.GetEntry("manifest.json");
            await Assert.That(manifestEntry).IsNotNull();
            using Stream stream = manifestEntry!.Open();
            using JsonDocument document = await JsonDocument.ParseAsync(stream);
            await Assert.That(document.RootElement.GetProperty("formatVersion").GetInt32()).IsEqualTo(1);
            await Assert.That(document.RootElement.GetProperty("redacted").GetBoolean()).IsTrue();
            ZipArchiveEntry? dbEntry = archive.GetEntry("history.db");
            await Assert.That(dbEntry).IsNotNull();
            string extracted = Path.Combine(_directory, "extracted.db");
            dbEntry!.ExtractToFile(extracted, overwrite: true);
            Result<SqliteHistoryStore> importedStoreResult = SqliteHistoryStore.TryOpen(extracted);
            await using SqliteHistoryStore importedStore = importedStoreResult.Value;
            Result<IReadOnlyList<HistoryProcessLifecycle>> lifecycle = await importedStore.QueryLifecycleAsync(new HistoryLifecycleQuery(ts - 1000, ts + 1000));
            await Assert.That(lifecycle.Value[0].Path).IsNull();
            await Assert.That(lifecycle.Value[0].CommandLine).IsNull();
            await Assert.That(lifecycle.Value[0].UserName).IsNull();
            await Assert.That(lifecycle.Value[0].IsRedacted).IsTrue();
        }

        Result<HistoryImportResult> imported = await store.ImportWtTraceAsync(new HistoryImportRequest(exportPath));
        await Assert.That(imported.IsSuccess).IsTrue();
        await Assert.That(imported.Value.Success).IsTrue();
        await Assert.That(imported.Value.FramesImported).IsEqualTo(1);
        await Assert.That(imported.Value.SamplesImported).IsEqualTo(1);
        await Assert.That(File.Exists(imported.Value.DatabasePath!)).IsTrue();

        string extraEntry = Path.Combine(_directory, "extra-entry.wtrace");
        File.Copy(exportPath, extraEntry, overwrite: true);
        using (ZipArchive archive = ZipFile.Open(extraEntry, ZipArchiveMode.Update))
        {
            ZipArchiveEntry extra = archive.CreateEntry("unexpected.bin");
            using Stream extraStream = extra.Open();
            extraStream.WriteByte(1);
        }

        Result<HistoryImportResult> unexpected = await store.ImportWtTraceAsync(new HistoryImportRequest(extraEntry));
        await Assert.That(unexpected.IsSuccess).IsFalse();
        await Assert.That(unexpected.Error!.Code).IsEqualTo(WinTaskErrorCodes.HistoryCorrupt);

        string invalidDbPath = Path.Combine(_directory, "invalid-schema.db");
        using (var invalidDb = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = invalidDbPath, Pooling = false }.ToString()))
        {
            invalidDb.Open();
            using SqliteCommand command = invalidDb.CreateCommand();
            command.CommandText = "CREATE TABLE meta(key TEXT PRIMARY KEY, value TEXT NOT NULL); PRAGMA user_version=2;";
            command.ExecuteNonQuery();
        }

        string invalidHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(invalidDbPath))).ToLowerInvariant();
        string invalidTrace = Path.Combine(_directory, "invalid-schema.wtrace");
        using (FileStream zipFile = File.Create(invalidTrace))
        using (var archive = new ZipArchive(zipFile, ZipArchiveMode.Create))
        {
            ZipArchiveEntry manifestEntry = archive.CreateEntry("manifest.json");
            using (var writer = new StreamWriter(manifestEntry.Open()))
            {
                await writer.WriteAsync(
                    "{\"formatVersion\":1,\"schemaVersion\":2,\"exportedAtUnixMs\":1,\"appVersion\":\"test\",\"redacted\":true,"
                    + "\"databaseSha256\":\"" + invalidHash + "\",\"frameCount\":0,\"processSampleCount\":0,\"eventCount\":0,\"lifecycleCount\":0}");
            }

            ZipArchiveEntry dbEntry = archive.CreateEntry("history.db");
            using Stream dbOutput = dbEntry.Open();
            using FileStream dbInput = File.OpenRead(invalidDbPath);
            await dbInput.CopyToAsync(dbOutput);
        }

        Result<HistoryImportResult> invalidSchema = await store.ImportWtTraceAsync(new HistoryImportRequest(invalidTrace));
        await Assert.That(invalidSchema.IsSuccess).IsFalse();
        await Assert.That(invalidSchema.Error!.Code).IsEqualTo(WinTaskErrorCodes.HistoryCorrupt);
        await Assert.That(invalidSchema.Error.Message).Contains("结构无效").WithComparison(StringComparison.Ordinal);

        // Tamper with the database hash → must fail explicitly.
        string tampered = Path.Combine(_directory, "tampered.wtrace");
        File.Copy(exportPath, tampered, overwrite: true);
        using (ZipArchive archive = ZipFile.Open(tampered, ZipArchiveMode.Update))
        {
            ZipArchiveEntry entry = archive.GetEntry("manifest.json")!;
            string json;
            using (StreamReader reader = new(entry.Open()))
            {
                json = await reader.ReadToEndAsync();
            }

            entry.Delete();
            ZipArchiveEntry replacement = archive.CreateEntry("manifest.json");
            await using StreamWriter writer = new(replacement.Open());
            await writer.WriteAsync(json.Replace("formatVersion\": 1", "formatVersion\": 2", StringComparison.Ordinal));
        }

        Result<HistoryImportResult> incompatible = await store.ImportWtTraceAsync(new HistoryImportRequest(tampered));
        await Assert.That(incompatible.IsSuccess).IsFalse();
        await Assert.That(incompatible.Error!.Code).IsEqualTo(WinTaskErrorCodes.HistoryIncompatible);
    }

    [Test]
    public async Task Read_only_imported_copy_queries_without_writing_wal_or_schema()
    {
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath);
        await using SqliteHistoryStore store = opened.Value;
        long ts = 1_800_000_000_000;
        await store.AppendAsync(new HistoryWriteBatch(new HistoryFramePoint(ts, 22, 45, 8000, 16000, 1, 2, 0, 0, 0, 0, 100)));

        string exportPath = Path.Combine(_directory, "readonly-source.wtrace");
        Result<HistoryExportResult> exported = await store.ExportWtTraceAsync(new HistoryExportRequest(exportPath, null, null, true));
        await Assert.That(exported.IsSuccess).IsTrue();
        Result<HistoryImportResult> imported = await store.ImportWtTraceAsync(new HistoryImportRequest(exportPath));
        await Assert.That(imported.IsSuccess).IsTrue();
        string copyPath = imported.Value.DatabasePath!;
        string walBefore = copyPath + "-wal";
        await Assert.That(File.Exists(walBefore)).IsFalse();

        Result<SqliteHistoryStore> readOnlyResult = SqliteHistoryStore.TryOpenReadOnly(copyPath);
        await Assert.That(readOnlyResult.IsSuccess).IsTrue().Because(readOnlyResult.Error?.Message ?? "open failed");
        await using SqliteHistoryStore readOnly = readOnlyResult.Value;
        Result<IReadOnlyList<HistoryFramePoint>> frames = await readOnly.QueryFramesAsync(new HistoryFrameQuery(ts - 1000, ts + 1000, 10));
        await Assert.That(frames.IsSuccess).IsTrue();
        await Assert.That(frames.Value.Count).IsEqualTo(1);
        await Assert.That(frames.Value[0].CpuPercent).IsEqualTo(22d);
        Result<HistoryStatus> status = await readOnly.GetStatusAsync();
        await Assert.That(status.Value.FrameCount).IsEqualTo(1);
        await Assert.That(readOnly.TryEnqueue(new HistoryWriteBatch(new HistoryFramePoint(ts + 5000, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0)))).IsFalse();
        await Assert.That(File.Exists(walBefore)).IsFalse().Because("read-only viewing must not create WAL side files");

        Result<SqliteHistoryStore> missing = SqliteHistoryStore.TryOpenReadOnly(Path.Combine(_directory, "missing.db"));
        await Assert.That(missing.IsSuccess).IsFalse();
    }

    [Test]
    public async Task Hot_and_persisted_history_queries_agree_for_frames_processes_and_trends()
    {
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath);
        await Assert.That(opened.IsSuccess).IsTrue();
        await using SqliteHistoryStore store = opened.Value;
        var time = new ManualTimeProvider();
        var source = new FakeProcessSource
        {
            Cpu = new CpuSystemMetrics { TotalPercent = MetricValue<double>.Valid(25), LogicalProcessorCount = 4 },
            Memory = new MemorySystemMetrics
            {
                TotalBytes = MetricValue<long>.Valid(16_000),
                AvailableBytes = MetricValue<long>.Valid(8_000),
                UsedBytes = MetricValue<long>.Valid(8_000),
            },
        };
        const int ProcessCount = 25;
        const int WatchedIndex = 24;
        for (int i = 0; i < ProcessCount; i++)
        {
            source.Processes.Add(RawHistoryProcess((uint)(100 + i), i, 0));
        }

        var settings = new HistorySettings
        {
            TopProcessCount = 20,
            WatchedProcesses = [new HistoryWatchEntry(new ProcessKey((uint)(100 + WatchedIndex), 1000 + WatchedIndex), "proc24.exe", 0)],
        };
        var sampler = new SamplingCoordinator(
            new SamplingSources(source),
            new SnapshotStore(),
            time,
            new SamplingOptions { ForegroundIntervalSeconds = 1 });
        using var recorder = new HistoryRecorder(store, settings);
        recorder.Attach(sampler);
        await using var service = new HistoryService(store, recorder, settings, time, startMaintenance: false);

        long baseTs = time.GetUtcNow().ToUnixTimeMilliseconds();
        int[] sampleSeconds = [0, 1, 2, 3, 4, 5, 6, 10, 11];
        int elapsedSecond = 0;
        for (int step = 0; step < sampleSeconds.Length; step++)
        {
            int second = sampleSeconds[step];
            time.Advance(TimeSpan.FromSeconds(second - elapsedSecond));
            elapsedSecond = second;
            source.Cpu = new CpuSystemMetrics
            {
                TotalPercent = MetricValue<double>.Valid(10 + second, MetricSource.NtSnapshot),
                KernelPercent = MetricValue<double>.Valid(2 + (second / 2d), MetricSource.NtSnapshot),
                LogicalProcessorCount = 4,
            };
            source.Memory = new MemorySystemMetrics
            {
                TotalBytes = MetricValue<long>.Valid(16_000),
                AvailableBytes = MetricValue<long>.Valid(8_000 - (second * 100)),
                UsedBytes = MetricValue<long>.Valid(8_000 + (second * 100)),
            };
            for (int i = 0; i < ProcessCount; i++)
            {
                source.Processes[i] = RawHistoryProcess((uint)(100 + i), i, second);
            }

            await sampler.SampleOnceAsync();
            await sampler.FlushNotificationsAsync();
        }

        await store.FlushAsync();
        DateTimeOffset last = time.GetUtcNow();
        long from = baseTs;
        long to = baseTs + 12_000;
        await Assert.That(baseTs).IsLessThanOrEqualTo(last.ToUnixTimeMilliseconds());

        long hitsBefore = service.HotHitCount;
        var frameQuery = new HistoryFrameQuery(from, to, 240);
        Result<IReadOnlyList<HistoryFramePoint>> hotFrames = await service.QueryFramesAsync(frameQuery);
        Result<IReadOnlyList<HistoryFramePoint>> sqlFrames = await store.QueryFramesAsync(frameQuery);
        await Assert.That(service.HotHitCount).IsGreaterThan(hitsBefore);
        await Assert.That(hotFrames.IsSuccess).IsTrue();
        await Assert.That(sqlFrames.IsSuccess).IsTrue();
        await Assert.That(hotFrames.Value.Count).IsEqualTo(sqlFrames.Value.Count);
        for (int i = 0; i < hotFrames.Value.Count; i++)
        {
            HistoryFramePoint hot = hotFrames.Value[i];
            HistoryFramePoint sql = sqlFrames.Value[i];
            await Assert.That(hot.TimestampUnixMs).IsEqualTo(sql.TimestampUnixMs);
            await Assert.That(hot.ResolutionMinutes).IsEqualTo(sql.ResolutionMinutes);
            AssertClose(hot.CpuPercent, sql.CpuPercent);
            AssertClose(hot.CpuMinPercent, sql.CpuMinPercent);
            AssertClose(hot.CpuMaxPercent, sql.CpuMaxPercent);
            AssertClose(hot.MemoryUsedPercent, sql.MemoryUsedPercent);
            await Assert.That(hot.MemoryAvailableBytes).IsEqualTo(sql.MemoryAvailableBytes);
            await Assert.That(hot.MemoryTotalBytes).IsEqualTo(sql.MemoryTotalBytes);
            AssertClose(hot.DiskActivityPercent, sql.DiskActivityPercent);
            AssertClose(hot.DiskLatencyMs, sql.DiskLatencyMs);
            AssertClose(hot.NetworkSendBytesPerSecond, sql.NetworkSendBytesPerSecond);
            AssertClose(hot.GpuPercent, sql.GpuPercent);
            AssertClose(hot.GpuMaxPercent, sql.GpuMaxPercent);
            AssertClose(hot.BatteryPercent, sql.BatteryPercent);
        }

        ProcessKey watchedKey = new((uint)(100 + WatchedIndex), 1000 + WatchedIndex);
        var processQuery = new HistoryProcessQuery(from, to, 10, [watchedKey]);
        hitsBefore = service.HotHitCount;
        Result<IReadOnlyList<HistoryProcessAggregate>> hotProcesses = await service.QueryProcessesAsync(processQuery);
        Result<IReadOnlyList<HistoryProcessAggregate>> sqlProcesses = await store.QueryProcessesAsync(processQuery);
        await Assert.That(service.HotHitCount).IsGreaterThan(hitsBefore);
        await Assert.That(hotProcesses.IsSuccess).IsTrue();
        await Assert.That(sqlProcesses.IsSuccess).IsTrue();
        await Assert.That(hotProcesses.Value.Count).IsEqualTo(sqlProcesses.Value.Count);
        await Assert.That(hotProcesses.Value.Any(p => p.Key == watchedKey && p.Name == "proc24.exe")).IsTrue();
        for (int i = 0; i < hotProcesses.Value.Count; i++)
        {
            HistoryProcessAggregate hot = hotProcesses.Value[i];
            HistoryProcessAggregate sql = sqlProcesses.Value[i];
            await Assert.That(hot.Key).IsEqualTo(sql.Key);
            await Assert.That(hot.Name).IsEqualTo(sql.Name);
            AssertClose(hot.AverageCpuPercent, sql.AverageCpuPercent);
            AssertClose(hot.PeakCpuPercent, sql.PeakCpuPercent);
            await Assert.That(hot.AverageMemoryBytes).IsEqualTo(sql.AverageMemoryBytes);
            await Assert.That(hot.PeakMemoryBytes).IsEqualTo(sql.PeakMemoryBytes);
            AssertClose(hot.AverageDiskBytesPerSecond, sql.AverageDiskBytesPerSecond);
            AssertClose(hot.NetworkBytes, sql.NetworkBytes);
            AssertClose(hot.AverageGpuPercent, sql.AverageGpuPercent);
            await Assert.That(hot.SampleCount).IsEqualTo(sql.SampleCount);
            await Assert.That(hot.FirstUnixMs).IsEqualTo(sql.FirstUnixMs);
            await Assert.That(hot.LastUnixMs).IsEqualTo(sql.LastUnixMs);
            AssertClose(hot.EarlyCpuPercent, sql.EarlyCpuPercent);
            AssertClose(hot.LateCpuPercent, sql.LateCpuPercent);
        }

        ProcessKey topKey = new(100, 1000);
        var samplesQuery = new HistoryProcessSamplesQuery(topKey, from, to, 10);
        hitsBefore = service.HotHitCount;
        Result<IReadOnlyList<HistoryProcessSample>> hotSamples = await service.QueryProcessSamplesAsync(samplesQuery);
        Result<IReadOnlyList<HistoryProcessSample>> sqlSamples = await store.QueryProcessSamplesAsync(samplesQuery);
        await Assert.That(service.HotHitCount).IsGreaterThan(hitsBefore);
        await Assert.That(hotSamples.IsSuccess).IsTrue();
        await Assert.That(sqlSamples.IsSuccess).IsTrue();
        await Assert.That(hotSamples.Value.Count).IsEqualTo(sqlSamples.Value.Count);
        for (int i = 0; i < hotSamples.Value.Count; i++)
        {
            await Assert.That(hotSamples.Value[i]).IsEqualTo(sqlSamples.Value[i]);
        }

        var batchQuery = new HistoryProcessSamplesBatchQuery([topKey, watchedKey], from, to, 10);
        hitsBefore = service.HotHitCount;
        Result<IReadOnlyDictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>> hotBatch = await service.QueryProcessSamplesBatchAsync(batchQuery);
        Result<IReadOnlyDictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>> sqlBatch = await store.QueryProcessSamplesBatchAsync(batchQuery);
        await Assert.That(service.HotHitCount).IsGreaterThan(hitsBefore);
        await Assert.That(hotBatch.IsSuccess).IsTrue();
        await Assert.That(sqlBatch.IsSuccess).IsTrue();
        await Assert.That(hotBatch.Value.Count).IsEqualTo(sqlBatch.Value.Count);
        foreach (ProcessKey key in new[] { topKey, watchedKey })
        {
            await Assert.That(hotBatch.Value[key].Count).IsEqualTo(sqlBatch.Value[key].Count);
            for (int i = 0; i < hotBatch.Value[key].Count; i++)
            {
                await Assert.That(hotBatch.Value[key][i]).IsEqualTo(sqlBatch.Value[key][i]);
            }
        }
    }

    private static RawProcessSample RawHistoryProcess(uint pid, int index, int second)
    {
        long perSecond = index < 20 ? (long)(index + 1) * 100_000L : 10_000L;
        long cpuTicks = second * perSecond;
        return new RawProcessSample(
            new ProcessKey(pid, 1000 + index),
            0,
            "proc" + index.ToString("00", System.Globalization.CultureInfo.InvariantCulture) + ".exe",
            @"C:\Apps\proc" + index.ToString("00", System.Globalization.CultureInfo.InvariantCulture) + ".exe",
            cpuTicks,
            1,
            10,
            8,
            1,
            1_000_000 + (index * 1000L) + (second * 100L),
            1_000_000 + (index * 1000L) + (second * 100L),
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            false,
            false,
            false,
            false);
    }

    private static void AssertClose(double? actual, double? expected)
    {
        if (expected is null)
        {
            if (actual is not null)
            {
                throw new InvalidOperationException($"Expected null but got {actual.Value}");
            }

            return;
        }

        if (actual is null || Math.Abs(actual.Value - expected.Value) > 0.0001d)
        {
            throw new InvalidOperationException($"Expected {expected.Value} but got {(actual.HasValue ? actual.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "null")}");
        }
    }

    [Test]
    public async Task Hot_ring_flags_truncated_sample_sets_and_clears_the_flag()
    {
        var ring = new HotHistoryRing();
        var samples = new HistoryProcessSample[HotHistoryRing.MaxSamplesPerFrame + 1];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = new HistoryProcessSample(
                10_000,
                new ProcessKey((uint)(i + 1), 1000 + i),
                "p" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".exe",
                1,
                1000,
                0,
                0,
                0,
                null);
        }

        await Assert.That(ring.Record(new HistoryFramePoint(10_000, 10, 50, 8_000, 16_000, 0, 0, 0, 0, 0, 0, 100), samples)).IsTrue();
        await Assert.That(ring.HasTruncatedSamples).IsTrue();
        ring.Clear();
        await Assert.That(ring.HasTruncatedSamples).IsFalse();
    }

    [Test]
    public async Task F01_hot_coverage_uses_real_time_boundaries_accepts_diagnosis_window_and_can_fall_back()
    {
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath);
        await Assert.That(opened.IsSuccess).IsTrue();
        await using SqliteHistoryStore store = opened.Value;
        var settings = new HistorySettings();
        using var recorder = new HistoryRecorder(store, settings);
        var service = new HistoryService(store, recorder, settings, startMaintenance: false);
        long baseTs = 1_800_000_000_000;
        var key = new ProcessKey(100, 1000);
        for (int i = 0; i < HotHistoryRing.CapacitySeconds; i++)
        {
            long ts = baseTs + (i * 1000L);
            var sample = new HistoryProcessSample(ts, key, "p.exe", i % 100, 1000 + i, 0, 0, 0, null);
            recorder.Hot.Record(new HistoryFramePoint(ts, i % 100, 50, 8000, 16000, 0, 0, 0, 0, 0, 0, 100), [sample]);
        }

        long hitsBefore = service.HotHitCount;
        Result<IReadOnlyList<HistoryFramePoint>> fullWindow = await service.QueryFramesAsync(
            new HistoryFrameQuery(baseTs, baseTs + (HotHistoryRing.CapacitySeconds * 1000L), 600));
        await Assert.That(fullWindow.IsSuccess).IsTrue();
        await Assert.That(fullWindow.Value.Count).IsEqualTo(120).Because("600 points over 600 s bucket to the 5 s query resolution");
        await Assert.That(service.HotHitCount).IsEqualTo(hitsBefore + 1).Because("a full 600 s covered window is served from the hot ring");

        hitsBefore = service.HotHitCount;
        Result<IReadOnlyList<HistoryFramePoint>> diagnosisWindow = await service.QueryFramesAsync(
            new HistoryFrameQuery(baseTs, baseTs + (HotHistoryRing.CapacitySeconds * 1000L) + 1000, 600));
        await Assert.That(diagnosisWindow.IsSuccess).IsTrue();
        await Assert.That(service.HotHitCount).IsEqualTo(hitsBefore + 1).Because("a now+1000 ms diagnosis window must not bypass the hot ring");

        hitsBefore = service.HotHitCount;
        Result<IReadOnlyList<HistoryFramePoint>> older = await service.QueryFramesAsync(
            new HistoryFrameQuery(baseTs - 1000, baseTs + 10_000, 600));
        await Assert.That(older.IsSuccess).IsTrue();
        await Assert.That(service.HotHitCount).IsEqualTo(hitsBefore).Because("a query starting before the oldest retained hot frame must fall back to SQLite");

        hitsBefore = service.HotHitCount;
        Result<IReadOnlyList<HistoryProcessAggregate>> hotProcesses = await service.QueryProcessesAsync(
            new HistoryProcessQuery(baseTs, baseTs + 60_000, 10));
        await Assert.That(hotProcesses.IsSuccess).IsTrue();
        await Assert.That(service.HotHitCount).IsEqualTo(hitsBefore + 1);

        service.HotQueryEnabled = false;
        hitsBefore = service.HotHitCount;
        Result<IReadOnlyList<HistoryProcessAggregate>> fallback = await service.QueryProcessesAsync(
            new HistoryProcessQuery(baseTs, baseTs + 60_000, 10));
        await Assert.That(fallback.IsSuccess).IsTrue();
        await Assert.That(service.HotHitCount).IsEqualTo(hitsBefore).Because("the fallback switch disables hot serving without changing query results");
        service.HotQueryEnabled = true;

        var oversized = new HistoryProcessSample[HotHistoryRing.MaxSamplesPerFrame + 1];
        for (int i = 0; i < oversized.Length; i++)
        {
            oversized[i] = new HistoryProcessSample(
                baseTs + 600_000L,
                new ProcessKey((uint)(200 + i), 2000 + i),
                "trunc.exe",
                1,
                1000,
                0,
                0,
                0,
                null);
        }

        recorder.Hot.Record(new HistoryFramePoint(baseTs + 600_000L, 10, 50, 8000, 16000, 0, 0, 0, 0, 0, 0, 100), oversized);
        await Assert.That(recorder.Hot.HasTruncatedSamples).IsTrue();
        hitsBefore = service.HotHitCount;
        _ = await service.QueryProcessesAsync(new HistoryProcessQuery(baseTs, baseTs + 600_000, 10));
        await Assert.That(service.HotHitCount).IsEqualTo(hitsBefore).Because("truncated sample sets must fall back to SQLite");
    }

    [Test]
    public async Task F01_hot_coverage_handles_zero_width_601s_sparse_intervals_and_missing_sources()
    {
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath);
        await Assert.That(opened.IsSuccess).IsTrue();
        await using SqliteHistoryStore store = opened.Value;
        var settings = new HistorySettings();
        using var recorder = new HistoryRecorder(store, settings);
        var service = new HistoryService(store, recorder, settings, startMaintenance: false);
        long baseTs = 1_800_000_000_000;
        var key = new ProcessKey(300, 3000);
        for (int i = 0; i < HotHistoryRing.CapacitySeconds; i++)
        {
            long ts = baseTs + (i * 1000L);
            HistoryFramePoint frame = i switch
            {
                5 => new HistoryFramePoint(ts, null, null, null, null, null, null, null, null, null, null, null),
                6 => new HistoryFramePoint(ts, 0d, 50d, 8000, 16000, 0d, 0d, 0d, 0d, 0d, 0d, 0d),
                _ => new HistoryFramePoint(ts, i % 100, 50, 8000, 16000, 5, 2, 1, 100, 200, 3, 80),
            };
            var sample = new HistoryProcessSample(ts, key, "p.exe", i % 100, 1000 + i, 0, 0, 0, null);
            recorder.Hot.Record(frame, [sample]);
        }

        long hitsBefore = service.HotHitCount;
        long missesBefore = service.HotMissCount;
        Result<IReadOnlyList<HistoryFramePoint>> zeroWidth = await service.QueryFramesAsync(
            new HistoryFrameQuery(baseTs, baseTs, 600));
        await Assert.That(zeroWidth.IsSuccess).IsTrue();
        await Assert.That(zeroWidth.Value.Count).IsEqualTo(0);
        await Assert.That(service.HotHitCount).IsEqualTo(hitsBefore).Because("a zero-width [from,to) range is never served as hot");
        await Assert.That(service.HotMissCount).IsEqualTo(missesBefore + 1);

        hitsBefore = service.HotHitCount;
        Result<IReadOnlyList<HistoryFramePoint>> full = await service.QueryFramesAsync(
            new HistoryFrameQuery(baseTs, baseTs + (HotHistoryRing.CapacitySeconds * 1000L), 600));
        await Assert.That(full.IsSuccess).IsTrue();
        await Assert.That(full.Value.Count).IsEqualTo(120);
        await Assert.That(service.HotHitCount).IsEqualTo(hitsBefore + 1).Because("the complete 600 s boundary-aligned window is served from the hot ring");

        hitsBefore = service.HotHitCount;
        missesBefore = service.HotMissCount;
        Result<IReadOnlyList<HistoryFramePoint>> wider = await service.QueryFramesAsync(
            new HistoryFrameQuery(baseTs - 1000, baseTs + (HotHistoryRing.CapacitySeconds * 1000L), 600));
        await Assert.That(wider.IsSuccess).IsTrue();
        await Assert.That(service.HotHitCount).IsEqualTo(hitsBefore).Because("a 601 s window starting before the oldest retained frame falls back");
        await Assert.That(service.HotMissCount).IsEqualTo(missesBefore + 1);

        Result<IReadOnlyList<HistoryFramePoint>> missingBucket = await service.QueryFramesAsync(
            new HistoryFrameQuery(baseTs + 5_000, baseTs + 6_000, 600));
        await Assert.That(missingBucket.IsSuccess).IsTrue();
        HistoryFramePoint missing = await Assert.That(missingBucket.Value).HasSingleItem();
        await Assert.That(missing.CpuPercent).IsNull().Because("a missing source metric stays missing instead of becoming zero");
        await Assert.That(missing.GpuPercent).IsNull();
        await Assert.That(missing.NetworkSendBytesPerSecond).IsNull();

        Result<IReadOnlyList<HistoryFramePoint>> zeroBucket = await service.QueryFramesAsync(
            new HistoryFrameQuery(baseTs + 6_000, baseTs + 7_000, 600));
        await Assert.That(zeroBucket.IsSuccess).IsTrue();
        HistoryFramePoint zero = await Assert.That(zeroBucket.Value).HasSingleItem();
        await Assert.That(zero.CpuPercent).IsEqualTo(0d).Because("a real zero metric stays a valid zero");
        await Assert.That(zero.GpuPercent).IsEqualTo(0d);

        // Sparse sampling covers a much longer wall-clock span in the same 600-frame ring.
        string sparsePath = Path.Combine(_directory, "f01-sparse.sqlite");
        Result<SqliteHistoryStore> sparseOpen = SqliteHistoryStore.TryOpen(sparsePath);
        await Assert.That(sparseOpen.IsSuccess).IsTrue();
        await using SqliteHistoryStore sparseStore = sparseOpen.Value;
        using var sparseRecorder = new HistoryRecorder(sparseStore, settings);
        var sparseService = new HistoryService(sparseStore, sparseRecorder, settings, startMaintenance: false);
        for (int i = 0; i < HotHistoryRing.CapacitySeconds; i++)
        {
            long ts = baseTs + (i * 5_000L);
            sparseRecorder.Hot.Record(
                new HistoryFramePoint(ts, i % 100, 50, 8000, 16000, 5, 2, 1, 100, 200, 3, 80),
                [new HistoryProcessSample(ts, key, "p.exe", i % 100, 1000 + i, 0, 0, 0, null)]);
        }

        long sparseHits = sparseService.HotHitCount;
        long sparseSpan = HotHistoryRing.CapacitySeconds * 5_000L;
        Result<IReadOnlyList<HistoryFramePoint>> sparseResult = await sparseService.QueryFramesAsync(
            new HistoryFrameQuery(baseTs, baseTs + sparseSpan, 600));
        await Assert.That(sparseResult.IsSuccess).IsTrue();
        await Assert.That(sparseResult.Value.Count).IsGreaterThan(0);
        await Assert.That(sparseService.HotHitCount).IsEqualTo(sparseHits + 1)
            .Because("coverage is based on actual retained timestamps rather than a fixed 600 s wall-time limit");
        Result<IReadOnlyList<HistoryFramePoint>> sparseWider = await sparseService.QueryFramesAsync(
            new HistoryFrameQuery(baseTs - 1_000, baseTs + sparseSpan, 600));
        await Assert.That(sparseWider.IsSuccess).IsTrue();
        await Assert.That(sparseService.HotHitCount).IsEqualTo(sparseHits + 1).Because("sparse data still falls back once the start precedes the oldest frame");
    }

    [Test]
    public async Task Hot_ring_allocates_sample_slots_by_actual_count_and_releases_or_shrinks_them()
    {
        var ring = new HotHistoryRing();
        long baseTs = 1_800_000_000_000;
        var large = new HistoryProcessSample[HotHistoryRing.MaxSamplesPerFrame];
        for (int i = 0; i < large.Length; i++)
        {
            large[i] = new HistoryProcessSample(baseTs, new ProcessKey((uint)(i + 1), 1000 + i), "burst.exe", 1, 1000, 0, 0, 0, null);
        }

        await Assert.That(ring.Record(new HistoryFramePoint(baseTs, 10, 50, 8000, 16000, 0, 0, 0, 0, 0, 0, 100), large)).IsTrue();
        await Assert.That(ring.AllocatedSampleArrayCount).IsEqualTo(1);
        await Assert.That(ring.AllocatedSampleCapacity).IsEqualTo(HotHistoryRing.MaxSamplesPerFrame);

        // Empty frames never allocate sample arrays; once the large slot wraps it is released.
        for (int i = 1; i <= HotHistoryRing.CapacitySeconds; i++)
        {
            await Assert.That(ring.Record(new HistoryFramePoint(baseTs + i * 1000L, 10, 50, 8000, 16000, 0, 0, 0, 0, 0, 0, 100), [])).IsTrue();
        }

        await Assert.That(ring.Count).IsEqualTo(HotHistoryRing.CapacitySeconds);
        await Assert.That(ring.AllocatedSampleArrayCount).IsEqualTo(0);
        await Assert.That(ring.AllocatedSampleCapacity).IsEqualTo(0);

        // A smaller frame reusing a large slot shrinks instead of retaining the burst capacity.
        var small = new[]
        {
            new HistoryProcessSample(baseTs + 601_000L, new ProcessKey(1, 1001), "small.exe", 1, 1000, 0, 0, 0, null),
            new HistoryProcessSample(baseTs + 601_000L, new ProcessKey(2, 1002), "small2.exe", 2, 2000, 0, 0, 0, null),
        };
        await Assert.That(ring.Record(new HistoryFramePoint(baseTs + 601_000L, 20, 50, 8000, 16000, 0, 0, 0, 0, 0, 0, 100), small)).IsTrue();
        await Assert.That(ring.AllocatedSampleArrayCount).IsEqualTo(1);
        await Assert.That(ring.AllocatedSampleCapacity).IsLessThanOrEqualTo(8);
        IReadOnlyList<HistoryProcessSample> queried = ring.QuerySamples(new ProcessKey(1, 1001), baseTs + 601_000L, baseTs + 602_000L, 10);
        await Assert.That(queried.Count).IsEqualTo(1);
        await Assert.That(ring.QuerySamples(new ProcessKey(2, 1002), baseTs + 601_000L, baseTs + 602_000L, 10).Count).IsEqualTo(1);
    }

    [Test]
    public async Task Recorder_accumulates_bucket_intervals_and_emits_short_lived_processes()
    {
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath);
        await Assert.That(opened.IsSuccess).IsTrue();
        await using SqliteHistoryStore store = opened.Value;
        var time = new ManualTimeProvider();
        var source = new FakeProcessSource
        {
            Cpu = new CpuSystemMetrics { TotalPercent = MetricValue<double>.Valid(10), LogicalProcessorCount = 4 },
            Memory = new MemorySystemMetrics
            {
                TotalBytes = MetricValue<long>.Valid(16_000),
                AvailableBytes = MetricValue<long>.Valid(8_000),
                UsedBytes = MetricValue<long>.Valid(8_000),
            },
        };
        var network = new FakePerProcessNetworkSource();
        var keyA = new ProcessKey(200, 2200);
        var keyB = new ProcessKey(201, 2201);
        var keyC = new ProcessKey(202, 2202);
        var keyShort = new ProcessKey(203, 2203);
        var settings = new HistorySettings
        {
            TopProcessCount = 1,
            WatchedProcesses = [new HistoryWatchEntry(keyC, "procC.exe", 0)],
        };
        var sampler = new SamplingCoordinator(
            new SamplingSources(source, PerProcessNetwork: network),
            new SnapshotStore(),
            time,
            new SamplingOptions { ForegroundIntervalSeconds = 1 });
        using var recorder = new HistoryRecorder(store, settings);
        recorder.UpdateWatched(settings.WatchedProcesses);
        recorder.Attach(sampler);

        static RawProcessSample Sample(ProcessKey key, string name, long cpuTicks, long memoryBytes) => new(
            key,
            0,
            name,
            null,
            cpuTicks,
            1,
            10,
            8,
            1,
            memoryBytes,
            memoryBytes,
            memoryBytes,
            0,
            0,
            0,
            0,
            0,
            0,
            false,
            false,
            false,
            false);

        long baseTs = time.GetUtcNow().ToUnixTimeMilliseconds();
        (int Second, bool IncludeShort, double NetA)[] schedule = [(0, false, 0), (1, true, 2), (2, true, 4), (3, false, 8), (5, false, 0)];
        int elapsedSecond = 0;
        foreach ((int second, bool includeShort, double netA) in schedule)
        {
            time.Advance(TimeSpan.FromSeconds(second - elapsedSecond));
            elapsedSecond = second;
            source.Processes.Clear();
            long memoryA = second switch { 0 => 500, 5 => 4000, _ => second * 1000L };
            source.Processes.Add(Sample(keyA, "procA.exe", second * 40_000_000L, memoryA));
            source.Processes.Add(Sample(keyB, "procB.exe", second * 10_000_000L, 100));
            source.Processes.Add(Sample(keyC, "procC.exe", second * 1_000_000L, 500));
            if (includeShort)
            {
                source.Processes.Add(Sample(keyShort, "procS.exe", second * 1_000_000L, second * 1000L));
            }

            network.Batch = new PerProcessNetworkBatch(
                new Dictionary<uint, NetworkRateSample>
                {
                    [keyA.Pid] = new NetworkRateSample(netA, 0, (long)(netA * 125_000), 0),
                },
                0,
                0,
                IsReady: second > 0);
            await sampler.SampleOnceAsync();
            await sampler.FlushNotificationsAsync();
        }

        await store.FlushAsync();
        Result<IReadOnlyList<HistoryProcessAggregate>> processes = await store.QueryProcessesAsync(
            new HistoryProcessQuery(baseTs + 500, baseTs + 6000, 10));
        await Assert.That(processes.IsSuccess).IsTrue();
        HistoryProcessAggregate? aggregateA = processes.Value.FirstOrDefault(p => p.Name == "procA.exe");
        await Assert.That(aggregateA).IsNotNull();
        await Assert.That(aggregateA!.AverageMemoryBytes).IsEqualTo(2800L).Because("memory is weighted by the actual 1/1/1/2 second sample intervals");
        await Assert.That(aggregateA.NetworkBytes).IsNotNull();
        await Assert.That(aggregateA.NetworkBytes!.Value).IsCloseTo(1_750_000d, 0.01d).Because("network bytes integrate actual rates across the bucket instead of multiplying the last rate by the bucket width");
        await Assert.That(processes.Value.Any(p => p.Key == keyC)).IsTrue().Because("watched processes are included regardless of Top-N");
        await Assert.That(processes.Value.Any(p => p.Key == keyB)).IsFalse().Because("TopProcessCount=1 keeps only the highest ranked active process");

        Result<IReadOnlyList<HistoryProcessSample>> shortSamples = await store.QueryProcessSamplesAsync(
            new HistoryProcessSamplesQuery(keyShort, baseTs, baseTs + 6000, 10));
        await Assert.That(shortSamples.IsSuccess).IsTrue();
        await Assert.That(shortSamples.Value.Count).IsEqualTo(1).Because("a short-lived process is closed into the bucket even though it exited before the 5 s boundary");
        await Assert.That(shortSamples.Value[0].MemoryBytes).IsEqualTo(1500L);
        await Assert.That(shortSamples.Value[0].TimestampUnixMs).IsEqualTo(baseTs + 2000);
    }

    [Test]
    public async Task Hot_ring_keeps_ten_minutes_and_aggregates_processes()
    {
        var ring = new HotHistoryRing();
        long baseTs = 1_800_000_000_000;
        for (int i = 0; i < 650; i++)
        {
            long ts = baseTs + i * 1000L;
            HistoryProcessSample sample = new(ts, Key(5), "hotproc", i % 100, 1000 + i, 0, 0, 0, null);
            ring.Record(new HistoryFramePoint(ts, i % 100, 50, 8000, 16000, 0, 0, 0, 0, 0, 0, 100), [sample]);
        }

        await Assert.That(ring.Count).IsEqualTo(HotHistoryRing.CapacitySeconds);
        await Assert.That(ring.OldestTimestampUnixMs).IsEqualTo(baseTs + 50_000L);
        IReadOnlyList<HistoryFramePoint> frames = ring.QueryFrames(baseTs + 50_000L, baseTs + 650_000L);
        await Assert.That(frames.Count).IsEqualTo(600);
        await Assert.That(frames[0].TimestampUnixMs).IsEqualTo(baseTs + 50_000L);

        IReadOnlyList<HistoryProcessAggregate> processes = ring.QueryProcesses(baseTs + 50_000L, baseTs + 650_000L, 5);
        await Assert.That(processes.Count).IsEqualTo(1);
        await Assert.That(processes[0].Name).IsEqualTo("hotproc");
        await Assert.That(processes[0].SampleCount).IsEqualTo(600);
    }

    [Test]
    public async Task Event_detector_requires_sustained_condition_and_applies_cooldown()
    {
        var detector = new HistoryEventDetector();
        long baseTs = 1_800_000_000_000;
        var top = new HistoryProcessSample(baseTs, Key(3), "busy", 98, 1000, 0, 0, 0, null);

        // A single spike must not trigger.
        List<HistoryEvent>? spike = detector.Observe(new HistoryFramePoint(baseTs, 99, 40, 8000, 16000, 0, 0, 0, 0, 0, 0, 100), top, baseTs);
        await Assert.That(spike).IsNull();
        detector.Reset();

        List<HistoryEvent>? triggered = null;
        for (int i = 0; i <= 6; i++)
        {
            long ts = baseTs + i * 1000L;
            List<HistoryEvent>? events = detector.Observe(new HistoryFramePoint(ts, 99, 40, 8000, 16000, 0, 0, 0, 0, 0, 0, 100), top, ts);
            if (events is not null && events.Count > 0)
            {
                triggered = events;
                break;
            }
        }

        await Assert.That(triggered).IsNotNull();
        await Assert.That(triggered!.Any(e => e.Kind == HistoryEventKind.CpuHigh && e.Severity == HistoryEventSeverity.Critical)).IsTrue();
        await Assert.That(triggered[0].TopProcessName).IsEqualTo("busy");
        await Assert.That(triggered[0].TopProcess).IsEqualTo(Key(3));

        // Cooldown suppresses immediate re-trigger.
        List<HistoryEvent>? second = null;
        for (int i = 7; i <= 20; i++)
        {
            long ts = baseTs + i * 1000L;
            List<HistoryEvent>? events = detector.Observe(new HistoryFramePoint(ts, 99, 40, 8000, 16000, 0, 0, 0, 0, 0, 0, 100), top, ts);
            if (events is not null && events.Any(e => e.Kind == HistoryEventKind.CpuHigh))
            {
                second = events;
            }
        }

        await Assert.That(second).IsNull();
    }

    [Test]
    public async Task Event_detector_emits_memory_disk_gpu_and_nodata_events()
    {
        var detector = new HistoryEventDetector();
        long baseTs = 1_800_000_000_000;
        var events = new List<HistoryEvent>();
        for (int i = 0; i <= 12; i++)
        {
            long ts = baseTs + i * 1000L;
            var frame = new HistoryFramePoint(ts, 20, 95, 500, 16000, 95, 40, 5, 0, 0, 95, 50);
            List<HistoryEvent>? found = detector.Observe(frame, null, ts);
            if (found is not null)
            {
                events.AddRange(found);
            }
        }

        await Assert.That(events.Any(e => e.Kind == HistoryEventKind.MemoryPressure)).IsTrue();
        await Assert.That(events.Any(e => e.Kind == HistoryEventKind.DiskSlow)).IsTrue();
        await Assert.That(events.Any(e => e.Kind == HistoryEventKind.GpuHigh)).IsTrue();

        List<HistoryEvent>? noData = detector.Observe(new HistoryFramePoint(baseTs + 100_000L, 10, 40, 8000, 16000, 0, 0, 0, 0, 0, 0, 100), null, baseTs + 100_000L);
        await Assert.That(noData is not null && noData.Any(e => e.Kind == HistoryEventKind.NoData)).IsTrue();
    }

    [Test]
    public async Task Recorder_captures_hot_ring_and_warm_frames_with_lifecycle()
    {
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath);
        await Assert.That(opened.IsSuccess).IsTrue();
        await using SqliteHistoryStore store = opened.Value;
        var settings = new HistorySettings();
        var time = new ManualTimeProvider();
        var source = new FakeProcessSource
        {
            Cpu = new CpuSystemMetrics { TotalPercent = MetricValue<double>.Valid(25), LogicalProcessorCount = 4 },
            Memory = new MemorySystemMetrics
            {
                TotalBytes = MetricValue<long>.Valid(16_000),
                AvailableBytes = MetricValue<long>.Valid(8_000),
                UsedBytes = MetricValue<long>.Valid(8_000),
            },
        };
        source.Processes.Add(new RawProcessSample(
            Key(100), 4, "demo", @"C:\demo.exe", 1000, 3, 10, 8, 1, 2048, 2048, 0, 0, 0, 0, 0, 0, 0, false, false, false, false, false, null, null));
        source.Processes.Add(new RawProcessSample(
            new ProcessKey(0, 0), 0, "System Idle Process", null, 99_000_000, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, true, false, false, false, false, null, null));
        var sampler = new SamplingCoordinator(
            new SamplingSources(source),
            new SnapshotStore(),
            time,
            new SamplingOptions { ForegroundIntervalSeconds = 1 });
        using var recorder = new HistoryRecorder(store, settings);
        recorder.Attach(sampler);
        await using var service = new HistoryService(store, recorder, settings, time, startMaintenance: false);

        long baseTs = time.GetUtcNow().ToUnixTimeMilliseconds();
        await sampler.SampleOnceAsync();
        await sampler.FlushNotificationsAsync();
        time.Advance(TimeSpan.FromSeconds(1));
        await sampler.SampleOnceAsync();
        await sampler.FlushNotificationsAsync();
        time.Advance(TimeSpan.FromSeconds(4));
        await sampler.SampleOnceAsync();
        await sampler.FlushNotificationsAsync();
        await store.FlushAsync();

        await Assert.That(recorder.Hot.Count).IsEqualTo(3);
        await Assert.That(service.QueryHotFrames(baseTs - 1000, baseTs + 10_000).Count).IsEqualTo(3);
        Result<IReadOnlyList<HistoryFramePoint>> frames = await service.QueryFramesAsync(new HistoryFrameQuery(baseTs - 1000, baseTs + 10_000, 600));
        await Assert.That(frames.IsSuccess).IsTrue();
        await Assert.That(frames.Value.Count).IsEqualTo(2);

        Result<IReadOnlyList<HistoryProcessLifecycle>> lifecycle = await service.QueryLifecycleAsync(new HistoryLifecycleQuery(baseTs - 1000, baseTs + 10_000));
        await Assert.That(lifecycle.IsSuccess).IsTrue();
        await Assert.That(lifecycle.Value.Count).IsEqualTo(1);
        await Assert.That(lifecycle.Value[0].Name).IsEqualTo("demo");
        await Assert.That(lifecycle.Value[0].Path).IsEqualTo(@"C:\demo.exe");

        Result<IReadOnlyList<HistoryProcessAggregate>> processes = await service.QueryProcessesAsync(new HistoryProcessQuery(baseTs - 1000, baseTs + 10_000, 10));
        await Assert.That(processes.IsSuccess).IsTrue();
        await Assert.That(processes.Value.Count).IsEqualTo(1);
        await Assert.That(processes.Value[0].Name).IsEqualTo("demo");
    }

    [Test]
    public async Task Stored_history_and_hot_ring_queries_ignore_system_idle_rows()
    {
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath);
        await Assert.That(opened.IsSuccess).IsTrue();
        await using SqliteHistoryStore store = opened.Value;
        long baseTs = 1_800_000_000_000;
        var frame = new HistoryFramePoint(baseTs, 20, 40, 8_000, 16_000, 12, 4, 0.5, 1000, 2000, 5, 80);
        var idleKey = new ProcessKey(0, 0);
        var demoKey = Key(100);
        var idleSample = new HistoryProcessSample(baseTs, idleKey, "System Idle Process", 95, 0, 100, null, null, ProcessPowerLevel.Medium);
        var demoSample = new HistoryProcessSample(baseTs, demoKey, "demo.exe", 5, 4096, 100, null, null, ProcessPowerLevel.Low);
        await store.AppendAsync(new HistoryWriteBatch(
            frame,
            [idleSample, demoSample],
            Lifecycle:
            [
                new HistoryProcessLifecycle(idleKey, "System Idle Process", baseTs, null, 0, null, null, null, IsRedacted: true),
                new HistoryProcessLifecycle(demoKey, "demo.exe", baseTs, null, 0, @"C:\demo.exe", null, null, IsRedacted: true),
            ]));

        Result<IReadOnlyList<HistoryProcessAggregate>> stored = await store.QueryProcessesAsync(new HistoryProcessQuery(baseTs - 1000, baseTs + 10_000, 10));
        await Assert.That(stored.IsSuccess).IsTrue();
        await Assert.That(stored.Value.Count).IsEqualTo(1);
        await Assert.That(stored.Value[0].Name).IsEqualTo("demo.exe");

        Result<IReadOnlyList<HistoryProcessLifecycle>> lifecycle = await store.QueryLifecycleAsync(new HistoryLifecycleQuery(baseTs - 1000, baseTs + 10_000));
        await Assert.That(lifecycle.IsSuccess).IsTrue();
        await Assert.That(lifecycle.Value.Count).IsEqualTo(1);
        await Assert.That(lifecycle.Value[0].Name).IsEqualTo("demo.exe");

        await store.AppendAsync(new HistoryWriteBatch(
            frame,
            [],
            Events:
            [
                new HistoryEvent(baseTs + 5_000, HistoryEventKind.CpuHigh, HistoryEventSeverity.Warning, "CPU 持续偏高", "detail", 20, idleKey, "System Idle Process"),
                new HistoryEvent(baseTs + 6_000, HistoryEventKind.CpuHigh, HistoryEventSeverity.Warning, "CPU 持续偏高", "detail", 20, demoKey, "demo.exe"),
            ]));
        Result<IReadOnlyList<HistoryEvent>> events = await store.QueryEventsAsync(new HistoryEventQuery(baseTs - 1000, baseTs + 10_000, 10));
        await Assert.That(events.IsSuccess).IsTrue();
        await Assert.That(events.Value.Count).IsEqualTo(2);
        HistoryEvent legacyIdleEvent = events.Value.Single(e => e.TimestampUnixMs == baseTs + 5_000);
        await Assert.That(legacyIdleEvent.TopProcessKey).IsNull();
        await Assert.That(legacyIdleEvent.TopProcessName).IsNull();
        HistoryEvent realEvent = events.Value.Single(e => e.TimestampUnixMs == baseTs + 6_000);
        await Assert.That(realEvent.TopProcessKey).IsEqualTo(demoKey);
        await Assert.That(realEvent.TopProcessName).IsEqualTo("demo.exe");

        var ring = new HotHistoryRing();
        ring.Record(frame, [idleSample, demoSample]);
        IReadOnlyList<HistoryProcessAggregate> hot = ring.QueryProcesses(baseTs - 1000, baseTs + 10_000, 10);
        await Assert.That(hot.Count).IsEqualTo(1);
        await Assert.That(hot[0].Name).IsEqualTo("demo.exe");
    }

    [Test]
    public async Task Write_failure_is_reported_retried_and_not_counted_as_written()
    {
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath);
        await Assert.That(opened.IsSuccess).IsTrue();
        await using SqliteHistoryStore store = opened.Value;

        await using (var control = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = DbPath,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false,
        }.ToString()))
        {
            control.Open();
            using SqliteCommand trigger = control.CreateCommand();
            trigger.CommandText = "CREATE TRIGGER fail_frames BEFORE INSERT ON frames BEGIN SELECT RAISE(ABORT, 'injected'); END;";
            trigger.ExecuteNonQuery();
        }

        long ts = 1_800_000_000_000;
        Result<bool> failed = await store.AppendAsync(new HistoryWriteBatch(
            new HistoryFramePoint(ts, 10, 50, 8_000, 16_000, 0, 0, 0, 0, 0, 0, 100)));
        await Assert.That(failed.IsSuccess).IsFalse();
        await Assert.That(store.WrittenBatches).IsEqualTo(0);
        await Assert.That(store.FailedWrites).IsGreaterThanOrEqualTo(1);
        await Assert.That(store.RetriedWrites).IsGreaterThanOrEqualTo(1);

        Result<HistoryStatus> status = await store.GetStatusAsync();
        await Assert.That(status.IsSuccess).IsTrue();
        await Assert.That(status.Value.PartialData).IsTrue();
        await Assert.That(status.Value.FailedWrites).IsGreaterThanOrEqualTo(1);
        await Assert.That(status.Value.LastError).IsNotNull();

        await using (var control = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = DbPath,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false,
        }.ToString()))
        {
            control.Open();
            using SqliteCommand drop = control.CreateCommand();
            drop.CommandText = "DROP TRIGGER fail_frames;";
            drop.ExecuteNonQuery();
        }

        Result<bool> recovered = await store.AppendAsync(new HistoryWriteBatch(
            new HistoryFramePoint(ts + 5_000, 20, 50, 8_000, 16_000, 0, 0, 0, 0, 0, 0, 100)));
        await Assert.That(recovered.IsSuccess).IsTrue();
        await Assert.That(store.WrittenBatches).IsEqualTo(1);

        // The failure stays observable after recovery instead of being silently cleared.
        Result<HistoryStatus> after = await store.GetStatusAsync();
        await Assert.That(after.IsSuccess).IsTrue();
        await Assert.That(after.Value.PartialData).IsTrue();
        await Assert.That(after.Value.LastError).IsNotNull();
        await Assert.That(after.Value.FailedWrites).IsGreaterThanOrEqualTo(1);
    }

    [Test]
    public async Task Capacity_cleanup_deletes_only_needed_oldest_data_and_shrinks_file()
    {
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath, queueCapacity: 256);
        await Assert.That(opened.IsSuccess).IsTrue();
        await using SqliteHistoryStore store = opened.Value;

        long now = 1_800_000_000_000;
        const int days = 6;
        const int pointsPerDay = 24;
        long firstTs = now - (days * 86_400_000L);
        for (int day = 0; day < days; day++)
        {
            long dayStart = firstTs + (day * 86_400_000L);
            for (int p = 0; p < pointsPerDay; p++)
            {
                long ts = dayStart + (p * 3_600_000L);
                var samples = new HistoryProcessSample[24];
                for (int s = 0; s < samples.Length; s++)
                {
                    samples[s] = new HistoryProcessSample(
                        ts,
                        Key((uint)(s + 1), 10_000 + s),
                        "proc-" + s.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        5 + s,
                        100_000 + (s * 4096L),
                        100,
                        0.5,
                        1,
                        ProcessPowerLevel.Low);
                }

                await Assert.That(store.TryEnqueue(new HistoryWriteBatch(
                    new HistoryFramePoint(ts, 20, 50, 8_000, 16_000, 10, 2, 1, 100, 200, 5, 80),
                    samples))).IsTrue();
            }
        }

        await Assert.That((await store.FlushAsync()).IsSuccess).IsTrue();
        await using (var check = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DbPath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
        {
            check.Open();
            using SqliteCommand vacuum = check.CreateCommand();
            vacuum.CommandText = "PRAGMA auto_vacuum;";
            await Assert.That(Convert.ToInt64(vacuum.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture)).IsEqualTo(2L);
        }

        // Consolidate WAL into the main file first so the capacity baseline reflects on-disk size.
        Result<HistoryRetentionResult> baseline = await store.ApplyRetentionAsync(
            new HistoryRetentionRequest(now, RetentionDays: 30, MaxSizeBytes: long.MaxValue / 2, AggregateMinutes: false));
        await Assert.That(baseline.IsSuccess).IsTrue();
        long sizeBefore = baseline.Value.SizeBytesAfter;
        int framesBefore = (await store.GetStatusAsync()).Value.FrameCount;
        long target = sizeBefore - (sizeBefore / 6);
        Result<HistoryRetentionResult> retention = await store.ApplyRetentionAsync(
            new HistoryRetentionRequest(now, RetentionDays: 30, MaxSizeBytes: target, AggregateMinutes: false));
        await Assert.That(retention.IsSuccess).IsTrue();
        await Assert.That(retention.Value.DeletedFrames).IsGreaterThan(0);
        await Assert.That(retention.Value.DeletedFrames).IsLessThan(framesBefore);
        await Assert.That(retention.Value.SizeBytesAfter).IsLessThan(sizeBefore);
        await Assert.That(retention.Value.SizeTargetMet).IsTrue();

        // Newest data survives capacity cleanup.
        Result<IReadOnlyList<HistoryFramePoint>> newest = await store.QueryFramesAsync(
            new HistoryFrameQuery(now - 86_400_000L, now + 1_000, MaxPoints: 600));
        await Assert.That(newest.IsSuccess).IsTrue();
        await Assert.That(newest.Value.Count).IsGreaterThan(0);
        long newestTs = newest.Value[^1].TimestampUnixMs;
        await Assert.That(newestTs).IsGreaterThan(now - 2 * 86_400_000L);
    }

    [Test]
    public async Task Stored_process_network_bytes_use_recorded_sample_intervals()
    {
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath);
        await Assert.That(opened.IsSuccess).IsTrue();
        await using SqliteHistoryStore store = opened.Value;
        long baseTs = 1_800_000_000_000;
        var key = Key(42);
        await store.AppendAsync(new HistoryWriteBatch(
            new HistoryFramePoint(baseTs, 10, 50, 8_000, 16_000, 0, 0, 0, 0, 0, 0, 100),
            [new HistoryProcessSample(baseTs, key, "net.exe", 5, 1024, 0, 2.0, 0, null, IntervalSeconds: 1.0)]));
        await store.AppendAsync(new HistoryWriteBatch(
            new HistoryFramePoint(baseTs + 1_000, 12, 50, 8_000, 16_000, 0, 0, 0, 0, 0, 0, 100),
            [new HistoryProcessSample(baseTs + 1_000, key, "net.exe", 6, 1024, 0, 4.0, 0, null, IntervalSeconds: 0.5)]));

        Result<IReadOnlyList<HistoryProcessAggregate>> processes = await store.QueryProcessesAsync(
            new HistoryProcessQuery(baseTs - 1_000, baseTs + 5_000, 10));
        await Assert.That(processes.IsSuccess).IsTrue();
        await Assert.That(processes.Value.Count).IsEqualTo(1);
        // 2 Mbps × 1 s + 4 Mbps × 0.5 s, in bytes (1000-base): 250000 + 250000 = 500000.
        await Assert.That(processes.Value[0].NetworkBytes).IsEqualTo(500_000d);

        Result<IReadOnlyList<HistoryProcessSample>> samples = await store.QueryProcessSamplesAsync(
            new HistoryProcessSamplesQuery(key, baseTs - 1_000, baseTs + 5_000, 10));
        await Assert.That(samples.IsSuccess).IsTrue();
        await Assert.That(samples.Value.Count).IsEqualTo(2);
        await Assert.That(samples.Value[0].IntervalSeconds).IsEqualTo(1.0);
        await Assert.That(samples.Value[1].IntervalSeconds).IsEqualTo(0.5);
    }

    [Test]
    public async Task Hot_ring_integrates_network_bytes_over_actual_sample_interval()
    {
        var ring = new HotHistoryRing();
        var key = Key(9);
        var frame1 = new HistoryFramePoint(10_000, 10, 50, 8_000, 16_000, 0, 0, 0, 0, 0, 0, 100);
        var sample1 = new HistoryProcessSample(10_000, key, "net.exe", 1, 100, 0, 2.0, 0, null, IntervalSeconds: 1.0);
        await Assert.That(ring.Record(frame1, [sample1])).IsTrue();
        var frame2 = new HistoryFramePoint(13_000, 12, 50, 8_000, 16_000, 0, 0, 0, 0, 0, 0, 100);
        var sample2 = new HistoryProcessSample(13_000, key, "net.exe", 2, 100, 0, 4.0, 0, null, IntervalSeconds: 0.5);
        await Assert.That(ring.Record(frame2, [sample2])).IsTrue();

        IReadOnlyList<HistoryProcessAggregate> hot = ring.QueryProcesses(0, 20_000, 10);
        await Assert.That(hot.Count).IsEqualTo(1);
        await Assert.That(hot[0].NetworkBytes).IsEqualTo(500_000d);
    }

    [Test]
    public async Task Hot_ring_keeps_timestamps_monotonic_and_clears_sample_references()
    {
        var ring = new HotHistoryRing();
        var key = Key(7);
        var frame1 = new HistoryFramePoint(10_000, 10, 50, 8_000, 16_000, 0, 0, 0, 0, 0, 0, 100);
        var sample1 = new HistoryProcessSample(10_000, key, "old-name", 10, 100, 0, 0, 0, null);
        await Assert.That(ring.Record(frame1, [sample1])).IsTrue();
        // Duplicate/older timestamp is rejected without overwriting history.
        await Assert.That(ring.Record(frame1, [sample1])).IsFalse();
        await Assert.That(ring.Count).IsEqualTo(1);

        var frame2 = new HistoryFramePoint(15_000, 20, 50, 8_000, 16_000, 0, 0, 0, 0, 0, 0, 100);
        await Assert.That(ring.Record(frame2, [])).IsTrue();
        await Assert.That(ring.Count).IsEqualTo(2);
        ring.Clear();
        await Assert.That(ring.Count).IsEqualTo(0);
        await Assert.That(ring.QueryFrames(0, 100_000).Count).IsEqualTo(0);
    }

    [Test]
    public async Task Redactor_removes_command_line_secrets()
    {
        await Assert.That(SensitiveDataRedactor.RedactCommandLine(@"app.exe --password=secret --token abc --url https://user:pw@host/path?api_key=k&x=1"))
            .IsEqualTo("app.exe --password=*** --token *** --url https://user:***@host/path?api_key=***&x=1");
        await Assert.That(SensitiveDataRedactor.RedactCommandLine("tool --mode=fast")).IsEqualTo("tool --mode=fast");
    }

    [Test]
    public async Task Export_by_range_excludes_out_of_range_lifecycle_and_redacts_before_writing()
    {
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath);
        await Assert.That(opened.IsSuccess).IsTrue();
        await using SqliteHistoryStore store = opened.Value;
        long t0 = 1_800_000_000_000;
        await store.AppendAsync(new HistoryWriteBatch(
            new HistoryFramePoint(t0 - 50_000, 10, 40, 8000, 16000, 0, 0, 0, 0, 0, 0, 100),
            [new HistoryProcessSample(t0 - 50_000, Key(1), "outside", 10, 1000, 0, 0, 0, null)],
            Lifecycle:
            [
                new HistoryProcessLifecycle(Key(1), "outside", t0 - 60_000, t0 - 40_000, 0, @"C:\outside\a.exe", "a --token=x", "OUTUSER", IsRedacted: false),
            ]));
        await store.AppendAsync(new HistoryWriteBatch(
            new HistoryFramePoint(t0, 20, 50, 8000, 16000, 0, 0, 0, 0, 0, 0, 90),
            [new HistoryProcessSample(t0, Key(2), "inside", 20, 2000, 0, 0, 0, null)],
            Lifecycle:
            [
                new HistoryProcessLifecycle(Key(2), "inside", t0 - 1_000, t0 + 5_000, 0, @"C:\secret\inside.exe", "inside --password=x", "SECRETUSER", IsRedacted: false),
                new HistoryProcessLifecycle(Key(3), "active", t0 - 5_000, null, 0, @"C:\secret\active.exe", "active --token=y", "SECRETUSER", IsRedacted: false),
            ],
            Events:
            [
                new HistoryEvent(t0 + 100, HistoryEventKind.CpuHigh, HistoryEventSeverity.Warning, "inside event", "detail", 1, Key(2), "inside"),
                new HistoryEvent(t0 + 50_000, HistoryEventKind.CpuHigh, HistoryEventSeverity.Warning, "outside event", "detail", 1, Key(2), "inside"),
            ]));
        await store.AppendAsync(new HistoryWriteBatch(new HistoryFramePoint(t0 + 50_000, 30, 60, 8000, 16000, 0, 0, 0, 0, 0, 0, 80)));

        string exportPath = Path.Combine(_directory, "ranged.wtrace");
        Result<HistoryExportResult> exported = await store.ExportWtTraceAsync(
            new HistoryExportRequest(exportPath, t0 - 1_000, t0 + 10_000, RedactSensitive: true, Overwrite: true));
        await Assert.That(exported.IsSuccess).IsTrue();
        await Assert.That(exported.Value.Success).IsTrue();

        using ZipArchive archive = ZipFile.OpenRead(exportPath);
        ZipArchiveEntry dbEntry = archive.GetEntry("history.db")!;
        string extracted = Path.Combine(_directory, "ranged.db");
        dbEntry.ExtractToFile(extracted, overwrite: true);
        Result<SqliteHistoryStore> importedResult = SqliteHistoryStore.TryOpenReadOnly(extracted);
        await Assert.That(importedResult.IsSuccess).IsTrue();
        await using SqliteHistoryStore imported = importedResult.Value;
        Result<HistoryStatus> exportedStatus = await imported.GetStatusAsync();
        await Assert.That(exportedStatus.IsSuccess).IsTrue();
        await Assert.That(exportedStatus.Value.FrameCount).IsEqualTo(1);
        await Assert.That(exportedStatus.Value.SampleCount).IsEqualTo(1);
        await Assert.That(exportedStatus.Value.EventCount).IsEqualTo(1);
        await Assert.That(exportedStatus.Value.LifecycleCount).IsEqualTo(2);
        Result<IReadOnlyList<HistoryProcessLifecycle>> lifecycle = await imported.QueryLifecycleAsync(new HistoryLifecycleQuery(t0 - 100_000, t0 + 100_000, 100));
        await Assert.That(lifecycle.IsSuccess).IsTrue();
        await Assert.That(lifecycle.Value.Count).IsEqualTo(2);
        await Assert.That(lifecycle.Value.Any(l => l.Name == "outside")).IsFalse();
        foreach (HistoryProcessLifecycle item in lifecycle.Value)
        {
            await Assert.That(item.Path).IsNull();
            await Assert.That(item.CommandLine).IsNull();
            await Assert.That(item.UserName).IsNull();
            await Assert.That(item.IsRedacted).IsTrue();
        }
    }

    [Test]
    public async Task Retention_keeps_active_lifecycle_and_upsert_clears_stale_end_time()
    {
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath);
        await Assert.That(opened.IsSuccess).IsTrue();
        await using SqliteHistoryStore store = opened.Value;
        long now = 1_800_000_000_000;
        long old = now - (10L * 86_400_000L);
        await store.AppendAsync(new HistoryWriteBatch(
            Lifecycle:
            [
                new HistoryProcessLifecycle(Key(10), "long-running", old, null, 0, @"C:\long.exe", null, null, IsRedacted: true),
                new HistoryProcessLifecycle(Key(11), "ended-old", old, old + 1000, 0, @"C:\ended.exe", null, null, IsRedacted: true),
            ]));
        Result<HistoryRetentionResult> retained = await store.ApplyRetentionAsync(new HistoryRetentionRequest(now, 7, HistorySettings.DefaultMaxSizeBytes, true));
        await Assert.That(retained.IsSuccess).IsTrue();
        Result<IReadOnlyList<HistoryProcessLifecycle>> lifecycle = await store.QueryLifecycleAsync(new HistoryLifecycleQuery(now - (20L * 86_400_000L), now + 1000, 100));
        await Assert.That(lifecycle.IsSuccess).IsTrue();
        await Assert.That(lifecycle.Value.Any(l => l.Name == "long-running" && l.EndUnixMs is null && l.Path == @"C:\long.exe")).IsTrue();
        await Assert.That(lifecycle.Value.Any(l => l.Name == "ended-old")).IsFalse();

        // A false exit end time written for an active identity is cleared by a later start upsert
        // while existing path/command/user fields are preserved.
        long ts = now - 1000;
        await store.AppendAsync(new HistoryWriteBatch(
            Lifecycle:
            [
                new HistoryProcessLifecycle(Key(12), "reappear", ts, null, 0, @"C:\reappear.exe", "reappear --flag", "DOMAIN\\u", IsRedacted: true),
            ]));
        await store.AppendAsync(new HistoryWriteBatch(
            Lifecycle:
            [
                new HistoryProcessLifecycle(Key(12), "reappear", ts, ts + 500, 0, null, null, null, IsRedacted: true),
            ]));
        await store.AppendAsync(new HistoryWriteBatch(
            Lifecycle:
            [
                new HistoryProcessLifecycle(Key(12), "reappear", ts, null, 0, null, null, null, IsRedacted: true),
            ]));
        Result<IReadOnlyList<HistoryProcessLifecycle>> cleared = await store.QueryLifecycleAsync(new HistoryLifecycleQuery(now - 10_000, now + 10_000, 100));
        HistoryProcessLifecycle? reappear = cleared.Value.FirstOrDefault(l => l.Name == "reappear");
        await Assert.That(reappear).IsNotNull();
        await Assert.That(reappear!.EndUnixMs).IsNull();
        await Assert.That(reappear.Path).IsEqualTo(@"C:\reappear.exe");
        await Assert.That(reappear.CommandLine).IsEqualTo("reappear --flag");
        await Assert.That(reappear.UserName).IsEqualTo("DOMAIN\\u");
    }

    [Test]
    public async Task Queued_old_batches_are_flushed_before_delete_and_do_not_resurrect()
    {
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath);
        await Assert.That(opened.IsSuccess).IsTrue();
        await using SqliteHistoryStore store = opened.Value;
        long ts = 1_800_000_000_000;
        for (int i = 0; i < 8; i++)
        {
            await Assert.That(store.TryEnqueue(Batch(ts + (i * 5000), 1, "old", 10, 1000))).IsTrue();
        }

        Result<HistoryDeleteResult> deleted = await store.DeleteAllAsync();
        await Assert.That(deleted.IsSuccess).IsTrue();
        Result<bool> flushed = await store.FlushAsync();
        await Assert.That(flushed.IsSuccess).IsTrue();
        Result<HistoryStatus> status = await store.GetStatusAsync();
        await Assert.That(status.IsSuccess).IsTrue();
        await Assert.That(status.Value.FrameCount).IsEqualTo(0).Because("old queued batches must be deleted, not replayed after the delete");
        await Assert.That(status.Value.SampleCount).IsEqualTo(0);
    }

    [Test]
    public async Task Recorder_keeps_recording_through_wall_clock_rollback_with_monotonic_dedup()
    {
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(DbPath);
        await Assert.That(opened.IsSuccess).IsTrue();
        await using SqliteHistoryStore store = opened.Value;
        var settings = new HistorySettings();
        var time = new ManualTimeProvider();
        var source = new FakeProcessSource
        {
            Cpu = new CpuSystemMetrics { TotalPercent = MetricValue<double>.Valid(25), LogicalProcessorCount = 4 },
            Memory = MemorySystemMetrics.Unavailable,
        };
        source.Processes.Add(new RawProcessSample(
            Key(100), 4, "demo", @"C:\demo.exe", 1000, 3, 10, 8, 1, 2048, 2048, 0, 0, 0, 0, 0, 0, 0, false, false, false, false, false, null, null));
        var sampler = new SamplingCoordinator(new SamplingSources(source), new SnapshotStore(), time, new SamplingOptions { ForegroundIntervalSeconds = 1 });
        using var recorder = new HistoryRecorder(store, settings);
        recorder.Attach(sampler);
        await using var service = new HistoryService(store, recorder, settings, time, startMaintenance: false);

        await sampler.SampleOnceAsync();
        await sampler.FlushNotificationsAsync();
        time.Advance(TimeSpan.FromSeconds(1));
        time.ShiftWallClockOnly(TimeSpan.FromSeconds(-60));
        await sampler.SampleOnceAsync();
        await sampler.FlushNotificationsAsync();

        await Assert.That(recorder.Hot.Count).IsEqualTo(2).Because("a UTC rollback must not stop recording new monotonic samples");
        await Assert.That(recorder.ClockRollbacks).IsEqualTo(1);
        await Assert.That(recorder.LastClockSkewMs).IsGreaterThan(0);
    }
}
