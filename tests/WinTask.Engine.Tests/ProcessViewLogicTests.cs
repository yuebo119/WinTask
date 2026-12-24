using System;
using System.Linq;
using System.Threading.Tasks;
using TUnit.Assertions.Enums;
using WinTask.Domain;

namespace WinTask.Engine.Tests;

public sealed class ProcessViewLogicTests
{
    private static ProcessRow Row(uint pid, string name, double? cpu, ProcessPowerLevel? power = null, string? path = null) =>
        new(new ProcessKey(pid, 1000 + pid), name, "运行中", cpu, 1024, 0, 0, 0, power, path);

    [Test]
    public async Task Descending_sort_keeps_null_values_last()
    {
        ProcessRow[] rows =
        [
            Row(1, "Alpha", null),
            Row(2, "Beta", 10),
            Row(3, "Gamma", 50),
            Row(4, "Delta", null),
        ];

        ProcessRow[] sorted = ProcessViewLogic.FilterAndSort(rows, null, ProcessSort.Default);

        await Assert.That(sorted.Select(r => r.Name)).IsEquivalentTo(["Gamma", "Beta", "Alpha", "Delta"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Ascending_sort_also_keeps_null_values_last()
    {
        ProcessRow[] rows =
        [
            Row(1, "Alpha", null),
            Row(2, "Beta", 10),
            Row(3, "Gamma", 50),
        ];

        ProcessRow[] sorted = ProcessViewLogic.FilterAndSort(rows, null, new ProcessSort(ProcessColumnKey.Cpu, Descending: false));

        await Assert.That(sorted.Select(r => r.Name)).IsEquivalentTo(["Beta", "Gamma", "Alpha"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Sort_is_stable_for_equal_keys()
    {
        ProcessRow[] rows =
        [
            Row(1, "First", 5),
            Row(2, "Second", 5),
            Row(3, "Third", 5),
        ];

        ProcessRow[] sorted = ProcessViewLogic.FilterAndSort(rows, null, ProcessSort.Default);

        await Assert.That(sorted.Select(r => r.Name)).IsEquivalentTo(["First", "Second", "Third"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Search_filters_by_name_status_or_path_case_insensitively()
    {
        ProcessRow[] rows =
        [
            Row(1, "Blender", 10, path: @"C:\Program Files\Blender\blender.exe"),
            Row(2, "Microsoft Edge", 20, path: @"C:\Program Files\Edge\msedge.exe"),
            Row(3, "Notepad", null),
        ];

        await Assert.That(ProcessViewLogic.FilterAndSort(rows, "BLENDER", ProcessSort.Default).Select(r => r.Name))
            .IsEquivalentTo(["Blender"], CollectionOrdering.Matching);
        await Assert.That(ProcessViewLogic.FilterAndSort(rows, "msedge", ProcessSort.Default).Select(r => r.Name))
            .IsEquivalentTo(["Microsoft Edge"], CollectionOrdering.Matching);
        await Assert.That(ProcessViewLogic.FilterAndSort(rows, "no-such-process", ProcessSort.Default)).IsEmpty();
    }

    [Test]
    public async Task Build_view_records_search_match_field_for_command_line_and_path()
    {
        ProcessRow[] rows =
        [
            Row(1, "marktext.exe", 0, path: @"C:\Program Files\MarkText\marktext.exe") with
            {
                CommandLine = "\"C:\\Program Files\\MarkText\\marktext.exe\" \"C:\\Demo\\projects\\wintask\\README.md\"",
            },
            Row(2, "other.exe", 0, path: @"C:\Demo\projects\wintask\tools\other.exe"),
            Row(3, "plain.exe", 0, path: @"C:\Windows\System32\plain.exe"),
        ];

        ProcessViewRow[] view = ProcessViewLogic.BuildView(rows, "wintask", ProcessSort.Default, ProcessViewMode.List);

        await Assert.That(view.Length).IsEqualTo(2);
        await Assert.That(view.Single(r => r.Row.Pid == 1).SearchMatchField).IsEqualTo(ProcessSearchMatchField.CommandLine);
        await Assert.That(view.Single(r => r.Row.Pid == 2).SearchMatchField).IsEqualTo(ProcessSearchMatchField.Path);
    }

    [Test]
    public async Task Search_match_excerpt_keeps_query_and_truncates_long_command_lines()
    {
        ProcessRow row = Row(1, "marktext.exe", 0, path: @"C:\Program Files\MarkText\marktext.exe") with
        {
            CommandLine = "\"C:\\Program Files\\MarkText\\marktext.exe\" --some-long-switch "
                + new string('x', 200)
                + " \"C:\\Demo\\projects\\wintask\\README.md\"",
        };

        string? excerpt = ProcessViewLogic.SearchMatchExcerpt(row, ProcessSearchMatchField.CommandLine, "wintask");

        await Assert.That(excerpt).IsNotNull();
        await Assert.That(excerpt!).Contains("wintask").WithComparison(StringComparison.OrdinalIgnoreCase);
        await Assert.That(excerpt!.StartsWith('…')).IsTrue();
        await Assert.That(excerpt.Length).IsLessThanOrEqualTo(160);
    }

    [Test]
    public async Task Power_sort_uses_level_and_keeps_missing_last()
    {
        ProcessRow[] rows =
        [
            Row(1, "A", 1, ProcessPowerLevel.VeryLow),
            Row(2, "B", 1, null),
            Row(3, "C", 1, ProcessPowerLevel.VeryHigh),
        ];

        ProcessRow[] sorted = ProcessViewLogic.FilterAndSort(rows, null, new ProcessSort(ProcessColumnKey.Power, Descending: true));

        await Assert.That(sorted.Select(r => r.Name)).IsEquivalentTo(["C", "A", "B"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Synthetic_factory_is_deterministic_and_covers_na_rows()
    {
        ProcessRow[] first = ProcessRowFactory.CreateSynthetic(1000);
        ProcessRow[] second = ProcessRowFactory.CreateSynthetic(1000);

        await Assert.That(first.Length).IsEqualTo(1000);
        await Assert.That(first[0]).IsEqualTo(second[0]);
        await Assert.That(first[^1]).IsEqualTo(second[^1]);
        await Assert.That(first).Contains(r => r.CpuPercent is null);
        await Assert.That(first).Contains(r => r.Status == "效率模式");
        await Assert.That(ProcessViewLogic.FilterAndSort(first, null, ProcessSort.Default).Length).IsEqualTo(1000);
    }
}
