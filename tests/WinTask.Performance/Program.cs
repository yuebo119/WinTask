using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using AwAUI;
using AwAUI.Text.Testing;
using AwAUI.UI;
using WinTask.Domain;
using WinTask.Engine;
using WinTask.UI;

namespace WinTask.Performance;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (Array.IndexOf(args, "--history") >= 0)
        {
            try
            {
                Console.WriteLine(HistoryProbe.Run(ParseString(args, "--out")));
                return 0;
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine("History probe failed: " + ex.Message);
                return 1;
            }
        }

        if (Array.IndexOf(args, "--verify-timing") >= 0)
        {
            return VerifyTimingBoundary();
        }

        int rowCount = ParseInt(args, "--rows", 1000);
        int iterations = ParseInt(args, "--iterations", 30);
        string? outPath = ParseString(args, "--out");

        ProcessColumns data = ProcessRowFactory.CreateSyntheticColumns(rowCount);
        var sortMetrics = MeasureSort(data, iterations);
        var tableMetrics = MeasureTable(data, iterations);

        var report = new Phase0Report(
            DateTimeOffset.UtcNow,
            rowCount,
            iterations,
            Environment.ProcessorCount,
            Environment.Version.ToString(),
            sortMetrics,
            tableMetrics);

        string json = JsonSerializer.Serialize(report, Phase0JsonContext.Default.Phase0Report);
        if (!string.IsNullOrWhiteSpace(outPath))
        {
            string? directory = Path.GetDirectoryName(Path.GetFullPath(outPath));
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(outPath, json);
        }

        Console.WriteLine(json);
        return 0;
    }

    private static SortMetrics MeasureSort(ProcessColumns data, int iterations)
    {
        var rows = new ProcessRowCollection(data, data.Count);
        for (int i = 0; i < 5; i++)
        {
            Consume(ProcessViewLogic.FilterAndSort(rows, null, ProcessSort.Default));
        }

        var samples = new List<double>(iterations);
        var sw = new Stopwatch();
        for (int i = 0; i < iterations; i++)
        {
            var sort = new ProcessSort((ProcessColumnKey)(i % 8), Descending: i % 2 == 0);
            sw.Restart();
            ProcessRowView[] result = ProcessViewLogic.FilterAndSort(rows, null, sort);
            sw.Stop();
            Consume(result);
            samples.Add(sw.Elapsed.TotalMilliseconds);
        }

        return new SortMetrics(samples.Average(), P95(samples), samples.Max());
    }

    private static TableMetrics MeasureTable(ProcessColumns data, int iterations)
    {
        var pipeline = new RenderPipeline(new TestTextEngine());
        pipeline.SetViewport(new Size(1240, 800), 1f);
        var root = new UIRoot { Pipeline = pipeline };
        var rows = new ProcessRowCollection(data, data.Count);
        var table = new ProcessTable
        {
            Rows = ProcessViewLogic.BuildView(rows, null, ProcessSort.Default, ProcessViewMode.List),
            Columns = ProcessRow.DefaultColumns,
            Selected = new HashSet<ProcessKey>(),
        };
        var sw = new Stopwatch();

        sw.Restart();
        root.Mount(table);
        for (int i = 0; i < 8 && root.NeedsFrame; i++)
        {
            root.RunFrame();
        }

        sw.Stop();
        double mountMs = sw.Elapsed.TotalMilliseconds;

        int initialItems = CountItems(root.RootElement);
        double extentHeight = FindExtent(root.RootElement)?.GetBoundingClientRect().Height ?? 0;

        // Warm up both scroll paths so JIT, first text shaping and layer allocation are not
        // charged to the measured samples.
        var warmupJump = new List<double>(5);
        double warmupMaxOffset = table.ScrollController.MaxOffset.Y;
        for (int i = 1; i <= 5; i++)
        {
            MeasureInputToFrame(
                () => table.ScrollController.JumpTo(0, warmupMaxOffset * i / 5),
                () => root.RunFrame(),
                warmupJump);
        }

        table.ScrollController.JumpTo(0, 0);
        root.RunFrame();

        var jumpSamples = new List<double>(iterations);
        var jumpStyleMs = new List<double>(iterations);
        var jumpLayoutMs = new List<double>(iterations);
        var jumpPaintMs = new List<double>(iterations);
        var jumpStyled = new List<int>(iterations);
        var jumpParagraphs = new List<int>(iterations);
        var jumpCommands = new List<int>(iterations);
        int maxItems = initialItems;
        for (int i = 1; i <= iterations; i++)
        {
            double maxOffset = table.ScrollController.MaxOffset.Y;
            MeasureInputToFrame(
                () => table.ScrollController.JumpTo(0, maxOffset * i / iterations),
                () => root.RunFrame(),
                jumpSamples);
            FrameTimings timings = pipeline.LastTimings;
            jumpStyleMs.Add(timings.StyleMs);
            jumpLayoutMs.Add(timings.LayoutMs);
            jumpPaintMs.Add(timings.PaintMs);
            jumpStyled.Add(timings.StyledElements);
            jumpParagraphs.Add(timings.ParagraphsBuilt);
            jumpCommands.Add(timings.CommandCount);
            maxItems = Math.Max(maxItems, CountItems(root.RootElement));
        }

        bool lastRowRealized = HasItemPosition(root.RootElement, data.Count);

        table.ScrollController.JumpTo(0, 0);
        root.RunFrame();
        double smoothMax = table.ScrollController.MaxOffset.Y;
        for (int i = 1; i <= 5; i++)
        {
            MeasureInputToFrame(
                () => table.ScrollController.JumpTo(0, Math.Min(smoothMax, i * 96d)),
                () => root.RunFrame(),
                warmupJump);
        }

        table.ScrollController.JumpTo(0, 0);
        root.RunFrame();
        var smoothSamples = new List<double>(iterations);
        for (int i = 1; i <= iterations; i++)
        {
            MeasureInputToFrame(
                () => table.ScrollController.JumpTo(0, Math.Min(smoothMax, i * 96d)),
                () => root.RunFrame(),
                smoothSamples);
        }

        return new TableMetrics(
            mountMs,
            P95(jumpSamples),
            jumpSamples.Max(),
            P95(smoothSamples),
            smoothSamples.Max(),
            initialItems,
            maxItems,
            extentHeight,
            lastRowRealized,
            new FramePhaseMetrics(
                jumpStyleMs.Average(),
                jumpLayoutMs.Average(),
                jumpPaintMs.Average(),
                jumpStyled.Average(),
                jumpParagraphs.Average(),
                jumpCommands.Average()),
            jumpSamples.ToArray(),
            smoothSamples.ToArray(),
            iterations);
    }

    /// <summary>
    /// Input-to-frame timing boundary: starts before the input dispatch (e.g. JumpTo or key
    /// handling), so synchronous scroll/selection work is charged to the same frame sample.
    /// </summary>
    private static void MeasureInputToFrame(Action input, Action frame, List<double> samples)
    {
        var sw = new Stopwatch();
        sw.Restart();
        input();
        frame();
        sw.Stop();
        samples.Add(sw.Elapsed.TotalMilliseconds);
    }

    /// <summary>
    /// Negative control for the input timing boundary: a simulated 300 ms blocking input must be
    /// included by the new boundary and must be invisible to the old post-input timing.
    /// </summary>
    private static int VerifyTimingBoundary()
    {
        const double BlockMs = 300;
        var newSamples = new List<double>(1);
        MeasureInputToFrame(() => Thread.Sleep((int)BlockMs), () => { }, newSamples);
        var oldSw = new Stopwatch();
        Thread.Sleep((int)BlockMs);
        oldSw.Restart();
        oldSw.Stop();

        double newMeasured = newSamples[0];
        double oldMeasured = oldSw.Elapsed.TotalMilliseconds;
        bool ok = newMeasured >= BlockMs * 0.9 && oldMeasured < 50;
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"timing-boundary negative-control: new={newMeasured:0.0}ms old={oldMeasured:0.0}ms ok={ok}"));
        return ok ? 0 : 1;
    }

    private static int CountItems(Element root)
    {
        int count = 0;
        var stack = new Stack<Element>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            Element e = stack.Pop();
            if (e.GetAttribute("part") == "item")
            {
                count++;
            }

            for (int i = e.Children.Count - 1; i >= 0; i--)
            {
                stack.Push(e.Children[i]);
            }
        }

        return count;
    }

    private static Element? FindExtent(Element root)
    {
        var stack = new Stack<Element>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            Element e = stack.Pop();
            if ((e.GetAttribute("class") ?? string.Empty).Contains("wt-pt-spacer", StringComparison.Ordinal))
            {
                return e;
            }

            for (int i = e.Children.Count - 1; i >= 0; i--)
            {
                stack.Push(e.Children[i]);
            }
        }

        return null;
    }

    private static bool HasItemPosition(Element root, int position)
    {
        string expected = position.ToString(CultureInfo.InvariantCulture);
        var stack = new Stack<Element>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            Element e = stack.Pop();
            if (e.GetAttribute("part") == "item" && e.GetAttribute("aria-posinset") == expected)
            {
                return true;
            }

            for (int i = e.Children.Count - 1; i >= 0; i--)
            {
                stack.Push(e.Children[i]);
            }
        }

        return false;
    }

    private static void Consume(ProcessRowView[] rows)
    {
        if (rows.Length > 0 && rows[0].Name.Length < 0)
        {
            Console.WriteLine(rows[0].Name);
        }
    }

    private static double P95(IReadOnlyList<double> values)
    {
        double[] sorted = values.OrderBy(v => v).ToArray();
        int index = (int)Math.Ceiling(sorted.Length * 0.95) - 1;
        return sorted[Math.Clamp(index, 0, sorted.Length - 1)];
    }

    private static int ParseInt(string[] args, string name, int fallback)
    {
        string? value = ParseString(args, name);
        return value is not null && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) && parsed > 0
            ? parsed
            : fallback;
    }

    private static string? ParseString(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}

internal sealed record SortMetrics(double AverageMs, double P95Ms, double MaxMs);

internal sealed record TableMetrics(
    double MountMs,
    double JumpFrameP95Ms,
    double JumpFrameMaxMs,
    double SmoothFrameP95Ms,
    double SmoothFrameMaxMs,
    int InitialRealizedRows,
    int MaxRealizedRows,
    double ExtentHeight,
    bool LastRowRealized,
    FramePhaseMetrics JumpPhases,
    double[] JumpFrameSamplesMs,
    double[] SmoothFrameSamplesMs,
    int SampleCount);

internal sealed record FramePhaseMetrics(
    double StyleMs,
    double LayoutMs,
    double PaintMs,
    double StyledElements,
    double ParagraphsBuilt,
    double Commands);

internal sealed record Phase0Report(
    DateTimeOffset Timestamp,
    int RowCount,
    int Iterations,
    int LogicalProcessors,
    string RuntimeVersion,
    SortMetrics Sort,
    TableMetrics Table);

[JsonSerializable(typeof(Phase0Report))]
internal sealed partial class Phase0JsonContext : JsonSerializerContext
{
}
