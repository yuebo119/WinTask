using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Render;
using AwAUI.Text;
using AwAUI.Text.Testing;
using AwAUI.UI;
using WinTask.Domain;
using WinTask.Engine;

namespace WinTask.UI.HeadlessTests;

[NotInParallel("HeadlessUi")]
public sealed class ChartRenderingTests
{
    private sealed class TestHost
    {
        private readonly RenderPipeline _pipeline;
        private readonly UIRoot _root;

        public TestHost(Node root, float width = 620, float height = 180)
        {
            _pipeline = new RenderPipeline(new TestTextEngine());
            _pipeline.SetViewport(new Size(width, height), 1f);
            _root = new UIRoot { Pipeline = _pipeline };
            _root.Mount(root);
            RunFrames();
        }

        public UIRoot Root => _root;

        public void RunFrames(int count = 8)
        {
            for (int i = 0; i < count && _root.NeedsFrame; i++)
            {
                _root.RunFrame();
            }
        }

        public byte[] Render(int width = 620, int height = 180)
        {
            RunFrames();
            var backend = new SoftwareRenderBackend();
            using RenderTarget target = backend.CreateOffscreenTarget(new PixelSize(width, height), 1f);
            var options = new RenderOptions(Color.White, null, null, null, _pipeline.VisualSlots);
            target.Render(_pipeline.Frame, in options);
            byte[] pixels = new byte[width * height * 4];
            target.ReadPixels(new PixelRect(0, 0, width, height), pixels, PixelFormat.Rgba8888);
            return pixels;
        }
    }

    private sealed class ChartHarness : Component
    {
        private readonly Ref<Element> _surfaceRef = new();
        private readonly Action<DrawingSurfacePaintContext> _draw;
        private readonly ChartPlotPainter _painter = new();
        private readonly ChartStyleCache _styles = new();

        public ChartHarness(IReadOnlyList<double?> series, bool dark = false, bool mini = false)
        {
            Series = series;
            Dark = dark;
            Mini = mini;
            _draw = Draw;
        }

        public IReadOnlyList<double?> Series { get; set; }

        public bool Dark { get; }

        public bool Mini { get; }

        public int DrawCount { get; private set; }

        public void InvalidateSurface()
        {
            if (_surfaceRef.Current is DrawingSurfaceElement surface)
            {
                surface.InvalidatePaint();
            }
        }

        protected override Node Build() => new Div
        {
            Style = "position:relative;width:620px;height:180px;",
            Children =
            [
                new DrawingSurface
                {
                    Ref = _surfaceRef,
                    Draw = _draw,
                    ClipToBounds = true,
                    Style = "position:absolute;left:0;top:0;width:100%;height:100%;",
                },
            ],
        };

        private void Draw(DrawingSurfacePaintContext ctx)
        {
            DrawCount++;
            var view = new ChartSeriesView(Series, null, 100);
            _painter.PaintArea(ctx.DrawingContext, ctx.ContentBox, 620, 180, in view, "#3b82f6", null, Dark, Mini, _styles);
        }
    }

    private sealed class CacheHost : Component
    {
        public State<bool> Show { get; } = new(true);

        public ChartAreaView Chart { get; } = new();

        protected override Node Build()
        {
            _ = Show.Value;
            return new Div
            {
                Style = "position:relative;width:620px;height:180px;",
                Children = Show.Value ? [Chart] : [new Div()],
            };
        }
    }

    [Test]
    public async Task ChartStyleCache_caches_styles_by_key_bounds_entries_and_clears()
    {
        var cache = new ChartStyleCache();
        AreaChartStyle area = cache.GetAreaStyle("#3b82f6", dark: false, 180, mini: false);
        AreaChartStyle same = cache.GetAreaStyle("#3b82f6", dark: false, 180, mini: false);
        await Assert.That(ReferenceEquals(area, same)).IsTrue();
        await Assert.That(cache.EntryCount).IsEqualTo(1);
        AreaChartStyle dark = cache.GetAreaStyle("#3b82f6", dark: true, 180, mini: false);
        AreaChartStyle mini = cache.GetAreaStyle("#3b82f6", dark: false, 180, mini: true);
        AreaChartStyle otherHeight = cache.GetAreaStyle("#3b82f6", dark: false, 92, mini: false);
        AreaChartStyle otherColor = cache.GetAreaStyle("#22c55e", dark: false, 180, mini: false);
        await Assert.That(ReferenceEquals(area, dark)).IsFalse();
        await Assert.That(ReferenceEquals(area, mini)).IsFalse();
        await Assert.That(ReferenceEquals(area, otherHeight)).IsFalse();
        await Assert.That(ReferenceEquals(area, otherColor)).IsFalse();
        await Assert.That(cache.EntryCount).IsEqualTo(5);

        for (int i = 0; i < 20; i++)
        {
            _ = cache.GetAreaStyle("#" + (0x100000 + i).ToString("X6", System.Globalization.CultureInfo.InvariantCulture), dark: false, 180, mini: false);
        }

        await Assert.That(cache.EntryCount).IsLessThanOrEqualTo(18);

        CoreChartStyle core = cache.GetCoreStyle(dark: false, 56);
        CoreChartStyle coreSame = cache.GetCoreStyle(dark: false, 56);
        await Assert.That(ReferenceEquals(core, coreSame)).IsTrue();
        await Assert.That(ReferenceEquals(core, cache.GetCoreStyle(dark: true, 56))).IsFalse();

        TextEngine engine = new TestTextEngine();
        var style = new ParagraphStyle { MaxLines = 1, WhiteSpace = WhiteSpace.NoWrap };
        TextLayout layout = cache.GetTextLayout(engine, "100%", 0, style, 256);
        TextLayout sameLayout = cache.GetTextLayout(engine, "100%", 0, style, 256);
        await Assert.That(ReferenceEquals(layout, sameLayout)).IsTrue();
        await Assert.That(ReferenceEquals(layout, cache.GetTextLayout(engine, "101%", 0, style, 256))).IsFalse();

        cache.Clear();
        await Assert.That(cache.EntryCount).IsEqualTo(0);
        await Assert.That(ReferenceEquals(cache.GetAreaStyle("#3b82f6", dark: false, 180, mini: false), area)).IsFalse();
    }

    [Test]
    public async Task E09_plot_geometry_maps_real_timestamps_and_nearest_time_index()
    {
        var box = new Rect(12f, 8f, 620f, 180f);
        PlotGeometry geometry = PlotGeometry.ForArea(box, 620f, 180f);
        long?[] timestamps = [1_000_000L, 1_001_000L, 1_005_000L];
        await Assert.That(PlotGeometry.TryGetTimeRange(timestamps, 0, timestamps.Length, out long min, out long max)).IsTrue();
        await Assert.That(min).IsEqualTo(1_000_000L);
        await Assert.That(max).IsEqualTo(1_005_000L);
        double quarter = geometry.ViewXForPoint(1, 3, timestamps, 0, useTimeAxis: true, min, max);
        await Assert.That(quarter).IsCloseTo(geometry.PlotWidth * 0.2d, 0.001);
        int nearest = geometry.NearestIndexForTime(
            geometry.Box.X + (float)(geometry.ViewXForTime(1_001_000L, min, max) * geometry.ScaleX),
            timestamps,
            0,
            timestamps.Length,
            min,
            max);
        await Assert.That(nearest).IsEqualTo(1);
        await Assert.That(PlotGeometry.TryGetTimeRange([null, null], 0, 2, out _, out _)).IsFalse();
    }

    [Test]
    public async Task E09_performance_history_tracks_time_sequence_quality_and_updates_supplemental_tick_in_place()
    {
        var history = new PerformanceHistory();
        var system = new SystemMetrics
        {
            Cpu = new CpuSystemMetrics { TotalPercent = MetricValue<double>.Valid(20, MetricSource.NtSnapshot), LogicalProcessorCount = 4 },
            Memory = new MemorySystemMetrics { UsedBytes = MetricValue<long>.Valid(100, MetricSource.Win32), TotalBytes = MetricValue<long>.Valid(1000, MetricSource.Win32) },
            Gpus = [new GpuAdapterMetrics { Index = 0, Name = "GPU 0", UtilizationPercent = MetricValue<double>.Valid(30, MetricSource.Pdh) }],
        };
        SourceSnapshotState State(string name, SourceFreshness freshness, long sequence) =>
            new(name, freshness, sequence, 0, 0, 0, 0, 1000, 2500, 10000, null);
        SourceSnapshotState[] states = [State(SourceNames.NtSnapshot, SourceFreshness.Fresh, 1), State(SourceNames.Gpu, SourceFreshness.Fresh, 1)];
        history.Append(system, null, states, 1_700_000_000_000L, 1);
        history.Append(system, null, states, 1_700_000_001_000L, 2);
        await Assert.That(history.Cpu.Last()).IsEqualTo(20d);
        await Assert.That(history.Timestamps[^1]).IsEqualTo(1_700_000_001_000L);
        await Assert.That(history.SourceSequences[^1]).IsEqualTo(2L);
        await Assert.That(history.Qualities[^1]).IsEqualTo(ChartPointQuality.Valid);

        // Same timestamp + same sequence is a duplicate and must not append or mutate.
        int beforeCount = history.CountValidForTest();
        history.Append(system, null, states, 1_700_000_001_000L, 2);
        await Assert.That(history.CountValidForTest()).IsEqualTo(beforeCount);

        // Same timestamp with a newer GPU source sequence updates the latest point in place.
        system = system with
        {
            Gpus = [new GpuAdapterMetrics { Index = 0, Name = "GPU 0", UtilizationPercent = MetricValue<double>.Valid(80, MetricSource.Pdh) }],
        };
        history.Append(
            system,
            null,
            [State(SourceNames.NtSnapshot, SourceFreshness.Fresh, 2), State(SourceNames.Gpu, SourceFreshness.Fresh, 2)],
            1_700_000_001_000L,
            3);
        await Assert.That(history.CountValidForTest()).IsEqualTo(beforeCount);
        await Assert.That(history.Gpu(0).Last()).IsEqualTo(80d);
        await Assert.That(history.Timestamps[^1]).IsEqualTo(1_700_000_001_000L);

        // Older timestamps are ignored; stale source quality is recorded for new points.
        history.Append(system, null, states, 1_699_999_999_000L, 4);
        await Assert.That(history.CountValidForTest()).IsEqualTo(beforeCount);
        history.Append(system, null, [State(SourceNames.NtSnapshot, SourceFreshness.Stale, 2)], 1_700_000_002_000L, 5);
        await Assert.That(history.Timestamps[^1]).IsEqualTo(1_700_000_002_000L);
        await Assert.That(history.Qualities[^1]).IsEqualTo(ChartPointQuality.Stale);
        await Assert.That(history.Cpu.Last()).IsNull();
    }

    [Test]
    public async Task E09_tsv_export_uses_real_timestamp_column_matching_chart_model()
    {
        long timestamp = 1_700_000_000_000L;
        var resource = new PerformanceResource(
            "cpu",
            PerformanceResourceKind.Cpu,
            "C",
            "CPU",
            "—",
            "50%",
            50,
            100,
            [50, 60],
            [],
            null,
            0,
            0,
            null,
            [timestamp, timestamp + 1000]);
        string tsv = PerformancePage.BuildSeriesTsv(resource);
        string expected = DateTimeOffset.FromUnixTimeMilliseconds(timestamp).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        await Assert.That(tsv).Contains("时间").WithComparison(StringComparison.Ordinal);
        await Assert.That(tsv).Contains(expected).WithComparison(StringComparison.Ordinal);
        await Assert.That(tsv).Contains("50").WithComparison(StringComparison.Ordinal);
    }

    [Test]
    public async Task PlotGeometry_shared_mapping_aligns_curve_crosshair_and_hover_point()
    {
        var box = new Rect(12f, 8f, 620f, 180f);
        PlotGeometry geometry = PlotGeometry.ForArea(box, 620f, 180f);
        await Assert.That((double)geometry.SurfaceX(0, 2)).IsCloseTo(12d, 0.01);
        await Assert.That((double)geometry.SurfaceX(1, 2)).IsCloseTo(12d + 615.2d, 0.05);
        await Assert.That((double)geometry.SurfaceY(50d, 100d)).IsCloseTo(8d + (3.4d + ((180d - 6.8d) / 2d)), 0.05);
        await Assert.That(geometry.NearestIndex(geometry.SurfaceX(1, 2), 2)).IsEqualTo(1);
        await Assert.That(geometry.NearestIndex(geometry.SurfaceX(0, 2), 2)).IsEqualTo(0);
        await Assert.That(geometry.NearestIndex(box.X + box.Width, 4)).IsEqualTo(3);
        await Assert.That(geometry.NearestIndex(box.X, 4)).IsEqualTo(0);
    }

    [Test]
    public async Task ChartPlotPainter_breaks_missing_values_and_preserves_real_zero_and_single_points()
    {
        var styles = new ChartStyleCache();
        var painter = new ChartPlotPainter();
        int Commands(IReadOnlyList<double?> series, bool core = false)
        {
            using var dc = new DrawingContext(4096);
            if (core)
            {
                painter.PaintCore(dc, new Rect(0, 0, 160, 56), 160, 56, series, dark: false, styles);
            }
            else
            {
                var view = new ChartSeriesView(series, null, 100);
                painter.PaintArea(dc, new Rect(0, 0, 620, 180), 620, 180, in view, "#3b82f6", null, dark: false, mini: false, styles);
            }

            return dc.CommandByteLength;
        }

        int emptyArea = Commands([]);
        int nullArea = Commands([null, null, null, null]);
        int singleArea = Commands([null, null, 50]);
        int zeroArea = Commands([0, 0, 0, 0]);
        int continuousArea = Commands([10, 20, 30, 40, 50]);
        int gapArea = Commands([10, 20, null, 30, 40]);
        await Assert.That(nullArea).IsEqualTo(emptyArea).Because("all-missing series draws no plot and is never interpolated");
        await Assert.That(singleArea).IsGreaterThan(emptyArea).Because("a single valid sample is painted as a point");
        await Assert.That(zeroArea).IsGreaterThan(emptyArea).Because("a real zero is a valid baseline sample, not missing");
        await Assert.That(gapArea).IsGreaterThan(continuousArea).Because("a missing gap splits the series into two painted segments");

        int emptyCore = Commands([], core: true);
        int nullCore = Commands([null, null], core: true);
        int singleCore = Commands([50], core: true);
        int zeroCore = Commands([0, 0], core: true);
        await Assert.That(nullCore).IsEqualTo(emptyCore);
        await Assert.That(singleCore).IsGreaterThan(emptyCore);
        await Assert.That(zeroCore).IsGreaterThan(emptyCore);
    }

    [Test]
    public async Task ChartPlotPainter_renders_gaps_zero_single_points_and_live_redraws()
    {
        double?[] gapSeries = [80, 80, 80, null, null, 20, 20, 20];
        var harness = new ChartHarness(gapSeries);
        var host = new TestHost(harness);
        byte[] pixels = host.Render();
        await Assert.That(CountBlue(pixels, 620, 180, 40, 180, 0, 180)).IsGreaterThan(0).Because("left segment draws the series");
        await Assert.That(CountBlue(pixels, 620, 180, 300, 380, 0, 180)).IsEqualTo(0).Because("missing samples break the line instead of interpolating");
        await Assert.That(CountBlue(pixels, 620, 180, 450, 580, 0, 180)).IsGreaterThan(0).Because("right segment restarts after the gap");
        int drawsAfterFirst = harness.DrawCount;

        for (int i = 0; i < gapSeries.Length; i++)
        {
            gapSeries[i] = 80;
        }

        harness.InvalidateSurface();
        host.RunFrames();
        byte[] updated = host.Render();
        await Assert.That(harness.DrawCount).IsGreaterThan(drawsAfterFirst).Because("invalidation repaints the surface");
        await Assert.That(CountBlue(updated, 620, 180, 300, 380, 0, 180)).IsGreaterThan(0).Because("redraw fills the former gap after the data changes");
        await Assert.That(CountPixelDiffs(pixels, updated)).IsGreaterThan(200);

        var empty = new ChartHarness([null, null, null]);
        var emptyHost = new TestHost(empty);
        byte[] emptyPixels = emptyHost.Render();
        await Assert.That(CountBlue(emptyPixels, 620, 180, 0, 620, 0, 180)).IsEqualTo(0).Because("all-missing data paints no fabricated line");

        var zero = new ChartHarness([0, 0, 0, 0]);
        var zeroHost = new TestHost(zero);
        byte[] zeroPixels = zeroHost.Render();
        await Assert.That(CountBlue(zeroPixels, 620, 180, 40, 560, 168, 180)).IsGreaterThan(0).Because("real zero sits on the baseline");
        await Assert.That(CountBlue(zeroPixels, 620, 180, 40, 560, 0, 40)).IsEqualTo(0);

        var single = new ChartHarness([null, null, 50]);
        var singleHost = new TestHost(single);
        byte[] singlePixels = singleHost.Render();
        await Assert.That(CountBlue(singlePixels, 620, 180, 605, 620, 70, 110)).IsGreaterThan(0).Because("a single valid sample renders a point at its value");
    }

    [Test]
    public async Task ChartAreaView_keeps_tree_identity_across_revisions_and_clears_caches_on_unmount()
    {
        var harness = new CacheHost();
        harness.Chart.SeriesA = [10, 20, 30, 40];
        harness.Chart.Max = 100;
        var host = new TestHost(harness);
        host.RunFrames();
        await Assert.That(harness.Chart.StyleCacheEntryCount).IsGreaterThan(0).Because("painting the chart populates its style cache");

        List<Element> surfaces() => FindAll(host.Root.RootElement, e => e.HasClass("wt-chart-svg"));
        Element before = await Assert.That(surfaces()).HasSingleItem();
        harness.Chart.SeriesA = [60, 50, 40, 30];
        host.RunFrames();
        Element after = await Assert.That(surfaces()).HasSingleItem();
        await Assert.That(ReferenceEquals(before, after)).IsTrue().Because("live revisions repaint the surface without rebuilding the chart tree");

        harness.Show.Value = false;
        host.RunFrames();
        await Assert.That(surfaces().Count).IsEqualTo(0);
        await Assert.That(harness.Chart.StyleCacheEntryCount).IsEqualTo(0).Because("unmounting releases cached brushes and layouts");
    }

    private static List<Element> FindAll(Element root, Func<Element, bool> predicate)
    {
        var result = new List<Element>();
        var stack = new Stack<Element>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            Element element = stack.Pop();
            if (predicate(element))
            {
                result.Add(element);
            }

            for (int i = element.Children.Count - 1; i >= 0; i--)
            {
                stack.Push(element.Children[i]);
            }
        }

        return result;
    }

    private static int CountBlue(byte[] pixels, int width, int height, int x0, int x1, int y0, int y1)
    {
        int count = 0;
        for (int y = Math.Max(0, y0); y < Math.Min(height, y1); y++)
        {
            for (int x = Math.Max(0, x0); x < Math.Min(width, x1); x++)
            {
                int offset = ((y * width) + x) * 4;
                int r = pixels[offset];
                int g = pixels[offset + 1];
                int b = pixels[offset + 2];
                if (b > r + 24 && b > g + 8)
                {
                    count++;
                }
            }
        }

        return count;
    }

    private static int CountPixelDiffs(byte[] before, byte[] after)
    {
        int diff = 0;
        for (int i = 0; i + 3 < before.Length; i += 4)
        {
            if (before[i] != after[i] || before[i + 1] != after[i + 1] || before[i + 2] != after[i + 2])
            {
                diff++;
            }
        }

        return diff;
    }
}
