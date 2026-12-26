using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine.Tests;

public sealed class WorkUnitSamplingTests
{
    private static RawProcessSample Raw(uint pid, string name, string path, uint parent = 0, bool window = false) =>
        new(
            new ProcessKey(pid, 90_000 + pid),
            parent,
            name,
            path,
            0,
            4,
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
            window);

    private sealed class FakeWorkUnitSource : IWorkUnitOwnershipSource
    {
        public WorkUnitOwnershipBatch Batch { get; set; } = WorkUnitOwnershipBatch.Empty;

        public string? Error { get; set; }

        public int Calls { get; private set; }

        public ValueTask<Result<WorkUnitOwnershipBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            return ValueTask.FromResult(Error is null
                ? Result<WorkUnitOwnershipBatch>.Success(Batch)
                : Result<WorkUnitOwnershipBatch>.Failure(WinTaskErrorCodes.SourceFailed, Error, "pdh-workunit"));
        }
    }

    [Test]
    public async Task Sampling_coordinator_parallel_workunit_applies_ownership_and_degrades_without_blocking()
    {
        var time = new ManualTimeProvider();
        var processSource = new FakeProcessSource
        {
            Cpu = new CpuSystemMetrics
            {
                LogicalProcessorCount = 4,
                PhysicalCoreCount = 4,
                TotalPercent = MetricValue<double>.Valid(10, MetricSource.NtSnapshot),
            },
        };
        processSource.Processes.Add(Raw(1000, "Owner.exe", @"C:\Apps\Owner.exe", window: true));
        processSource.Processes.Add(Raw(1100, "host.exe", @"C:\Apps\Host.exe"));
        var workUnit = new FakeWorkUnitSource
        {
            Batch = new WorkUnitOwnershipBatch(new Dictionary<uint, uint> { [1100] = 1000 }),
        };
        var store = new SnapshotStore();
        using var coordinator = new SamplingCoordinator(
            new SamplingSources(processSource, WorkUnit: workUnit),
            store,
            time,
            new SamplingOptions { SourceBudgetMs = 500 });

        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        await Assert.That(workUnit.Calls).IsEqualTo(1);
        string ownerKey = Grouping.PathKeyFor(@"C:\Apps\Owner.exe", 1);
        using (SnapshotLease lease = store.AcquireLatest()!)
        {
            ProcessSnapshot snapshot = lease.Snapshot;
            ProcessRowView host = snapshot.Rows.First(r => r.Pid == 1100);
            await Assert.That(host.GroupKey).IsEqualTo(ownerKey);
            await Assert.That(host.IdentitySource).IsEqualTo(ProcessIdentitySource.WorkUnitOwner);
            await Assert.That(host.WorkUnitOwnerPid).IsEqualTo(1000U);
            await Assert.That(snapshot.Sources).Contains(s => s.SourceName == SourceNames.WorkUnit && s.State == SourceState.Healthy);
        }

        workUnit.Error = "pdh unavailable";
        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        using (SnapshotLease lease = store.AcquireLatest()!)
        {
            ProcessSnapshot snapshot = lease.Snapshot;
            ProcessRowView host = snapshot.Rows.First(r => r.Pid == 1100);
            await Assert.That(host.GroupKey).IsEqualTo(Grouping.PathKeyFor(@"C:\Apps\Host.exe", 1));
            await Assert.That(host.IdentitySource).IsEqualTo(ProcessIdentitySource.ExecutablePath);
            await Assert.That(host.WorkUnitOwnerPid).IsEqualTo(0U);
            await Assert.That(snapshot.Sources).Contains(s => s.SourceName == SourceNames.WorkUnit && s.State == SourceState.Degraded && s.LastError == "pdh unavailable");
        }

        // Within the backoff window the source is skipped, not retried on every tick.
        int callsAfterFailure = workUnit.Calls;
        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        await Assert.That(workUnit.Calls).IsEqualTo(callsAfterFailure);
    }

    [Test]
    public async Task Workunit_failure_marks_degraded_and_recovers_after_backoff()
    {
        var time = new ManualTimeProvider();
        var processSource = new FakeProcessSource();
        processSource.Processes.Add(Raw(1000, "Owner.exe", @"C:\Apps\Owner.exe", window: true));
        processSource.Processes.Add(Raw(1100, "host.exe", @"C:\Apps\Host.exe"));
        var workUnit = new FakeWorkUnitSource { Error = "timeout" };
        var store = new SnapshotStore();
        using var coordinator = new SamplingCoordinator(
            new SamplingSources(processSource, WorkUnit: workUnit),
            store,
            time,
            new SamplingOptions { SourceBudgetMs = 500 });

        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        await Assert.That(coordinator.Health.GetHealth(SourceNames.WorkUnit).State).IsEqualTo(SourceState.Degraded);
        time.Advance(TimeSpan.FromSeconds(1));
        workUnit.Error = null;
        workUnit.Batch = new WorkUnitOwnershipBatch(new Dictionary<uint, uint> { [1100] = 1000 });
        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        await Assert.That(coordinator.Health.GetHealth(SourceNames.WorkUnit).State).IsEqualTo(SourceState.Healthy);
        using SnapshotLease lease = store.AcquireLatest()!;
        await Assert.That(lease.Snapshot.Rows.First(r => r.Pid == 1100).IdentitySource).IsEqualTo(ProcessIdentitySource.WorkUnitOwner);
    }
}
