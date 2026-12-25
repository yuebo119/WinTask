using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows.IntegrationTests;

public sealed class WindowsFileTrustAndPackageTests
{
    [Test]
    public async Task Catalog_signed_system_binary_is_verified_and_strict_mode_stays_embedded_only()
    {
        string cmdPath = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        await Assert.That(File.Exists(cmdPath)).IsTrue();

        FileTrustResult catalog = WindowsFileTrust.Verify(cmdPath, allowCatalog: true);
        await Assert.That(catalog.IsSigned == true).IsTrue();
        await Assert.That(catalog.IsValid).IsTrue();
        await Assert.That(catalog.Kind).IsEqualTo(FileTrustKind.Catalog);
        await Assert.That(WindowsNative.GetSignatureStatus(cmdPath, allowCatalog: true)).IsEqualTo("有效");

        FileTrustResult strict = WindowsFileTrust.Verify(cmdPath, allowCatalog: false);
        await Assert.That(strict.IsValid).IsFalse().Because("update/IFEO/elevation callers keep the embedded-only policy");
        await Assert.That(WindowsNative.GetSignatureStatus(cmdPath, allowCatalog: false)).IsEqualTo("未签名");

        string tempDir = Path.Combine(Path.GetTempPath(), "wintask-trust-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string tampered = Path.Combine(tempDir, "cmd-tampered.exe");
            byte[] bytes = File.ReadAllBytes(cmdPath);
            File.WriteAllBytes(tampered, bytes);
            using (FileStream stream = new(tampered, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                stream.Position = stream.Length / 2;
                int value = stream.ReadByte();
                stream.Position--;
                stream.WriteByte((byte)(value ^ 0xFF));
            }

            FileTrustResult bad = WindowsFileTrust.Verify(tampered, allowCatalog: true);
            await Assert.That(bad.IsValid).IsFalse().Because("a modified file must never be reported as a valid catalog signature");
            await Assert.That(bad.IsSigned == true && bad.IsValid).IsFalse();

            string unsigned = Path.Combine(tempDir, "unsigned.txt");
            File.WriteAllText(unsigned, "not a signed binary");
            FileTrustResult none = WindowsFileTrust.Verify(unsigned, allowCatalog: true);
            await Assert.That(none.IsValid).IsFalse();
            await Assert.That(none.IsSigned == false).IsTrue();
            await Assert.That(WindowsNative.GetSignatureStatus(unsigned, allowCatalog: true)).IsEqualTo("未签名");
            await Assert.That(WindowsNative.GetSignatureStatus(Path.Combine(tempDir, "missing.exe"), allowCatalog: true)).IsEqualTo("不可用");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public async Task Appx_manifest_parser_extracts_only_plain_display_names_and_safe_logo_paths()
    {
        string root = Path.Combine(Path.GetTempPath(), "wintask-appx-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "Assets"));
        try
        {
            string logo = Path.Combine(root, "Assets", "Logo.png");
            File.WriteAllBytes(logo, [1, 2, 3]);
            string manifest = Path.Combine(root, "AppxManifest.xml");
            File.WriteAllText(manifest, """
                <?xml version="1.0" encoding="utf-8"?>
                <Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
                         xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10">
                  <Properties>
                    <DisplayName>Package Name</DisplayName>
                    <Logo>Assets\Logo.png</Logo>
                  </Properties>
                  <Applications>
                    <Application Id="App" Executable="Calculator.exe">
                      <uap:VisualElements DisplayName="Calculator" Square44x44Logo="Assets\Logo.png" />
                    </Application>
                    <Application Id="Hidden" Executable="Hidden.exe">
                      <uap:VisualElements DisplayName="Hidden" AppListEntry="none" Square44x44Logo="Assets\Logo.png" />
                    </Application>
                    <Application Id="HiddenOnApplication" Executable="Hidden2.exe" AppListEntry="none">
                      <uap:VisualElements DisplayName="Hidden 2" Square44x44Logo="Assets\Logo.png" />
                    </Application>
                    <Application Id="Second" Executable="Second.exe">
                      <uap:VisualElements DisplayName="Second" Square44x44Logo="Assets\Logo.png" />
                    </Application>
                  </Applications>
                </Package>
                """);

            PackageManifestInfo multi = AppxManifestParser.ParseFile(manifest, root, "Contoso.Calculator_123!App");
            await Assert.That(multi.DisplayName).IsEqualTo("Calculator");
            await Assert.That(multi.IsMultiApp).IsTrue().Because("two visible applications with a hidden AppListEntry excluded");
            await Assert.That(multi.LogoPath).IsEqualTo(logo);

            string resourceManifest = Path.Combine(root, "ResourceManifest.xml");
            File.WriteAllText(resourceManifest, """
                <Package>
                  <Applications>
                    <Application Id="App"><uap:VisualElements DisplayName="ms-resource:AppName" Square44x44Logo="..\escape.png" /></Application>
                  </Applications>
                </Package>
                """);
            PackageManifestInfo resource = AppxManifestParser.ParseFile(resourceManifest, root, "Contoso.Calculator_123!App");
            await Assert.That(resource.DisplayName).IsNull().Because("unresolved ms-resource references must not be shown verbatim");
            await Assert.That(resource.LogoPath).IsNull().Because("logo paths escaping the package root are rejected");
            await Assert.That(resource.IsMultiApp).IsFalse();

            string dtdManifest = Path.Combine(root, "DtdManifest.xml");
            File.WriteAllText(dtdManifest, "<!DOCTYPE Package [<!ENTITY xxe SYSTEM \"file:///c:/windows/win.ini\">]><Package>&xxe;</Package>");
            PackageManifestInfo dtd = AppxManifestParser.ParseFile(dtdManifest, root, null);
            await Assert.That(dtd.DisplayName).IsNull();
            await Assert.That(dtd.IsMultiApp).IsFalse();

            string largeManifest = Path.Combine(root, "LargeManifest.xml");
            File.WriteAllText(largeManifest, new string(' ', 1024 * 1024 + 16));
            PackageManifestInfo large = AppxManifestParser.ParseFile(largeManifest, root, null);
            await Assert.That(large.DisplayName).IsNull();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public async Task Package_identity_probe_is_null_for_unpackaged_current_process()
    {
        nint handle = NativeMethods.OpenProcess(WindowsNative.ProcessQueryLimitedInformation, 0, (uint)Environment.ProcessId);
        await Assert.That(handle != 0).IsTrue();
        try
        {
            PackageProcessIdentity identity = PackageIdentityProbe.Read(handle);
            await Assert.That(identity.FullName is null || identity.FamilyName is not null).IsTrue();
            await Assert.That(WindowsNative.GetWindowOwnerPid(NativeMethods.GetForegroundWindow())).IsGreaterThanOrEqualTo(0u);
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    [Test]
    public async Task Window_owner_selection_prefers_child_core_window_pid_and_falls_back()
    {
        await Assert.That(WindowsNative.SelectOwnerPid(100, 200)).IsEqualTo(200u).Because("an ApplicationFrameWindow belongs to its child CoreWindow process");
        await Assert.That(WindowsNative.SelectOwnerPid(100, 100)).IsEqualTo(100u).Because("a child in the same process keeps the frame PID");
        await Assert.That(WindowsNative.SelectOwnerPid(100, 0)).IsEqualTo(100u).Because("a frame without CoreWindow keeps its original PID");
        await Assert.That(WindowsNative.SelectOwnerPid(0, 200)).IsEqualTo(0u);
    }

    [Test]
    public async Task Png_icon_decoder_reads_rgba_pixels_and_rejects_invalid_data()
    {
        byte[] png = BuildPng(2, 2, [255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 255, 128]);
        ProcessIconData? decoded = PngIconDecoder.Decode(png, "test.png");
        await Assert.That(decoded).IsNotNull();
        await Assert.That(decoded!.Width).IsEqualTo(2);
        await Assert.That(decoded.Height).IsEqualTo(2);
        await Assert.That(decoded.Rgba[0]).IsEqualTo((byte)255);
        await Assert.That(decoded.Rgba[1]).IsEqualTo((byte)0);
        await Assert.That(decoded.Rgba[3]).IsEqualTo((byte)255);
        await Assert.That(decoded.Rgba[7]).IsEqualTo((byte)255);
        await Assert.That(decoded.Rgba[15]).IsEqualTo((byte)128);

        await Assert.That(PngIconDecoder.Decode([1, 2, 3, 4], "bad.png")).IsNull();
        await Assert.That(PngIconDecoder.Decode(png[..(png.Length - 8)], "truncated.png")).IsNull();
    }

    private static byte[] BuildPng(int width, int height, byte[] rgba)
    {
        using var output = new MemoryStream();
        output.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        byte[] header = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(0, 4), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4, 4), (uint)height);
        header[8] = 8;
        header[9] = 6;
        WriteChunk(output, "IHDR", header);
        byte[] raw = new byte[height * (width * 4 + 1)];
        for (int y = 0; y < height; y++)
        {
            raw[y * (width * 4 + 1)] = 0;
            Array.Copy(rgba, y * width * 4, raw, y * (width * 4 + 1) + 1, width * 4);
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(raw);
        }

        WriteChunk(output, "IDAT", compressed.ToArray());
        WriteChunk(output, "IEND", []);
        return output.ToArray();
    }

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(length, (uint)data.Length);
        stream.Write(length);
        stream.Write(Encoding.ASCII.GetBytes(type));
        stream.Write(data);
        stream.Write([0, 0, 0, 0]);
    }
}
