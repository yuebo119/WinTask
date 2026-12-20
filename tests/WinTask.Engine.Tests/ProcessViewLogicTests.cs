using System.Linq;
using WinTask.Domain;
using Xunit;

namespace WinTask.Engine.Tests;

public sealed class ProcessViewLogicTests
{
    private static ProcessRow Row(uint pid, string name, double? cpu, ProcessPowerLevel? power = null, string? path = null) =>
        new(new ProcessKey(pid, 1000 + pid), name, "运行中", cpu, 1024, 0, 0, 0, power, path);

    [Fact]
    public void Descending_sort_keeps_null_values_last()
    {
        ProcessRow[] rows =
        [
            Row(1, "Alpha", null),
            Row(2, "Beta", 10),
            Row(3, "Gamma", 50),
            Row(4, "Delta", null),
        ];

        ProcessRow[] sorted = ProcessViewLogic.FilterAndSort(rows, null, ProcessSort.Default);

        Assert.Equal(["Gamma", "Beta", "Alpha", "Delta"], sorted.Select(r => r.Name));
    }

    [Fact]
    public void Ascending_sort_also_keeps_null_values_last()
    {
        ProcessRow[] rows =
        [
            Row(1, "Alpha", null),
            Row(2, "Beta", 10),
            Row(3, "Gamma", 50),
        ];

        ProcessRow[] sorted = ProcessViewLogic.FilterAndSort(rows, null, new ProcessSort(ProcessColumnKey.Cpu, Descending: false));

        Assert.Equal(["Beta", "Gamma", "Alpha"], sorted.Select(r => r.Name));
    }

    [Fact]
    public void Sort_is_stable_for_equal_keys()
    {
        ProcessRow[] rows =
        [
            Row(1, "First", 5),
            Row(2, "Second", 5),
            Row(3, "Third", 5),
        ];

        ProcessRow[] sorted = ProcessViewLogic.FilterAndSort(rows, null, ProcessSort.Default);

        Assert.Equal(["First", "Second", "Third"], sorted.Select(r => r.Name));
    }

    [Fact]
    public void Search_filters_by_name_status_or_path_case_insensitively()
    {
        ProcessRow[] rows =
        [
            Row(1, "Blender", 10, path: @"C:\Program Files\Blender\blender.exe"),
            Row(2, "Microsoft Edge", 20, path: @"C:\Program Files\Edge\msedge.exe"),
            Row(3, "Notepad", null),
        ];

        Assert.Equal(["Blender"], ProcessViewLogic.FilterAndSort(rows, "BLENDER", ProcessSort.Default).Select(r => r.Name));
        Assert.Equal(["Microsoft Edge"], ProcessViewLogic.FilterAndSort(rows, "msedge", ProcessSort.Default).Select(r => r.Name));
        Assert.Empty(ProcessViewLogic.FilterAndSort(rows, "no-such-process", ProcessSort.Default));
    }

    [Fact]
    public void Power_sort_uses_level_and_keeps_missing_last()
    {
        ProcessRow[] rows =
        [
            Row(1, "A", 1, ProcessPowerLevel.VeryLow),
            Row(2, "B", 1, null),
            Row(3, "C", 1, ProcessPowerLevel.VeryHigh),
        ];

        ProcessRow[] sorted = ProcessViewLogic.FilterAndSort(rows, null, new ProcessSort(ProcessColumnKey.Power, Descending: true));

        Assert.Equal(["C", "A", "B"], sorted.Select(r => r.Name));
    }

    [Fact]
    public void Synthetic_factory_is_deterministic_and_covers_na_rows()
    {
        ProcessRow[] first = ProcessRowFactory.CreateSynthetic(1000);
        ProcessRow[] second = ProcessRowFactory.CreateSynthetic(1000);

        Assert.Equal(1000, first.Length);
        Assert.Equal(first[0], second[0]);
        Assert.Equal(first[^1], second[^1]);
        Assert.Contains(first, r => r.CpuPercent is null);
        Assert.Contains(first, r => r.Status == "效率模式");
        Assert.True(ProcessViewLogic.FilterAndSort(first, null, ProcessSort.Default).Length == 1000);
    }
}
