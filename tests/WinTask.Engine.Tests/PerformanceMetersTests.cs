using System;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine.Tests;

public sealed class PerformanceMetersTests
{
    private static RawProcessSample Raw(uint pid, long cpuTicks, string name = "app.exe") =>
        new(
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

    private static CpuSystemMetrics Cpu(int logical = 4) => new()
    {
        LogicalProcessorCount = logical,
        PhysicalCoreCount = logical,
        TotalPercent = MetricValue<double>.Valid(10, MetricSource.NtSnapshot),
    };

    [Test]
    public async Task Ring_is_fixed_capacity_and_diagnostics_do_not_duplicate_refresh_line()
    {
        var meters = new PerformanceMeters();
        for (int i = 0; i < 500; i++)
        {
            meters.SampleToPublishMs.Add(i);
        }

        await Assert.That(meters.SampleToPublishMs.Capacity).IsEqualTo(120);
        await Assert.That(meters.SampleToPublishMs.Count).IsEqualTo(120);

        meters.RefreshMs.Add(2.5);
        string diagnostics = meters.FormatDiagnostics();
        int occurrences = 0;
        int index = 0;
        while ((index = diagnostics.IndexOf("Refresh P95", index, StringComparison.Ordinal)) >= 0)
        {
            occurrences++;
            index += "Refresh P95".Length;
        }

        await Assert.That(occurrences).IsEqualTo(1);
        await Assert.That(diagnostics).Contains("Sample to publish P95");
        await Assert.That(diagnostics).Contains("Publish to UI P95");
    }

    [Test]
    public async Task Known_stage_values_are_attributed_to_their_own_rings()
    {
        var meters = new PerformanceMeters();
        meters.UiBuildMs.Add(4.5);
        meters.UiLayoutMs.Add(6.5);
        meters.UiPaintMs.Add(8.5);
        meters.PerformancePageRefreshMs.Add(3.25);

        await Assert.That(meters.UiBuildMs.P95).IsCloseTo(4.5, 0.001);
        await Assert.That(meters.UiLayoutMs.P95).IsCloseTo(6.5, 0.001);
        await Assert.That(meters.UiPaintMs.P95).IsCloseTo(8.5, 0.001);
        await Assert.That(meters.PerformancePageRefreshMs.P95).IsCloseTo(3.25, 0.001);
        await Assert.That(meters.UiTickMs.Count).IsEqualTo(0);

        meters.RecordInput();
        Thread.Sleep(25);
        meters.RecordFramePresented(16.0);
        await Assert.That(meters.FramePresentMs.P95).IsCloseTo(16.0, 0.001);
        await Assert.That(meters.InputToPresentMs.P95).IsGreaterThanOrEqualTo(20d);
    }

    [Test]
    public async Task Coordinator_records_source_queue_lag_and_publish_stage_timing()
    {
        var source = new FakeProcessSource { Cpu = Cpu(), Delay = TimeSpan.FromMilliseconds(40) };
        source.Processes.Add(Raw(10, 0));
        var store = new SnapshotStore();
        using var coordinator = new SamplingCoordinator(new SamplingSources(source), store, TimeProvider.System);

        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        await Assert.That(coordinator.Meters.SourceMs.Count).IsGreaterThan(0);
        await Assert.That(coordinator.Meters.SourceQueueLagMs.Count).IsGreaterThan(0);
        await Assert.That(coordinator.Meters.SampleToPublishMs.Count).IsGreaterThan(0);
        await Assert.That(coordinator.Meters.BuildSystemMs.Count).IsGreaterThan(0);
        await Assert.That(coordinator.Meters.HealthSnapshotMs.Count).IsGreaterThan(0);
        await Assert.That(coordinator.Meters.BuildColumnsMs.Count).IsGreaterThan(0);

        string probeText = coordinator.Meters.FormatSourceDiagnostics();
        await Assert.That(probeText).Contains("sampling.sampleToPublishP95Ms=");
        await Assert.That(probeText).Contains("sampling.buildSystemP95Ms=");
        await Assert.That(probeText).Contains("sampling.healthSnapshotP95Ms=");
    }

    [Test]
    public async Task Stale_replay_records_apply_overlays_stage()
    {
        using var gate = new ManualResetEventSlim(true);
        var source = new BlockingProcessSource(gate, Cpu());
        var store = new SnapshotStore();
        using var coordinator = new SamplingCoordinator(new SamplingSources(source), store, TimeProvider.System);

        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        using SnapshotLease baseLease = store.AcquireLatest()!;
        ProcessSnapshot baseSnapshot = baseLease.Snapshot;
        ProcessRow baseRow = baseSnapshot.Rows[0].ToRow();
        await Assert.That(coordinator.Meters.ApplyOverlaysMs.Count).IsEqualTo(0);
        await Assert.That(baseSnapshot.IsSharedOverlay).IsFalse();

        // The NT source stays in flight beyond the publish cutoff while its previous real slot is
        // still valid, which takes the stale-replay path and applies overlays to shared base columns.
        gate.Reset();
        await Assert.That(await coordinator.SampleOnceAsync()).IsTrue();
        await Assert.That(coordinator.Meters.ApplyOverlaysMs.Count).IsGreaterThan(0);
        using SnapshotLease replayLease = store.AcquireLatest()!;
        ProcessSnapshot replay = replayLease.Snapshot;
        await Assert.That(replay.IsSharedOverlay).IsTrue();
        await Assert.That(replay.SharedBaseSequence).IsEqualTo(baseSnapshot.Sequence);
        await Assert.That(replay.Columns.IsSharedOverlay).IsTrue();
        await Assert.That(ReferenceEquals(replay.Columns.CpuPercents, baseSnapshot.Columns.CpuPercents)).IsTrue().Because("replay borrows immutable NT columns instead of copying all 42 columns");
        await Assert.That(ReferenceEquals(replay.Columns.Names, baseSnapshot.Columns.Names)).IsTrue();
        await Assert.That(ReferenceEquals(replay.Columns.GpuPercents, baseSnapshot.Columns.GpuPercents)).IsFalse().Because("overlay blocks are private to the replay snapshot");
        await Assert.That(coordinator.Meters.ColumnCopyMs.Count).IsEqualTo(0);
        await Assert.That(coordinator.Meters.SharedOverlayPublishes).IsGreaterThanOrEqualTo(1L);
        await Assert.That(coordinator.Pool.SharedRentals).IsGreaterThanOrEqualTo(1);
        await Assert.That(coordinator.Pool.Outstanding).IsEqualTo(2).Because("one base snapshot lease and one replay snapshot are live");
        await Assert.That(replay.Rows[0].ToRow()).IsEqualTo(baseRow).Because("stale replay with no newer auxiliary data is field-for-field equivalent to the base snapshot");
        gate.Set();
    }

    private sealed class BlockingProcessSource : IProcessSnapshotSource
    {
        private readonly ManualResetEventSlim _gate;
        private readonly CpuSystemMetrics _cpu;
        private readonly RawProcessSample[] _processes;

        public BlockingProcessSource(ManualResetEventSlim gate, CpuSystemMetrics cpu)
        {
            _gate = gate;
            _cpu = cpu;
            _processes = [Raw(10, 0)];
        }

        public ValueTask<Result<RawProcessBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            // Intentionally blocks synchronously to exercise the stale-replay cutoff path.
            _gate.Wait();
            return ValueTask.FromResult(Result<RawProcessBatch>.Success(new RawProcessBatch(
                _processes,
                _cpu,
                MemorySystemMetrics.Unavailable,
                1_700_000_000_000,
                1000)));
        }
    }
}
