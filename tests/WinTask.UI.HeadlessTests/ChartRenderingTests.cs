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

    private sealed class CoreChartHarness : Component
    {
        private readonly Ref<Element> _surfaceRef = new();
        private readonly Action<DrawingSurfacePaintContext> _draw;
        private readonly ChartPlotPainter _painter = new();
        private readonly ChartStyleCache _styles = new();

        public CoreChartHarness(IReadOnlyList<double?> series, bool dark = false)
        {
            Series = series;
            Dark = dark;
            _draw = Draw;
        }

        public IReadOnlyList<double?> Series { get; set; }

        public bool Dark { get; }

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
            _painter.PaintCore(ctx.DrawingContext, ctx.ContentBox, 160, 56, Series, Dark, _styles);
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
    public async Task E09_variable_intervals_pause_resume_and_missing_quality_stay_uninterpolated()
    {
        var history = new PerformanceHistory();
        SystemMetrics System(double cpu, double gpu) => new()
        {
            Cpu = new CpuSystemMetrics { TotalPercent = MetricValue<double>.Valid(cpu, MetricSource.NtSnapshot), LogicalProcessorCount = 4 },
            Memory = new MemorySystemMetrics { UsedBytes = MetricValue<long>.Valid(100, MetricSource.Win32), TotalBytes = MetricValue<long>.Valid(1000, MetricSource.Win32) },
            Gpus = [new GpuAdapterMetrics { Index = 0, Name = "GPU 0", UtilizationPercent = MetricValue<double>.Valid(gpu, MetricSource.Pdh) }],
        };
        SourceSnapshotState State(string name, SourceFreshness freshness, long sequence) =>
            new(name, freshness, sequence, 0, 0, 0, 0, 1000, 2500, 10000, null);
        SourceSnapshotState FreshNt(long sequence) => State(SourceNames.NtSnapshot, SourceFreshness.Fresh, sequence);

        long baseTs = 1_700_000_000_000L;
        // 0.5 s, 1 s, 2 s, 5 s intervals followed by a 20 s paused gap and resume.
        long[] timestamps = [baseTs, baseTs + 500, baseTs + 1_500, baseTs + 3_500, baseTs + 8_500, baseTs + 28_500];
        double[] cpuValues = [10, 20, 30, 40, 50, 60];
        for (int i = 0; i < timestamps.Length; i++)
        {
            history.Append(System(cpuValues[i], 5 + i), null, [FreshNt(i + 1)], timestamps[i], i + 1);
        }

        await Assert.That(history.CountValidForTest()).IsEqualTo(timestamps.Length);
        await Assert.That(history.Timestamps.TakeLast(timestamps.Length).Select(t => t ?? 0L).SequenceEqual(timestamps)).IsTrue()
            .Because("chart timestamps preserve exact real sample times across variable intervals and pause gaps");
        await Assert.That(history.Cpu.TakeLast(timestamps.Length).Select(v => v ?? -1d).SequenceEqual(cpuValues)).IsTrue();
        await Assert.That(history.Qualities[^1]).IsEqualTo(ChartPointQuality.Valid);
        await Assert.That(PlotGeometry.TryGetTimeRange(history.Timestamps, history.Timestamps.Count - timestamps.Length, timestamps.Length, out long minTime, out long maxTime)).IsTrue();
        await Assert.That(minTime).IsEqualTo(baseTs);
        await Assert.That(maxTime).IsEqualTo(baseTs + 28_500);
        PlotGeometry geometry = PlotGeometry.ForArea(new Rect(0, 0, 620, 180), 620, 180);
        double pausedX = geometry.ViewXForPoint(4, timestamps.Length, history.Timestamps, history.Timestamps.Count - timestamps.Length, useTimeAxis: true, minTime, maxTime);
        await Assert.That(pausedX).IsCloseTo(((timestamps[4] - minTime) / (double)(maxTime - minTime)) * geometry.PlotWidth, 0.001d)
            .Because("a paused gap occupies horizontal space but synthesizes no points");

        // Stale source tick records a gap and stale quality without copying/interpolating the previous value.
        history.Append(System(99, 77), null, [State(SourceNames.NtSnapshot, SourceFreshness.Stale, 7)], baseTs + 29_500, 7);
        await Assert.That(history.CountValidForTest()).IsEqualTo(timestamps.Length + 1);
        await Assert.That(history.Cpu.Last()).IsNull().Because("stale NT metrics append missing values instead of the previous tick");
        await Assert.That(history.Qualities[^1]).IsEqualTo(ChartPointQuality.Stale);
        await Assert.That(history.Timestamps[^1]).IsEqualTo(baseTs + 29_500);

        // Unavailable source tick also records missing values (not zero).
        history.Append(System(88, 66), null, [State(SourceNames.NtSnapshot, SourceFreshness.Unavailable, 8)], baseTs + 30_500, 8);
        await Assert.That(history.Cpu.Last()).IsNull();
        await Assert.That(history.Qualities[^1]).IsEqualTo(ChartPointQuality.Unavailable);

        // Supplemental data at the same timestamp updates in place and keeps a single timeline point.
        int beforeSupplement = history.CountValidForTest();
        history.Append(System(73, 33), null, [FreshNt(9)], baseTs + 30_500, 9);
        await Assert.That(history.CountValidForTest()).IsEqualTo(beforeSupplement);
        await Assert.That(history.Cpu.Last()).IsEqualTo(73d);
        await Assert.That(history.Qualities[^1]).IsEqualTo(ChartPointQuality.Valid);
        await Assert.That(history.Timestamps[^1]).IsEqualTo(baseTs + 30_500);
    }

    [Test]
    public async Task E09_plot_geometry_scales_real_timestamp_positions_across_dpr_and_paints_gaps()
    {
        long baseTs = 1_700_000_000_000L;
        long?[] timestamps = [baseTs, baseTs + 1_000, baseTs + 3_000, baseTs + 7_000];
        await Assert.That(PlotGeometry.TryGetTimeRange(timestamps, 0, timestamps.Length, out long minTime, out long maxTime)).IsTrue();
        foreach (double dpr in new[] { 1d, 1.5d, 2d })
        {
            var box = new Rect(12f, 8f, (float)(620d * dpr), (float)(180d * dpr));
            PlotGeometry geometry = PlotGeometry.ForArea(box, 620f, 180f);
            await Assert.That((double)geometry.ScaleX).IsCloseTo(dpr, 0.001d);
            await Assert.That((double)geometry.ScaleY).IsCloseTo(dpr, 0.001d);
            for (int i = 0; i < timestamps.Length; i++)
            {
                double timedX = geometry.ViewXForPoint(i, timestamps.Length, timestamps, 0, useTimeAxis: true, minTime, maxTime);
                await Assert.That(timedX).IsCloseTo(((timestamps[i]!.Value - minTime) / (double)(maxTime - minTime)) * geometry.PlotWidth, 0.001d);
                float surfaceX = box.X + (float)(timedX * geometry.ScaleX);
                await Assert.That(geometry.NearestIndexForTime(surfaceX, timestamps, 0, timestamps.Length, minTime, maxTime)).IsEqualTo(i)
                    .Because($"DPR {dpr} keeps hover hit-testing aligned with the real-time x coordinate");
            }

            // A position near the third timestamp (after the 2 s gap) snaps to it, not to the dense index midpoint.
            double nearThird = geometry.ViewXForTime(baseTs + 2_900, minTime, maxTime);
            float nearThirdSurface = box.X + (float)(nearThird * geometry.ScaleX);
            await Assert.That(geometry.NearestIndexForTime(nearThirdSurface, timestamps, 0, timestamps.Length, minTime, maxTime)).IsEqualTo(2);
        }

        var gapHarness = new ChartHarness([80, 80, null, 20, 20]);
        var gapHost = new TestHost(gapHarness);
        byte[] gapPixels = gapHost.Render();
        await Assert.That(CountBlue(gapPixels, 620, 180, 40, 240, 0, 180)).IsGreaterThan(0).Because("the pre-gap segment is painted at pixel level");
        await Assert.That(CountBlue(gapPixels, 620, 180, 290, 340, 0, 180)).IsEqualTo(0).Because("the missing point leaves a real pixel gap with no interpolation");
        await Assert.That(CountBlue(gapPixels, 620, 180, 380, 580, 0, 180)).IsGreaterThan(0).Because("the post-gap segment resumes painting");
    }

    [Test]
    public async Task E09_dense_core_series_is_downsampled_without_losing_peaks_or_gaps()
    {
        var series = new double?[300];
        for (int i = 0; i < series.Length; i++)
        {
            series[i] = 20;
        }

        for (int i = 100; i <= 112; i++)
        {
            series[i] = null;
        }

        series[250] = 100;
        var harness = new CoreChartHarness(series);
        var host = new TestHost(harness);
        byte[] pixels = host.Render();
        await Assert.That(CountBlue(pixels, 620, 180, 500, 540, 0, 28)).IsGreaterThan(0)
            .Because("the 100% peak survives min/max bucket downsampling near the top of the surface");
        await Assert.That(CountBlue(pixels, 620, 180, 212, 228, 0, 180)).IsEqualTo(0)
            .Because("missing samples inside a bucket break the line instead of interpolating across the gap");
        await Assert.That(CountBlue(pixels, 620, 180, 40, 190, 0, 180)).IsGreaterThan(0);
        await Assert.That(CountBlue(pixels, 620, 180, 250, 490, 0, 180)).IsGreaterThan(0);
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

        int Segments(IReadOnlyList<double?> series, bool core = false)
        {
            _ = Commands(series, core);
            return painter.LastSegmentCount;
        }

        int emptyArea = Commands([]);
        int nullArea = Commands([null, null, null, null]);
        int singleArea = Commands([null, null, 50]);
        int zeroArea = Commands([0, 0, 0, 0]);
        int continuousArea = Commands([10, 20, 30, 40, 50]);
        _ = Commands([10, 20, null, 30, 40]);
        await Assert.That(nullArea).IsEqualTo(emptyArea).Because("all-missing series draws no plot and is never interpolated");
        await Assert.That(singleArea).IsGreaterThan(emptyArea).Because("a single valid sample is painted as a point");
        await Assert.That(zeroArea).IsGreaterThan(emptyArea).Because("a real zero is a valid baseline sample, not missing");
        await Assert.That(continuousArea).IsGreaterThan(0);
        await Assert.That(Segments([])).IsEqualTo(0);
        await Assert.That(Segments([null, null, null, null])).IsEqualTo(0);
        await Assert.That(Segments([null, null, 50])).IsEqualTo(1);
        await Assert.That(Segments([0, 0, 0, 0])).IsEqualTo(1);
        await Assert.That(Segments([10, 20, 30, 40, 50])).IsEqualTo(1);
        await Assert.That(Segments([10, 20, null, 30, 40])).IsEqualTo(2).Because("a missing gap splits the series into two painted segments");

        int emptyCore = Commands([], core: true);
        int nullCore = Commands([null, null], core: true);
        int singleCore = Commands([50], core: true);
        int zeroCore = Commands([0, 0], core: true);
        await Assert.That(nullCore).IsEqualTo(emptyCore);
        await Assert.That(singleCore).IsGreaterThan(emptyCore);
        await Assert.That(zeroCore).IsGreaterThan(emptyCore);
        await Assert.That(Segments([], core: true)).IsEqualTo(0);
        await Assert.That(Segments([null, null], core: true)).IsEqualTo(0);
        await Assert.That(Segments([50], core: true)).IsEqualTo(1);
        await Assert.That(Segments([10, 20, null, 30, 40], core: true)).IsEqualTo(2);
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

    [Test]
    public async Task Chart_style_gradients_match_pre_svg_palette_and_theme_rules()
    {
        var cache = new ChartStyleCache();
        AreaChartStyle light = cache.GetAreaStyle("#3b82f6", dark: false, 180, mini: false);
        AreaChartStyle dark = cache.GetAreaStyle("#3b82f6", dark: true, 180, mini: false);
        CoreChartStyle coreLight = cache.GetCoreStyle(dark: false, 56);
        CoreChartStyle coreDark = cache.GetCoreStyle(dark: true, 56);
        double baseSum = ChannelSum(light.BaseColor);
        await Assert.That(ChannelSum(light.TopColor)).IsLessThan(baseSum)
            .Because("light theme deepens the stroke toward the top like the pre-SVG gradient");
        await Assert.That(ChannelSum(light.MidColor)).IsGreaterThan(baseSum);
        await Assert.That(ChannelSum(light.BottomColor)).IsGreaterThan(ChannelSum(light.MidColor));
        await Assert.That(ChannelSum(dark.TopColor)).IsGreaterThan(ChannelSum(dark.MidColor));
        await Assert.That(ChannelSum(dark.MidColor)).IsGreaterThan(ChannelSum(dark.BottomColor));

        await Assert.That(ChannelSum(coreLight.TopColor)).IsLessThan(ChannelSum(coreLight.MidColor));
        await Assert.That(ChannelSum(coreLight.MidColor)).IsLessThan(ChannelSum(coreLight.BottomColor));
        await Assert.That(ChannelSum(coreDark.TopColor)).IsGreaterThan(ChannelSum(coreDark.MidColor));
        await Assert.That(ChannelSum(coreDark.MidColor)).IsGreaterThan(ChannelSum(coreDark.BottomColor));
        await Assert.That(ChannelSum(coreDark.TopColor)).IsGreaterThan(ChannelSum(coreLight.TopColor));
    }

    [Test]
    public async Task Area_ink_stroke_thickens_flat_segments_and_keeps_value_gradient()
    {
        double?[] lowSeries = Enumerable.Repeat<double?>(10d, 40).ToArray();
        double?[] highSeries = Enumerable.Repeat<double?>(50d, 40).ToArray();
        byte[] lowPixels = new TestHost(new ChartHarness(lowSeries)).Render();
        byte[] highPixels = new TestHost(new ChartHarness(highSeries)).Render();
        (int lowInk, double lowLuma) = BlueInkStats(lowPixels, 620, 180, 20, 560, 0, 180);
        (int highInk, double highLuma) = BlueInkStats(highPixels, 620, 180, 20, 560, 0, 180);
        await Assert.That(lowInk).IsGreaterThan(0);
        await Assert.That(highInk).IsBetween((int)(lowInk * 0.80d), (int)(lowInk * 1.20d))
            .Because("flat ink thickness depends on direction rather than value");
        await Assert.That(highLuma / highInk).IsLessThan(lowLuma / lowInk)
            .Because("the light-theme stroke gradient deepens toward high values");

        int flatThickness = LongestBlueVerticalRun(lowPixels, 620, 180, 310, 0, 180);
        double?[] zigzag = Enumerable.Range(0, 80).Select(i => (double?)(i % 2 == 0 ? 0d : 100d)).ToArray();
        byte[] steepPixels = new TestHost(new ChartHarness(zigzag)).Render();
        int steepThickness = MedianBlueHorizontalRun(steepPixels, 620, 180, 20, 560, 92);
        await Assert.That(flatThickness).IsGreaterThanOrEqualTo(4)
            .Because("horizontal stretches use the thick end of the ink profile");
        await Assert.That(steepThickness).IsGreaterThan(0);
        await Assert.That(steepThickness).IsLessThanOrEqualTo((int)(flatThickness * 0.7d))
            .Because("steep stretches taper to the thin end of the ink profile");

        byte[] lowMini = new TestHost(new ChartHarness(lowSeries, mini: true)).Render();
        byte[] highMini = new TestHost(new ChartHarness(highSeries, mini: true)).Render();
        (int lowMiniInk, _) = BlueInkStats(lowMini, 620, 180, 20, 560, 0, 180);
        (int highMiniInk, _) = BlueInkStats(highMini, 620, 180, 20, 560, 0, 180);
        await Assert.That(lowMiniInk).IsGreaterThan(0);
        await Assert.That(highMiniInk).IsGreaterThan(0);
        await Assert.That(highMiniInk).IsBetween((int)(lowMiniInk * 0.75d), (int)(lowMiniInk * 1.25d))
            .Because("mini charts use the same ink law with a smaller profile");
    }

    [Test]
    public async Task Monotone_transition_between_nodes_is_smooth_and_never_overshoots()
    {
        Point[] output = [];
        double[] slopes = [];
        Point[] valley = [new Point(0f, 100f), new Point(100f, 20f), new Point(200f, 100f)];
        int count = ChartPlotPainter.FillSmoothTransition(valley, ref output, ref slopes);
        await Assert.That(count).IsGreaterThan(valley.Length).Because("sparse nodes receive intermediate samples for a smooth transition");
        await Assert.That((double)output[0].X).IsCloseTo(0d, 0.001d);
        await Assert.That((double)output[0].Y).IsCloseTo(100d, 0.001d);
        await Assert.That((double)output[count - 1].X).IsCloseTo(200d, 0.001d);
        await Assert.That((double)output[count - 1].Y).IsCloseTo(100d, 0.001d);
        int nearestToHalf = 0;
        double bestDx = double.MaxValue;
        for (int i = 0; i < count; i++)
        {
            double y = output[i].Y;
            await Assert.That(y).IsBetween(20d, 100d).Because("the transition never overshoots the real node values");
            if (i > 0)
            {
                await Assert.That(output[i].X >= output[i - 1].X).IsTrue();
            }

            double dx = Math.Abs(output[i].X - 50d);
            if (dx < bestDx)
            {
                bestDx = dx;
                nearestToHalf = i;
            }
        }

        double sampleX = output[nearestToHalf].X;
        double linearAtSample = 100d - (0.8d * sampleX);
        double deviation = Math.Abs(output[nearestToHalf].Y - linearAtSample);
        await Assert.That(deviation).IsGreaterThan(2d)
            .Because("the cubic transition curves instead of joining nodes with a straight chord");

        Point[] line = [new Point(0f, 0f), new Point(10f, 10f)];
        int lineCount = ChartPlotPainter.FillSmoothTransition(line, ref output, ref slopes);
        await Assert.That(lineCount).IsEqualTo(2).Because("two nodes are already a straight transition");

        Point[] dense = new Point[20];
        for (int i = 0; i < dense.Length; i++)
        {
            dense[i] = new Point(i, (float)(i * i));
        }

        int denseCount = ChartPlotPainter.FillSmoothTransition(dense, ref output, ref slopes);
        await Assert.That(denseCount).IsEqualTo(dense.Length).Because("nodes closer than one sample step are not subdivided");
    }

    private static double ChannelSum(Color color) => (color.R + color.G + color.B) * 255d;

    private static (int Count, double LumaSum) BlueInkStats(byte[] pixels, int width, int height, int x0, int x1, int y0, int y1)
    {
        int count = 0;
        double luma = 0d;
        for (int y = Math.Max(0, y0); y < Math.Min(height, y1); y++)
        {
            for (int x = Math.Max(0, x0); x < Math.Min(width, x1); x++)
            {
                int offset = ((y * width) + x) * 4;
                int r = pixels[offset];
                int g = pixels[offset + 1];
                int b = pixels[offset + 2];
                if (IsBlueInk(r, g, b))
                {
                    count++;
                    luma += (0.2126 * r) + (0.7152 * g) + (0.0722 * b);
                }
            }
        }

        return (count, luma);
    }

    private static bool IsBlueInk(int r, int g, int b) => b > r + 80 && b > g + 30;

    private static int LongestBlueVerticalRun(byte[] pixels, int width, int height, int x, int y0, int y1)
    {
        int longest = 0;
        int run = 0;
        for (int y = Math.Max(0, y0); y < Math.Min(height, y1); y++)
        {
            int offset = ((y * width) + x) * 4;
            if (IsBlueInk(pixels[offset], pixels[offset + 1], pixels[offset + 2]))
            {
                run++;
                if (run > longest)
                {
                    longest = run;
                }
            }
            else
            {
                run = 0;
            }
        }

        return longest;
    }

    private static int MedianBlueHorizontalRun(byte[] pixels, int width, int height, int x0, int x1, int y)
    {
        var runs = new List<int>();
        int run = 0;
        for (int x = Math.Max(0, x0); x < Math.Min(width, x1); x++)
        {
            int offset = ((y * width) + x) * 4;
            if (IsBlueInk(pixels[offset], pixels[offset + 1], pixels[offset + 2]))
            {
                run++;
            }
            else if (run > 0)
            {
                runs.Add(run);
                run = 0;
            }
        }

        if (run > 0)
        {
            runs.Add(run);
        }

        if (runs.Count == 0)
        {
            return 0;
        }

        runs.Sort();
        return runs[runs.Count / 2];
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
