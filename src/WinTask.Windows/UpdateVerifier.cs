using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Windows;

/// <summary>Signed update manifest (docs/wintask-security-ipc-design.md §5).</summary>
public sealed class UpdateManifest
{
    public int SchemaVersion { get; set; }

    public string? Version { get; set; }

    public string? Url { get; set; }

    public string? Sha256 { get; set; }

    public string? MinVersion { get; set; }

    public string? SignedAt { get; set; }

    public string? KeyId { get; set; }

    public string? Signature { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(UpdateManifest))]
internal sealed partial class UpdateJsonContext : JsonSerializerContext
{
}

public sealed record UpdateVerification(bool IsValid, string? ErrorCode = null, string? Reason = null);

public sealed record VerifiedUpdate(UpdateManifest Manifest, string PackagePath);

/// <summary>
/// Offline-verifiable update manifest checks: ECDSA P-256/SHA-256 signature over a canonical payload,
/// HTTPS-only URLs, SHA-256 package hash, Authenticode package signature and downgrade rejection.
/// </summary>
public static class UpdateManifestVerifier
{
    public const int CurrentManifestSchemaVersion = 1;

    /// <summary>Production public keys (keyId → SubjectPublicKeyInfo PEM). Populated at release time.</summary>
    public static IReadOnlyDictionary<string, string> DefaultPublicKeys { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    public static string CanonicalPayload(UpdateManifest manifest) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{manifest.SchemaVersion}\n{manifest.Version}\n{manifest.Url}\n{manifest.Sha256}\n{manifest.MinVersion}\n{manifest.SignedAt}\n{manifest.KeyId}");

    public static UpdateVerification VerifySignature(
        UpdateManifest manifest,
        IReadOnlyDictionary<string, string> publicKeysPem,
        IReadOnlySet<string>? revokedKeyIds = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(publicKeysPem);

        if (manifest.SchemaVersion != CurrentManifestSchemaVersion)
        {
            return new UpdateVerification(false, WinTaskErrorCodes.InvalidArgument, "更新清单 schema 版本不受支持");
        }

        if (string.IsNullOrWhiteSpace(manifest.KeyId) || !publicKeysPem.TryGetValue(manifest.KeyId, out string? pem))
        {
            return new UpdateVerification(false, WinTaskErrorCodes.InvalidState, "更新清单签名密钥未知");
        }

        if (revokedKeyIds is not null && revokedKeyIds.Contains(manifest.KeyId))
        {
            return new UpdateVerification(false, WinTaskErrorCodes.InvalidState, "更新清单签名密钥已吊销");
        }

        if (!Uri.TryCreate(manifest.Url, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return new UpdateVerification(false, WinTaskErrorCodes.InvalidArgument, "更新地址必须使用官方 HTTPS");
        }

        if (!IsHexSha256(manifest.Sha256))
        {
            return new UpdateVerification(false, WinTaskErrorCodes.InvalidArgument, "更新清单 SHA-256 无效");
        }

        if (string.IsNullOrWhiteSpace(manifest.Signature))
        {
            return new UpdateVerification(false, WinTaskErrorCodes.InvalidArgument, "更新清单缺少签名");
        }

        byte[] signature;
        try
        {
            signature = Convert.FromBase64String(manifest.Signature);
        }
        catch (FormatException)
        {
            return new UpdateVerification(false, WinTaskErrorCodes.InvalidArgument, "更新清单签名格式无效");
        }

        try
        {
            using ECDsa ecdsa = ECDsa.Create();
            ecdsa.ImportFromPem(pem);
            if (ecdsa.KeySize != 256)
            {
                return new UpdateVerification(false, WinTaskErrorCodes.InvalidState, "更新签名算法必须为 ECDSA P-256");
            }

            byte[] payload = Encoding.UTF8.GetBytes(CanonicalPayload(manifest));
            bool valid = ecdsa.VerifyData(payload, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
            return valid
                ? new UpdateVerification(true)
                : new UpdateVerification(false, WinTaskErrorCodes.InvalidState, "更新清单签名校验失败");
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException)
        {
            return new UpdateVerification(false, WinTaskErrorCodes.InvalidState, "更新清单签名校验异常");
        }
    }

    /// <summary>Rejects downgrades/same-version updates and requires currentVersion &gt;= minVersion.</summary>
    public static bool IsAllowedUpgrade(string currentVersion, string? candidateVersion, string? minVersion)
    {
        if (!TryParseVersion(currentVersion, out Version? current) || !TryParseVersion(candidateVersion, out Version? candidate))
        {
            return false;
        }

        if (candidate <= current)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(minVersion))
        {
            if (!TryParseVersion(minVersion, out Version? minimum) || current < minimum)
            {
                return false;
            }
        }

        return true;
    }

    public static string ComputeSha256Hex(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    public static string ComputeSha256Hex(string filePath)
    {
        using FileStream stream = File.OpenRead(filePath);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    public static bool VerifyFileHash(string filePath, string? expectedSha256) =>
        IsHexSha256(expectedSha256)
        && string.Equals(ComputeSha256Hex(filePath), expectedSha256, StringComparison.OrdinalIgnoreCase);

    public static bool VerifyAuthenticode(string filePath) =>
        File.Exists(filePath) && WindowsNative.GetSignatureStatus(filePath) == "有效";

    public static UpdateManifest? ParseManifest(byte[] utf8Json)
    {
        if (utf8Json.Length > 1024 * 1024)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(utf8Json, UpdateJsonContext.Default.UpdateManifest);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsHexSha256(string? value)
    {
        if (value is null || value.Length != 64)
        {
            return false;
        }

        foreach (char c in value)
        {
            if (!char.IsAsciiHexDigit(c))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryParseVersion(string? text, out Version? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string trimmed = text.Trim().TrimStart('v', 'V');
        int suffix = trimmed.IndexOfAny(['-', '+']);
        if (suffix >= 0)
        {
            trimmed = trimmed[..suffix];
        }

        return Version.TryParse(trimmed, out version);
    }
}

/// <summary>Manual, HTTPS-only update download with full verification and secure temp handling.</summary>
public sealed class UpdateService
{
    public const long MaxPackageBytes = 256L * 1024 * 1024;
    private readonly HttpClient? _httpClient;

    public UpdateService(HttpClient? httpClient = null)
    {
        _httpClient = httpClient;
    }

    public async Task<Result<VerifiedUpdate>> CheckAsync(
        Uri manifestUri,
        string currentVersion,
        IReadOnlyDictionary<string, string> publicKeysPem,
        IReadOnlySet<string>? revokedKeyIds = null,
        CancellationToken cancellationToken = default)
    {
        if (!manifestUri.IsAbsoluteUri || manifestUri.Scheme != Uri.UriSchemeHttps)
        {
            return Result<VerifiedUpdate>.Failure(WinTaskErrorCodes.InvalidArgument, "更新清单地址必须为 HTTPS", "update");
        }

        HttpClient client = _httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        bool ownsClient = _httpClient is null;
        string? tempDirectory = null;
        try
        {
            byte[] manifestBytes = await client.GetByteArrayAsync(manifestUri, cancellationToken).ConfigureAwait(false);
            UpdateManifest? manifest = UpdateManifestVerifier.ParseManifest(manifestBytes);
            if (manifest is null)
            {
                return Result<VerifiedUpdate>.Failure(WinTaskErrorCodes.InvalidArgument, "更新清单格式无效", "update");
            }

            UpdateVerification verification = UpdateManifestVerifier.VerifySignature(manifest, publicKeysPem, revokedKeyIds);
            if (!verification.IsValid)
            {
                return Result<VerifiedUpdate>.Failure(verification.ErrorCode ?? WinTaskErrorCodes.InvalidState, verification.Reason ?? "更新清单校验失败", "update-manifest");
            }

            if (!UpdateManifestVerifier.IsAllowedUpgrade(currentVersion, manifest.Version, manifest.MinVersion))
            {
                return Result<VerifiedUpdate>.Failure(WinTaskErrorCodes.InvalidState, "拒绝降级或版本不满足最低升级要求", "update-version");
            }

            if (!Uri.TryCreate(manifest.Url, UriKind.Absolute, out Uri? packageUri) || packageUri.Scheme != Uri.UriSchemeHttps)
            {
                return Result<VerifiedUpdate>.Failure(WinTaskErrorCodes.InvalidArgument, "更新包地址必须为 HTTPS", "update-url");
            }

            using var response = await client.GetAsync(packageUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return Result<VerifiedUpdate>.Failure(WinTaskErrorCodes.SourceFailed, "下载更新包失败", "update-download");
            }

            if (response.Content.Headers.ContentLength is { } length && length > MaxPackageBytes)
            {
                return Result<VerifiedUpdate>.Failure(WinTaskErrorCodes.InvalidArgument, "更新包超过大小上限", "update-download");
            }

            tempDirectory = Path.Combine(Path.GetTempPath(), "WinTask-update-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDirectory);
            string packagePath = Path.Combine(tempDirectory, "WinTask.exe");
            await using (Stream source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var target = new FileStream(packagePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                byte[] buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > MaxPackageBytes)
                    {
                        CleanupTemp(tempDirectory);
                        return Result<VerifiedUpdate>.Failure(WinTaskErrorCodes.InvalidArgument, "更新包超过大小上限", "update-download");
                    }

                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }
            }

            if (!UpdateManifestVerifier.VerifyFileHash(packagePath, manifest.Sha256))
            {
                CleanupTemp(tempDirectory);
                return Result<VerifiedUpdate>.Failure(WinTaskErrorCodes.InvalidState, "更新包 SHA-256 校验失败", "update-hash");
            }

            if (!UpdateManifestVerifier.VerifyAuthenticode(packagePath))
            {
                CleanupTemp(tempDirectory);
                return Result<VerifiedUpdate>.Failure(WinTaskErrorCodes.InvalidState, "更新包 Authenticode 签名无效", "update-signature");
            }

            return Result<VerifiedUpdate>.Success(new VerifiedUpdate(manifest, packagePath));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            CleanupTemp(tempDirectory);
            return Result<VerifiedUpdate>.Failure(WinTaskErrorCodes.Cancelled, "更新检查已取消", "update");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or UnauthorizedAccessException)
        {
            CleanupTemp(tempDirectory);
            return Result<VerifiedUpdate>.Failure(WinTaskErrorCodes.SourceFailed, "无法完成更新检查", "update");
        }
        finally
        {
            if (ownsClient)
            {
                client.Dispose();
            }
        }
    }

    private static void CleanupTemp(string? directory)
    {
        if (directory is null)
        {
            return;
        }

        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup.
        }
    }
}

/// <summary>Portable-exe swap with .old backup and rollback; the running process is never replaced in place.</summary>
public static class UpdateInstaller
{
    public static Result<bool> Apply(string newExecutablePath, string targetExecutablePath)
    {
        if (!File.Exists(newExecutablePath) || string.IsNullOrWhiteSpace(targetExecutablePath))
        {
            return Result<bool>.Failure(WinTaskErrorCodes.InvalidArgument, "更新包或目标路径无效", "update-apply");
        }

        string backupPath = targetExecutablePath + ".old";
        string stagingPath = targetExecutablePath + ".new";
        try
        {
            string? directory = Path.GetDirectoryName(Path.GetFullPath(targetExecutablePath));
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.Copy(newExecutablePath, stagingPath, overwrite: true);
            if (File.Exists(targetExecutablePath))
            {
                File.Copy(targetExecutablePath, backupPath, overwrite: true);
            }

            File.Move(stagingPath, targetExecutablePath, overwrite: true);
            return Result<bool>.Success(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(stagingPath);
            return Result<bool>.Failure(WinTaskErrorCodes.SourceFailed, "应用更新失败，已保留旧版本", "update-apply");
        }
    }

    public static Result<bool> Rollback(string targetExecutablePath)
    {
        string backupPath = targetExecutablePath + ".old";
        if (!File.Exists(backupPath))
        {
            return Result<bool>.Failure(WinTaskErrorCodes.InvalidState, "没有可回滚的旧版本备份", "update-rollback");
        }

        try
        {
            File.Move(backupPath, targetExecutablePath, overwrite: true);
            return Result<bool>.Success(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Result<bool>.Failure(WinTaskErrorCodes.SourceFailed, "回滚旧版本失败", "update-rollback");
        }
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
            // Best-effort staging cleanup.
        }
    }
}
