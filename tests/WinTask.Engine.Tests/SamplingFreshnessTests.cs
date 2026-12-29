using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine.Tests;

public sealed class SamplingFreshnessTests
{
    private static RawProcessSample Raw(uint pid, long cpuTicks, string name = "app.exe")
    {
        return new RawProcessSample(
            new ProcessKey(pid, 50_000 + pid),
            0,
            name,
            null,
            cpuTicks,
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
    }

    private static CpuSystemMetrics Cpu(int logical = 4) => new()
    {
        LogicalProcessorCount = logical,
        PhysicalCoreCount = logical,
        TotalPercent = MetricValue<double>.Valid(10, MetricSource.NtSnapshot),
    };

    private static GpuBatch Gpu(double utilization = 42d) => new(
        [new GpuAdapterMetrics { Index = 0, Name = "GPU 0", UtilizationPercent = MetricValue<double>.Valid(utilization, MetricSource.Pdh) }],
        new Dictionary<uint, ProcessGpuSample> { [10] = new(utilization, "3D", 1024, 2048) },
        NpuMetrics.Unavailable);

    [Test]
    public async Task Budget_and_cutoff_formulas_follow_interval_percentages_with_caps()
    {
        await Assert.That(SamplingCoordinator.SourceBudgetMsForInterval(500)).IsCloseTo(200d, 0.001);
        await Assert.That(SamplingCoordinator.SourceBudgetMsForInterval(1000)).IsCloseTo(300d, 0.001);
        await Assert.That(SamplingCoordinator.SourceBudgetMsForInterval(2000)).IsCloseTo(300d, 0.001);
        await Assert.That(SamplingCoordinator.SourceBudgetMsForInterval(5000)).IsCloseTo(300d, 0.001);

        await Assert.That(SamplingCoordinator.PublishCutoffMsForInterval(500)).IsCloseTo(250d, 0.001);
        await Assert.That(SamplingCoordinator.PublishCutoffMsForInterval(1000)).IsCloseTo(400d, 0.001);
        await Assert.That(SamplingCoordinator.PublishCutoffMsForInterval(2000)).IsCloseTo(400d, 0.001);
        await Assert.That(SamplingCoordinator.PublishCutoffMsForInterval(5000)).IsCloseTo(400d, 0.001);
    }

    [Test]
    public async Task Legacy_source_budget_cannot_raise_budget_above_interval_formula()
    {
        // Default SourceBudgetMs=2000 is retained as a rollback field only: a 350 ms async source
        // is cancelled at the 300 ms formula budget for a 1 s interval and recorded as timeout.
        var source = new FakeProcessSource { Cpu = Cpu() };
        source.Processes.Add(Raw(10, 0));
        var slowGpu = new CancellableSlowGpuSource(TimeSpan.FromMilliseconds(350));
        var store = new SnapshotStore();
        using var coordinator = new SamplingCoordinator(
            new SamplingSources(source, Gpu: slowGpu),
            store,
            TimeProvider.System,
            new SamplingOptions { SourceBudgetMs = 2000 });

        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        await Assert.That(coordinator.Health.GetHealth(SourceNames.Gpu).LastError).IsEqualTo("timeout");
        SourceSnapshotState gpuState = store.Latest!.FindSourceState(SourceNames.Gpu)!;
        await Assert.That(gpuState.Status).IsEqualTo(SourceFreshness.Unavailable);
    }

    [Test]
    public async Task C01_sync_over_budget_success_before_cutoff_is_timeout_not_fresh()
    {
        var source = new FakeProcessSource { Cpu = Cpu() };
        source.Processes.Add(Raw(10, 0));
        var gpu = new OverBudgetSyncGpuSource(TimeSpan.FromMilliseconds(220));
        var store = new SnapshotStore();
        using var coordinator = new SamplingCoordinator(
            new SamplingSources(source, Gpu: gpu),
            store,
            TimeProvider.System,
            new SamplingOptions { ForegroundIntervalSeconds = 0.5 });
        coordinator.SetForegroundInterval(0.5);
        coordinator.SetForeground(true);

        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        await Assert.That(coordinator.Health.GetHealth(SourceNames.Gpu).LastError).IsEqualTo("timeout");
        SourceSnapshotState state = store.Latest!.FindSourceState(SourceNames.Gpu)!;
        await Assert.That(state.Status).IsNotEqualTo(SourceFreshness.Fresh)
            .Because("a synchronous read that consumed more than the source budget must not be published as fresh success");
        await Assert.That(state.ErrorCode).IsEqualTo("timeout");
    }

    [Test]
    public async Task C01_sync_prefix_consumes_budget_cancels_awaited_tail_at_absolute_deadline()
    {
        var source = new FakeProcessSource { Cpu = Cpu() };
        source.Processes.Add(Raw(10, 0));
        var gpu = new SyncPrefixDelayedGpuSource(TimeSpan.FromMilliseconds(120), TimeSpan.FromMilliseconds(300));
        var store = new SnapshotStore();
        using var coordinator = new SamplingCoordinator(
            new SamplingSources(source, Gpu: gpu),
            store,
            TimeProvider.System,
            new SamplingOptions { ForegroundIntervalSeconds = 0.5 });
        coordinator.SetForegroundInterval(0.5);
        coordinator.SetForeground(true);

        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        await Assert.That(gpu.Calls).IsEqualTo(1);
        await Assert.That(coordinator.Health.GetHealth(SourceNames.Gpu).LastError).IsEqualTo("timeout");
        SourceSnapshotState state = store.Latest!.FindSourceState(SourceNames.Gpu)!;
        await Assert.That(state.Status).IsNotEqualTo(SourceFreshness.Fresh);
        await Assert.That(state.ErrorCode).IsEqualTo("timeout");
    }

    [Test]
    public async Task C01_pure_sync_success_within_budget_is_fresh()
    {
        var source = new FakeProcessSource { Cpu = Cpu() };
        source.Processes.Add(Raw(10, 0));
        var gpu = new OverBudgetSyncGpuSource(TimeSpan.Zero);
        var store = new SnapshotStore();
        using var coordinator = new SamplingCoordinator(
            new SamplingSources(source, Gpu: gpu),
            store,
            TimeProvider.System,
            new SamplingOptions { ForegroundIntervalSeconds = 0.5 });
        coordinator.SetForegroundInterval(0.5);
        coordinator.SetForeground(true);

        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        await Assert.That(coordinator.Health.GetHealth(SourceNames.Gpu).LastError).IsNull();
        await Assert.That(store.Latest!.FindSourceState(SourceNames.Gpu)!.Status).IsEqualTo(SourceFreshness.Fresh);
    }

    [Test]
    public async Task C01_budget_token_observes_absolute_deadline_and_timeout_reason_is_visible()
    {
        var source = new FakeProcessSource { Cpu = Cpu() };
        source.Processes.Add(Raw(10, 0));
        var gpu = new TokenObservingGpuSource();
        var store = new SnapshotStore();
        using var coordinator = new SamplingCoordinator(
            new SamplingSources(source, Gpu: gpu),
            store,
            TimeProvider.System,
            new SamplingOptions { ForegroundIntervalSeconds = 0.5 });
        coordinator.SetForegroundInterval(0.5);
        coordinator.SetForeground(true);

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        stopwatch.Stop();

        await Assert.That(gpu.Calls).IsEqualTo(1);
        await Assert.That(gpu.CancelledByBudget).IsTrue().Because("an async source awaiting the budget token is cancelled at the source budget");
        await Assert.That(gpu.CancelElapsedMs).IsBetween(120d, 1500d).Because("the 500 ms interval has a 200 ms source budget");
        await Assert.That(stopwatch.ElapsedMilliseconds).IsLessThan(2000L);
        await Assert.That(coordinator.Health.GetHealth(SourceNames.Gpu).LastError).IsEqualTo("timeout");
        SourceSnapshotState state = store.Latest!.FindSourceState(SourceNames.Gpu)!;
        await Assert.That(state.ErrorCode).IsEqualTo("timeout");
        await Assert.That(state.Status).IsNotEqualTo(SourceFreshness.Fresh);
    }

    [Test]
    public async Task C01_dispose_during_inflight_sample_cancels_wait_and_completes_within_bounded_time()
    {
        var process = new FakeProcessSource { Cpu = Cpu() };
        process.Processes.Add(Raw(10, 0));
        using var release = new ManualResetEventSlim(false);
        var gpu = new BlockingGpuSource(release) { Block = true, Batch = Gpu(18d) };
        var store = new SnapshotStore();
        var coordinator = new SamplingCoordinator(
            new SamplingSources(process, Gpu: gpu),
            store,
            TimeProvider.System,
            new SamplingOptions { ForegroundIntervalSeconds = 0.5, SupplementaryPublishDelayMs = 5 });
        coordinator.SetForegroundInterval(0.5);
        coordinator.SetForeground(true);

        Task<bool> sample = coordinator.SampleOnceAsync();
        long waitDeadline = Environment.TickCount64 + 2000;
        while (gpu.Calls == 0 && Environment.TickCount64 < waitDeadline)
        {
            await Task.Delay(5);
        }

        await Assert.That(gpu.Calls).IsEqualTo(1);
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        coordinator.Dispose();
        stopwatch.Stop();
        await Assert.That(stopwatch.ElapsedMilliseconds).IsLessThan(4000L).Because("dispose waits boundedly for source shutdown and active operations");

        Exception? sampleFailure = null;
        bool sampleCompleted = false;
        try
        {
            sampleCompleted = await sample.WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            sampleFailure = ex;
        }

        await Assert.That(sampleCompleted || sampleFailure is OperationCanceledException or ObjectDisposedException).IsTrue()
            .Because("cancelling an in-flight sample must surface cancellation or completion instead of hanging");
        release.Set();
    }

    [Test]
    public async Task Blocking_source_does_not_delay_publication_and_keeps_last_real_value_stale()
    {
        var process = new FakeProcessSource { Cpu = Cpu() };
        process.Processes.Add(Raw(10, 0));
        using var release = new ManualResetEventSlim(false);
        var gpu = new BlockingGpuSource(release) { Batch = Gpu(33d) };
        var store = new SnapshotStore();
        using var coordinator = new SamplingCoordinator(
            new SamplingSources(process, Gpu: gpu),
            store,
            TimeProvider.System,
            new SamplingOptions { SupplementaryPublishDelayMs = 20 });

        // First sample succeeds normally (unblocked) so the source has a real previous value.
        gpu.Block = false;
        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        await Assert.That(store.Latest!.FindSourceState(SourceNames.Gpu)!.Status).IsEqualTo(SourceFreshness.Fresh);

        // Second sample blocks inside the worker (simulating a hung native call); publication
        // must still happen within the cutoff and keep the last real GPU value marked Stale.
        gpu.Block = true;
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        stopwatch.Stop();
        await Assert.That(stopwatch.ElapsedMilliseconds).IsLessThan(1500L);

        using (SnapshotLease lease = store.AcquireLatest()!)
        {
            ProcessSnapshot snapshot = lease.Snapshot;
            SourceSnapshotState nt = snapshot.FindSourceState(SourceNames.NtSnapshot)!;
            SourceSnapshotState gpuState = snapshot.FindSourceState(SourceNames.Gpu)!;
            await Assert.That(nt.Status).IsEqualTo(SourceFreshness.Fresh);
            await Assert.That(gpuState.Status).IsEqualTo(SourceFreshness.Stale);
            await Assert.That(gpuState.AgeMs).IsGreaterThanOrEqualTo(0L);
            await Assert.That(snapshot.System.Gpus).HasSingleItem();
            await Assert.That(snapshot.System.Gpus[0].UtilizationPercent.Value).IsCloseTo(33d, 0.001);
            await Assert.That(lease.Snapshot.Rows.Single(r => r.Pid == 10).GpuPercent!.Value).IsCloseTo(33d, 0.001);
        }

        // Releasing the blocked call produces a late real result, which triggers one coalesced
        // supplementary publish within the 50 ms window and becomes fresh without waiting a tick.
        using SnapshotLease baseLease = store.AcquireLatest()!;
        ProcessSnapshot baseSnapshot = baseLease.Snapshot;
        long publishCountBefore = store.PublishCount;
        release.Set();
        long deadline = Environment.TickCount64 + 2000;
        while (store.PublishCount == publishCountBefore && Environment.TickCount64 < deadline)
        {
            await Task.Delay(10);
        }

        await Assert.That(store.PublishCount).IsGreaterThan(publishCountBefore);
        await Assert.That(coordinator.Meters.SupplementaryPublishes).IsGreaterThanOrEqualTo(1L);
        using (SnapshotLease lease = store.AcquireLatest()!)
        {
            ProcessSnapshot snapshot = lease.Snapshot;
            await Assert.That(snapshot.FindSourceState(SourceNames.Gpu)!.Status).IsEqualTo(SourceFreshness.Fresh);
            await Assert.That(snapshot.System.Gpus).HasSingleItem();
            await Assert.That(snapshot.IsSharedOverlay).IsTrue();
            await Assert.That(snapshot.SharedBaseSequence).IsEqualTo(baseSnapshot.Sequence);
            await Assert.That(ReferenceEquals(snapshot.Columns.CpuPercents, baseSnapshot.Columns.CpuPercents)).IsTrue().Because("supplementary publish borrows NT-derived columns from the base snapshot");
            await Assert.That(ReferenceEquals(snapshot.Columns.GpuPercents, baseSnapshot.Columns.GpuPercents)).IsFalse().Because("GPU overlay columns are independent blocks");
            await Assert.That(coordinator.Meters.ColumnCopyMs.Count).IsEqualTo(0);
            await Assert.That(coordinator.Meters.SharedOverlayPublishes).IsGreaterThanOrEqualTo(1L);
            await Assert.That(coordinator.Pool.SharedRentals).IsGreaterThanOrEqualTo(1);
        }
    }

    [Test]
    public async Task Late_completion_after_tick_cutoff_is_accepted_when_worker_start_lag_shortens_attempt_elapsed()
    {
        var time = new ManualTimeProvider();
        var meter = new PerformanceMeters().GetSourceMeter(SourceNames.Gpu);
        using var done = new ManualResetEventSlim(false);
        SourceCompletion? completion = null;
        using var worker = new SourceWorker<GpuBatch>(
            0,
            SourceNames.Gpu,
            _ =>
            {
                time.Advance(TimeSpan.FromMilliseconds(320));
                return ValueTask.FromResult(Result<GpuBatch>.Success(Gpu(33d)));
            },
            baseline: null,
            time,
            meter,
            (_, completed) =>
            {
                completion = completed;
                done.Set();
            });
        worker.Start();
        long tickStartMs = (long)Math.Round(time.GetTimestamp() * 1000d / time.TimestampFrequency);
        worker.Trigger(
            tickSequence: 2,
            budgetMs: 300,
            tickStartMonotonicMs: tickStartMs - 150,
            cutoffMs: 400);

        await Assert.That(done.Wait(TimeSpan.FromSeconds(2))).IsTrue();
        await Assert.That(completion!.Success).IsTrue()
            .Because("completion after the tick cutoff is a late recovery even when worker start lag makes the attempt elapsed shorter than the cutoff");
        await Assert.That(completion.ErrorCode).IsNull();
        await Assert.That(completion.TickSequence).IsEqualTo(2);
    }

    [Test]
    public async Task Over_budget_in_flight_source_is_excluded_from_later_tick_waits_and_marks_timeout()
    {
        var process = new FakeProcessSource { Cpu = Cpu() };
        process.Processes.Add(Raw(10, 0));
        using var release = new ManualResetEventSlim(false);
        var gpu = new BlockingGpuSource(release) { Block = true, Batch = Gpu(21d) };
        var store = new SnapshotStore();
        using var coordinator = new SamplingCoordinator(
            new SamplingSources(process, Gpu: gpu),
            store,
            TimeProvider.System,
            new SamplingOptions { ForegroundIntervalSeconds = 0.5, SupplementaryPublishDelayMs = 10 });
        coordinator.SetForegroundInterval(0.5);

        // First tick waits until cutoff because the source is still in-flight on its first attempt.
        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        await Assert.That(coordinator.Health.GetHealth(SourceNames.Gpu).LastError).IsEqualTo("timeout");

        // Second tick must not wait another cutoff for the same busy single-flight source.
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        stopwatch.Stop();
        await Assert.That(stopwatch.ElapsedMilliseconds).IsLessThan(180L).Because("a busy source is excluded from the per-tick wait set");
        await Assert.That(store.Latest!.FindSourceState(SourceNames.Gpu)!.Status).IsNotEqualTo(SourceFreshness.Fresh);

        release.Set();
        for (int i = 0; i < 200 && store.Latest!.FindSourceState(SourceNames.Gpu)!.Status != SourceFreshness.Fresh; i++)
        {
            await Task.Delay(10);
        }

        await Assert.That(store.Latest!.FindSourceState(SourceNames.Gpu)!.Status).IsEqualTo(SourceFreshness.Fresh);
    }

    [Test]
    public async Task Half_second_cadence_publishes_at_cutoff_without_per_tick_threads_and_coalesces_triggers()
    {
        var process = new FakeProcessSource { Cpu = Cpu() };
        process.Processes.Add(Raw(10, 0));
        var gpu = new ThreadRecordingGpuSource();
        var store = new SnapshotStore();
        using var coordinator = new SamplingCoordinator(
            new SamplingSources(process, Gpu: gpu),
            store,
            TimeProvider.System,
            new SamplingOptions { ForegroundIntervalSeconds = 0.5, SupplementaryPublishDelayMs = 10 });
        coordinator.SetForegroundInterval(0.5);
        coordinator.SetForeground(true);
        await Assert.That(coordinator.IntervalMilliseconds).IsEqualTo(500);

        for (int i = 0; i < 12; i++)
        {
            await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        }

        // Every trigger was handled by the same resident worker thread (never a per-tick thread).
        await Assert.That(gpu.Calls).IsEqualTo(12);
        await Assert.That(gpu.WorkerThreadIds.Distinct().Count()).IsEqualTo(1);
        await Assert.That(gpu.WorkerThreadIds[0]).IsNotEqualTo(Environment.CurrentManagedThreadId);
        await Assert.That(store.Latest!.FindSourceState(SourceNames.Gpu)!.Status).IsEqualTo(SourceFreshness.Fresh);
    }

    [Test]
    public async Task Single_flight_mailbox_coalesces_triggers_while_source_is_in_flight()
    {
        var process = new FakeProcessSource { Cpu = Cpu() };
        process.Processes.Add(Raw(10, 0));
        using var release = new ManualResetEventSlim(false);
        var gpu = new BlockingGpuSource(release) { Block = true };
        var store = new SnapshotStore();
        using var coordinator = new SamplingCoordinator(
            new SamplingSources(process, Gpu: gpu),
            store,
            TimeProvider.System,
            new SamplingOptions { ForegroundIntervalSeconds = 0.5, SupplementaryPublishDelayMs = 10 });
        coordinator.SetForegroundInterval(0.5);

        // Tick 1 blocks in the worker; ticks 2 and 3 coalesce into one pending trigger; tick 4
        // replaces the pending trigger with the latest one.
        await coordinator.SampleOnceAsync();
        await coordinator.SampleOnceAsync();
        await coordinator.SampleOnceAsync();
        await coordinator.SampleOnceAsync();
        await Assert.That(gpu.Calls).IsEqualTo(1);
        await Assert.That(coordinator.Meters.GetSourceMeter(SourceNames.Gpu).CoalescedTriggers).IsGreaterThanOrEqualTo(2L);

        release.Set();
        for (int i = 0; i < 200 && gpu.Calls < 2; i++)
        {
            await Task.Delay(10);
        }

        await Assert.That(gpu.Calls).IsEqualTo(2);
        await Assert.That(gpu.Calls).IsLessThan(4);
        // The late result is merged through the asynchronous supplementary publish path.
        for (int i = 0; i < 100 && store.Latest!.FindSourceState(SourceNames.Gpu)!.Status != SourceFreshness.Fresh; i++)
        {
            await Task.Delay(10);
        }

        await Assert.That(store.Latest!.FindSourceState(SourceNames.Gpu)!.Status).IsEqualTo(SourceFreshness.Fresh);
    }

    [Test]
    public async Task Meters_record_segment_timings_and_sampling_allocation_without_negative_values()
    {
        var process = new FakeProcessSource { Cpu = Cpu() };
        process.Processes.Add(Raw(10, 0));
        var meters = new PerformanceMeters();
        var store = new SnapshotStore();
        using var coordinator = new SamplingCoordinator(
            new SamplingSources(process),
            store,
            TimeProvider.System,
            new SamplingOptions(),
            meters: meters);

        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        await Assert.That(meters.SamplingAllocatedBytes).IsGreaterThanOrEqualTo(0);
        await Assert.That(meters.BuildColumnsMs.Count).IsGreaterThan(0);
        await Assert.That(meters.ColumnCopyMs.Count).IsEqualTo(0).Because("regular NT sampling publishes the immutable base snapshot without a full-table copy");
        await Assert.That(meters.SharedOverlayPublishes).IsEqualTo(0);
        await Assert.That(meters.PublishMs.Count).IsGreaterThan(0);
        await Assert.That(meters.SourceMs.Count).IsGreaterThan(0);
        await Assert.That(meters.SnapshotMs.Count).IsGreaterThan(0);

        string diagnostics = meters.FormatDiagnostics();
        await Assert.That(diagnostics).Contains("Build columns P95");
        await Assert.That(diagnostics).Contains("SQLite query P95");
        string sourceDiagnostics = meters.FormatSourceDiagnostics();
        await Assert.That(sourceDiagnostics).Contains("sampling.buildColumnsP95Ms=");
        await Assert.That(sourceDiagnostics).Contains("sampling.publishP95Ms=");
    }

    [Test]
    public async Task C05_latest_version_channel_coalesces_while_slow_ui_handler_is_blocked()
    {
        var process = new FakeProcessSource { Cpu = Cpu() };
        process.Processes.Add(Raw(10, 0));
        var store = new SnapshotStore();
        using var coordinator = new SamplingCoordinator(
            new SamplingSources(process),
            store,
            TimeProvider.System,
            new SamplingOptions());
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        var observed = new List<long>();
        int calls = 0;
        coordinator.SnapshotVersionPublished += sequence =>
        {
            lock (observed)
            {
                observed.Add(sequence);
            }

            if (Interlocked.Increment(ref calls) == 1)
            {
                entered.Set();
                release.Wait();
            }
        };

        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        await Assert.That(entered.Wait(TimeSpan.FromSeconds(2))).IsTrue();
        for (int i = 0; i < 5; i++)
        {
            await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        }

        long latestSequence = store.Latest!.Sequence;
        release.Set();
        await coordinator.FlushUiNotificationsAsync();
        long[] snapshot;
        lock (observed)
        {
            snapshot = observed.ToArray();
        }

        await Assert.That(snapshot.Length).IsBetween(2, 3).Because("latest UI notifications are coalesced to one pending sequence");
        await Assert.That(snapshot[0]).IsLessThan(snapshot[^1]);
        await Assert.That(snapshot[^1]).IsEqualTo(latestSequence);
        await Assert.That(coordinator.VersionNotificationCoalesced).IsGreaterThanOrEqualTo(4L);
    }

    [Test]
    public async Task Blocking_observer_does_not_delay_sampling_or_hold_the_publish_gate()
    {
        var process = new FakeProcessSource { Cpu = Cpu() };
        process.Processes.Add(Raw(10, 0));
        var store = new SnapshotStore();
        using var coordinator = new SamplingCoordinator(
            new SamplingSources(process),
            store,
            TimeProvider.System,
            new SamplingOptions());
        using var release = new ManualResetEventSlim(false);
        int observed = 0;
        coordinator.SnapshotPublished += _ =>
        {
            Interlocked.Increment(ref observed);
            release.Wait();
        };

        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        double elapsedMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        // The observer is blocked, yet the sampling call returns immediately.
        await Assert.That(elapsedMs).IsLessThan(2000d);
        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();

        release.Set();
        await coordinator.FlushNotificationsAsync();
        await Assert.That(Volatile.Read(ref observed)).IsGreaterThanOrEqualTo(1);
        using SnapshotLease latest = store.AcquireLatest()!;
        await Assert.That(latest.Snapshot.Sequence).IsGreaterThanOrEqualTo(2);
    }

    [Test]
    public async Task Exception_and_never_returning_sources_do_not_block_other_sources_or_fake_zero()
    {
        var process = new FakeProcessSource { Cpu = Cpu() };
        process.Processes.Add(Raw(10, 0));
        var gpu = new ThrowingGpuSource();
        using var release = new ManualResetEventSlim(false);
        var network = new NeverReturningNetworkSource(release);
        var store = new SnapshotStore();
        using var coordinator = new SamplingCoordinator(
            new SamplingSources(process, Gpu: gpu, Network: network),
            store,
            TimeProvider.System,
            new SamplingOptions { SupplementaryPublishDelayMs = 10 });

        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        using SnapshotLease lease = store.AcquireLatest()!;
        ProcessSnapshot snapshot = lease.Snapshot;
        await Assert.That(snapshot.FindSourceState(SourceNames.NtSnapshot)!.Status).IsEqualTo(SourceFreshness.Fresh);
        await Assert.That(snapshot.FindSourceState(SourceNames.Gpu)!.Status).IsEqualTo(SourceFreshness.Unavailable);
        await Assert.That(snapshot.FindSourceState(SourceNames.Network)!.Status).IsEqualTo(SourceFreshness.Unavailable);
        await Assert.That(snapshot.System.NetworkAdapters).IsEmpty();
        await Assert.That(snapshot.Rows.Single(r => r.Pid == 10).NetworkMbps).IsNull();
        await Assert.That(snapshot.Rows.Single(r => r.Pid == 10).GpuPercent).IsNull();
        await Assert.That(snapshot.Sources).Contains(s => s.SourceName == SourceNames.Gpu && s.State == SourceState.Degraded);
        await Assert.That(coordinator.Health.GetHealth(SourceNames.Gpu).LastError).IsEqualTo("InvalidOperationException");
        release.Set();
    }

    [Test]
    public async Task Source_recovery_resets_rate_baseline_and_first_valid_sample_is_na()
    {
        var time = new ManualTimeProvider();
        var process = new FakeProcessSource { Cpu = Cpu() };
        process.Processes.Add(Raw(10, 0));
        var store = new SnapshotStore();
        using var coordinator = new SamplingCoordinator(
            new SamplingSources(process),
            store,
            time,
            new SamplingOptions { SupplementaryPublishDelayMs = 0 });

        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        using (SnapshotLease lease = store.AcquireLatest()!)
        {
            await Assert.That(lease.Snapshot.Rows.Single(r => r.Pid == 10).CpuPercent).IsNull();
        }

        time.Advance(TimeSpan.FromSeconds(1));
        process.Processes[0] = Raw(10, 10_000_000);
        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        using (SnapshotLease lease = store.AcquireLatest()!)
        {
            await Assert.That(lease.Snapshot.Rows.Single(r => r.Pid == 10).CpuPercent!.Value).IsCloseTo(25d, 0.001);
        }

        // Failure keeps the previous snapshot and resets the baseline (backoff 1 s).
        time.Advance(TimeSpan.FromSeconds(1));
        process.Error = "nt failed";
        await Assert.That(await coordinator.SampleOnceAsync()).IsFalse();
        await Assert.That(await coordinator.SampleOnceAsync()).IsFalse();
        int callsAfterFailure = process.Calls;

        time.Advance(TimeSpan.FromSeconds(2));
        process.Error = null;
        process.Processes[0] = Raw(10, 20_000_000);
        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        await Assert.That(process.Calls).IsEqualTo(callsAfterFailure + 1);
        using (SnapshotLease lease = store.AcquireLatest()!)
        {
            ProcessSnapshot snapshot = lease.Snapshot;
            await Assert.That(snapshot.FindSourceState(SourceNames.NtSnapshot)!.Status).IsEqualTo(SourceFreshness.Fresh);
            await Assert.That(snapshot.Rows.Single(r => r.Pid == 10).CpuPercent).IsNull();
            await Assert.That(snapshot.Sources).Contains(s => s.SourceName == SourceNames.NtSnapshot && s.State == SourceState.Healthy);
        }

        time.Advance(TimeSpan.FromSeconds(1));
        process.Processes[0] = Raw(10, 30_000_000);
        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        using (SnapshotLease lease = store.AcquireLatest()!)
        {
            await Assert.That(lease.Snapshot.Rows.Single(r => r.Pid == 10).CpuPercent!.Value).IsCloseTo(25d, 0.001);
        }
    }

    [Test]
    public async Task Pause_resume_resets_baseline_and_rate_uses_real_source_elapsed_time()
    {
        var time = new ManualTimeProvider();
        var process = new FakeProcessSource { Cpu = Cpu() };
        process.Processes.Add(Raw(10, 0));
        var store = new SnapshotStore();
        using var coordinator = new SamplingCoordinator(
            new SamplingSources(process),
            store,
            time,
            new SamplingOptions { SupplementaryPublishDelayMs = 0 });

        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        time.Advance(TimeSpan.FromSeconds(1));
        process.Processes[0] = Raw(10, 10_000_000);
        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();

        // Two seconds between actual reads: rate = ΔCPU / (Δwall × N) × 100 using real elapsed
        // (10M ticks = 1 s CPU over 2 s wall × 4 logical = 12.5%), not the nominal 1 s interval.
        time.Advance(TimeSpan.FromSeconds(2));
        process.Processes[0] = Raw(10, 20_000_000);
        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        using (SnapshotLease lease = store.AcquireLatest()!)
        {
            await Assert.That(lease.Snapshot.Rows.Single(r => r.Pid == 10).CpuPercent!.Value).IsCloseTo(12.5d, 0.001);
            SourceSnapshotState nt = lease.Snapshot.FindSourceState(SourceNames.NtSnapshot)!;
            await Assert.That(nt.Status).IsEqualTo(SourceFreshness.Fresh);
            await Assert.That(nt.SampledAtUnixMs).IsEqualTo(lease.Snapshot.TimestampUnixMs);
            await Assert.That(nt.SampledCompletedAtMonotonicMs).IsGreaterThanOrEqualTo(nt.SampledStartedAtMonotonicMs);
            await Assert.That(nt.ExpectedIntervalMs).IsEqualTo(1000L);
            await Assert.That(nt.StaleAfterMs).IsEqualTo(2500L);
            await Assert.That(nt.UnavailableAfterMs).IsEqualTo(10000L);
        }

        // Pausing and resuming resets the baseline: the first sample after resume is N/A.
        coordinator.SetPaused(true);
        coordinator.SetPaused(false);
        time.Advance(TimeSpan.FromSeconds(1));
        process.Processes[0] = Raw(10, 30_000_000);
        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        using (SnapshotLease lease = store.AcquireLatest()!)
        {
            await Assert.That(lease.Snapshot.Rows.Single(r => r.Pid == 10).CpuPercent).IsNull();
        }
    }

    [Test]
    public async Task Snapshot_store_keeps_only_latest_and_ui_consumes_latest_without_backlog()
    {
        var process = new FakeProcessSource { Cpu = Cpu() };
        process.Processes.Add(Raw(10, 0));
        var store = new SnapshotStore();
        using var coordinator = new SamplingCoordinator(
            new SamplingSources(process),
            store,
            TimeProvider.System,
            new SamplingOptions { PoolCapacity = 2 });
        var acquired = new List<ProcessSnapshot>();
        for (int i = 0; i < 6; i++)
        {
            await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
            using SnapshotLease latest = store.AcquireLatest()!;
            acquired.Add(latest.Snapshot);
            await Assert.That(latest.Snapshot.Sequence).IsEqualTo(i + 1L);
        }

        // No historical snapshot queue exists: the store only holds the latest snapshot and the
        // coordinator keeps one shared-base reference for overlay/replay publishes.
        await Assert.That(ReferenceEquals(store.Latest, acquired[^1])).IsTrue();
        await Assert.That(store.Latest!.RefCount).IsEqualTo(2).Because("the store and the shared base snapshot reference are the only owners");
        await Assert.That(coordinator.Pool.Outstanding).IsEqualTo(1);
        await Assert.That(coordinator.Meters.LeaseLeaks).IsEqualTo(0);
    }

    [Test]
    public async Task Shared_overlay_snapshots_share_arrays_and_return_pooled_resources()
    {
        var pool = new SnapshotPool(2);
        ProcessSnapshot baseSnapshot = pool.Rent(10, 1_000, 2_000, 8);
        for (int i = 0; i < 3; i++)
        {
            baseSnapshot.Columns.Keys[i] = new ProcessKey((uint)(i + 1), 100 + i);
            baseSnapshot.Columns.Names[i] = "app" + i;
            baseSnapshot.Columns.GroupKeys[i] = "g" + i;
            baseSnapshot.Columns.CpuPercents[i] = 12.5;
            baseSnapshot.Columns.GpuPercents[i] = null;
            baseSnapshot.Columns.GpuEngines[i] = null;
        }

        baseSnapshot.SetCount(3);
        ProcessSnapshot overlay = pool.RentSharedOverlay(11, 1_100, 2_100, baseSnapshot, 3);
        await Assert.That(overlay.IsSharedOverlay).IsTrue();
        await Assert.That(overlay.SharedBaseSequence).IsEqualTo(10L);
        await Assert.That(overlay.Columns.IsSharedOverlay).IsTrue();
        await Assert.That(ReferenceEquals(overlay.Columns.Names, baseSnapshot.Columns.Names)).IsTrue();
        await Assert.That(ReferenceEquals(overlay.Columns.CpuPercents, baseSnapshot.Columns.CpuPercents)).IsTrue();
        await Assert.That(ReferenceEquals(overlay.Columns.GroupKeys, baseSnapshot.Columns.GroupKeys)).IsFalse().Because("WorkUnit grouping columns are overlay-owned");
        await Assert.That(ReferenceEquals(overlay.Columns.GpuPercents, baseSnapshot.Columns.GpuPercents)).IsFalse().Because("GPU columns are overlay-owned");
        await Assert.That(ReferenceEquals(overlay.Columns.GpuEngines, baseSnapshot.Columns.GpuEngines)).IsFalse();
        await Assert.That(ReferenceEquals(overlay.Columns.Powers, baseSnapshot.Columns.Powers)).IsFalse();
        await Assert.That(ReferenceEquals(overlay.Columns.NetworkMbps, baseSnapshot.Columns.NetworkMbps)).IsFalse();

        overlay.Columns.GpuPercents[0] = 51d;
        overlay.Columns.GpuEngines[0] = "3D";
        overlay.Columns.GroupKeys[0] = "overlay";
        await Assert.That(baseSnapshot.Columns.GpuPercents[0]).IsNull();
        await Assert.That(baseSnapshot.Columns.GpuEngines[0]).IsNull();
        await Assert.That(baseSnapshot.Columns.GroupKeys[0]).IsEqualTo("g0").Because("overlay writes never mutate shared base arrays");
        await Assert.That(pool.Outstanding).IsEqualTo(2);
        await Assert.That(pool.SharedRentals).IsEqualTo(1);

        baseSnapshot.Release();
        overlay.Release();
        await Assert.That(pool.Outstanding).IsEqualTo(0);
        await Assert.That(pool.Available).IsEqualTo(1);
        await Assert.That(baseSnapshot.RefCount).IsEqualTo(0);
        await Assert.That(overlay.Columns.IsSharedOverlay).IsFalse();
        await Assert.That(overlay.Columns.Capacity).IsEqualTo(0);

        ProcessSnapshot reused = pool.Rent(12, 1_200, 2_200, 8);
        await Assert.That(ReferenceEquals(reused, baseSnapshot)).IsTrue();
        await Assert.That(reused.Columns.Names[0]).IsNull();
        reused.Release();
        await Assert.That(pool.Outstanding).IsEqualTo(0);
    }

    [Test]
    public async Task Diagnostics_cover_duration_percentiles_start_lag_ages_and_counters()
    {
        var process = new FakeProcessSource { Cpu = Cpu() };
        process.Processes.Add(Raw(10, 0));
        var store = new SnapshotStore();
        var meters = new PerformanceMeters();
        using var coordinator = new SamplingCoordinator(
            new SamplingSources(process),
            store,
            TimeProvider.System,
            new SamplingOptions { SupplementaryPublishDelayMs = 0 },
            meters: meters);
        await coordinator.SampleOnceAsync();
        await coordinator.SampleOnceAsync();

        SourceMeter ntMeter = meters.GetSourceMeter(SourceNames.NtSnapshot);
        await Assert.That(ntMeter.DurationMs.Count).IsEqualTo(2);
        await Assert.That(ntMeter.StartLagMs.Count).IsEqualTo(2);
        await Assert.That(ntMeter.FreshAgeMs.Count).IsEqualTo(2);
        string probe = meters.FormatSourceDiagnostics();
        await Assert.That(probe).Contains("source.nt-snapshot.durationP50Ms=");
        await Assert.That(probe).Contains("source.nt-snapshot.durationP95Ms=");
        await Assert.That(probe).Contains("source.nt-snapshot.durationP99Ms=");
        await Assert.That(probe).Contains("source.nt-snapshot.startLagP95Ms=");
        await Assert.That(probe).Contains("source.nt-snapshot.freshAgeP95Ms=");
        await Assert.That(probe).Contains("source.nt-snapshot.droppedTicks=");
        await Assert.That(probe).Contains("source.nt-snapshot.coalescedTriggers=");
        await Assert.That(probe).Contains("source.nt-snapshot.staleSamples=");
        await Assert.That(probe).Contains("source.nt-snapshot.baselineResets=");
        await Assert.That(probe).Contains("sampling.droppedTicks=0");
        string diagnostics = meters.FormatDiagnostics();
        await Assert.That(diagnostics).Contains("Source nt-snapshot: P50 ");
    }

    [Test]
    public async Task Snapshot_tail_appends_bluetooth_metrics_without_bluetooth_worker_or_state_entry()
    {
        var process = new FakeProcessSource { Cpu = Cpu() };
        process.Processes.Add(Raw(10, 0));
        var store = new SnapshotStore();
        var bluetooth = new FakeBluetoothSource
        {
            Metrics = new BluetoothMetrics
            {
                IsPresent = true,
                RadioState = BluetoothRadioState.On,
                AdapterName = "Test BT",
                Address = "AA:BB:CC:DD:EE:FF",
                Manufacturer = "Intel",
                Connectable = true,
                Discoverable = false,
                Devices = [new BluetoothDeviceMetrics("Headphones", "11:22:33:44:55:66", BluetoothDeviceCategory.Audio, false, true, 86)],
            },
        };
        using var coordinator = new SamplingCoordinator(
            new SamplingSources(process, Bluetooth: bluetooth),
            store,
            new ManualTimeProvider(),
            new SamplingOptions { SupplementaryPublishDelayMs = 0 });
        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        using (SnapshotLease lease = store.AcquireLatest()!)
        {
            ProcessSnapshot snapshot = lease.Snapshot;
            await Assert.That(snapshot.System.Bluetooth.IsPresent).IsTrue();
            await Assert.That(snapshot.System.Bluetooth.Devices).HasSingleItem();
            await Assert.That(snapshot.System.Bluetooth.Devices[0].BatteryPercent).IsEqualTo((int?)86);
            await Assert.That(snapshot.SourceStates.Any(s => s.SourceName == SourceNames.Bluetooth)).IsFalse().Because("Bluetooth stays an on-demand TTL source outside the per-tick worker set");
            await Assert.That(snapshot.Sources.Any(s => s.SourceName == SourceNames.Bluetooth)).IsFalse();
        }

        await Assert.That(bluetooth.Reads).IsEqualTo(1);
        await Assert.That(bluetooth.ActiveChanges).IsEqualTo(0);

        // Without a Bluetooth source the tail field stays the default Unavailable value.
        var store2 = new SnapshotStore();
        using var coordinator2 = new SamplingCoordinator(new SamplingSources(process), store2, new ManualTimeProvider(), new SamplingOptions { SupplementaryPublishDelayMs = 0 });
        await Assert.That(await coordinator2.SampleOnceAsync()).IsTrue();
        using (SnapshotLease lease = store2.AcquireLatest()!)
        {
            await Assert.That(lease.Snapshot.System.Bluetooth.IsPresent).IsFalse();
            await Assert.That(lease.Snapshot.System.Bluetooth.RadioState).IsEqualTo(BluetoothRadioState.Unknown);
            await Assert.That(lease.Snapshot.System.Bluetooth.Devices).IsEmpty();
        }
    }

    [Test]
    public async Task Returning_to_foreground_wakes_sampling_loop_and_realigns_realtime_cadence()
    {
        var process = new FakeProcessSource { Cpu = Cpu() };
        process.Processes.Add(Raw(10, 0));
        var store = new SnapshotStore();
        using var coordinator = new SamplingCoordinator(
            new SamplingSources(process),
            store,
            TimeProvider.System,
            new SamplingOptions
            {
                ForegroundIntervalSeconds = 1,
                BackgroundIntervalSeconds = 5,
                SupplementaryPublishDelayMs = 0,
            });
        coordinator.SetForeground(false);
        using var cts = new CancellationTokenSource();
        Task loop = coordinator.RunAsync(cts.Token);
        long deadline = Environment.TickCount64 + 2000;
        while (store.PublishCount < 1 && Environment.TickCount64 < deadline)
        {
            await Task.Delay(10);
        }

        await Assert.That(store.PublishCount).IsGreaterThanOrEqualTo(1L);
        // The loop is now sleeping on the 5 s background deadline.
        await Task.Delay(120);
        long before = store.PublishCount;
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        coordinator.SetForeground(true);
        deadline = Environment.TickCount64 + 2000;
        while (store.PublishCount == before && Environment.TickCount64 < deadline)
        {
            await Task.Delay(10);
        }

        stopwatch.Stop();
        await Assert.That(store.PublishCount).IsGreaterThan(before).Because("becoming visible must wake the loop immediately instead of waiting the 5 s background delay");
        await Assert.That(stopwatch.ElapsedMilliseconds).IsLessThan(700L);

        cts.Cancel();
        await loop;
        await Assert.That(coordinator.IntervalMilliseconds).IsEqualTo(1000);
    }

    [Test]
    public async Task Half_second_run_loop_publishes_continuously_with_stable_worker_threads()
    {
        var process = new FakeProcessSource { Cpu = Cpu() };
        process.Processes.Add(Raw(10, 0));
        var gpu = new ThreadRecordingGpuSource();
        var store = new SnapshotStore();
        using var coordinator = new SamplingCoordinator(
            new SamplingSources(process, Gpu: gpu),
            store,
            TimeProvider.System,
            new SamplingOptions { ForegroundIntervalSeconds = 0.5, SupplementaryPublishDelayMs = 10 });
        coordinator.SetForegroundInterval(0.5);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(1700));
        await coordinator.RunAsync(cts.Token);

        await Assert.That(store.PublishCount).IsGreaterThanOrEqualTo(3L);
        await Assert.That(gpu.Calls).IsGreaterThanOrEqualTo(3);
        await Assert.That(gpu.WorkerThreadIds.Distinct().Count()).IsEqualTo(1);
        await Assert.That(coordinator.Meters.DroppedTicks).IsEqualTo(0L);
        using SnapshotLease lease = store.AcquireLatest()!;
        await Assert.That(lease.Snapshot.FindSourceState(SourceNames.NtSnapshot)!.Status).IsEqualTo(SourceFreshness.Fresh);
        await Assert.That(lease.Snapshot.FindSourceState(SourceNames.Gpu)!.Status).IsEqualTo(SourceFreshness.Fresh);
    }

    private sealed class FakeBluetoothSource : IBluetoothSource
    {
        public BluetoothMetrics Metrics { get; set; } = BluetoothMetrics.Unavailable;

        public int Reads { get; private set; }

        public int ActiveChanges { get; private set; }

        public ValueTask<Result<BluetoothMetrics>> ReadAsync(CancellationToken cancellationToken = default)
        {
            Reads++;
            return ValueTask.FromResult(Result<BluetoothMetrics>.Success(Metrics));
        }

        public void SetActive(bool active) => ActiveChanges++;

        public void Dispose()
        {
        }
    }

    private sealed class OverBudgetSyncGpuSource : IGpuSource
    {
        private readonly TimeSpan _delay;

        public OverBudgetSyncGpuSource(TimeSpan delay) => _delay = delay;

        public ValueTask<Result<GpuBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            if (_delay > TimeSpan.Zero)
            {
                Thread.Sleep(_delay);
            }

            return ValueTask.FromResult(Result<GpuBatch>.Success(Gpu(11d)));
        }
    }

    private sealed class SyncPrefixDelayedGpuSource : IGpuSource
    {
        private readonly TimeSpan _syncPrefix;
        private readonly TimeSpan _asyncTail;

        public SyncPrefixDelayedGpuSource(TimeSpan syncPrefix, TimeSpan asyncTail)
        {
            _syncPrefix = syncPrefix;
            _asyncTail = asyncTail;
        }

        public int Calls;

        public async ValueTask<Result<GpuBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Calls);
            if (_syncPrefix > TimeSpan.Zero)
            {
                Thread.Sleep(_syncPrefix);
            }

            await Task.Delay(_asyncTail, cancellationToken).ConfigureAwait(false);
            return Result<GpuBatch>.Success(Gpu(12d));
        }
    }

    private sealed class TokenObservingGpuSource : IGpuSource
    {
        private int _calls;
        private int _cancelled;
        private long _cancelElapsedMs;

        public int Calls => Volatile.Read(ref _calls);

        public bool CancelledByBudget => Volatile.Read(ref _cancelled) == 1;

        public double CancelElapsedMs => Interlocked.Read(ref _cancelElapsedMs);

        public async ValueTask<Result<GpuBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                Interlocked.Exchange(ref _cancelElapsedMs, stopwatch.ElapsedMilliseconds);
                Volatile.Write(ref _cancelled, 1);
                throw;
            }

            return Result<GpuBatch>.Success(Gpu(13d));
        }
    }

    private sealed class CancellableSlowGpuSource : IGpuSource
    {
        private readonly TimeSpan _delay;

        public CancellableSlowGpuSource(TimeSpan delay) => _delay = delay;

        public async ValueTask<Result<GpuBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            await Task.Delay(_delay, cancellationToken).ConfigureAwait(false);
            return Result<GpuBatch>.Success(Gpu(1d));
        }
    }

    private sealed class BlockingGpuSource : IGpuSource
    {
        private readonly ManualResetEventSlim _release;

        public BlockingGpuSource(ManualResetEventSlim release) => _release = release;

        public volatile bool Block;

        public GpuBatch Batch { get; set; } = Gpu();

        public int Calls;

        public ValueTask<Result<GpuBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Calls);
            if (Block)
            {
                _release.Wait();
            }

            return ValueTask.FromResult(Result<GpuBatch>.Success(Batch));
        }
    }

    private sealed class NeverReturningNetworkSource : INetworkSource
    {
        private readonly ManualResetEventSlim _release;

        public NeverReturningNetworkSource(ManualResetEventSlim release) => _release = release;

        public ValueTask<Result<IReadOnlyList<NetworkAdapterMetrics>>> ReadAsync(CancellationToken cancellationToken = default)
        {
            _release.Wait();
            return ValueTask.FromResult(Result<IReadOnlyList<NetworkAdapterMetrics>>.Failure(WinTaskErrorCodes.SourceFailed, "released", "network"));
        }
    }

    private sealed class ThrowingGpuSource : IGpuSource
    {
        public ValueTask<Result<GpuBatch>> ReadAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("boom");
    }

    private sealed class ThreadRecordingGpuSource : IGpuSource
    {
        public List<int> WorkerThreadIds { get; } = [];

        public int Calls => WorkerThreadIds.Count;

        public ValueTask<Result<GpuBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            WorkerThreadIds.Add(Environment.CurrentManagedThreadId);
            return ValueTask.FromResult(Result<GpuBatch>.Success(Gpu(12d)));
        }
    }
}
