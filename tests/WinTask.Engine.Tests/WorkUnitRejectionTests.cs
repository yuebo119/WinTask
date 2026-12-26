using System.Collections.Generic;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine.Tests;

public sealed class WorkUnitRejectionTests
{
    private static RawProcessSample Raw(uint pid, string name, string path, long creation) =>
        new(
            new ProcessKey(pid, creation),
            0,
            name,
            path,
            0,
            2,
            10,
            8,
            1,
            1024,
            2048,
            4096,
            0,
            0,
            0,
            0,
            0,
            0,
            false,
            false,
            false,
            false);

    [Test]
    public async Task Owner_created_after_host_is_rejected_with_diagnostic_and_host_falls_back()
    {
        var tracker = new ProcessMetricsTracker();
        RawProcessSample[] rows =
        [
            Raw(1000, "Owner.exe", @"C:\Apps\Owner.exe", creation: 200_000),
            Raw(1100, "host.exe", @"C:\Apps\host.exe", creation: 100_000),
        ];
        var batch = new RawProcessBatch(rows, CpuSystemMetrics.Unavailable, MemorySystemMetrics.Unavailable, 1, 1);
        var columns = new ProcessColumns(rows.Length);
        var ownership = new WorkUnitOwnershipBatch(new Dictionary<uint, uint> { [1100] = 1000 });
        int count = tracker.BuildColumns(batch, null, null, null, 0, columns, ownership);
        ProcessRowView host = columns.Row(1);
        await Assert.That(count).IsEqualTo(2);
        await Assert.That(host.IdentitySource).IsEqualTo(ProcessIdentitySource.ExecutablePath);
        await Assert.That(host.GroupKey).IsEqualTo(Grouping.PathKeyFor(@"C:\Apps\host.exe", 1));
        await Assert.That(host.WorkUnitOwnerPid).IsEqualTo(0U);
        await Assert.That(tracker.WorkUnitRejectedOwnerAfterHost).IsEqualTo(1L);
        await Assert.That(tracker.WorkUnitRejectedUnknownCreation).IsEqualTo(0L);
    }

    [Test]
    public async Task Owner_created_earlier_is_accepted_and_unknown_creation_time_falls_back()
    {
        var tracker = new ProcessMetricsTracker();
        RawProcessSample[] acceptedRows =
        [
            Raw(1000, "Owner.exe", @"C:\Apps\Owner.exe", creation: 100_000),
            Raw(1100, "host.exe", @"C:\Apps\host.exe", creation: 200_000),
        ];
        var acceptedBatch = new RawProcessBatch(acceptedRows, CpuSystemMetrics.Unavailable, MemorySystemMetrics.Unavailable, 1, 1);
        var acceptedColumns = new ProcessColumns(acceptedRows.Length);
        var ownership = new WorkUnitOwnershipBatch(new Dictionary<uint, uint> { [1100] = 1000 });
        tracker.BuildColumns(acceptedBatch, null, null, null, 0, acceptedColumns, ownership);
        ProcessRowView host = acceptedColumns.Row(1);
        await Assert.That(host.IdentitySource).IsEqualTo(ProcessIdentitySource.WorkUnitOwner);
        await Assert.That(host.GroupKey).IsEqualTo(Grouping.PathKeyFor(@"C:\Apps\Owner.exe", 1));
        await Assert.That(host.WorkUnitOwnerPid).IsEqualTo(1000U);
        await Assert.That(tracker.WorkUnitRejectedOwnerAfterHost).IsEqualTo(0L);
        await Assert.That(tracker.WorkUnitRejectedUnknownCreation).IsEqualTo(0L);

        // Creation time 0 (unknown) cannot prove owner <= host: conservatively fall back.
        RawProcessSample[] unknownRows =
        [
            Raw(1200, "Owner.exe", @"C:\Apps\Owner2.exe", creation: 0),
            Raw(1300, "host.exe", @"C:\Apps\host2.exe", creation: 300_000),
        ];
        var unknownBatch = new RawProcessBatch(unknownRows, CpuSystemMetrics.Unavailable, MemorySystemMetrics.Unavailable, 2, 2);
        var unknownColumns = new ProcessColumns(unknownRows.Length);
        tracker.BuildColumns(unknownBatch, null, null, null, 0, unknownColumns, new WorkUnitOwnershipBatch(new Dictionary<uint, uint> { [1300] = 1200 }));
        ProcessRowView unknownHost = unknownColumns.Row(1);
        await Assert.That(unknownHost.IdentitySource).IsEqualTo(ProcessIdentitySource.ExecutablePath);
        await Assert.That(unknownHost.WorkUnitOwnerPid).IsEqualTo(0U);
        await Assert.That(tracker.WorkUnitRejectedUnknownCreation).IsEqualTo(1L);

        // A later host with unknown creation time is also rejected conservatively.
        RawProcessSample[] hostUnknownRows =
        [
            Raw(1400, "Owner.exe", @"C:\Apps\Owner3.exe", creation: 400_000),
            Raw(1500, "host.exe", @"C:\Apps\host3.exe", creation: 0),
        ];
        var hostUnknownBatch = new RawProcessBatch(hostUnknownRows, CpuSystemMetrics.Unavailable, MemorySystemMetrics.Unavailable, 3, 3);
        var hostUnknownColumns = new ProcessColumns(hostUnknownRows.Length);
        tracker.BuildColumns(hostUnknownBatch, null, null, null, 0, hostUnknownColumns, new WorkUnitOwnershipBatch(new Dictionary<uint, uint> { [1500] = 1400 }));
        await Assert.That(hostUnknownColumns.Row(1).IdentitySource).IsEqualTo(ProcessIdentitySource.ExecutablePath);
        await Assert.That(tracker.WorkUnitRejectedUnknownCreation).IsEqualTo(2L);
    }

    [Test]
    public async Task Accepted_webview2_mapping_keeps_owner_chain_and_counts_no_rejection()
    {
        var tracker = new ProcessMetricsTracker();
        RawProcessSample[] rows =
        [
            Raw(2000, "Owner.exe", @"C:\Apps\Owner.exe", creation: 10_000),
            Raw(2100, "mid.exe", @"C:\Apps\mid.exe", creation: 20_000),
            Raw(2110, "msedgewebview2.exe", @"C:\Apps\msedgewebview2.exe", creation: 30_000),
            Raw(3000, "system.exe", @"C:\Windows\System32\system.exe", creation: 40_000),
        ];
        var batch = new RawProcessBatch(rows, CpuSystemMetrics.Unavailable, MemorySystemMetrics.Unavailable, 1, 1);
        var columns = new ProcessColumns(rows.Length);
        var ownership = new WorkUnitOwnershipBatch(new Dictionary<uint, uint>
        {
            [2110] = 2100,
            [2100] = 2000,
            [3000] = 2000,
        });
        tracker.BuildColumns(batch, null, null, null, 0, columns, ownership);
        ProcessRowView host = columns.Row(2);
        await Assert.That(host.IdentitySource).IsEqualTo(ProcessIdentitySource.WorkUnitOwner);
        await Assert.That(host.GroupKey).IsEqualTo(Grouping.PathKeyFor(@"C:\Apps\Owner.exe", 1));
        await Assert.That(host.WorkUnitOwnerPid).IsEqualTo(2100U);
        await Assert.That(columns.Row(1).IdentitySource).IsEqualTo(ProcessIdentitySource.WorkUnitOwner);
        await Assert.That(tracker.WorkUnitRejectedOwnerAfterHost).IsEqualTo(0L);
        await Assert.That(tracker.WorkUnitRejectedUnknownCreation).IsEqualTo(0L);
        await Assert.That(tracker.WorkUnitRejectedMissingOrInvalid).IsEqualTo(0L);
        await Assert.That(tracker.WorkUnitRejectedCycle).IsEqualTo(0L);
    }
}
