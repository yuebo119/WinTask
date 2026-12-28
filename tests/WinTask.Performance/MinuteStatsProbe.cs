using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using WinTask.Domain;
using WinTask.Storage;

namespace WinTask.Performance;

/// <summary>
/// F09 evaluation probe: compares current SQLite raw/min query latency against a hypothetical
/// complete per-minute process statistics table, and records build time, WAL/disk overhead and
/// result equivalence on a synthetic multi-day dataset stored on the real disk.
/// </summary>
internal static class MinuteStatsProbe
{
    private const long BaseTimestampMs = 1_800_000_000_000;
    private const long MsPerDay = 86_400_000;
    private const int FramesPerDay = 17_280;
    private const int SamplesPerFrame = 20;

    public static string Run(string? outPath, int days, bool highTurnover)
    {
        days = Math.Clamp(days, 1, 7);
        string directory = Path.Combine(Path.GetTempPath(), "WinTaskMinuteStats-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string dbPath = Path.Combine(directory, "history.sqlite");
        try
        {
            Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(dbPath);
            if (!opened.IsSuccess || opened.Value is null)
            {
                throw new InvalidOperationException(opened.Error?.Message ?? "无法创建历史数据库");
            }

            opened.Value.DisposeAsync().AsTask().GetAwaiter().GetResult();
            long frameCount = (long)days * FramesPerDay;
            int identityCount = highTurnover ? 80 : SamplesPerFrame;

            var writeBuilder = new SqliteConnectionStringBuilder
            {
                DataSource = dbPath,
                Mode = SqliteOpenMode.ReadWrite,
                Pooling = false,
            };
            using (var writer = new SqliteConnection(writeBuilder.ToString()))
            {
                writer.Open();
                Execute(writer, "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA temp_store=MEMORY; PRAGMA cache_size=-65536;");
                using SqliteTransaction tx = writer.BeginTransaction();
                using SqliteCommand frameCommand = writer.CreateCommand();
                frameCommand.Transaction = tx;
                frameCommand.CommandText = """
                    INSERT INTO frames(
                        ts, resolution, cpu_avg, cpu_min, cpu_max, mem_used_pct, mem_avail_bytes, mem_total_bytes,
                        disk_activity, disk_latency_ms, disk_queue, net_send_bps, net_recv_bps, gpu_avg, gpu_max, battery_pct)
                    VALUES (@ts, 0, @cpu, @cpu_min, @cpu_max, @mem, @mem_avail, @mem_total,
                            @disk, @disk_lat, @disk_q, @net_send, @net_recv, @gpu, @gpu, NULL);
                    """;
                AddParameter(frameCommand, "@ts");
                AddParameter(frameCommand, "@cpu");
                AddParameter(frameCommand, "@cpu_min");
                AddParameter(frameCommand, "@cpu_max");
                AddParameter(frameCommand, "@mem");
                AddParameter(frameCommand, "@mem_avail");
                AddParameter(frameCommand, "@mem_total");
                AddParameter(frameCommand, "@disk");
                AddParameter(frameCommand, "@disk_lat");
                AddParameter(frameCommand, "@disk_q");
                AddParameter(frameCommand, "@net_send");
                AddParameter(frameCommand, "@net_recv");
                AddParameter(frameCommand, "@gpu");
                frameCommand.Prepare();

                using SqliteCommand sampleCommand = writer.CreateCommand();
                sampleCommand.Transaction = tx;
                sampleCommand.CommandText = """
                    INSERT INTO process_samples(
                        ts, pid, start_utc, name, cpu_pct, mem_bytes, disk_bps, net_mbps, gpu_pct, power, interval_seconds)
                    VALUES (@ts, @pid, @start, @name, @cpu, @mem, @disk, @net, @gpu, @power, 5.0);
                    """;
                AddParameter(sampleCommand, "@ts");
                AddParameter(sampleCommand, "@pid");
                AddParameter(sampleCommand, "@start");
                AddParameter(sampleCommand, "@name");
                AddParameter(sampleCommand, "@cpu");
                AddParameter(sampleCommand, "@mem");
                AddParameter(sampleCommand, "@disk");
                AddParameter(sampleCommand, "@net");
                AddParameter(sampleCommand, "@gpu");
                AddParameter(sampleCommand, "@power");
                sampleCommand.Prepare();

                long started = Stopwatch.GetTimestamp();
                for (long frameIndex = 0; frameIndex < frameCount; frameIndex++)
                {
                    long ts = BaseTimestampMs + (frameIndex * 5000L);
                    double wave = (frameIndex % 240) / 240d;
                    frameCommand.Parameters["@ts"].Value = ts;
                    frameCommand.Parameters["@cpu"].Value = 20 + (wave * 45);
                    frameCommand.Parameters["@cpu_min"].Value = 15 + (wave * 30);
                    frameCommand.Parameters["@cpu_max"].Value = 30 + (wave * 60);
                    frameCommand.Parameters["@mem"].Value = 40 + (wave * 25);
                    frameCommand.Parameters["@mem_avail"].Value = (long)(6_000_000_000L * (1 - wave * 0.4));
                    frameCommand.Parameters["@mem_total"].Value = 16_000_000_000L;
                    frameCommand.Parameters["@disk"].Value = 5 + (wave * 40);
                    frameCommand.Parameters["@disk_lat"].Value = 1 + (wave * 12);
                    frameCommand.Parameters["@disk_q"].Value = 0.5 + wave;
                    frameCommand.Parameters["@net_send"].Value = 200_000 + (wave * 1_500_000);
                    frameCommand.Parameters["@net_recv"].Value = 500_000 + (wave * 3_000_000);
                    frameCommand.Parameters["@gpu"].Value = 5 + (wave * 55);
                    frameCommand.ExecuteNonQuery();

                    for (int slot = 0; slot < SamplesPerFrame; slot++)
                    {
                        int identity = highTurnover
                            ? (int)((((frameIndex * SamplesPerFrame) + slot) % identityCount))
                            : slot;
                        uint pid = (uint)(identity + 1);
                        bool sparse = (frameIndex + identity) % 29 == 0;
                        sampleCommand.Parameters["@ts"].Value = ts;
                        sampleCommand.Parameters["@pid"].Value = pid;
                        sampleCommand.Parameters["@start"].Value = 10_000L + identity;
                        sampleCommand.Parameters["@name"].Value = "proc" + identity.ToString("00", CultureInfo.InvariantCulture) + ".exe";
                        sampleCommand.Parameters["@cpu"].Value = sparse ? DBNull.Value : (identity + 1) * 1.7 + (frameIndex % 13) * 0.25;
                        sampleCommand.Parameters["@mem"].Value = sparse ? DBNull.Value : 32_000_000L + ((identity + 1) * 2_000_000L) + ((frameIndex % 60) * 100_000L);
                        sampleCommand.Parameters["@disk"].Value = (frameIndex + identity) % 7 == 0 ? DBNull.Value : (identity + 1) * 1000.0;
                        sampleCommand.Parameters["@net"].Value = (frameIndex + identity) % 11 == 0 ? DBNull.Value : ((identity + 1) * 0.25) + ((frameIndex % 17) * 0.05);
                        sampleCommand.Parameters["@gpu"].Value = (frameIndex + identity) % 19 == 0 ? DBNull.Value : (identity + 1) * 0.4;
                        sampleCommand.Parameters["@power"].Value = identity % 5;
                        sampleCommand.ExecuteNonQuery();
                    }
                }

                tx.Commit();
                Execute(writer, "PRAGMA wal_checkpoint(TRUNCATE);");
                Console.Error.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"populated frames={frameCount} samples={frameCount * SamplesPerFrame} in {Stopwatch.GetElapsedTime(started).TotalSeconds:0.0}s"));
            }

            long rawBytes = new FileInfo(dbPath).Length;
            long end = BaseTimestampMs + (frameCount * 5000L);
            (long LabelMs, long SpanMs)[] windows =
            [
                (10 * 60_000L, 10 * 60_000L),
                (60 * 60_000L, 60 * 60_000L),
                (24 * 60 * 60_000L, MsPerDay),
                (days * MsPerDay, days * MsPerDay),
            ];

            var rawMetrics = new List<WindowMetric>();
            Result<SqliteHistoryStore> readOnly = SqliteHistoryStore.TryOpenReadOnly(dbPath);
            if (!readOnly.IsSuccess || readOnly.Value is null)
            {
                throw new InvalidOperationException(readOnly.Error?.Message ?? "无法只读打开历史数据库");
            }

            SqliteHistoryStore store = readOnly.Value;
            try
            {
                foreach ((long _, long span) in windows)
                {
                    long from = end - span;
                    var query = new HistoryProcessQuery(from, end, 20);
                    var baseline = store.QueryProcessesAsync(query).AsTask().GetAwaiter().GetResult();
                    if (!baseline.IsSuccess)
                    {
                        throw new InvalidOperationException(baseline.Error?.Message ?? "原始查询失败");
                    }

                    double p95 = MeasureP95(() =>
                    {
                        Result<IReadOnlyList<HistoryProcessAggregate>> result = store.QueryProcessesAsync(query).AsTask().GetAwaiter().GetResult();
                        if (!result.IsSuccess)
                        {
                            throw new InvalidOperationException(result.Error?.Message ?? "原始查询失败");
                        }

                        return result.Value;
                    }, out double maxMs);
                    rawMetrics.Add(new WindowMetric(span, p95, maxMs, baseline.Value.Count));
                }
            }
            finally
            {
                store.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }

            long buildMs;
            long walBytesBeforeCheckpoint;
            long minuteTableRows;
            using (var writer = new SqliteConnection(writeBuilder.ToString()))
            {
                writer.Open();
                Execute(writer, "PRAGMA synchronous=NORMAL; PRAGMA temp_store=MEMORY; PRAGMA cache_size=-65536;");
                Execute(writer, """
                    CREATE TABLE process_minute_stats(
                        bucket_ts INTEGER NOT NULL,
                        pid INTEGER NOT NULL,
                        start_utc INTEGER NOT NULL,
                        name TEXT NOT NULL,
                        cpu_sum REAL, cpu_count INTEGER NOT NULL, cpu_max REAL,
                        mem_sum INTEGER, mem_count INTEGER NOT NULL, mem_max INTEGER,
                        disk_sum REAL, disk_count INTEGER NOT NULL,
                        net_bytes REAL,
                        gpu_sum REAL, gpu_count INTEGER NOT NULL,
                        sample_count INTEGER NOT NULL,
                        first_ts INTEGER NOT NULL,
                        last_ts INTEGER NOT NULL,
                        PRIMARY KEY(bucket_ts, pid, start_utc)
                    ) WITHOUT ROWID;
                    """);
                var sw = Stopwatch.StartNew();
                Execute(writer, """
                    INSERT INTO process_minute_stats(
                        bucket_ts, pid, start_utc, name,
                        cpu_sum, cpu_count, cpu_max,
                        mem_sum, mem_count, mem_max,
                        disk_sum, disk_count, net_bytes,
                        gpu_sum, gpu_count, sample_count, first_ts, last_ts)
                    SELECT (ts / 60000) * 60000, pid, start_utc, MAX(name),
                           SUM(cpu_pct), COUNT(cpu_pct), MAX(cpu_pct),
                           SUM(mem_bytes), COUNT(mem_bytes), MAX(mem_bytes),
                           SUM(disk_bps), COUNT(disk_bps),
                           SUM(net_mbps * 125000.0 * COALESCE(interval_seconds, 5.0)),
                           SUM(gpu_pct), COUNT(gpu_pct),
                           COUNT(*), MIN(ts), MAX(ts)
                    FROM process_samples
                    WHERE pid <> 0
                    GROUP BY (ts / 60000) * 60000, pid, start_utc;
                    """);
                sw.Stop();
                buildMs = (long)Math.Round(sw.Elapsed.TotalMilliseconds);
                string walPath = dbPath + "-wal";
                walBytesBeforeCheckpoint = File.Exists(walPath) ? new FileInfo(walPath).Length : 0;
                Execute(writer, "PRAGMA wal_checkpoint(TRUNCATE);");
                using SqliteCommand countCommand = writer.CreateCommand();
                countCommand.CommandText = "SELECT COUNT(*) FROM process_minute_stats;";
                minuteTableRows = (long)(countCommand.ExecuteScalar() ?? 0L);
            }

            long afterBytes = new FileInfo(dbPath).Length;
            long addedBytes = afterBytes - rawBytes;
            double addedPercent = rawBytes > 0 ? addedBytes * 100d / rawBytes : 0d;

            var minuteMetrics = new List<WindowMetric>();
            var minuteBuilder = new SqliteConnectionStringBuilder
            {
                DataSource = dbPath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
            };
            using (var reader = new SqliteConnection(minuteBuilder.ToString()))
            {
                reader.Open();
                Execute(reader, "PRAGMA cache_size=-65536;");
                Result<SqliteHistoryStore> verifyStoreResult = SqliteHistoryStore.TryOpenReadOnly(dbPath);
                SqliteHistoryStore verifyStore = verifyStoreResult.Value!;
                try
                {
                    foreach ((long _, long span) in windows)
                    {
                        long from = end - span;
                        long mid = from + ((end - from) / 2);
                        var query = new HistoryProcessQuery(from, end, 20);
                        IReadOnlyList<HistoryProcessAggregate> expected = verifyStore.QueryProcessesAsync(query).AsTask().GetAwaiter().GetResult().Value;
                        double p95 = MeasureP95(() => QueryMinuteStats(reader, from, end, mid, 20), out double maxMs);
                        IReadOnlyList<HistoryProcessAggregate> actual = QueryMinuteStats(reader, from, end, mid, 20);
                        EnsureEquivalent(expected, actual, span);
                        minuteMetrics.Add(new WindowMetric(span, p95, maxMs, actual.Count));
                    }
                }
                finally
                {
                    verifyStore.DisposeAsync().AsTask().GetAwaiter().GetResult();
                }
            }

            var report = new MinuteStatsReport(
                DateTimeOffset.UtcNow,
                days,
                highTurnover,
                frameCount,
                frameCount * SamplesPerFrame,
                identityCount,
                rawBytes,
                afterBytes,
                addedBytes,
                addedPercent,
                buildMs,
                walBytesBeforeCheckpoint,
                minuteTableRows,
                rawMetrics,
                minuteMetrics);
            string json = JsonSerializer.Serialize(report, MinuteStatsJsonContext.Default.MinuteStatsReport);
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
        finally
        {
            SqliteConnection.ClearAllPools();
            try
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
            catch (IOException)
            {
                // Best-effort temp cleanup.
            }
            catch (UnauthorizedAccessException)
            {
                // Best-effort temp cleanup.
            }
        }
    }

    private static double MeasureP95(Func<IReadOnlyList<HistoryProcessAggregate>> action, out double maxMs)
    {
        _ = action();
        var samples = new double[5];
        maxMs = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            long started = Stopwatch.GetTimestamp();
            _ = action();
            double ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            samples[i] = ms;
            if (ms > maxMs)
            {
                maxMs = ms;
            }
        }

        Array.Sort(samples);
        return samples[(int)Math.Ceiling(samples.Length * 0.95) - 1];
    }

    private static IReadOnlyList<HistoryProcessAggregate> QueryMinuteStats(
        SqliteConnection connection,
        long fromUnixMs,
        long toUnixMs,
        long midUnixMs,
        int limit)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            WITH per AS (
                SELECT pid, start_utc, MAX(name) AS name,
                       SUM(cpu_sum) AS cpu_sum, SUM(cpu_count) AS cpu_count, MAX(cpu_max) AS cpu_max,
                       SUM(mem_sum) AS mem_sum, SUM(mem_count) AS mem_count, MAX(mem_max) AS mem_max,
                       SUM(disk_sum) AS disk_sum, SUM(disk_count) AS disk_count,
                       SUM(net_bytes) AS net_bytes,
                       SUM(gpu_sum) AS gpu_sum, SUM(gpu_count) AS gpu_count,
                       SUM(sample_count) AS sample_count, MIN(first_ts) AS first_ts, MAX(last_ts) AS last_ts,
                       SUM(CASE WHEN bucket_ts < @mid THEN cpu_sum ELSE 0 END) AS early_sum,
                       SUM(CASE WHEN bucket_ts < @mid THEN cpu_count ELSE 0 END) AS early_count,
                       SUM(CASE WHEN bucket_ts >= @mid THEN cpu_sum ELSE 0 END) AS late_sum,
                       SUM(CASE WHEN bucket_ts >= @mid THEN cpu_count ELSE 0 END) AS late_count
                FROM process_minute_stats
                WHERE bucket_ts >= @from AND bucket_ts < @to
                GROUP BY pid, start_utc
            )
            SELECT pid, start_utc, name,
                   cpu_sum / NULLIF(cpu_count, 0), cpu_max,
                   CAST(mem_sum / NULLIF(mem_count, 0) AS INTEGER), mem_max,
                   disk_sum / NULLIF(disk_count, 0), net_bytes,
                   gpu_sum / NULLIF(gpu_count, 0), sample_count, first_ts, last_ts,
                   early_sum / NULLIF(early_count, 0), late_sum / NULLIF(late_count, 0)
            FROM per
            ORDER BY COALESCE(cpu_sum / NULLIF(cpu_count, 0), -1) DESC,
                     COALESCE(mem_sum / NULLIF(mem_count, 0), 0) DESC, pid ASC, start_utc ASC
            LIMIT @limit;
            """;
        command.Parameters.AddWithValue("@from", fromUnixMs);
        command.Parameters.AddWithValue("@to", toUnixMs);
        command.Parameters.AddWithValue("@mid", midUnixMs);
        command.Parameters.AddWithValue("@limit", limit);
        var result = new List<HistoryProcessAggregate>(limit);
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            result.Add(new HistoryProcessAggregate(
                new ProcessKey((uint)reader.GetInt64(0), reader.GetInt64(1)),
                reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetDouble(3),
                reader.IsDBNull(4) ? null : reader.GetDouble(4),
                reader.IsDBNull(5) ? null : reader.GetInt64(5),
                reader.IsDBNull(6) ? null : reader.GetInt64(6),
                reader.IsDBNull(7) ? null : reader.GetDouble(7),
                reader.IsDBNull(8) ? null : reader.GetDouble(8),
                reader.IsDBNull(9) ? null : reader.GetDouble(9),
                reader.IsDBNull(10) ? 0 : (int)reader.GetInt64(10),
                reader.IsDBNull(11) ? 0 : reader.GetInt64(11),
                reader.IsDBNull(12) ? 0 : reader.GetInt64(12),
                reader.IsDBNull(13) ? null : reader.GetDouble(13),
                reader.IsDBNull(14) ? null : reader.GetDouble(14)));
        }

        return result;
    }

    private static void EnsureEquivalent(IReadOnlyList<HistoryProcessAggregate> expected, IReadOnlyList<HistoryProcessAggregate> actual, long spanMs)
    {
        if (expected.Count != actual.Count)
        {
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"span={spanMs}: result count {expected.Count} != {actual.Count}"));
        }

        for (int i = 0; i < expected.Count; i++)
        {
            HistoryProcessAggregate left = expected[i];
            HistoryProcessAggregate right = actual[i];
            if (left.Key != right.Key
                || !string.Equals(left.Name, right.Name, StringComparison.Ordinal)
                || !Close(left.AverageCpuPercent, right.AverageCpuPercent)
                || !Close(left.PeakCpuPercent, right.PeakCpuPercent)
                || left.AverageMemoryBytes != right.AverageMemoryBytes
                || left.PeakMemoryBytes != right.PeakMemoryBytes
                || !Close(left.AverageDiskBytesPerSecond, right.AverageDiskBytesPerSecond)
                || !Close(left.NetworkBytes, right.NetworkBytes)
                || !Close(left.AverageGpuPercent, right.AverageGpuPercent)
                || left.SampleCount != right.SampleCount
                || left.FirstUnixMs != right.FirstUnixMs
                || left.LastUnixMs != right.LastUnixMs
                || !Close(left.EarlyCpuPercent, right.EarlyCpuPercent)
                || !Close(left.LateCpuPercent, right.LateCpuPercent))
            {
                throw new InvalidOperationException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"span={spanMs} row={i} mismatch: raw={left} minute={right}"));
            }
        }
    }

    private static bool Close(double? left, double? right)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }

        return Math.Abs(left.Value - right.Value) <= 0.0001d;
    }

    private static void AddParameter(SqliteCommand command, string name) =>
        command.Parameters.Add(new SqliteParameter(name, null));

    private static void Execute(SqliteConnection connection, string sql)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}

internal sealed record WindowMetric(long SpanMs, double P95Ms, double MaxMs, int ResultCount);

internal sealed record MinuteStatsReport(
    DateTimeOffset Timestamp,
    int Days,
    bool HighTurnover,
    long FrameCount,
    long RawProcessSampleCount,
    int IdentityCount,
    long RawDatabaseBytes,
    long DatabaseBytesAfterMinuteTable,
    long AddedBytes,
    double AddedPercent,
    long MinuteTableBuildMs,
    long WalBytesBeforeCheckpoint,
    long MinuteTableRows,
    IReadOnlyList<WindowMetric> RawMetrics,
    IReadOnlyList<WindowMetric> MinuteMetrics);

[JsonSerializable(typeof(MinuteStatsReport))]
internal sealed partial class MinuteStatsJsonContext : JsonSerializerContext
{
}
