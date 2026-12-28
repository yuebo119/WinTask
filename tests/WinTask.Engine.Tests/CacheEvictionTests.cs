using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine.Tests;

[NotInParallel]
public sealed class CacheEvictionTests
{
    private static RawProcessSample Raw(uint pid, long creation, string? name = null) => new(
        new ProcessKey(pid, creation),
        0,
        name ?? ("p" + pid.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".exe"),
        null,
        0,
        1,
        10,
        8,
        1,
        1024,
        1024,
        1024,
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

    private static CpuSystemMetrics Cpu() => new()
    {
        LogicalProcessorCount = 4,
        PhysicalCoreCount = 4,
        TotalPercent = MetricValue<double>.Valid(10, MetricSource.NtSnapshot),
    };

    private static RawProcessBatch Batch(RawProcessSample[] processes, long timestamp) =>
        new(processes, Cpu(), MemorySystemMetrics.Unavailable, timestamp, timestamp);

    private static ProcessSnapshot Snapshot(params (uint Pid, int Handles)[] processes)
    {
        var snapshot = new ProcessSnapshot(processes.Length);
        snapshot.Columns.EnsureCapacity(processes.Length);
        for (int i = 0; i < processes.Length; i++)
        {
            (uint pid, int handles) = processes[i];
            snapshot.Columns.Keys[i] = new ProcessKey(pid, 1000 + pid);
            snapshot.Columns.Names[i] = "p" + pid.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".exe";
            snapshot.Columns.Statuses[i] = "正在运行";
            snapshot.Columns.ParentPids[i] = 0;
            snapshot.Columns.HandleCounts[i] = handles;
            snapshot.Columns.MemoryBytes[i] = 1024;
        }

        snapshot.Columns.Count = processes.Length;
        snapshot.Count = processes.Length;
        return snapshot;
    }

    [Test]
    public async Task Pid_owner_cache_stays_bounded_and_retains_recent_reuse_guard()
    {
        const int Count = 4200;
        var tracker = new ProcessMetricsTracker();
        var columns = new ProcessColumns(Count);
        var processes = new RawProcessSample[Count];
        for (int i = 0; i < Count; i++)
        {
            processes[i] = Raw((uint)(i + 1), 10_000 + i);
        }

        tracker.BuildColumns(Batch(processes, 1_000_000), null, null, null, 0, columns);
        await Assert.That(tracker.TrackedPidOwnerCount).IsLessThanOrEqualTo(4096);
        await Assert.That(tracker.TrackedPidOwnerCount).IsGreaterThan(3000).Because("excess live owners are trimmed without clearing the entire reuse guard");

        // PID 4200 was retained; its reappearance with a new creation time must still be
        // rejected as a recycled PID on the transition tick.
        var reused = Batch([Raw(4200, 99_999)], 1_002_000);
        var gpu = new GpuBatch(
            [],
            new Dictionary<uint, ProcessGpuSample> { [4200] = new(42, "3D", 1024, 512) },
            NpuMetrics.Unavailable);
        tracker.BuildColumns(reused, gpu, null, null, 1, columns, gpuSampledAtUnixMs: 1_002_000);
        await Assert.That(columns.GpuPercents[0]).IsNull();
        await Assert.That(tracker.OverlayRejectedPidReused).IsEqualTo(1L);
    }

    [Test]
    public async Task Pid_owner_cache_expires_exited_identities_by_generation_window()
    {
        var tracker = new ProcessMetricsTracker();
        var columns = new ProcessColumns(8);
        tracker.BuildColumns(Batch([Raw(7, 700)], 1_000_000), null, null, null, 0, columns);
        await Assert.That(tracker.TrackedPidOwnerCount).IsEqualTo(1);

        for (int generation = 2; generation <= 340; generation++)
        {
            tracker.BuildColumns(Batch([], 1_000_000 + generation * 1000L), null, null, null, 1, columns);
        }

        await Assert.That(tracker.TrackedPidOwnerCount).IsEqualTo(0).Because("an exited owner older than the reuse retention window is reclaimed");
    }

    [Test]
    public async Task Metadata_resolution_times_out_and_dispose_cancels_in_flight_work()
    {
        var resolver = new BlockingMetadataResolver();
        using (var timeoutService = new ProcessMetadataService(resolver, resolveTimeout: TimeSpan.FromMilliseconds(50)))
        {
            Result<ProcessMetadata> timedOut = await timeoutService.GetOrResolveAsync(new ProcessKey(11, 110));
            await Assert.That(timedOut.IsSuccess).IsFalse();
            await Assert.That(timedOut.Error!.Code).IsEqualTo(WinTaskErrorCodes.Timeout);
        }

        var resolver2 = new BlockingMetadataResolver();
        var service = new ProcessMetadataService(resolver2);
        Task<Result<ProcessMetadata>> pending = service.GetOrResolveAsync(new ProcessKey(12, 120)).AsTask();
        await Task.Delay(20);
        service.Dispose();
        service.Dispose();
        Result<ProcessMetadata> cancelled = await pending.WaitAsync(TimeSpan.FromSeconds(2));
        await Assert.That(cancelled.IsSuccess).IsFalse();
        await Assert.That(cancelled.Error!.Code).IsEqualTo(WinTaskErrorCodes.Cancelled);
        Result<ProcessMetadata> afterDispose = await service.GetOrResolveAsync(new ProcessKey(13, 130));
        await Assert.That(afterDispose.IsSuccess).IsFalse();
        await Assert.That(afterDispose.Error!.Code).IsEqualTo(WinTaskErrorCodes.InvalidState);
    }

    private sealed class BlockingMetadataResolver : IProcessMetadataResolver
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ValueTask<Result<ProcessMetadata>> ResolveAsync(ProcessKey key, CancellationToken cancellationToken = default) =>
            ResolveAsync(key, null, cancellationToken);

        public async ValueTask<Result<ProcessMetadata>> ResolveAsync(ProcessKey key, string? processName, CancellationToken cancellationToken = default)
        {
            await _release.Task.WaitAsync(cancellationToken);
            return Result<ProcessMetadata>.Success(new ProcessMetadata(key));
        }
    }

    [Test]
    public async Task Leak_detector_evicts_exited_windows_before_admitting_new_processes()
    {
        var detector = new LeakDetector(windowSamples: 20);
        var oldProcesses = new (uint, int)[2000];
        for (int i = 0; i < oldProcesses.Length; i++)
        {
            oldProcesses[i] = ((uint)(i + 1), 100);
        }

        detector.Observe(Snapshot(oldProcesses), 1_000_000);
        await Assert.That(detector.TrackedProcessCount).IsEqualTo(2000);

        detector.Observe(Snapshot((3001, 100), (3002, 100), (3003, 100), (3004, 100), (3005, 100)), 1_001_000);
        await Assert.That(detector.TrackedProcessCount).IsEqualTo(5).Because("when the tracked cap is reached, exited windows are evicted so new processes can be admitted");

        detector.Observe(Snapshot((4001, 100), (4002, 100)), 1_002_000);
        await Assert.That(detector.TrackedProcessCount).IsEqualTo(2);
    }
}
