using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Engine;

namespace WinTask.Performance;

/// <summary>C06/C07 probe: legacy full-column copy vs shared-base overlay rent/write at 300/1000/3000 rows.</summary>
internal static class SnapshotOverlayProbe
{
    public static async Task<string> RunAsync()
    {
        var lines = new List<string>();
        foreach (int rowCount in new[] { 300, 1000, 3000 })
        {
            var source = new SyntheticProcessSource(rowCount);
            var store = new SnapshotStore();
            using var coordinator = new SamplingCoordinator(new SamplingSources(source), store, TimeProvider.System);
            if (!await coordinator.SampleOnceAsync())
            {
                throw new InvalidOperationException("synthetic sample failed");
            }

            using SnapshotLease baseLease = store.AcquireLatest()!;
            ProcessSnapshot baseSnapshot = baseLease.Snapshot;
            int count = baseSnapshot.Count;
            int iterations = count <= 300 ? 200 : count <= 1000 ? 100 : 30;
            var copyTarget = new ProcessColumns(count);
            for (int i = 0; i < 3; i++)
            {
                copyTarget.CopyFrom(baseSnapshot.Columns, count);
                ProcessSnapshot warm = coordinator.Pool.RentSharedOverlay(1 + i, 1, 1, baseSnapshot, count);
                warm.Release();
            }

            long copyAllocBefore = GC.GetAllocatedBytesForCurrentThread();
            long copyStart = Stopwatch.GetTimestamp();
            for (int i = 0; i < iterations; i++)
            {
                copyTarget.CopyFrom(baseSnapshot.Columns, count);
            }

            double copyMs = Stopwatch.GetElapsedTime(copyStart).TotalMilliseconds / iterations;
            long copyAlloc = (GC.GetAllocatedBytesForCurrentThread() - copyAllocBefore) / iterations;

            long overlayAllocBefore = GC.GetAllocatedBytesForCurrentThread();
            long overlayStart = Stopwatch.GetTimestamp();
            long sequence = 1000;
            for (int i = 0; i < iterations; i++)
            {
                ProcessSnapshot overlay = coordinator.Pool.RentSharedOverlay(sequence++, 1, 1, baseSnapshot, count);
                GC.KeepAlive(overlay.Columns.CpuPercents);
                overlay.Release();
            }

            double overlayMs = Stopwatch.GetElapsedTime(overlayStart).TotalMilliseconds / iterations;
            long overlayAlloc = (GC.GetAllocatedBytesForCurrentThread() - overlayAllocBefore) / iterations;
            lines.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"rows={count} iterations={iterations} full_copy_ms={copyMs:0.0000} overlay_rent_release_ms={overlayMs:0.0000} full_copy_alloc_bytes={copyAlloc} overlay_alloc_bytes={overlayAlloc} shared_rentals={coordinator.Pool.SharedRentals}"));
        }

        return string.Join('\n', lines);
    }

    private sealed class SyntheticProcessSource : IProcessSnapshotSource
    {
        private readonly int _count;

        public SyntheticProcessSource(int count) => _count = count;

        public ValueTask<Result<RawProcessBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            var processes = new RawProcessSample[_count];
            for (int i = 0; i < _count; i++)
            {
                processes[i] = new RawProcessSample(
                    new ProcessKey((uint)(1000 + i), 1_000_000L + i),
                    0,
                    "app" + i.ToString(CultureInfo.InvariantCulture) + ".exe",
                    null,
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

            var cpu = new CpuSystemMetrics
            {
                LogicalProcessorCount = 4,
                PhysicalCoreCount = 4,
                TotalPercent = MetricValue<double>.Valid(10, MetricSource.NtSnapshot),
            };
            return ValueTask.FromResult(Result<RawProcessBatch>.Success(new RawProcessBatch(
                processes,
                cpu,
                MemorySystemMetrics.Unavailable,
                1_700_000_000_000,
                1000)));
        }
    }
}
