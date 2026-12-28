using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Windows.IntegrationTests;

public sealed class ProcessResourceProbeTests
{
    [Test]
    public async Task Memory_counters_include_peak_private_working_set_and_shared_commit()
    {
        using Process process = Process.GetCurrentProcess();
        bool ok = WindowsProcessResourceProbe.TryGetMemoryCounters(process, out ProcessMemoryCountersSnapshot counters);
        await Assert.That(ok).IsTrue();
        await Assert.That(counters.WorkingSetBytes).IsGreaterThan(0);
        await Assert.That(counters.PeakWorkingSetBytes).IsGreaterThanOrEqualTo(counters.WorkingSetBytes);
        await Assert.That(counters.PrivateBytes).IsGreaterThan(0);
        await Assert.That(counters.PeakPrivateBytes).IsGreaterThanOrEqualTo(counters.PrivateBytes);
        await Assert.That(counters.PrivateWorkingSetBytes).IsGreaterThan(0);
        await Assert.That(counters.SharedCommitBytes).IsGreaterThanOrEqualTo(0);

        bool legacyOk = WindowsProcessResourceProbe.TryGetPrivateWorkingSetBytes(process, out long legacyBytes);
        await Assert.That(legacyOk).IsTrue();
        await Assert.That(legacyBytes).IsGreaterThan(0);
        long difference = legacyBytes > counters.PrivateWorkingSetBytes
            ? legacyBytes - counters.PrivateWorkingSetBytes
            : counters.PrivateWorkingSetBytes - legacyBytes;
        await Assert.That(difference).IsLessThan(32L * 1024 * 1024).Because("the legacy helper reads the same counter in a separate sample; only live memory drift is allowed");
    }

    [Test]
    public async Task Resource_counter_probe_reports_threads_handles_and_gui_counts()
    {
        using Process process = Process.GetCurrentProcess();
        bool ok = WindowsProcessResourceProbe.TryGetResourceCounters(process, out WindowsProcessResourceProbe.ProcessResourceCounters counters);
        await Assert.That(ok).IsTrue();
        await Assert.That(counters.ThreadCount).IsGreaterThan(0);
        await Assert.That(counters.HandleCount).IsGreaterThan(0);
        await Assert.That(counters.HasGuiResources).IsTrue();
        bool guiOk = WindowsProcessResourceProbe.TryGetGuiResourceCounts(process, out uint _, out uint _);
        await Assert.That(guiOk).IsTrue();
    }

    [Test]
    public async Task Created_worker_domain_snapshot_reports_started_threads_within_budget()
    {
        await DedicatedAsync.RunAsync(() => 42);
        IReadOnlyList<WorkerDomainDiagnostics> snapshot = BoundedWorkers.SnapshotCreated();
        await Assert.That(snapshot.Count).IsGreaterThan(0);
        bool foundGeneral = false;
        foreach (WorkerDomainDiagnostics domain in snapshot)
        {
            await Assert.That(domain.WorkerBudget).IsGreaterThan(0);
            await Assert.That(domain.StartedWorkers).IsBetween(0, domain.WorkerBudget);
            await Assert.That(domain.QueueCapacity).IsGreaterThan(0);
            if (domain.Domain == WorkDomain.General)
            {
                foundGeneral = true;
                await Assert.That(domain.StartedWorkers).IsGreaterThan(0);
            }
        }

        await Assert.That(foundGeneral).IsTrue();
    }

    [Test]
    public async Task Bounded_dispatcher_rejects_queue_full_fast_and_preserves_other_domains()
    {
        using var dispatcher = new BoundedWorkerDispatcher("queue-full-test", workerCount: 1, queueCapacity: 1);
        using var release = new ManualResetEventSlim(false);
        using var started = new ManualResetEventSlim(false);
        Task<int> running = dispatcher.RunAsync(() =>
        {
            started.Set();
            release.Wait(TimeSpan.FromSeconds(5));
            return 1;
        });
        await Assert.That(started.Wait(TimeSpan.FromSeconds(2))).IsTrue();

        Task<int> queued = dispatcher.RunAsync(() => 2);
        Task<int> rejected = dispatcher.RunAsync(() => 3);
        await Assert.That(rejected.IsFaulted).IsTrue().Because("the bounded queue rejects overflow immediately instead of blocking the caller");
        Exception? rejectedInner = rejected.Exception!.InnerException;
        await Assert.That(rejectedInner).IsTypeOf<WorkQueueFullException>();
        WorkQueueFullException queueFull = (WorkQueueFullException)rejectedInner!;
        await Assert.That(queueFull.Domain).IsEqualTo("queue-full-test");
        await Assert.That(queueFull.QueueCapacity).IsEqualTo(1);
        await Assert.That(queueFull.QueueDepth).IsEqualTo(1);
        await Assert.That(dispatcher.RejectedTasks).IsEqualTo(1);

        Task<int> otherDomain = DedicatedAsync.RunAsync(WorkDomain.General, () => 4);
        await Assert.That(await otherDomain.WaitAsync(TimeSpan.FromSeconds(2))).IsEqualTo(4).Because("a saturated domain never starves another domain");
        release.Set();
        await Assert.That(await running).IsEqualTo(1);
        await Assert.That(await queued.WaitAsync(TimeSpan.FromSeconds(2))).IsEqualTo(2);
    }
}
