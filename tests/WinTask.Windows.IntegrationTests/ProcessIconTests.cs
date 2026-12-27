using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Windows.IntegrationTests;

public sealed class ProcessIconTests
{
    [Test]
    public async Task Process_icon_source_extracts_caches_and_falls_back_when_unavailable()
    {
        string exe = Path.Combine(Environment.SystemDirectory, "notepad.exe");
        await Assert.That(File.Exists(exe)).IsTrue();
        var source = new WindowsProcessIconSource();

        Result<ProcessIconData?> first = await source.ResolveAsync(new ProcessKey(0, 0), "test", exe);
        await Assert.That(first.IsSuccess).IsTrue();
        await Assert.That(first.Value).IsNotNull();
        ProcessIconData icon = first.Value!;
        await Assert.That(icon.Width).IsGreaterThan(0);
        await Assert.That(icon.Height).IsGreaterThan(0);
        await Assert.That(icon.Rgba.Length).IsEqualTo(icon.Width * icon.Height * 4);
        await Assert.That(icon.ImagePath).IsEqualTo(exe);
        bool hasVisiblePixel = false;
        for (int i = 3; i < icon.Rgba.Length; i += 4)
        {
            if (icon.Rgba[i] != 0)
            {
                hasVisiblePixel = true;
                break;
            }
        }

        await Assert.That(hasVisiblePixel).IsTrue();

        Result<ProcessIconData?> second = await source.ResolveAsync(new ProcessKey(0, 0), "test", exe);
        await Assert.That(second.IsSuccess).IsTrue();
        await Assert.That(ReferenceEquals(icon, second.Value)).IsTrue();
        await Assert.That(source.CachedCount).IsGreaterThan(0);

        string missing = Path.Combine(Path.GetTempPath(), "wintask-missing-" + Guid.NewGuid().ToString("N") + ".exe");
        Result<ProcessIconData?> unavailable = await source.ResolveAsync(new ProcessKey(999_999, 1), "missing", missing);
        await Assert.That(unavailable.IsSuccess).IsTrue();
        await Assert.That(unavailable.Value).IsNull();
    }

    [Test]
    public async Task Process_icon_source_uses_shell_icon_for_system_service_host()
    {
        string svchost = Path.Combine(Environment.SystemDirectory, "svchost.exe");
        await Assert.That(File.Exists(svchost)).IsTrue();
        var source = new WindowsProcessIconSource();
        Result<ProcessIconData?> result = await source.ResolveAsync(new ProcessKey(0, 0), "svchost", svchost);
        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value).IsNotNull().Because("iconless service hosts fall back to a shell icon instead of a letter glyph");
        await Assert.That(result.Value!.Width).IsGreaterThan(0);
        await Assert.That(result.Value.Rgba.Length).IsEqualTo(result.Value.Width * result.Value.Height * 4);
    }

    [Test]
    public async Task Process_icon_source_resolves_system_and_service_paths_without_opening_the_process()
    {
        var source = new WindowsProcessIconSource();
        string svchost = Path.Combine(Environment.SystemDirectory, "svchost.exe");
        Result<ProcessIconData?> systemHost = await source.ResolveAsync(new ProcessKey(999_991, 0), "svchost.exe", null);
        await Assert.That(systemHost.IsSuccess).IsTrue();
        await Assert.That(systemHost.Value).IsNotNull();
        await Assert.That(string.Equals(systemHost.Value!.ImagePath, svchost, StringComparison.OrdinalIgnoreCase)).IsTrue();

        string wmi = Path.Combine(Environment.SystemDirectory, "wbem", "WmiPrvSE.exe");
        await Assert.That(File.Exists(wmi)).IsTrue();
        Result<ProcessIconData?> wmiResult = await source.ResolveAsync(new ProcessKey(999_992, 0), "WmiPrvSE.exe", null);
        await Assert.That(wmiResult.IsSuccess).IsTrue();
        await Assert.That(wmiResult.Value).IsNotNull();
        await Assert.That(string.Equals(wmiResult.Value!.ImagePath, wmi, StringComparison.OrdinalIgnoreCase)).IsTrue();
    }

    [Test]
    public async Task Process_icon_source_maps_windows_virtual_processes_to_real_system_icons()
    {
        var source = new WindowsProcessIconSource();
        (string Name, string FileName)[] cases =
        [
            ("System", "ntoskrnl.exe"),
            ("System Idle Process", "ntoskrnl.exe"),
            ("Secure System", "securekernel.exe"),
            ("Registry", "regedit.exe"),
        ];
        foreach ((string name, string fileName) in cases)
        {
            Result<ProcessIconData?> result = await source.ResolveAsync(new ProcessKey(0, 0), name, null);
            await Assert.That(result.IsSuccess).IsTrue();
            await Assert.That(result.Value).IsNotNull().Because($"{name} should use a real system file icon instead of a generated glyph");
            await Assert.That(result.Value!.Width).IsGreaterThan(0);
            await Assert.That(result.Value.Rgba.Length).IsEqualTo(result.Value.Width * result.Value.Height * 4);
            await Assert.That(Path.GetFileName(result.Value.ImagePath)).IsEqualTo(fileName);
            await Assert.That(File.Exists(result.Value.ImagePath)).IsTrue();
        }
    }

    [Test]
    public async Task Process_image_path_resolver_reads_service_executable_paths_from_scm()
    {
        var store = new WindowsServiceStore();
        Result<IReadOnlyList<ServiceInfo>> result = await store.QueryAllAsync();
        await Assert.That(result.IsSuccess).IsTrue();
        IReadOnlyList<ServiceInfo> services = result.Value;
        ServiceInfo? sample = null;
        var expected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ServiceInfo service in services)
        {
            if (service.Pid is not uint pid || pid == 0 || string.IsNullOrWhiteSpace(service.ImagePath))
            {
                continue;
            }

            string? executable = ProcessImagePathResolver.NormalizeExistingFile(
                ProcessImagePathResolver.ParseExecutablePath(service.ImagePath));
            if (executable is null)
            {
                continue;
            }

            sample ??= service;
            if (service.Pid == sample.Pid)
            {
                expected.Add(executable);
            }
        }

        await Assert.That(sample).IsNotNull().Because("a running service with an existing image path is required");
        ProcessImagePathResolver resolver = new();
        string? byPid = resolver.ResolveFallback(sample!.Pid!.Value, null);
        await Assert.That(byPid).IsNotNull();
        await Assert.That(expected.Contains(byPid!)).IsTrue();
    }

    [Test]
    public async Task Process_image_path_resolver_parses_service_commands_and_normalizes_paths()
    {
        await Assert.That(ProcessImagePathResolver.NormalizeImageName("svchost")).IsEqualTo("svchost.exe");
        await Assert.That(ProcessImagePathResolver.NormalizeImageName("Secure System")).IsEqualTo("Secure System.exe");
        await Assert.That(ProcessImagePathResolver.NormalizeImageName(@"C:\Windows\svchost.exe")).IsNull();
        await Assert.That(ProcessImagePathResolver.ParseExecutablePath("   ")).IsNull();
        await Assert.That(ProcessImagePathResolver.ParseExecutablePath("\"C:\\Program Files\\My App\\app.exe\" --service"))
            .IsEqualTo(@"C:\Program Files\My App\app.exe");
        await Assert.That(ProcessImagePathResolver.ParseExecutablePath(@"C:\Program Files\My App\app.exe --service"))
            .IsEqualTo(@"C:\Program Files\My App\app.exe");

        string svchost = Path.Combine(Environment.SystemDirectory, "svchost.exe");
        string? parsed = ProcessImagePathResolver.ParseExecutablePath("svchost.exe -k netsvcs -p");
        await Assert.That(parsed).IsNotNull();
        await Assert.That(string.Equals(parsed, svchost, StringComparison.OrdinalIgnoreCase)).IsTrue();

        string? systemRoot = ProcessImagePathResolver.NormalizeExistingFile(@"\SystemRoot\System32\svchost.exe");
        await Assert.That(systemRoot).IsNotNull();
        await Assert.That(string.Equals(systemRoot, svchost, StringComparison.OrdinalIgnoreCase)).IsTrue();

        string notepad = Path.Combine(Environment.SystemDirectory, "notepad.exe");
        string? redundant = ProcessImagePathResolver.NormalizeExistingFile(Environment.SystemDirectory + @"\\notepad.exe");
        await Assert.That(redundant).IsNotNull();
        await Assert.That(string.Equals(redundant, notepad, StringComparison.OrdinalIgnoreCase)).IsTrue();
    }
}
