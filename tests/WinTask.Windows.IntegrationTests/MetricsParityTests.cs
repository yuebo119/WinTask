using System;
using System.Buffers.Binary;
using System.Threading.Tasks;

namespace WinTask.Windows.IntegrationTests;

/// <summary>Pure helpers behind Task Manager parity for memory cache and disk pagefile classification.</summary>
public sealed class MetricsParityTests
{
    [Test]
    public async Task Cached_memory_uses_modified_and_standby_pages()
    {
        var counters = new ulong[13];
        counters[2] = 100; // ModifiedPageCount
        counters[3] = 10; // ModifiedNoWritePageCount
        for (int i = 5; i <= 12; i++)
        {
            counters[i] = 25; // Standby PageCountByPriority[0..7]
        }

        long? cached = NativeProcessSnapshotSource.ComputeCachedBytes(counters, 4096);
        await Assert.That(cached).IsEqualTo((long)(310 * 4096));
        await Assert.That(NativeProcessSnapshotSource.ComputeCachedBytes(counters.AsSpan(0, 12), 4096)).IsNull();
        await Assert.That(NativeProcessSnapshotSource.ComputeCachedBytes(new ulong[13], 4096)).IsNull();
        await Assert.That(NativeProcessSnapshotSource.TryReadCachedBytes(Environment.SystemPageSize)).IsNotNull();
    }

    [Test]
    public async Task Memory_list_breakdown_splits_modified_standby_and_free_pages()
    {
        var counters = new ulong[13];
        counters[0] = 20; // ZeroPageCount
        counters[1] = 5; // FreePageCount
        counters[2] = 100; // ModifiedPageCount
        counters[3] = 10; // ModifiedNoWritePageCount
        counters[4] = 7; // BadPageCount (not part of the four composition segments)
        for (int i = 5; i <= 12; i++)
        {
            counters[i] = 25; // Standby PageCountByPriority[0..7]
        }

        NativeProcessSnapshotSource.MemoryListBreakdown? breakdown = NativeProcessSnapshotSource.ComputeMemoryListBreakdown(counters, 4096);
        await Assert.That(breakdown).IsNotNull();
        await Assert.That(breakdown!.Value.ModifiedBytes).IsEqualTo(110L * 4096);
        await Assert.That(breakdown.Value.StandbyBytes).IsEqualTo(200L * 4096);
        await Assert.That(breakdown.Value.FreeBytes).IsEqualTo(25L * 4096);
        await Assert.That(breakdown.Value.CachedBytes).IsEqualTo(310L * 4096);
        await Assert.That(NativeProcessSnapshotSource.ComputeMemoryListBreakdown(counters.AsSpan(0, 12), 4096)).IsNull();
        await Assert.That(NativeProcessSnapshotSource.ComputeMemoryListBreakdown(new ulong[13], 4096)).IsNull();

        NativeProcessSnapshotSource.MemoryListBreakdown? live = NativeProcessSnapshotSource.TryReadMemoryListBreakdown(Environment.SystemPageSize);
        await Assert.That(live).IsNotNull();
        await Assert.That(live!.Value.ModifiedBytes).IsGreaterThanOrEqualTo(0);
        await Assert.That(live.Value.StandbyBytes).IsGreaterThanOrEqualTo(0);
        await Assert.That(live.Value.FreeBytes).IsGreaterThanOrEqualTo(0);
        await Assert.That(live.Value.CachedBytes).IsEqualTo(live.Value.ModifiedBytes + live.Value.StandbyBytes);
    }

    [Test]
    public async Task Gpu_hardware_reserved_memory_aligns_to_nominal_vram_for_task_manager_parity()
    {
        // RTX 5060 Laptop 8 GB: registry / nvidia-smi total 8151 MiB, DXGI dedicated 7899 MiB.
        await Assert.That(HardwareInfoSource.ComputeHardwareReservedBytes(8_546_942_976, 8_282_701_824)).IsEqualTo(307_232_768L);
        // AMD Radeon 610M: 512 MiB already on the 128 MiB boundary, DXGI dedicated 485.76 MiB.
        await Assert.That(HardwareInfoSource.ComputeHardwareReservedBytes(536_870_912, 509_353_984)).IsEqualTo(27_516_928L);
        // Exact totals and invalid inputs keep the previous honest-unavailable behavior.
        await Assert.That(HardwareInfoSource.ComputeHardwareReservedBytes(4_294_967_296, 4_294_967_296)).IsEqualTo(0L);
        await Assert.That(HardwareInfoSource.ComputeHardwareReservedBytes(null, 8_282_701_824)).IsNull();
        await Assert.That(HardwareInfoSource.ComputeHardwareReservedBytes(0, 0)).IsNull();
        await Assert.That(HardwareInfoSource.ComputeHardwareReservedBytes(8_282_701_823, 8_282_701_824)).IsNull();
    }

    [Test]
    public async Task Wifi_phy_type_maps_to_task_manager_connection_labels()
    {
        var attributes = new byte[604];
        BinaryPrimitives.WriteUInt32LittleEndian(attributes.AsSpan(0), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(attributes.AsSpan(568), 8);
        await Assert.That(WlanProbe.ParseCurrentPhyType(attributes)).IsEqualTo((uint?)8);
        await Assert.That(WlanProbe.PhyTypeLabel(8)).IsEqualTo("802.11ac");
        await Assert.That(WlanProbe.PhyTypeLabel(7)).IsEqualTo("802.11n");
        await Assert.That(WlanProbe.PhyTypeLabel(10)).IsEqualTo("802.11ax");
        await Assert.That(WlanProbe.PhyTypeLabel(0)).IsNull();

        BinaryPrimitives.WriteUInt32LittleEndian(attributes.AsSpan(0), 0);
        await Assert.That(WlanProbe.ParseCurrentPhyType(attributes)).IsNull();
        await Assert.That(WlanProbe.ParseCurrentPhyType(attributes.AsSpan(0, 100))).IsNull();
    }

    [Test]
    public async Task Page_file_roots_handle_relative_existing_and_quoted_entries()
    {
        await Assert.That(DiskProbe.ResolvePageFileRoots(["pagefile.sys 0 0 "], null, @"C:\")).IsEquivalentTo([@"C:\"]);
        await Assert.That(DiskProbe.ResolvePageFileRoots(["D:\\pagefile.sys 0 0"], [@"\??\E:\Windows\pagefile.sys"], @"C:\")).IsEquivalentTo([@"E:\"]);
        await Assert.That(DiskProbe.ResolvePageFileRoots(["D:\\pagefile.sys 0 0"], [], @"C:\")).IsEmpty();
        await Assert.That(DiskProbe.ResolvePageFileRoots(["\"F:\\My Pagefile\\pagefile.sys\" 1024 2048"], null, @"C:\")).IsEquivalentTo([@"F:\"]);
        await Assert.That(DiskProbe.ResolvePageFileRoots([@"?:\pagefile.sys 0 0"], null, @"C:\")).IsEquivalentTo([@"C:\"]);
    }
}
