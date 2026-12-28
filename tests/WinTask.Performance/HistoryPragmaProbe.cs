using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Data.Sqlite;

namespace WinTask.Performance;

/// <summary>
/// M3 SQLite PRAGMA A/B probe: measures read-connection page cache latency/memory on a real
/// history database copy and WAL auto-checkpoint bounded WAL sizes on a deterministic synthetic
/// database. Read-only against the supplied database; output is a JSON summary for verification.
/// </summary>
internal static class HistoryPragmaProbe
{
    public static string Run(string dbPath, int iterations, string? outPath)
    {
        if (string.IsNullOrWhiteSpace(dbPath) || !File.Exists(dbPath))
        {
            throw new InvalidOperationException("SQLite PRAGMA probe requires an existing --db history database file");
        }

        iterations = Math.Clamp(iterations, 1, 200);
        string fullDb = Path.GetFullPath(dbPath);
        var cacheResults = new List<CacheResult>();
        foreach (int cacheKb in new[] { 512, 2048, 8192 })
        {
            cacheResults.Add(MeasureCache(fullDb, cacheKb, iterations));
        }

        var walResults = new List<WalResult>();
        foreach (int pages in new[] { 128, 512, 1024, 2048 })
        {
            walResults.Add(MeasureWal(pages));
        }

        var builder = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        builder.Append(inv, $"{{\n  \"db\": \"{Escape(fullDb)}\",\n  \"dbBytes\": {new FileInfo(fullDb).Length},\n  \"iterations\": {iterations},\n  \"cache\": [\n");
        for (int i = 0; i < cacheResults.Count; i++)
        {
            CacheResult c = cacheResults[i];
            builder.Append(inv, $"    {{\"cacheKb\": {c.CacheKb}, \"avgMs\": {c.AvgMs:0.000}, \"p95Ms\": {c.P95Ms:0.000}, \"maxMs\": {c.MaxMs:0.000}, \"wsDeltaMb\": {c.WsDeltaMb:0.00}, \"privateDeltaMb\": {c.PrivateDeltaMb:0.00}, \"frameRows\": {c.FrameRows}, \"processRows\": {c.ProcessRows}}}");
            builder.Append(i + 1 < cacheResults.Count ? ",\n" : "\n");
        }

        builder.Append("  ],\n  \"wal\": [\n");
        for (int i = 0; i < walResults.Count; i++)
        {
            WalResult w = walResults[i];
            builder.Append(inv, $"    {{\"autoCheckpointPages\": {w.AutoCheckpointPages}, \"rows\": {w.Rows}, \"elapsedMs\": {w.ElapsedMs:0.00}, \"walBytesFinal\": {w.WalBytesFinal}, \"dbBytesFinal\": {w.DbBytesFinal}}}");
            builder.Append(i + 1 < walResults.Count ? ",\n" : "\n");
        }

        builder.Append("  ]\n}\n");
        string json = builder.ToString();
        if (!string.IsNullOrWhiteSpace(outPath))
        {
            string fullPath = Path.GetFullPath(outPath);
            string? directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(fullPath, json);
        }

        return json;
    }

    private static CacheResult MeasureCache(string dbPath, int cacheKb, int iterations)
    {
        using var process = Process.GetCurrentProcess();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        process.Refresh();
        long wsBefore = process.WorkingSet64;
        long privateBefore = process.PrivateMemorySize64;
        var samples = new List<double>(iterations);
        long frameRows = 0;
        long processRows = 0;
        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = dbPath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
            }.ToString());
            connection.Open();
            Execute(connection, $"PRAGMA cache_size=-{cacheKb.ToString(CultureInfo.InvariantCulture)}; PRAGMA temp_store=MEMORY; PRAGMA query_only=ON; PRAGMA mmap_size=0;");
            Execute(connection, "PRAGMA busy_timeout=5000;");
            (long minTs, long maxTs) = ReadFrameRange(connection);
            long to = maxTs > minTs ? maxTs + 1 : minTs + 1;
            long from = Math.Max(minTs, to - (86_400_000L * 3));
            using SqliteCommand frameCommand = CreateFrameCommand(connection, from, to);
            using SqliteCommand processCommand = CreateProcessCommand(connection, from, to);
            // Warm one full pass so SQLite prepares statements and page allocation before timing.
            using (SqliteDataReader warmFrames = frameCommand.ExecuteReader())
            {
                while (warmFrames.Read())
                {
                    frameRows++;
                }
            }

            using (SqliteDataReader warmProcesses = processCommand.ExecuteReader())
            {
                while (warmProcesses.Read())
                {
                    processRows++;
                }
            }

            frameCommand.Parameters["@from"].Value = from;
            frameCommand.Parameters["@to"].Value = to;
            processCommand.Parameters["@from"].Value = from;
            processCommand.Parameters["@to"].Value = to;
            for (int i = 0; i < iterations; i++)
            {
                long started = Stopwatch.GetTimestamp();
                using (SqliteDataReader reader = frameCommand.ExecuteReader())
                {
                    while (reader.Read())
                    {
                    }
                }

                using (SqliteDataReader reader = processCommand.ExecuteReader())
                {
                    while (reader.Read())
                    {
                    }
                }

                samples.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }
        }
        finally
        {
            process.Refresh();
        }

        samples.Sort();
        double sum = 0;
        foreach (double sample in samples)
        {
            sum += sample;
        }

        int p95Index = Math.Clamp((int)Math.Ceiling(samples.Count * 0.95) - 1, 0, samples.Count - 1);
        return new CacheResult(
            cacheKb,
            sum / Math.Max(1, samples.Count),
            samples[p95Index],
            samples[^1],
            Math.Max(0L, process.WorkingSet64 - wsBefore) / 1048576d,
            Math.Max(0L, process.PrivateMemorySize64 - privateBefore) / 1048576d,
            frameRows,
            processRows);
    }

    private static (long Min, long Max) ReadFrameRange(SqliteConnection connection)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT MIN(ts), MAX(ts) FROM frames;";
        using SqliteDataReader reader = command.ExecuteReader();
        if (!reader.Read() || reader.IsDBNull(0) || reader.IsDBNull(1))
        {
            return (0, 0);
        }

        return (reader.GetInt64(0), reader.GetInt64(1));
    }

    private static SqliteCommand CreateFrameCommand(SqliteConnection connection, long from, long to)
    {
        SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT (ts / 5000) * 5000 AS b,
                   AVG(cpu_avg), MIN(COALESCE(cpu_min, cpu_avg)), MAX(COALESCE(cpu_max, cpu_avg)),
                   AVG(mem_used_pct), AVG(disk_activity), AVG(net_send_bps), AVG(gpu_avg)
            FROM frames
            WHERE ts >= @from AND ts < @to AND resolution = 0
            GROUP BY b
            ORDER BY b
            """;
        command.Parameters.AddWithValue("@from", from);
        command.Parameters.AddWithValue("@to", to);
        return command;
    }

    private static SqliteCommand CreateProcessCommand(SqliteConnection connection, long from, long to)
    {
        SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT pid, start_utc, AVG(cpu_pct), MAX(cpu_pct), AVG(mem_bytes), MAX(mem_bytes)
            FROM process_samples
            WHERE pid <> 0 AND ts >= @from AND ts < @to
            GROUP BY pid, start_utc
            ORDER BY COALESCE(AVG(cpu_pct), -1) DESC, COALESCE(AVG(mem_bytes), 0) DESC
            LIMIT 20
            """;
        command.Parameters.AddWithValue("@from", from);
        command.Parameters.AddWithValue("@to", to);
        return command;
    }

    private static WalResult MeasureWal(int autoCheckpointPages)
    {
        string directory = Path.Combine(Path.GetTempPath(), "WinTaskPragmaProbe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string dbPath = Path.Combine(directory, "wal.sqlite");
        try
        {
            using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = dbPath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Pooling = false,
            }.ToString()))
            {
                connection.Open();
                Execute(connection, $"PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA cache_size=-2048; PRAGMA wal_autocheckpoint={autoCheckpointPages.ToString(CultureInfo.InvariantCulture)};");
                Execute(connection, """
                    CREATE TABLE frames(
                        ts INTEGER NOT NULL,
                        resolution INTEGER NOT NULL DEFAULT 0,
                        cpu_avg REAL, cpu_min REAL, cpu_max REAL,
                        mem_used_pct REAL, mem_avail_bytes INTEGER, mem_total_bytes INTEGER,
                        disk_activity REAL, disk_latency_ms REAL, disk_queue REAL,
                        net_send_bps REAL, net_recv_bps REAL,
                        gpu_avg REAL, gpu_max REAL, battery_pct REAL,
                        interval_seconds REAL,
                        duration_seconds REAL, sample_count INTEGER, missing_count INTEGER,
                        first_ts INTEGER, last_ts INTEGER, mem_used_max REAL,
                        net_send_bytes REAL, net_recv_bytes REAL,
                        PRIMARY KEY(ts, resolution)
                    ) WITHOUT ROWID;
                    """);
            }

            using (var writer = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = dbPath,
                Mode = SqliteOpenMode.ReadWrite,
                Pooling = false,
            }.ToString()))
            {
                writer.Open();
                Execute(writer, $"PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA cache_size=-2048; PRAGMA wal_autocheckpoint={autoCheckpointPages.ToString(CultureInfo.InvariantCulture)};");
                using SqliteCommand insert = writer.CreateCommand();
                insert.CommandText = """
                    INSERT INTO frames(ts, resolution, cpu_avg, cpu_min, cpu_max, mem_used_pct, mem_avail_bytes, mem_total_bytes,
                        disk_activity, disk_latency_ms, disk_queue, net_send_bps, net_recv_bps, gpu_avg, gpu_max, battery_pct,
                        interval_seconds, duration_seconds, sample_count, missing_count, first_ts, last_ts, mem_used_max,
                        net_send_bytes, net_recv_bytes)
                    VALUES(@ts, 0, @cpu, @cpu, @cpu, 55.5, 8000000, 16000000, 12.5, 1.2, 0.4, 100000, 200000, 30.0, 40.0, 80.0,
                        5.0, 5.0, 1, 0, @ts, @ts, 55.5, 500000, 1000000);
                    """;
                SqliteParameter tsParam = insert.Parameters.Add("@ts", SqliteType.Integer);
                SqliteParameter cpuParam = insert.Parameters.Add("@cpu", SqliteType.Real);
                const int TotalRows = 48_000;
                const int Batch = 100;
                var started = Stopwatch.StartNew();
                for (int batchStart = 0; batchStart < TotalRows; batchStart += Batch)
                {
                    using SqliteTransaction transaction = writer.BeginTransaction();
                    insert.Transaction = transaction;
                    for (int i = 0; i < Batch; i++)
                    {
                        int row = batchStart + i;
                        tsParam.Value = 4_000_000_000_000L + (row * 5000L);
                        cpuParam.Value = row % 100;
                        insert.ExecuteNonQuery();
                    }

                    transaction.Commit();
                }

                started.Stop();
                long walBytes = File.Exists(dbPath + "-wal") ? new FileInfo(dbPath + "-wal").Length : 0;
                long dbBytes = new FileInfo(dbPath).Length;
                return new WalResult(autoCheckpointPages, TotalRows, started.Elapsed.TotalMilliseconds, walBytes, dbBytes);
            }
        }
        finally
        {
            try
            {
                foreach (string file in new[] { dbPath, dbPath + "-wal", dbPath + "-shm" })
                {
                    if (File.Exists(file))
                    {
                        File.Delete(file);
                    }
                }

                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static string Escape(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);

    private readonly record struct CacheResult(
        int CacheKb,
        double AvgMs,
        double P95Ms,
        double MaxMs,
        double WsDeltaMb,
        double PrivateDeltaMb,
        long FrameRows,
        long ProcessRows);

    private readonly record struct WalResult(int AutoCheckpointPages, int Rows, double ElapsedMs, long WalBytesFinal, long DbBytesFinal);
}
