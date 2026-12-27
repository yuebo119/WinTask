using System;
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

    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private readonly string _filePath;
    private readonly string _corruptBackupPath;

    public SettingsStore(string? filePath = null, string? corruptBackupPath = null)
    {
        _filePath = filePath ?? StoragePaths.SettingsFile;
        _corruptBackupPath = corruptBackupPath ?? _filePath + ".corrupt";
    }

    public string FilePath => _filePath;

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

    /// <summary>Atomically writes settings (temp file + replace) and returns a structured failure on IO errors.</summary>
    public async ValueTask<Result<AppSettings>> SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        // Serialize inside the single-writer gate so an older concurrent request cannot be captured
        // before a newer one and overwrite it after the newer write completes.
        await _saveGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            AppSettings normalized = settings.Normalize();
            string json;
            try
            {
                json = JsonSerializer.Serialize(normalized, SettingsJsonContext.Default.AppSettings);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return Result<AppSettings>.Failure(WinTaskErrorCodes.InvalidArgument, ex.GetType().Name, "serialize");
            }

            byte[] bytes = Encoding.UTF8.GetBytes(json);
            if (bytes.Length > MaxSettingsBytes)
            {
                return Result<AppSettings>.Failure(WinTaskErrorCodes.InvalidArgument, "settings exceed 1 MB", "serialize");
            }

            string? directory = Path.GetDirectoryName(Path.GetFullPath(_filePath));
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string tempPath = _filePath + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                await using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                {
                    await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                    await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                if (File.Exists(_filePath))
                {
                    File.Replace(tempPath, _filePath, destinationBackupFileName: null, ignoreMetadataErrors: true);
                }
                else
                {
                    File.Move(tempPath, _filePath);
                }

                return Result<AppSettings>.Success(normalized);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                TryDelete(tempPath);
                return Result<AppSettings>.Failure(WinTaskErrorCodes.SourceFailed, ex.GetType().Name, "save");
            }
        }
        finally
        {
            _saveGate.Release();
        }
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
