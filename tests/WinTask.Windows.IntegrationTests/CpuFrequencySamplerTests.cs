using System.Diagnostics;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Windows.IntegrationTests;

public sealed class CpuFrequencySamplerTests
{
    private static long TicksForMs(double milliseconds) =>
        (long)System.Math.Round(milliseconds * Stopwatch.Frequency / 1000d);

    [Test]
    public async Task Freshness_window_is_max_of_three_intervals_and_2_5_seconds()
    {
        await Assert.That(CpuFrequencyFreshness.MaxAgeMs).IsEqualTo(2500d);
        long sample = Stopwatch.Frequency * 10;
        await Assert.That(CpuFrequencyFreshness.IsFresh(sample, sample, CpuFrequencyFreshness.MaxAgeMs)).IsTrue();
        await Assert.That(CpuFrequencyFreshness.IsFresh(sample, sample + TicksForMs(2500), CpuFrequencyFreshness.MaxAgeMs)).IsTrue().Because("exactly at the threshold is still fresh");
        await Assert.That(CpuFrequencyFreshness.IsFresh(sample, sample + TicksForMs(2500.1), CpuFrequencyFreshness.MaxAgeMs)).IsFalse();
        await Assert.That(CpuFrequencyFreshness.IsFresh(sample, sample - 1, CpuFrequencyFreshness.MaxAgeMs)).IsFalse().Because("timestamps before the sample are never fresh");
    }

    [Test]
    public async Task Snapshot_store_keeps_timestamp_until_a_successful_publish()
    {
        var store = new CpuFrequencySnapshotStore();
        await Assert.That(store.TryGetFresh(1000, CpuFrequencyFreshness.MaxAgeMs, out _)).IsFalse();

        long sample = Stopwatch.Frequency * 20;
        store.Publish(new CpuFrequencySnapshot([1500d, 3200d], sample, 3000d));
        await Assert.That(store.TryGetFresh(sample + TicksForMs(1000), CpuFrequencyFreshness.MaxAgeMs, out CpuFrequencySnapshot? fresh)).IsTrue();
        await Assert.That(fresh!.Values[0]).IsEqualTo(1500d);
        await Assert.That(fresh.Values[1]).IsEqualTo(3200d);
        await Assert.That(fresh.MeasuredBaseMhz).IsEqualTo(3000d);

        await Assert.That(store.TryGetFresh(sample + TicksForMs(2501), CpuFrequencyFreshness.MaxAgeMs, out _)).IsFalse();
        await Assert.That(store.Latest!.SampledAtTimestamp).IsEqualTo(sample).Because("reading or expiring never mutates the stored timestamp");
    }

    [Test]
    public async Task Sampler_publishes_values_measured_base_and_only_refreshes_timestamp_on_success()
    {
        using var sampler = new CpuFrequencySampler(2);
        await Assert.That(sampler.TryGetFresh(Stopwatch.Frequency, CpuFrequencyFreshness.MaxAgeMs, out _)).IsFalse();

        long first = Stopwatch.Frequency * 30;
        bool published = sampler.TryPublishSample(
            [("0,0", 50d), ("0,1", 100d)],
            [("0,0", 3000d), ("0,1", 3200d)],
            first);
        await Assert.That(published).IsTrue();
        await Assert.That(sampler.TryGetFresh(first + TicksForMs(100), CpuFrequencyFreshness.MaxAgeMs, out CpuFrequencySnapshot? snapshot)).IsTrue();
        await Assert.That(snapshot!.Values[0]).IsEqualTo(1500d);
        await Assert.That(snapshot.Values[1]).IsEqualTo(3200d);
        await Assert.That(snapshot.MeasuredBaseMhz).IsEqualTo(3100d);
        await Assert.That(snapshot.SampledAtTimestamp).IsEqualTo(first);

        bool failed = sampler.TryPublishSample(
            [("0,0", 0d), ("0,1", double.NaN)],
            [],
            first + TicksForMs(5000),
            fallbackBaseMhz: 2800);
        await Assert.That(failed).IsFalse().Because("invalid performance samples must not publish");
        await Assert.That(sampler.Latest!.SampledAtTimestamp).IsEqualTo(first).Because("a failed collection must not refresh the timestamp");
        await Assert.That(sampler.TryGetFresh(first + TicksForMs(2501), CpuFrequencyFreshness.MaxAgeMs, out _)).IsFalse();
    }

    [Test]
    public async Task Sampler_falls_back_to_configured_base_when_processor_frequency_instance_is_missing()
    {
        using var sampler = new CpuFrequencySampler(2);
        long at = Stopwatch.Frequency * 40;
        bool published = sampler.TryPublishSample(
            [("0,0", 50d), ("0,1", 100d)],
            [],
            at,
            fallbackBaseMhz: 2800);
        await Assert.That(published).IsTrue();
        await Assert.That(sampler.TryGetFresh(at + 1, CpuFrequencyFreshness.MaxAgeMs, out CpuFrequencySnapshot? snapshot)).IsTrue();
        await Assert.That(snapshot!.Values[0]).IsEqualTo(1400d);
        await Assert.That(snapshot.Values[1]).IsEqualTo(2800d);
        await Assert.That(snapshot.MeasuredBaseMhz).IsNull();
    }

    [Test]
    public async Task Sampler_publishes_total_instance_frequency_separately_from_per_core_average()
    {
        using var sampler = new CpuFrequencySampler(2);
        long at = Stopwatch.Frequency * 60;
        bool published = sampler.TryPublishSample(
            [("0,0", 100d), ("0,1", 50d), ("_Total", 180d)],
            [("0,0", 3000d), ("0,1", 3000d), ("_Total", 2500d)],
            at);
        await Assert.That(published).IsTrue();
        await Assert.That(sampler.TryGetFresh(at + 1, CpuFrequencyFreshness.MaxAgeMs, out CpuFrequencySnapshot? snapshot)).IsTrue();
        await Assert.That(snapshot!.Values[0]).IsEqualTo(3000d);
        await Assert.That(snapshot.Values[1]).IsEqualTo(1500d);
        await Assert.That(snapshot.TotalMhz).IsEqualTo(4500d).Because("_Total Processor Frequency × % Processor Performance matches Windows Task Manager Speed");
        await Assert.That(snapshot.MeasuredBaseMhz).IsEqualTo(3000d).Because("measured base averages only per-core Processor Frequency instances, not _Total");
    }

    [Test]
    public async Task Sampler_can_publish_with_only_the_total_instance()
    {
        using var sampler = new CpuFrequencySampler(2);
        long at = Stopwatch.Frequency * 70;
        bool published = sampler.TryPublishSample([("_Total", 180d)], [("_Total", 2500d)], at);
        await Assert.That(published).IsTrue();
        await Assert.That(sampler.TryGetFresh(at + 1, CpuFrequencyFreshness.MaxAgeMs, out CpuFrequencySnapshot? snapshot)).IsTrue();
        await Assert.That(snapshot!.TotalMhz).IsEqualTo(4500d);
        await Assert.That(snapshot.Values.Length).IsEqualTo(2);
        await Assert.That(snapshot.Values[0]).IsNull();
        await Assert.That(snapshot.Values[1]).IsNull();
    }

    [Test]
    public async Task Sampler_does_not_publish_when_no_current_frequency_is_valid()
    {
        using var sampler = new CpuFrequencySampler(2);
        long at = Stopwatch.Frequency * 50;
        bool published = sampler.TryPublishSample([("0,0", 50d)], [], at, fallbackBaseMhz: 0);
        await Assert.That(published).IsFalse();
        await Assert.That(sampler.Latest).IsNull();
        await Assert.That(sampler.TryGetFresh(at, CpuFrequencyFreshness.MaxAgeMs, out _)).IsFalse();
    }

    [Test]
    public async Task Core_utilization_rejects_counter_rollback_and_zero_delta_and_distinguishes_real_zero()
    {
        bool rollback = NativeProcessSnapshotSource.TryComputeCoreUtilization(
            100, 200, 100, 90, 210, 100, out _, out _, out _, out _);
        await Assert.That(rollback).IsFalse().Because("a lower idle counter is a rollover, not 0% busy");

        bool kernelRollback = NativeProcessSnapshotSource.TryComputeCoreUtilization(
            100, 200, 100, 110, 190, 100, out _, out _, out _, out _);
        await Assert.That(kernelRollback).IsFalse();

        bool zeroDelta = NativeProcessSnapshotSource.TryComputeCoreUtilization(
            100, 200, 100, 100, 200, 100, out _, out _, out _, out _);
        await Assert.That(zeroDelta).IsFalse().Because("no delta must stay missing rather than become 0%");

        bool idle = NativeProcessSnapshotSource.TryComputeCoreUtilization(
            100, 200, 100, 150, 250, 100, out double idleBusy, out long dIdle, out long dKernel, out long dUser);
        await Assert.That(idle).IsTrue();
        await Assert.That(idleBusy).IsEqualTo(0d);
        await Assert.That(dIdle).IsEqualTo(50L);
        await Assert.That(dKernel).IsEqualTo(50L);
        await Assert.That(dUser).IsEqualTo(0L);

        bool busy = NativeProcessSnapshotSource.TryComputeCoreUtilization(
            100, 200, 100, 125, 250, 150, out double busyPercent, out _, out _, out _);
        await Assert.That(busy).IsTrue();
        await Assert.That(busyPercent).IsCloseTo(75d, 0.001);

        CpuCoreSample missing = new(3, null, 3200);
        await Assert.That(missing.UtilizationPercent).IsNull();
        CpuCoreSample realZero = new(2, 0d, 3200);
        await Assert.That(realZero.UtilizationPercent).IsEqualTo(0d);
    }

    [Test]
    public async Task Base_frequency_resolution_prefers_registry_then_pdh_then_power_information_max()
    {
        (double? Mhz, MetricSource Source) registry = NativeProcessSnapshotSource.ResolveBaseFrequencyMhz(3600, 3400, 3000);
        await Assert.That(registry.Mhz).IsEqualTo(3600d);
        await Assert.That(registry.Source).IsEqualTo(MetricSource.Registry);

        (double? Mhz, MetricSource Source) pdh = NativeProcessSnapshotSource.ResolveBaseFrequencyMhz(null, 3400, 3000);
        await Assert.That(pdh.Mhz).IsEqualTo(3400d);
        await Assert.That(pdh.Source).IsEqualTo(MetricSource.Pdh);

        (double? Mhz, MetricSource Source) max = NativeProcessSnapshotSource.ResolveBaseFrequencyMhz(0, -5, 3000);
        await Assert.That(max.Mhz).IsEqualTo(3000d);
        await Assert.That(max.Source).IsEqualTo(MetricSource.Win32);

        (double? Mhz, MetricSource Source) none = NativeProcessSnapshotSource.ResolveBaseFrequencyMhz(double.NaN, null, 0);
        await Assert.That(none.Mhz).IsNull();
    }
}
