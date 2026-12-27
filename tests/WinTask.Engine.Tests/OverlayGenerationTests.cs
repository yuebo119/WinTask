using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine.Tests;

public sealed class OverlayGenerationTests
{
    private const long UnixEpochOffsetMs = 11_644_473_600_000L;

    private static long ToFileTime(long unixMs) => (unixMs + UnixEpochOffsetMs) * 10_000L;

    private static RawProcessSample Raw(uint pid, long createdUnixMs)
    {
        var key = new ProcessKey(pid, ToFileTime(createdUnixMs));
        return new RawProcessSample(
            key,
            0,
            "app.exe",
            @"C:\App\app.exe",
            0,
            1,
            1,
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

    private static GpuBatch Gpu(uint pid, double utilization) => new(
        Array.Empty<GpuAdapterMetrics>(),
        new Dictionary<uint, ProcessGpuSample>
        {
            [pid] = new ProcessGpuSample(utilization, "3D", 1024, 512),
        },
        NpuMetrics.Unavailable);

    private static PerProcessNetworkBatch Network(uint pid, double send, double receive) => new(
        new Dictionary<uint, NetworkRateSample>
        {
            [pid] = new NetworkRateSample(send, receive, (long)send, (long)receive),
        },
        0,
        0,
        IsReady: true);

    [Test]
    public async Task Delayed_overlay_sample_older_than_process_creation_is_dropped()
    {
        long created = 1_700_000_000_000;
        long sampledBeforeCreation = created - 5_000;
        var tracker = new ProcessMetricsTracker();
        var columns = new ProcessColumns(8);
        var batch = new RawProcessBatch([Raw(123, created)], CpuSystemMetrics.Unavailable, MemorySystemMetrics.Unavailable, created, 1);

        tracker.BuildColumns(
            batch,
            Gpu(123, 44),
            Network(123, 5, 7),
            null,
            0,
            columns,
            null,
            gpuSampledAtUnixMs: sampledBeforeCreation,
            networkSampledAtUnixMs: sampledBeforeCreation);

        await Assert.That(columns.GpuPercents[0]).IsNull();
        await Assert.That(columns.NetworkMbps[0]).IsNull();
        await Assert.That(tracker.OverlayRejectedLateBeforeProcess).IsEqualTo(2L);

        tracker.BuildColumns(
            batch,
            Gpu(123, 44),
            Network(123, 5, 7),
            null,
            0,
            columns,
            null,
            gpuSampledAtUnixMs: created + 1_000,
            networkSampledAtUnixMs: created + 1_000);
        await Assert.That(columns.GpuPercents[0]).IsEqualTo(44d);
        await Assert.That(columns.NetworkMbps[0]).IsEqualTo(12d);
    }

    [Test]
    public async Task Reused_pid_overlay_is_dropped_on_transition_then_attributed_after_identity_stabilizes()
    {
        long oldCreated = 1_700_000_000_000;
        long newCreated = oldCreated + 60_000;
        var tracker = new ProcessMetricsTracker();
        var columns = new ProcessColumns(8);
        var oldBatch = new RawProcessBatch([Raw(321, oldCreated)], CpuSystemMetrics.Unavailable, MemorySystemMetrics.Unavailable, oldCreated, 1);
        tracker.BuildColumns(
            oldBatch,
            Gpu(321, 30),
            Network(321, 2, 3),
            null,
            0,
            columns,
            null,
            gpuSampledAtUnixMs: oldCreated + 1000,
            networkSampledAtUnixMs: oldCreated + 1000);
        await Assert.That(columns.GpuPercents[0]).IsEqualTo(30d);

        var newBatch = new RawProcessBatch([Raw(321, newCreated)], CpuSystemMetrics.Unavailable, MemorySystemMetrics.Unavailable, newCreated, 1);
        tracker.BuildColumns(
            newBatch,
            Gpu(321, 80),
            Network(321, 40, 50),
            null,
            0,
            columns,
            null,
            gpuSampledAtUnixMs: newCreated + 1000,
            networkSampledAtUnixMs: newCreated + 1000);
        await Assert.That(columns.GpuPercents[0]).IsNull().Because("the transition tick must not charge old overlay data to the new PID identity");
        await Assert.That(columns.NetworkMbps[0]).IsNull();
        await Assert.That(tracker.OverlayRejectedPidReused).IsEqualTo(2L);

        tracker.BuildColumns(
            newBatch,
            Gpu(321, 80),
            Network(321, 40, 50),
            null,
            0,
            columns,
            null,
            gpuSampledAtUnixMs: newCreated + 2000,
            networkSampledAtUnixMs: newCreated + 2000);
        await Assert.That(columns.GpuPercents[0]).IsEqualTo(80d);
        await Assert.That(columns.NetworkMbps[0]).IsEqualTo(90d);
    }

    [Test]
    public async Task Late_overlay_apply_rejects_sample_captured_before_base_process_creation()
    {
        long created = 1_700_000_000_000;
        var tracker = new ProcessMetricsTracker();
        var columns = new ProcessColumns(8);
        var batch = new RawProcessBatch([Raw(555, created)], CpuSystemMetrics.Unavailable, MemorySystemMetrics.Unavailable, created, 1);
        tracker.BuildColumns(
            batch,
            Gpu(555, 10),
            Network(555, 1, 1),
            null,
            0,
            columns,
            null,
            gpuSampledAtUnixMs: created + 1000,
            networkSampledAtUnixMs: created + 1000);

        tracker.ApplyOverlays(
            columns,
            columns.Count,
            Gpu(555, 75),
            Network(555, 9, 11),
            null,
            gpuSampledAtUnixMs: created - 10_000,
            networkSampledAtUnixMs: created - 10_000);
        await Assert.That(columns.GpuPercents[0]).IsNull();
        await Assert.That(columns.NetworkMbps[0]).IsNull();
        await Assert.That(tracker.OverlayRejectedLateBeforeProcess).IsEqualTo(2L);

        tracker.ApplyOverlays(
            columns,
            columns.Count,
            Gpu(555, 75),
            Network(555, 9, 11),
            null,
            gpuSampledAtUnixMs: created + 3000,
            networkSampledAtUnixMs: created + 3000);
        await Assert.That(columns.GpuPercents[0]).IsEqualTo(75d);
        await Assert.That(columns.NetworkMbps[0]).IsEqualTo(20d);
    }
}
