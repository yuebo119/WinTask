using System;
using System.Collections.Generic;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>Width breakpoints from docs/wintask-layout-and-drag-spec.md §2.1.</summary>
public enum LayoutBreakpoint
{
    S = 0,
    M = 1,
    L = 2,
    Xl = 3,
}

/// <summary>
/// Column width constraints and pure layout math from docs/wintask-layout-and-drag-spec.md §3.2.
/// UI drag handlers only compute these values; no P/Invoke or layout mutation happens here.
/// </summary>
public static class ProcessColumnLayout
{
    public const double MinNameWidth = 200;
    public const double MaxNameWidth = 460;
    public const double DefaultNameMinWidth = 296;

    public static string Title(ProcessColumnKey key) => key switch
    {
        ProcessColumnKey.Name => "名称",
        ProcessColumnKey.Status => "状态",
        ProcessColumnKey.Cpu => "CPU",
        ProcessColumnKey.CpuUtility => "CPU Utility（旧 TM 对照，近似）",
        ProcessColumnKey.Memory => "内存",
        ProcessColumnKey.Disk => "磁盘",
        ProcessColumnKey.Network => "网络",
        ProcessColumnKey.Gpu => "GPU",
        ProcessColumnKey.Power => "电源使用情况（估算）",
        _ => key.ToString(),
    };

    public static string ShortTitle(ProcessColumnKey key) => key switch
    {
        ProcessColumnKey.CpuUtility => "CPU Utility",
        ProcessColumnKey.Power => "电源使用情况",
        _ => Title(key),
    };

    public static double DefaultWidth(ProcessColumnKey key) => key switch
    {
        ProcessColumnKey.Name => DefaultNameMinWidth,
        ProcessColumnKey.Status => 88,
        ProcessColumnKey.Cpu => 104,
        ProcessColumnKey.CpuUtility => 110,
        ProcessColumnKey.Memory => 118,
        ProcessColumnKey.Disk => 110,
        ProcessColumnKey.Network => 122,
        ProcessColumnKey.Gpu => 94,
        ProcessColumnKey.Power => 150,
        _ => 100,
    };

    public static double MinWidth(ProcessColumnKey key) => key switch
    {
        ProcessColumnKey.Name => MinNameWidth,
        ProcessColumnKey.Status => 64,
        ProcessColumnKey.Cpu => 68,
        ProcessColumnKey.CpuUtility => 88,
        ProcessColumnKey.Memory => 76,
        ProcessColumnKey.Disk => 76,
        ProcessColumnKey.Network => 76,
        ProcessColumnKey.Gpu => 68,
        ProcessColumnKey.Power => 112,
        _ => 64,
    };

    public static double MaxWidth(ProcessColumnKey key) => key switch
    {
        ProcessColumnKey.Name => MaxNameWidth,
        ProcessColumnKey.Status => 180,
        ProcessColumnKey.Cpu => 180,
        ProcessColumnKey.CpuUtility => 180,
        ProcessColumnKey.Memory => 200,
        ProcessColumnKey.Disk => 180,
        ProcessColumnKey.Network => 200,
        ProcessColumnKey.Gpu => 160,
        ProcessColumnKey.Power => 230,
        _ => 230,
    };

    public static double ClampWidth(ProcessColumnKey key, double width)
    {
        if (!double.IsFinite(width))
        {
            width = DefaultWidth(key);
        }

        return Math.Clamp(width, MinWidth(key), MaxWidth(key));
    }

    /// <summary>Ensures every column appears once, Name stays first and missing columns are appended in default order.</summary>
    public static List<ProcessColumnKey> NormalizeOrder(IReadOnlyList<ProcessColumnKey>? order)
    {
        var result = new List<ProcessColumnKey>(ProcessRow.AllColumns.Count) { ProcessColumnKey.Name };
        var seen = new HashSet<ProcessColumnKey> { ProcessColumnKey.Name };
        if (order is not null)
        {
            for (int i = 0; i < order.Count; i++)
            {
                ProcessColumnKey key = order[i];
                if (seen.Add(key))
                {
                    result.Add(key);
                }
            }
        }

        for (int i = 0; i < ProcessRow.AllColumns.Count; i++)
        {
            ProcessColumnKey key = ProcessRow.AllColumns[i];
            if (seen.Add(key))
            {
                result.Add(key);
            }
        }

        return result;
    }

    /// <summary>Moves a non-Name column one position left (-1) or right (+1). Name is locked first.</summary>
    public static List<ProcessColumnKey> MoveColumn(IReadOnlyList<ProcessColumnKey> order, ProcessColumnKey key, int direction)
    {
        List<ProcessColumnKey> normalized = NormalizeOrder(order);
        if (key == ProcessColumnKey.Name || direction == 0)
        {
            return normalized;
        }

        int index = normalized.IndexOf(key);
        if (index < 0)
        {
            return normalized;
        }

        int target = Math.Clamp(index + direction, 1, normalized.Count - 1);
        if (target == index)
        {
            return normalized;
        }

        normalized.RemoveAt(index);
        normalized.Insert(target, key);
        return normalized;
    }

    public static double VisibleTableMinWidth(IReadOnlyList<ProcessColumnKey> order, IReadOnlyDictionary<ProcessColumnKey, double>? overrides)
    {
        double total = 0;
        for (int i = 0; i < order.Count; i++)
        {
            ProcessColumnKey key = order[i];
            double width = overrides is not null && overrides.TryGetValue(key, out double custom)
                ? ClampWidth(key, custom)
                : DefaultWidth(key);
            total += width;
        }

        return total;
    }

    public static LayoutBreakpoint BreakpointFor(double width) => width switch
    {
        >= 1280 => LayoutBreakpoint.Xl,
        >= 1080 => LayoutBreakpoint.L,
        >= 960 => LayoutBreakpoint.M,
        _ => LayoutBreakpoint.S,
    };

    public static bool IsCompactHeight(double height) => height <= 680;

    public static double PerformanceSidebarWidth(LayoutBreakpoint breakpoint, double? dragOverride = null)
    {
        if (dragOverride is not null)
        {
            return Math.Clamp(dragOverride.Value, 188, 360);
        }

        return breakpoint switch
        {
            LayoutBreakpoint.Xl => 252,
            LayoutBreakpoint.L => 224,
            _ => 200,
        };
    }

    public static double DetailSheetWidth(double? dragOverride = null) =>
        dragOverride is null ? 448 : Math.Clamp(dragOverride.Value, 360, 640);

    /// <summary>Column resize keyboard step: 16 px, or 48 px with Shift.</summary>
    public static double KeyboardResizeStep(bool shift) => shift ? 48 : 16;
}
