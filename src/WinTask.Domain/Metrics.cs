using System;

namespace WinTask.Domain;

/// <summary>Four heat-map buckets from docs/wintask-metrics-spec.md.</summary>
public enum HeatLevel
{
    None = 0,
    Low = 1,
    Medium = 2,
    High = 3,
    Critical = 4,
}

/// <summary>Metric formulas and thresholds kept in one versioned place.</summary>
public static class MetricFormulas
{
    /// <summary>Version of the power estimation weights/thresholds (documented in metrics-spec §6.1).</summary>
    public const string PowerModelVersion = "power-v1";

    /// <summary>Standard CPU% = ΔprocessCpuTime / (Δwall × N) × 100.</summary>
    public static double? StandardCpuPercent(
        long? previousCpuTime100ns,
        long currentCpuTime100ns,
        double deltaWallSeconds,
        int logicalProcessors)
    {
        if (previousCpuTime100ns is null || deltaWallSeconds <= 0 || logicalProcessors <= 0)
        {
            return null;
        }

        long delta = currentCpuTime100ns - previousCpuTime100ns.Value;
        if (delta < 0)
        {
            return null;
        }

        double percent = delta / (deltaWallSeconds * 10_000_000d) / logicalProcessors * 100d;
        return Math.Clamp(percent, 0d, 100d);
    }

    /// <summary>Single-core view: standardCpuPercent × N (100% = one logical processor saturated).</summary>
    public static double SingleCoreCpuPercent(double standardCpuPercent, int logicalProcessors) =>
        Math.Max(0d, standardCpuPercent * Math.Max(1, logicalProcessors));

    /// <summary>Legacy TM CPU Utility approximation: ΔcycleTime / (Δwall × N × baseFrequencyHz) × 100.</summary>
    public static MetricValue<double> CpuUtilityApprox(
        long? previousCycleTime,
        long? currentCycleTime,
        long? previousCpuTime100ns,
        long? currentCpuTime100ns,
        double deltaWallSeconds,
        int logicalProcessors,
        double? baseFrequencyHz,
        double? currentFrequencyHz)
    {
        const MetricSource Source = MetricSource.Derived;
        if (deltaWallSeconds <= 0 || logicalProcessors <= 0)
        {
            return MetricValue<double>.Unavailable(Source);
        }

        if (previousCycleTime is not null && currentCycleTime is not null && baseFrequencyHz is > 0)
        {
            long deltaCycles = currentCycleTime.Value - previousCycleTime.Value;
            if (deltaCycles >= 0)
            {
                double utility = deltaCycles / (deltaWallSeconds * logicalProcessors * baseFrequencyHz.Value) * 100d;
                return MetricValue<double>.Estimated(Math.Clamp(utility, 0d, 100d * logicalProcessors), Source);
            }
        }

        double? standard = currentCpuTime100ns is { } currentCpu
            ? StandardCpuPercent(previousCpuTime100ns, currentCpu, deltaWallSeconds, logicalProcessors)
            : null;
        if (standard is not null && baseFrequencyHz is > 0 && currentFrequencyHz is > 0)
        {
            double fallback = standard.Value * (currentFrequencyHz.Value / baseFrequencyHz.Value);
            return MetricValue<double>.Estimated(Math.Clamp(fallback, 0d, 100d * logicalProcessors), Source);
        }

        return MetricValue<double>.Unavailable(Source);
    }

    /// <summary>
    /// Five-level process power estimate (docs/wintask-metrics-spec.md §6.1):
    /// score = 0.50·C + 0.35·G + 0.15·D over available components, re-normalized.
    /// </summary>
    public static ProcessPowerLevel? EstimatePowerLevel(double? cpuPercent, double? gpuPercent, double? diskBytesPerSecond)
    {
        const double CpuWeight = 0.50;
        const double GpuWeight = 0.35;
        const double DiskWeight = 0.15;

        double weightSum = 0;
        double scoreSum = 0;
        if (cpuPercent is not null)
        {
            weightSum += CpuWeight;
            scoreSum += CpuWeight * Math.Clamp(cpuPercent.Value, 0d, 100d);
        }

        if (gpuPercent is not null)
        {
            weightSum += GpuWeight;
            scoreSum += GpuWeight * Math.Clamp(gpuPercent.Value, 0d, 100d);
        }

        if (diskBytesPerSecond is not null)
        {
            weightSum += DiskWeight;
            double diskScore = Math.Clamp(diskBytesPerSecond.Value / (50d * 1024d * 1024d) * 100d, 0d, 100d);
            scoreSum += DiskWeight * diskScore;
        }

        if (weightSum <= 0)
        {
            return null;
        }

        double score = scoreSum / weightSum;
        return score switch
        {
            < 5d => ProcessPowerLevel.VeryLow,
            < 20d => ProcessPowerLevel.Low,
            < 50d => ProcessPowerLevel.Medium,
            < 80d => ProcessPowerLevel.High,
            _ => ProcessPowerLevel.VeryHigh,
        };
    }

    /// <summary>Staleness threshold: now - sampleTimestamp &gt; max(2 × interval, 2.5 s).</summary>
    public static bool IsStale(long nowUnixMs, long sampleUnixMs, long intervalMs) =>
        nowUnixMs - sampleUnixMs > Math.Max(2L * intervalMs, 2500L);
}

/// <summary>Heat-map classification per docs/wintask-metrics-spec.md §1.4/2/3/4/5.1.</summary>
public static class HeatMap
{
    public static HeatLevel Classify(ProcessColumnKey key, double? value, double? totalPhysicalMemoryBytes = null)
    {
        if (value is null)
        {
            return HeatLevel.None;
        }

        double v = value.Value;
        return key switch
        {
            ProcessColumnKey.Cpu or ProcessColumnKey.CpuUtility => ClassifyPercent(v),
            ProcessColumnKey.Gpu => ClassifyPercent(v),
            ProcessColumnKey.Memory => ClassifyMemory(v, totalPhysicalMemoryBytes),
            ProcessColumnKey.Disk => ClassifyDiskBytesPerSecond(v),
            ProcessColumnKey.Network => ClassifyNetworkMbps(v),
            _ => HeatLevel.None,
        };
    }

    private static HeatLevel ClassifyPercent(double value) => value switch
    {
        < 5d => HeatLevel.Low,
        < 25d => HeatLevel.Medium,
        < 60d => HeatLevel.High,
        _ => HeatLevel.Critical,
    };

    private static HeatLevel ClassifyMemory(double bytes, double? totalPhysicalBytes)
    {
        if (totalPhysicalBytes is null or <= 0)
        {
            return HeatLevel.None;
        }

        double percent = bytes / totalPhysicalBytes.Value * 100d;
        return percent switch
        {
            < 1d => HeatLevel.Low,
            < 5d => HeatLevel.Medium,
            < 15d => HeatLevel.High,
            _ => HeatLevel.Critical,
        };
    }

    private static HeatLevel ClassifyDiskBytesPerSecond(double bytesPerSecond)
    {
        const double Mb = 1024d * 1024d;
        return bytesPerSecond switch
        {
            < 1d * Mb => HeatLevel.Low,
            < 10d * Mb => HeatLevel.Medium,
            < 50d * Mb => HeatLevel.High,
            _ => HeatLevel.Critical,
        };
    }

    private static HeatLevel ClassifyNetworkMbps(double mbps) => mbps switch
    {
        < 0.064d => HeatLevel.Low,
        < 1d => HeatLevel.Medium,
        < 10d => HeatLevel.High,
        _ => HeatLevel.Critical,
    };

    public static HeatLevel ClassifyDeviceActivity(double? percent) => percent is null
        ? HeatLevel.None
        : percent.Value switch
        {
            < 10d => HeatLevel.Low,
            < 40d => HeatLevel.Medium,
            < 80d => HeatLevel.High,
            _ => HeatLevel.Critical,
        };
}
