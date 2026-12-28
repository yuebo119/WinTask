using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Windows.IntegrationTests;

public sealed class WindowsSecurityAndUpdateTests
{
    [Test]
    public async Task Elevated_protocol_roundtrip_validates_nonce_fields_and_whitelist()
    {
        var key = new ProcessKey(1234, 133_000_000_000_000_000L);
        var command = new ProcessCommand { Kind = ProcessCommandKind.EndProcess, Target = key, TargetName = "app.exe", ConfirmationNonce = "confirm-1" };
        var elevatedRequest = new ElevatedCommandRequest(command, "ignored", RequestId: "req-1");
        ElevatedRequestDto dto = ElevatedProtocol.CreateRequest(elevatedRequest, pipeNonce: "pipe-nonce");
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(dto, ElevatedJsonContext.Default.ElevatedRequestDto);
        ElevatedRequestDto? roundTripped = JsonSerializer.Deserialize(bytes, ElevatedJsonContext.Default.ElevatedRequestDto);

        await Assert.That(roundTripped).IsNotNull();
        Result<ProcessCommand> valid = ElevatedProtocol.ValidateRequest(roundTripped!, "req-1", "pipe-nonce");
        await Assert.That(valid.IsSuccess).IsTrue();
        await Assert.That(valid.Value.Target).IsEqualTo(key);
        await Assert.That(valid.Value.TargetName).IsEqualTo("app.exe");
        await Assert.That(valid.Value.ConfirmationNonce).IsEqualTo("confirm-1");

        await Assert.That(ElevatedProtocol.ValidateRequest(roundTripped!, "req-2", "pipe-nonce").IsSuccess).IsFalse();
        await Assert.That(ElevatedProtocol.ValidateRequest(roundTripped!, "req-1", "wrong-nonce").IsSuccess).IsFalse();

        // Extra/unknown fields must be rejected by the DTO contract.
        string withExtra = Encoding.UTF8.GetString(bytes);
        string injected = withExtra[..^1] + ",\"executeArbitrary\":\"cmd.exe\"}";
        await Assert.That(() => JsonSerializer.Deserialize(injected, ElevatedJsonContext.Default.ElevatedRequestDto)).Throws<JsonException>();

        // Unsupported command ids are rejected.
        ElevatedRequestDto unknown = ElevatedProtocol.CreateRequest(elevatedRequest, "pipe-nonce");
        unknown.CommandId = "run-arbitrary";
        Result<ProcessCommand> rejected = ElevatedProtocol.ValidateRequest(unknown, "req-1", "pipe-nonce");
        await Assert.That(rejected.IsSuccess).IsFalse();
        await Assert.That(rejected.Error!.Code).IsEqualTo(WinTaskErrorCodes.HelperRejected);

        // Wrong protocol version is rejected.
        ElevatedRequestDto wrongVersion = ElevatedProtocol.CreateRequest(elevatedRequest, "pipe-nonce");
        wrongVersion.ProtocolVersion = 2;
        await Assert.That(ElevatedProtocol.ValidateRequest(wrongVersion, "req-1", "pipe-nonce").IsSuccess).IsFalse();

        // Destructive commands require a confirmation nonce bound to the command itself.
        var treeCommand = new ProcessCommand { Kind = ProcessCommandKind.EndProcessTree, Target = key, TargetName = "app.exe" };
        ElevatedRequestDto treeDto = ElevatedProtocol.CreateRequest(new ElevatedCommandRequest(treeCommand, "pipe-nonce", "req-2"), "pipe-nonce");
        Result<ProcessCommand> unconfirmed = ElevatedProtocol.ValidateRequest(treeDto, "req-2", "pipe-nonce");
        await Assert.That(unconfirmed.IsSuccess).IsFalse();
        await Assert.That(unconfirmed.Error!.Code).IsEqualTo(WinTaskErrorCodes.ConfirmationRequired);

        var confirmedTree = treeCommand with { ConfirmationNonce = "confirm-tree" };
        ElevatedRequestDto confirmedDto = ElevatedProtocol.CreateRequest(new ElevatedCommandRequest(confirmedTree, "pipe-nonce", "req-3"), "pipe-nonce");
        await Assert.That(ElevatedProtocol.ValidateRequest(confirmedDto, "req-3", "pipe-nonce").IsSuccess).IsTrue();

        // Realtime priority requires confirmation too.
        var realtime = new ProcessCommand { Kind = ProcessCommandKind.SetPriority, Target = key, Priority = ProcessPriorityLevel.Realtime };
        ElevatedRequestDto realtimeDto = ElevatedProtocol.CreateRequest(new ElevatedCommandRequest(realtime, "pipe-nonce", "req-4"), "pipe-nonce");
        await Assert.That(ElevatedProtocol.ValidateRequest(realtimeDto, "req-4", "pipe-nonce").Error!.Code).IsEqualTo(WinTaskErrorCodes.ConfirmationRequired);

        // Unsupported commands are not allowed through the helper.
        await Assert.That(ElevatedProtocol.CommandIdFor(ProcessCommandKind.RunNewTask)).IsNull();
        await Assert.That(ElevatedProtocol.CommandIdFor(ProcessCommandKind.OpenFileLocation)).IsNull();
        await Assert.That(ElevatedProtocol.CommandIdFor(ProcessCommandKind.Copy)).IsNull();

        // Frame protocol enforces the 64 KiB limit.
        using var stream = new MemoryStream();
        await ElevatedProtocol.WriteFrameAsync(stream, [1, 2, 3, 4], CancellationToken.None);
        stream.Position = 0;
        byte[]? frame = await ElevatedProtocol.ReadFrameAsync(stream, CancellationToken.None);
        await Assert.That(frame).IsNotNull();
        await Assert.That(frame!.Length).IsEqualTo(4);
        await Assert.That(await ElevatedProtocol.ReadFrameAsync(stream, CancellationToken.None)).IsNull();
        await Assert.That(async () => await ElevatedProtocol.WriteFrameAsync(stream, new byte[ElevatedProtocol.MaxMessageBytes + 1], CancellationToken.None)).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task Ifeo_policy_blocks_safe_mode_conflicts_unsigned_and_unprotected_paths()
    {
        string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WinTask", "WinTask.exe");

        await Assert.That(TaskManagerReplacement.EvaluateEnable(null, safeMode: true, exe, underProtectedDirectory: true, "有效").Decision).IsEqualTo(IfeoEnableDecision.BlockedSafeMode);
        await Assert.That(TaskManagerReplacement.EvaluateEnable("\"C:\\Other\\debugger.exe\"", false, exe, true, "有效").Decision).IsEqualTo(IfeoEnableDecision.BlockedConflict);
        await Assert.That(TaskManagerReplacement.EvaluateEnable(null, false, @"C:\Temp\WinTask.exe", false, "有效").Decision).IsEqualTo(IfeoEnableDecision.BlockedDirectory);
        await Assert.That(TaskManagerReplacement.EvaluateEnable(null, false, exe, true, "未签名").Decision).IsEqualTo(IfeoEnableDecision.BlockedSignature);
        await Assert.That(TaskManagerReplacement.EvaluateEnable(null, false, exe, true, "有效").Decision).IsEqualTo(IfeoEnableDecision.Allowed);

        string ourCommand = TaskManagerReplacement.BuildDebuggerCommand(exe);
        await Assert.That(ourCommand).Contains("--launcher --task-manager");
        await Assert.That(TaskManagerReplacement.IsOurCommand(ourCommand, exe)).IsTrue();
        await Assert.That(TaskManagerReplacement.EvaluateEnable(ourCommand, false, exe, true, "有效").Decision).IsEqualTo(IfeoEnableDecision.Allowed);

        await Assert.That(TaskManagerReplacement.IsProtectedDirectory(exe)).IsTrue();
        await Assert.That(TaskManagerReplacement.IsProtectedDirectory(Path.Combine(Path.GetTempPath(), "WinTask.exe"))).IsFalse();
        await Assert.That(TaskManagerReplacement.NativeTaskManagerPath()).EndsWith("taskmgr.exe");
        await Assert.That(TaskManagerReplacement.BuildDebuggerCommand(exe)).Contains("\"" + exe + "\"");

        // Non-elevated callers cannot enable/disable replacement; the native taskmgr.exe is never deleted.
        if (!WindowsNative.IsProcessElevated())
        {
            await Assert.That(TaskManagerReplacement.Enable(exe).Success).IsFalse();
            await Assert.That(TaskManagerReplacement.Disable().Success).IsFalse();
        }
    }

    [Test]
    public async Task GitHub_release_update_check_validates_versions_assets_and_checksum()
    {
        byte[] package = Encoding.UTF8.GetBytes("MZ-fake-package");
        string hash = UpdateVerifier.ComputeSha256Hex(package);
        string exeUrl = $"{RepoUrl}/releases/download/v0.2.0/WinTask.exe";
        string sumsUrl = $"{RepoUrl}/releases/download/v0.2.0/SHA256SUMS.txt";
        string validJson = ReleaseJson("v0.2.0", exeUrl, sumsUrl, package.Length, "sha256:" + hash, body: "Bug fixes\n- faster startup");

        UpdateCheckResult available = await CheckUpdateAsync(validJson, $"{hash}  WinTask.exe\n", package);
        await Assert.That(available.State).IsEqualTo(UpdateCheckState.UpdateAvailable).Because(available.Message);
        await Assert.That(available.HasUpdate).IsTrue();
        await Assert.That(available.NewVersion).IsEqualTo("0.2.0");
        await Assert.That(available.Release).IsNotNull();
        await Assert.That(available.Release!.DownloadUrl).IsEqualTo(exeUrl);
        await Assert.That(available.Release.Sha256).IsEqualTo(hash);
        await Assert.That(available.Release.SizeBytes).IsEqualTo(package.Length);
        await Assert.That(available.Release.ReleaseUrl).IsEqualTo(RepoUrl + "/releases/tag/v0.2.0");
        await Assert.That(available.Release.Notes).Contains("faster startup");

        await Assert.That((await CheckUpdateAsync(validJson, $"{hash}  WinTask.exe\n", package, "0.2.0")).State).IsEqualTo(UpdateCheckState.UpToDate);
        await Assert.That((await CheckUpdateAsync(validJson, $"{hash}  WinTask.exe\n", package, "0.3.0")).State).IsEqualTo(UpdateCheckState.UpToDate);

        string prereleaseJson = ReleaseJson("v0.2.0", exeUrl, sumsUrl, package.Length, "sha256:" + hash, prerelease: true);
        await Assert.That((await CheckUpdateAsync(prereleaseJson, $"{hash}  WinTask.exe\n", package)).State).IsEqualTo(UpdateCheckState.UpToDate);

        string badUrlJson = ReleaseJson("v0.2.0", "https://example.com/WinTask.exe", sumsUrl, package.Length, "sha256:" + hash);
        await Assert.That((await CheckUpdateAsync(badUrlJson, $"{hash}  WinTask.exe\n", package)).State).IsEqualTo(UpdateCheckState.Failed);

        string badDigestJson = ReleaseJson("v0.2.0", exeUrl, sumsUrl, package.Length, "sha256:" + new string('0', 64));
        await Assert.That((await CheckUpdateAsync(badDigestJson, $"{hash}  WinTask.exe\n", package)).State).IsEqualTo(UpdateCheckState.Failed);

        string badChecksumsJson = ReleaseJson("v0.2.0", exeUrl, sumsUrl, package.Length, "sha256:" + hash);
        await Assert.That((await CheckUpdateAsync(badChecksumsJson, "not-a-checksum", package)).State).IsEqualTo(UpdateCheckState.Failed);
    }

    [Test]
    public async Task Update_hash_and_installer_roundtrip_and_rollback()
    {
        string directory = Path.Combine(Path.GetTempPath(), "WinTaskUpdateTest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string current = Path.Combine(directory, "WinTask.exe");
            string next = Path.Combine(directory, "next.exe");
            await File.WriteAllTextAsync(current, "old-version");
            await File.WriteAllTextAsync(next, "new-version");
            string hash = UpdateVerifier.ComputeSha256Hex(next);

            await Assert.That(UpdateVerifier.VerifyFileHash(next, hash)).IsTrue();
            await Assert.That(UpdateVerifier.VerifyFileHash(next, new string('0', 64))).IsFalse();
            await Assert.That(UpdateVerifier.VerifyFileHash(next, null)).IsFalse();

            Result<bool> applied = UpdateInstaller.Apply(next, current);
            await Assert.That(applied.IsSuccess).IsTrue();
            await Assert.That(await File.ReadAllTextAsync(current)).IsEqualTo("new-version");
            await Assert.That(File.Exists(current + ".old")).IsTrue();
            await Assert.That(await File.ReadAllTextAsync(current + ".old")).IsEqualTo("old-version");

            Result<bool> rolledBack = UpdateInstaller.Rollback(current);
            await Assert.That(rolledBack.IsSuccess).IsTrue();
            await Assert.That(await File.ReadAllTextAsync(current)).IsEqualTo("old-version");
            await Assert.That(UpdateInstaller.Rollback(current).IsSuccess).IsFalse();

            byte[] package = await File.ReadAllBytesAsync(typeof(WindowsUpdateCoordinator).Assembly.Location);
            string packageHash = UpdateVerifier.ComputeSha256Hex(package);
            string current2 = Path.Combine(directory, "WinTask2.exe");
            string next2 = Path.Combine(directory, "next2.exe");
            await File.WriteAllTextAsync(current2, "old-version");
            await File.WriteAllBytesAsync(next2, package);
            await Assert.That(UpdaterRunner.Apply(next2, current2, new string('0', 64), 0, launchTarget: false)).IsEqualTo(4);
            await Assert.That(await File.ReadAllTextAsync(current2)).IsEqualTo("old-version");
            await Assert.That(File.Exists(current2 + ".old")).IsFalse();
            await Assert.That(UpdaterRunner.Apply(next2, current2, packageHash, 0, launchTarget: false)).IsEqualTo(0);
            await Assert.That(UpdateVerifier.VerifyFileHash(current2, packageHash)).IsTrue();
            await Assert.That(File.Exists(current2 + ".old")).IsTrue();
            await Assert.That(File.Exists(next2)).IsFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task GitHub_release_update_download_verifies_hash_and_rejects_tampering()
    {
        byte[] package = await File.ReadAllBytesAsync(typeof(WindowsUpdateCoordinator).Assembly.Location);
        string hash = UpdateVerifier.ComputeSha256Hex(package);
        string exeUrl = $"{RepoUrl}/releases/download/v0.2.0/WinTask.exe";
        string sumsUrl = $"{RepoUrl}/releases/download/v0.2.0/SHA256SUMS.txt";
        string apiJson = ReleaseJson("v0.2.0", exeUrl, sumsUrl, package.Length, "sha256:" + hash);
        string updateDir = Path.Combine(Path.GetTempPath(), "WinTaskUpdateTest-" + Guid.NewGuid().ToString("N"));
        string updateDir2 = Path.Combine(Path.GetTempPath(), "WinTaskUpdateTest-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var handler = new GitHubStubHandler(apiJson, $"{hash}  WinTask.exe\n", package);
            using var client = new HttpClient(handler);
            var coordinator = new WindowsUpdateCoordinator(RepoUrl, client, updateDir);
            UpdateCheckResult check = await coordinator.CheckForUpdatesAsync("0.1.0");
            await Assert.That(check.HasUpdate).IsTrue();
            int lastProgress = -1;
            var progress = new InlineProgress(value => lastProgress = value);
            Result<PreparedUpdate> prepared = await coordinator.DownloadUpdateAsync(check.Release!, progress);
            await Assert.That(prepared.IsSuccess).IsTrue().Because(prepared.Error?.Message ?? "download failed");
            await Assert.That(File.Exists(prepared.Value.PackagePath)).IsTrue();
            await Assert.That(UpdateVerifier.VerifyFileHash(prepared.Value.PackagePath, hash)).IsTrue();
            await Assert.That(prepared.Value.IsSigned).IsFalse();
            await Assert.That(lastProgress).IsEqualTo(100);

            string devExeUrl = $"{RepoUrl}/releases/download/v0.3.0/WinTask.exe";
            string devSumsUrl = $"{RepoUrl}/releases/download/v0.3.0/SHA256SUMS.txt";
            string devApi = ReleaseJson("v0.3.0", devExeUrl, devSumsUrl, package.Length, "sha256:" + hash);
            UpdateCheckResult devAvailable = await CheckUpdateAsync(devApi, $"{hash}  WinTask.exe\n", package, "0.3.0-dev");
            await Assert.That(devAvailable.State).IsEqualTo(UpdateCheckState.UpdateAvailable).Because(devAvailable.Message);
            await Assert.That(devAvailable.NewVersion).IsEqualTo("0.3.0");
            UpdateCheckResult devCurrent = await CheckUpdateAsync(devApi, $"{hash}  WinTask.exe\n", package, "0.3.0");
            await Assert.That(devCurrent.State).IsEqualTo(UpdateCheckState.UpToDate);

            string wrongHash = new('0', 64);
            string badApi = ReleaseJson("v0.2.0", exeUrl, sumsUrl, package.Length, "sha256:" + wrongHash);
            using var badHandler = new GitHubStubHandler(badApi, $"{wrongHash}  WinTask.exe\n", package);
            using var badClient = new HttpClient(badHandler);
            var badCoordinator = new WindowsUpdateCoordinator(RepoUrl, badClient, updateDir2);
            UpdateCheckResult badCheck = await badCoordinator.CheckForUpdatesAsync("0.1.0");
            await Assert.That(badCheck.HasUpdate).IsTrue();
            Result<PreparedUpdate> tampered = await badCoordinator.DownloadUpdateAsync(badCheck.Release!);
            await Assert.That(tampered.IsSuccess).IsFalse();
            await Assert.That(tampered.Error!.Stage).IsEqualTo("update-hash");
            await Assert.That(File.Exists(Path.Combine(updateDir2, "v0.2.0", "WinTask.exe"))).IsFalse();

            Result<PreparedUpdate> invalid = await coordinator.DownloadUpdateAsync(check.Release! with { DownloadUrl = "https://example.com/WinTask.exe" });
            await Assert.That(invalid.IsSuccess).IsFalse();
            await Assert.That(invalid.Error!.Code).IsEqualTo(WinTaskErrorCodes.InvalidArgument);
            Result<PreparedUpdate> versionMismatch = await coordinator.DownloadUpdateAsync(check.Release! with { Version = "0.3.0" });
            await Assert.That(versionMismatch.IsSuccess).IsFalse();
            Result<PreparedUpdate> tagMismatch = await coordinator.DownloadUpdateAsync(check.Release! with { Version = "0.3.0", TagName = "v0.3.0" });
            await Assert.That(tagMismatch.IsSuccess).IsFalse();
        }
        finally
        {
            if (Directory.Exists(updateDir)) Directory.Delete(updateDir, recursive: true);
            if (Directory.Exists(updateDir2)) Directory.Delete(updateDir2, recursive: true);
        }
    }

    [Test]
    public async Task Update_verifier_parses_versions_checksums_and_repository_urls()
    {
        await Assert.That(UpdateVerifier.TryParseStableVersion("0.1.0", out Version? parsedVersion)).IsTrue();
        await Assert.That(parsedVersion).IsEqualTo(new Version(0, 1, 0));
        await Assert.That(UpdateVerifier.TryParseStableVersion("v0.2.0+abc", out _)).IsTrue();
        await Assert.That(UpdateVerifier.TryParseStableVersion("0.2.0-beta.1", out _)).IsFalse();
        await Assert.That(UpdateVerifier.TryParseStableVersion("bad", out _)).IsFalse();
        await Assert.That(UpdateVerifier.TryParseCurrentVersion("0.3.0-dev", out Version? devVersion, out bool devPrerelease)).IsTrue();
        await Assert.That(devVersion).IsEqualTo(new Version(0, 3, 0));
        await Assert.That(devPrerelease).IsTrue();
        await Assert.That(UpdateVerifier.IsAllowedUpgrade("0.3.0-dev", "0.3.0")).IsTrue();
        await Assert.That(UpdateVerifier.IsAllowedUpgrade("0.3.0-dev", "0.2.9")).IsFalse();
        await Assert.That(UpdateVerifier.IsAllowedUpgrade("0.3.0", "0.3.0")).IsFalse();
        await Assert.That(UpdateVerifier.IsAllowedUpgrade("0.1.0", "0.2.0")).IsTrue();
        await Assert.That(UpdateVerifier.IsAllowedUpgrade("0.2.0", "0.2.0")).IsFalse();
        await Assert.That(UpdateVerifier.IsAllowedUpgrade("0.2.0", "0.1.0")).IsFalse();
        await Assert.That(UpdateVerifier.IsAllowedUpgrade("bad", "0.2.0")).IsFalse();

        string hash = new('a', 64);
        await Assert.That(WindowsUpdateCoordinator.TryParseSha256Sums($"{hash}  WinTask.exe\n", "WinTask.exe", out string parsedHash)).IsTrue();
        await Assert.That(parsedHash).IsEqualTo(hash);
        await Assert.That(WindowsUpdateCoordinator.TryParseSha256Sums($"{hash} *WinTask.exe\r\n", "WinTask.exe", out _)).IsTrue();
        await Assert.That(WindowsUpdateCoordinator.TryParseSha256Sums($"{hash}  WinTask.exe\n{hash}  WinTask.exe\n", "WinTask.exe", out _)).IsFalse();
        await Assert.That(WindowsUpdateCoordinator.TryParseSha256Sums($"{hash}  other.exe\n", "WinTask.exe", out _)).IsFalse();
        await Assert.That(WindowsUpdateCoordinator.TryParseSha256Sums("bad", "WinTask.exe", out _)).IsFalse();

        await Assert.That(WindowsUpdateCoordinator.TryParseRepositoryUrl(RepoUrl, out string owner, out string repo)).IsTrue();
        await Assert.That(owner).IsEqualTo("yuebo119");
        await Assert.That(repo).IsEqualTo("WinTask");
        await Assert.That(WindowsUpdateCoordinator.TryParseRepositoryUrl("https://github.com/yuebo119/WinTask.git/", out _, out _)).IsTrue();
        await Assert.That(WindowsUpdateCoordinator.TryParseRepositoryUrl("http://github.com/yuebo119/WinTask", out _, out _)).IsFalse();
        await Assert.That(WindowsUpdateCoordinator.TryParseRepositoryUrl("https://example.com/yuebo119/WinTask", out _, out _)).IsFalse();
        await Assert.That(WindowsUpdateCoordinator.TryParseRepositoryUrl("https://github.com/yuebo119/WinTask/extra", out _, out _)).IsFalse();
        await Assert.That(WindowsUpdateCoordinator.TryParseRepositoryUrl("https://github.com/yuebo119/WinTask?x=1", out _, out _)).IsFalse();
    }

    [Test]
    public async Task Single_instance_guard_is_primary_only_on_one_thread()
    {
        // 使用独立互斥锁名，避免测试时正在运行的 WinTask 实例干扰断言。
        string instanceName = $"Local\\WinTask.SingleInstance.Test.{Environment.ProcessId}.{Guid.NewGuid():N}";
        using SingleInstanceGuard primary = SingleInstanceGuard.Acquire(instanceName);
        await Assert.That(primary.IsPrimary).IsTrue();
        bool? secondaryPrimary = null;
        using var started = new ManualResetEventSlim(false);
        var thread = new Thread(() =>
        {
            using SingleInstanceGuard secondary = SingleInstanceGuard.Acquire(instanceName);
            secondaryPrimary = secondary.IsPrimary;
            started.Set();
        });
        thread.Start();
        await Assert.That(started.Wait(TimeSpan.FromSeconds(5))).IsTrue();
        await Assert.That(secondaryPrimary).IsFalse();
    }

    [Test]
    [NotInParallel("EtwSession")]
    public async Task Etw_network_source_degrades_honestly_without_elevation()
    {
        using var source = new EtwNetworkSource();
        Result<PerProcessNetworkBatch> result = await source.ReadAsync();
        if (!WindowsNative.IsProcessElevated())
        {
            await Assert.That(result.IsSuccess).IsFalse();
            await Assert.That(result.Error!.Code).IsEqualTo(WinTaskErrorCodes.AccessDenied);
            await Assert.That(result.Error.Message).Contains("管理员");
        }
        else if (result.IsSuccess)
        {
            await Assert.That(result.Value.Processes.Count).IsGreaterThanOrEqualTo(0);
        }
    }

    [Test]
    [NotInParallel("EtwSession")]
    public async Task Etw_network_source_collects_traffic_when_elevated()
    {
        if (!WindowsNative.IsProcessElevated())
        {
            return;
        }

        using var source = new EtwNetworkSource();
        Result<PerProcessNetworkBatch> start = await source.ReadAsync();
        await Assert.That(start.IsSuccess).IsTrue().Because($"start failed: {start.Error?.Code} {start.Error?.Stage} {start.Error?.Message}");

        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        using HttpResponseMessage response = await client.GetAsync(new Uri("https://api.nuget.org/v3/index.json"));
        response.EnsureSuccessStatusCode();

        uint self = (uint)Environment.ProcessId;
        bool captured = false;
        long totalBytesPerSecond = 0;
        for (int attempt = 0; attempt < 20 && !captured; attempt++)
        {
            await Task.Delay(250);
            Result<PerProcessNetworkBatch> sample = await source.ReadAsync();
            await Assert.That(sample.IsSuccess).IsTrue().Because($"sample failed: {sample.Error?.Code} {sample.Error?.Stage} {sample.Error?.Message}");
            bool selfCaptured = sample.Value.Processes.TryGetValue(self, out NetworkRateSample rate)
                && (rate.SendBytesPerSecond > 0 || rate.ReceiveBytesPerSecond > 0);
            totalBytesPerSecond = 0;
            foreach (KeyValuePair<uint, NetworkRateSample> pair in sample.Value.Processes)
            {
                totalBytesPerSecond += pair.Value.SendBytesPerSecond + pair.Value.ReceiveBytesPerSecond;
            }

            captured = selfCaptured || totalBytesPerSecond > 0;
        }

        await Assert.That(captured).IsTrue().Because($"ETW captured no traffic within 5 s (pid={self}, totalBps={totalBytesPerSecond})");
    }

    [Test]
    [NotInParallel]
    public async Task Tray_icon_host_creates_icon_and_hover_window()
    {
        bool iconCreated = false;
        bool hoverShown = false;
        bool hoverHidden = false;
        bool menuShown = false;
        bool menuWindowVisible = false;
        bool menuHidden = false;
        bool hoverLayoutMatched = false;
        bool menuLayoutMatched = false;
        bool menuCursorMatched = false;
        bool menuCursorReset = false;
        int invoked = 0;
        Exception? failure = null;
        var done = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            try
            {
                byte[] pixels = new byte[32 * 32 * 4];
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    pixels[i] = 34;
                    pixels[i + 1] = 197;
                    pixels[i + 2] = 94;
                    pixels[i + 3] = 255;
                }

                nint handle = WindowsTrayIcon.CreateIconHandle(pixels, 32, 32);
                iconCreated = handle != 0;
                if (handle != 0)
                {
                    WinTask.Windows.Interop.NativeMethods.DestroyIcon(handle);
                }

                using var tray = new WindowsTrayIcon
                {
                    HoverContentProvider = () => new TrayCard([
                    new TrayMetric("CPU", "12.5%", "内核 4.5% · 用户 8.0%", 0.125, "#3b82f6"),
                    new TrayMetric("内存", "50.0%", "已用 8.0 GB / 16.0 GB", 0.5, "#8b5cf6"),
                    new TrayMetric("进程", "324", "线程 1234 · 句柄 56789", null, "#10b981"),
                ]),
                    ThemeDarkProvider = () => false,
                };
                tray.SetMenu([new TrayMenuEntry("打开 WinTask", () => invoked++), TrayMenuEntry.Separator, new TrayMenuEntry("退出", () => invoked += 10, Danger: true)]);
                tray.ShowHoverForTest(new TrayCard([
                    new TrayMetric("CPU", "12.5%", "内核 4.5% · 用户 8.0%", 0.125, "#3b82f6"),
                    new TrayMetric("内存", "50.0%", "已用 8.0 GB / 16.0 GB", 0.5, "#8b5cf6"),
                    new TrayMetric("进程", "324", "线程 1234 · 句柄 56789", null, "#10b981"),
                ]));
                hoverShown = tray.HoverVisibleForTest;
                nint hoverWindow = WinTask.Windows.Interop.NativeMethods.FindWindowW("WinTaskTrayHostWindow", "WinTaskTrayHover");
                bool hoverWindowVisible = hoverWindow != 0 && WinTask.Windows.Interop.NativeMethods.IsWindowVisible(hoverWindow) != 0;
                if (hoverWindow != 0)
                {
                    double scale = WinTask.Windows.Interop.TrayNative.GetDpiForWindow(hoverWindow) / 96d;
                    WinTask.Windows.Interop.TrayNative.GetWindowRect(hoverWindow, out var hoverRect);
                    int hoverWidth = hoverRect.Right - hoverRect.Left;
                    int hoverHeight = hoverRect.Bottom - hoverRect.Top;
                    int expectedHoverHeight = ((int)Math.Round(14 * scale) * 2)
                        + (int)Math.Round(48 * scale)
                        + (int)Math.Round(48 * scale)
                        + (int)Math.Round(38 * scale);
                    hoverLayoutMatched = hoverHeight == expectedHoverHeight
                        && hoverWidth >= (int)Math.Round(260 * scale)
                        && hoverWidth <= (int)Math.Round(360 * scale);
                }

                Console.WriteLine($"hoverWindow=0x{hoverWindow:X} visible={hoverWindowVisible}");
                tray.HideHoverForTest();
                hoverHidden = !tray.HoverVisibleForTest;

                tray.ShowMenuForTest();
                menuShown = tray.MenuVisibleForTest;
                nint menuWindow = WinTask.Windows.Interop.NativeMethods.FindWindowW("WinTaskTrayHostWindow", "WinTaskTrayMenu");
                menuWindowVisible = menuWindow != 0 && WinTask.Windows.Interop.NativeMethods.IsWindowVisible(menuWindow) != 0;
                if (menuWindow != 0)
                {
                    double scale = WinTask.Windows.Interop.TrayNative.GetDpiForWindow(menuWindow) / 96d;
                    WinTask.Windows.Interop.TrayNative.GetWindowRect(menuWindow, out var menuRect);
                    int menuWidth = menuRect.Right - menuRect.Left;
                    int menuHeight = menuRect.Bottom - menuRect.Top;
                    int expectedMenuHeight = ((int)Math.Round(8 * scale) * 2)
                        + (int)Math.Round(34 * scale)
                        + (int)Math.Round(9 * scale)
                        + (int)Math.Round(34 * scale);
                    menuLayoutMatched = menuHeight == expectedMenuHeight
                        && menuWidth >= (int)Math.Round(160 * scale)
                        && menuWidth <= (int)Math.Round(320 * scale);
                    int padding = (int)Math.Round(8 * scale);
                    int itemHeight = (int)Math.Round(34 * scale);
                    int separatorHeight = (int)Math.Round(9 * scale);
                    int itemX = Math.Max(padding + 1, menuWidth / 2);
                    int itemY = padding + (itemHeight / 2);
                    int separatorY = padding + itemHeight + (separatorHeight / 2);
                    int marginX = padding > 0 ? padding - 1 : 0;
                    nint handCursor = WinTask.Windows.Interop.NativeMethods.LoadCursorW(0, (nint)32649);
                    nint arrowCursor = WinTask.Windows.Interop.NativeMethods.LoadCursorW(0, (nint)32512);
                    nint itemCursor = tray.MenuCursorAtForTest(itemX, itemY);
                    nint separatorCursor = tray.MenuCursorAtForTest(itemX, separatorY);
                    nint marginCursor = tray.MenuCursorAtForTest(marginX, itemY);
                    menuCursorMatched = itemCursor != 0
                        && itemCursor == handCursor
                        && separatorCursor == arrowCursor
                        && marginCursor == arrowCursor;
                }

                tray.ClickMenuForTest(0);
                menuHidden = !tray.MenuVisibleForTest;
                menuCursorReset = WinTask.Windows.Interop.TrayNative.GetCursor()
                    == WinTask.Windows.Interop.NativeMethods.LoadCursorW(0, (nint)32512);
                tray.ShowMenuForTest();
                tray.ClickMenuForTest(2);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                done.Set();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await Assert.That(done.Wait(TimeSpan.FromSeconds(5))).IsTrue();
        await Assert.That(failure).IsNull();
        await Assert.That(iconCreated).IsTrue();
        await Assert.That(hoverShown).IsTrue();
        await Assert.That(hoverHidden).IsTrue();
        await Assert.That(menuShown).IsTrue();
        await Assert.That(menuWindowVisible).IsTrue();
        await Assert.That(menuHidden).IsTrue();
        await Assert.That(hoverLayoutMatched).IsTrue().Because("hover card must show only CPU/memory/processes rows without title/status/hint chrome");
        await Assert.That(menuLayoutMatched).IsTrue().Because("tray context menu must omit the header icon/title row");
        await Assert.That(menuCursorMatched).IsTrue().Because("hovering a tray menu item must show the hand cursor while separators and margins keep the arrow");
        await Assert.That(menuCursorReset).IsTrue().Because("closing the tray menu must restore the arrow cursor");
        await Assert.That(invoked).IsEqualTo(11);
    }

    [Test]
    [NotInParallel]
    public async Task Monitor_overlay_creates_desktop_and_taskbar_windows()
    {
        bool desktopVisible = false;
        bool desktopHidden = false;
        bool taskbarVisible = false;
        Exception? failure = null;
        var done = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            try
            {
                var model = new WinTask.Windows.MonitorOverlayModel("桌面监控", "CPU", "内存", 42d, 63d, 70, 90, Dark: false);
                using var desktop = new WinTask.Windows.WindowsMonitorOverlay(WinTask.Windows.MonitorOverlayKind.Desktop);
                desktop.UpdateForTest(model);
                desktopVisible = desktop.IsVisibleForTest
                    && WinTask.Windows.Interop.NativeMethods.FindWindowW("WinTaskMonitorOverlayWindow", "WinTaskDesktopMonitor") is var dw && dw != 0
                    && WinTask.Windows.Interop.NativeMethods.IsWindowVisible(dw) != 0;
                desktop.HideForTest();
                desktopHidden = !desktop.IsVisibleForTest;

                using var taskbar = new WinTask.Windows.WindowsMonitorOverlay(WinTask.Windows.MonitorOverlayKind.Taskbar);
                taskbar.UpdateForTest(model);
                taskbarVisible = taskbar.IsVisibleForTest
                    && WinTask.Windows.Interop.NativeMethods.FindWindowW("WinTaskMonitorOverlayWindow", "WinTaskTaskbarMonitor") is var tw && tw != 0
                    && WinTask.Windows.Interop.NativeMethods.IsWindowVisible(tw) != 0;
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                done.Set();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await Assert.That(done.Wait(TimeSpan.FromSeconds(5))).IsTrue();
        await Assert.That(failure).IsNull();
        await Assert.That(desktopVisible).IsTrue();
        await Assert.That(desktopHidden).IsTrue();
        await Assert.That(taskbarVisible).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task Borderless_window_handles_syscommand_minimize_and_restore()
    {
        bool minimized = false;
        bool restored = false;
        Exception? failure = null;
        var done = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            try
            {
                nint hwnd = WinTask.Windows.Interop.TrayNative.CreateWindowExW(
                    0,
                    "STATIC",
                    "WinTaskTaskbarBehaviorTest",
                    0x96000000,
                    0,
                    0,
                    200,
                    120,
                    0,
                    0,
                    0,
                    0);
                if (hwnd == 0)
                {
                    throw new InvalidOperationException("test window creation failed");
                }

                try
                {
                    WinTask.Windows.WindowsWindowBehavior.Apply(hwnd);
                    long toggleStyle = (long)WinTask.Windows.Interop.NativeMethods.GetWindowLongPtrW(hwnd, -16);
                    if ((toggleStyle & 0x000B0000L) != 0x000B0000L)
                    {
                        throw new InvalidOperationException($"taskbar toggle styles missing: 0x{toggleStyle:X8}");
                    }

                    WinTask.Windows.Interop.TrayNative.ShowWindow(hwnd, 5);
                    var stopwatch = System.Diagnostics.Stopwatch.StartNew();
                    while (stopwatch.ElapsedMilliseconds < 1500)
                    {
                        while (PeekMessage(out TestMessage message, 0, 0, 0, 1) != 0)
                        {
                            TranslateMessage(ref message);
                            DispatchMessage(ref message);
                        }

                        Thread.Sleep(5);
                    }

                    WinTask.Windows.Interop.TrayNative.PostMessageW(hwnd, 0x0112, 0xF020, 0);
                    stopwatch.Restart();
                    while (stopwatch.ElapsedMilliseconds < 1500 && !minimized)
                    {
                        while (PeekMessage(out TestMessage message, 0, 0, 0, 1) != 0)
                        {
                            TranslateMessage(ref message);
                            DispatchMessage(ref message);
                        }

                        minimized = WinTask.Windows.Interop.NativeMethods.IsIconic(hwnd) != 0;
                        Thread.Sleep(5);
                    }

                    WinTask.Windows.Interop.TrayNative.PostMessageW(hwnd, 0x0112, 0xF120, 0);
                    stopwatch.Restart();
                    while (stopwatch.ElapsedMilliseconds < 1500 && !restored)
                    {
                        while (PeekMessage(out TestMessage message, 0, 0, 0, 1) != 0)
                        {
                            TranslateMessage(ref message);
                            DispatchMessage(ref message);
                        }

                        restored = WinTask.Windows.Interop.NativeMethods.IsIconic(hwnd) == 0;
                        Thread.Sleep(5);
                    }
                }
                finally
                {
                    WinTask.Windows.Interop.TrayNative.DestroyWindow(hwnd);
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                done.Set();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await Assert.That(done.Wait(TimeSpan.FromSeconds(6))).IsTrue();
        await Assert.That(failure).IsNull();
        await Assert.That(minimized).IsTrue();
        await Assert.That(restored).IsTrue();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TestMessage
    {
        public nint Hwnd;
        public uint Message;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public int PointX;
        public int PointY;
    }

    [DllImport("user32.dll", EntryPoint = "PeekMessageW")]
    private static extern int PeekMessage(out TestMessage message, nint window, uint min, uint max, uint remove);

    [DllImport("user32.dll", EntryPoint = "TranslateMessage")]
    private static extern int TranslateMessage(ref TestMessage message);

    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
    private static extern nint DispatchMessage(ref TestMessage message);

    [Test]
    [NotInParallel]
    public async Task Tray_icon_callback_message_shows_hover_through_message_loop()
    {
        bool posted = false;
        bool visibleDuringShow = false;
        bool hiddenAfterLeave = false;
        Exception? failure = null;
        var done = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            try
            {
                using var tray = new WindowsTrayIcon
                {
                    HoverContentProvider = () => new TrayCard([new TrayMetric("CPU", "1.0%", null, 0.01, "#3b82f6")]),
                };
                posted = WinTask.Windows.Interop.TrayNative.PostMessageW(
                    tray.WindowHandleForTest,
                    WindowsTrayIcon.CallbackMessageForTest,
                    0,
                    0x0200) != 0;
                var stopwatch = System.Diagnostics.Stopwatch.StartNew();
                while (stopwatch.ElapsedMilliseconds < 1500)
                {
                    while (PeekMessage(out TestMessage message, 0, 0, 0, 1) != 0)
                    {
                        TranslateMessage(ref message);
                        DispatchMessage(ref message);
                    }

                    if (!visibleDuringShow)
                    {
                        nint hoverWindow = WinTask.Windows.Interop.NativeMethods.FindWindowW("WinTaskTrayHostWindow", "WinTaskTrayHover");
                        if (hoverWindow != 0 && WinTask.Windows.Interop.NativeMethods.IsWindowVisible(hoverWindow) != 0)
                        {
                            visibleDuringShow = tray.HoverVisibleForTest;
                        }
                    }

                    Thread.Sleep(5);
                }

                hiddenAfterLeave = !tray.HoverVisibleForTest;
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                done.Set();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await Assert.That(done.Wait(TimeSpan.FromSeconds(5))).IsTrue();
        await Assert.That(failure).IsNull();
        await Assert.That(posted).IsTrue();
        await Assert.That(visibleDuringShow).IsTrue();
        await Assert.That(hiddenAfterLeave).IsTrue();
    }

    private const string RepoUrl = "https://github.com/yuebo119/WinTask";
    private const string ApiUrl = "https://api.github.com/repos/yuebo119/WinTask/releases/latest";

    private static string ReleaseJson(string tag, string exeUrl, string sumsUrl, long size, string? digest = null, bool prerelease = false, bool draft = false, string body = "Bug fixes")
    {
        string digestJson = digest is null ? "null" : JsonSerializer.Serialize(digest);
        string bodyJson = JsonSerializer.Serialize(body);
        return $$"""
            {
              "tag_name": "{{tag}}",
              "html_url": "{{RepoUrl}}/releases/tag/{{tag}}",
              "body": {{bodyJson}},
              "draft": {{(draft ? "true" : "false")}},
              "prerelease": {{(prerelease ? "true" : "false")}},
              "assets": [
                { "name": "WinTask.exe", "browser_download_url": "{{exeUrl}}", "size": {{size}}, "digest": {{digestJson}} },
                { "name": "SHA256SUMS.txt", "browser_download_url": "{{sumsUrl}}", "size": 64 }
              ]
            }
            """;
    }

    private static async Task<UpdateCheckResult> CheckUpdateAsync(string apiJson, string checksumsText, byte[] package, string currentVersion = "0.1.0")
    {
        using var handler = new GitHubStubHandler(apiJson, checksumsText, package);
        using var client = new HttpClient(handler);
        var coordinator = new WindowsUpdateCoordinator(RepoUrl, client, Path.Combine(Path.GetTempPath(), "WinTaskUpdateTest-" + Guid.NewGuid().ToString("N")));
        return await coordinator.CheckForUpdatesAsync(currentVersion);
    }

    private sealed class InlineProgress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    private sealed class GitHubStubHandler(string apiJson, string checksumsText, byte[] package) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uri uri = request.RequestUri!;
            if (uri.AbsoluteUri == ApiUrl)
            {
                return Task.FromResult(OkText(apiJson));
            }

            if (uri.AbsolutePath.EndsWith("/SHA256SUMS.txt", StringComparison.Ordinal))
            {
                return Task.FromResult(OkText(checksumsText));
            }

            if (uri.AbsolutePath.EndsWith("/WinTask.exe", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(package) });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage OkText(string text) =>
            new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "text/plain") };
    }
}
