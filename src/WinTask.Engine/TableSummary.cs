using System;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>Column-header system totals; uses the same snapshot/system-metric formulas as the Performance page.</summary>
public sealed record TableSummary(
    double? CpuPercent,
    double? MemoryPercent,
    double? DiskPercent,
    double? NetworkPercent,
    double? GpuPercent)
{
    public static TableSummary Empty { get; } = new(null, null, null, null, null);

    /// <summary>Total link capacity used as the denominator for network percentages.</summary>
    public double NetworkCapacityMbps { get; init; }

    public static TableSummary FromSystem(SystemMetrics? system)
    {
        if (system is null)
        {
            return Empty;
        }

        double? cpu = system.Cpu.TotalPercent.HasValue ? system.Cpu.TotalPercent.Value : null;
        double? memory = system.Memory.UsedPercent;

        double? disk = null;
        for (int i = 0; i < system.Disks.Count; i++)
        {
            MetricValue<double> activity = system.Disks[i].ActivityPercent;
            if (activity.HasValue)
            {
                disk = disk is null ? activity.Value : Math.Max(disk.Value, activity.Value);
            }
        }

        NetworkUtilizationSummary networkUsage = NetworkUtilization.FromAdapters(system.NetworkAdapters);

        double? gpu = null;
        for (int i = 0; i < system.Gpus.Count; i++)
        {
            MetricValue<double> util = system.Gpus[i].UtilizationPercent;
            if (util.HasValue)
            {
                gpu = gpu is null ? util.Value : Math.Max(gpu.Value, util.Value);
            }
        }

        return new TableSummary(cpu, memory, disk, networkUsage.UtilizationPercent, gpu)
        {
            NetworkCapacityMbps = networkUsage.CapacityMbps,
        };
    }
}
