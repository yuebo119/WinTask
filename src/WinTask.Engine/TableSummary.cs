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

        double? network = null;
        double totalMbps = 0;
        double totalLinkMbps = 0;
        for (int i = 0; i < system.NetworkAdapters.Count; i++)
        {
            NetworkAdapterMetrics adapter = system.NetworkAdapters[i];
            if (adapter.SendMbps.HasValue && adapter.ReceiveMbps.HasValue)
            {
                totalMbps += adapter.SendMbps.Value + adapter.ReceiveMbps.Value;
            }

            totalLinkMbps += adapter.LinkSpeedBitsPerSecond / 1_000_000d;
        }

        if (totalLinkMbps > 0)
        {
            network = Math.Clamp(totalMbps / totalLinkMbps * 100d, 0d, 100d);
        }

        double? gpu = null;
        for (int i = 0; i < system.Gpus.Count; i++)
        {
            MetricValue<double> util = system.Gpus[i].UtilizationPercent;
            if (util.HasValue)
            {
                gpu = gpu is null ? util.Value : Math.Max(gpu.Value, util.Value);
            }
        }

        return new TableSummary(cpu, memory, disk, network, gpu);
    }
}
