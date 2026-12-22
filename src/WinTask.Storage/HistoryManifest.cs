using System.Text.Json.Serialization;

namespace WinTask.Storage;

/// <summary>Manifest embedded at the root of a .wtrace archive (ZIP).</summary>
public sealed class WtTraceManifest
{
    public int FormatVersion { get; set; } = 1;

    public int SchemaVersion { get; set; } = 1;

    public long ExportedAtUnixMs { get; set; }

    public string AppVersion { get; set; } = "0.3.0";

    public bool Redacted { get; set; } = true;

    public long? FromUnixMs { get; set; }

    public long? ToUnixMs { get; set; }

    public string DatabaseSha256 { get; set; } = string.Empty;

    public int FrameCount { get; set; }

    public int ProcessSampleCount { get; set; }

    public int EventCount { get; set; }

    public int LifecycleCount { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(WtTraceManifest))]
internal partial class StorageJsonContext : JsonSerializerContext
{
}
