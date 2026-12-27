using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows.IntegrationTests;

public sealed class CpuFrequencyIntegrationTests
{
    private static (double? TotalCurrentMhz, double? CoreAverageMhz) ReadPdhReference()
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

            byte[]? performanceScratch = null;
            byte[]? frequencyScratch = null;
            List<(string Name, double Value)> performanceValues = PdhUtil.ReadArray(performanceCounter, ref performanceScratch);
            List<(string Name, double Value)> frequencyValues = PdhUtil.ReadArray(frequencyCounter, ref frequencyScratch);
            double? totalPerformance = null;
            double? totalFrequency = null;
            var frequencyByCore = new Dictionary<string, double>(StringComparer.Ordinal);
            for (int i = 0; i < frequencyValues.Count; i++)
            {
                if (!double.IsFinite(frequencyValues[i].Value) || frequencyValues[i].Value <= 0)
                {
                    continue;
                }

                if (frequencyValues[i].Name.Contains("_Total", StringComparison.OrdinalIgnoreCase))
                {
                    totalFrequency = frequencyValues[i].Value;
                }
                else
                {
                    frequencyByCore[frequencyValues[i].Name] = frequencyValues[i].Value;
                }
            }

            double sumCore = 0;
            int countCore = 0;
            for (int i = 0; i < performanceValues.Count; i++)
            {
                if (!double.IsFinite(performanceValues[i].Value) || performanceValues[i].Value <= 0)
                {
                    continue;
                }

                if (performanceValues[i].Name.Contains("_Total", StringComparison.OrdinalIgnoreCase))
                {
                    totalPerformance = performanceValues[i].Value;
                    continue;
                }

                if (frequencyByCore.TryGetValue(performanceValues[i].Name, out double coreFrequency))
                {
                    sumCore += coreFrequency * performanceValues[i].Value / 100d;
                    countCore++;
                }
            }

            double? totalCurrent = totalFrequency is > 0 && totalPerformance is > 0
                ? totalFrequency.Value * totalPerformance.Value / 100d
                : null;
            double? coreAverage = countCore > 0 ? sumCore / countCore : null;
            return (totalCurrent, coreAverage);
        }
        finally
        {
            NativeMethods.PdhCloseQuery(query);
        }
    }

    [Test]
    public async Task Current_frequency_matches_task_manager_total_instance_pdh_formula()
    {
        using var source = new NativeProcessSnapshotSource();
        double? actual = null;
        double? expected = null;
        double bestDelta = double.PositiveInfinity;
        for (int attempt = 0; attempt < 8; attempt++)
        {
            await source.ReadAsync();
            (double? target, _) = ReadPdhReference();
            Result<RawProcessBatch> read = await source.ReadAsync();
            await Assert.That(read.IsSuccess).IsTrue();
            CpuSystemMetrics cpu = read.Value.Cpu;
            if (target is > 0 && cpu.CurrentFrequencyMhz.HasValue && cpu.CurrentFrequencyMhz.Value > 0)
            {
                double delta = Math.Abs(cpu.CurrentFrequencyMhz.Value - target.Value);
                if (delta < bestDelta)
                {
                    bestDelta = delta;
                    actual = cpu.CurrentFrequencyMhz.Value;
                    expected = target.Value;
                }

                double tolerance = Math.Max(150d, target.Value * 0.05d);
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
            .Because($"WinTask current frequency {actual.Value:0.0} MHz should match the _Total PDH Processor Frequency × % Processor Performance / 100 = {expected.Value:0.0} MHz (Task Manager Speed) within 5% or 150 MHz; best delta {bestDelta:0.0} MHz");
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
        await Assert.That(cpu.Cores.Count).IsEqualTo(cpu.LogicalProcessorCount);
        int positiveCores = 0;
        for (int i = 0; i < cpu.Cores.Count; i++)
        {
            if (cpu.Cores[i].CurrentFrequencyMhz is { } mhz)
            {
                await Assert.That(double.IsFinite(mhz) && mhz > 0).IsTrue();
                positiveCores++;
            }
        }

        if (cpu.CurrentFrequencyMhz.Source == MetricSource.Pdh)
        {
            await Assert.That(positiveCores).IsGreaterThan(0).Because("fresh PDH frequency publishes per-logical-processor values beside the _Total speed");
        }
    }
}
