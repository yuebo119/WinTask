using System.Collections.Generic;
using System.Globalization;
using WinTask.Domain;

namespace WinTask.UI;

/// <summary>Builds the tray hover tooltip text from the latest system metrics.</summary>
public static class TrayStatusText
{
    public static string Build(bool showCpu, bool showSummary, SystemMetrics system, int processCount, LanguagePreference language = LanguagePreference.SimplifiedChinese)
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
            text += Loc.TranslateFor(language, " · 内存 ") + MetricFormatter.FormatPercent(system.Memory.UsedPercent)
                + Loc.TranslateFor(language, " · 进程 ") + processCount.ToString(CultureInfo.InvariantCulture);
        }

        return text;
    }

    /// <summary>Builds the multi-line native hover card body (the title is rendered separately).</summary>
    public static string[] BuildCardLines(
        bool showCpu,
        bool showSummary,
        SystemMetrics system,
        int processCount,
        LanguagePreference language = LanguagePreference.SimplifiedChinese)
    {
        var lines = new List<string>(2);
        if (showCpu)
        {
            double? cpu = system.Cpu.TotalPercent.HasValue ? system.Cpu.TotalPercent.Value : null;
            lines.Add("CPU " + MetricFormatter.FormatPercent(cpu));
        }

        if (showSummary)
        {
            lines.Add(
                Loc.TranslateFor(language, "内存") + " " + MetricFormatter.FormatPercent(system.Memory.UsedPercent)
                + " · " + Loc.TranslateFor(language, "进程") + " " + processCount.ToString(CultureInfo.InvariantCulture));
        }

        return lines.ToArray();
    }
}
