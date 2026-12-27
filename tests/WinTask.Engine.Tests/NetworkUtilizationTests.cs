using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine.Tests;

public sealed class NetworkUtilizationTests
{
    private static NetworkAdapterMetrics Adapter(double? send, double? receive, bool isUp = true, long linkSpeedBits = 1_000_000_000, bool isVirtual = false) => new()
    {
        Name = "Ethernet",
        IsUp = isUp,
        IsVirtual = isVirtual,
        LinkSpeedBitsPerSecond = linkSpeedBits,
        SendMbps = send is { } s ? MetricValue<double>.Valid(s) : MetricValue<double>.Unavailable(),
        ReceiveMbps = receive is { } r ? MetricValue<double>.Valid(r) : MetricValue<double>.Unavailable(),
    };

    [Test]
    public async Task One_missing_direction_makes_aggregate_and_utilization_unavailable()
    {
        var summary = NetworkUtilization.FromAdapters([Adapter(10, null)]);
        await Assert.That(summary.TotalMbps).IsNull();
        await Assert.That(summary.UtilizationPercent).IsNull();
        await Assert.That(summary.CapacityMbps).IsEqualTo(1000d);
    }

    [Test]
    public async Task Complete_physical_adapter_reports_aggregate_and_percent()
    {
        var summary = NetworkUtilization.FromAdapters([Adapter(25, 25), Adapter(100, 100, isVirtual: true)]);
        await Assert.That(summary.TotalMbps).IsEqualTo(50d);
        await Assert.That(summary.UtilizationPercent).IsEqualTo(5d);
    }
}
