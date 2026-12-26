using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows.IntegrationTests;

public sealed class CpuFrequencyIntegrationTests
{
    private static double? AverageCounter(nint counter, ref byte[]? scratch)
    {
        System.Collections.Generic.List<(string Name, double Value)> values = PdhUtil.ReadArray(counter, ref scratch);
        double sum = 0;
        int count = 0;
        for (int i = 0; i < values.Count; i++)
        {
            if (values[i].Name.Contains("_Total", StringComparison.OrdinalIgnoreCase)
                || !double.IsFinite(values[i].Value)
                || values[i].Value <= 0)
            {
                continue;
            }

            sum += values[i].Value;
            count++;
        }

        return count > 0 ? sum / count : null;
    }

    private static (double? Performance, double? Frequency) ReadPdhReference()
    {
        nint query = 0;
        if (NativeMethods.PdhOpenQueryW(null, 0, out query) != 0 || query == 0)
        {
            return (null, null);
        }

        try
        {
            nint performanceCounter = NativeMethods.PdhAddEnglishCounterW(query, @"\Processor Information(*)\% Processor Performance", 0, out nint performance) == 0 ? performance : 0;
            nint frequencyCounter = NativeMethods.PdhAddEnglishCounterW(query, @"\Processor Information(*)\Processor Frequency", 0, out nint frequency) == 0 ? frequency : 0;
            if (NativeMethods.PdhCollectQueryData(query) != 0)
            {
                return (null, null);
            }

            Thread.Sleep(500);
            if (NativeMethods.PdhCollectQueryData(query) != 0)
            {
                return (null, null);
            }

            byte[]? scratch = null;
            return (AverageCounter(performanceCounter, ref scratch), AverageCounter(frequencyCounter, ref scratch));
        }
        finally
        {
            NativeMethods.PdhCloseQuery(query);
        }
    }

    [Test]
    public async Task Current_frequency_matches_per_processor_pdh_frequency_times_processor_performance()
    {
        using var source = new NativeProcessSnapshotSource();
        double? actual = null;
        double? expected = null;
        double bestDelta = double.PositiveInfinity;
        for (int attempt = 0; attempt < 6; attempt++)
        {
            await source.ReadAsync();
            (double? performance, double? frequency) = ReadPdhReference();
            Result<RawProcessBatch> read = await source.ReadAsync();
            await Assert.That(read.IsSuccess).IsTrue();
            CpuSystemMetrics cpu = read.Value.Cpu;
            if (performance is > 0 && frequency is > 0 && cpu.CurrentFrequencyMhz.HasValue && cpu.CurrentFrequencyMhz.Value > 0)
            {
                double reference = frequency.Value * performance.Value / 100d;
                double delta = Math.Abs(cpu.CurrentFrequencyMhz.Value - reference);
                if (delta < bestDelta)
                {
                    bestDelta = delta;
                    actual = cpu.CurrentFrequencyMhz.Value;
                    expected = reference;
                }

                double tolerance = Math.Max(150d, reference * 0.05d);
                if (delta <= tolerance)
                {
                    break;
                }
            }

            await Task.Delay(250);
        }

        await Assert.That(actual).IsNotNull();
        await Assert.That(expected).IsNotNull();
        double allowed = Math.Max(150d, expected!.Value * 0.05d);
        await Assert.That(Math.Abs(actual!.Value - expected.Value)).IsLessThanOrEqualTo(allowed)
            .Because($"WinTask current frequency {actual.Value:0.0} MHz should match the per-processor average of PDH Processor Frequency × % Processor Performance / 100 = {expected.Value:0.0} MHz within 5% or 150 MHz; best delta {bestDelta:0.0} MHz");
        await Assert.That(actual.Value).IsGreaterThan(0d);
    }

    [Test]
    public async Task Nt_snapshot_base_and_per_core_frequency_are_consistent()
    {
        using var source = new NativeProcessSnapshotSource();
        CpuSystemMetrics cpu = CpuSystemMetrics.Unavailable;
        for (int attempt = 0; attempt < 20; attempt++)
        {
            Result<RawProcessBatch> read = await source.ReadAsync();
            await Assert.That(read.IsSuccess).IsTrue();
            cpu = read.Value.Cpu;
            if (cpu.CurrentFrequencyMhz.HasValue && cpu.Cores.Any(core => core.CurrentFrequencyMhz is > 0))
            {
                break;
            }

            await Task.Delay(150);
        }

        await Assert.That(cpu.BaseFrequencyMhz.HasValue).IsTrue();
        await Assert.That(cpu.BaseFrequencyMhz.Value).IsGreaterThan(100d);
        await Assert.That(cpu.BaseFrequencyMhz.Source is MetricSource.Registry or MetricSource.Pdh or MetricSource.Win32).IsTrue();
        await Assert.That(cpu.CurrentFrequencyMhz.HasValue).IsTrue();
        await Assert.That(cpu.CurrentFrequencyMhz.Status).IsEqualTo(MetricStatus.Estimated);
        await Assert.That(cpu.CurrentFrequencyMhz.Source is MetricSource.Pdh or MetricSource.Win32).IsTrue();
        double sum = 0;
        int count = 0;
        for (int i = 0; i < cpu.Cores.Count; i++)
        {
            if (cpu.Cores[i].CurrentFrequencyMhz is { } mhz && mhz > 0)
            {
                sum += mhz;
                count++;
            }
        }

        if (count > 0 && cpu.CurrentFrequencyMhz.Source == MetricSource.Pdh)
        {
            await Assert.That(cpu.CurrentFrequencyMhz.Value).IsCloseTo(sum / count, Math.Max(150d, sum / count * 0.05d))
                .Because("the average current frequency is derived from the same per-core snapshot values");
        }
    }
}
