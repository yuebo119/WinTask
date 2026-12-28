using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Storage;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext
{
}

/// <summary>
/// Persists <see cref="AppSettings"/> to settings.json with source-generated JSON, atomic write,
/// schema migration, 1 MB size cap and corruption fallback (the corrupt file is quarantined for support).
/// </summary>
public sealed class SettingsStore : ISettingsStore
{
    public const long MaxSettingsBytes = 1024 * 1024;

    private readonly Lock _queueGate = new();
    private SaveRequest? _pendingSave;
    private bool _draining;
    private readonly List<TaskCompletionSource> _flushWaiters = [];
    private long _saveSequence;
    private long _writesCompleted;
    private readonly string _filePath;
    private readonly string _corruptBackupPath;

    private int _writeDelayMs;

    /// <summary>Test-only deterministic slow-disk injection.</summary>
    internal int WriteDelayMs
    {
        get => Volatile.Read(ref _writeDelayMs);
        set => Volatile.Write(ref _writeDelayMs, Math.Max(0, value));
    }

    public SettingsStore(string? filePath = null, string? corruptBackupPath = null)
    {
        _filePath = filePath ?? StoragePaths.SettingsFile;
        _corruptBackupPath = corruptBackupPath ?? _filePath + ".corrupt";
    }

    public string FilePath => _filePath;

    internal long WritesCompleted => Interlocked.Read(ref _writesCompleted);

    public string? LastCorruptionReason { get; private set; }

    public bool LastLoadUsedCorruptFallback { get; private set; }

    /// <summary>Loads settings; never throws for missing/corrupt/newer files (returns defaults and quarantines).</summary>
    public AppSettings Load()
    {
        LastLoadUsedCorruptFallback = false;
        LastCorruptionReason = null;

        if (!File.Exists(_filePath))
        {
            return new AppSettings().Normalize();
        }

        try
        {
            FileInfo info = new(_filePath);
            if (info.Length > MaxSettingsBytes)
            {
                return Fallback(WinTaskErrorCodes.SettingsCorrupt, "settings file exceeds 1 MB");
            }

            string json = File.ReadAllText(_filePath, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json))
            {
                return Fallback(WinTaskErrorCodes.SettingsCorrupt, "settings file is empty");
            }

            JsonNode? root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });
            if (root is not JsonObject obj)
            {
                return Fallback(WinTaskErrorCodes.SettingsCorrupt, "settings root must be an object");
            }

            int version = 1;
            if (obj.TryGetPropertyValue("schemaVersion", out JsonNode? versionNode) && versionNode is not null)
            {
                if (!versionNode.AsValue().TryGetValue(out int parsed) || parsed < 0)
                {
                    return Fallback(WinTaskErrorCodes.SettingsCorrupt, "invalid schema version");
                }

                version = parsed;
            }

            if (version > AppSettings.CurrentSchemaVersion)
            {
                return Fallback(WinTaskErrorCodes.SettingsCorrupt, "settings schema is newer than this build");
            }

            if (version < AppSettings.CurrentSchemaVersion)
            {
                obj = SettingsMigrations.Migrate(obj, version, AppSettings.CurrentSchemaVersion);
                json = obj.ToJsonString(SettingsJsonContext.Default.Options);
            }

            AppSettings? settings = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.AppSettings);
            if (settings is null)
            {
                return Fallback(WinTaskErrorCodes.SettingsCorrupt, "settings deserialized to null");
            }

            return settings.Normalize();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException or FormatException)
        {
            return Fallback(WinTaskErrorCodes.SettingsCorrupt, ex.GetType().Name);
        }
    }

    /// <summary>
    /// Captures a normalized immutable snapshot synchronously, then queues it to a coalescing
    /// single writer. Pending older requests are superseded by the newest snapshot while in-flight
    /// writes finish in order; disk IO never runs on the caller/UI thread.
    /// </summary>
    public ValueTask<Result<AppSettings>> SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<Result<AppSettings>>(cancellationToken);
        }

        AppSettings snapshot;
        byte[] bytes;
        try
        {
            byte[] raw = JsonSerializer.SerializeToUtf8Bytes(settings, SettingsJsonContext.Default.AppSettings);
            AppSettings? cloned = JsonSerializer.Deserialize(raw, SettingsJsonContext.Default.AppSettings);
            if (cloned is null)
            {
                return ValueTask.FromResult(Result<AppSettings>.Failure(WinTaskErrorCodes.InvalidArgument, "settings snapshot is null", "serialize"));
            }

            snapshot = cloned.Normalize();
            bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, SettingsJsonContext.Default.AppSettings);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return ValueTask.FromResult(Result<AppSettings>.Failure(WinTaskErrorCodes.InvalidArgument, ex.GetType().Name, "serialize"));
        }

        if (bytes.Length > MaxSettingsBytes)
        {
            return ValueTask.FromResult(Result<AppSettings>.Failure(WinTaskErrorCodes.InvalidArgument, "settings exceed 1 MB", "serialize"));
        }

        var completion = new TaskCompletionSource<Result<AppSettings>>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_queueGate)
        {
            if (_pendingSave is { } pending)
            {
                // Coalesce older pending snapshots into the newest one; their callers complete
                // with the result of the write that supersedes them.
                pending.Waiters.Add(completion);
                _pendingSave = new SaveRequest(
                    Interlocked.Increment(ref _saveSequence),
                    bytes,
                    snapshot,
                    cancellationToken,
                    pending.Waiters);
            }
            else
            {
                _pendingSave = new SaveRequest(
                    Interlocked.Increment(ref _saveSequence),
                    bytes,
                    snapshot,
                    cancellationToken,
                    [completion]);
            }

            if (!_draining)
            {
                _draining = true;
                _ = DrainSavesAsync();
            }
        }

        return new ValueTask<Result<AppSettings>>(completion.Task);
    }

    private async Task DrainSavesAsync()
    {
        List<TaskCompletionSource>? idleWaiters = null;
        while (true)
        {
            SaveRequest? request;
            lock (_queueGate)
            {
                request = _pendingSave;
                _pendingSave = null;
                if (request is null)
                {
                    _draining = false;
                    if (_flushWaiters.Count > 0)
                    {
                        idleWaiters = [.. _flushWaiters];
                        _flushWaiters.Clear();
                    }

                    break;
                }
            }

            Result<AppSettings> result;
            try
            {
                result = await DedicatedAsync.RunAsync(
                    WorkDomain.General,
                    () => WriteSnapshot(request),
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (request.CancellationToken.IsCancellationRequested)
            {
                foreach (TaskCompletionSource<Result<AppSettings>> waiter in request.Waiters)
                {
                    waiter.TrySetCanceled(request.CancellationToken);
                }

                continue;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                result = Result<AppSettings>.Failure(WinTaskErrorCodes.SourceFailed, ex.GetType().Name, "save");
            }

            foreach (TaskCompletionSource<Result<AppSettings>> waiter in request.Waiters)
            {
                waiter.TrySetResult(result);
            }
        }

        if (idleWaiters is not null)
        {
            foreach (TaskCompletionSource waiter in idleWaiters)
            {
                waiter.TrySetResult();
            }
        }
    }

    /// <summary>Waits until every queued settings snapshot has been written or failed; safe to call concurrently.</summary>
    public async Task FlushAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        TaskCompletionSource? waiter = null;
        lock (_queueGate)
        {
            if (!_draining && _pendingSave is null)
            {
                return;
            }

            waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _flushWaiters.Add(waiter);
        }

        // Cancellation only stops waiting; the in-flight atomic write is never interrupted.
        using CancellationTokenRegistration registration = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(static state => ((TaskCompletionSource)state!).TrySetCanceled(), waiter)
            : default;
        await waiter.Task.ConfigureAwait(false);
    }

    private Result<AppSettings> WriteSnapshot(SaveRequest request)
    {
        request.CancellationToken.ThrowIfCancellationRequested();
        string? directory = Path.GetDirectoryName(Path.GetFullPath(_filePath));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string tempPath = _filePath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            int delayMs = Volatile.Read(ref _writeDelayMs);
            if (delayMs > 0)
            {
                Thread.Sleep(delayMs);
            }

            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                stream.Write(request.Bytes, 0, request.Bytes.Length);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(_filePath))
            {
                File.Replace(tempPath, _filePath, destinationBackupFileName: null, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(tempPath, _filePath);
            }

            Interlocked.Increment(ref _writesCompleted);
            return Result<AppSettings>.Success(request.Snapshot);
        }
        catch (OperationCanceledException)
        {
            TryDelete(tempPath);
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(tempPath);
            return Result<AppSettings>.Failure(WinTaskErrorCodes.SourceFailed, ex.GetType().Name, "save");
        }
    }

    private sealed class SaveRequest
    {
        public SaveRequest(
            long sequence,
            byte[] bytes,
            AppSettings snapshot,
            CancellationToken cancellationToken,
            List<TaskCompletionSource<Result<AppSettings>>> waiters)
        {
            Sequence = sequence;
            Bytes = bytes;
            Snapshot = snapshot;
            CancellationToken = cancellationToken;
            Waiters = waiters;
        }

        public long Sequence { get; }

        public byte[] Bytes { get; }

        public AppSettings Snapshot { get; }

        public CancellationToken CancellationToken { get; }

        public List<TaskCompletionSource<Result<AppSettings>>> Waiters { get; }
    }

    private AppSettings Fallback(string code, string reason)
    {
        LastLoadUsedCorruptFallback = true;
        LastCorruptionReason = $"{code}: {reason}";
        try
        {
            if (File.Exists(_filePath))
            {
                File.Copy(_filePath, _corruptBackupPath, overwrite: true);
                File.Delete(_filePath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Fallback must not throw; the original file stays in place if it cannot be quarantined.
        }

        return new AppSettings().Normalize();
    }

    private static void TryDelete(string path)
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
            // Best-effort temp cleanup.
        }
    }
}

/// <summary>Forward-only schema migrations; each step mutates the JSON object in place.</summary>
internal static class SettingsMigrations
{
    public static JsonObject Migrate(JsonObject root, int fromVersion, int toVersion)
    {
        int version = fromVersion;
        while (version < toVersion)
        {
            switch (version)
            {
                case 0:
                    // v0 (pre-release drafts) had no schemaVersion and no processTable section.
                    root["processTable"] ??= new JsonObject();
                    break;
                default:
                    // Future steps append explicit cases here; unknown versions just bump the marker.
                    break;
            }

            version++;
            root["schemaVersion"] = version;
        }

        return root;
    }
}
