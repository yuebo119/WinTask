using System;
using System.Globalization;
using System.Text;
using WinTask.Domain;

namespace WinTask.UI;

/// <summary>Single source of truth for process table cell text across painter, accessibility and copy/auto-fit.</summary>
internal static class ProcessCellFormatter
{
    /// <summary>Appends the same cell text as <see cref="Text"/> without intermediate formatted strings.</summary>
    public static void AppendText(
        StringBuilder builder,
        ProcessColumnKey key,
        ProcessRowView row,
        ResourceDisplayMode mode,
        double totalMemoryBytes,
        double networkCapacityMbps)
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        switch (key)
        {
            case ProcessColumnKey.Name:
                builder.Append(row.Name);
                break;
            case ProcessColumnKey.Status:
                builder.Append(row.Status);
                break;
            case ProcessColumnKey.Cpu:
                AppendPercent(builder, row.CpuPercent, culture);
                break;
            case ProcessColumnKey.CpuUtility:
                AppendPercent(builder, row.CpuUtilityPercent, culture);
                break;
            case ProcessColumnKey.Memory:
                if (mode == ResourceDisplayMode.Percent)
                {
                    AppendPercent(builder, Percent(row.MemoryBytes, totalMemoryBytes), culture);
                }
                else
                {
                    AppendProcessMemory(builder, row.MemoryBytes, culture);
                }

                break;
            case ProcessColumnKey.Disk:
                // Disk has no stable capacity denominator: keep actual read+write throughput
                // even in resource percent mode (the percent header remains disk activity time).
                AppendBytesPerSecond(builder, row.DiskBytesPerSecond, culture);
                break;
            case ProcessColumnKey.Network:
                if (mode == ResourceDisplayMode.Percent)
                {
                    AppendPercent(builder, Percent(row.NetworkMbps, networkCapacityMbps), culture);
                }
                else
                {
                    AppendNetworkRate(builder, row.NetworkMbps, culture);
                }

                break;
            case ProcessColumnKey.Gpu:
                AppendPercent(builder, row.GpuPercent, culture);
                break;
            case ProcessColumnKey.Power:
                builder.Append(MetricFormatter.FormatPowerLevel(row.Power));
                break;
            case ProcessColumnKey.Pid:
                builder.Append(row.Pid);
                break;
            case ProcessColumnKey.UserName:
                builder.Append(row.UserName ?? MetricFormatter.NotAvailable);
                break;
            case ProcessColumnKey.SessionId:
                builder.Append(row.SessionId);
                break;
            case ProcessColumnKey.Priority:
                builder.Append(PriorityText(row.Priority));
                break;
            case ProcessColumnKey.Threads:
                builder.Append(row.ThreadCount);
                break;
            case ProcessColumnKey.Handles:
                builder.Append(row.HandleCount);
                break;
            case ProcessColumnKey.WorkingSet:
                AppendBytes(builder, row.WorkingSetBytes, culture);
                break;
            case ProcessColumnKey.Commit:
                AppendBytes(builder, row.CommitBytes, culture);
                break;
            case ProcessColumnKey.DiskRead:
                AppendBytesPerSecond(builder, row.ReadBytesPerSecond, culture);
                break;
            case ProcessColumnKey.DiskWrite:
                AppendBytesPerSecond(builder, row.WriteBytesPerSecond, culture);
                break;
            case ProcessColumnKey.NetworkSend:
                AppendBytesPerSecond(builder, row.NetworkSendBytesPerSecond, culture);
                break;
            case ProcessColumnKey.NetworkReceive:
                AppendBytesPerSecond(builder, row.NetworkReceiveBytesPerSecond, culture);
                break;
            case ProcessColumnKey.GpuEngine:
                builder.Append(row.GpuEngine ?? MetricFormatter.NotAvailable);
                break;
            case ProcessColumnKey.GpuMemory:
                AppendBytes(builder, row.GpuDedicatedMemoryBytes, culture);
                break;
            case ProcessColumnKey.StartTime:
                if (row.StartTimeUtc is { } start)
                {
                    builder.Append(culture, $"{start.ToLocalTime():yyyy-MM-dd HH:mm:ss}");
                }
                else
                {
                    builder.Append(MetricFormatter.NotAvailable);
                }

                break;
            case ProcessColumnKey.CommandLine:
                builder.Append(row.CommandLine ?? MetricFormatter.NotAvailable);
                break;
            case ProcessColumnKey.Publisher:
                builder.Append(row.Publisher ?? MetricFormatter.NotAvailable);
                break;
            case ProcessColumnKey.Path:
                builder.Append(row.Path ?? MetricFormatter.NotAvailable);
                break;
            case ProcessColumnKey.ParentPid:
                builder.Append(row.ParentPid);
                break;
            case ProcessColumnKey.Signature:
                builder.Append(row.Signature ?? MetricFormatter.NotAvailable);
                break;
            default:
                builder.Append(MetricFormatter.NotAvailable);
                break;
        }
    }

    private static void AppendPercent(StringBuilder builder, double? value, CultureInfo culture)
    {
        if (value is null)
        {
            builder.Append(MetricFormatter.NotAvailable);
            return;
        }

        builder.Append(culture, $"{value.Value:0.0}%");
    }

    private static void AppendProcessMemory(StringBuilder builder, double? bytes, CultureInfo culture)
    {
        if (bytes is null)
        {
            builder.Append(MetricFormatter.NotAvailable);
            return;
        }

        double mb = Math.Max(0d, bytes.Value) / (1024d * 1024d);
        builder.Append(culture, $"{mb:#,##0.0} MB");
    }

    private static void AppendBytes(StringBuilder builder, double? bytes, CultureInfo culture)
    {
        if (bytes is null)
        {
            builder.Append(MetricFormatter.NotAvailable);
            return;
        }

        double value = Math.Max(0d, bytes.Value);
        int unit = 0;
        while (value >= 1024d && unit < 4)
        {
            value /= 1024d;
            unit++;
        }

        if (unit == 0)
        {
            builder.Append(culture, $"{value:0} B");
        }
        else
        {
            builder.Append(culture, $"{value:0.0} ");
            builder.Append(ByteUnits[unit]);
        }
    }

    private static readonly string[] ByteUnits = ["B", "KB", "MB", "GB", "TB"];
    private static readonly string[] RateUnits = ["B/s", "KB/s", "MB/s", "GB/s", "TB/s"];

    private static void AppendBytesPerSecond(StringBuilder builder, double? bytesPerSecond, CultureInfo culture)
    {
        if (bytesPerSecond is null)
        {
            builder.Append(MetricFormatter.NotAvailable);
            return;
        }

        double value = Math.Max(0d, bytesPerSecond.Value);
        int unit = 0;
        while (value >= 1024d && unit < 4)
        {
            value /= 1024d;
            unit++;
        }

        if (unit == 0)
        {
            builder.Append(culture, $"{value:0} ");
            builder.Append(RateUnits[0]);
        }
        else
        {
            builder.Append(culture, $"{value:0.0} ");
            builder.Append(RateUnits[unit]);
        }
    }

    private static void AppendNetworkRate(StringBuilder builder, double? mbps, CultureInfo culture)
    {
        if (mbps is null)
        {
            builder.Append(MetricFormatter.NotAvailable);
            return;
        }

        double value = mbps.Value;
        if (value < 1d)
        {
            builder.Append(culture, $"{value * 1000d:0.0} Kbps");
        }
        else
        {
            builder.Append(culture, $"{value:0.00} Mbps");
        }
    }

    public static string Text(
        ProcessColumnKey key,
        ProcessRowView row,
        ResourceDisplayMode mode = ResourceDisplayMode.Actual,
        double totalMemoryBytes = 0,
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
                // Disk has no stable capacity denominator: keep actual read+write throughput
                // even in resource percent mode (the percent header remains disk activity time).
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
        _ => "未知",
    };
}
