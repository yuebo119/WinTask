using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine.Tests;

public sealed class EngineCoreTests
{
    private static RawProcessSample Raw(
        uint pid,
        string name,
        long cpuTicks = 0,
        long read = 0,
        long write = 0,
        uint parent = 0,
        bool isProtected = false,
        int threads = 4,
        int handles = 100,
        long cycleTime = 0,
        long other = 0,
        long readOps = 0,
        long writeOps = 0,
        long otherOps = 0,
        bool efficiency = false,
        bool hung = false,
        bool is32Bit = false)
    {
        return new RawProcessSample(
            new ProcessKey(pid, 10_000 + pid),
            parent,
            name,
            $@"C:\Program Files\App\{name}",
            cpuTicks,
            threads,
            handles,
            8,
            1,
            100L * 1024 * 1024,
            120L * 1024 * 1024,
            150L * 1024 * 1024,
            read,
            write,
            other,
            readOps,
            writeOps,
            otherOps,
            isProtected,
            false,
            efficiency,
            false,
            CycleTime: cycleTime,
            IsHung: hung,
            Is32Bit: is32Bit);
    }

    [Test]
    public async Task Pid_zero_idle_row_is_excluded_at_capture_boundary_and_counts_use_real_processes()
    {
        var source = new FakeProcessSource { Cpu = CpuMetrics(logical: 4) };
        source.Processes.Add(Raw(10, "app.exe"));
        source.Processes.Add(new RawProcessSample(
            new ProcessKey(0, 0),
            0,
            "System Idle Process",
            null,
            99_000_000,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            true,
            false,
            false,
            false,
            false,
            null,
            null));
        var store = new SnapshotStore();
        using var coordinator = new SamplingCoordinator(
            new SamplingSources(source),
            store,
            TimeProvider.System,
            new SamplingOptions());

        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        using SnapshotLease lease = store.AcquireLatest()!;
        ProcessSnapshot snapshot = lease.Snapshot;
        await Assert.That(snapshot.Count).IsEqualTo(1);
        await Assert.That(snapshot.ProcessCountExcludingIdle).IsEqualTo(1);
        await Assert.That(snapshot.System.Cpu.ProcessCount).IsEqualTo(1);
        await Assert.That(snapshot.Rows.Any(row => row.Pid == 0)).IsFalse();
        await Assert.That(snapshot.Rows.Single().Pid).IsEqualTo(10);
    }

    [Test]
    public async Task Metrics_tracker_reports_na_on_first_sample_and_rates_on_second()
    {
        var tracker = new ProcessMetricsTracker();
        var batch = new RawProcessBatch([Raw(10, "app.exe", cpuTicks: 1_000_000)], CpuMetrics(logical: 4), MemorySystemMetrics.Unavailable, 1, 1);
        ProcessRow[] first = tracker.BuildRows(batch, null, null, null, deltaSeconds: 0);
        await Assert.That(first).HasSingleItem();
        await Assert.That(first[0].CpuPercent).IsNull();
        await Assert.That(first[0].DiskBytesPerSecond).IsNull();
        await Assert.That(first[0].NetworkMbps).IsNull();
        await Assert.That(first[0].GpuPercent).IsNull();
        await Assert.That(first[0].MemoryBytes).IsEqualTo(100L * 1024 * 1024);
        await Assert.That(first[0].GroupName).IsEqualTo("app");

        var secondBatch = new RawProcessBatch(
            [Raw(10, "app.exe", cpuTicks: 1_000_000 + 10_000_000, read: 2_000_000, write: 1_000_000, cycleTime: 4_000_000_000)],
            CpuMetrics(logical: 4),
            MemorySystemMetrics.Unavailable,
            2,
            2);
        var gpu = new GpuBatch(
            [],
            new Dictionary<uint, ProcessGpuSample> { [10] = new(42.5, "3D", 64L * 1024 * 1024, 8L * 1024 * 1024) },
            NpuMetrics.Unavailable);
        var network = new PerProcessNetworkBatch(
            new Dictionary<uint, NetworkRateSample> { [10] = new(1.5, 0.5, 187_500, 62_500) },
            0,
            0);
        ProcessRow[] second = tracker.BuildRows(secondBatch, gpu, network, null, deltaSeconds: 1.0);

        // 1 CPU-second over 1 wall second on 4 logical processors = 25%.
        await Assert.That(second[0].CpuPercent).IsNotNull();
        await Assert.That(second[0].CpuPercent!.Value).IsCloseTo(25.0, 0.001);
        await Assert.That(second[0].DiskBytesPerSecond).IsEqualTo(3_000_000);
        await Assert.That(second[0].ReadBytesPerSecond).IsEqualTo(2_000_000);
        await Assert.That(second[0].WriteBytesPerSecond).IsEqualTo(1_000_000);
        await Assert.That(second[0].NetworkMbps!.Value).IsCloseTo(2.0, 0.001);
        await Assert.That(second[0].NetworkSendBytesPerSecond).IsEqualTo(187_500);
        await Assert.That(second[0].GpuPercent).IsEqualTo(42.5);
        await Assert.That(second[0].GpuEngine).IsEqualTo("3D");
        await Assert.That(second[0].GpuDedicatedMemoryBytes).IsEqualTo(64L * 1024 * 1024);
        await Assert.That(second[0].Power).IsNotNull();
        await Assert.That(second[0].CpuUtilityPercent).IsNotNull();
        // CycleTime path: 4e9 cycles / (1 s × 4 logical × 4 GHz base) × 100 = 25%.
        await Assert.That(second[0].CpuUtilityPercent!.Value).IsCloseTo(25.0, 0.001);
    }

    [Test]
    public async Task Metrics_tracker_treats_missing_gpu_or_network_as_na_and_healthy_without_events_as_zero()
    {
        var tracker = new ProcessMetricsTracker();
        var batch = new RawProcessBatch([Raw(10, "idle.exe")], CpuMetrics(logical: 4), MemorySystemMetrics.Unavailable, 1, 1);
        ProcessRow[] first = tracker.BuildRows(batch, null, null, null, 0);
        await Assert.That(first[0].GpuPercent).IsNull();
        await Assert.That(first[0].NetworkMbps).IsNull();

        var emptyGpu = new GpuBatch([], new Dictionary<uint, ProcessGpuSample>(), NpuMetrics.Unavailable);
        var emptyNet = new PerProcessNetworkBatch(new Dictionary<uint, NetworkRateSample>(), 0, 0);
        ProcessRow[] second = tracker.BuildRows(batch, emptyGpu, emptyNet, null, 1);
        await Assert.That(second[0].GpuPercent).IsEqualTo(0d);
        await Assert.That(second[0].NetworkMbps).IsEqualTo(0d);
    }

    [Test]
    public async Task Metrics_tracker_keeps_gpu_na_until_source_is_ready_then_reports_ready_zero()
    {
        var tracker = new ProcessMetricsTracker();
        var batch = new RawProcessBatch([Raw(10, "idle.exe")], CpuMetrics(logical: 4), MemorySystemMetrics.Unavailable, 1, 1);
        var warmingUp = new GpuBatch(
            [new GpuAdapterMetrics { Index = 0, Name = "GPU 0" }],
            new Dictionary<uint, ProcessGpuSample>(),
            NpuMetrics.Unavailable,
            IsReady: false);
        ProcessRow[] first = tracker.BuildRows(batch, warmingUp, null, null, 1);
        await Assert.That(first[0].GpuPercent).IsNull();
        await Assert.That(first[0].GpuDedicatedMemoryBytes).IsNull();

        var ready = new GpuBatch(
            [new GpuAdapterMetrics { Index = 0, Name = "GPU 0" }],
            new Dictionary<uint, ProcessGpuSample>(),
            NpuMetrics.Unavailable,
            IsReady: true);
        ProcessRow[] second = tracker.BuildRows(batch, ready, null, null, 1);
        await Assert.That(second[0].GpuPercent).IsEqualTo(0d);
        await Assert.That(second[0].GpuDedicatedMemoryBytes).IsEqualTo(0L);
    }

    [Test]
    public async Task Metrics_tracker_keeps_network_na_until_etw_ready_and_reports_ready_zero()
    {
        var tracker = new ProcessMetricsTracker();
        var batch = new RawProcessBatch([Raw(10, "idle.exe")], CpuMetrics(logical: 4), MemorySystemMetrics.Unavailable, 1, 1);
        var warmingUp = new PerProcessNetworkBatch(
            new Dictionary<uint, NetworkRateSample> { [10] = new(1.0, 1.0, 125_000, 125_000) },
            0,
            0,
            IsReady: false);
        ProcessRow[] first = tracker.BuildRows(batch, null, warmingUp, null, 1);
        await Assert.That(first[0].NetworkMbps).IsNull();
        await Assert.That(first[0].NetworkSendBytesPerSecond).IsNull();
        await Assert.That(first[0].NetworkReceiveBytesPerSecond).IsNull();

        var readyEmpty = new PerProcessNetworkBatch(new Dictionary<uint, NetworkRateSample>(), 0, 0, IsReady: true);
        ProcessRow[] second = tracker.BuildRows(batch, null, readyEmpty, null, 1);
        await Assert.That(second[0].NetworkMbps).IsEqualTo(0d);
        await Assert.That(second[0].NetworkSendBytesPerSecond).IsEqualTo(0L);
        await Assert.That(second[0].NetworkReceiveBytesPerSecond).IsEqualTo(0L);

        var readyValue = new PerProcessNetworkBatch(
            new Dictionary<uint, NetworkRateSample> { [10] = new(1.5, 0.5, 187_500, 62_500) },
            0,
            0,
            IsReady: true);
        ProcessRow[] third = tracker.BuildRows(batch, null, readyValue, null, 1);
        await Assert.That(third[0].NetworkMbps!.Value).IsCloseTo(2.0, 0.001);
    }

    [Test]
    public async Task Metrics_tracker_rejects_gpu_and_network_samples_for_recycled_pid()
    {
        var tracker = new ProcessMetricsTracker();
        static RawProcessSample Sample(long creation)
        {
            return new RawProcessSample(
                new ProcessKey(10, creation),
                0,
                "app.exe",
                @"C:\app.exe",
                1_000_000,
                1,
                10,
                8,
                1,
                1_000_000,
                1_000_000,
                0,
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

        var gpu = new GpuBatch(
            [],
            new Dictionary<uint, ProcessGpuSample> { [10] = new(42.5, "3D", 64L * 1024 * 1024, 0) },
            NpuMetrics.Unavailable,
            IsReady: true);
        var network = new PerProcessNetworkBatch(
            new Dictionary<uint, NetworkRateSample> { [10] = new(1.5, 0.5, 187_500, 62_500) },
            0,
            0,
            IsReady: true);
        var gpu2 = new GpuBatch(
            [],
            new Dictionary<uint, ProcessGpuSample> { [10] = new(13.0, "Compute", 1024, 0) },
            NpuMetrics.Unavailable,
            IsReady: true);

        ProcessRow[] first = tracker.BuildRows(
            new RawProcessBatch([Sample(100)], CpuMetrics(4), MemorySystemMetrics.Unavailable, 1, 1),
            gpu,
            network,
            null,
            1);
        await Assert.That(first[0].GpuPercent).IsEqualTo(42.5);
        await Assert.That(first[0].NetworkMbps!.Value).IsCloseTo(2.0, 0.001);

        // Same PID with a different creation time = recycled PID: PID-keyed GPU/network samples
        // cannot be attributed safely to the new process for this tick.
        ProcessRow[] recycled = tracker.BuildRows(
            new RawProcessBatch([Sample(200)], CpuMetrics(4), MemorySystemMetrics.Unavailable, 2, 2),
            gpu,
            network,
            null,
            1);
        await Assert.That(recycled[0].Key).IsEqualTo(new ProcessKey(10, 200));
        await Assert.That(recycled[0].GpuPercent).IsNull();
        await Assert.That(recycled[0].NetworkMbps).IsNull();
        await Assert.That(recycled[0].GpuDedicatedMemoryBytes).IsNull();

        // Once the new identity is the established owner, attribution resumes.
        ProcessRow[] stable = tracker.BuildRows(
            new RawProcessBatch([Sample(200)], CpuMetrics(4), MemorySystemMetrics.Unavailable, 3, 3),
            gpu2,
            network,
            null,
            1);
        await Assert.That(stable[0].GpuPercent).IsEqualTo(13.0);
        await Assert.That(stable[0].NetworkMbps!.Value).IsCloseTo(2.0, 0.001);
    }

    [Test]
    public async Task Metrics_tracker_reports_other_io_iops_and_hung_efficiency_status()
    {
        var tracker = new ProcessMetricsTracker();
        var firstBatch = new RawProcessBatch(
            [Raw(10, "io.exe", read: 1_000, write: 2_000, other: 3_000, readOps: 10, writeOps: 20, otherOps: 30), Raw(11, "eff.exe", efficiency: true), Raw(12, "hung.exe", hung: true), Raw(13, "ppl.exe", isProtected: true, is32Bit: true)],
            CpuMetrics(logical: 4),
            MemorySystemMetrics.Unavailable,
            1,
            1);
        ProcessRow[] first = tracker.BuildRows(firstBatch, null, null, null, deltaSeconds: 0);
        await Assert.That(first[0].OtherBytesPerSecond).IsNull();
        await Assert.That(first[0].ReadOperationsPerSecond).IsNull();
        await Assert.That(first[0].WriteOperationsPerSecond).IsNull();
        await Assert.That(first[0].OtherOperationsPerSecond).IsNull();

        var secondBatch = new RawProcessBatch(
            [
                Raw(10, "io.exe", read: 4_001_000, write: 2_002_000, other: 503_000, readOps: 30, writeOps: 60, otherOps: 90),
                Raw(11, "eff.exe", efficiency: true),
                Raw(12, "hung.exe", hung: true),
                Raw(13, "ppl.exe", isProtected: true, is32Bit: true),
            ],
            CpuMetrics(logical: 4),
            MemorySystemMetrics.Unavailable,
            2,
            2);
        ProcessRow[] second = tracker.BuildRows(secondBatch, null, null, null, deltaSeconds: 2.0);
        await Assert.That(second[0].ReadBytesPerSecond).IsEqualTo(2_000_000);
        await Assert.That(second[0].WriteBytesPerSecond).IsEqualTo(1_000_000);
        await Assert.That(second[0].OtherBytesPerSecond).IsEqualTo(250_000);
        await Assert.That(second[0].DiskBytesPerSecond).IsEqualTo(3_000_000);
        await Assert.That(second[0].ReadOperationsPerSecond!.Value).IsCloseTo(10.0, 0.001);
        await Assert.That(second[0].WriteOperationsPerSecond!.Value).IsCloseTo(20.0, 0.001);
        await Assert.That(second[0].OtherOperationsPerSecond!.Value).IsCloseTo(30.0, 0.001);

        await Assert.That(second[1].Status).IsEqualTo("效率模式");
        await Assert.That(second[1].IsEfficiencyMode).IsTrue();
        await Assert.That(second[2].Status).IsEqualTo("无响应");
        await Assert.That(second[2].Flags.HasFlag(ProcessFlags.Hung)).IsTrue();
        await Assert.That(second[3].IsProtected).IsTrue();
        await Assert.That(second[3].Flags.HasFlag(ProcessFlags.Protected)).IsTrue();
        await Assert.That(second[3].Is32Bit).IsTrue();
        await Assert.That(second[2].Is32Bit).IsFalse();
        await Assert.That(ProcessProtectionPolicy.IsHardProtected(second[3].Key, second[3].Name, second[3].IsProtected, 0)).IsTrue();
    }

    [Test]
    public async Task Metrics_tracker_merges_metadata_and_prunes_exited_processes()
    {
        var tracker = new ProcessMetricsTracker();
        var firstBatch = new RawProcessBatch([Raw(1, "a.exe"), Raw(2, "b.exe")], CpuMetrics(logical: 2), MemorySystemMetrics.Unavailable, 1, 1);
        _ = tracker.BuildRows(firstBatch, null, null, null, 0);
        await Assert.That(tracker.TrackedCount).IsEqualTo(2);

        ProcessKey key1 = new(1, 10_001);
        var metadata = new Dictionary<ProcessKey, ProcessMetadata>
        {
            [key1] = new(key1, @"C:\Tools\custom.exe", "custom.exe --flag", "Alice", "S-1-5-21-1", "Publisher", "Valid", true, true),
        };
        var secondBatch = new RawProcessBatch([Raw(1, "a.exe")], CpuMetrics(logical: 2), MemorySystemMetrics.Unavailable, 2, 2);
        ProcessRow[] rows = tracker.BuildRows(secondBatch, null, null, metadata, 1);
        await Assert.That(rows).HasSingleItem();
        await Assert.That(rows[0].Path).IsEqualTo(@"C:\Tools\custom.exe");
        await Assert.That(rows[0].CommandLine).IsEqualTo("custom.exe --flag");
        await Assert.That(rows[0].UserName).IsEqualTo("Alice");
        await Assert.That(rows[0].Publisher).IsEqualTo("Publisher");
        await Assert.That(rows[0].Signature).IsEqualTo("Valid");
        await Assert.That(rows[0].IsElevated).IsTrue();
        await Assert.That(rows[0].HasVisibleWindow).IsTrue();
        await Assert.That(rows[0].Flags.HasFlag(ProcessFlags.Elevated)).IsTrue();
        await Assert.That(tracker.TrackedCount).IsEqualTo(1);
    }

    private static CpuSystemMetrics CpuMetrics(int logical) => new()
    {
        LogicalProcessorCount = logical,
        PhysicalCoreCount = logical,
        TotalPercent = MetricValue<double>.Valid(10, MetricSource.NtSnapshot),
        BaseFrequencyMhz = MetricValue<double>.Valid(4000, MetricSource.Registry),
        CurrentFrequencyMhz = MetricValue<double>.Valid(4000, MetricSource.Win32),
    };

    [Test]
    public async Task Sampling_coordinator_publishes_snapshots_with_rates_and_health()
    {
        var time = new ManualTimeProvider();
        var processSource = new FakeProcessSource
        {
            Cpu = CpuMetrics(logical: 4),
        };
        var gpuSource = new FakeGpuSource();
        var netSource = new FakePerProcessNetworkSource();
        var batterySource = new FakeBatterySource();
        var store = new SnapshotStore();
        processSource.Processes.Add(Raw(10, "app.exe", cpuTicks: 0, threads: 3, handles: 20));
        processSource.Processes.Add(Raw(20, "svc.exe", cpuTicks: 0));

        using var coordinator = new SamplingCoordinator(
            new SamplingSources(processSource, gpuSource, null, null, netSource, batterySource),
            store,
            time,
            new SamplingOptions { SourceBudgetMs = 500 });
        await Assert.That(coordinator.IntervalSeconds).IsEqualTo(1d);
        coordinator.SetForegroundInterval(0.5);
        await Assert.That(coordinator.IntervalSeconds).IsEqualTo(0.5d);
        await Assert.That(coordinator.IntervalMilliseconds).IsEqualTo(500);
        coordinator.SetForegroundInterval(1);
        coordinator.SetForeground(false);
        await Assert.That(coordinator.IntervalSeconds).IsEqualTo(5d);
        coordinator.SetForeground(true);

        bool published = await coordinator.SampleOnceAsync();
        await Assert.That(published).IsTrue();
        await Assert.That(store.PublishCount).IsEqualTo(1);
        using (SnapshotLease lease = store.AcquireLatest()!)
        {
            ProcessSnapshot snapshot = lease.Snapshot;
            await Assert.That(snapshot.Sequence).IsEqualTo(1);
            await Assert.That(snapshot.Count).IsEqualTo(2);
            await Assert.That(snapshot.Rows[0].CpuPercent).IsNull();
            await Assert.That(snapshot.System.Cpu.ProcessCount).IsEqualTo(2);
            await Assert.That(snapshot.System.Cpu.ThreadCount).IsEqualTo(7);
            await Assert.That(snapshot.System.Cpu.HandleCount).IsEqualTo(120);
            await Assert.That(snapshot.Sources).Contains(s => s.SourceName == SourceNames.NtSnapshot && s.State == SourceState.Healthy);
        }

        time.Advance(TimeSpan.FromSeconds(1));
        processSource.Processes[0] = Raw(10, "app.exe", cpuTicks: 10_000_000, read: 1000, threads: 3, handles: 20);
        processSource.Processes[1] = Raw(20, "svc.exe", cpuTicks: 5_000_000);
        gpuSource.Batch = new GpuBatch(
            [new GpuAdapterMetrics { Index = 0, Name = "GPU 0" }],
            new Dictionary<uint, ProcessGpuSample> { [10] = new(30, "3D", 1024, 2048) },
            NpuMetrics.Unavailable);
        netSource.Batch = new PerProcessNetworkBatch(
            new Dictionary<uint, NetworkRateSample> { [10] = new(0.75, 0.25, 93_750, 31_250) },
            0,
            0);

        published = await coordinator.SampleOnceAsync();
        await Assert.That(published).IsTrue();
        using (SnapshotLease lease = store.AcquireLatest()!)
        {
            ProcessSnapshot snapshot = lease.Snapshot;
            await Assert.That(snapshot.Sequence).IsEqualTo(2);
            ProcessRowView app = snapshot.Rows.Single(r => r.Pid == 10);
            ProcessRowView svc = snapshot.Rows.Single(r => r.Pid == 20);
            await Assert.That(app.CpuPercent!.Value).IsCloseTo(25.0, 0.001);
            await Assert.That(svc.CpuPercent!.Value).IsCloseTo(12.5, 0.001);
            await Assert.That(app.DiskBytesPerSecond).IsEqualTo(1000);
            await Assert.That(app.GpuPercent).IsEqualTo(30);
            await Assert.That(app.NetworkMbps!.Value).IsCloseTo(1.0, 0.001);
            await Assert.That(snapshot.System.Gpus).HasSingleItem();
            await Assert.That(snapshot.System.Npu.IsPresent).IsFalse();
        }
    }

    [Test]
    public async Task Sampling_failure_keeps_previous_snapshot_marks_source_degraded_and_backs_off()
    {
        var time = new ManualTimeProvider();
        var processSource = new FakeProcessSource { Cpu = CpuMetrics(logical: 2) };
        processSource.Processes.Add(Raw(1, "a.exe"));
        var store = new SnapshotStore();
        using var coordinator = new SamplingCoordinator(
            new SamplingSources(processSource),
            store,
            time,
            new SamplingOptions { SourceBudgetMs = 500 });

        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        ProcessSnapshot first = store.Latest!;
        await Assert.That(first.Sequence).IsEqualTo(1);

        time.Advance(TimeSpan.FromSeconds(1));
        processSource.Error = "nt failed";
        await Assert.That(await coordinator.SampleOnceAsync()).IsFalse();
        await Assert.That(ReferenceEquals(store.Latest, first)).IsTrue();
        await Assert.That(coordinator.Health.GetHealth(SourceNames.NtSnapshot).State).IsEqualTo(SourceState.Degraded);
        await Assert.That(coordinator.Health.GetHealth(SourceNames.NtSnapshot).ConsecutiveFailures).IsEqualTo(1);
        int callsAfterFailure = processSource.Calls;

        // Within the 1 s backoff window the source is skipped entirely.
        await Assert.That(await coordinator.SampleOnceAsync()).IsFalse();
        await Assert.That(processSource.Calls).IsEqualTo(callsAfterFailure);

        time.Advance(TimeSpan.FromSeconds(2));
        processSource.Error = null;
        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        await Assert.That(coordinator.Health.GetHealth(SourceNames.NtSnapshot).State).IsEqualTo(SourceState.Healthy);
        await Assert.That(store.Latest!.Sequence).IsEqualTo(2);
    }

    [Test]
    public async Task Optional_source_failure_does_not_block_snapshot_publication()
    {
        var time = new ManualTimeProvider();
        var processSource = new FakeProcessSource { Cpu = CpuMetrics(logical: 2) };
        processSource.Processes.Add(Raw(1, "a.exe"));
        var store = new SnapshotStore();
        using var coordinator = new SamplingCoordinator(
            new SamplingSources(processSource, Gpu: new FakeGpuSource { Error = "pdh failed" }),
            store,
            time,
            new SamplingOptions { SourceBudgetMs = 500 });

        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        await Assert.That(store.Latest!.Count).IsEqualTo(1);
        await Assert.That(store.Latest.System.Gpus).IsEmpty();
        await Assert.That(store.Latest.Sources).Contains(s => s.SourceName == SourceNames.Gpu && s.State == SourceState.Degraded);
    }

    [Test]
    public async Task Source_timeout_is_recorded_as_degraded_without_blocking_publication()
    {
        var processSource = new FakeProcessSource { Cpu = CpuMetrics(logical: 2) };
        processSource.Processes.Add(Raw(1, "a.exe"));
        var gpuSource = new SlowGpuSource();
        var store = new SnapshotStore();
        using var coordinator = new SamplingCoordinator(
            new SamplingSources(processSource, Gpu: gpuSource),
            store,
            TimeProvider.System,
            new SamplingOptions { SourceBudgetMs = 60 });

        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        await Assert.That(coordinator.Health.GetHealth(SourceNames.Gpu).LastError).IsEqualTo("timeout");
        await Assert.That(store.Latest!.FirstOrDefaultSource("pdh-gpu")?.State).IsEqualTo(SourceState.Degraded);
    }

    [Test]
    public async Task Snapshot_store_concurrent_publish_and_acquire_never_hands_out_reused_buffers()
    {
        var pool = new SnapshotPool(4);
        var store = new SnapshotStore();
        using var cts = new CancellationTokenSource();
        Exception? failure = null;
        var threads = new Thread[4];
        for (int r = 0; r < threads.Length; r++)
        {
            threads[r] = new Thread(() =>
            {
                try
                {
                    while (!cts.IsCancellationRequested)
                    {
                        using SnapshotLease? lease = store.AcquireLatest();
                        if (lease is null)
                        {
                            continue;
                        }

                        ProcessSnapshot snapshot = lease.Snapshot;
                        if (snapshot.Sequence <= 0)
                        {
                            throw new InvalidOperationException("invalid sequence");
                        }

                        int count = Math.Min(snapshot.Count, snapshot.Columns.Count);
                        for (int i = 0; i < count; i++)
                        {
                            GC.KeepAlive(snapshot.Columns.Keys[i]);
                        }
                    }
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    Interlocked.CompareExchange(ref failure, ex, null);
                }
            })
            {
                IsBackground = true,
                Name = "SnapshotPoolReader",
            };
        }

        for (int r = 0; r < threads.Length; r++)
        {
            threads[r].Start();
        }

        for (int i = 0; i < 2000; i++)
        {
            ProcessSnapshot snapshot = pool.Rent(i + 1, i, i, 64);
            snapshot.SetCount(4);
            for (int j = 0; j < 4; j++)
            {
                snapshot.Columns.Keys[j] = new ProcessKey((uint)(j + 1), i + 1);
            }

            store.Publish(snapshot);
            if (i % 32 == 0)
            {
                await Task.Yield();
            }
        }

        cts.Cancel();
        for (int r = 0; r < threads.Length; r++)
        {
            await Assert.That(threads[r].Join(TimeSpan.FromSeconds(5))).IsTrue();
        }

        store.Clear();
        await Assert.That(failure).IsNull();
        await Assert.That(pool.Outstanding).IsEqualTo(0);
    }

    [Test]
    public async Task Snapshot_store_keeps_old_snapshot_alive_until_lease_disposed_and_pool_reuses_it()
    {
        var pool = new SnapshotPool(maxCapacity: 2);
        var store = new SnapshotStore();
        ProcessSnapshot first = pool.Rent(1, 100, 10, 16);
        store.Publish(first);

        SnapshotLease lease = store.AcquireLatest()!;
        await Assert.That(lease.Snapshot.Sequence).IsEqualTo(1);
        await Assert.That(first.RefCount).IsEqualTo(2);

        ProcessSnapshot second = pool.Rent(2, 200, 20, 16);
        store.Publish(second);
        // Store released its reference to the old snapshot, but our lease keeps it alive and readable.
        await Assert.That(first.RefCount).IsEqualTo(1);
        await Assert.That(lease.Snapshot.Sequence).IsEqualTo(1);
        await Assert.That(pool.Available).IsEqualTo(0);

        lease.Dispose();
        await Assert.That(pool.Available).IsEqualTo(1);
        await Assert.That(pool.Outstanding).IsEqualTo(1);

        SnapshotLease latest = store.AcquireLatest()!;
        await Assert.That(latest.Snapshot.Sequence).IsEqualTo(2);
        latest.Dispose();
        store.Clear();
        await Assert.That(pool.Outstanding).IsEqualTo(0);
    }

    [Test]
    public async Task Source_health_backoff_progresses_1_2_5_30_seconds_and_resets_on_success()
    {
        var health = new SourceHealthTracker();
        await Assert.That(health.ShouldAttempt("s", 0)).IsTrue();

        health.RecordFailure("s", 1000, "e1");
        await Assert.That(health.GetHealth("s").State).IsEqualTo(SourceState.Degraded);
        await Assert.That(health.NextRetryUnixMs("s")).IsEqualTo(2000);
        await Assert.That(health.ShouldAttempt("s", 1999)).IsFalse();
        await Assert.That(health.ShouldAttempt("s", 2000)).IsTrue();

        health.RecordFailure("s", 2000, "e2");
        await Assert.That(health.GetHealth("s").State).IsEqualTo(SourceState.Unavailable);
        await Assert.That(health.NextRetryUnixMs("s")).IsEqualTo(4000);

        health.RecordFailure("s", 4000, "e3");
        await Assert.That(health.NextRetryUnixMs("s")).IsEqualTo(9000);

        health.RecordFailure("s", 9000, "e4");
        await Assert.That(health.NextRetryUnixMs("s")).IsEqualTo(39000);

        health.RecordFailure("s", 39000, "e5");
        await Assert.That(health.NextRetryUnixMs("s")).IsEqualTo(69000);

        health.RecordSuccess("s", 70000);
        SourceHealth recovered = health.GetHealth("s");
        await Assert.That(recovered.State).IsEqualTo(SourceState.Healthy);
        await Assert.That(recovered.ConsecutiveFailures).IsEqualTo(0);
        await Assert.That(recovered.LastSuccessUnixMs).IsEqualTo(70000);
        await Assert.That(health.ShouldAttempt("s", 70000)).IsTrue();
    }

    [Test]
    public async Task Timing_ring_and_meters_report_redacted_diagnostics()
    {
        var ring = new TimingRing(100);
        for (int i = 1; i <= 100; i++)
        {
            ring.Add(i);
        }

        await Assert.That(ring.Count).IsEqualTo(100);
        await Assert.That(ring.Average).IsCloseTo(50.5, 0.001);
        await Assert.That(ring.Max).IsCloseTo(100, 0.001);
        await Assert.That(ring.P95).IsCloseTo(95, 0.001);
        await Assert.That(new TimingRing(4).P95).IsEqualTo(0);

        var meters = new PerformanceMeters();
        meters.SnapshotMs.Add(2.5);
        meters.RecordQueueDrop();
        string text = meters.FormatDiagnostics();
        await Assert.That(text).Contains("WinTask diagnostics (redacted)");
        await Assert.That(text).Contains("Snapshot P95: 2.50 ms");
        await Assert.That(text).Contains("Queue dropped: 1");
    }

    private sealed class SlowGpuSource : IGpuSource
    {
        public async ValueTask<Result<GpuBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
            return Result<GpuBatch>.Success(new GpuBatch([], new Dictionary<uint, ProcessGpuSample>(), NpuMetrics.Unavailable));
        }
    }
}

internal static class SnapshotExtensions
{
    public static SourceHealth? FirstOrDefaultSource(this ProcessSnapshot snapshot, string name)
    {
        for (int i = 0; i < snapshot.Sources.Count; i++)
        {
            if (snapshot.Sources[i].SourceName == name)
            {
                return snapshot.Sources[i];
            }
        }

        return null;
    }
}
