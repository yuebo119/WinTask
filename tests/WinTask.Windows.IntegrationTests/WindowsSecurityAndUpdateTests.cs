using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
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
    public async Task Update_manifest_requires_valid_ecdsa_p256_signature_https_and_no_downgrade()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string pem = key.ExportSubjectPublicKeyInfoPem();
        var keys = new Dictionary<string, string> { ["stable-2026"] = pem };
        UpdateManifest manifest = CreateSignedManifest(key, "0.2.0", "https://example.com/WinTask.exe", new string('a', 64), "0.1.0", "stable-2026");

        UpdateVerification valid = UpdateManifestVerifier.VerifySignature(manifest, keys);
        await Assert.That(valid.IsValid).IsTrue();

        UpdateManifest tampered = Clone(manifest);
        tampered.Version = "9.9.9";
        await Assert.That(UpdateManifestVerifier.VerifySignature(tampered, keys).IsValid).IsFalse();

        UpdateManifest wrongKey = Clone(manifest);
        wrongKey.KeyId = "other-key";
        await Assert.That(UpdateManifestVerifier.VerifySignature(wrongKey, keys).IsValid).IsFalse();

        await Assert.That(UpdateManifestVerifier.VerifySignature(manifest, keys, new HashSet<string> { "stable-2026" }).IsValid).IsFalse();

        UpdateManifest http = CreateSignedManifest(key, "0.2.0", "http://example.com/WinTask.exe", new string('a', 64), "0.1.0", "stable-2026");
        await Assert.That(UpdateManifestVerifier.VerifySignature(http, keys).IsValid).IsFalse();

        UpdateManifest badHash = CreateSignedManifest(key, "0.2.0", "https://example.com/WinTask.exe", "not-a-hash", "0.1.0", "stable-2026");
        await Assert.That(UpdateManifestVerifier.VerifySignature(badHash, keys).IsValid).IsFalse();

        UpdateManifest badSchema = CreateSignedManifest(key, "0.2.0", "https://example.com/WinTask.exe", new string('a', 64), "0.1.0", "stable-2026");
        badSchema.SchemaVersion = 2;
        await Assert.That(UpdateManifestVerifier.VerifySignature(badSchema, keys).IsValid).IsFalse();

        await Assert.That(UpdateManifestVerifier.IsAllowedUpgrade("0.1.0", "0.2.0", "0.1.0")).IsTrue();
        await Assert.That(UpdateManifestVerifier.IsAllowedUpgrade("0.1.0", "0.2.0", "0.2.0")).IsFalse();
        await Assert.That(UpdateManifestVerifier.IsAllowedUpgrade("0.2.0", "0.2.0", "0.1.0")).IsFalse();
        await Assert.That(UpdateManifestVerifier.IsAllowedUpgrade("0.2.0", "0.1.0", "0.1.0")).IsFalse();
        await Assert.That(UpdateManifestVerifier.IsAllowedUpgrade("0.2.0", "v0.3.0-beta.1", "0.1.0")).IsTrue();
        await Assert.That(UpdateManifestVerifier.IsAllowedUpgrade("bad", "0.3.0", null)).IsFalse();

        byte[] payload = Encoding.UTF8.GetBytes(UpdateManifestVerifier.CanonicalPayload(manifest));
        await Assert.That(UpdateManifestVerifier.ComputeSha256Hex(payload)).Length().IsEqualTo(64);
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
            string hash = UpdateManifestVerifier.ComputeSha256Hex(next);

            await Assert.That(UpdateManifestVerifier.VerifyFileHash(next, hash)).IsTrue();
            await Assert.That(UpdateManifestVerifier.VerifyFileHash(next, new string('0', 64))).IsFalse();
            await Assert.That(UpdateManifestVerifier.VerifyFileHash(next, null)).IsFalse();

            Result<bool> applied = UpdateInstaller.Apply(next, current);
            await Assert.That(applied.IsSuccess).IsTrue();
            await Assert.That(await File.ReadAllTextAsync(current)).IsEqualTo("new-version");
            await Assert.That(File.Exists(current + ".old")).IsTrue();
            await Assert.That(await File.ReadAllTextAsync(current + ".old")).IsEqualTo("old-version");

            Result<bool> rolledBack = UpdateInstaller.Rollback(current);
            await Assert.That(rolledBack.IsSuccess).IsTrue();
            await Assert.That(await File.ReadAllTextAsync(current)).IsEqualTo("old-version");
            await Assert.That(UpdateInstaller.Rollback(current).IsSuccess).IsFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task Update_service_rejects_non_https_and_tampered_hash_without_authenticode_faking()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var keys = new Dictionary<string, string> { ["k1"] = key.ExportSubjectPublicKeyInfoPem() };
        var service = new UpdateService();

        Result<VerifiedUpdate> insecure = await service.CheckAsync(new Uri("http://example.com/manifest.json"), "0.1.0", keys);
        await Assert.That(insecure.IsSuccess).IsFalse();
        await Assert.That(insecure.Error!.Code).IsEqualTo(WinTaskErrorCodes.InvalidArgument);

        byte[] package = Encoding.UTF8.GetBytes("package-binary");
        UpdateManifest manifest = CreateSignedManifest(key, "0.2.0", "https://example.com/WinTask.exe", UpdateManifestVerifier.ComputeSha256Hex(package), "0.1.0", "k1");
        byte[] manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, UpdateJsonContext.Default.UpdateManifest);
        using var handler = new StubHandler(manifestBytes, package);
        using var client = new HttpClient(handler);
        var online = new UpdateService(client);

        // Matching hash still must pass the Authenticode check; the unsigned test package is rejected.
        Result<VerifiedUpdate> unsigned = await online.CheckAsync(new Uri("https://example.com/manifest.json"), "0.1.0", keys);
        await Assert.That(unsigned.IsSuccess).IsFalse();
        await Assert.That(unsigned.Error!.Stage).IsEqualTo("update-signature");

        // A tampered package fails at the SHA-256 step.
        UpdateManifest hashMismatch = CreateSignedManifest(key, "0.2.0", "https://example.com/WinTask.exe", new string('b', 64), "0.1.0", "k1");
        byte[] wrongHashManifest = JsonSerializer.SerializeToUtf8Bytes(hashMismatch, UpdateJsonContext.Default.UpdateManifest);
        using var handler2 = new StubHandler(wrongHashManifest, package);
        using var client2 = new HttpClient(handler2);
        var online2 = new UpdateService(client2);
        Result<VerifiedUpdate> hashFail = await online2.CheckAsync(new Uri("https://example.com/manifest.json"), "0.1.0", keys);
        await Assert.That(hashFail.IsSuccess).IsFalse();
        await Assert.That(hashFail.Error!.Stage).IsEqualTo("update-hash");
    }

    [Test]
    public async Task Single_instance_guard_is_primary_only_on_one_thread()
    {
        using SingleInstanceGuard primary = SingleInstanceGuard.Acquire();
        await Assert.That(primary.IsPrimary).IsTrue();
        bool? secondaryPrimary = null;
        using var started = new ManualResetEventSlim(false);
        var thread = new Thread(() =>
        {
            using SingleInstanceGuard secondary = SingleInstanceGuard.Acquire();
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
    public async Task Update_channel_config_parses_embedded_json_and_fails_closed()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string pem = key.ExportSubjectPublicKeyInfoPem();
        var file = new UpdateChannelFile
        {
            ManifestUrl = "https://updates.example.com/wintask/update-manifest.json",
            KeyId = "stable-2026",
            PublicKeyPem = pem,
            RevokedKeyIds = ["old-key"],
        };
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(file, UpdateChannelJsonContext.Default.UpdateChannelFile);
        UpdateChannelSettings parsed = UpdateChannelConfig.Parse(json);
        await Assert.That(parsed.ManifestUri).IsEqualTo(new Uri("https://updates.example.com/wintask/update-manifest.json"));
        await Assert.That(parsed.PublicKeys.TryGetValue("stable-2026", out string? configuredPem)).IsTrue();
        await Assert.That(configuredPem).IsEqualTo(pem);
        await Assert.That(parsed.RevokedKeyIds.Contains("old-key")).IsTrue();

        var insecure = new UpdateChannelFile
        {
            ManifestUrl = "http://updates.example.com/manifest.json",
            KeyId = "k",
            PublicKeyPem = pem,
        };
        UpdateChannelSettings insecureParsed = UpdateChannelConfig.Parse(JsonSerializer.SerializeToUtf8Bytes(insecure, UpdateChannelJsonContext.Default.UpdateChannelFile));
        await Assert.That(insecureParsed.ManifestUri).IsNull();
        await Assert.That(insecureParsed.PublicKeys.Count).IsEqualTo(0);

        var missingKey = new UpdateChannelFile
        {
            ManifestUrl = "https://updates.example.com/manifest.json",
            KeyId = "k",
        };
        await Assert.That(UpdateChannelConfig.Parse(JsonSerializer.SerializeToUtf8Bytes(missingKey, UpdateChannelJsonContext.Default.UpdateChannelFile)).PublicKeys.Count).IsEqualTo(0);
        await Assert.That(UpdateChannelConfig.Parse("not json"u8.ToArray()).PublicKeys.Count).IsEqualTo(0);

        var coordinator = new WindowsUpdateCoordinator();
        UpdateCheckResult result = await coordinator.CheckForUpdatesAsync("0.1.0");
        await Assert.That(result.HasUpdate).IsFalse();
        await Assert.That(result.Message).Contains("未配置");
    }

    [Test]
    public async Task Tray_icon_host_creates_icon_and_hover_window()
    {
        bool iconCreated = false;
        bool hoverShown = false;
        bool hoverHidden = false;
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
                    HoverContentProvider = () => new TrayHoverCard("WinTask", ["CPU 12.5%", "内存 50.0% · 进程 324"]),
                    ThemeDarkProvider = () => false,
                };
                tray.SetMenu([new TrayMenuEntry("打开 WinTask", () => { }), TrayMenuEntry.Separator, new TrayMenuEntry("退出", () => { })]);
                tray.ShowHoverForTest(new TrayHoverCard("WinTask", ["CPU 12.5%"]));
                hoverShown = tray.HoverVisibleForTest;
                nint hoverWindow = WinTask.Windows.Interop.NativeMethods.FindWindowW("WinTaskTrayHostWindow", "WinTaskTrayHover");
                bool hoverWindowVisible = hoverWindow != 0 && WinTask.Windows.Interop.NativeMethods.IsWindowVisible(hoverWindow) != 0;
                Console.WriteLine($"hoverWindow=0x{hoverWindow:X} visible={hoverWindowVisible}");
                tray.HideHoverForTest();
                hoverHidden = !tray.HoverVisibleForTest;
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
                    HoverContentProvider = () => new TrayHoverCard("WinTask", ["CPU 1%"]),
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

    private static UpdateManifest CreateSignedManifest(ECDsa key, string version, string url, string sha256, string minVersion, string keyId)
    {
        var manifest = new UpdateManifest
        {
            SchemaVersion = 1,
            Version = version,
            Url = url,
            Sha256 = sha256,
            MinVersion = minVersion,
            SignedAt = "2026-12-21T00:00:00Z",
            KeyId = keyId,
        };
        byte[] payload = Encoding.UTF8.GetBytes(UpdateManifestVerifier.CanonicalPayload(manifest));
        byte[] signature = key.SignData(payload, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        manifest.Signature = Convert.ToBase64String(signature);
        return manifest;
    }

    private static UpdateManifest Clone(UpdateManifest manifest) => new()
    {
        SchemaVersion = manifest.SchemaVersion,
        Version = manifest.Version,
        Url = manifest.Url,
        Sha256 = manifest.Sha256,
        MinVersion = manifest.MinVersion,
        SignedAt = manifest.SignedAt,
        KeyId = manifest.KeyId,
        Signature = manifest.Signature,
    };

    private sealed class StubHandler(byte[] manifest, byte[] package) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (path.EndsWith("manifest.json", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(manifest) });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(package) });
        }
    }
}
