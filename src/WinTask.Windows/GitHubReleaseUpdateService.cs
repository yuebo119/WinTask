using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Windows;

internal sealed class GitHubReleaseDto
{
    [JsonPropertyName("tag_name")]
    public string? TagName { get; set; }

    [JsonPropertyName("html_url")]
    public string? HtmlUrl { get; set; }

    [JsonPropertyName("body")]
    public string? Body { get; set; }

    [JsonPropertyName("draft")]
    public bool Draft { get; set; }

    [JsonPropertyName("prerelease")]
    public bool Prerelease { get; set; }

    [JsonPropertyName("assets")]
    public List<GitHubReleaseAssetDto>? Assets { get; set; }
}

internal sealed class GitHubReleaseAssetDto
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("browser_download_url")]
    public string? BrowserDownloadUrl { get; set; }

    [JsonPropertyName("size")]
    public long Size { get; set; }

    [JsonPropertyName("digest")]
    public string? Digest { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(GitHubReleaseDto))]
internal sealed partial class GitHubReleaseJsonContext : JsonSerializerContext
{
}

/// <summary>
/// Manual update flow backed by GitHub Releases: discover the latest stable release of the configured
/// official repository, require official HTTPS asset URLs, verify SHA256SUMS.txt (and GitHub asset digest
/// when present), download with a bounded size, verify SHA-256/Authenticode policy and launch a temporary
/// updater copy that swaps the portable exe after exit. No network access happens unless the user clicks.
/// </summary>
public sealed class WindowsUpdateCoordinator : IUpdateCoordinator
{
    internal const string ExecutableAssetName = "WinTask.exe";
    internal const string ChecksumsAssetName = "SHA256SUMS.txt";
    internal const long MaxPackageBytes = 256L * 1024 * 1024;
    private const long MaxMetadataBytes = 1024 * 1024;
    private const long MaxChecksumsBytes = 64 * 1024;
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(5);

    private readonly HttpClient _httpClient;
    private readonly string _updateDirectory;
    private readonly string? _owner;
    private readonly string? _repo;
    private readonly Uri? _latestReleaseUri;
    private readonly string? _downloadPrefix;
    private readonly string _configurationError;

    public WindowsUpdateCoordinator(
        string repositoryUrl = "https://github.com/yuebo119/WinTask",
        HttpClient? httpClient = null,
        string? updateDirectory = null)
    {
        if (TryParseRepositoryUrl(repositoryUrl, out string owner, out string repo))
        {
            _owner = owner;
            _repo = repo;
            _latestReleaseUri = new Uri($"https://api.github.com/repos/{owner}/{repo}/releases/latest");
            _downloadPrefix = $"/{owner}/{repo}/releases/download/";
            _configurationError = string.Empty;
        }
        else
        {
            _configurationError = "官方更新仓库地址无效";
        }

        _httpClient = httpClient ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        _updateDirectory = string.IsNullOrWhiteSpace(updateDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinTask", "updates")
            : updateDirectory;
    }

    public async ValueTask<UpdateCheckResult> CheckForUpdatesAsync(string currentVersion, CancellationToken cancellationToken = default)
    {
        if (_latestReleaseUri is null)
        {
            return new UpdateCheckResult(UpdateCheckState.Unsupported, _configurationError);
        }

        if (!UpdateVerifier.TryParseCurrentVersion(currentVersion, out Version current, out bool currentPrerelease))
        {
            return new UpdateCheckResult(UpdateCheckState.Failed, "当前版本号无效");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(CheckTimeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, _latestReleaseUri);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            request.Headers.UserAgent.ParseAdd("WinTask/" + currentVersion);
            request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
            using HttpResponseMessage response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(UpdateCheckState.Failed, response.StatusCode switch
                {
                    HttpStatusCode.Forbidden => "GitHub API 请求受限（可能触发速率限制），请稍后重试",
                    HttpStatusCode.NotFound => "未找到正式版本发布",
                    _ => $"GitHub Releases 返回 HTTP {(int)response.StatusCode}",
                });
            }

            byte[]? payload = await ReadBoundedAsync(response.Content, MaxMetadataBytes, timeout.Token).ConfigureAwait(false);
            if (payload is null)
            {
                return new UpdateCheckResult(UpdateCheckState.Failed, "GitHub Releases 响应过大");
            }

            GitHubReleaseDto? release;
            try
            {
                release = JsonSerializer.Deserialize(payload, GitHubReleaseJsonContext.Default.GitHubReleaseDto);
            }
            catch (JsonException)
            {
                return new UpdateCheckResult(UpdateCheckState.Failed, "GitHub Releases 响应格式无效");
            }

            if (release is null || release.Draft || release.Prerelease)
            {
                return new UpdateCheckResult(UpdateCheckState.UpToDate, "当前没有可用的正式版本");
            }

            if (string.IsNullOrWhiteSpace(release.TagName)
                || !UpdateVerifier.TryParseStableVersion(release.TagName, out Version candidate))
            {
                return new UpdateCheckResult(UpdateCheckState.Failed, "GitHub Releases 版本号无效");
            }

            bool isNewer = currentPrerelease ? candidate >= current : candidate > current;
            if (!isNewer)
            {
                return new UpdateCheckResult(UpdateCheckState.UpToDate, $"已是最新版本（当前 {currentVersion}）");
            }

            if (!IsAllowedReleasePage(release.HtmlUrl, release.TagName))
            {
                return new UpdateCheckResult(UpdateCheckState.Failed, "GitHub Releases 页面地址无效");
            }

            GitHubReleaseAssetDto? executable = FindAsset(release.Assets, ExecutableAssetName);
            GitHubReleaseAssetDto? checksums = FindAsset(release.Assets, ChecksumsAssetName);
            if (executable is null || checksums is null)
            {
                return new UpdateCheckResult(UpdateCheckState.Failed, "发布资产不完整（需要 WinTask.exe 与 SHA256SUMS.txt）");
            }

            if (!IsAllowedAssetUrl(executable.BrowserDownloadUrl, ExecutableAssetName, release.TagName)
                || !IsAllowedAssetUrl(checksums.BrowserDownloadUrl, ChecksumsAssetName, release.TagName))
            {
                return new UpdateCheckResult(UpdateCheckState.Failed, "发布资产地址无效");
            }

            if (executable.Size <= 0 || executable.Size > MaxPackageBytes)
            {
                return new UpdateCheckResult(UpdateCheckState.Failed, "发布资产大小无效");
            }

            using var checksumRequest = new HttpRequestMessage(HttpMethod.Get, checksums.BrowserDownloadUrl);
            checksumRequest.Headers.UserAgent.ParseAdd("WinTask/" + currentVersion);
            using HttpResponseMessage checksumResponse = await _httpClient
                .SendAsync(checksumRequest, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            if (!checksumResponse.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(UpdateCheckState.Failed, $"无法获取 {ChecksumsAssetName}（HTTP {(int)checksumResponse.StatusCode}）");
            }

            byte[]? checksumBytes = await ReadBoundedAsync(checksumResponse.Content, MaxChecksumsBytes, timeout.Token).ConfigureAwait(false);
            if (checksumBytes is null)
            {
                return new UpdateCheckResult(UpdateCheckState.Failed, $"{ChecksumsAssetName} 超出大小上限");
            }

            string checksumText = Encoding.UTF8.GetString(checksumBytes);
            if (!TryParseSha256Sums(checksumText, ExecutableAssetName, out string sha256))
            {
                return new UpdateCheckResult(UpdateCheckState.Failed, $"{ChecksumsAssetName} 格式无效或缺少 {ExecutableAssetName} 校验和");
            }

            if (!string.IsNullOrWhiteSpace(executable.Digest))
            {
                const string prefix = "sha256:";
                if (!executable.Digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(executable.Digest[prefix.Length..], sha256, StringComparison.OrdinalIgnoreCase))
                {
                    return new UpdateCheckResult(UpdateCheckState.Failed, $"{ChecksumsAssetName} 与 GitHub 资产摘要不一致");
                }
            }

            string version = candidate.ToString(3);
            var updateRelease = new UpdateRelease(
                version,
                release.TagName,
                release.HtmlUrl!,
                executable.BrowserDownloadUrl!,
                sha256.ToLowerInvariant(),
                executable.Size,
                SanitizeNotes(release.Body));
            return new UpdateCheckResult(
                UpdateCheckState.UpdateAvailable,
                $"发现新版本 v{version}",
                version,
                updateRelease);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new UpdateCheckResult(UpdateCheckState.Failed, "检查更新超时，请稍后重试");
        }
        catch (OperationCanceledException)
        {
            return new UpdateCheckResult(UpdateCheckState.Failed, "检查更新已取消");
        }
        catch (HttpRequestException)
        {
            return new UpdateCheckResult(UpdateCheckState.Failed, "无法连接 GitHub Releases，请检查网络");
        }
        catch (IOException)
        {
            return new UpdateCheckResult(UpdateCheckState.Failed, "读取 GitHub Releases 响应失败");
        }
    }

    public async ValueTask<Result<PreparedUpdate>> DownloadUpdateAsync(
        UpdateRelease release,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (release is null
            || !UpdateVerifier.TryParseStableVersion(release.Version, out Version releaseVersion)
            || !UpdateVerifier.TryParseStableVersion(release.TagName, out Version tagVersion)
            || releaseVersion.CompareTo(tagVersion) != 0
            || !IsAllowedAssetUrl(release.DownloadUrl, ExecutableAssetName, release.TagName)
            || !UpdateVerifier.IsValidSha256(release.Sha256)
            || release.SizeBytes <= 0
            || release.SizeBytes > MaxPackageBytes)
        {
            return Result<PreparedUpdate>.Failure(WinTaskErrorCodes.InvalidArgument, "更新信息无效", "update");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(DownloadTimeout);
        string? tempPath = null;
        try
        {
            string targetDirectory = Path.Combine(_updateDirectory, "v" + release.Version);
            Directory.CreateDirectory(targetDirectory);
            string finalPath = Path.Combine(targetDirectory, ExecutableAssetName);
            tempPath = finalPath + ".download";

            using var request = new HttpRequestMessage(HttpMethod.Get, release.DownloadUrl);
            request.Headers.UserAgent.ParseAdd("WinTask");
            using HttpResponseMessage response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return Result<PreparedUpdate>.Failure(WinTaskErrorCodes.SourceFailed, $"下载更新失败（HTTP {(int)response.StatusCode}）", "update-download");
            }

            long? contentLength = response.Content.Headers.ContentLength;
            if (contentLength is { } declared && declared != release.SizeBytes)
            {
                return Result<PreparedUpdate>.Failure(WinTaskErrorCodes.InvalidState, "更新包大小与发布记录不一致", "update-download");
            }

            progress?.Report(0);
            await using (Stream source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false))
            await using (var target = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                byte[] buffer = new byte[81920];
                long total = 0;
                int lastReported = -1;
                int read;
                while ((read = await source.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > MaxPackageBytes)
                    {
                        return Result<PreparedUpdate>.Failure(WinTaskErrorCodes.InvalidArgument, "更新包超过大小上限", "update-download");
                    }

                    await target.WriteAsync(buffer.AsMemory(0, read), timeout.Token).ConfigureAwait(false);
                    int percent = (int)Math.Clamp(total * 100 / release.SizeBytes, 0, 99);
                    if (percent > lastReported)
                    {
                        lastReported = percent;
                        progress?.Report(percent);
                    }
                }

                if (total != release.SizeBytes)
                {
                    return Result<PreparedUpdate>.Failure(WinTaskErrorCodes.InvalidState, "更新包大小与发布记录不一致", "update-download");
                }
            }

            if (!UpdateVerifier.HasPeHeader(tempPath))
            {
                return Result<PreparedUpdate>.Failure(WinTaskErrorCodes.InvalidArgument, "更新包不是有效的可执行文件", "update-verify");
            }

            if (!UpdateVerifier.VerifyFileHash(tempPath, release.Sha256))
            {
                return Result<PreparedUpdate>.Failure(WinTaskErrorCodes.InvalidState, "更新包 SHA-256 校验失败", "update-hash");
            }

            string signature = WindowsNative.GetSignatureStatus(tempPath, allowCatalog: false);
            bool signed = signature == "有效";
            if (signature is not ("有效" or "未签名"))
            {
                return Result<PreparedUpdate>.Failure(WinTaskErrorCodes.InvalidState, $"更新包 Authenticode 签名无效（{signature}）", "update-signature");
            }

            File.Move(tempPath, finalPath, overwrite: true);
            tempPath = null;
            progress?.Report(100);
            return Result<PreparedUpdate>.Success(new PreparedUpdate(release.Version, finalPath, release.Sha256, signed, release.ReleaseUrl));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Result<PreparedUpdate>.Failure(WinTaskErrorCodes.SourceFailed, "下载更新超时，请稍后重试", "update-download");
        }
        catch (OperationCanceledException)
        {
            return Result<PreparedUpdate>.Failure(WinTaskErrorCodes.Cancelled, "更新下载已取消", "update-download");
        }
        catch (HttpRequestException)
        {
            return Result<PreparedUpdate>.Failure(WinTaskErrorCodes.SourceFailed, "无法下载更新，请检查网络", "update-download");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Result<PreparedUpdate>.Failure(WinTaskErrorCodes.SourceFailed, "无法保存更新包", "update-download");
        }
        finally
        {
            if (tempPath is not null)
            {
                UpdateInstaller.TryDelete(tempPath);
            }
        }
    }

    public ValueTask<Result<bool>> LaunchUpdaterAsync(PreparedUpdate update, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (update is null
            || string.IsNullOrWhiteSpace(update.PackagePath)
            || !File.Exists(update.PackagePath)
            || !UpdateVerifier.IsValidSha256(update.Sha256)
            || !UpdateVerifier.VerifyFileHash(update.PackagePath, update.Sha256))
        {
            return ValueTask.FromResult(Result<bool>.Failure(WinTaskErrorCodes.InvalidState, "更新包不存在或校验失败，请重新下载", "update-launch"));
        }

        string? currentExe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(currentExe) || !File.Exists(currentExe))
        {
            return ValueTask.FromResult(Result<bool>.Failure(WinTaskErrorCodes.InvalidState, "无法确定当前程序路径", "update-launch"));
        }

        string? targetDirectory = Path.GetDirectoryName(currentExe);
        if (string.IsNullOrEmpty(targetDirectory))
        {
            return ValueTask.FromResult(Result<bool>.Failure(WinTaskErrorCodes.InvalidState, "无法确定当前程序目录", "update-launch"));
        }

        try
        {
            string probe = Path.Combine(targetDirectory, ".wintask-update-probe-" + Guid.NewGuid().ToString("N"));
            using (File.Create(probe))
            {
            }

            File.Delete(probe);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ValueTask.FromResult(Result<bool>.Failure(WinTaskErrorCodes.AccessDenied, "当前程序目录不可写，无法自动更新；请将 WinTask.exe 放到可写目录或手动替换", "update-launch"));
        }

        try
        {
            string updaterDirectory = Path.Combine(_updateDirectory, "updater");
            Directory.CreateDirectory(updaterDirectory);
            string updaterPath = Path.Combine(updaterDirectory, "WinTask-updater.exe");
            File.Copy(currentExe, updaterPath, overwrite: true);
            var startInfo = new ProcessStartInfo
            {
                FileName = updaterPath,
                WorkingDirectory = updaterDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("--updater");
            startInfo.ArgumentList.Add(update.PackagePath);
            startInfo.ArgumentList.Add("--target");
            startInfo.ArgumentList.Add(currentExe);
            startInfo.ArgumentList.Add("--sha256");
            startInfo.ArgumentList.Add(update.Sha256);
            startInfo.ArgumentList.Add("--wait-pid");
            startInfo.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            using Process? process = Process.Start(startInfo);
            if (process is null)
            {
                return ValueTask.FromResult(Result<bool>.Failure(WinTaskErrorCodes.SourceFailed, "无法启动更新程序", "update-launch"));
            }

            return ValueTask.FromResult(Result<bool>.Success(true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            return ValueTask.FromResult(Result<bool>.Failure(WinTaskErrorCodes.SourceFailed, "无法准备更新程序", "update-launch"));
        }
    }

    internal static bool TryParseRepositoryUrl(string? url, out string owner, out string repo)
    {
        owner = string.Empty;
        repo = string.Empty;
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !uri.IsDefaultPort)
        {
            return false;
        }

        string path = uri.AbsolutePath.Trim('/');
        if (path.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            path = path[..^4];
        }

        string[] parts = path.Split('/');
        if (parts.Length != 2 || !IsValidGitHubSegment(parts[0]) || !IsValidGitHubSegment(parts[1]))
        {
            return false;
        }

        owner = parts[0];
        repo = parts[1];
        return true;
    }

    internal static bool TryParseSha256Sums(string text, string fileName, out string sha256)
    {
        sha256 = string.Empty;
        string? found = null;
        foreach (string rawLine in text.Split('\n'))
        {
            string line = rawLine.TrimEnd('\r');
            if (line.Length == 0)
            {
                continue;
            }

            if (line.Length < 67 || !UpdateVerifier.IsValidSha256(line[..64]) || line[64] != ' ')
            {
                continue;
            }

            string name = line[65..].TrimStart(' ', '*');
            if (!string.Equals(name, fileName, StringComparison.Ordinal))
            {
                continue;
            }

            if (found is not null)
            {
                sha256 = string.Empty;
                return false;
            }

            found = line[..64].ToLowerInvariant();
        }

        if (found is null)
        {
            return false;
        }

        sha256 = found;
        return true;
    }

    private static bool IsValidGitHubSegment(string value)
    {
        if (value.Length is 0 or > 100 || value is "." or "..")
        {
            return false;
        }

        foreach (char c in value)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    private bool IsAllowedReleasePage(string? url, string tagName)
    {
        if (_owner is null || _repo is null
            || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !uri.IsDefaultPort)
        {
            return false;
        }

        string prefix = $"/{_owner}/{_repo}/releases/tag/";
        if (!uri.AbsolutePath.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        string tag = uri.AbsolutePath[prefix.Length..];
        return tag.Length > 0
            && (string.Equals(tag, tagName, StringComparison.Ordinal)
                || string.Equals(tag, Uri.EscapeDataString(tagName), StringComparison.Ordinal));
    }

    private bool IsAllowedAssetUrl(string? url, string expectedName, string expectedTag)
    {
        if (_downloadPrefix is null
            || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !uri.IsDefaultPort)
        {
            return false;
        }

        string path = uri.AbsolutePath;
        if (!path.StartsWith(_downloadPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        string[] segments = path[_downloadPrefix.Length..].Split('/');
        return segments.Length == 2
            && segments[0].Length > 0
            && (string.Equals(segments[0], expectedTag, StringComparison.Ordinal)
                || string.Equals(segments[0], Uri.EscapeDataString(expectedTag), StringComparison.Ordinal))
            && string.Equals(segments[1], expectedName, StringComparison.Ordinal);
    }

    private static GitHubReleaseAssetDto? FindAsset(List<GitHubReleaseAssetDto>? assets, string name)
    {
        if (assets is null)
        {
            return null;
        }

        foreach (GitHubReleaseAssetDto asset in assets)
        {
            if (string.Equals(asset.Name, name, StringComparison.Ordinal))
            {
                return asset;
            }
        }

        return null;
    }

    private static async Task<byte[]?> ReadBoundedAsync(HttpContent content, long maxBytes, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength is { } declared && declared > maxBytes)
        {
            return null;
        }

        await using Stream stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[8192];
        long total = 0;
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > maxBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static string SanitizeNotes(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return string.Empty;
        }

        string normalized = body.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var builder = new StringBuilder();
        foreach (char c in normalized)
        {
            if (c is '\n' or '\t' || !char.IsControl(c))
            {
                builder.Append(c);
            }

            if (builder.Length >= 360)
            {
                builder.Append('…');
                break;
            }
        }

        return builder.ToString().Trim();
    }
}
