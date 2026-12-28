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
    public const double MinNameWidth = 160;
    public const double MaxNameWidth = 460;
    /// <summary>Name width reserved by the automatic fit-to-width layout; manual drags may go down to MinNameWidth.</summary>
    public const double AutoMinNameWidth = 200;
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
        ProcessColumnKey.Pid => "PID",
        ProcessColumnKey.UserName => "用户名",
        ProcessColumnKey.SessionId => "会话 ID",
        ProcessColumnKey.Priority => "优先级",
        ProcessColumnKey.Threads => "线程数",
        ProcessColumnKey.Handles => "句柄数",
        ProcessColumnKey.WorkingSet => "工作集",
        ProcessColumnKey.Commit => "提交大小",
        ProcessColumnKey.DiskRead => "磁盘读取",
        ProcessColumnKey.DiskWrite => "磁盘写入",
        ProcessColumnKey.NetworkSend => "网络发送",
        ProcessColumnKey.NetworkReceive => "网络接收",
        ProcessColumnKey.GpuEngine => "GPU 引擎",
        ProcessColumnKey.GpuMemory => "GPU 专用内存",
        ProcessColumnKey.StartTime => "启动时间",
        ProcessColumnKey.CommandLine => "命令行",
        ProcessColumnKey.Publisher => "发布者",
        ProcessColumnKey.Path => "路径",
        ProcessColumnKey.ParentPid => "父进程 PID",
        ProcessColumnKey.Signature => "签名",
        _ => key.ToString(),
    };

    public enum ColumnCategory
    {
        Basic = 0,
        Cpu = 1,
        Memory = 2,
        Disk = 3,
        Network = 4,
        Gpu = 5,
        Other = 6,
    }

    public static ColumnCategory CategoryOf(ProcessColumnKey key) => key switch
    {
        ProcessColumnKey.Name or ProcessColumnKey.Status or ProcessColumnKey.Pid or ProcessColumnKey.UserName
            or ProcessColumnKey.SessionId or ProcessColumnKey.Priority or ProcessColumnKey.Threads
            or ProcessColumnKey.Handles or ProcessColumnKey.StartTime or ProcessColumnKey.CommandLine
            or ProcessColumnKey.Publisher or ProcessColumnKey.Path or ProcessColumnKey.ParentPid
            or ProcessColumnKey.Signature => ColumnCategory.Basic,
        ProcessColumnKey.Cpu or ProcessColumnKey.CpuUtility => ColumnCategory.Cpu,
        ProcessColumnKey.Memory or ProcessColumnKey.WorkingSet or ProcessColumnKey.Commit => ColumnCategory.Memory,
        ProcessColumnKey.Disk or ProcessColumnKey.DiskRead or ProcessColumnKey.DiskWrite => ColumnCategory.Disk,
        ProcessColumnKey.Network or ProcessColumnKey.NetworkSend or ProcessColumnKey.NetworkReceive => ColumnCategory.Network,
        ProcessColumnKey.Gpu or ProcessColumnKey.GpuEngine or ProcessColumnKey.GpuMemory => ColumnCategory.Gpu,
        _ => ColumnCategory.Other,
    };

    public static string CategoryTitle(ColumnCategory category) => category switch
    {
        ColumnCategory.Basic => "基本信息",
        ColumnCategory.Cpu => "CPU",
        ColumnCategory.Memory => "内存",
        ColumnCategory.Disk => "磁盘与 I/O",
        ColumnCategory.Network => "网络",
        ColumnCategory.Gpu => "GPU",
        _ => "其他",
    };

    public static string ShortTitle(ProcessColumnKey key) => key switch
    {
        ProcessColumnKey.CpuUtility => "CPU Utility",
        _ => Title(key),
    };

    public static double DefaultWidth(ProcessColumnKey key) => key switch
    {
        ProcessColumnKey.Name => DefaultNameMinWidth,
        ProcessColumnKey.Status => 128,
        ProcessColumnKey.Cpu => 104,
        ProcessColumnKey.CpuUtility => 110,
        ProcessColumnKey.Memory => 118,
        ProcessColumnKey.Disk => 110,
        ProcessColumnKey.Network => 122,
        ProcessColumnKey.Gpu => 94,
        ProcessColumnKey.Power => 150,
        ProcessColumnKey.Pid => 74,
        ProcessColumnKey.UserName => 140,
        ProcessColumnKey.SessionId => 78,
        ProcessColumnKey.Priority => 88,
        ProcessColumnKey.Threads => 78,
        ProcessColumnKey.Handles => 78,
        ProcessColumnKey.WorkingSet => 120,
        ProcessColumnKey.Commit => 120,
        ProcessColumnKey.DiskRead => 116,
        ProcessColumnKey.DiskWrite => 116,
        ProcessColumnKey.NetworkSend => 116,
        ProcessColumnKey.NetworkReceive => 116,
        ProcessColumnKey.GpuEngine => 110,
        ProcessColumnKey.GpuMemory => 124,
        ProcessColumnKey.StartTime => 156,
        ProcessColumnKey.CommandLine => 260,
        ProcessColumnKey.Publisher => 160,
        ProcessColumnKey.Path => 260,
        ProcessColumnKey.ParentPid => 92,
        ProcessColumnKey.Signature => 100,
        _ => 100,
    };

    public static double MinWidth(ProcessColumnKey key) => key switch
    {
        ProcessColumnKey.Name => MinNameWidth,
        ProcessColumnKey.Status => 112,
        ProcessColumnKey.Cpu => 52,
        ProcessColumnKey.CpuUtility => 68,
        ProcessColumnKey.Memory => 60,
        ProcessColumnKey.Disk => 60,
        ProcessColumnKey.Network => 60,
        ProcessColumnKey.Gpu => 52,
        ProcessColumnKey.Power => 88,
        ProcessColumnKey.Pid => 44,
        ProcessColumnKey.CommandLine => 104,
        ProcessColumnKey.Path => 104,
        _ => 52,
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
        ProcessColumnKey.CommandLine => 480,
        ProcessColumnKey.Path => 480,
        _ => 280,
    };

    public static double ClampWidth(ProcessColumnKey key, double width)
    {
        if (!double.IsFinite(width))
        {
            width = DefaultWidth(key);
        }

        return Math.Clamp(width, MinWidth(key), MaxWidth(key));
    }

    /// <summary>Ensures every column appears once in the supplied order and missing columns are appended in default order.</summary>
    public static List<ProcessColumnKey> NormalizeOrder(IReadOnlyList<ProcessColumnKey>? order)
    {
        var result = new List<ProcessColumnKey>(ProcessRow.AllColumns.Count);
        var seen = new HashSet<ProcessColumnKey>();
        if (order is not null)
        {
            for (int i = 0; i < order.Count; i++)
            {
                ProcessColumnKey key = order[i];
                if (key >= ProcessColumnKey.Name && key <= ProcessColumnKey.Signature && seen.Add(key))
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

    /// <summary>Moves any column (including Name) one position left (-1) or right (+1).</summary>
    public static List<ProcessColumnKey> MoveColumn(IReadOnlyList<ProcessColumnKey> order, ProcessColumnKey key, int direction)
    {
        List<ProcessColumnKey> normalized = NormalizeOrder(order);
        if (direction == 0)
        {
            return normalized;
        }

        int index = normalized.IndexOf(key);
        if (index < 0)
        {
            return normalized;
        }

        int target = Math.Clamp(index + direction, 0, normalized.Count - 1);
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
            return ResizeConstraints.ClampSidebarWidth(dragOverride.Value);
        }

        return PerformanceSettings.DefaultSidebarWidth;
    }

    public static double DetailSheetWidth(double? dragOverride = null) =>
        dragOverride is null
            ? ResizeConstraints.SheetDefaultWidth
            : ResizeConstraints.ClampSheetWidth(dragOverride.Value);

    /// <summary>Column resize keyboard step: 16 px, or 48 px with Shift (shared splitter step).</summary>
    public static double KeyboardResizeStep(bool shift) =>
        shift ? ResizeConstraints.SplitterLargeStep : ResizeConstraints.SplitterStep;
}
