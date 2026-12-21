using System;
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
}
