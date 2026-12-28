using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using WinTask.Domain;

namespace WinTask.Storage;

/// <summary>
/// SQLite WAL history store. All writes flow through one bounded queue into a single writer thread
/// with cached prepared statements and batched transactions. Reads use a separate read-only connection.
/// </summary>
public sealed class SqliteHistoryStore : IHistoryStore
{
    public const int SchemaVersion = 3;

    /// <summary>Per-connection SQLite page cache bound (negative PRAGMA cache_size is KiB).</summary>
    public const int ConnectionCacheKb = 2048;

    /// <summary>Writer WAL auto-checkpoint threshold in pages (512 × 4 KiB ≈ 2 MiB).</summary>
    public const int WriterWalAutoCheckpointPages = 512;

    private static readonly long[] s_bucketStepsMs =
    [
        5_000, 10_000, 30_000, 60_000, 300_000, 600_000, 1_800_000, 3_600_000,
    ];

    private const int MaxWriteAttempts = 3;
    private const long MaxImportDatabaseBytes = 1L * 1024 * 1024 * 1024;
    private const long MaxImportManifestBytes = 1024 * 1024;
    private const int MaxImportArchiveEntries = 2;
    private const long ImportFreeSpaceHeadroomBytes = 64L * 1024 * 1024;
    private static readonly (string Table, string[] Columns)[] s_requiredImportSchema =
    [
        ("meta", ["key", "value"]),
        ("frames", ["ts", "resolution", "cpu_avg", "cpu_min", "cpu_max", "mem_used_pct", "mem_avail_bytes", "mem_total_bytes", "disk_activity", "disk_latency_ms", "disk_queue", "net_send_bps", "net_recv_bps", "gpu_avg", "gpu_max", "battery_pct"]),
        ("process_samples", ["ts", "pid", "start_utc", "name", "cpu_pct", "mem_bytes", "disk_bps", "net_mbps", "gpu_pct", "power"]),
        ("process_samples_minute", ["ts", "pid", "start_utc", "name", "cpu_pct", "mem_bytes", "disk_bps", "net_mbps", "gpu_pct", "power"]),
        ("process_lifecycle", ["pid", "start_utc", "end_utc", "parent_pid", "name", "path", "command_line", "user_name", "redacted"]),
        ("events", ["id", "ts", "kind", "severity", "title", "detail", "peak_value", "top_pid", "top_start_utc", "top_name"]),
    ];

    private readonly string _dbPath;
    private readonly int _queueCapacity;
    private readonly Lock _gate = new();
    // Serializes writer-thread transactions with delete/retention/aggregate/export maintenance so
    // the durable write order is unique (B09/F04). Monitor is reentrant for nested aggregate calls.
    private readonly object _maintenanceGate = new();
    private readonly Lock _readPoolGate = new();
    private readonly Stack<SqliteConnection> _readPool = new();
    private const int MaxReadConnections = 2;
    private readonly Queue<HistoryWriteBatch> _queue = new();
    private readonly List<FlushWaiter> _flushWaiters = [];
    private readonly AutoResetEvent _signal = new(false);
    private readonly TaskCompletionSource<bool> _writerStopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Thread? _writerThread;
    private readonly bool _readOnly;

    private readonly bool _hasIntervalColumn;
    private readonly bool _hasAggregateColumns;
    private readonly Lock _statusCacheGate = new();
    private StatusCounts? _statusCountsCache;
    private long _statusQueryCount;
    private long _statusEpoch;
    private volatile bool _writeFaultActive;
    private SqliteConnection? _writer;
    private SqliteCommand? _cmdFrame;
    private SqliteCommand? _cmdSample;
    private SqliteCommand? _cmdLifecycle;
    private SqliteCommand? _cmdEvent;
    private long _droppedWrites;
    private long _writtenBatches;
    private long _failedWrites;
    private long _retriedWrites;
    private long _failuresSinceFlush;
    private long _dropsSinceFlush;
    private string? _lastWriteError;
    private volatile bool _stop;
    private volatile bool _disposed;

    /// <summary>Optional observer of SQLite read durations in milliseconds (local diagnostics only).</summary>
    public Action<double>? QueryTimingObserver { get; set; }

    /// <summary>Optional observer of SQLite write transaction durations in milliseconds (local diagnostics only).</summary>
    public Action<double>? WriteTimingObserver { get; set; }

    private SqliteHistoryStore(string dbPath, int queueCapacity, SqliteConnection writer, bool readOnly = false)
    {
        _dbPath = dbPath;
        _queueCapacity = queueCapacity;
        _writer = writer;
        _readOnly = readOnly;
        _hasIntervalColumn = ColumnExists(writer, "process_samples", "interval_seconds")
            && ColumnExists(writer, "process_samples_minute", "interval_seconds");
        _hasAggregateColumns = ColumnExists(writer, "process_samples_minute", "cpu_peak")
            && ColumnExists(writer, "frames", "sample_count");
        if (!readOnly)
        {
            PrepareWriterCommands(writer);
            _writerThread = new Thread(WriterLoop)
            {
                IsBackground = true,
                Name = "WinTask-HistoryWriter",
            };
            _writerThread.Start();
        }
    }

    public string DatabasePath => _dbPath;

    public long DroppedWrites => Interlocked.Read(ref _droppedWrites);

    public long WrittenBatches => Interlocked.Read(ref _writtenBatches);

    /// <summary>Batches that exhausted bounded retries and were discarded after a write failure.</summary>
    public long FailedWrites => Interlocked.Read(ref _failedWrites);

    /// <summary>Write attempts that followed a failed transaction attempt within the retry bound.</summary>
    public long RetriedWrites => Interlocked.Read(ref _retriedWrites);

    /// <summary>Opens or creates the history database and validates its schema version.</summary>
    public static Result<SqliteHistoryStore> TryOpen(string dbPath, int queueCapacity = 64)
    {
        if (string.IsNullOrWhiteSpace(dbPath))
        {
            return Result<SqliteHistoryStore>.Failure(WinTaskErrorCodes.InvalidArgument, "历史数据库路径为空", "history-open");
        }

        try
        {
            string? directory = Path.GetDirectoryName(dbPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            SqliteNativeLoader.EnsureLoaded();
            var builder = new SqliteConnectionStringBuilder
            {
                DataSource = dbPath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Pooling = false,
            };
            var connection = new SqliteConnection(builder.ToString());
            connection.Open();
            try
            {
                // Incremental auto-vacuum lets retention/capacity cleanup return freed pages to the
                // filesystem without rewriting the whole database. It must be configured before the
                // first table exists on a new database; existing databases need one controlled VACUUM.
                bool hadFramesTable = ScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='frames';") > 0;
                bool autoVacuumIncremental = ScalarLong(connection, "PRAGMA auto_vacuum;") == 2;
                if (!autoVacuumIncremental)
                {
                    ExecuteNonQuery(connection, "PRAGMA auto_vacuum=INCREMENTAL;");
                }

                ExecuteNonQuery(connection, "PRAGMA journal_mode=WAL;");
                ExecuteNonQuery(connection, "PRAGMA synchronous=NORMAL;");
                ExecuteNonQuery(connection, "PRAGMA busy_timeout=5000;");
                ExecuteNonQuery(connection, "PRAGMA temp_store=MEMORY;");
                ExecuteNonQuery(connection, $"PRAGMA cache_size=-{ConnectionCacheKb};");
                ExecuteNonQuery(connection, $"PRAGMA wal_autocheckpoint={WriterWalAutoCheckpointPages};");
                int userVersion = ReadUserVersion(connection);
                int metaVersion = ReadMetaSchemaVersion(connection);
                int version = Math.Max(userVersion, metaVersion);
                if (version > SchemaVersion)
                {
                    connection.Dispose();
                    return Result<SqliteHistoryStore>.Failure(
                        WinTaskErrorCodes.HistoryIncompatible,
                        $"历史数据库版本 {version} 高于当前支持的 {SchemaVersion}",
                        "history-open");
                }

                bool hasIntervalColumns = ColumnExists(connection, "process_samples", "interval_seconds")
                    && ColumnExists(connection, "process_samples_minute", "interval_seconds")
                    && ColumnExists(connection, "frames", "interval_seconds");
                bool hasAggregateColumns = ColumnExists(connection, "process_samples_minute", "cpu_peak")
                    && ColumnExists(connection, "frames", "sample_count");
                bool needsMigration = hadFramesTable && (version < SchemaVersion || !hasIntervalColumns || !hasAggregateColumns);
                string? backupPath = null;
                bool keepBackup = false;
                try
                {
                    if (needsMigration)
                    {
                        string candidate = dbPath + ".migrate-" + Guid.NewGuid().ToString("N") + ".bak";
                        try
                        {
                            BackupDatabase(connection, candidate);
                        }
                        catch
                        {
                            TryDeleteFile(candidate);
                            throw;
                        }

                        backupPath = candidate;
                    }

                    if (needsMigration)
                    {
                        ExecuteNonQuery(connection, "BEGIN IMMEDIATE;");
                        try
                        {
                            CreateSchema(connection);
                            EnsureIntervalColumns(connection);
                            EnsureAggregateColumns(connection);
                            ExecuteNonQuery(connection, $"PRAGMA user_version={SchemaVersion};");
                            ExecuteNonQuery(connection, "COMMIT;");
                        }
                        catch
                        {
                            TryRollback(connection);
                            throw;
                        }

                        string? integrity = ScalarString(connection, "PRAGMA integrity_check;");
                        if (!string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase))
                        {
                            throw new InvalidDataException("history migration integrity_check failed");
                        }
                    }
                    else
                    {
                        CreateSchema(connection);
                        EnsureIntervalColumns(connection);
                        EnsureAggregateColumns(connection);
                        ExecuteNonQuery(connection, $"PRAGMA user_version={SchemaVersion};");
                    }

                    if (!autoVacuumIncremental && hadFramesTable)
                    {
                        ExecuteNonQuery(connection, "VACUUM;");
                    }

                    // Recover cleanly from a previous crash: replay WAL frames into the main database file.
                    ExecuteNonQuery(connection, "PRAGMA wal_checkpoint(PASSIVE);");
                }
                catch (Exception ex) when (backupPath is not null)
                {
                    connection.Dispose();
                    if (!TryRestoreMigrationBackup(dbPath, backupPath))
                    {
                        keepBackup = true;
                        return Result<SqliteHistoryStore>.Failure(
                            WinTaskErrorCodes.HistoryCorrupt,
                            "历史数据库迁移失败且无法恢复备份：" + ex.GetType().Name,
                            "history-open");
                    }

                    return Result<SqliteHistoryStore>.Failure(
                        WinTaskErrorCodes.HistoryCorrupt,
                        "历史数据库迁移失败，已恢复原库：" + ex.GetType().Name,
                        "history-open");
                }
                finally
                {
                    if (backupPath is not null && !keepBackup)
                    {
                        TryDeleteFile(backupPath);
                    }
                }
            }
            catch
            {
                connection.Dispose();
                throw;
            }

            return Result<SqliteHistoryStore>.Success(new SqliteHistoryStore(dbPath, Math.Max(4, queueCapacity), connection));
        }
        catch (SqliteException ex)
        {
            return Result<SqliteHistoryStore>.Failure(TranslateException(ex, "history-open"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return Result<SqliteHistoryStore>.Failure(TranslateException(ex, "history-open"));
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or InvalidOperationException)
        {
            return Result<SqliteHistoryStore>.Failure(WinTaskErrorCodes.SourceFailed, "无法加载 SQLite 原生库", "history-open");
        }
    }

    /// <summary>Opens an imported/read-only history database without creating WAL/schema state.</summary>
    public static Result<SqliteHistoryStore> TryOpenReadOnly(string dbPath, int queueCapacity = 4)
    {
        if (string.IsNullOrWhiteSpace(dbPath))
        {
            return Result<SqliteHistoryStore>.Failure(WinTaskErrorCodes.InvalidArgument, "历史数据库路径为空", "history-open-readonly");
        }

        if (!File.Exists(dbPath))
        {
            return Result<SqliteHistoryStore>.Failure(WinTaskErrorCodes.InvalidArgument, "找不到历史数据库", "history-open-readonly");
        }

        try
        {
            SqliteNativeLoader.EnsureLoaded();
            var builder = new SqliteConnectionStringBuilder
            {
                DataSource = dbPath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
            };
            var connection = new SqliteConnection(builder.ToString());
            connection.Open();
            try
            {
                ExecuteNonQuery(connection, "PRAGMA busy_timeout=5000;");
                ExecuteNonQuery(connection, "PRAGMA temp_store=MEMORY;");
                ExecuteNonQuery(connection, $"PRAGMA cache_size=-{ConnectionCacheKb};");
                ExecuteNonQuery(connection, "PRAGMA query_only=ON;");
                int version = ReadUserVersion(connection);
                int metaVersion = ReadMetaSchemaVersion(connection);
                if (version > SchemaVersion || version < 1 || metaVersion > SchemaVersion)
                {
                    connection.Dispose();
                    return Result<SqliteHistoryStore>.Failure(
                        WinTaskErrorCodes.HistoryIncompatible,
                        $"历史数据库版本 {Math.Max(version, metaVersion)} 不受支持",
                        "history-open-readonly");
                }

                if (ScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='frames';") == 0)
                {
                    connection.Dispose();
                    return Result<SqliteHistoryStore>.Failure(WinTaskErrorCodes.HistoryCorrupt, "历史数据库结构无效", "history-open-readonly");
                }
            }
            catch
            {
                connection.Dispose();
                throw;
            }

            return Result<SqliteHistoryStore>.Success(new SqliteHistoryStore(dbPath, Math.Max(4, queueCapacity), connection, readOnly: true));
        }
        catch (SqliteException ex)
        {
            return Result<SqliteHistoryStore>.Failure(TranslateException(ex, "history-open-readonly"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return Result<SqliteHistoryStore>.Failure(TranslateException(ex, "history-open-readonly"));
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or InvalidOperationException)
        {
            return Result<SqliteHistoryStore>.Failure(WinTaskErrorCodes.SourceFailed, "无法加载 SQLite 原生库", "history-open-readonly");
        }
    }

    private sealed record StatusCounts(
        int Frames,
        int Samples,
        int Events,
        int Lifecycle,
        long? EarliestUnixMs,
        long? LatestUnixMs,
        int RetentionDays,
        long MaxSizeBytes,
        bool MinuteAggregation,
        long Epoch,
        long ComputedAtTickMs);

    internal long StatusQueryCount => Interlocked.Read(ref _statusQueryCount);

    private void InvalidateStatus() => Interlocked.Increment(ref _statusEpoch);

    public bool TryEnqueue(HistoryWriteBatch batch) => TryEnqueueWithResult(batch).Accepted;

    public HistoryEnqueueResult TryEnqueueWithResult(HistoryWriteBatch batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (batch.IsEmpty)
        {
            return new HistoryEnqueueResult(HistoryEnqueueOutcome.Accepted);
        }

        if (_readOnly)
        {
            return new HistoryEnqueueResult(HistoryEnqueueOutcome.Rejected);
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return new HistoryEnqueueResult(HistoryEnqueueOutcome.Closed);
            }

            int evicted = 0;
            while (_queue.Count >= _queueCapacity)
            {
                _queue.Dequeue();
                Interlocked.Increment(ref _droppedWrites);
                _dropsSinceFlush++;
                evicted++;
            }

            _queue.Enqueue(batch);
            InvalidateStatus();
            _signal.Set();
            return new HistoryEnqueueResult(
                evicted > 0 ? HistoryEnqueueOutcome.Evicted : HistoryEnqueueOutcome.Accepted,
                evicted);
        }
    }

    public async ValueTask<Result<bool>> FlushAsync(CancellationToken cancellationToken = default)
    {
        if (_readOnly)
        {
            return Result<bool>.Success(true);
        }

        if (_disposed)
        {
            return Result<bool>.Failure(WinTaskErrorCodes.HistoryUnavailable, "历史存储已关闭", "history-flush");
        }

        var waiter = new FlushWaiter();
        lock (_gate)
        {
            _flushWaiters.Add(waiter);
            _signal.Set();
        }

        using CancellationTokenRegistration registration = cancellationToken.Register(() => waiter.Completion.TrySetCanceled(cancellationToken));
        try
        {
            return await waiter.Completion.Task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return Result<bool>.Failure(WinTaskErrorCodes.Cancelled, "刷新历史写入已取消", "history-flush");
        }
    }

    public async ValueTask<Result<bool>> AppendAsync(HistoryWriteBatch batch, CancellationToken cancellationToken = default)
    {
        if (_disposed || !TryEnqueue(batch))
        {
            return Result<bool>.Failure(WinTaskErrorCodes.HistoryUnavailable, "历史存储已关闭", "history-append");
        }

        return await FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public ValueTask<Result<HistoryStatus>> GetStatusAsync(CancellationToken cancellationToken = default) =>
        new(DedicatedAsync.RunAsync(WorkDomain.HistoryRead, () => GetStatusCore(cancellationToken), cancellationToken));

    private Result<HistoryStatus> GetStatusCore(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            long nowTick = Environment.TickCount64;
            long epoch = Interlocked.Read(ref _statusEpoch);
            StatusCounts? counts;
            lock (_statusCacheGate)
            {
                counts = _statusCountsCache;
                if (counts is not null && (counts.Epoch != epoch || nowTick - counts.ComputedAtTickMs > 1_000))
                {
                    counts = null;
                }
            }

            if (counts is null)
            {
                using ReadConnectionLease lease = RentReadConnection();
                SqliteConnection connection = lease.Connection;
                long frames = 0;
                long samples = 0;
                long events = 0;
                long lifecycle = 0;
                long? earliest = null;
                long? latest = null;
                using SqliteCommand statusCommand = connection.CreateCommand();
                statusCommand.CommandText = """
                    SELECT (SELECT COUNT(*) FROM frames),
                           (SELECT COUNT(*) FROM process_samples),
                           (SELECT COUNT(*) FROM process_samples_minute),
                           (SELECT COUNT(*) FROM events),
                           (SELECT COUNT(*) FROM process_lifecycle),
                           (SELECT MIN(ts) FROM frames),
                           (SELECT MAX(ts) FROM frames),
                           (SELECT MIN(ts) FROM events),
                           (SELECT MAX(ts) FROM events);
                    """;
                using (SqliteDataReader reader = statusCommand.ExecuteReader())
                {
                    if (reader.Read())
                    {
                        frames = reader.IsDBNull(0) ? 0 : reader.GetInt64(0);
                        long rawSamples = reader.IsDBNull(1) ? 0 : reader.GetInt64(1);
                        long minuteSamples = reader.IsDBNull(2) ? 0 : reader.GetInt64(2);
                        samples = rawSamples + minuteSamples;
                        events = reader.IsDBNull(3) ? 0 : reader.GetInt64(3);
                        lifecycle = reader.IsDBNull(4) ? 0 : reader.GetInt64(4);
                        earliest = reader.IsDBNull(5) ? null : reader.GetInt64(5);
                        latest = reader.IsDBNull(6) ? null : reader.GetInt64(6);
                        long? eventEarliest = reader.IsDBNull(7) ? null : reader.GetInt64(7);
                        long? eventLatest = reader.IsDBNull(8) ? null : reader.GetInt64(8);
                        if (eventEarliest is { } ee && (earliest is null || ee < earliest))
                        {
                            earliest = ee;
                        }

                        if (eventLatest is { } el && (latest is null || el > latest))
                        {
                            latest = el;
                        }
                    }
                }

                int computedRetentionDays = ReadMetaInt(connection, "retention_days", 7);
                long computedMaxSize = ReadMetaLong(connection, "max_size_bytes", 2L * 1024 * 1024 * 1024);
                bool computedMinuteAggregation = ReadMetaInt(connection, "minute_aggregation", 1) != 0;
                counts = new StatusCounts(
                    (int)Math.Min(int.MaxValue, frames),
                    (int)Math.Min(int.MaxValue, samples),
                    (int)Math.Min(int.MaxValue, events),
                    (int)Math.Min(int.MaxValue, lifecycle),
                    earliest,
                    latest,
                    computedRetentionDays,
                    computedMaxSize,
                    computedMinuteAggregation,
                    epoch,
                    Environment.TickCount64);
                Interlocked.Increment(ref _statusQueryCount);
                lock (_statusCacheGate)
                {
                    if (Interlocked.Read(ref _statusEpoch) == counts.Epoch)
                    {
                        _statusCountsCache = counts;
                    }
                }
            }

            long dropped = Interlocked.Read(ref _droppedWrites);
            long failed = Interlocked.Read(ref _failedWrites);
            string? lastError = Volatile.Read(ref _lastWriteError);
            return Result<HistoryStatus>.Success(new HistoryStatus(
                Enabled: true,
                DatabasePath: _dbPath,
                SizeBytes: GetDatabaseSize(),
                EarliestUnixMs: counts.EarliestUnixMs,
                LatestUnixMs: counts.LatestUnixMs,
                RetentionDays: counts.RetentionDays,
                MaxSizeBytes: counts.MaxSizeBytes,
                FrameCount: counts.Frames,
                SampleCount: counts.Samples,
                EventCount: counts.Events,
                LifecycleCount: counts.Lifecycle,
                DroppedWrites: dropped,
                LastError: lastError,
                PartialData: dropped > 0 || failed > 0 || lastError is not null,
                MinuteAggregation: counts.MinuteAggregation,
                FailedWrites: failed,
                RetriedWrites: Interlocked.Read(ref _retriedWrites),
                WriteFaulted: _writeFaultActive || Volatile.Read(ref _dropsSinceFlush) > 0));
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            return Result<HistoryStatus>.Failure(TranslateException(ex, "history-status"));
        }
    }

    public ValueTask<Result<IReadOnlyList<HistoryFramePoint>>> QueryFramesAsync(HistoryFrameQuery query, CancellationToken cancellationToken = default) =>
        new(DedicatedAsync.RunAsync(WorkDomain.HistoryRead, () => QueryFramesCore(query, cancellationToken), cancellationToken));

    private Result<IReadOnlyList<HistoryFramePoint>> QueryFramesCore(HistoryFrameQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (query.ToUnixMs <= query.FromUnixMs)
        {
            return Result<IReadOnlyList<HistoryFramePoint>>.Success(Array.Empty<HistoryFramePoint>());
        }

        try
        {
            using ReadConnectionLease lease = RentReadConnection();
            SqliteConnection connection = lease.Connection;
            using SqliteCommand command = connection.CreateCommand();
            long bucketMs = ComputeBucketMs(query.FromUnixMs, query.ToUnixMs, query.MaxPoints);
            string memMax = _hasAggregateColumns
                ? "COALESCE(MAX(mem_used_max), MAX(mem_used_pct))"
                : "MAX(mem_used_pct)";
            string sampleCount = _hasAggregateColumns ? "SUM(COALESCE(sample_count, 1))" : "COUNT(*)";
            string missingCount = _hasAggregateColumns
                ? "SUM(COALESCE(missing_count, CASE WHEN cpu_avg IS NULL THEN 1 ELSE 0 END))"
                : "SUM(CASE WHEN cpu_avg IS NULL THEN 1 ELSE 0 END)";
            string firstTs = _hasAggregateColumns ? "MIN(COALESCE(first_ts, ts))" : "MIN(ts)";
            string lastTs = _hasAggregateColumns ? "MAX(COALESCE(last_ts, ts))" : "MAX(ts)";
            string netSendBytes = _hasAggregateColumns
                ? "SUM(COALESCE(net_send_bytes, CASE WHEN net_send_bps IS NULL THEN NULL ELSE net_send_bps * COALESCE(duration_seconds, interval_seconds, 5.0) END))"
                : "SUM(CASE WHEN net_send_bps IS NULL THEN NULL ELSE net_send_bps * COALESCE(interval_seconds, 5.0) END)";
            string netRecvBytes = _hasAggregateColumns
                ? "SUM(COALESCE(net_recv_bytes, CASE WHEN net_recv_bps IS NULL THEN NULL ELSE net_recv_bps * COALESCE(duration_seconds, interval_seconds, 5.0) END))"
                : "SUM(CASE WHEN net_recv_bps IS NULL THEN NULL ELSE net_recv_bps * COALESCE(interval_seconds, 5.0) END)";
            command.CommandText = $"""
                SELECT (ts / @bucket) * @bucket AS b,
                       MAX(resolution),
                       AVG(cpu_avg), MIN(cpu_min), MAX(cpu_max),
                       AVG(mem_used_pct), AVG(mem_avail_bytes), AVG(mem_total_bytes),
                       AVG(disk_activity), MAX(disk_latency_ms), AVG(disk_queue),
                       AVG(net_send_bps), AVG(net_recv_bps),
                       AVG(gpu_avg), MAX(gpu_max), AVG(battery_pct),
                       {memMax}, {sampleCount}, {missingCount}, {firstTs}, {lastTs},
                       {netSendBytes}, {netRecvBytes}
                FROM frames
                WHERE ts >= @from AND ts < @to AND (@includeMinutes <> 0 OR resolution = 0)
                GROUP BY b
                ORDER BY b
                """;
            AddParameter(command, "@bucket", SqliteType.Integer, bucketMs);
            AddParameter(command, "@from", SqliteType.Integer, query.FromUnixMs);
            AddParameter(command, "@to", SqliteType.Integer, query.ToUnixMs);
            AddParameter(command, "@includeMinutes", SqliteType.Integer, query.IncludeMinuteAggregates ? 1 : 0);
            var result = new List<HistoryFramePoint>();
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                long ts = reader.GetInt64(0);
                int storedResolution = reader.IsDBNull(1) ? 0 : reader.GetInt32(1);
                int resolutionMinutes = bucketMs >= 60_000
                    ? (int)Math.Max(1, bucketMs / 60_000)
                    : storedResolution == 1 ? 1 : 0;
                long samples = reader.IsDBNull(17) ? 1L : reader.GetInt64(17);
                result.Add(new HistoryFramePoint(
                    ts,
                    ReadNullableDouble(reader, 2),
                    ReadNullableDouble(reader, 5),
                    ReadNullableLong(reader, 6),
                    ReadNullableLong(reader, 7),
                    ReadNullableDouble(reader, 8),
                    ReadNullableDouble(reader, 9),
                    ReadNullableDouble(reader, 10),
                    ReadNullableDouble(reader, 11),
                    ReadNullableDouble(reader, 12),
                    ReadNullableDouble(reader, 13),
                    ReadNullableDouble(reader, 15),
                    resolutionMinutes,
                    ReadNullableDouble(reader, 3),
                    ReadNullableDouble(reader, 4),
                    ReadNullableDouble(reader, 14),
                    IntervalSeconds: bucketMs / 1000d,
                    MemoryUsedMaxPercent: ReadNullableDouble(reader, 16),
                    SampleCount: (int)Math.Clamp(samples, 0L, int.MaxValue),
                    MissingCount: reader.IsDBNull(18) ? 0 : (int)Math.Clamp(reader.GetInt64(18), 0L, int.MaxValue),
                    FirstUnixMs: ReadNullableLong(reader, 19),
                    LastUnixMs: ReadNullableLong(reader, 20),
                    NetworkSendBytes: ReadNullableDouble(reader, 21),
                    NetworkReceiveBytes: ReadNullableDouble(reader, 22)));
            }

            return Result<IReadOnlyList<HistoryFramePoint>>.Success(result);
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            return Result<IReadOnlyList<HistoryFramePoint>>.Failure(TranslateException(ex, "history-frames"));
        }
    }

    public ValueTask<Result<IReadOnlyList<HistoryProcessAggregate>>> QueryProcessesAsync(HistoryProcessQuery query, CancellationToken cancellationToken = default) =>
        new(DedicatedAsync.RunAsync(WorkDomain.HistoryRead, () => QueryProcessesCore(query, cancellationToken), cancellationToken));

    private Result<IReadOnlyList<HistoryProcessAggregate>> QueryProcessesCore(HistoryProcessQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (query.ToUnixMs <= query.FromUnixMs)
        {
            return Result<IReadOnlyList<HistoryProcessAggregate>>.Success(Array.Empty<HistoryProcessAggregate>());
        }

        try
        {
            using ReadConnectionLease lease = RentReadConnection();
            SqliteConnection connection = lease.Connection;
            int limit = Math.Clamp(query.Limit, 1, 200);
            long mid = query.FromUnixMs + ((query.ToUnixMs - query.FromUnixMs) / 2);

            // Phase 1 scans only the narrow aggregate columns to pick the top-N process keys, avoiding
            // string aggregation and wide-row sorting over the full sample history.
            var keys = new List<(long Pid, long StartUtc)>(limit);
            using (SqliteCommand topCommand = connection.CreateCommand())
            {
                topCommand.CommandText = """
                    SELECT pid, start_utc
                    FROM (
                        SELECT pid, start_utc, cpu_pct, mem_bytes
                        FROM process_samples WHERE pid <> 0 AND ts >= @from AND ts < @to
                        UNION ALL
                        SELECT pid, start_utc, cpu_pct, mem_bytes
                        FROM process_samples_minute WHERE pid <> 0 AND ts >= @from AND ts < @to
                    )
                    GROUP BY pid, start_utc
                    ORDER BY COALESCE(AVG(cpu_pct), -1) DESC, COALESCE(AVG(mem_bytes), 0) DESC, pid ASC, start_utc ASC
                    LIMIT @limit
                    """;
                AddParameter(topCommand, "@from", SqliteType.Integer, query.FromUnixMs);
                AddParameter(topCommand, "@to", SqliteType.Integer, query.ToUnixMs);
                AddParameter(topCommand, "@limit", SqliteType.Integer, limit);
                using SqliteDataReader reader = topCommand.ExecuteReader();
                while (reader.Read())
                {
                    keys.Add((reader.GetInt64(0), reader.GetInt64(1)));
                }
            }

            if (query.FocusKeys is { Count: > 0 } focusKeys)
            {
                // Watched/focused identities are resolved with an exact key join before any Top-N
                // cap, so low-CPU processes stay visible and are deduplicated against the top list.
                var unique = new HashSet<(long Pid, long StartUtc)>();
                for (int i = 0; i < focusKeys.Count && unique.Count < 1000; i++)
                {
                    ProcessKey focus = focusKeys[i];
                    if (focus.Pid != 0)
                    {
                        unique.Add(((long)focus.Pid, focus.CreationTime100ns));
                    }
                }

                if (unique.Count > 0)
                {
                    using SqliteCommand focusCommand = connection.CreateCommand();
                    var focusSql = new System.Text.StringBuilder(256);
                    focusSql.Append("WITH focus(pid, start_utc) AS (VALUES ");
                    int index = 0;
                    foreach ((long pid, long startUtc) in unique)
                    {
                        if (index > 0)
                        {
                            focusSql.Append(',');
                        }

                        focusSql.Append("(@p").Append(index).Append(", @s").Append(index).Append(')');
                        index++;
                    }

                    focusSql.Append("""
                        )
                        SELECT DISTINCT s.pid, s.start_utc
                        FROM (
                            SELECT pid, start_utc, ts FROM process_samples WHERE pid <> 0 AND ts >= @from AND ts < @to
                            UNION ALL
                            SELECT pid, start_utc, ts FROM process_samples_minute WHERE pid <> 0 AND ts >= @from AND ts < @to
                        ) s
                        JOIN focus f ON s.pid = f.pid AND s.start_utc = f.start_utc
                        ORDER BY s.pid, s.start_utc
                        """);
                    focusCommand.CommandText = focusSql.ToString();
                    index = 0;
                    foreach ((long pid, long startUtc) in unique)
                    {
                        AddParameter(focusCommand, "@p" + index.ToString(CultureInfo.InvariantCulture), SqliteType.Integer, pid);
                        AddParameter(focusCommand, "@s" + index.ToString(CultureInfo.InvariantCulture), SqliteType.Integer, startUtc);
                        index++;
                    }

                    AddParameter(focusCommand, "@from", SqliteType.Integer, query.FromUnixMs);
                    AddParameter(focusCommand, "@to", SqliteType.Integer, query.ToUnixMs);
                    var existing = new HashSet<(long Pid, long StartUtc)>(keys);
                    using SqliteDataReader focusReader = focusCommand.ExecuteReader();
                    while (focusReader.Read())
                    {
                        var key = (focusReader.GetInt64(0), focusReader.GetInt64(1));
                        if (existing.Add(key))
                        {
                            keys.Add(key);
                        }
                    }
                }
            }

            if (keys.Count == 0)
            {
                return Result<IReadOnlyList<HistoryProcessAggregate>>.Success(Array.Empty<HistoryProcessAggregate>());
            }

            // Phase 2 aggregates all winning keys in one statement (keys CTE joined against the
            // raw and minute tables) instead of re-preparing and running one query per key.
            var result = new List<HistoryProcessAggregate>(keys.Count);
            using SqliteCommand command = connection.CreateCommand();
            var sql = new System.Text.StringBuilder(640);
            sql.Append("WITH keys(k, pid, start_utc) AS (VALUES ");
            for (int k = 0; k < keys.Count; k++)
            {
                if (k > 0)
                {
                    sql.Append(',');
                }

                sql.Append('(').Append(k).Append(", @p").Append(k).Append(", @s").Append(k).Append(')');
            }

            string rawInterval = _hasIntervalColumn ? "s.interval_seconds" : "NULL";
            sql.Append("""
                )
                SELECT s.k, MAX(s.name),
                       AVG(s.cpu_avg), MAX(s.cpu_peak), CAST(AVG(s.mem_avg) AS INTEGER), MAX(s.mem_peak), AVG(s.disk_avg),
                       SUM(s.net_bytes), AVG(s.gpu_avg), SUM(s.sample_count), MIN(s.first_ts), MAX(s.last_ts),
                       AVG(CASE WHEN s.ts < @mid THEN s.cpu_avg END),
                       AVG(CASE WHEN s.ts >= @mid THEN s.cpu_avg END)
                FROM (
                    SELECT k.k AS k, s.ts, s.ts AS first_ts, s.ts AS last_ts, s.name,
                           s.cpu_pct AS cpu_avg, s.cpu_pct AS cpu_peak, s.mem_bytes AS mem_avg, s.mem_bytes AS mem_peak,
                           s.disk_bps AS disk_avg,
                           CASE WHEN s.net_mbps IS NULL THEN NULL ELSE s.net_mbps * 125000.0 * COALESCE(
                """);
            sql.Append(rawInterval).Append(", 5.0) END AS net_bytes,\n                           s.gpu_pct AS gpu_avg, 1 AS sample_count\n                    FROM keys k JOIN process_samples s ON s.pid = k.pid AND s.start_utc = k.start_utc\n                    WHERE s.pid <> 0 AND s.ts >= @from AND s.ts < @to\n                    UNION ALL\n                    SELECT k.k, s.ts, ");
            if (_hasAggregateColumns)
            {
                sql.Append("COALESCE(s.first_ts, s.ts), COALESCE(s.last_ts, s.ts), s.name, s.cpu_pct, COALESCE(s.cpu_peak, s.cpu_pct), s.mem_bytes, COALESCE(s.mem_peak, s.mem_bytes), s.disk_bps, CASE WHEN s.net_bytes_sum IS NOT NULL THEN s.net_bytes_sum WHEN s.net_mbps IS NULL THEN NULL ELSE s.net_mbps * 125000.0 * COALESCE(");
                sql.Append(rawInterval).Append(", 60.0) END, s.gpu_pct, COALESCE(s.sample_count, 1)");
            }
            else
            {
                sql.Append("s.ts, s.ts, s.name, s.cpu_pct, s.cpu_pct, s.mem_bytes, s.mem_bytes, s.disk_bps, CASE WHEN s.net_mbps IS NULL THEN NULL ELSE s.net_mbps * 125000.0 * COALESCE(");
                sql.Append(rawInterval).Append(", 60.0) END, s.gpu_pct, 1");
            }

            sql.Append(" FROM keys k JOIN process_samples_minute s ON s.pid = k.pid AND s.start_utc = k.start_utc WHERE s.pid <> 0 AND s.ts >= @from AND s.ts < @to ");
            sql.Append(") s GROUP BY s.k ORDER BY s.k");
            command.CommandText = sql.ToString();
            for (int k = 0; k < keys.Count; k++)
            {
                AddParameter(command, "@p" + k.ToString(CultureInfo.InvariantCulture), SqliteType.Integer, keys[k].Pid);
                AddParameter(command, "@s" + k.ToString(CultureInfo.InvariantCulture), SqliteType.Integer, keys[k].StartUtc);
            }

            AddParameter(command, "@from", SqliteType.Integer, query.FromUnixMs);
            AddParameter(command, "@to", SqliteType.Integer, query.ToUnixMs);
            AddParameter(command, "@mid", SqliteType.Integer, mid);
            using SqliteDataReader detailReader = command.ExecuteReader();
            while (detailReader.Read())
            {
                int index = detailReader.IsDBNull(0) ? -1 : (int)detailReader.GetInt64(0);
                if (index < 0 || index >= keys.Count)
                {
                    continue;
                }

                (long pid, long start) = keys[index];
                result.Add(new HistoryProcessAggregate(
                    new ProcessKey((uint)pid, start),
                    detailReader.IsDBNull(1) ? string.Empty : detailReader.GetString(1),
                    ReadNullableDouble(detailReader, 2),
                    ReadNullableDouble(detailReader, 3),
                    ReadNullableLong(detailReader, 4),
                    ReadNullableLong(detailReader, 5),
                    ReadNullableDouble(detailReader, 6),
                    ReadNullableDouble(detailReader, 7),
                    ReadNullableDouble(detailReader, 8),
                    detailReader.IsDBNull(9) ? 0 : (int)detailReader.GetInt64(9),
                    detailReader.IsDBNull(10) ? 0 : detailReader.GetInt64(10),
                    detailReader.IsDBNull(11) ? 0 : detailReader.GetInt64(11),
                    ReadNullableDouble(detailReader, 12),
                    ReadNullableDouble(detailReader, 13)));
            }

            return Result<IReadOnlyList<HistoryProcessAggregate>>.Success(result);
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            return Result<IReadOnlyList<HistoryProcessAggregate>>.Failure(TranslateException(ex, "history-processes"));
        }
    }

    public ValueTask<Result<IReadOnlyList<HistoryProcessSample>>> QueryProcessSamplesAsync(HistoryProcessSamplesQuery query, CancellationToken cancellationToken = default) =>
        new(DedicatedAsync.RunAsync(WorkDomain.HistoryRead, () => QueryProcessSamplesCore(query, cancellationToken), cancellationToken));

    public ValueTask<Result<IReadOnlyDictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>>> QueryProcessSamplesBatchAsync(
        HistoryProcessSamplesBatchQuery query,
        CancellationToken cancellationToken = default) =>
        new(DedicatedAsync.RunAsync(WorkDomain.HistoryRead, () => QueryProcessSamplesBatchCore(query, cancellationToken), cancellationToken));

    private Result<IReadOnlyDictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>> QueryProcessSamplesBatchCore(
        HistoryProcessSamplesBatchQuery query,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (query.ToUnixMs <= query.FromUnixMs)
        {
            return Result<IReadOnlyDictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>>.Success(
                new Dictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>());
        }

        var keys = new List<ProcessKey>();
        var seen = new HashSet<ProcessKey>();
        for (int i = 0; i < query.Keys.Count && keys.Count < 64; i++)
        {
            ProcessKey key = query.Keys[i];
            if (key.Pid != 0 && seen.Add(key))
            {
                keys.Add(key);
            }
        }

        if (keys.Count == 0)
        {
            return Result<IReadOnlyDictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>>.Success(
                new Dictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>());
        }

        try
        {
            using ReadConnectionLease lease = RentReadConnection();
            SqliteConnection connection = lease.Connection;
            using SqliteCommand command = connection.CreateCommand();
            string intervalColumn = _hasIntervalColumn ? "interval_seconds" : "NULL";
            var sql = new System.Text.StringBuilder(700);
            sql.Append("WITH keys(k, pid, start_utc) AS (VALUES ");
            for (int i = 0; i < keys.Count; i++)
            {
                if (i > 0)
                {
                    sql.Append(',');
                }

                sql.Append('(').Append(i).Append(", @p").Append(i).Append(", @s").Append(i).Append(')');
            }

            sql.Append("""
                )
                SELECT s.k, s.ts, s.name, s.cpu_pct, s.mem_bytes, s.disk_bps, s.net_mbps, s.gpu_pct, s.power, s.interval_seconds
                FROM (
                    SELECT x.k, x.ts, x.name, x.cpu_pct, x.mem_bytes, x.disk_bps, x.net_mbps, x.gpu_pct, x.power, x.interval_seconds,
                           ROW_NUMBER() OVER (PARTITION BY x.k ORDER BY x.ts DESC) AS rn
                    FROM (
                        SELECT k.k, s.ts, s.name, s.cpu_pct, s.mem_bytes, s.disk_bps, s.net_mbps, s.gpu_pct, s.power,
                """);
            sql.Append(intervalColumn).Append(" AS interval_seconds FROM keys k JOIN process_samples s ON s.pid = k.pid AND s.start_utc = k.start_utc WHERE s.pid <> 0 AND s.ts >= @from AND s.ts < @to ");
            sql.Append("UNION ALL SELECT k.k, s.ts, s.name, s.cpu_pct, s.mem_bytes, s.disk_bps, s.net_mbps, s.gpu_pct, s.power, ");
            sql.Append(intervalColumn).Append(" AS interval_seconds FROM keys k JOIN process_samples_minute s ON s.pid = k.pid AND s.start_utc = k.start_utc WHERE s.pid <> 0 AND s.ts >= @from AND s.ts < @to ");
            sql.Append(") x ) s WHERE s.rn <= @limit ORDER BY s.k, s.ts;");
            command.CommandText = sql.ToString();
            for (int i = 0; i < keys.Count; i++)
            {
                AddParameter(command, "@p" + i.ToString(CultureInfo.InvariantCulture), SqliteType.Integer, keys[i].Pid);
                AddParameter(command, "@s" + i.ToString(CultureInfo.InvariantCulture), SqliteType.Integer, keys[i].CreationTime100ns);
            }

            AddParameter(command, "@from", SqliteType.Integer, query.FromUnixMs);
            AddParameter(command, "@to", SqliteType.Integer, query.ToUnixMs);
            AddParameter(command, "@limit", SqliteType.Integer, Math.Clamp(query.LimitPerKey, 1, 10_000));
            var ordered = new List<HistoryProcessSample>[keys.Count];
            for (int i = 0; i < ordered.Length; i++)
            {
                ordered[i] = [];
            }

            using (SqliteDataReader reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    int k = reader.IsDBNull(0) ? -1 : (int)reader.GetInt64(0);
                    if ((uint)k >= (uint)keys.Count)
                    {
                        continue;
                    }

                    int power = reader.IsDBNull(8) ? -1 : reader.GetInt32(8);
                    ordered[k].Add(new HistoryProcessSample(
                        reader.GetInt64(1),
                        keys[k],
                        reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                        ReadNullableDouble(reader, 3),
                        ReadNullableLong(reader, 4),
                        ReadNullableDouble(reader, 5),
                        ReadNullableDouble(reader, 6),
                        ReadNullableDouble(reader, 7),
                        power is >= 0 and <= 4 ? (ProcessPowerLevel)power : null,
                        ReadNullableDouble(reader, 9)));
                }
            }

            var result = new Dictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>(keys.Count);
            for (int i = 0; i < keys.Count; i++)
            {
                result[keys[i]] = ordered[i].Count == 0 ? Array.Empty<HistoryProcessSample>() : ordered[i];
            }

            return Result<IReadOnlyDictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>>.Success(result);
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            return Result<IReadOnlyDictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>>.Failure(
                TranslateException(ex, "history-samples-batch"));
        }
    }

    private Result<IReadOnlyList<HistoryProcessSample>> QueryProcessSamplesCore(HistoryProcessSamplesQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using ReadConnectionLease lease = RentReadConnection();
            SqliteConnection connection = lease.Connection;
            using SqliteCommand command = connection.CreateCommand();
            string intervalColumn = _hasIntervalColumn ? "interval_seconds" : "NULL";
            command.CommandText = $"""
                SELECT ts, name, cpu_pct, mem_bytes, disk_bps, net_mbps, gpu_pct, power, interval_seconds
                FROM (
                    SELECT ts, name, cpu_pct, mem_bytes, disk_bps, net_mbps, gpu_pct, power, {intervalColumn} AS interval_seconds
                    FROM process_samples
                    WHERE pid <> 0 AND pid = @pid AND start_utc = @start AND ts >= @from AND ts < @to
                    UNION ALL
                    SELECT ts, name, cpu_pct, mem_bytes, disk_bps, net_mbps, gpu_pct, power, {intervalColumn} AS interval_seconds
                    FROM process_samples_minute
                    WHERE pid <> 0 AND pid = @pid AND start_utc = @start AND ts >= @from AND ts < @to
                )
                ORDER BY ts DESC
                LIMIT @limit
                """;
            AddParameter(command, "@pid", SqliteType.Integer, query.Key.Pid);
            AddParameter(command, "@start", SqliteType.Integer, query.Key.CreationTime100ns);
            AddParameter(command, "@from", SqliteType.Integer, query.FromUnixMs);
            AddParameter(command, "@to", SqliteType.Integer, query.ToUnixMs);
            AddParameter(command, "@limit", SqliteType.Integer, Math.Clamp(query.Limit, 1, 100_000));
            var result = new List<HistoryProcessSample>();
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                int power = reader.IsDBNull(7) ? -1 : reader.GetInt32(7);
                result.Add(new HistoryProcessSample(
                    reader.GetInt64(0),
                    query.Key,
                    reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                    ReadNullableDouble(reader, 2),
                    ReadNullableLong(reader, 3),
                    ReadNullableDouble(reader, 4),
                    ReadNullableDouble(reader, 5),
                    ReadNullableDouble(reader, 6),
                    power is >= 0 and <= 4 ? (ProcessPowerLevel)power : null,
                    ReadNullableDouble(reader, 8)));
            }

            result.Reverse();
            return Result<IReadOnlyList<HistoryProcessSample>>.Success(result);
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            return Result<IReadOnlyList<HistoryProcessSample>>.Failure(TranslateException(ex, "history-samples"));
        }
    }

    public ValueTask<Result<IReadOnlyList<HistoryProcessLifecycle>>> QueryLifecycleAsync(HistoryLifecycleQuery query, CancellationToken cancellationToken = default) =>
        new(DedicatedAsync.RunAsync(WorkDomain.HistoryRead, () => QueryLifecycleCore(query, cancellationToken), cancellationToken));

    private Result<IReadOnlyList<HistoryProcessLifecycle>> QueryLifecycleCore(HistoryLifecycleQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using ReadConnectionLease lease = RentReadConnection();
            SqliteConnection connection = lease.Connection;
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = """
                SELECT pid, start_utc, key_creation, end_utc, parent_pid, name, path, command_line, user_name, redacted
                FROM process_lifecycle
                WHERE pid <> 0 AND start_utc < @to AND (end_utc IS NULL OR end_utc > @from)
                ORDER BY start_utc DESC
                LIMIT @limit
                """;
            AddParameter(command, "@from", SqliteType.Integer, query.FromUnixMs);
            AddParameter(command, "@to", SqliteType.Integer, query.ToUnixMs);
            AddParameter(command, "@limit", SqliteType.Integer, Math.Clamp(query.Limit, 1, 20_000));
            var result = new List<HistoryProcessLifecycle>();
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                long startUnixMs = reader.GetInt64(1);
                long keyCreation = reader.IsDBNull(2) ? 0 : reader.GetInt64(2);
                if (keyCreation == 0)
                {
                    keyCreation = (startUnixMs + 11_644_473_600_000L) * 10_000L;
                }

                result.Add(new HistoryProcessLifecycle(
                    new ProcessKey((uint)reader.GetInt64(0), keyCreation),
                    reader.IsDBNull(5) ? string.Empty : reader.GetString(5),
                    startUnixMs,
                    reader.IsDBNull(3) ? null : reader.GetInt64(3),
                    (uint)reader.GetInt64(4),
                    reader.IsDBNull(6) ? null : reader.GetString(6),
                    reader.IsDBNull(7) ? null : reader.GetString(7),
                    reader.IsDBNull(8) ? null : reader.GetString(8),
                    !reader.IsDBNull(9) && reader.GetInt32(9) != 0));
            }

            return Result<IReadOnlyList<HistoryProcessLifecycle>>.Success(result);
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            return Result<IReadOnlyList<HistoryProcessLifecycle>>.Failure(TranslateException(ex, "history-lifecycle"));
        }
    }

    public ValueTask<Result<IReadOnlyList<HistoryEvent>>> QueryEventsAsync(HistoryEventQuery query, CancellationToken cancellationToken = default) =>
        new(DedicatedAsync.RunAsync(WorkDomain.HistoryRead, () => QueryEventsCore(query, cancellationToken), cancellationToken));

    private Result<IReadOnlyList<HistoryEvent>> QueryEventsCore(HistoryEventQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using ReadConnectionLease lease = RentReadConnection();
            SqliteConnection connection = lease.Connection;
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = """
                SELECT id, ts, kind, severity, title, detail, peak_value, top_pid, top_start_utc, top_name
                FROM events
                WHERE ts >= @from AND ts < @to
                ORDER BY ts DESC
                LIMIT @limit
                """;
            AddParameter(command, "@from", SqliteType.Integer, query.FromUnixMs);
            AddParameter(command, "@to", SqliteType.Integer, query.ToUnixMs);
            AddParameter(command, "@limit", SqliteType.Integer, Math.Clamp(query.Limit, 1, 10_000));
            var result = new List<HistoryEvent>();
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                ProcessKey? topKey = null;
                if (!reader.IsDBNull(7) && !reader.IsDBNull(8))
                {
                    topKey = new ProcessKey((uint)reader.GetInt64(7), reader.GetInt64(8));
                }

                string? topName = reader.IsDBNull(9) ? null : reader.GetString(9);
                if (topKey is { Pid: 0 })
                {
                    // Legacy rows could attribute an event to the hidden PID 0 idle pseudo-process.
                    topKey = null;
                    topName = null;
                }

                string kindText = reader.IsDBNull(2) ? HistoryEventKind.NoData.ToString() : reader.GetString(2);
                HistoryEventKind kind = Enum.TryParse(kindText, ignoreCase: true, out HistoryEventKind parsedKind)
                    ? parsedKind
                    : HistoryEventKind.NoData;
                result.Add(new HistoryEvent(
                    reader.GetInt64(1),
                    kind,
                    (HistoryEventSeverity)Math.Clamp(reader.IsDBNull(3) ? 0 : reader.GetInt32(3), 0, 2),
                    reader.IsDBNull(4) ? string.Empty : reader.GetString(4),
                    reader.IsDBNull(5) ? string.Empty : reader.GetString(5),
                    ReadNullableDouble(reader, 6),
                    topKey,
                    topName,
                    reader.GetInt64(0)));
            }

            return Result<IReadOnlyList<HistoryEvent>>.Success(result);
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            return Result<IReadOnlyList<HistoryEvent>>.Failure(TranslateException(ex, "history-events"));
        }
    }

    private async ValueTask FlushQueuedBeforeMaintenanceAsync(CancellationToken cancellationToken)
    {
        if (!_readOnly && !_disposed)
        {
            // Best-effort barrier: even when an earlier flush reported drops/failures, maintenance
            // must still advance past the writer queue and serialize behind the writer gate.
            _ = await FlushAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async ValueTask<Result<HistoryRetentionResult>> ApplyRetentionAsync(HistoryRetentionRequest request, CancellationToken cancellationToken = default)
    {
        await FlushQueuedBeforeMaintenanceAsync(cancellationToken).ConfigureAwait(false);
        return await DedicatedAsync.RunAsync(
            WorkDomain.HistoryWrite,
            () =>
            {
                lock (_maintenanceGate)
                {
                    return ApplyRetentionCore(request, cancellationToken);
                }
            },
            cancellationToken).ConfigureAwait(false);
    }

    private Result<HistoryRetentionResult> ApplyRetentionCore(HistoryRetentionRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            int retentionDays = Math.Clamp(request.RetentionDays, 7, 30);
            long cutoff = request.NowUnixMs - (retentionDays * 86_400_000L);
            long rawCutoff = request.AggregateMinutes && retentionDays > 7
                ? request.NowUnixMs - (7 * 86_400_000L)
                : cutoff;
            int aggregatedFrames = 0;
            int aggregatedProcesses = 0;
            if (request.AggregateMinutes && retentionDays > 7 && rawCutoff > cutoff)
            {
                (int frames, int processes) = AggregateMinutesCore(cutoff, rawCutoff, cancellationToken);
                aggregatedFrames = frames;
                aggregatedProcesses = processes;
            }

            int deletedFrames = 0;
            int deletedSamples = 0;
            int deletedLifecycle = 0;
            int deletedEvents = 0;
            using (SqliteConnection connection = OpenReadWrite())
            {
                ExecuteNonQuery(connection, "BEGIN IMMEDIATE;");
                try
                {
                    deletedFrames += ExecuteNonQuery(connection, "DELETE FROM frames WHERE ts < @cutoff;", ("@cutoff", cutoff));
                    deletedSamples += ExecuteNonQuery(connection, "DELETE FROM process_samples WHERE ts < @cutoff;", ("@cutoff", cutoff));
                    deletedSamples += ExecuteNonQuery(connection, "DELETE FROM process_samples_minute WHERE ts < @cutoff;", ("@cutoff", cutoff));
                    // Active processes (end_utc IS NULL) keep their identity record regardless of age:
                    // only completed lifecycles older than the retention cutoff are removed.
                    deletedLifecycle += ExecuteNonQuery(
                        connection,
                        "DELETE FROM process_lifecycle WHERE end_utc IS NOT NULL AND end_utc < @cutoff;",
                        ("@cutoff", cutoff));
                    deletedEvents += ExecuteNonQuery(connection, "DELETE FROM events WHERE ts < @cutoff;", ("@cutoff", cutoff));
                    ExecuteNonQuery(
                        connection,
                        "INSERT OR REPLACE INTO meta(key, value) VALUES ('retention_days', @v), ('max_size_bytes', @m), ('minute_aggregation', @a);",
                        ("@v", retentionDays.ToString(CultureInfo.InvariantCulture)),
                        ("@m", request.MaxSizeBytes.ToString(CultureInfo.InvariantCulture)),
                        ("@a", request.AggregateMinutes ? "1" : "0"));
                    ExecuteNonQuery(connection, "COMMIT;");
                    InvalidateStatus();
                }
                catch
                {
                    TryRollback(connection);
                    throw;
                }
            }

            bool sizeTargetMet = true;
            string? capacityStopReason = null;
            if (request.MaxSizeBytes > 0)
            {
                (int capFrames, int capSamples, int capLifecycle, int capEvents, bool capMet, string? capReason) =
                    EnforceSizeCap(request.MaxSizeBytes, request.NowUnixMs, request.DeleteOldestWholeDays);
                deletedFrames += capFrames;
                deletedSamples += capSamples;
                deletedLifecycle += capLifecycle;
                deletedEvents += capEvents;
                sizeTargetMet = capMet;
                capacityStopReason = capReason;
            }

            long? earliest = null;
            using (ReadConnectionLease lease = RentReadConnection())
            {
                earliest = ScalarNullableLong(lease.Connection, "SELECT MIN(ts) FROM frames;");
            }

            return Result<HistoryRetentionResult>.Success(new HistoryRetentionResult(
                deletedFrames,
                deletedSamples,
                deletedLifecycle,
                deletedEvents,
                aggregatedFrames,
                aggregatedProcesses,
                GetDatabaseSize(),
                earliest,
                sizeTargetMet,
                capacityStopReason));
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            return Result<HistoryRetentionResult>.Failure(TranslateException(ex, "history-retention"));
        }
    }

    public async ValueTask<Result<(int Frames, int Processes)>> AggregateMinutesAsync(long olderThanUnixMs, long keepUntilUnixMs, CancellationToken cancellationToken = default)
    {
        await FlushQueuedBeforeMaintenanceAsync(cancellationToken).ConfigureAwait(false);
        return await DedicatedAsync.RunAsync(WorkDomain.HistoryWrite, () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                lock (_maintenanceGate)
                {
                    return Result<(int, int)>.Success(AggregateMinutesCore(keepUntilUnixMs, olderThanUnixMs, cancellationToken));
                }
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                return Result<(int, int)>.Failure(TranslateException(ex, "history-aggregate"));
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    private (int Frames, int Processes) AggregateMinutesCore(long keepFromUnixMs, long rawBeforeUnixMs, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Only aggregate complete minute buckets fully inside [keep, raw): align the lower bound
        // up to the next minute start so a retention cutoff can never write a partial bucket.
        long keepAligned = (keepFromUnixMs + 59_999L) / 60_000L * 60_000L;
        rawBeforeUnixMs = (rawBeforeUnixMs / 60_000L) * 60_000L;
        if (rawBeforeUnixMs <= keepAligned)
        {
            return (0, 0);
        }

        using SqliteConnection connection = OpenReadWrite();
        ExecuteNonQuery(connection, "BEGIN IMMEDIATE;");
        try
        {
            int frames = AggregateMinuteFrames(connection, keepAligned, rawBeforeUnixMs);
            int processes = AggregateMinuteProcesses(connection, keepAligned, rawBeforeUnixMs);
            ExecuteNonQuery(connection, "DELETE FROM frames WHERE ts >= @keep AND ts < @raw AND resolution = 0;", ("@keep", keepAligned), ("@raw", rawBeforeUnixMs));
            ExecuteNonQuery(connection, "DELETE FROM process_samples WHERE ts >= @keep AND ts < @raw;", ("@keep", keepAligned), ("@raw", rawBeforeUnixMs));
            ExecuteNonQuery(connection, "COMMIT;");
            InvalidateStatus();
            return (frames, processes);
        }
        catch
        {
            TryRollback(connection);
            throw;
        }
    }

    private static int AggregateMinuteFrames(SqliteConnection connection, long keepUnixMs, long rawBeforeUnixMs)
    {
        const string OldDuration = "COALESCE(frames.duration_seconds, frames.interval_seconds, 60.0)";
        string sql = $$"""
            WITH raw AS (
                SELECT (ts / 60000) * 60000 AS b, ts,
                       COALESCE(interval_seconds, 5.0) AS w,
                       cpu_avg, COALESCE(cpu_min, cpu_avg) AS cpu_min, COALESCE(cpu_max, cpu_avg) AS cpu_max,
                       mem_used_pct, mem_avail_bytes, mem_total_bytes,
                       disk_activity, disk_latency_ms, disk_queue,
                       net_send_bps, net_recv_bps, gpu_avg, COALESCE(gpu_max, gpu_avg) AS gpu_max, battery_pct
                FROM frames
                WHERE ts >= @keep AND ts < @raw AND resolution = 0
            ),
            agg AS (
                SELECT b,
                       SUM(w) AS duration_seconds,
                       SUM(CASE WHEN cpu_avg IS NULL THEN 0 ELSE w END) AS cpu_weight,
                       SUM(CASE WHEN cpu_avg IS NULL THEN 0 ELSE cpu_avg * w END) AS cpu_sum,
                       MIN(cpu_min) AS cpu_min, MAX(cpu_max) AS cpu_max,
                       SUM(CASE WHEN mem_used_pct IS NULL THEN 0 ELSE w END) AS mem_weight,
                       SUM(CASE WHEN mem_used_pct IS NULL THEN 0 ELSE mem_used_pct * w END) AS mem_sum,
                       MAX(mem_used_pct) AS mem_used_max,
                       SUM(CASE WHEN mem_avail_bytes IS NULL THEN 0 ELSE w END) AS mem_avail_weight,
                       SUM(CASE WHEN mem_avail_bytes IS NULL THEN 0 ELSE mem_avail_bytes * w END) AS mem_avail_sum,
                       SUM(CASE WHEN mem_total_bytes IS NULL THEN 0 ELSE w END) AS mem_total_weight,
                       SUM(CASE WHEN mem_total_bytes IS NULL THEN 0 ELSE mem_total_bytes * w END) AS mem_total_sum,
                       SUM(CASE WHEN disk_activity IS NULL THEN 0 ELSE w END) AS disk_weight,
                       SUM(CASE WHEN disk_activity IS NULL THEN 0 ELSE disk_activity * w END) AS disk_sum,
                       MAX(disk_latency_ms) AS disk_latency_ms,
                       SUM(CASE WHEN disk_queue IS NULL THEN 0 ELSE w END) AS diskq_weight,
                       SUM(CASE WHEN disk_queue IS NULL THEN 0 ELSE disk_queue * w END) AS diskq_sum,
                       SUM(CASE WHEN net_send_bps IS NULL THEN 0 ELSE w END) AS netsend_weight,
                       SUM(CASE WHEN net_send_bps IS NULL THEN 0 ELSE net_send_bps * w END) AS netsend_sum,
                       SUM(CASE WHEN net_recv_bps IS NULL THEN 0 ELSE w END) AS netrecv_weight,
                       SUM(CASE WHEN net_recv_bps IS NULL THEN 0 ELSE net_recv_bps * w END) AS netrecv_sum,
                       SUM(CASE WHEN gpu_avg IS NULL THEN 0 ELSE w END) AS gpu_weight,
                       SUM(CASE WHEN gpu_avg IS NULL THEN 0 ELSE gpu_avg * w END) AS gpu_sum,
                       MAX(gpu_max) AS gpu_max,
                       SUM(CASE WHEN battery_pct IS NULL THEN 0 ELSE w END) AS battery_weight,
                       SUM(CASE WHEN battery_pct IS NULL THEN 0 ELSE battery_pct * w END) AS battery_sum,
                       MIN(ts) AS first_ts, MAX(ts) AS last_ts,
                       COUNT(*) AS sample_count,
                       SUM(CASE WHEN cpu_avg IS NULL THEN 1 ELSE 0 END) AS missing_count
                FROM raw
                GROUP BY b
            )
            INSERT INTO frames(
                ts, resolution, cpu_avg, cpu_min, cpu_max, mem_used_pct, mem_avail_bytes, mem_total_bytes,
                disk_activity, disk_latency_ms, disk_queue, net_send_bps, net_recv_bps, gpu_avg, gpu_max, battery_pct,
                interval_seconds, duration_seconds, sample_count, missing_count, first_ts, last_ts, mem_used_max,
                net_send_bytes, net_recv_bytes,
                cpu_weight, cpu_sum, mem_weight, mem_sum, mem_avail_weight, mem_avail_sum, mem_total_weight, mem_total_sum,
                disk_weight, disk_sum, diskq_weight, diskq_sum, netsend_weight, netsend_sum, netrecv_weight, netrecv_sum,
                gpu_weight, gpu_sum, battery_weight, battery_sum)
            SELECT b, 1,
                   cpu_sum / NULLIF(cpu_weight, 0), cpu_min, cpu_max,
                   mem_sum / NULLIF(mem_weight, 0), CAST(mem_avail_sum / NULLIF(mem_avail_weight, 0) AS INTEGER), CAST(mem_total_sum / NULLIF(mem_total_weight, 0) AS INTEGER),
                   disk_sum / NULLIF(disk_weight, 0), disk_latency_ms, diskq_sum / NULLIF(diskq_weight, 0),
                   netsend_sum / NULLIF(netsend_weight, 0), netrecv_sum / NULLIF(netrecv_weight, 0), gpu_sum / NULLIF(gpu_weight, 0), gpu_max,
                   battery_sum / NULLIF(battery_weight, 0),
                   60.0, duration_seconds, sample_count, missing_count, first_ts, last_ts, mem_used_max,
                   CASE WHEN netsend_weight > 0 THEN netsend_sum ELSE NULL END,
                   CASE WHEN netrecv_weight > 0 THEN netrecv_sum ELSE NULL END,
                   cpu_weight, cpu_sum, mem_weight, mem_sum, mem_avail_weight, mem_avail_sum, mem_total_weight, mem_total_sum,
                   disk_weight, disk_sum, diskq_weight, diskq_sum, netsend_weight, netsend_sum, netrecv_weight, netrecv_sum,
                   gpu_weight, gpu_sum, battery_weight, battery_sum
            FROM agg
            WHERE true
            ON CONFLICT(ts, resolution) DO UPDATE SET
                cpu_avg = CASE WHEN COALESCE(frames.cpu_weight, CASE WHEN frames.cpu_avg IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.cpu_weight <= 0 THEN NULL
                               ELSE (COALESCE(frames.cpu_sum, CASE WHEN frames.cpu_avg IS NULL THEN 0 ELSE frames.cpu_avg * {{OldDuration}} END) + excluded.cpu_sum)
                                    / NULLIF(COALESCE(frames.cpu_weight, CASE WHEN frames.cpu_avg IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.cpu_weight, 0) END,
                cpu_weight = COALESCE(frames.cpu_weight, CASE WHEN frames.cpu_avg IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.cpu_weight,
                cpu_sum = COALESCE(frames.cpu_sum, CASE WHEN frames.cpu_avg IS NULL THEN 0 ELSE frames.cpu_avg * {{OldDuration}} END) + excluded.cpu_sum,
                cpu_min = CASE WHEN COALESCE(frames.cpu_min, frames.cpu_avg) IS NULL THEN excluded.cpu_min
                               WHEN excluded.cpu_min IS NULL THEN COALESCE(frames.cpu_min, frames.cpu_avg)
                               ELSE MIN(COALESCE(frames.cpu_min, frames.cpu_avg), excluded.cpu_min) END,
                cpu_max = CASE WHEN COALESCE(frames.cpu_max, frames.cpu_avg) IS NULL THEN excluded.cpu_max
                               WHEN excluded.cpu_max IS NULL THEN COALESCE(frames.cpu_max, frames.cpu_avg)
                               ELSE MAX(COALESCE(frames.cpu_max, frames.cpu_avg), excluded.cpu_max) END,
                mem_used_pct = CASE WHEN COALESCE(frames.mem_weight, CASE WHEN frames.mem_used_pct IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.mem_weight <= 0 THEN NULL
                                    ELSE (COALESCE(frames.mem_sum, CASE WHEN frames.mem_used_pct IS NULL THEN 0 ELSE frames.mem_used_pct * {{OldDuration}} END) + excluded.mem_sum)
                                         / NULLIF(COALESCE(frames.mem_weight, CASE WHEN frames.mem_used_pct IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.mem_weight, 0) END,
                mem_weight = COALESCE(frames.mem_weight, CASE WHEN frames.mem_used_pct IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.mem_weight,
                mem_sum = COALESCE(frames.mem_sum, CASE WHEN frames.mem_used_pct IS NULL THEN 0 ELSE frames.mem_used_pct * {{OldDuration}} END) + excluded.mem_sum,
                mem_used_max = CASE WHEN frames.mem_used_max IS NULL THEN excluded.mem_used_max
                                    WHEN excluded.mem_used_max IS NULL THEN frames.mem_used_max
                                    ELSE MAX(frames.mem_used_max, excluded.mem_used_max) END,
                mem_avail_bytes = CASE WHEN COALESCE(frames.mem_avail_weight, CASE WHEN frames.mem_avail_bytes IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.mem_avail_weight <= 0 THEN NULL
                                       ELSE CAST((COALESCE(frames.mem_avail_sum, CASE WHEN frames.mem_avail_bytes IS NULL THEN 0 ELSE frames.mem_avail_bytes * {{OldDuration}} END) + excluded.mem_avail_sum)
                                            / NULLIF(COALESCE(frames.mem_avail_weight, CASE WHEN frames.mem_avail_bytes IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.mem_avail_weight, 0) AS INTEGER) END,
                mem_avail_weight = COALESCE(frames.mem_avail_weight, CASE WHEN frames.mem_avail_bytes IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.mem_avail_weight,
                mem_avail_sum = COALESCE(frames.mem_avail_sum, CASE WHEN frames.mem_avail_bytes IS NULL THEN 0 ELSE frames.mem_avail_bytes * {{OldDuration}} END) + excluded.mem_avail_sum,
                mem_total_bytes = CASE WHEN COALESCE(frames.mem_total_weight, CASE WHEN frames.mem_total_bytes IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.mem_total_weight <= 0 THEN NULL
                                       ELSE CAST((COALESCE(frames.mem_total_sum, CASE WHEN frames.mem_total_bytes IS NULL THEN 0 ELSE frames.mem_total_bytes * {{OldDuration}} END) + excluded.mem_total_sum)
                                            / NULLIF(COALESCE(frames.mem_total_weight, CASE WHEN frames.mem_total_bytes IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.mem_total_weight, 0) AS INTEGER) END,
                mem_total_weight = COALESCE(frames.mem_total_weight, CASE WHEN frames.mem_total_bytes IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.mem_total_weight,
                mem_total_sum = COALESCE(frames.mem_total_sum, CASE WHEN frames.mem_total_bytes IS NULL THEN 0 ELSE frames.mem_total_bytes * {{OldDuration}} END) + excluded.mem_total_sum,
                disk_activity = CASE WHEN COALESCE(frames.disk_weight, CASE WHEN frames.disk_activity IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.disk_weight <= 0 THEN NULL
                                     ELSE (COALESCE(frames.disk_sum, CASE WHEN frames.disk_activity IS NULL THEN 0 ELSE frames.disk_activity * {{OldDuration}} END) + excluded.disk_sum)
                                          / NULLIF(COALESCE(frames.disk_weight, CASE WHEN frames.disk_activity IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.disk_weight, 0) END,
                disk_weight = COALESCE(frames.disk_weight, CASE WHEN frames.disk_activity IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.disk_weight,
                disk_sum = COALESCE(frames.disk_sum, CASE WHEN frames.disk_activity IS NULL THEN 0 ELSE frames.disk_activity * {{OldDuration}} END) + excluded.disk_sum,
                disk_latency_ms = CASE WHEN frames.disk_latency_ms IS NULL THEN excluded.disk_latency_ms
                                       WHEN excluded.disk_latency_ms IS NULL THEN frames.disk_latency_ms
                                       ELSE MAX(frames.disk_latency_ms, excluded.disk_latency_ms) END,
                disk_queue = CASE WHEN COALESCE(frames.diskq_weight, CASE WHEN frames.disk_queue IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.diskq_weight <= 0 THEN NULL
                                  ELSE (COALESCE(frames.diskq_sum, CASE WHEN frames.disk_queue IS NULL THEN 0 ELSE frames.disk_queue * {{OldDuration}} END) + excluded.diskq_sum)
                                       / NULLIF(COALESCE(frames.diskq_weight, CASE WHEN frames.disk_queue IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.diskq_weight, 0) END,
                diskq_weight = COALESCE(frames.diskq_weight, CASE WHEN frames.disk_queue IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.diskq_weight,
                diskq_sum = COALESCE(frames.diskq_sum, CASE WHEN frames.disk_queue IS NULL THEN 0 ELSE frames.disk_queue * {{OldDuration}} END) + excluded.diskq_sum,
                net_send_bps = CASE WHEN COALESCE(frames.netsend_weight, CASE WHEN frames.net_send_bps IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.netsend_weight <= 0 THEN NULL
                                    ELSE (COALESCE(frames.netsend_sum, CASE WHEN frames.net_send_bps IS NULL THEN 0 ELSE frames.net_send_bps * {{OldDuration}} END) + excluded.netsend_sum)
                                         / NULLIF(COALESCE(frames.netsend_weight, CASE WHEN frames.net_send_bps IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.netsend_weight, 0) END,
                netsend_weight = COALESCE(frames.netsend_weight, CASE WHEN frames.net_send_bps IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.netsend_weight,
                netsend_sum = COALESCE(frames.netsend_sum, CASE WHEN frames.net_send_bps IS NULL THEN 0 ELSE frames.net_send_bps * {{OldDuration}} END) + excluded.netsend_sum,
                net_recv_bps = CASE WHEN COALESCE(frames.netrecv_weight, CASE WHEN frames.net_recv_bps IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.netrecv_weight <= 0 THEN NULL
                                    ELSE (COALESCE(frames.netrecv_sum, CASE WHEN frames.net_recv_bps IS NULL THEN 0 ELSE frames.net_recv_bps * {{OldDuration}} END) + excluded.netrecv_sum)
                                         / NULLIF(COALESCE(frames.netrecv_weight, CASE WHEN frames.net_recv_bps IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.netrecv_weight, 0) END,
                netrecv_weight = COALESCE(frames.netrecv_weight, CASE WHEN frames.net_recv_bps IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.netrecv_weight,
                netrecv_sum = COALESCE(frames.netrecv_sum, CASE WHEN frames.net_recv_bps IS NULL THEN 0 ELSE frames.net_recv_bps * {{OldDuration}} END) + excluded.netrecv_sum,
                gpu_avg = CASE WHEN COALESCE(frames.gpu_weight, CASE WHEN frames.gpu_avg IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.gpu_weight <= 0 THEN NULL
                               ELSE (COALESCE(frames.gpu_sum, CASE WHEN frames.gpu_avg IS NULL THEN 0 ELSE frames.gpu_avg * {{OldDuration}} END) + excluded.gpu_sum)
                                    / NULLIF(COALESCE(frames.gpu_weight, CASE WHEN frames.gpu_avg IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.gpu_weight, 0) END,
                gpu_weight = COALESCE(frames.gpu_weight, CASE WHEN frames.gpu_avg IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.gpu_weight,
                gpu_sum = COALESCE(frames.gpu_sum, CASE WHEN frames.gpu_avg IS NULL THEN 0 ELSE frames.gpu_avg * {{OldDuration}} END) + excluded.gpu_sum,
                gpu_max = CASE WHEN frames.gpu_max IS NULL THEN excluded.gpu_max WHEN excluded.gpu_max IS NULL THEN frames.gpu_max ELSE MAX(frames.gpu_max, excluded.gpu_max) END,
                battery_pct = CASE WHEN COALESCE(frames.battery_weight, CASE WHEN frames.battery_pct IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.battery_weight <= 0 THEN NULL
                                   ELSE (COALESCE(frames.battery_sum, CASE WHEN frames.battery_pct IS NULL THEN 0 ELSE frames.battery_pct * {{OldDuration}} END) + excluded.battery_sum)
                                        / NULLIF(COALESCE(frames.battery_weight, CASE WHEN frames.battery_pct IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.battery_weight, 0) END,
                battery_weight = COALESCE(frames.battery_weight, CASE WHEN frames.battery_pct IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.battery_weight,
                battery_sum = COALESCE(frames.battery_sum, CASE WHEN frames.battery_pct IS NULL THEN 0 ELSE frames.battery_pct * {{OldDuration}} END) + excluded.battery_sum,
                duration_seconds = {{OldDuration}} + excluded.duration_seconds,
                sample_count = COALESCE(frames.sample_count, 1) + excluded.sample_count,
                missing_count = COALESCE(frames.missing_count, 0) + excluded.missing_count,
                first_ts = CASE WHEN frames.first_ts IS NULL THEN excluded.first_ts WHEN excluded.first_ts IS NULL THEN frames.first_ts ELSE MIN(frames.first_ts, excluded.first_ts) END,
                last_ts = CASE WHEN frames.last_ts IS NULL THEN excluded.last_ts WHEN excluded.last_ts IS NULL THEN frames.last_ts ELSE MAX(frames.last_ts, excluded.last_ts) END,
                net_send_bytes = CASE WHEN COALESCE(frames.net_send_bytes, CASE WHEN frames.net_send_bps IS NULL THEN NULL ELSE frames.net_send_bps * {{OldDuration}} END) IS NULL AND excluded.net_send_bytes IS NULL THEN NULL
                                      ELSE COALESCE(frames.net_send_bytes, CASE WHEN frames.net_send_bps IS NULL THEN 0 ELSE frames.net_send_bps * {{OldDuration}} END, 0) + COALESCE(excluded.net_send_bytes, 0) END,
                net_recv_bytes = CASE WHEN COALESCE(frames.net_recv_bytes, CASE WHEN frames.net_recv_bps IS NULL THEN NULL ELSE frames.net_recv_bps * {{OldDuration}} END) IS NULL AND excluded.net_recv_bytes IS NULL THEN NULL
                                      ELSE COALESCE(frames.net_recv_bytes, CASE WHEN frames.net_recv_bps IS NULL THEN 0 ELSE frames.net_recv_bps * {{OldDuration}} END, 0) + COALESCE(excluded.net_recv_bytes, 0) END;
            """;
        return ExecuteNonQuery(connection, sql, ("@keep", keepUnixMs), ("@raw", rawBeforeUnixMs));
    }

    private static int AggregateMinuteProcesses(SqliteConnection connection, long keepUnixMs, long rawBeforeUnixMs)
    {
        const string OldDuration = "COALESCE(process_samples_minute.duration_seconds, process_samples_minute.interval_seconds, 60.0)";
        string sql = $$"""
            WITH raw AS (
                SELECT (ts / 60000) * 60000 AS b, pid, start_utc, name, ts, COALESCE(interval_seconds, 5.0) AS w,
                       cpu_pct, mem_bytes, disk_bps, net_mbps, gpu_pct, power
                FROM process_samples
                WHERE ts >= @keep AND ts < @raw
            ),
            per_key AS (
                SELECT b, pid, start_utc, MAX(name) AS name,
                       COUNT(*) AS sample_count,
                       SUM(CASE WHEN cpu_pct IS NULL THEN 1 ELSE 0 END) AS missing_count,
                       MIN(ts) AS first_ts, MAX(ts) AS last_ts,
                       SUM(w) AS duration_seconds,
                       SUM(CASE WHEN cpu_pct IS NULL THEN 0 ELSE w END) AS cpu_weight,
                       SUM(CASE WHEN cpu_pct IS NULL THEN 0 ELSE cpu_pct * w END) AS cpu_sum,
                       MAX(cpu_pct) AS cpu_peak,
                       SUM(CASE WHEN mem_bytes IS NULL THEN 0 ELSE w END) AS mem_weight,
                       SUM(CASE WHEN mem_bytes IS NULL THEN 0 ELSE mem_bytes * w END) AS mem_sum,
                       MAX(mem_bytes) AS mem_peak,
                       SUM(CASE WHEN disk_bps IS NULL THEN 0 ELSE w END) AS disk_weight,
                       SUM(CASE WHEN disk_bps IS NULL THEN 0 ELSE disk_bps * w END) AS disk_sum,
                       MAX(disk_bps) AS disk_peak,
                       SUM(CASE WHEN net_mbps IS NULL THEN 0 ELSE w END) AS net_weight,
                       SUM(CASE WHEN net_mbps IS NULL THEN 0 ELSE net_mbps * w END) AS net_sum,
                       MAX(net_mbps) AS net_peak,
                       CASE WHEN SUM(CASE WHEN net_mbps IS NULL THEN 1 ELSE 0 END) = COUNT(*) THEN NULL
                            ELSE SUM(CASE WHEN net_mbps IS NULL THEN 0 ELSE net_mbps * w * 125000.0 END) END AS net_bytes_sum,
                       SUM(CASE WHEN gpu_pct IS NULL THEN 0 ELSE w END) AS gpu_weight,
                       SUM(CASE WHEN gpu_pct IS NULL THEN 0 ELSE gpu_pct * w END) AS gpu_sum,
                       MAX(gpu_pct) AS gpu_peak,
                       MAX(power) AS power
                FROM raw
                GROUP BY b, pid, start_utc
            ),
            ranked AS (
                SELECT *, ROW_NUMBER() OVER (
                    PARTITION BY b
                    ORDER BY COALESCE(cpu_sum / NULLIF(cpu_weight, 0), -1) DESC,
                             COALESCE(mem_sum / NULLIF(mem_weight, 0), 0) DESC,
                             pid ASC, start_utc ASC) AS rn
                FROM per_key
            )
            INSERT INTO process_samples_minute(
                ts, pid, start_utc, name, cpu_pct, mem_bytes, disk_bps, net_mbps, gpu_pct, power, interval_seconds,
                duration_seconds, sample_count, missing_count, first_ts, last_ts,
                cpu_weight, cpu_sum, cpu_peak, mem_weight, mem_sum, mem_peak,
                disk_weight, disk_sum, disk_peak, net_weight, net_sum, net_peak, net_bytes_sum,
                gpu_weight, gpu_sum, gpu_peak)
            SELECT b, pid, start_utc, name,
                   cpu_sum / NULLIF(cpu_weight, 0),
                   CASE WHEN mem_weight > 0 THEN CAST(mem_sum / mem_weight AS INTEGER) ELSE NULL END,
                   disk_sum / NULLIF(disk_weight, 0),
                   net_sum / NULLIF(net_weight, 0),
                   gpu_sum / NULLIF(gpu_weight, 0),
                   power, 60.0, duration_seconds, sample_count, missing_count, first_ts, last_ts,
                   cpu_weight, cpu_sum, cpu_peak, mem_weight, mem_sum, mem_peak,
                   disk_weight, disk_sum, disk_peak, net_weight, net_sum, net_peak, net_bytes_sum,
                   gpu_weight, gpu_sum, gpu_peak
            FROM ranked
            WHERE rn <= 20
            ON CONFLICT(ts, pid, start_utc) DO UPDATE SET
                name = CASE WHEN excluded.name <> '' THEN excluded.name ELSE process_samples_minute.name END,
                cpu_pct = CASE WHEN COALESCE(process_samples_minute.cpu_weight, CASE WHEN process_samples_minute.cpu_pct IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.cpu_weight <= 0 THEN NULL
                               ELSE (COALESCE(process_samples_minute.cpu_sum, CASE WHEN process_samples_minute.cpu_pct IS NULL THEN 0 ELSE process_samples_minute.cpu_pct * {{OldDuration}} END) + excluded.cpu_sum)
                                    / NULLIF(COALESCE(process_samples_minute.cpu_weight, CASE WHEN process_samples_minute.cpu_pct IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.cpu_weight, 0) END,
                cpu_weight = COALESCE(process_samples_minute.cpu_weight, CASE WHEN process_samples_minute.cpu_pct IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.cpu_weight,
                cpu_sum = COALESCE(process_samples_minute.cpu_sum, CASE WHEN process_samples_minute.cpu_pct IS NULL THEN 0 ELSE process_samples_minute.cpu_pct * {{OldDuration}} END) + excluded.cpu_sum,
                cpu_peak = CASE WHEN COALESCE(process_samples_minute.cpu_peak, process_samples_minute.cpu_pct) IS NULL THEN excluded.cpu_peak
                                WHEN excluded.cpu_peak IS NULL THEN COALESCE(process_samples_minute.cpu_peak, process_samples_minute.cpu_pct)
                                ELSE MAX(COALESCE(process_samples_minute.cpu_peak, process_samples_minute.cpu_pct), excluded.cpu_peak) END,
                mem_bytes = CASE WHEN COALESCE(process_samples_minute.mem_weight, CASE WHEN process_samples_minute.mem_bytes IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.mem_weight <= 0 THEN NULL
                                 ELSE CAST((COALESCE(process_samples_minute.mem_sum, CASE WHEN process_samples_minute.mem_bytes IS NULL THEN 0 ELSE process_samples_minute.mem_bytes * {{OldDuration}} END) + excluded.mem_sum)
                                      / NULLIF(COALESCE(process_samples_minute.mem_weight, CASE WHEN process_samples_minute.mem_bytes IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.mem_weight, 0) AS INTEGER) END,
                mem_weight = COALESCE(process_samples_minute.mem_weight, CASE WHEN process_samples_minute.mem_bytes IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.mem_weight,
                mem_sum = COALESCE(process_samples_minute.mem_sum, CASE WHEN process_samples_minute.mem_bytes IS NULL THEN 0 ELSE process_samples_minute.mem_bytes * {{OldDuration}} END) + excluded.mem_sum,
                mem_peak = CASE WHEN COALESCE(process_samples_minute.mem_peak, process_samples_minute.mem_bytes) IS NULL THEN excluded.mem_peak
                                WHEN excluded.mem_peak IS NULL THEN COALESCE(process_samples_minute.mem_peak, process_samples_minute.mem_bytes)
                                ELSE MAX(COALESCE(process_samples_minute.mem_peak, process_samples_minute.mem_bytes), excluded.mem_peak) END,
                disk_bps = CASE WHEN COALESCE(process_samples_minute.disk_weight, CASE WHEN process_samples_minute.disk_bps IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.disk_weight <= 0 THEN NULL
                                ELSE (COALESCE(process_samples_minute.disk_sum, CASE WHEN process_samples_minute.disk_bps IS NULL THEN 0 ELSE process_samples_minute.disk_bps * {{OldDuration}} END) + excluded.disk_sum)
                                     / NULLIF(COALESCE(process_samples_minute.disk_weight, CASE WHEN process_samples_minute.disk_bps IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.disk_weight, 0) END,
                disk_weight = COALESCE(process_samples_minute.disk_weight, CASE WHEN process_samples_minute.disk_bps IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.disk_weight,
                disk_sum = COALESCE(process_samples_minute.disk_sum, CASE WHEN process_samples_minute.disk_bps IS NULL THEN 0 ELSE process_samples_minute.disk_bps * {{OldDuration}} END) + excluded.disk_sum,
                disk_peak = CASE WHEN COALESCE(process_samples_minute.disk_peak, process_samples_minute.disk_bps) IS NULL THEN excluded.disk_peak
                                 WHEN excluded.disk_peak IS NULL THEN COALESCE(process_samples_minute.disk_peak, process_samples_minute.disk_bps)
                                 ELSE MAX(COALESCE(process_samples_minute.disk_peak, process_samples_minute.disk_bps), excluded.disk_peak) END,
                net_mbps = CASE WHEN COALESCE(process_samples_minute.net_weight, CASE WHEN process_samples_minute.net_mbps IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.net_weight <= 0 THEN NULL
                                ELSE (COALESCE(process_samples_minute.net_sum, CASE WHEN process_samples_minute.net_mbps IS NULL THEN 0 ELSE process_samples_minute.net_mbps * {{OldDuration}} END) + excluded.net_sum)
                                     / NULLIF(COALESCE(process_samples_minute.net_weight, CASE WHEN process_samples_minute.net_mbps IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.net_weight, 0) END,
                net_weight = COALESCE(process_samples_minute.net_weight, CASE WHEN process_samples_minute.net_mbps IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.net_weight,
                net_sum = COALESCE(process_samples_minute.net_sum, CASE WHEN process_samples_minute.net_mbps IS NULL THEN 0 ELSE process_samples_minute.net_mbps * {{OldDuration}} END) + excluded.net_sum,
                net_peak = CASE WHEN COALESCE(process_samples_minute.net_peak, process_samples_minute.net_mbps) IS NULL THEN excluded.net_peak
                                WHEN excluded.net_peak IS NULL THEN COALESCE(process_samples_minute.net_peak, process_samples_minute.net_mbps)
                                ELSE MAX(COALESCE(process_samples_minute.net_peak, process_samples_minute.net_mbps), excluded.net_peak) END,
                net_bytes_sum = CASE WHEN COALESCE(process_samples_minute.net_bytes_sum, CASE WHEN process_samples_minute.net_mbps IS NULL THEN NULL ELSE process_samples_minute.net_mbps * 125000.0 * {{OldDuration}} END) IS NULL AND excluded.net_bytes_sum IS NULL THEN NULL
                                     ELSE COALESCE(process_samples_minute.net_bytes_sum, CASE WHEN process_samples_minute.net_mbps IS NULL THEN 0 ELSE process_samples_minute.net_mbps * 125000.0 * {{OldDuration}} END, 0) + COALESCE(excluded.net_bytes_sum, 0) END,
                gpu_pct = CASE WHEN COALESCE(process_samples_minute.gpu_weight, CASE WHEN process_samples_minute.gpu_pct IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.gpu_weight <= 0 THEN NULL
                               ELSE (COALESCE(process_samples_minute.gpu_sum, CASE WHEN process_samples_minute.gpu_pct IS NULL THEN 0 ELSE process_samples_minute.gpu_pct * {{OldDuration}} END) + excluded.gpu_sum)
                                    / NULLIF(COALESCE(process_samples_minute.gpu_weight, CASE WHEN process_samples_minute.gpu_pct IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.gpu_weight, 0) END,
                gpu_weight = COALESCE(process_samples_minute.gpu_weight, CASE WHEN process_samples_minute.gpu_pct IS NULL THEN 0 ELSE {{OldDuration}} END) + excluded.gpu_weight,
                gpu_sum = COALESCE(process_samples_minute.gpu_sum, CASE WHEN process_samples_minute.gpu_pct IS NULL THEN 0 ELSE process_samples_minute.gpu_pct * {{OldDuration}} END) + excluded.gpu_sum,
                gpu_peak = CASE WHEN COALESCE(process_samples_minute.gpu_peak, process_samples_minute.gpu_pct) IS NULL THEN excluded.gpu_peak
                                WHEN excluded.gpu_peak IS NULL THEN COALESCE(process_samples_minute.gpu_peak, process_samples_minute.gpu_pct)
                                ELSE MAX(COALESCE(process_samples_minute.gpu_peak, process_samples_minute.gpu_pct), excluded.gpu_peak) END,
                duration_seconds = {{OldDuration}} + excluded.duration_seconds,
                sample_count = COALESCE(process_samples_minute.sample_count, 1) + excluded.sample_count,
                missing_count = COALESCE(process_samples_minute.missing_count, 0) + excluded.missing_count,
                first_ts = CASE WHEN process_samples_minute.first_ts IS NULL THEN excluded.first_ts WHEN excluded.first_ts IS NULL THEN process_samples_minute.first_ts ELSE MIN(process_samples_minute.first_ts, excluded.first_ts) END,
                last_ts = CASE WHEN process_samples_minute.last_ts IS NULL THEN excluded.last_ts WHEN excluded.last_ts IS NULL THEN process_samples_minute.last_ts ELSE MAX(process_samples_minute.last_ts, excluded.last_ts) END,
                power = CASE WHEN excluded.power IS NULL THEN process_samples_minute.power WHEN process_samples_minute.power IS NULL THEN excluded.power ELSE MAX(process_samples_minute.power, excluded.power) END;
            """;
        return ExecuteNonQuery(connection, sql, ("@keep", keepUnixMs), ("@raw", rawBeforeUnixMs));
    }

    public async ValueTask<Result<HistoryDeleteResult>> DeleteAllAsync(CancellationToken cancellationToken = default)
    {
        await FlushQueuedBeforeMaintenanceAsync(cancellationToken).ConfigureAwait(false);
        return await DedicatedAsync.RunAsync(
            WorkDomain.HistoryWrite,
            () =>
            {
                lock (_maintenanceGate)
                {
                    return DeleteAllCore(cancellationToken).GetAwaiter().GetResult();
                }
            },
            cancellationToken).ConfigureAwait(false);
    }

    private ValueTask<Result<HistoryDeleteResult>> DeleteAllCore(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using SqliteConnection connection = OpenReadWrite();
            ExecuteNonQuery(connection, "BEGIN IMMEDIATE;");
            try
            {
                int frames = ExecuteNonQuery(connection, "DELETE FROM frames;");
                int samples = ExecuteNonQuery(connection, "DELETE FROM process_samples;")
                    + ExecuteNonQuery(connection, "DELETE FROM process_samples_minute;");
                int lifecycle = ExecuteNonQuery(connection, "DELETE FROM process_lifecycle;");
                int events = ExecuteNonQuery(connection, "DELETE FROM events;");
                ExecuteNonQuery(connection, "COMMIT;");
                InvalidateStatus();
                ExecuteNonQuery(connection, "PRAGMA wal_checkpoint(TRUNCATE);");
                return ValueTask.FromResult(Result<HistoryDeleteResult>.Success(new HistoryDeleteResult(frames, samples, events, lifecycle)));
            }
            catch
            {
                TryRollback(connection);
                throw;
            }
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            return ValueTask.FromResult(Result<HistoryDeleteResult>.Failure(TranslateException(ex, "history-delete-all")));
        }
    }

    public async ValueTask<Result<int>> DeleteProcessAsync(ProcessKey key, CancellationToken cancellationToken = default)
    {
        await FlushQueuedBeforeMaintenanceAsync(cancellationToken).ConfigureAwait(false);
        return await DedicatedAsync.RunAsync(
            WorkDomain.HistoryWrite,
            () =>
            {
                lock (_maintenanceGate)
                {
                    return DeleteProcessCore(key, cancellationToken).GetAwaiter().GetResult();
                }
            },
            cancellationToken).ConfigureAwait(false);
    }

    private ValueTask<Result<int>> DeleteProcessCore(ProcessKey key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using SqliteConnection connection = OpenReadWrite();
            ExecuteNonQuery(connection, "BEGIN IMMEDIATE;");
            try
            {
                int deleted = 0;
                deleted += ExecuteNonQuery(connection, "DELETE FROM process_samples WHERE pid = @pid AND start_utc = @start;", ("@pid", key.Pid), ("@start", key.CreationTime100ns));
                deleted += ExecuteNonQuery(connection, "DELETE FROM process_samples_minute WHERE pid = @pid AND start_utc = @start;", ("@pid", key.Pid), ("@start", key.CreationTime100ns));
                deleted += ExecuteNonQuery(
                    connection,
                    "DELETE FROM process_lifecycle WHERE pid = @pid AND (key_creation = @start OR (key_creation = 0 AND (start_utc + 11644473600000) * 10000 = @start));",
                    ("@pid", key.Pid),
                    ("@start", key.CreationTime100ns));
                deleted += ExecuteNonQuery(connection, "DELETE FROM events WHERE top_pid = @pid AND top_start_utc = @start;", ("@pid", key.Pid), ("@start", key.CreationTime100ns));
                ExecuteNonQuery(connection, "COMMIT;");
                InvalidateStatus();
                return ValueTask.FromResult(Result<int>.Success(deleted));
            }
            catch
            {
                TryRollback(connection);
                throw;
            }
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            return ValueTask.FromResult(Result<int>.Failure(TranslateException(ex, "history-delete-process")));
        }
    }

    public async ValueTask<Result<HistoryExportResult>> ExportWtTraceAsync(HistoryExportRequest request, CancellationToken cancellationToken = default)
    {
        await FlushQueuedBeforeMaintenanceAsync(cancellationToken).ConfigureAwait(false);
        return await DedicatedAsync.RunAsync(
            WorkDomain.HistoryWrite,
            () =>
            {
                lock (_maintenanceGate)
                {
                    return ExportWtTraceCore(request, cancellationToken).GetAwaiter().GetResult();
                }
            },
            cancellationToken).ConfigureAwait(false);
    }

    private ValueTask<Result<HistoryExportResult>> ExportWtTraceCore(HistoryExportRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(request.OutputPath))
        {
            return ValueTask.FromResult(Result<HistoryExportResult>.Failure(WinTaskErrorCodes.InvalidArgument, "导出路径为空", "history-export"));
        }

        if (File.Exists(request.OutputPath) && !request.Overwrite)
        {
            return ValueTask.FromResult(Result<HistoryExportResult>.Failure(WinTaskErrorCodes.FileExists, "目标文件已存在，需要确认覆盖", "history-export"));
        }

        string tempDir = Path.Combine(Path.GetTempPath(), "WinTask-wtrace-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            string tempDb = Path.Combine(tempDir, "history.db");
            using (ReadConnectionLease lease = RentReadConnection())
            {
                SqliteConnection source = lease.Connection;
                var builder = new SqliteConnectionStringBuilder
                {
                    DataSource = tempDb,
                    Mode = SqliteOpenMode.ReadWriteCreate,
                    Pooling = false,
                };
                using var destination = new SqliteConnection(builder.ToString());
                destination.Open();
                ExecuteNonQuery(destination, "PRAGMA journal_mode=DELETE;");
                CreateSchema(destination);
                string sourcePath = _dbPath.Replace("'", "''", StringComparison.Ordinal);
                ExecuteNonQuery(destination, "ATTACH DATABASE '" + sourcePath + "' AS src;");
                try
                {
                    ExecuteNonQuery(destination, "INSERT OR REPLACE INTO meta(key, value) SELECT key, value FROM src.meta;");
                    string tsRange = BuildRangePredicate("ts", request.FromUnixMs, request.ToUnixMs);
                    string frameInterval = ColumnExists(source, "frames", "interval_seconds") ? "interval_seconds" : "NULL";
                    string sampleInterval = ColumnExists(source, "process_samples", "interval_seconds") ? "interval_seconds" : "NULL";
                    bool frameHasAggregates = ColumnExists(source, "frames", "sample_count");
                    ExecuteNonQuery(
                        destination,
                        frameHasAggregates
                            ? "INSERT INTO frames(ts, resolution, cpu_avg, cpu_min, cpu_max, mem_used_pct, mem_avail_bytes, mem_total_bytes, "
                                + "disk_activity, disk_latency_ms, disk_queue, net_send_bps, net_recv_bps, gpu_avg, gpu_max, battery_pct, interval_seconds, "
                                + "duration_seconds, sample_count, missing_count, first_ts, last_ts, mem_used_max, net_send_bytes, net_recv_bytes, "
                                + "cpu_weight, cpu_sum, mem_weight, mem_sum, mem_avail_weight, mem_avail_sum, mem_total_weight, mem_total_sum, "
                                + "disk_weight, disk_sum, diskq_weight, diskq_sum, netsend_weight, netsend_sum, netrecv_weight, netrecv_sum, "
                                + "gpu_weight, gpu_sum, battery_weight, battery_sum) "
                                + $"SELECT ts, resolution, cpu_avg, cpu_min, cpu_max, mem_used_pct, mem_avail_bytes, mem_total_bytes, "
                                + $"disk_activity, disk_latency_ms, disk_queue, net_send_bps, net_recv_bps, gpu_avg, gpu_max, battery_pct, {frameInterval}, "
                                + "duration_seconds, sample_count, missing_count, first_ts, last_ts, mem_used_max, net_send_bytes, net_recv_bytes, "
                                + "cpu_weight, cpu_sum, mem_weight, mem_sum, mem_avail_weight, mem_avail_sum, mem_total_weight, mem_total_sum, "
                                + "disk_weight, disk_sum, diskq_weight, diskq_sum, netsend_weight, netsend_sum, netrecv_weight, netrecv_sum, "
                                + "gpu_weight, gpu_sum, battery_weight, battery_sum FROM src.frames WHERE " + tsRange + ";"
                            : "INSERT INTO frames(ts, resolution, cpu_avg, cpu_min, cpu_max, mem_used_pct, mem_avail_bytes, mem_total_bytes, "
                                + "disk_activity, disk_latency_ms, disk_queue, net_send_bps, net_recv_bps, gpu_avg, gpu_max, battery_pct, interval_seconds) "
                                + $"SELECT ts, resolution, cpu_avg, cpu_min, cpu_max, mem_used_pct, mem_avail_bytes, mem_total_bytes, "
                                + $"disk_activity, disk_latency_ms, disk_queue, net_send_bps, net_recv_bps, gpu_avg, gpu_max, battery_pct, {frameInterval} FROM src.frames WHERE " + tsRange + ";");
                    ExecuteNonQuery(
                        destination,
                        "INSERT INTO process_samples(ts, pid, start_utc, name, cpu_pct, mem_bytes, disk_bps, net_mbps, gpu_pct, power, interval_seconds) "
                        + $"SELECT ts, pid, start_utc, name, cpu_pct, mem_bytes, disk_bps, net_mbps, gpu_pct, power, {sampleInterval} FROM src.process_samples WHERE " + tsRange + ";");
                    ExecuteNonQuery(
                        destination,
                        "INSERT INTO process_samples_minute(ts, pid, start_utc, name, cpu_pct, mem_bytes, disk_bps, net_mbps, gpu_pct, power, interval_seconds, "
                        + "duration_seconds, sample_count, missing_count, first_ts, last_ts, cpu_weight, cpu_sum, cpu_peak, mem_weight, mem_sum, mem_peak, "
                        + "disk_weight, disk_sum, disk_peak, net_weight, net_sum, net_peak, net_bytes_sum, gpu_weight, gpu_sum, gpu_peak) "
                        + "SELECT ts, pid, start_utc, name, cpu_pct, mem_bytes, disk_bps, net_mbps, gpu_pct, power, "
                        + $"{sampleInterval}, "
                        + (ColumnExists(source, "process_samples_minute", "duration_seconds")
                            ? "duration_seconds, sample_count, missing_count, first_ts, last_ts, cpu_weight, cpu_sum, cpu_peak, mem_weight, mem_sum, mem_peak, disk_weight, disk_sum, disk_peak, net_weight, net_sum, net_peak, net_bytes_sum, gpu_weight, gpu_sum, gpu_peak "
                            : "NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL ")
                        + "FROM src.process_samples_minute WHERE " + tsRange + ";");
                    ExecuteNonQuery(destination, "INSERT INTO events SELECT * FROM src.events WHERE " + tsRange + ";");
                    string lifecycleRange = BuildLifecycleOverlapPredicate(request.FromUnixMs, request.ToUnixMs);
                    string pathExpr = request.RedactSensitive ? "NULL" : "path";
                    string commandExpr = request.RedactSensitive ? "NULL" : "command_line";
                    string userExpr = request.RedactSensitive ? "NULL" : "user_name";
                    string redactedExpr = request.RedactSensitive ? "1" : "redacted";
                    ExecuteNonQuery(
                        destination,
                        $"INSERT INTO process_lifecycle(pid, start_utc, key_creation, end_utc, parent_pid, name, path, command_line, user_name, redacted) "
                        + $"SELECT pid, start_utc, key_creation, end_utc, parent_pid, name, {pathExpr}, {commandExpr}, {userExpr}, {redactedExpr} FROM src.process_lifecycle WHERE {lifecycleRange};");
                    ExecuteNonQuery(destination, $"PRAGMA user_version={SchemaVersion};");
                }
                finally
                {
                    ExecuteNonQuery(destination, "DETACH DATABASE src;");
                }
            }

            string dbHash = ComputeFileSha256(tempDb);
            int frameCount = 0;
            int sampleCount = 0;
            int eventCount = 0;
            int lifecycleCount = 0;
            using (SqliteConnection verify = OpenReadOnly(tempDb))
            {
                frameCount = (int)ScalarLong(verify, "SELECT COUNT(*) FROM frames;");
                sampleCount = (int)(ScalarLong(verify, "SELECT COUNT(*) FROM process_samples;") + ScalarLong(verify, "SELECT COUNT(*) FROM process_samples_minute;"));
                eventCount = (int)ScalarLong(verify, "SELECT COUNT(*) FROM events;");
                lifecycleCount = (int)ScalarLong(verify, "SELECT COUNT(*) FROM process_lifecycle;");
            }

            var manifest = new WtTraceManifest
            {
                FormatVersion = 1,
                SchemaVersion = SchemaVersion,
                ExportedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                AppVersion = "0.3.0",
                Redacted = request.RedactSensitive,
                FromUnixMs = request.FromUnixMs,
                ToUnixMs = request.ToUnixMs,
                DatabaseSha256 = dbHash,
                FrameCount = frameCount,
                ProcessSampleCount = sampleCount,
                EventCount = eventCount,
                LifecycleCount = lifecycleCount,
            };

            string tempZip = Path.Combine(tempDir, "export.wtrace");
            using (FileStream zipStream = File.Create(tempZip))
            using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create))
            {
                ZipArchiveEntry manifestEntry = archive.CreateEntry("manifest.json", CompressionLevel.Optimal);
                using (Stream manifestStream = manifestEntry.Open())
                {
                    JsonSerializer.Serialize(manifestStream, manifest, StorageJsonContext.Default.WtTraceManifest);
                }

                ZipArchiveEntry dbEntry = archive.CreateEntry("history.db", CompressionLevel.Optimal);
                using (Stream dbEntryStream = dbEntry.Open())
                using (FileStream dbStream = File.OpenRead(tempDb))
                {
                    dbStream.CopyTo(dbEntryStream);
                }
            }

            string? outputDirectory = Path.GetDirectoryName(Path.GetFullPath(request.OutputPath));
            if (!string.IsNullOrEmpty(outputDirectory))
            {
                Directory.CreateDirectory(outputDirectory);
            }

            File.Move(tempZip, request.OutputPath, overwrite: request.Overwrite);
            long size = new FileInfo(request.OutputPath).Length;
            return ValueTask.FromResult(Result<HistoryExportResult>.Success(new HistoryExportResult(true, request.OutputPath, size, dbHash, null)));
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            WinTaskError error = TranslateException(ex, "history-export");
            return ValueTask.FromResult(Result<HistoryExportResult>.Failure(error));
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best-effort temp cleanup.
            }
        }
    }

    public ValueTask<Result<HistoryImportResult>> ImportWtTraceAsync(HistoryImportRequest request, CancellationToken cancellationToken = default) =>
        new(DedicatedAsync.RunAsync(WorkDomain.HistoryWrite, () => ImportWtTraceCore(request, cancellationToken).GetAwaiter().GetResult(), cancellationToken));

    private ValueTask<Result<HistoryImportResult>> ImportWtTraceCore(HistoryImportRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string tempDir = Path.Combine(Path.GetTempPath(), "WinTask-import-" + Guid.NewGuid().ToString("N"));
        try
        {
            if (!File.Exists(request.PackagePath))
            {
                return ValueTask.FromResult(Result<HistoryImportResult>.Failure(WinTaskErrorCodes.InvalidArgument, "找不到 .wtrace 文件", "history-import"));
            }

            Directory.CreateDirectory(tempDir);
            string tempDb = Path.Combine(tempDir, "history.db");
            WtTraceManifest? manifest;
            using (ZipArchive archive = ZipFile.OpenRead(request.PackagePath))
            {
                ZipArchiveEntry? manifestEntry = null;
                ZipArchiveEntry? dbEntry = null;
                if (archive.Entries.Count != MaxImportArchiveEntries)
                {
                    return ValueTask.FromResult(Result<HistoryImportResult>.Failure(WinTaskErrorCodes.HistoryCorrupt, ".wtrace 包含未预期或重复的条目", "history-import"));
                }

                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    if (string.Equals(entry.FullName, "manifest.json", StringComparison.Ordinal) && manifestEntry is null)
                    {
                        manifestEntry = entry;
                    }
                    else if (string.Equals(entry.FullName, "history.db", StringComparison.Ordinal) && dbEntry is null)
                    {
                        dbEntry = entry;
                    }
                    else
                    {
                        return ValueTask.FromResult(Result<HistoryImportResult>.Failure(WinTaskErrorCodes.HistoryCorrupt, ".wtrace 包含未预期或重复的条目", "history-import"));
                    }
                }

                if (manifestEntry is null || dbEntry is null)
                {
                    return ValueTask.FromResult(Result<HistoryImportResult>.Failure(WinTaskErrorCodes.HistoryCorrupt, ".wtrace 缺少 manifest.json 或 history.db", "history-import"));
                }

                if (manifestEntry.Length < 0 || manifestEntry.Length > MaxImportManifestBytes)
                {
                    return ValueTask.FromResult(Result<HistoryImportResult>.Failure(WinTaskErrorCodes.HistoryCorrupt, "manifest.json 过大", "history-import"));
                }

                byte[]? manifestBytes = ReadBoundedEntry(manifestEntry, MaxImportManifestBytes, out bool manifestExceeded);
                if (manifestExceeded)
                {
                    return ValueTask.FromResult(Result<HistoryImportResult>.Failure(WinTaskErrorCodes.HistoryCorrupt, "manifest.json 过大", "history-import"));
                }

                if (manifestBytes is null)
                {
                    return ValueTask.FromResult(Result<HistoryImportResult>.Failure(WinTaskErrorCodes.HistoryCorrupt, "manifest.json 无法解析", "history-import"));
                }

                manifest = JsonSerializer.Deserialize(manifestBytes.AsSpan(), StorageJsonContext.Default.WtTraceManifest);
                if (manifest is null)
                {
                    return ValueTask.FromResult(Result<HistoryImportResult>.Failure(WinTaskErrorCodes.HistoryCorrupt, "manifest.json 无法解析", "history-import"));
                }

                if (manifest.FormatVersion != 1 || manifest.SchemaVersion < 1 || manifest.SchemaVersion > SchemaVersion)
                {
                    return ValueTask.FromResult(Result<HistoryImportResult>.Failure(
                        WinTaskErrorCodes.HistoryIncompatible,
                        $"不支持的 .wtrace 版本（格式 {manifest.FormatVersion}，Schema {manifest.SchemaVersion}）",
                        "history-import"));
                }

                if (dbEntry.Length < 0 || dbEntry.Length > MaxImportDatabaseBytes)
                {
                    return ValueTask.FromResult(Result<HistoryImportResult>.Failure(WinTaskErrorCodes.HistoryCorrupt, "history.db 超出导入大小上限", "history-import"));
                }

                long availableBytes = -1;
                try
                {
                    string root = Path.GetPathRoot(Path.GetFullPath(tempDb)) ?? string.Empty;
                    if (!string.IsNullOrEmpty(root))
                    {
                        long available = new DriveInfo(root).AvailableFreeSpace;
                        if (available < dbEntry.Length + ImportFreeSpaceHeadroomBytes)
                        {
                            return ValueTask.FromResult(Result<HistoryImportResult>.Failure(WinTaskErrorCodes.SourceFailed, "磁盘剩余空间不足以导入 .wtrace", "history-import"));
                        }

                        availableBytes = available;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    // Free-space probing is best-effort; bounded extraction still limits output bytes.
                }

                using (Stream dbStream = dbEntry.Open())
                using (FileStream output = File.Create(tempDb))
                {
                    byte[] buffer = new byte[128 * 1024];
                    long total = 0;
                    while (true)
                    {
                        int read = dbStream.Read(buffer, 0, buffer.Length);
                        if (read <= 0)
                        {
                            break;
                        }

                        total += read;
                        if (total > MaxImportDatabaseBytes)
                        {
                            return ValueTask.FromResult(Result<HistoryImportResult>.Failure(WinTaskErrorCodes.HistoryCorrupt, "history.db 解压后超出限制", "history-import"));
                        }

                        if (availableBytes >= 0 && total + ImportFreeSpaceHeadroomBytes > availableBytes)
                        {
                            return ValueTask.FromResult(Result<HistoryImportResult>.Failure(WinTaskErrorCodes.SourceFailed, "磁盘剩余空间不足以导入 .wtrace", "history-import"));
                        }

                        output.Write(buffer, 0, read);
                    }
                }
            }

            string actualHash = ComputeFileSha256(tempDb);
            if (!string.Equals(actualHash, manifest.DatabaseSha256, StringComparison.OrdinalIgnoreCase))
            {
                return ValueTask.FromResult(Result<HistoryImportResult>.Failure(WinTaskErrorCodes.HistoryCorrupt, ".wtrace SHA-256 校验失败", "history-import"));
            }

            // .wtrace packages may carry a WAL-mode header; normalize the extracted copy to
            // rollback-journal mode so opening it read-only never needs -wal/-shm side files.
            using (var normalize = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = tempDb,
                Mode = SqliteOpenMode.ReadWrite,
                Pooling = false,
            }.ToString()))
            {
                normalize.Open();
                ExecuteNonQuery(normalize, "PRAGMA journal_mode=DELETE;");
                string? integrity = ScalarString(normalize, "PRAGMA integrity_check;");
                if (!string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase))
                {
                    return ValueTask.FromResult(Result<HistoryImportResult>.Failure(WinTaskErrorCodes.HistoryCorrupt, ".wtrace 数据库完整性校验失败", "history-import"));
                }

                long version = ScalarLong(normalize, "PRAGMA user_version;");
                if (version < 1 || version > SchemaVersion)
                {
                    return ValueTask.FromResult(Result<HistoryImportResult>.Failure(WinTaskErrorCodes.HistoryIncompatible, "不支持的 .wtrace 数据库 schema 版本", "history-import"));
                }

                if (!ValidateImportSchema(normalize))
                {
                    return ValueTask.FromResult(Result<HistoryImportResult>.Failure(WinTaskErrorCodes.HistoryCorrupt, ".wtrace 内的数据库结构无效", "history-import"));
                }
            }

            int frames;
            int samples;
            int events;
            using (SqliteConnection check = OpenReadOnly(tempDb))
            {
                frames = (int)ScalarLong(check, "SELECT COUNT(*) FROM frames;");
                samples = (int)(ScalarLong(check, "SELECT COUNT(*) FROM process_samples;") + ScalarLong(check, "SELECT COUNT(*) FROM process_samples_minute;"));
                events = (int)ScalarLong(check, "SELECT COUNT(*) FROM events;");
            }

            string importDirectory = Path.Combine(Path.GetDirectoryName(_dbPath) ?? Path.GetTempPath(), "imports");
            Directory.CreateDirectory(importDirectory);
            string fileName = string.Create(CultureInfo.InvariantCulture, $"imported-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{actualHash[..8]}.db");
            string destinationPath = Path.Combine(importDirectory, fileName);
            if (File.Exists(destinationPath))
            {
                destinationPath = Path.Combine(importDirectory, $"imported-{Guid.NewGuid():N}.db");
            }

            File.Copy(tempDb, destinationPath, overwrite: false);
            try
            {
                File.SetAttributes(destinationPath, File.GetAttributes(destinationPath) | FileAttributes.ReadOnly);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Read-only attribute is advisory; queries still open the file with Mode=ReadOnly.
            }

            return ValueTask.FromResult(Result<HistoryImportResult>.Success(new HistoryImportResult(
                true,
                destinationPath,
                frames,
                samples,
                events,
                manifest.SchemaVersion.ToString(CultureInfo.InvariantCulture),
                null)));
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            WinTaskError error = TranslateException(ex, "history-import");
            return ValueTask.FromResult(Result<HistoryImportResult>.Failure(error));
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best-effort temp cleanup.
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        lock (_gate)
        {
            _stop = true;
            _signal.Set();
        }

        if (_writerThread is not null && Thread.CurrentThread != _writerThread)
        {
            try
            {
                await _writerStopped.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Best-effort shutdown; the writer thread is a background thread.
            }
        }

        lock (_gate)
        {
            CompleteFlushWaitersLocked();
        }

        try
        {
            _writer?.Close();
        }
        catch (Exception ex) when (ex is SqliteException or InvalidOperationException)
        {
            // Closing the writer connection is best-effort during shutdown.
        }

        _writer = null;
        _cmdFrame = null;
        _cmdSample = null;
        _cmdLifecycle = null;
        _cmdEvent = null;
        CloseReadPool();
        _signal.Dispose();
    }

    private void WriterLoop()
    {
        try
        {
            WriterLoopCore();
        }
        finally
        {
            _writerStopped.TrySetResult(true);
        }
    }

    private void WriterLoopCore()
    {
        while (true)
        {
            List<HistoryWriteBatch>? batches = null;
            lock (_gate)
            {
                if (_queue.Count == 0)
                {
                    CompleteFlushWaitersLocked();
                    if (_stop)
                    {
                        break;
                    }
                }
                else
                {
                    batches = new List<HistoryWriteBatch>(Math.Min(_queue.Count, 32));
                    while (_queue.Count > 0 && batches.Count < 32)
                    {
                        batches.Add(_queue.Dequeue());
                    }
                }
            }

            if (batches is null)
            {
                // Blocking wait woken by enqueue, flush registration or shutdown (no idle polling).
                _signal.WaitOne();
                continue;
            }

            lock (_maintenanceGate)
            {
                WriteBatchesWithRetry(batches);
            }
        }
    }

    private void WriteBatchesWithRetry(List<HistoryWriteBatch> batches)
    {
        string? lastError = null;
        for (int attempt = 0; attempt < MaxWriteAttempts; attempt++)
        {
            if (attempt > 0)
            {
                Interlocked.Add(ref _retriedWrites, batches.Count);
                Thread.Sleep(25 * attempt);
            }

            try
            {
                long started = Stopwatch.GetTimestamp();
                WriteBatches(batches);
                if (WriteTimingObserver is { } observer)
                {
                    observer(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                }

                Interlocked.Add(ref _writtenBatches, batches.Count);
                return;
            }
            catch (Exception ex) when (ex is SqliteException or IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                lastError = TranslateException(ex, "history-write").Message;
                try
                {
                    if (_writer is not null)
                    {
                        TryRollback(_writer);
                    }
                }
                catch (Exception rollbackEx) when (rollbackEx is SqliteException or InvalidOperationException)
                {
                    // Writer connection may already be unusable; the next attempt surfaces the error again.
                }
            }
        }

        // Grouped retries failed: isolate each batch so one poison batch cannot discard the rest.
        int failedBatches = 0;
        for (int b = 0; b < batches.Count; b++)
        {
            HistoryWriteBatch batch = batches[b];
            bool written = false;
            for (int attempt = 0; attempt < MaxWriteAttempts; attempt++)
            {
                if (attempt > 0)
                {
                    Interlocked.Increment(ref _retriedWrites);
                    Thread.Sleep(10 * attempt);
                }

                try
                {
                    long started = Stopwatch.GetTimestamp();
                    WriteBatches([batch]);
                    if (WriteTimingObserver is { } observer)
                    {
                        observer(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                    }

                    Interlocked.Increment(ref _writtenBatches);
                    written = true;
                    break;
                }
                catch (Exception ex) when (ex is SqliteException or IOException or InvalidOperationException or UnauthorizedAccessException)
                {
                    lastError = TranslateException(ex, "history-write").Message;
                    try
                    {
                        if (_writer is not null)
                        {
                            TryRollback(_writer);
                        }
                    }
                    catch (Exception rollbackEx) when (rollbackEx is SqliteException or InvalidOperationException)
                    {
                        // Isolated batch failure remains observable; the writer connection may need a fresh attempt.
                    }
                }
            }

            if (!written)
            {
                failedBatches++;
            }
        }

        if (failedBatches == 0)
        {
            _writeFaultActive = false;
            return;
        }

        // Bounded retries exhausted even for isolated batches: count only the discarded batches.
        _writeFaultActive = true;
        Volatile.Write(ref _lastWriteError, lastError ?? "历史写入失败");
        Interlocked.Add(ref _failedWrites, failedBatches);
        lock (_gate)
        {
            _failuresSinceFlush += failedBatches;
        }
    }

    private void CompleteFlushWaitersLocked()
    {
        if (_flushWaiters.Count == 0)
        {
            return;
        }

        bool failed = _failuresSinceFlush > 0 || _dropsSinceFlush > 0;
        Result<bool> result = failed
            ? Result<bool>.Failure(
                WinTaskErrorCodes.HistoryUnavailable,
                Volatile.Read(ref _lastWriteError) ?? "历史写入队列已满，部分批次被丢弃",
                "history-flush")
            : Result<bool>.Success(true);
        for (int i = 0; i < _flushWaiters.Count; i++)
        {
            _flushWaiters[i].Completion.TrySetResult(result);
        }

        _flushWaiters.Clear();
        if (failed)
        {
            _failuresSinceFlush = 0;
            _dropsSinceFlush = 0;
        }
        else
        {
            _writeFaultActive = false;
        }
    }

    private void WriteBatches(List<HistoryWriteBatch> batches)
    {
        if (_writer is null || _cmdFrame is null || _cmdSample is null || _cmdLifecycle is null || _cmdEvent is null)
        {
            throw new InvalidOperationException("History writer is not initialized");
        }

        ExecuteNonQuery(_writer, "BEGIN IMMEDIATE;");
        bool committed = false;
        try
        {
            for (int b = 0; b < batches.Count; b++)
            {
                HistoryWriteBatch batch = batches[b];
                if (batch.Frame is { } frame)
                {
                    BindFrame(_cmdFrame, frame);
                    _cmdFrame.ExecuteNonQuery();
                }

                if (batch.ProcessSamples is { Count: > 0 } samples)
                {
                    for (int i = 0; i < samples.Count; i++)
                    {
                        BindSample(_cmdSample, samples[i]);
                        _cmdSample.ExecuteNonQuery();
                    }
                }

                if (batch.Lifecycle is { Count: > 0 } lifecycle)
                {
                    for (int i = 0; i < lifecycle.Count; i++)
                    {
                        BindLifecycle(_cmdLifecycle, lifecycle[i]);
                        _cmdLifecycle.ExecuteNonQuery();
                    }
                }

                if (batch.Events is { Count: > 0 } events)
                {
                    for (int i = 0; i < events.Count; i++)
                    {
                        BindEvent(_cmdEvent, events[i]);
                        _cmdEvent.ExecuteNonQuery();
                    }
                }
            }

            ExecuteNonQuery(_writer, "COMMIT;");
            committed = true;
            InvalidateStatus();
        }
        finally
        {
            if (!committed)
            {
                TryRollback(_writer);
            }
        }
    }

    private void PrepareWriterCommands(SqliteConnection connection)
    {
        _cmdFrame = connection.CreateCommand();
        _cmdFrame.CommandText = """
            INSERT OR REPLACE INTO frames(
                ts, resolution, cpu_avg, cpu_min, cpu_max, mem_used_pct, mem_avail_bytes, mem_total_bytes,
                disk_activity, disk_latency_ms, disk_queue, net_send_bps, net_recv_bps, gpu_avg, gpu_max, battery_pct,
                interval_seconds)
            VALUES (@ts, @res, @cpu_avg, @cpu_min, @cpu_max, @mem_used, @mem_avail, @mem_total,
                    @disk_act, @disk_lat, @disk_q, @net_send, @net_recv, @gpu_avg, @gpu_max, @battery, @interval);
            """;
        AddParameter(_cmdFrame, "@ts", SqliteType.Integer, 0);
        AddParameter(_cmdFrame, "@res", SqliteType.Integer, 0);
        AddParameter(_cmdFrame, "@cpu_avg", SqliteType.Real, DBNull.Value);
        AddParameter(_cmdFrame, "@cpu_min", SqliteType.Real, DBNull.Value);
        AddParameter(_cmdFrame, "@cpu_max", SqliteType.Real, DBNull.Value);
        AddParameter(_cmdFrame, "@mem_used", SqliteType.Real, DBNull.Value);
        AddParameter(_cmdFrame, "@mem_avail", SqliteType.Integer, DBNull.Value);
        AddParameter(_cmdFrame, "@mem_total", SqliteType.Integer, DBNull.Value);
        AddParameter(_cmdFrame, "@disk_act", SqliteType.Real, DBNull.Value);
        AddParameter(_cmdFrame, "@disk_lat", SqliteType.Real, DBNull.Value);
        AddParameter(_cmdFrame, "@disk_q", SqliteType.Real, DBNull.Value);
        AddParameter(_cmdFrame, "@net_send", SqliteType.Real, DBNull.Value);
        AddParameter(_cmdFrame, "@net_recv", SqliteType.Real, DBNull.Value);
        AddParameter(_cmdFrame, "@gpu_avg", SqliteType.Real, DBNull.Value);
        AddParameter(_cmdFrame, "@gpu_max", SqliteType.Real, DBNull.Value);
        AddParameter(_cmdFrame, "@battery", SqliteType.Real, DBNull.Value);
        AddParameter(_cmdFrame, "@interval", SqliteType.Real, DBNull.Value);
        _cmdFrame.Prepare();

        _cmdSample = connection.CreateCommand();
        _cmdSample.CommandText = """
            INSERT OR REPLACE INTO process_samples(ts, pid, start_utc, name, cpu_pct, mem_bytes, disk_bps, net_mbps, gpu_pct, power, interval_seconds)
            VALUES (@ts, @pid, @start, @name, @cpu, @mem, @disk, @net, @gpu, @power, @interval);
            """;
        AddParameter(_cmdSample, "@ts", SqliteType.Integer, 0);
        AddParameter(_cmdSample, "@pid", SqliteType.Integer, 0);
        AddParameter(_cmdSample, "@start", SqliteType.Integer, 0);
        AddParameter(_cmdSample, "@name", SqliteType.Text, string.Empty);
        AddParameter(_cmdSample, "@cpu", SqliteType.Real, DBNull.Value);
        AddParameter(_cmdSample, "@mem", SqliteType.Integer, DBNull.Value);
        AddParameter(_cmdSample, "@disk", SqliteType.Real, DBNull.Value);
        AddParameter(_cmdSample, "@net", SqliteType.Real, DBNull.Value);
        AddParameter(_cmdSample, "@gpu", SqliteType.Real, DBNull.Value);
        AddParameter(_cmdSample, "@power", SqliteType.Integer, DBNull.Value);
        AddParameter(_cmdSample, "@interval", SqliteType.Real, DBNull.Value);
        _cmdSample.Prepare();

        _cmdLifecycle = connection.CreateCommand();
        _cmdLifecycle.CommandText = """
            INSERT INTO process_lifecycle(pid, start_utc, key_creation, end_utc, parent_pid, name, path, command_line, user_name, redacted)
            VALUES (@pid, @start, @key_creation, @end, @parent, @name, @path, @cmd, @user, @redacted)
            ON CONFLICT(pid, start_utc) DO UPDATE SET
                key_creation = CASE WHEN excluded.key_creation <> 0 THEN excluded.key_creation ELSE process_lifecycle.key_creation END,
                end_utc = excluded.end_utc,
                parent_pid = CASE WHEN excluded.parent_pid <> 0 THEN excluded.parent_pid ELSE process_lifecycle.parent_pid END,
                name = CASE WHEN excluded.name <> '' THEN excluded.name ELSE process_lifecycle.name END,
                path = COALESCE(excluded.path, process_lifecycle.path),
                command_line = COALESCE(excluded.command_line, process_lifecycle.command_line),
                user_name = COALESCE(excluded.user_name, process_lifecycle.user_name),
                redacted = MIN(process_lifecycle.redacted, excluded.redacted);
            """;
        AddParameter(_cmdLifecycle, "@pid", SqliteType.Integer, 0);
        AddParameter(_cmdLifecycle, "@start", SqliteType.Integer, 0);
        AddParameter(_cmdLifecycle, "@key_creation", SqliteType.Integer, 0);
        AddParameter(_cmdLifecycle, "@end", SqliteType.Integer, DBNull.Value);
        AddParameter(_cmdLifecycle, "@parent", SqliteType.Integer, 0);
        AddParameter(_cmdLifecycle, "@name", SqliteType.Text, string.Empty);
        AddParameter(_cmdLifecycle, "@path", SqliteType.Text, DBNull.Value);
        AddParameter(_cmdLifecycle, "@cmd", SqliteType.Text, DBNull.Value);
        AddParameter(_cmdLifecycle, "@user", SqliteType.Text, DBNull.Value);
        AddParameter(_cmdLifecycle, "@redacted", SqliteType.Integer, 0);
        _cmdLifecycle.Prepare();

        _cmdEvent = connection.CreateCommand();
        _cmdEvent.CommandText = """
            INSERT INTO events(ts, kind, severity, title, detail, peak_value, top_pid, top_start_utc, top_name)
            VALUES (@ts, @kind, @severity, @title, @detail, @peak, @pid, @start, @name);
            """;
        AddParameter(_cmdEvent, "@ts", SqliteType.Integer, 0);
        AddParameter(_cmdEvent, "@kind", SqliteType.Text, string.Empty);
        AddParameter(_cmdEvent, "@severity", SqliteType.Integer, 0);
        AddParameter(_cmdEvent, "@title", SqliteType.Text, string.Empty);
        AddParameter(_cmdEvent, "@detail", SqliteType.Text, string.Empty);
        AddParameter(_cmdEvent, "@peak", SqliteType.Real, DBNull.Value);
        AddParameter(_cmdEvent, "@pid", SqliteType.Integer, DBNull.Value);
        AddParameter(_cmdEvent, "@start", SqliteType.Integer, DBNull.Value);
        AddParameter(_cmdEvent, "@name", SqliteType.Text, DBNull.Value);
        _cmdEvent.Prepare();
    }

    private static void BindFrame(SqliteCommand command, HistoryFramePoint frame)
    {
        command.Parameters["@ts"].Value = frame.TimestampUnixMs;
        command.Parameters["@res"].Value = frame.ResolutionMinutes > 0 ? 1 : 0;
        command.Parameters["@cpu_avg"].Value = DbValue(frame.CpuPercent);
        command.Parameters["@cpu_min"].Value = DbValue(frame.CpuMin);
        command.Parameters["@cpu_max"].Value = DbValue(frame.CpuMax);
        command.Parameters["@mem_used"].Value = DbValue(frame.MemoryUsedPercent);
        command.Parameters["@mem_avail"].Value = DbValue(frame.MemoryAvailableBytes);
        command.Parameters["@mem_total"].Value = DbValue(frame.MemoryTotalBytes);
        command.Parameters["@disk_act"].Value = DbValue(frame.DiskActivityPercent);
        command.Parameters["@disk_lat"].Value = DbValue(frame.DiskLatencyMs);
        command.Parameters["@disk_q"].Value = DbValue(frame.DiskQueue);
        command.Parameters["@net_send"].Value = DbValue(frame.NetworkSendBytesPerSecond);
        command.Parameters["@net_recv"].Value = DbValue(frame.NetworkReceiveBytesPerSecond);
        command.Parameters["@gpu_avg"].Value = DbValue(frame.GpuPercent);
        command.Parameters["@gpu_max"].Value = DbValue(frame.GpuMax);
        command.Parameters["@battery"].Value = DbValue(frame.BatteryPercent);
        command.Parameters["@interval"].Value = DbValue(frame.IntervalSeconds);
    }

    private static void BindSample(SqliteCommand command, HistoryProcessSample sample)
    {
        command.Parameters["@ts"].Value = sample.TimestampUnixMs;
        command.Parameters["@pid"].Value = sample.Key.Pid;
        command.Parameters["@start"].Value = sample.Key.CreationTime100ns;
        command.Parameters["@name"].Value = sample.Name ?? string.Empty;
        command.Parameters["@cpu"].Value = DbValue(sample.CpuPercent);
        command.Parameters["@mem"].Value = DbValue(sample.MemoryBytes);
        command.Parameters["@disk"].Value = DbValue(sample.DiskBytesPerSecond);
        command.Parameters["@net"].Value = DbValue(sample.NetworkMbps);
        command.Parameters["@gpu"].Value = DbValue(sample.GpuPercent);
        command.Parameters["@power"].Value = sample.Power.HasValue ? (int)sample.Power.Value : DBNull.Value;
        command.Parameters["@interval"].Value = DbValue(sample.IntervalSeconds);
    }

    private static void BindLifecycle(SqliteCommand command, HistoryProcessLifecycle lifecycle)
    {
        command.Parameters["@pid"].Value = lifecycle.Key.Pid;
        command.Parameters["@start"].Value = lifecycle.StartUnixMs;
        command.Parameters["@key_creation"].Value = lifecycle.Key.CreationTime100ns;
        command.Parameters["@end"].Value = DbValue(lifecycle.EndUnixMs);
        command.Parameters["@parent"].Value = lifecycle.ParentPid;
        command.Parameters["@name"].Value = lifecycle.Name ?? string.Empty;
        command.Parameters["@path"].Value = DbValue(lifecycle.Path);
        command.Parameters["@cmd"].Value = DbValue(lifecycle.CommandLine);
        command.Parameters["@user"].Value = DbValue(lifecycle.UserName);
        command.Parameters["@redacted"].Value = lifecycle.IsRedacted ? 1 : 0;
    }

    private static void BindEvent(SqliteCommand command, HistoryEvent historyEvent)
    {
        command.Parameters["@ts"].Value = historyEvent.TimestampUnixMs;
        command.Parameters["@kind"].Value = historyEvent.Kind.ToString();
        command.Parameters["@severity"].Value = (int)historyEvent.Severity;
        command.Parameters["@title"].Value = historyEvent.Title ?? string.Empty;
        command.Parameters["@detail"].Value = historyEvent.Detail ?? string.Empty;
        command.Parameters["@peak"].Value = DbValue(historyEvent.PeakValue);
        if (historyEvent.TopProcess is { } top)
        {
            command.Parameters["@pid"].Value = top.Pid;
            command.Parameters["@start"].Value = top.CreationTime100ns;
        }
        else
        {
            command.Parameters["@pid"].Value = DBNull.Value;
            command.Parameters["@start"].Value = DBNull.Value;
        }

        command.Parameters["@name"].Value = DbValue(historyEvent.TopProcessName);
    }

    private const int MaxCapacityCleanupIterations = 64;
    private const long CapacityChunkOneHourMs = 3_600_000L;
    private const long MsPerDay = 86_400_000L;

    private (int Frames, int Samples, int Lifecycle, int Events, bool SizeTargetMet, string? StopReason) EnforceSizeCap(
        long maxSizeBytes,
        long nowUnixMs,
        bool deleteOldestWholeDays)
    {
        int frames = 0;
        int samples = 0;
        int lifecycle = 0;
        int events = 0;

        long size = ReclaimSpaceIfNeeded();
        if (size <= maxSizeBytes)
        {
            return (frames, samples, lifecycle, events, true, null);
        }

        bool met = false;
        string? stopReason = null;
        int iteration = 0;
        for (; iteration < MaxCapacityCleanupIterations; iteration++)
        {
            long? oldest = null;
            long? newest = null;
            using (ReadConnectionLease readLease = RentReadConnection())
            {
                SqliteConnection read = readLease.Connection;
                foreach (string table in s_timeSeriesTables)
                {
                    long? min = ScalarNullableLong(read, "SELECT MIN(ts) FROM " + table + ";");
                    long? max = ScalarNullableLong(read, "SELECT MAX(ts) FROM " + table + ";");
                    if (min is { } minValue && (oldest is null || minValue < oldest))
                    {
                        oldest = minValue;
                    }

                    if (max is { } maxValue && (newest is null || maxValue > newest))
                    {
                        newest = maxValue;
                    }
                }
            }

            if (oldest is null || newest is null)
            {
                stopReason = "没有可清理的历史数据";
                break;
            }

            long cutoff;
            if (deleteOldestWholeDays)
            {
                // Remove the remainder of the oldest calendar day (UTC-aligned) but never the newest
                // timestamp, so the most recent history row always survives capacity cleanup.
                long dayEnd = ((oldest.Value / MsPerDay) + 1) * MsPerDay;
                cutoff = Math.Min(dayEnd, newest.Value);
            }
            else
            {
                cutoff = Math.Min(oldest.Value + CapacityChunkOneHourMs, newest.Value);
            }

            if (cutoff <= oldest.Value)
            {
                stopReason = "仅剩最新数据，无法继续按时间清理";
                break;
            }

            using (SqliteConnection connection = OpenReadWrite())
            {
                ExecuteNonQuery(connection, "BEGIN IMMEDIATE;");
                try
                {
                    frames += ExecuteNonQuery(connection, "DELETE FROM frames WHERE ts < @v;", ("@v", cutoff));
                    samples += ExecuteNonQuery(connection, "DELETE FROM process_samples WHERE ts < @v;", ("@v", cutoff));
                    samples += ExecuteNonQuery(connection, "DELETE FROM process_samples_minute WHERE ts < @v;", ("@v", cutoff));
                    lifecycle += ExecuteNonQuery(
                        connection,
                        "DELETE FROM process_lifecycle WHERE COALESCE(end_utc, @now) < @v;",
                        ("@v", cutoff),
                        ("@now", nowUnixMs));
                    events += ExecuteNonQuery(connection, "DELETE FROM events WHERE ts < @v;", ("@v", cutoff));
                    ExecuteNonQuery(connection, "COMMIT;");
                    InvalidateStatus();
                }
                catch
                {
                    TryRollback(connection);
                    throw;
                }
            }

            long newSize = ReclaimSpaceIfNeeded();
            if (newSize <= maxSizeBytes)
            {
                size = newSize;
                met = true;
                break;
            }

            if (newSize >= size)
            {
                // The deletion did not return pages to the file (for example a pre-migration database
                // without incremental auto-vacuum, or a busy checkpoint). Stop instead of deleting
                // further days blindly and report the unmet target.
                stopReason = "删除后数据库文件未缩小，已停止继续清理";
                size = newSize;
                break;
            }

            size = newSize;
        }

        if (!met && stopReason is null)
        {
            stopReason = "达到单次容量清理迭代上限";
        }

        return (frames, samples, lifecycle, events, met, met ? null : stopReason);
    }

    private static readonly string[] s_timeSeriesTables = ["frames", "process_samples", "process_samples_minute", "events"];

    /// <summary>
    /// Reclaims free pages (incremental auto-vacuum) and truncates the WAL so capacity checks
    /// compare the actual on-disk footprint instead of logical deletes.
    /// </summary>
    private long ReclaimSpaceIfNeeded()
    {
        try
        {
            using SqliteConnection connection = OpenReadWrite();
            try
            {
                ExecuteNonQuery(connection, "PRAGMA incremental_vacuum;");
            }
            catch (SqliteException)
            {
                // Best-effort; legacy databases without incremental auto-vacuum report a size that
                // triggers the explicit stop-reason path instead of blind deletion.
            }

            try
            {
                ExecuteNonQuery(connection, "PRAGMA wal_checkpoint(TRUNCATE);");
            }
            catch (SqliteException)
            {
                // Checkpoint is best-effort; the measured size may include WAL until next cycle.
            }
        }
        catch (SqliteException)
        {
            // If the maintenance connection cannot be opened, fall back to the current file size.
        }

        return GetDatabaseSize();
    }

    private ReadConnectionLease RentReadConnection()
    {
        lock (_readPoolGate)
        {
            if (_readPool.Count > 0)
            {
                return new ReadConnectionLease(this, _readPool.Pop());
            }
        }

        return new ReadConnectionLease(this, OpenReadOnly());
    }

    private void ReturnReadConnection(SqliteConnection connection)
    {
        bool keep = false;
        lock (_readPoolGate)
        {
            if (!_disposed && connection.State == System.Data.ConnectionState.Open && _readPool.Count < MaxReadConnections)
            {
                _readPool.Push(connection);
                keep = true;
            }
        }

        if (!keep)
        {
            connection.Dispose();
        }
    }

    private void CloseReadPool()
    {
        lock (_readPoolGate)
        {
            while (_readPool.Count > 0)
            {
                _readPool.Pop().Dispose();
            }
        }
    }

    private sealed class ReadConnectionLease : IDisposable
    {
        private SqliteHistoryStore? _owner;

        public ReadConnectionLease(SqliteHistoryStore owner, SqliteConnection connection)
        {
            _owner = owner;
            Connection = connection;
        }

        public SqliteConnection Connection { get; }

        public void Dispose()
        {
            SqliteHistoryStore? owner = Interlocked.Exchange(ref _owner, null);
            owner?.ReturnReadConnection(Connection);
        }
    }

    private SqliteConnection OpenReadOnly() => OpenReadOnly(_dbPath);

    private static SqliteConnection OpenReadOnly(string path)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        };
        var connection = new SqliteConnection(builder.ToString());
        connection.Open();
        ExecuteNonQuery(connection, "PRAGMA busy_timeout=5000;");
        ExecuteNonQuery(connection, $"PRAGMA cache_size=-{ConnectionCacheKb};");
        return connection;
    }

    private SqliteConnection OpenReadWrite()
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = _dbPath,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false,
        };
        var connection = new SqliteConnection(builder.ToString());
        connection.Open();
        ExecuteNonQuery(connection, "PRAGMA busy_timeout=5000;");
        ExecuteNonQuery(connection, $"PRAGMA cache_size=-{ConnectionCacheKb};");
        return connection;
    }

    /// <summary>Builds a half-open [from, to) timestamp predicate for export queries.</summary>
    private static string BuildRangePredicate(string column, long? fromUnixMs, long? toUnixMs)
    {
        var parts = new List<string>(2);
        if (fromUnixMs is { } from)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{column} >= {from}"));
        }

        if (toUnixMs is { } to)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{column} < {to}"));
        }

        return parts.Count == 0 ? "1 = 1" : string.Join(" AND ", parts);
    }

    /// <summary>Lifecycle rows are kept only when their [start, end) interval intersects the export range.</summary>
    private static string BuildLifecycleOverlapPredicate(long? fromUnixMs, long? toUnixMs)
    {
        var parts = new List<string>(2);
        if (fromUnixMs is { } from)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"(end_utc IS NULL OR end_utc > {from})"));
        }

        if (toUnixMs is { } to)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"start_utc < {to}"));
        }

        return parts.Count == 0 ? "1 = 1" : string.Join(" AND ", parts);
    }

    private long GetDatabaseSize()
    {
        long size = 0;
        size += FileLength(_dbPath);
        size += FileLength(_dbPath + "-wal");
        size += FileLength(_dbPath + "-shm");
        return size;
    }

    private static long FileLength(string path)
    {
        try
        {
            return File.Exists(path) ? new FileInfo(path).Length : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static string ComputeFileSha256(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static long ComputeBucketMs(long fromUnixMs, long toUnixMs, int maxPoints)
    {
        long span = Math.Max(1, toUnixMs - fromUnixMs);
        int points = Math.Clamp(maxPoints, 10, 5000);
        for (int i = 0; i < s_bucketStepsMs.Length; i++)
        {
            if (span / (double)s_bucketStepsMs[i] <= points)
            {
                return s_bucketStepsMs[i];
            }
        }

        return s_bucketStepsMs[^1];
    }

    private static void CreateSchema(SqliteConnection connection)
    {
        ExecuteNonQuery(connection, """
            CREATE TABLE IF NOT EXISTS meta(
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS frames(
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
                cpu_weight REAL, cpu_sum REAL,
                mem_weight REAL, mem_sum REAL,
                mem_avail_weight REAL, mem_avail_sum REAL,
                mem_total_weight REAL, mem_total_sum REAL,
                disk_weight REAL, disk_sum REAL,
                diskq_weight REAL, diskq_sum REAL,
                netsend_weight REAL, netsend_sum REAL,
                netrecv_weight REAL, netrecv_sum REAL,
                gpu_weight REAL, gpu_sum REAL,
                battery_weight REAL, battery_sum REAL,
                PRIMARY KEY(ts, resolution)
            ) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS ix_frames_ts ON frames(ts);
            CREATE TABLE IF NOT EXISTS process_samples(
                ts INTEGER NOT NULL,
                pid INTEGER NOT NULL,
                start_utc INTEGER NOT NULL,
                name TEXT NOT NULL,
                cpu_pct REAL, mem_bytes INTEGER, disk_bps REAL, net_mbps REAL, gpu_pct REAL, power INTEGER,
                interval_seconds REAL,
                PRIMARY KEY(ts, pid, start_utc)
            ) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS ix_samples_pid ON process_samples(pid, start_utc, ts);
            CREATE TABLE IF NOT EXISTS process_samples_minute(
                ts INTEGER NOT NULL,
                pid INTEGER NOT NULL,
                start_utc INTEGER NOT NULL,
                name TEXT NOT NULL,
                cpu_pct REAL, mem_bytes INTEGER, disk_bps REAL, net_mbps REAL, gpu_pct REAL, power INTEGER,
                interval_seconds REAL,
                duration_seconds REAL, sample_count INTEGER, missing_count INTEGER,
                first_ts INTEGER, last_ts INTEGER,
                cpu_weight REAL, cpu_sum REAL, cpu_peak REAL,
                mem_weight REAL, mem_sum REAL, mem_peak INTEGER,
                disk_weight REAL, disk_sum REAL, disk_peak REAL,
                net_weight REAL, net_sum REAL, net_peak REAL, net_bytes_sum REAL,
                gpu_weight REAL, gpu_sum REAL, gpu_peak REAL,
                PRIMARY KEY(ts, pid, start_utc)
            ) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS ix_samples_minute_pid ON process_samples_minute(pid, start_utc, ts);
            CREATE TABLE IF NOT EXISTS process_lifecycle(
                pid INTEGER NOT NULL,
                start_utc INTEGER NOT NULL,
                key_creation INTEGER NOT NULL DEFAULT 0,
                end_utc INTEGER,
                parent_pid INTEGER NOT NULL DEFAULT 0,
                name TEXT NOT NULL DEFAULT '',
                path TEXT,
                command_line TEXT,
                user_name TEXT,
                redacted INTEGER NOT NULL DEFAULT 1,
                PRIMARY KEY(pid, start_utc)
            ) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS ix_lifecycle_start ON process_lifecycle(start_utc);
            CREATE TABLE IF NOT EXISTS events(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                ts INTEGER NOT NULL,
                kind TEXT NOT NULL,
                severity INTEGER NOT NULL,
                title TEXT NOT NULL,
                detail TEXT NOT NULL,
                peak_value REAL,
                top_pid INTEGER,
                top_start_utc INTEGER,
                top_name TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_events_ts ON events(ts);
            """);
        ExecuteNonQuery(connection, "INSERT OR IGNORE INTO meta(key, value) VALUES ('retention_days', '7'), ('max_size_bytes', '2147483648'), ('minute_aggregation', '1');");
        ExecuteNonQuery(
            connection,
            "INSERT OR REPLACE INTO meta(key, value) VALUES ('schema_version', @v);",
            ("@v", SchemaVersion.ToString(CultureInfo.InvariantCulture)));
    }

    private static void EnsureIntervalColumns(SqliteConnection connection)
    {
        if (!ColumnExists(connection, "process_samples", "interval_seconds"))
        {
            ExecuteNonQuery(connection, "ALTER TABLE process_samples ADD COLUMN interval_seconds REAL;");
        }

        if (!ColumnExists(connection, "process_samples_minute", "interval_seconds"))
        {
            ExecuteNonQuery(connection, "ALTER TABLE process_samples_minute ADD COLUMN interval_seconds REAL;");
        }

        if (!ColumnExists(connection, "frames", "interval_seconds"))
        {
            ExecuteNonQuery(connection, "ALTER TABLE frames ADD COLUMN interval_seconds REAL;");
        }
    }

    private static void EnsureAggregateColumns(SqliteConnection connection)
    {
        AddColumnIfMissing(connection, "frames", "duration_seconds", "REAL");
        AddColumnIfMissing(connection, "frames", "sample_count", "INTEGER");
        AddColumnIfMissing(connection, "frames", "missing_count", "INTEGER");
        AddColumnIfMissing(connection, "frames", "first_ts", "INTEGER");
        AddColumnIfMissing(connection, "frames", "last_ts", "INTEGER");
        AddColumnIfMissing(connection, "frames", "mem_used_max", "REAL");
        AddColumnIfMissing(connection, "frames", "net_send_bytes", "REAL");
        AddColumnIfMissing(connection, "frames", "net_recv_bytes", "REAL");
        AddColumnIfMissing(connection, "frames", "cpu_weight", "REAL");
        AddColumnIfMissing(connection, "frames", "cpu_sum", "REAL");
        AddColumnIfMissing(connection, "frames", "mem_weight", "REAL");
        AddColumnIfMissing(connection, "frames", "mem_sum", "REAL");
        AddColumnIfMissing(connection, "frames", "mem_avail_weight", "REAL");
        AddColumnIfMissing(connection, "frames", "mem_avail_sum", "REAL");
        AddColumnIfMissing(connection, "frames", "mem_total_weight", "REAL");
        AddColumnIfMissing(connection, "frames", "mem_total_sum", "REAL");
        AddColumnIfMissing(connection, "frames", "disk_weight", "REAL");
        AddColumnIfMissing(connection, "frames", "disk_sum", "REAL");
        AddColumnIfMissing(connection, "frames", "diskq_weight", "REAL");
        AddColumnIfMissing(connection, "frames", "diskq_sum", "REAL");
        AddColumnIfMissing(connection, "frames", "netsend_weight", "REAL");
        AddColumnIfMissing(connection, "frames", "netsend_sum", "REAL");
        AddColumnIfMissing(connection, "frames", "netrecv_weight", "REAL");
        AddColumnIfMissing(connection, "frames", "netrecv_sum", "REAL");
        AddColumnIfMissing(connection, "frames", "gpu_weight", "REAL");
        AddColumnIfMissing(connection, "frames", "gpu_sum", "REAL");
        AddColumnIfMissing(connection, "frames", "battery_weight", "REAL");
        AddColumnIfMissing(connection, "frames", "battery_sum", "REAL");
        AddColumnIfMissing(connection, "process_samples_minute", "duration_seconds", "REAL");
        AddColumnIfMissing(connection, "process_samples_minute", "sample_count", "INTEGER");
        AddColumnIfMissing(connection, "process_samples_minute", "missing_count", "INTEGER");
        AddColumnIfMissing(connection, "process_samples_minute", "first_ts", "INTEGER");
        AddColumnIfMissing(connection, "process_samples_minute", "last_ts", "INTEGER");
        AddColumnIfMissing(connection, "process_samples_minute", "cpu_weight", "REAL");
        AddColumnIfMissing(connection, "process_samples_minute", "cpu_sum", "REAL");
        AddColumnIfMissing(connection, "process_samples_minute", "cpu_peak", "REAL");
        AddColumnIfMissing(connection, "process_samples_minute", "mem_weight", "REAL");
        AddColumnIfMissing(connection, "process_samples_minute", "mem_sum", "REAL");
        AddColumnIfMissing(connection, "process_samples_minute", "mem_peak", "INTEGER");
        AddColumnIfMissing(connection, "process_samples_minute", "disk_weight", "REAL");
        AddColumnIfMissing(connection, "process_samples_minute", "disk_sum", "REAL");
        AddColumnIfMissing(connection, "process_samples_minute", "disk_peak", "REAL");
        AddColumnIfMissing(connection, "process_samples_minute", "net_weight", "REAL");
        AddColumnIfMissing(connection, "process_samples_minute", "net_sum", "REAL");
        AddColumnIfMissing(connection, "process_samples_minute", "net_peak", "REAL");
        AddColumnIfMissing(connection, "process_samples_minute", "net_bytes_sum", "REAL");
        AddColumnIfMissing(connection, "process_samples_minute", "gpu_weight", "REAL");
        AddColumnIfMissing(connection, "process_samples_minute", "gpu_sum", "REAL");
        AddColumnIfMissing(connection, "process_samples_minute", "gpu_peak", "REAL");
    }

    private static void AddColumnIfMissing(SqliteConnection connection, string table, string column, string type)
    {
        if (!ColumnExists(connection, table, column))
        {
            ExecuteNonQuery(connection, $"ALTER TABLE {table} ADD COLUMN {column} {type};");
        }
    }

    private static bool ValidateImportSchema(SqliteConnection connection)
    {
        for (int tableIndex = 0; tableIndex < s_requiredImportSchema.Length; tableIndex++)
        {
            (string table, string[] columns) = s_requiredImportSchema[tableIndex];
            for (int columnIndex = 0; columnIndex < columns.Length; columnIndex++)
            {
                if (!ColumnExists(connection, table, columns[columnIndex]))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static byte[]? ReadBoundedEntry(ZipArchiveEntry entry, long maxBytes, out bool exceeded)
    {
        exceeded = false;
        using Stream input = entry.Open();
        using var output = new MemoryStream();
        byte[] buffer = new byte[16 * 1024];
        long total = 0;
        while (true)
        {
            int read = input.Read(buffer, 0, buffer.Length);
            if (read <= 0)
            {
                break;
            }

            total += read;
            if (total > maxBytes)
            {
                exceeded = true;
                return null;
            }

            output.Write(buffer, 0, read);
        }

        return output.ToArray();
    }

    private static int ReadMetaSchemaVersion(SqliteConnection connection)
    {
        if (ScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='meta';") == 0)
        {
            return 0;
        }

        long value = ScalarLong(connection, "SELECT CAST(value AS INTEGER) FROM meta WHERE key='schema_version';");
        return value is < 0 or > int.MaxValue ? 0 : (int)value;
    }

    private static void BackupDatabase(SqliteConnection source, string backupPath)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = backupPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        };
        using var destination = new SqliteConnection(builder.ToString());
        destination.Open();
        source.BackupDatabase(destination);
    }

    private static bool TryRestoreMigrationBackup(string dbPath, string backupPath)
    {
        try
        {
            if (!File.Exists(backupPath))
            {
                return false;
            }

            TryDeleteFile(dbPath + "-wal");
            TryDeleteFile(dbPath + "-shm");
            File.Copy(backupPath, dbPath, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort temporary cleanup.
        }
    }

    private static bool ColumnExists(SqliteConnection connection, string table, string column)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "PRAGMA table_info(" + table + ");";
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (!reader.IsDBNull(1) && string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static int ReadUserVersion(SqliteConnection connection)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        object? value = command.ExecuteScalar();
        return value is null or DBNull ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }

    private static int ReadMetaInt(SqliteConnection connection, string key, int fallback)
    {
        string? value = ReadMeta(connection, key);
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : fallback;
    }

    private static long ReadMetaLong(SqliteConnection connection, string key, long fallback)
    {
        string? value = ReadMeta(connection, key);
        return long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed) ? parsed : fallback;
    }

    private static string? ReadMeta(SqliteConnection connection, string key)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM meta WHERE key = @key;";
        AddParameter(command, "@key", SqliteType.Text, key);
        object? value = command.ExecuteScalar();
        return value is DBNull or null ? null : Convert.ToString(value, CultureInfo.InvariantCulture);
    }

    private static int ExecuteNonQuery(SqliteConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        for (int i = 0; i < parameters.Length; i++)
        {
            AddParameter(command, parameters[i].Name, InferType(parameters[i].Value), parameters[i].Value);
        }

        return command.ExecuteNonQuery();
    }

    private static SqliteType InferType(object value) => value switch
    {
        long or int or uint or short or byte => SqliteType.Integer,
        double or float or decimal => SqliteType.Real,
        _ => SqliteType.Text,
    };

    private static long ScalarLong(SqliteConnection connection, string sql)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        object? value = command.ExecuteScalar();
        return value is null or DBNull ? 0 : Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }

    private static string? ScalarString(SqliteConnection connection, string sql)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        object? value = command.ExecuteScalar();
        return value is null or DBNull ? null : Convert.ToString(value, CultureInfo.InvariantCulture);
    }

    private static long? ScalarNullableLong(SqliteConnection connection, string sql)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        object? value = command.ExecuteScalar();
        return value is null or DBNull ? null : Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }

    private static SqliteParameter AddParameter(SqliteCommand command, string name, SqliteType type, object value)
    {
        SqliteParameter parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.SqliteType = type;
        parameter.Value = value;
        command.Parameters.Add(parameter);
        return parameter;
    }

    private static object DbValue(object? value) => value ?? DBNull.Value;

    private static double? ReadNullableDouble(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetDouble(ordinal);

    private static long? ReadNullableLong(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetInt64(ordinal);

    private static void TryRollback(SqliteConnection connection)
    {
        try
        {
            ExecuteNonQuery(connection, "ROLLBACK;");
        }
        catch (SqliteException)
        {
            // No transaction active or connection broken.
        }
    }

    private static WinTaskError TranslateException(Exception ex, string stage)
    {
        if (ex is SqliteException sqlite)
        {
            return sqlite.SqliteErrorCode switch
            {
                5 => new WinTaskError(WinTaskErrorCodes.Timeout, "历史数据库忙，请稍后重试", stage),
                8 => new WinTaskError(WinTaskErrorCodes.ReadOnly, "历史数据库为只读，无法写入", stage),
                10 => new WinTaskError(WinTaskErrorCodes.HistoryUnavailable, "历史数据库 I/O 失败", stage),
                11 or 26 => new WinTaskError(WinTaskErrorCodes.HistoryCorrupt, "历史数据库损坏", stage),
                13 => new WinTaskError(WinTaskErrorCodes.HistoryDiskFull, "磁盘空间不足，无法写入历史", stage),
                14 => new WinTaskError(WinTaskErrorCodes.HistoryUnavailable, "无法打开历史数据库", stage),
                _ => new WinTaskError(WinTaskErrorCodes.HistoryUnavailable, "历史数据库错误（SQLite " + sqlite.SqliteErrorCode.ToString(CultureInfo.InvariantCulture) + "）", stage),
            };
        }

        if (ex is UnauthorizedAccessException)
        {
            return new WinTaskError(WinTaskErrorCodes.PermissionDenied, "没有权限访问历史文件", stage);
        }

        if (ex is IOException)
        {
            return new WinTaskError(WinTaskErrorCodes.HistoryUnavailable, "历史文件读写失败", stage);
        }

        if (ex is InvalidDataException or JsonException)
        {
            return new WinTaskError(WinTaskErrorCodes.HistoryCorrupt, ".wtrace 文件损坏或格式无效", stage);
        }

        return new WinTaskError(WinTaskErrorCodes.HistoryUnavailable, "历史操作失败", stage);
    }

    private sealed class FlushWaiter
    {
        public TaskCompletionSource<Result<bool>> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
