using System.Threading.Tasks;

namespace WinTask.Windows.IntegrationTests;

public sealed class GpuEngineAggregationTests
{
    private const uint High = 0;
    private const uint Low = 0xBEEF;

    private static GpuEngineAccumulator NewAccumulator()
    {
        var accumulator = new GpuEngineAccumulator();
        accumulator.Reset();
        accumulator.AddActiveLuid(High, Low);
        return accumulator;
    }

    [Test]
    public async Task Same_engine_sibling_process_shares_are_summed_before_picking_busiest_engine()
    {
        GpuEngineAccumulator accumulator = NewAccumulator();
        accumulator.Add(100, High, Low, 0, 0, "3D", 44);
        accumulator.Add(101, High, Low, 0, 0, "3D", 34);
        accumulator.Add(102, High, Low, 0, 0, "3D", 13);

        GpuAdapterAggregation summary = accumulator.Summarize(High, Low);
        await Assert.That(summary.UtilizationPercent).IsEqualTo(91d);
        await Assert.That(summary.BusiestEngine).IsEqualTo("3D");
        await Assert.That(summary.Engines.Count).IsEqualTo(1);
        await Assert.That(summary.Engines[0].EngineType).IsEqualTo("3D");
        await Assert.That(summary.Engines[0].UtilizationPercent).IsEqualTo(91d);
        await Assert.That(accumulator.Processes[100].UtilizationPercent).IsEqualTo(44d).Because("per-process GPU% keeps the busiest single instance share, not a cross-process sum");
    }

    [Test]
    public async Task Different_engines_are_not_summed_and_busiest_engine_wins()
    {
        GpuEngineAccumulator accumulator = NewAccumulator();
        accumulator.Add(100, High, Low, 0, 0, "3D", 40);
        accumulator.Add(101, High, Low, 0, 0, "3D", 30);
        accumulator.Add(200, High, Low, 0, 1, "Copy", 45);
        accumulator.Add(201, High, Low, 0, 1, "Copy", 35);

        GpuAdapterAggregation summary = accumulator.Summarize(High, Low);
        await Assert.That(summary.UtilizationPercent).IsEqualTo(80d).Because("busiest engine is Copy at 45+35, not the 3D engine or an all-engine sum");
        await Assert.That(summary.BusiestEngine).IsEqualTo("Copy");
        await Assert.That(summary.Engines.Count).IsEqualTo(2);
        await Assert.That(summary.Engines[0].EngineType).IsEqualTo("3D");
        await Assert.That(summary.Engines[0].UtilizationPercent).IsEqualTo(70d);
        await Assert.That(summary.Engines[1].EngineType).IsEqualTo("Copy");
        await Assert.That(summary.Engines[1].UtilizationPercent).IsEqualTo(80d);
    }

    [Test]
    public async Task Different_phys_luid_and_engine_ordinals_do_not_merge()
    {
        GpuEngineAccumulator accumulator = NewAccumulator();
        accumulator.AddActiveLuid(0, 0xCAFE);
        accumulator.Add(100, High, Low, 0, 0, "3D", 40);
        accumulator.Add(101, High, Low, 1, 0, "3D", 30);
        accumulator.Add(102, 0, 0xCAFE, 0, 0, "3D", 20);
        accumulator.Add(103, High, Low, 0, 2, "3D", 10);

        GpuAdapterAggregation first = accumulator.Summarize(High, Low);
        await Assert.That(first.Engines.Count).IsEqualTo(3).Because("phys, engine ordinal and LUID each form distinct physical engine identities");
        await Assert.That(first.UtilizationPercent).IsEqualTo(40d);
        await Assert.That(accumulator.Summarize(0, 0xCAFE).UtilizationPercent).IsEqualTo(20d);
    }

    [Test]
    public async Task Same_engine_different_display_labels_still_share_one_physical_accumulator()
    {
        GpuEngineAccumulator accumulator = NewAccumulator();
        accumulator.Add(100, High, Low, 0, 0, "High Priority 3D", 44);
        accumulator.Add(101, High, Low, 0, 0, "3D", 34);

        GpuAdapterAggregation summary = accumulator.Summarize(High, Low);
        await Assert.That(summary.Engines.Count).IsEqualTo(1).Because("engtype is a display label, not engine identity");
        await Assert.That(summary.Engines[0].UtilizationPercent).IsEqualTo(78d);
        await Assert.That(summary.Engines[0].EngineType).IsEqualTo("3D").Because("label selection is deterministic regardless of PDH instance order");
    }

    [Test]
    public async Task Engine_sums_are_clamped_to_100_and_invalid_samples_are_ignored()
    {
        GpuEngineAccumulator accumulator = NewAccumulator();
        accumulator.Add(100, High, Low, 0, 0, "Compute 0", 70);
        accumulator.Add(101, High, Low, 0, 0, "Compute 0", 50);
        accumulator.Add(102, High, Low, 0, 1, "3D", double.NaN);
        accumulator.Add(103, High, Low, 0, 1, "3D", -5);
        accumulator.Add(104, High, Low, 0, 1, "3D", 0);
        accumulator.Add(105, 0, 0xDEAD, 0, 0, "3D", 99);

        GpuAdapterAggregation summary = accumulator.Summarize(High, Low);
        await Assert.That(summary.UtilizationPercent).IsEqualTo(100d);
        await Assert.That(summary.Engines.Count).IsEqualTo(2);
        await Assert.That(summary.Engines[0].EngineType).IsEqualTo("Compute 0");
        await Assert.That(summary.Engines[0].UtilizationPercent).IsEqualTo(100d);
        await Assert.That(summary.Engines[1].EngineType).IsEqualTo("3D");
        await Assert.That(summary.Engines[1].UtilizationPercent).IsEqualTo(0d).Because("negative and non-finite samples are ignored while a real zero remains a valid value");
        await Assert.That(accumulator.Processes.ContainsKey(102)).IsFalse();
        await Assert.That(accumulator.Processes.ContainsKey(103)).IsFalse();
        await Assert.That(accumulator.Processes.ContainsKey(104)).IsTrue();
        await Assert.That(accumulator.Processes.ContainsKey(105)).IsFalse().Because("instances for inactive LUIDs are ignored");
    }

    [Test]
    public async Task Process_utilization_keeps_busiest_instance_and_its_adapter()
    {
        GpuEngineAccumulator accumulator = NewAccumulator();
        accumulator.AddActiveLuid(0, 0xCAFE);
        accumulator.Add(100, High, Low, 0, 0, "3D", 30);
        accumulator.Add(100, High, Low, 0, 1, "Copy", 55);
        accumulator.Add(100, 0, 0xCAFE, 0, 0, "Video Decode", 45);
        accumulator.Add(200, High, Low, 0, 1, "Copy", 55);
        accumulator.Add(200, High, Low, 0, 0, "3D", 60);

        await Assert.That(accumulator.Processes[100].UtilizationPercent).IsEqualTo(55d);
        await Assert.That(accumulator.Processes[100].EngineType).IsEqualTo("Copy");
        await Assert.That(accumulator.Processes[100].LuidHigh).IsEqualTo(High);
        await Assert.That(accumulator.Processes[100].LuidLow).IsEqualTo(Low);
        await Assert.That(accumulator.Processes[200].UtilizationPercent).IsEqualTo(60d).Because("a later larger sample replaces the earlier per-process maximum");
        await Assert.That(accumulator.Processes[200].EngineType).IsEqualTo("3D");
    }

    [Test]
    public async Task Summarize_unknown_adapter_returns_empty_unavailable()
    {
        GpuEngineAccumulator accumulator = NewAccumulator();
        GpuAdapterAggregation summary = accumulator.Summarize(1, 2);
        await Assert.That(summary.UtilizationPercent).IsNull();
        await Assert.That(summary.BusiestEngine).IsNull();
        await Assert.That(summary.Engines).IsEmpty();
    }
}
