using System.Collections.Generic;
using System.Globalization;
using WinTask.Domain;

namespace WinTask.UI;

/// <summary>
/// Builds the single unified tray hover card (CPU / memory / processes with progress bars).
/// The card replaces the old native tooltip + custom card duplication.
/// </summary>
public static class TrayStatusText
{
    public const string CpuAccent = "#3b82f6";
    public const string MemoryAccent = "#8b5cf6";
    public const string ProcessAccent = "#10b981";

    public static TrayCard BuildCard(
        SystemMetrics system,
        int processCount,
        LanguagePreference language = LanguagePreference.SimplifiedChinese,
        TrayCardStatus status = TrayCardStatus.Live)
    {
        string T(string text) => Loc.TranslateFor(language, text);
        string statusText = status switch
        {
            TrayCardStatus.Paused => T("已暂停"),
            TrayCardStatus.Stale => T("数据过期"),
            _ => T("实时"),
        };

        double? cpu = system.Cpu.TotalPercent.HasValue ? system.Cpu.TotalPercent.Value : null;
        double? kernel = system.Cpu.KernelPercent.HasValue ? system.Cpu.KernelPercent.Value : null;
        double? user = system.Cpu.UserPercent.HasValue ? system.Cpu.UserPercent.Value : null;
        string cpuDetail;
        if (kernel.HasValue || user.HasValue)
        {
            cpuDetail = T("内核") + " " + MetricFormatter.FormatPercent(kernel) + " · " + T("用户") + " " + MetricFormatter.FormatPercent(user);
        }
        else if (system.Cpu.LogicalProcessorCount > 0)
        {
            cpuDetail = system.Cpu.LogicalProcessorCount.ToString(CultureInfo.InvariantCulture) + " " + T("逻辑处理器");
        }
        else
        {
            cpuDetail = MetricFormatter.NotAvailable;
        }

        double? memoryPercent = system.Memory.UsedPercent;
        string memoryDetail;
        if (system.Memory.UsedBytes.HasValue || system.Memory.TotalBytes.HasValue)
        {
            long? usedBytes = system.Memory.UsedBytes.HasValue ? system.Memory.UsedBytes.Value : null;
            long? totalBytes = system.Memory.TotalBytes.HasValue ? system.Memory.TotalBytes.Value : null;
            memoryDetail = T("已用") + " " + MetricFormatter.FormatBytes(usedBytes) + " / " + MetricFormatter.FormatBytes(totalBytes);
        }
        else
        {
            memoryDetail = MetricFormatter.NotAvailable;
        }

        string processDetail;
        if (system.Cpu.ThreadCount > 0 || system.Cpu.HandleCount > 0)
        {
            processDetail = T("线程") + " " + system.Cpu.ThreadCount.ToString(CultureInfo.InvariantCulture)
                + " · " + T("句柄") + " " + system.Cpu.HandleCount.ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            processDetail = MetricFormatter.NotAvailable;
        }

        var metrics = new List<TrayMetric>(3)
        {
            new TrayMetric(T("CPU"), MetricFormatter.FormatPercent(cpu), cpuDetail, cpu.HasValue ? System.Math.Clamp(cpu.Value, 0d, 100d) / 100d : null, CpuAccent),
            new TrayMetric(T("内存"), MetricFormatter.FormatPercent(memoryPercent), memoryDetail, memoryPercent.HasValue ? System.Math.Clamp(memoryPercent.Value, 0d, 100d) / 100d : null, MemoryAccent),
            new TrayMetric(T("进程"), processCount.ToString(CultureInfo.InvariantCulture), processDetail, null, ProcessAccent),
        };

        return new TrayCard(
            "WinTask",
            metrics,
            status,
            statusText,
            T("单击打开 WinTask · 右键菜单"));
    }
}
