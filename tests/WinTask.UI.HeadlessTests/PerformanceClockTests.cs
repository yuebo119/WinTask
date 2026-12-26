using System.Threading.Tasks;

namespace WinTask.UI.HeadlessTests;

public sealed class PerformanceClockTests
{
    [Test]
    public async Task Uptime_display_advances_from_snapshot_time_to_paint_time()
    {
        await Assert.That(PerformancePage.ResolveDisplayUptimeSeconds(100, 1_000, 4_000)).IsEqualTo(103L);
        await Assert.That(PerformancePage.ResolveDisplayUptimeSeconds(100, 1_000, 1_500)).IsEqualTo(100L);
        await Assert.That(PerformancePage.ResolveDisplayUptimeSeconds(100, 4_000, 1_000)).IsEqualTo(100L);
        await Assert.That(PerformancePage.ResolveDisplayUptimeSeconds(100, 0, 4_000)).IsEqualTo(100L);
        await Assert.That(PerformancePage.ResolveDisplayUptimeSeconds(0, 1_000, 4_000)).IsEqualTo(0L);
    }
}
