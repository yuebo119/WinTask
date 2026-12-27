using System;
using System.Globalization;
using System.Threading.Tasks;

namespace WinTask.Domain.Tests;

public sealed class DomainMetricsTests
{
    [Test]
    public async Task Standard_cpu_percent_uses_wall_time_and_logical_processors()
    {
        // 1 CPU-second over 2 wall seconds on 8 logical processors = 6.25%.
        double? value = MetricFormulas.StandardCpuPercent(0, 10_000_000, 2.0, 8);

        await Assert.That(value).IsNotNull();
        await Assert.That(value!.Value).IsCloseTo(6.25, 0.001);
        await Assert.That(MetricFormulas.StandardCpuPercent(null, 10_000_000, 1.0, 8)).IsNull();
        await Assert.That(MetricFormulas.StandardCpuPercent(10, 5, 1.0, 8)).IsNull();
        await Assert.That(MetricFormulas.StandardCpuPercent(0, 10_000_000, 0, 8)).IsNull();
    }

    [Test]
    public async Task Single_core_view_multiplies_by_logical_processors()
    {
        await Assert.That(MetricFormulas.SingleCoreCpuPercent(12.5, 8)).IsCloseTo(100.0, 0.001);
        await Assert.That(MetricFormulas.SingleCoreCpuPercent(-1, 8)).IsEqualTo(0.0);
    }

    [Test]
    public async Task Cpu_utility_uses_cycles_and_falls_back_to_frequency_scaled_standard()
    {
        // 800M cycles over 1 s on 8 logical processors at 4 GHz base = 2.5%.
        MetricValue<double> cycle = MetricFormulas.CpuUtilityApprox(
            0, 800_000_000, 0, 10_000_000, 1.0, 8, 4_000_000_000, 4_000_000_000);
        await Assert.That(cycle.Status).IsEqualTo(MetricStatus.Estimated);
        await Assert.That(cycle.Value).IsCloseTo(2.5, 0.001);

        // No cycle data available: fallback uses standard × (current/base) = 12.5% × (4.8/4.0) = 15%.
        MetricValue<double> fallback = MetricFormulas.CpuUtilityApprox(
            null, null, 0, 10_000_000, 1.0, 8, 4_000_000_000, 4_800_000_000);
        await Assert.That(fallback.Status).IsEqualTo(MetricStatus.Estimated);
        await Assert.That(fallback.Value).IsCloseTo(15.0, 0.001);

        MetricValue<double> unavailable = MetricFormulas.CpuUtilityApprox(null, null, 0, 10_000_000, 1.0, 8, null, null);
        await Assert.That(unavailable.Status).IsEqualTo(MetricStatus.Unavailable);
        await Assert.That(unavailable.HasValue).IsFalse();
    }

    [Test]
    public async Task Power_estimation_renormalizes_missing_components_and_maps_thresholds()
    {
        await Assert.That(MetricFormulas.EstimatePowerLevel(null, null, null)).IsNull();
        // CPU 90% only -> score 90 -> VeryHigh.
        await Assert.That(MetricFormulas.EstimatePowerLevel(90, null, null)).IsEqualTo(ProcessPowerLevel.VeryHigh);
        // CPU 10%, GPU 0%, disk 0 -> score 5 -> Low (threshold <5 VeryLow, <20 Low).
        await Assert.That(MetricFormulas.EstimatePowerLevel(10, 0, 0)).IsEqualTo(ProcessPowerLevel.Low);
        // CPU 0 only -> score 0 -> VeryLow.
        await Assert.That(MetricFormulas.EstimatePowerLevel(0, null, null)).IsEqualTo(ProcessPowerLevel.VeryLow);
        // GPU 25% only -> Medium; 60% -> High.
        await Assert.That(MetricFormulas.EstimatePowerLevel(null, 25, null)).IsEqualTo(ProcessPowerLevel.Medium);
        await Assert.That(MetricFormulas.EstimatePowerLevel(null, 60, null)).IsEqualTo(ProcessPowerLevel.High);
        // Disk 50 MB/s maxes disk score -> 100 alone -> VeryHigh.
        await Assert.That(MetricFormulas.EstimatePowerLevel(null, null, 50d * 1024 * 1024)).IsEqualTo(ProcessPowerLevel.VeryHigh);
    }

    [Test]
    public async Task Staleness_uses_max_of_double_interval_and_2500ms()
    {
        await Assert.That(MetricFormulas.IsStale(3500, 1000, 1000)).IsFalse();
        await Assert.That(MetricFormulas.IsStale(3501, 1000, 1000)).IsTrue();
        await Assert.That(MetricFormulas.IsStale(11_000, 1000, 5000)).IsFalse();
        await Assert.That(MetricFormulas.IsStale(11_001, 1000, 5000)).IsTrue();
    }

    [Test]
    public async Task Heat_map_matches_spec_thresholds_and_treats_missing_as_none()
    {
        await Assert.That(HeatMap.Classify(ProcessColumnKey.Cpu, null)).IsEqualTo(HeatLevel.None);
        await Assert.That(HeatMap.Classify(ProcessColumnKey.Cpu, 0)).IsEqualTo(HeatLevel.Low);
        await Assert.That(HeatMap.Classify(ProcessColumnKey.Cpu, 5)).IsEqualTo(HeatLevel.Medium);
        await Assert.That(HeatMap.Classify(ProcessColumnKey.Cpu, 25)).IsEqualTo(HeatLevel.High);
        await Assert.That(HeatMap.Classify(ProcessColumnKey.Cpu, 60)).IsEqualTo(HeatLevel.Critical);
        await Assert.That(HeatMap.Classify(ProcessColumnKey.Cpu, 59.9)).IsEqualTo(HeatLevel.High);
        await Assert.That(HeatMap.Classify(ProcessColumnKey.Gpu, 60)).IsEqualTo(HeatLevel.Critical);

        long gb = 1024L * 1024 * 1024;
        await Assert.That(HeatMap.Classify(ProcessColumnKey.Memory, 0.005 * gb, 16 * gb)).IsEqualTo(HeatLevel.Low);
        await Assert.That(HeatMap.Classify(ProcessColumnKey.Memory, 0.3 * gb, 16 * gb)).IsEqualTo(HeatLevel.Medium);
        await Assert.That(HeatMap.Classify(ProcessColumnKey.Memory, 1 * gb, 16 * gb)).IsEqualTo(HeatLevel.High);
        await Assert.That(HeatMap.Classify(ProcessColumnKey.Memory, 3 * gb, 16 * gb)).IsEqualTo(HeatLevel.Critical);
        await Assert.That(HeatMap.Classify(ProcessColumnKey.Memory, 3 * gb, null)).IsEqualTo(HeatLevel.None);

        await Assert.That(HeatMap.Classify(ProcessColumnKey.Disk, 0.5 * 1024 * 1024)).IsEqualTo(HeatLevel.Low);
        await Assert.That(HeatMap.Classify(ProcessColumnKey.Disk, 5 * 1024 * 1024)).IsEqualTo(HeatLevel.Medium);
        await Assert.That(HeatMap.Classify(ProcessColumnKey.Disk, 30 * 1024 * 1024)).IsEqualTo(HeatLevel.High);
        await Assert.That(HeatMap.Classify(ProcessColumnKey.Disk, 50 * 1024 * 1024)).IsEqualTo(HeatLevel.Critical);

        await Assert.That(HeatMap.Classify(ProcessColumnKey.Network, 0.01)).IsEqualTo(HeatLevel.Low);
        await Assert.That(HeatMap.Classify(ProcessColumnKey.Network, 0.5)).IsEqualTo(HeatLevel.Medium);
        await Assert.That(HeatMap.Classify(ProcessColumnKey.Network, 5)).IsEqualTo(HeatLevel.High);
        await Assert.That(HeatMap.Classify(ProcessColumnKey.Network, 10)).IsEqualTo(HeatLevel.Critical);
    }

    [Test]
    public async Task Formatter_keeps_not_available_distinct_from_zero()
    {
        CultureInfo culture = CultureInfo.InvariantCulture;

        await Assert.That(MetricFormatter.FormatPercent(null, culture)).IsEqualTo("—");
        await Assert.That(MetricFormatter.FormatPercent(0, culture)).IsEqualTo("0.0%");
        await Assert.That(MetricFormatter.FormatPercent(12.34, culture)).IsEqualTo("12.3%");
        await Assert.That(MetricFormatter.FormatNetworkPercentHeader(null, culture)).IsEqualTo("—");
        await Assert.That(MetricFormatter.FormatNetworkPercentHeader(0, culture)).IsEqualTo("0%");
        await Assert.That(MetricFormatter.FormatNetworkPercentHeader(0.02, culture)).IsEqualTo("<0.1%");
        await Assert.That(MetricFormatter.FormatNetworkPercentHeader(0.2, culture)).IsEqualTo("0.2%");
        await Assert.That(MetricFormatter.FormatNetworkPercentHeader(2.34, culture)).IsEqualTo("2.3%");
        await Assert.That(MetricFormatter.FormatNetworkPercentHeader(12.6, culture)).IsEqualTo("13%");
        await Assert.That(MetricFormatter.FormatProcessMemory(null, culture)).IsEqualTo("—");
        await Assert.That(MetricFormatter.FormatProcessMemory(0, culture)).IsEqualTo("0.0 MB");
        await Assert.That(MetricFormatter.FormatProcessMemory(512L * 1024 * 1024, culture)).IsEqualTo("512.0 MB");
        await Assert.That(MetricFormatter.FormatProcessMemory(2L * 1024 * 1024 * 1024, culture)).IsEqualTo("2,048.0 MB");
        await Assert.That(MetricFormatter.FormatBytes(1536, culture)).IsEqualTo("1.5 KB");
        await Assert.That(MetricFormatter.FormatCompressedBytes(null, culture)).IsEqualTo("—");
        await Assert.That(MetricFormatter.FormatCompressedBytes(0, culture)).IsEqualTo("0 MB");
        await Assert.That(MetricFormatter.FormatCompressedBytes(512L * 1024 * 1024, culture)).IsEqualTo("512.0 MB");
        await Assert.That(MetricFormatter.FormatBytesPerSecond(1024d * 1024, culture)).IsEqualTo("1.0 MB/s");
        await Assert.That(MetricFormatter.FormatNetworkRate(null, culture)).IsEqualTo("—");
        await Assert.That(MetricFormatter.FormatNetworkRate(0.5, culture)).IsEqualTo("500.0 Kbps");
        await Assert.That(MetricFormatter.FormatNetworkRate(2.5, culture)).IsEqualTo("2.50 Mbps");
        await Assert.That(MetricFormatter.FormatNetworkKbpsDetailed(2, culture)).IsEqualTo("250.0 KB/s");
        await Assert.That(MetricFormatter.FormatNetworkByteRate(null, culture)).IsEqualTo("—");
        await Assert.That(MetricFormatter.FormatNetworkByteRate(0, culture)).IsEqualTo("0 B/s");
        await Assert.That(MetricFormatter.FormatNetworkByteRate(0.008, culture)).IsEqualTo("1.0 KB/s");
        await Assert.That(MetricFormatter.FormatNetworkByteRate(0.0368, culture)).IsEqualTo("4.6 KB/s");
        await Assert.That(MetricFormatter.FormatNetworkByteRate(80, culture)).IsEqualTo("10.0 MB/s");
        await Assert.That(MetricFormatter.FormatNetworkByteRate(8000, culture)).IsEqualTo("1.0 GB/s");
        await Assert.That(MetricFormatter.FormatNetworkByteRate(-1, culture)).IsEqualTo("0 B/s");
        await Assert.That(MetricFormatter.FormatPowerLevel(null)).IsEqualTo("—");
        await Assert.That(MetricFormatter.FormatPowerLevel(ProcessPowerLevel.High)).IsEqualTo("高");
        await Assert.That(MetricFormatter.FormatWh(50_000, culture)).IsEqualTo("50.0 Wh");
        await Assert.That(MetricFormatter.FormatFrequencyMhz(3600, culture)).IsEqualTo("3.60 GHz");
        await Assert.That(MetricFormatter.FormatMemoryPair(7d * 1024 * 1024, 512d * 1024 * 1024, false, culture)).IsEqualTo("7/512 MB");
        await Assert.That(MetricFormatter.FormatMemoryPair(7d * 1024 * 1024, 512d * 1024 * 1024, true, culture)).IsEqualTo("7 / 512 MB");
        await Assert.That(MetricFormatter.FormatMemoryPair(0d, 16024d * 1024 * 1024, false, culture)).IsEqualTo("0.0/15.6 GB");
        await Assert.That(MetricFormatter.FormatMemoryPair(7d * 1024 * 1024, null, false, culture)).IsEqualTo("—");
        await Assert.That(MetricFormatter.FormatMemoryPair(null, 512d * 1024 * 1024, false, culture)).IsEqualTo("—/512 MB");
    }

    [Test]
    public async Task Protection_policy_hard_blocks_system_dwm_and_self()
    {
        ProcessRow Row(string name, uint pid = 100, bool protectedFlag = false) =>
            new(new ProcessKey(pid, 1), name, "运行中", 0, 0, 0, 0, 0, null, IsProtected: protectedFlag);

        await Assert.That(ProcessProtectionPolicy.IsHardProtected(Row("dwm.exe"), 500)).IsTrue();
        await Assert.That(ProcessProtectionPolicy.IsHardProtected(Row("System"), 500)).IsTrue();
        await Assert.That(ProcessProtectionPolicy.IsHardProtected(Row("WinTask.exe"), 500)).IsTrue();
        await Assert.That(ProcessProtectionPolicy.IsHardProtected(Row("notepad.exe", pid: 500), 500)).IsTrue();
        await Assert.That(ProcessProtectionPolicy.IsHardProtected(Row("mystery.exe", protectedFlag: true), 500)).IsTrue();
        await Assert.That(ProcessProtectionPolicy.IsHardProtected(Row("notepad.exe", pid: 501), 500)).IsFalse();
        await Assert.That(ProcessProtectionPolicy.IsHardProtected(Row("explorer.exe", pid: 600), 500)).IsFalse();
        await Assert.That(ProcessProtectionPolicy.IsExplorer(Row("explorer.exe", pid: 600))).IsTrue();
        await Assert.That(ProcessProtectionPolicy.IsProtectedName("LSASS")).IsTrue();
        await Assert.That(ProcessProtectionPolicy.IsProtectedName("chrome.exe")).IsFalse();
    }

    [Test]
    public async Task Snapshot_pool_reuses_buffers_and_detects_lease_leaks()
    {
        var pool = new SnapshotPool(maxCapacity: 2);
        ProcessSnapshot first = pool.Rent(1, 1000, 10, preferredCapacity: 4);
        await Assert.That(pool.Outstanding).IsEqualTo(1);
        await Assert.That(pool.PoolMisses).IsEqualTo(1);

        SnapshotLease lease1 = first.Acquire();
        SnapshotLease lease2 = first.Acquire();
        await Assert.That(first.RefCount).IsEqualTo(3); // pool/caller ref + 2 leases
        lease1.Dispose();
        await Assert.That(first.RefCount).IsEqualTo(2);
        lease1.Dispose(); // double dispose is a no-op
        await Assert.That(first.RefCount).IsEqualTo(2);

        first.Release(); // publisher reference dropped
        await Assert.That(pool.Outstanding).IsEqualTo(1);
        await Assert.That(pool.Available).IsEqualTo(0);

        lease2.Dispose(); // last lease returns to pool
        await Assert.That(pool.Outstanding).IsEqualTo(0);
        await Assert.That(pool.Available).IsEqualTo(1);
        await Assert.That(pool.PoolHits).IsEqualTo(0);

        ProcessSnapshot reused = pool.Rent(2, 2000, 20, preferredCapacity: 4);
        await Assert.That(ReferenceEquals(reused, first)).IsTrue();
        await Assert.That(pool.PoolHits).IsEqualTo(1);
        await Assert.That(reused.Sequence).IsEqualTo(2);
        await Assert.That(reused.Count).IsEqualTo(0);
        await Assert.That(reused.RefCount).IsEqualTo(1);
        reused.Release();
    }

    [Test]
    public async Task History_frame_network_distinguishes_real_zero_from_unavailable()
    {
        var zeroSystem = new SystemMetrics
        {
            NetworkAdapters =
            [
                new NetworkAdapterMetrics
                {
                    Name = "Ethernet",
                    IsUp = true,
                    SendMbps = MetricValue<double>.Valid(0, MetricSource.Win32),
                    ReceiveMbps = MetricValue<double>.Valid(0, MetricSource.Win32),
                    SendBytesPerSecond = 0,
                    ReceiveBytesPerSecond = 0,
                },
            ],
        };
        HistoryFramePoint zero = HistoryFramePoint.FromSystemMetrics(1234, zeroSystem);
        await Assert.That(zero.NetworkSendBytesPerSecond).IsEqualTo(0d);
        await Assert.That(zero.NetworkReceiveBytesPerSecond).IsEqualTo(0d);
        await Assert.That(zero.NetworkTotalBytesPerSecond).IsEqualTo(0d);

        var unavailableSystem = new SystemMetrics
        {
            NetworkAdapters =
            [
                new NetworkAdapterMetrics { Name = "Ethernet", IsUp = false },
            ],
        };
        HistoryFramePoint unavailable = HistoryFramePoint.FromSystemMetrics(1234, unavailableSystem);
        await Assert.That(unavailable.NetworkSendBytesPerSecond).IsNull();
        await Assert.That(unavailable.NetworkReceiveBytesPerSecond).IsNull();
        await Assert.That(unavailable.NetworkTotalBytesPerSecond).IsNull();

        HistoryFramePoint none = HistoryFramePoint.FromSystemMetrics(1234, new SystemMetrics());
        await Assert.That(none.NetworkTotalBytesPerSecond).IsNull();
    }

    [Test]
    public async Task Snapshot_pool_trims_oversized_columns_after_peak_return()
    {
        var pool = new SnapshotPool(maxCapacity: 2);
        ProcessSnapshot peak = pool.Rent(1, 1, 1, preferredCapacity: 4096);
        peak.SetCount(50);
        await Assert.That(peak.Columns.Capacity).IsGreaterThanOrEqualTo(4096);
        peak.Release();
        await Assert.That(pool.Available).IsEqualTo(1);

        ProcessSnapshot reused = pool.Rent(2, 2, 2, preferredCapacity: 16);
        await Assert.That(ReferenceEquals(reused, peak)).IsTrue();
        await Assert.That(reused.Columns.Capacity).IsLessThanOrEqualTo(256);
        reused.Release();
    }

    [Test]
    public async Task Snapshot_release_below_zero_throws()
    {
        var pool = new SnapshotPool();
        ProcessSnapshot snapshot = pool.Rent(1, 1, 1);
        snapshot.Release();
        await Assert.That(() => snapshot.Release()).Throws<System.InvalidOperationException>();
    }

    [Test]
    public async Task Process_key_decodes_filetime_creation_time()
    {
        var key = new ProcessKey(42, 133_000_000_000_000_000L);
        DateTimeOffset? time = key.CreationTimeUtc;

        await Assert.That(time).IsNotNull();
        await Assert.That(time!.Value.Year).IsBetween(2021, 2023);
        await Assert.That(default(ProcessKey).CreationTimeUtc).IsNull();
    }
}
