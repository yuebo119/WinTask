using System;
using System.Globalization;
using WinTask.Domain;

namespace WinTask.UI;

/// <summary>Single source of truth for process table cell text across painter, accessibility and copy/auto-fit.</summary>
internal static class ProcessCellFormatter
{
    public static string Text(
        ProcessColumnKey key,
        ProcessRowView row,
        ResourceDisplayMode mode = ResourceDisplayMode.Actual,
        double totalMemoryBytes = 0,
        double totalDiskBytesPerSecond = 0,
        double networkCapacityMbps = 0)
    {
        switch (key)
        {
            case ProcessColumnKey.Name:
                return row.Name;
            case ProcessColumnKey.Status:
                return row.Status;
            case ProcessColumnKey.Cpu:
                return MetricFormatter.FormatPercent(row.CpuPercent);
            case ProcessColumnKey.CpuUtility:
                return MetricFormatter.FormatPercent(row.CpuUtilityPercent);
            case ProcessColumnKey.Memory:
                if (mode == ResourceDisplayMode.Percent)
                {
                    return MetricFormatter.FormatPercent(Percent(row.MemoryBytes, totalMemoryBytes));
                }

                return MetricFormatter.FormatProcessMemory(row.MemoryBytes);
            case ProcessColumnKey.Disk:
                if (mode == ResourceDisplayMode.Percent)
                {
                    return MetricFormatter.FormatPercent(Percent(row.DiskBytesPerSecond, totalDiskBytesPerSecond));
                }

                return MetricFormatter.FormatBytesPerSecond(row.DiskBytesPerSecond);
            case ProcessColumnKey.Network:
                if (mode == ResourceDisplayMode.Percent)
                {
                    return MetricFormatter.FormatPercent(Percent(row.NetworkMbps, networkCapacityMbps));
                }

                return MetricFormatter.FormatNetworkRate(row.NetworkMbps);
            case ProcessColumnKey.Gpu:
                return MetricFormatter.FormatPercent(row.GpuPercent);
            case ProcessColumnKey.Power:
                return MetricFormatter.FormatPowerLevel(row.Power);
            case ProcessColumnKey.Pid:
                return row.Pid.ToString(CultureInfo.InvariantCulture);
            case ProcessColumnKey.UserName:
                return row.UserName ?? MetricFormatter.NotAvailable;
            case ProcessColumnKey.SessionId:
                return row.SessionId.ToString(CultureInfo.InvariantCulture);
            case ProcessColumnKey.Priority:
                return PriorityText(row.Priority);
            case ProcessColumnKey.Threads:
                return row.ThreadCount.ToString(CultureInfo.InvariantCulture);
            case ProcessColumnKey.Handles:
                return row.HandleCount.ToString(CultureInfo.InvariantCulture);
            case ProcessColumnKey.WorkingSet:
                return MetricFormatter.FormatBytes(row.WorkingSetBytes);
            case ProcessColumnKey.Commit:
                return MetricFormatter.FormatBytes(row.CommitBytes);
            case ProcessColumnKey.DiskRead:
                return MetricFormatter.FormatBytesPerSecond(row.ReadBytesPerSecond);
            case ProcessColumnKey.DiskWrite:
                return MetricFormatter.FormatBytesPerSecond(row.WriteBytesPerSecond);
            case ProcessColumnKey.NetworkSend:
                return MetricFormatter.FormatBytesPerSecond(row.NetworkSendBytesPerSecond);
            case ProcessColumnKey.NetworkReceive:
                return MetricFormatter.FormatBytesPerSecond(row.NetworkReceiveBytesPerSecond);
            case ProcessColumnKey.GpuEngine:
                return row.GpuEngine ?? MetricFormatter.NotAvailable;
            case ProcessColumnKey.GpuMemory:
                return MetricFormatter.FormatBytes(row.GpuDedicatedMemoryBytes);
            case ProcessColumnKey.StartTime:
                return row.StartTimeUtc is { } start ? start.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture) : MetricFormatter.NotAvailable;
            case ProcessColumnKey.CommandLine:
                return row.CommandLine ?? MetricFormatter.NotAvailable;
            case ProcessColumnKey.Publisher:
                return row.Publisher ?? MetricFormatter.NotAvailable;
            case ProcessColumnKey.Path:
                return row.Path ?? MetricFormatter.NotAvailable;
            case ProcessColumnKey.ParentPid:
                return row.ParentPid.ToString(CultureInfo.InvariantCulture);
            case ProcessColumnKey.Signature:
                return row.Signature ?? MetricFormatter.NotAvailable;
            default:
                return MetricFormatter.NotAvailable;
        }
    }

    public static double? Percent(double? value, double total) =>
        value is null || total <= 0 ? null : Math.Clamp(value.Value / total * 100d, 0d, 100d);

    public static string PriorityText(ProcessPriorityLevel priority) => priority switch
    {
        ProcessPriorityLevel.Idle => "低",
        ProcessPriorityLevel.BelowNormal => "低于正常",
        ProcessPriorityLevel.Normal => "正常",
        ProcessPriorityLevel.AboveNormal => "高于正常",
        ProcessPriorityLevel.High => "高",
        ProcessPriorityLevel.Realtime => "实时",
        _ => "正常",
    };
}
