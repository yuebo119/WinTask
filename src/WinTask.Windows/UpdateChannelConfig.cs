using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinTask.Windows;

/// <summary>Optional embedded release-time update channel configuration (no network until the user checks for updates).</summary>
internal sealed class UpdateChannelFile
{
    public string? ManifestUrl { get; set; }

    public string? KeyId { get; set; }

    public string? PublicKeyPem { get; set; }

    public string[]? RevokedKeyIds { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(UpdateChannelFile))]
internal sealed partial class UpdateChannelJsonContext : JsonSerializerContext
{
}

public sealed record UpdateChannelSettings(
    Uri? ManifestUri,
    IReadOnlyDictionary<string, string> PublicKeys,
    IReadOnlySet<string> RevokedKeyIds)
{
    public static UpdateChannelSettings Empty { get; } = new(
        null,
        new Dictionary<string, string>(StringComparer.Ordinal),
        new HashSet<string>(StringComparer.Ordinal));
}

/// <summary>
/// Loads the optional <c>WinTask.Windows.UpdateChannel.json</c> embedded resource. Release builds embed
/// the production manifest URL and ECDSA P-256 public key via <c>-p:WinTaskUpdateChannelConfig=path</c>;
/// development builds without the resource report "not configured" and make no network requests.
/// </summary>
public static class UpdateChannelConfig
{
    private const string ResourceName = "WinTask.Windows.UpdateChannel.json";

    public static UpdateChannelSettings Default { get; } = Load();

    internal static UpdateChannelSettings Parse(byte[] utf8Json)
    {
        try
        {
            UpdateChannelFile? file = JsonSerializer.Deserialize(utf8Json, UpdateChannelJsonContext.Default.UpdateChannelFile);
            if (file is null
                || string.IsNullOrWhiteSpace(file.KeyId)
                || string.IsNullOrWhiteSpace(file.PublicKeyPem)
                || !Uri.TryCreate(file.ManifestUrl, UriKind.Absolute, out Uri? manifestUri)
                || manifestUri.Scheme != Uri.UriSchemeHttps)
            {
                return UpdateChannelSettings.Empty;
            }

            var keys = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [file.KeyId] = file.PublicKeyPem,
            };
            var revoked = new HashSet<string>(StringComparer.Ordinal);
            if (file.RevokedKeyIds is not null)
            {
                foreach (string keyId in file.RevokedKeyIds)
                {
                    if (!string.IsNullOrWhiteSpace(keyId))
                    {
                        revoked.Add(keyId);
                    }
                }
            }

            return new UpdateChannelSettings(manifestUri, keys, revoked);
        }
        catch (JsonException)
        {
            return UpdateChannelSettings.Empty;
        }
    }

    private static UpdateChannelSettings Load()
    {
        using Stream? stream = typeof(UpdateChannelConfig).Assembly.GetManifestResourceStream(ResourceName);
        if (stream is null)
        {
            return UpdateChannelSettings.Empty;
        }

        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return Parse(buffer.ToArray());
    }
}
