using System;
using System.Collections.Generic;
using System.Globalization;
using AwAUI.Controls;
using AwAUI.UI;
using WinTask.Domain;
using WinTask.Engine;

namespace WinTask.UI;

/// <summary>
/// Phase 0 process table: virtualized fixed-height rows, pure filter/sort via <see cref="ProcessViewLogic"/>.
/// The element tree only realizes visible rows plus overscan; columns and editing evolve in 0.1.0.
/// </summary>
public sealed class ProcessTable : Component
{
    private const string s_css = """
        .wt-pt {
            display: flex;
            flex-direction: column;
            height: 100%;
            min-height: 0;
            background: var(--background, #ffffff);
            color: var(--foreground, #18181b);
            font-size: 12px;
        }
        .wt-pt-row {
            display: grid;
            grid-template-columns: minmax(220px, 1fr) 76px 88px 112px 108px 96px 80px 116px;
            align-items: center;
            height: 32px;
            box-sizing: border-box;
        }
        .wt-pt-head {
            flex: none;
            background: var(--muted, #f6f6f8);
            color: var(--muted-foreground, #6b6b76);
            border-bottom: 1px solid var(--border, #e5e5ea);
            font-weight: 600;
        }
        .wt-pt-body {
            flex: 1;
            min-height: 0;
            display: flex;
            flex-direction: column;
        }
        .wt-pt-data {
            border-bottom: 1px solid var(--border, #efeff3);
        }
        .wt-pt-cell {
            padding: 0 8px;
            overflow: hidden;
            white-space: nowrap;
            text-overflow: ellipsis;
        }
        .wt-pt-cell.num {
            text-align: right;
            font-variant-numeric: tabular-nums;
        }
        .wt-pt-cell.name {
            font-weight: 550;
        }
        """;

    public IReadOnlyList<ProcessRow> Rows { get; set; } = Array.Empty<ProcessRow>();

    public ProcessSort Sort { get; set; } = ProcessSort.Default;

    public string? Search { get; set; }

    public string? Class { get; set; }

    public ScrollController ScrollController { get; } = new();

    protected override string GlobalStyleSheet => s_css;

    protected override Node Build()
    {
        ProcessRow[] rows = ProcessViewLogic.FilterAndSort(Rows, Search, Sort);
        var list = new ItemsRepeater
        {
            ItemsSource = rows,
            ItemHeight = 32,
            Overscan = 4,
            ItemTemplate = BuildRow,
            ScrollController = ScrollController,
            Style = "height:100%;width:100%;",
        };

        return new Div
        {
            Class = string.IsNullOrEmpty(Class) ? "wt-pt" : "wt-pt " + Class,
            Children =
            [
                BuildHeader(),
                new Div
                {
                    Class = "wt-pt-body",
                    Children = [list],
                },
            ],
        };
    }

    protected override bool PropsEqual(Component other)
    {
        if (other is not ProcessTable table)
        {
            return false;
        }

        return ReferenceEquals(Rows, table.Rows)
            && Sort == table.Sort
            && string.Equals(Search, table.Search, StringComparison.Ordinal)
            && string.Equals(Class, table.Class, StringComparison.Ordinal);
    }

    protected override void AdoptProps(Component other)
    {
        if (other is not ProcessTable table)
        {
            return;
        }

        Rows = table.Rows;
        Sort = table.Sort;
        Search = table.Search;
        Class = table.Class;
    }

    private static Node BuildHeader()
    {
        return new Div
        {
            Class = "wt-pt-row wt-pt-head",
            Role = Role.Row,
            Children =
            [
                Cell("名称", "name"),
                Cell("状态", string.Empty),
                Cell("CPU", "num"),
                Cell("内存", "num"),
                Cell("磁盘", "num"),
                Cell("网络", "num"),
                Cell("GPU", "num"),
                Cell("电源（估算）", "num"),
            ],
        };
    }

    private static Node BuildRow(object? item)
    {
        if (item is not ProcessRow row)
        {
            return new Div { Class = "wt-pt-row wt-pt-data" };
        }

        return new Div
        {
            Class = "wt-pt-row wt-pt-data",
            Role = Role.Row,
            Children =
            [
                Cell(row.Name, "name"),
                Cell(row.Status, string.Empty),
                Cell(FormatPercent(row.CpuPercent), "num"),
                Cell(FormatMegabytes(row.MemoryBytes, "MB"), "num"),
                Cell(FormatMegabytes(row.DiskBytesPerSecond, "MB/s"), "num"),
                Cell(FormatMbps(row.NetworkMbps), "num"),
                Cell(FormatPercent(row.GpuPercent), "num"),
                Cell(FormatPower(row.Power), "num"),
            ],
        };
    }

    private static Node Cell(string text, string extraClass)
    {
        string cls = string.IsNullOrEmpty(extraClass) ? "wt-pt-cell" : "wt-pt-cell " + extraClass;
        return new Text(text) { Class = cls, Role = Role.Cell };
    }

    private static string FormatPercent(double? value) =>
        value is null ? "—" : value.Value.ToString("0.0", CultureInfo.InvariantCulture) + "%";

    private static string FormatMegabytes(double? bytes, string unit)
    {
        if (bytes is null)
        {
            return "—";
        }

        double megabytes = bytes.Value / (1024d * 1024d);
        return megabytes.ToString("0.0", CultureInfo.InvariantCulture) + " " + unit;
    }

    private static string FormatMbps(double? value) =>
        value is null ? "—" : value.Value.ToString("0.0", CultureInfo.InvariantCulture) + " Mbps";

    private static string FormatPower(ProcessPowerLevel? power) =>
        power switch
        {
            ProcessPowerLevel.VeryLow => "非常低",
            ProcessPowerLevel.Low => "低",
            ProcessPowerLevel.Medium => "中",
            ProcessPowerLevel.High => "高",
            ProcessPowerLevel.VeryHigh => "非常高",
            _ => "—",
        };
}
