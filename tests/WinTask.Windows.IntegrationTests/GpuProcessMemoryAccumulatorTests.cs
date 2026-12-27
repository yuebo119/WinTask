using System.Threading.Tasks;

namespace WinTask.Windows.IntegrationTests;

public sealed class GpuProcessMemoryAccumulatorTests
{
    [Test]
    public async Task Duplicate_pid_luid_instances_are_deduplicated_by_max_not_summed()
    {
        var accumulator = new GpuProcessMemoryAccumulator();
        accumulator.Add(100, 0, 0xAA, 100);
        accumulator.Add(100, 0, 0xAA, 150);
        accumulator.Add(100, 0, 0xAA, 120);

        await Assert.That(accumulator.Totals[100]).IsEqualTo(150L)
            .Because("instances for the same process and adapter describe the same allocation");
    }

    [Test]
    public async Task Distinct_adapters_sum_to_the_process_total_memory()
    {
        var accumulator = new GpuProcessMemoryAccumulator();
        accumulator.Add(100, 0, 0xAA, 100);
        accumulator.Add(100, 0, 0xBB, 250);
        accumulator.Add(100, 0, 0xAA, 140);

        await Assert.That(accumulator.Totals[100]).IsEqualTo(390L)
            .Because("dedicated memory on different LUIDs is disjoint and forms the process total");
    }

    [Test]
    public async Task Processes_and_invalid_values_stay_isolated()
    {
        var accumulator = new GpuProcessMemoryAccumulator();
        accumulator.Add(100, 0, 0xAA, 100);
        accumulator.Add(200, 0, 0xAA, 50);
        accumulator.Add(0, 0, 0xAA, 999);
        accumulator.Add(300, 0, 0xAA, -10);

        await Assert.That(accumulator.Totals[100]).IsEqualTo(100L);
        await Assert.That(accumulator.Totals[200]).IsEqualTo(50L);
        await Assert.That(accumulator.Totals.ContainsKey(0)).IsFalse();
        await Assert.That(accumulator.Totals[300]).IsEqualTo(0L);
    }

    [Test]
    public async Task Reset_discards_previous_sample_state()
    {
        var accumulator = new GpuProcessMemoryAccumulator();
        accumulator.Add(100, 0, 0xAA, 100);
        accumulator.Reset();

        await Assert.That(accumulator.Totals.Count).IsEqualTo(0);
    }
}
