using System.Globalization;
using WinTask.Domain;

namespace WinTask.UI;

/// <summary>Builds the tray hover tooltip text from the latest system metrics.</summary>
public static class TrayStatusText
{
    public static string Build(bool showCpu, bool showSummary, SystemMetrics system, int processCount)
    {
        if (!showCpu && !showSummary)
        {
            return "WinTask";
        }

        string text = "WinTask";
        if (showCpu)
        {
            double? cpu = system.Cpu.TotalPercent.HasValue ? system.Cpu.TotalPercent.Value : null;
            text += " · CPU " + MetricFormatter.FormatPercent(cpu);
        }

        if (showSummary)
        {
            text += " · 内存 " + MetricFormatter.FormatPercent(system.Memory.UsedPercent)
                + " · 进程 " + processCount.ToString(CultureInfo.InvariantCulture);
        }

        return text;
    }
}
