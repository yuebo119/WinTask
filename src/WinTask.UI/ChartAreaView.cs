using System;
using System.Collections.Generic;
using System.Globalization;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Graphics.Text;
using AwAUI.Text;
using AwAUI.UI;
using WinTask.Domain;

namespace WinTask.UI;

/// <summary>
/// Interactive area chart: the plot DrawingSurface paints the series/grid directly (no SVG
/// construction or parsing), while a lightweight overlay surface paints a vertical crosshair and
/// actual values under the pointer (paint-only path).
/// </summary>
internal sealed class ChartAreaView : Component
{
    private static readonly ParagraphStyle s_tipStyle = new()
    {
        TextStyle = new TextStyle { FontSize = 11f, FontWeight = FontWeight.Normal, FontFamilies = TextEngineFactory.DefaultFontFamilies },
        MaxLines = 1,
        WhiteSpace = WhiteSpace.NoWrap,
    };

    private readonly Ref<Element> _plotRef = new();
    private readonly Ref<Element> _overlayRef = new();
    private readonly Action<DrawingSurfacePaintContext> _draw;
    private readonly Action<DrawingSurfacePaintContext> _drawPlot;
    private readonly ChartPlotPainter _plotPainter = new();
    private readonly ChartStyleCache _styles = new();
    private readonly List<TipLine> _tipLines = [];
    private int _hoverIndex = -1;
    private int _layoutIndex = -1;
    private float _tipWidth;
    private float _tipHeight;
    private double _effectiveMax = 1;
    private Node? _rootNode;

    public ChartAreaView()
    {
        _draw = Draw;
        _drawPlot = DrawPlot;
    }

    public IReadOnlyList<double?> SeriesA { get; set; } = [];

    public IReadOnlyList<double?>? SeriesB { get; set; }

    /// <summary>Optional real timestamps (Unix ms) aligned with the series rings; drives the time axis and tooltip.</summary>
    public IReadOnlyList<long?>? Timestamps { get; set; }

    public double Max { get; set; } = 1;

    public string ColorA { get; set; } = "#3b82f6";

    public string? ColorB { get; set; }

    public int WindowSeconds { get; set; } = 60;

    public bool Dark { get; set; }

    public string? SeriesALabel { get; set; }

    public string? SeriesBLabel { get; set; }

    public Func<double?, string>? FormatA { get; set; }

    public Func<double?, string>? FormatB { get; set; }

    public float Width { get; set; } = 620;

    public float Height { get; set; } = 180;

    internal int StyleCacheEntryCount => _styles.EntryCount;

    /// <summary>Optional live revision state: changing it repaints this chart without rebuilding the page tree.</summary>
    public State<int>? LiveRevision { get; set; }

    /// <summary>Optional live scale provider evaluated on each paint refresh (e.g. auto-scaled network throughput).</summary>
    public Func<double>? MaxProvider { get; set; }

    private int Count
    {
        get
        {
            int count = SeriesA.Count;
            if (SeriesB is { Count: > 0 })
            {
                count = Math.Min(count, SeriesB.Count);
            }

            return count;
        }
    }

    private bool TryGetPlotRange(out int start, out int count)
    {
        int end = Count;
        if (end <= 0)
        {
            start = 0;
            count = 0;
            return false;
        }

        start = FirstNonNull(SeriesA, end);
        if (SeriesB is { Count: > 0 })
        {
            start = Math.Min(start, FirstNonNull(SeriesB, end));
        }

        count = end - start;
        return count > 0;
    }

    private static int FirstNonNull(IReadOnlyList<double?> series, int end)
    {
        for (int i = 0; i < end; i++)
        {
            if (series[i] is not null)
            {
                return i;
            }
        }

        return end;
    }

    protected override Node Build()
    {
        if (LiveRevision is not null)
        {
            _ = LiveRevision.Value;
        }

        _effectiveMax = Math.Max(1, MaxProvider?.Invoke() ?? Max);
        _layoutIndex = -1;
        _rootNode ??= new Div
        {
            Class = "wt-chart-surface",
            Style = "width:100%;height:100%;",
            Children =
            [
                new DrawingSurface
                {
                    Class = "wt-chart-svg",
                    Ref = _plotRef,
                    Draw = _drawPlot,
                    ClipToBounds = true,
                    Style = "display:block;width:100%;height:100%;",
                },
                new DrawingSurface
                {
                    Class = "wt-chart-overlay",
                    Ref = _overlayRef,
                    Draw = _draw,
                    ClipToBounds = true,
                    OnPointerMove = OnPointerMove,
                    OnPointerLeave = OnPointerLeave,
                },
            ],
        };
        if (_plotRef.Current is DrawingSurfaceElement plot)
        {
            plot.InvalidatePaint();
        }

        if (_overlayRef.Current is DrawingSurfaceElement overlay)
        {
            overlay.InvalidatePaint();
        }

        return _rootNode;
    }

    protected override void OnUnmount()
    {
        _styles.Clear();
        _tipLines.Clear();
        _layoutIndex = -1;
        _rootNode = null;
        base.OnUnmount();
    }

    protected override bool PropsEqual(Component other)
    {
        if (other is not ChartAreaView chart)
        {
            return false;
        }

        return ReferenceEquals(SeriesA, chart.SeriesA)
            && ReferenceEquals(SeriesB, chart.SeriesB)
            && ReferenceEquals(Timestamps, chart.Timestamps)
            && Max.Equals(chart.Max)
            && ColorA == chart.ColorA
            && ColorB == chart.ColorB
            && WindowSeconds == chart.WindowSeconds
            && Dark == chart.Dark
            && SeriesALabel == chart.SeriesALabel
            && SeriesBLabel == chart.SeriesBLabel
            && ReferenceEquals(FormatA, chart.FormatA)
            && ReferenceEquals(FormatB, chart.FormatB)
            && Width.Equals(chart.Width)
            && Height.Equals(chart.Height)
            && ReferenceEquals(LiveRevision, chart.LiveRevision)
            && ReferenceEquals(MaxProvider, chart.MaxProvider);
    }

    protected override void AdoptProps(Component other)
    {
        if (other is not ChartAreaView chart)
        {
            return;
        }

        SeriesA = chart.SeriesA;
        SeriesB = chart.SeriesB;
        Timestamps = chart.Timestamps;
        Max = chart.Max;
        ColorA = chart.ColorA;
        ColorB = chart.ColorB;
        WindowSeconds = chart.WindowSeconds;
        Dark = chart.Dark;
        SeriesALabel = chart.SeriesALabel;
        SeriesBLabel = chart.SeriesBLabel;
        FormatA = chart.FormatA;
        FormatB = chart.FormatB;
        Width = chart.Width;
        Height = chart.Height;
        LiveRevision = chart.LiveRevision;
        MaxProvider = chart.MaxProvider;
        _layoutIndex = -1;
    }

    private void OnPointerMove(PointerEvent e)
    {
        int count = Count;
        if (count <= 0 || _overlayRef.Current is not { } overlay)
        {
            return;
        }

        Rect rect = overlay.GetBoundingClientRect();
        if (rect.Width <= 0 || !TryGetPlotRange(out int start, out int plotCount))
        {
            return;
        }

        PlotGeometry geometry = PlotGeometry.ForArea(rect, Width, Height);
        int relative = PlotGeometry.TryGetTimeRange(Timestamps, start, plotCount, out long minTime, out long maxTime)
            ? geometry.NearestIndexForTime((float)e.Position.X, Timestamps!, start, plotCount, minTime, maxTime)
            : geometry.NearestIndex((float)e.Position.X, plotCount);
        int index = start + relative;
        if (index == _hoverIndex)
        {
            return;
        }

        _hoverIndex = index;
        InvalidateOverlay();
    }

    private void OnPointerLeave(PointerEvent e)
    {
        if (_hoverIndex < 0)
        {
            return;
        }

        _hoverIndex = -1;
        InvalidateOverlay();
    }

    private void InvalidateOverlay()
    {
        if (_overlayRef.Current is DrawingSurfaceElement surface)
        {
            surface.InvalidatePaint();
        }
    }

    private void DrawPlot(DrawingSurfacePaintContext ctx)
    {
        Rect rect = ctx.ContentBox;
        if (rect.Width <= 1f || rect.Height <= 1f)
        {
            return;
        }

        double max = Math.Max(1, MaxProvider?.Invoke() ?? Max);
        _effectiveMax = max;
        var view = new ChartSeriesView(SeriesA, SeriesB, Max, MaxProvider, Timestamps);
        _plotPainter.PaintArea(ctx.DrawingContext, rect, Width, Height, in view, ColorA, ColorB, Dark, mini: false, _styles);
    }

    private void Draw(DrawingSurfacePaintContext ctx)
    {
        int index = _hoverIndex;
        int count = Count;
        if (index < 0 || count <= 0)
        {
            return;
        }

        index = Math.Clamp(index, 0, count - 1);
        Rect rect = ctx.ContentBox;
        if (rect.Width <= 1f || rect.Height <= 1f)
        {
            return;
        }

        DrawingContext dc = ctx.DrawingContext;
        double max = Math.Max(1, MaxProvider?.Invoke() ?? Max);
        if (!TryGetPlotRange(out int start, out int plotCount))
        {
            return;
        }

        PlotGeometry geometry = PlotGeometry.ForArea(rect, Width, Height);
        int relativeIndex = Math.Clamp(index - start, 0, plotCount - 1);
        bool useTimeAxis = PlotGeometry.TryGetTimeRange(Timestamps, start, plotCount, out long minTime, out long maxTime);
        float x = geometry.Box.X + (float)(
            geometry.ViewXForPoint(relativeIndex, plotCount, Timestamps, start, useTimeAxis, minTime, maxTime) * geometry.ScaleX);
        Color lineColor = Dark ? Color.FromRgba(255, 255, 255, 72) : Color.FromRgba(15, 23, 42, 62);
        dc.DrawLine(new Point(x, rect.Y), new Point(x, rect.Bottom), lineColor, new Stroke(1f));

        EnsureTip(ctx, index, count);
        for (int s = 0; s < _seriesCount; s++)
        {
            double? value = ValueAt(s, index);
            if (value is null || double.IsNaN(value.Value) || double.IsInfinity(value.Value))
            {
                continue;
            }

            float y = geometry.SurfaceY(value.Value, max);
            Color color = ParseColor(s == 0 ? ColorA : ColorB ?? "#f59e0b");
            dc.FillCircle(new Point(x, y), 4.5f, color.WithAlpha(0.22f));
            dc.FillCircle(new Point(x, y), 2.6f, color);
        }

        float tipX = x + 12f;
        if (tipX + _tipWidth > rect.Right - 4f)
        {
            tipX = x - 12f - _tipWidth;
        }

        tipX = Math.Clamp(tipX, rect.X + 4f, Math.Max(rect.X + 4f, rect.Right - 4f - _tipWidth));
        float tipY = rect.Y + 8f;
        var box = new Rect(tipX, tipY, _tipWidth, _tipHeight);
        Color tipBg = Dark ? Color.FromRgb(61, 61, 64) : Color.FromRgb(255, 255, 255);
        Color tipBorder = Dark ? Color.FromRgb(85, 85, 90) : Color.FromRgb(216, 219, 226);
        Color tipFg = Dark ? Color.FromRgb(237, 237, 240) : Color.FromRgb(21, 23, 28);
        Color tipMuted = Dark ? Color.FromRgb(169, 169, 177) : Color.FromRgb(102, 109, 124);
        dc.FillRoundRect(new RoundRect(box, 5f), tipBg);
        dc.StrokeRoundRect(new RoundRect(box, 5f), tipBorder, new Stroke(1f));

        float cursorY = tipY + 6f;
        for (int i = 0; i < _tipLines.Count; i++)
        {
            TipLine line = _tipLines[i];
            float textX = tipX + 8f;
            if (line.DotColor is { } dotColor)
            {
                dc.FillCircle(new Point(textX + 3f, cursorY + line.Layout.Height * 0.5f), 3f, dotColor);
                textX += 11f;
            }

            dc.PaintLayout(line.Layout, new Point(textX, cursorY), line.IsTime ? tipMuted : tipFg);
            cursorY += line.Layout.Height + 2f;
        }
    }

    private int _seriesCount;

    private void EnsureTip(DrawingSurfacePaintContext ctx, int index, int count)
    {
        _seriesCount = SeriesB is { Count: > 0 } ? 2 : 1;
        if (_layoutIndex == index && _tipLines.Count > 0)
        {
            return;
        }

        _layoutIndex = index;
        _tipLines.Clear();
        int secondsAgo;
        long? pointTimestamp = Timestamps is not null && index < Timestamps.Count ? Timestamps[index] : null;
        long? latestTimestamp = FindLatestTimestamp(index, count);
        if (pointTimestamp is { } point && latestTimestamp is { } latest)
        {
            secondsAgo = (int)Math.Round(Math.Max(0d, latest - point) / 1000d);
        }
        else
        {
            secondsAgo = count <= 1 ? 0 : (int)Math.Round((count - 1 - index) * (double)WindowSeconds / (count - 1));
        }

        string timeText = secondsAgo <= 0
            ? Loc.T("现在")
            : Loc.T(secondsAgo.ToString(CultureInfo.InvariantCulture) + " 秒前");
        _tipLines.Add(new TipLine(Layout(ctx, timeText), null, IsTime: true));

        for (int s = 0; s < _seriesCount; s++)
        {
            double? value = ValueAt(s, index);
            Func<double?, string>? format = s == 0 ? FormatA : FormatB;
            string text = format?.Invoke(value) ?? MetricFormatter.NotAvailable;
            if (_seriesCount > 1)
            {
                string label = Loc.T((s == 0 ? SeriesALabel : SeriesBLabel) ?? (s == 0 ? "系列 1" : "系列 2"));
                text = label + "  " + text;
            }

            _tipLines.Add(new TipLine(Layout(ctx, text), ParseColor(s == 0 ? ColorA : ColorB ?? "#f59e0b"), IsTime: false));
        }

        float width = 0f;
        float height = 0f;
        for (int i = 0; i < _tipLines.Count; i++)
        {
            TipLine line = _tipLines[i];
            width = Math.Max(width, line.Layout.Width + (line.DotColor is null ? 0f : 11f));
            height += line.Layout.Height + (i == _tipLines.Count - 1 ? 0f : 2f);
        }

        _tipWidth = Math.Max(72f, width + 16f);
        _tipHeight = height + 12f;
    }

    private TextLayout Layout(DrawingSurfacePaintContext ctx, string text) =>
        _styles.GetTextLayout(ctx.TextEngine, text, 0, s_tipStyle, 512);

    private double? ValueAt(int series, int index)
    {
        IReadOnlyList<double?> values = series == 0 ? SeriesA : SeriesB ?? [];
        return index >= 0 && index < values.Count ? values[index] : null;
    }

    private long? FindLatestTimestamp(int index, int count)
    {
        if (Timestamps is null)
        {
            return null;
        }

        int limit = Math.Min(count, Timestamps.Count) - 1;
        for (int i = limit; i >= Math.Max(0, index); i--)
        {
            if (Timestamps[i] is { } value)
            {
                return value;
            }
        }

        return null;
    }

    private static Color ParseColor(string value)
    {
        if (value.StartsWith('#') && value.Length >= 7)
        {
            if (byte.TryParse(value.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r)
                && byte.TryParse(value.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g)
                && byte.TryParse(value.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
            {
                return Color.FromRgb(r, g, b);
            }
        }

        return Color.FromRgb(59, 130, 246);
    }

    private readonly record struct TipLine(TextLayout Layout, Color? DotColor, bool IsTime);
}

/// <summary>Live mini chart used by the performance resource list; repaints only itself on snapshot revision changes.</summary>
internal sealed class MiniChartView : Component
{
    private readonly Ref<Element> _plotRef = new();
    private readonly Action<DrawingSurfacePaintContext> _drawPlot;
    private readonly ChartPlotPainter _plotPainter = new();
    private readonly ChartStyleCache _styles = new();
    private Node? _rootNode;

    public MiniChartView()
    {
        _drawPlot = DrawPlot;
    }

    public IReadOnlyList<double?> SeriesA { get; set; } = [];

    public IReadOnlyList<double?>? SeriesB { get; set; }

    public Func<double>? MaxProvider { get; set; }

    public double Max { get; set; } = 1;

    public string ColorA { get; set; } = "#3b82f6";

    public string? ColorB { get; set; }

    public float Width { get; set; } = 88;

    public float Height { get; set; } = 50;

    public bool Dark { get; set; }

    public State<int>? LiveRevision { get; set; }

    internal int StyleCacheEntryCount => _styles.EntryCount;

    protected override Node Build()
    {
        if (LiveRevision is not null)
        {
            _ = LiveRevision.Value;
        }

        _rootNode ??= new DrawingSurface
        {
            Class = "wt-mini-chart-svg",
            Ref = _plotRef,
            Draw = _drawPlot,
            ClipToBounds = true,
        };
        if (_plotRef.Current is DrawingSurfaceElement surface)
        {
            surface.InvalidatePaint();
        }

        return _rootNode;
    }

    protected override void OnUnmount()
    {
        _styles.Clear();
        _rootNode = null;
        base.OnUnmount();
    }

    private void DrawPlot(DrawingSurfacePaintContext ctx)
    {
        Rect rect = ctx.ContentBox;
        if (rect.Width <= 1f || rect.Height <= 1f)
        {
            return;
        }

        var view = new ChartSeriesView(SeriesA, SeriesB, Max, MaxProvider);
        _plotPainter.PaintArea(ctx.DrawingContext, rect, Width, Height, in view, ColorA, ColorB, Dark, mini: true, _styles);
    }

    protected override bool PropsEqual(Component other) =>
        other is MiniChartView chart
        && ReferenceEquals(SeriesA, chart.SeriesA)
        && ReferenceEquals(SeriesB, chart.SeriesB)
        && Max.Equals(chart.Max)
        && ColorA == chart.ColorA
        && ColorB == chart.ColorB
        && Width.Equals(chart.Width)
        && Height.Equals(chart.Height)
        && Dark == chart.Dark
        && ReferenceEquals(LiveRevision, chart.LiveRevision)
        && ReferenceEquals(MaxProvider, chart.MaxProvider);

    protected override void AdoptProps(Component other)
    {
        if (other is not MiniChartView chart)
        {
            return;
        }

        SeriesA = chart.SeriesA;
        SeriesB = chart.SeriesB;
        MaxProvider = chart.MaxProvider;
        Max = chart.Max;
        ColorA = chart.ColorA;
        ColorB = chart.ColorB;
        Width = chart.Width;
        Height = chart.Height;
        Dark = chart.Dark;
        LiveRevision = chart.LiveRevision;
    }
}

/// <summary>Live logical-processor sparkline; repaints only its own surface on snapshot revision changes.</summary>
internal sealed class CoreChartView : Component
{
    private readonly Ref<Element> _plotRef = new();
    private readonly Action<DrawingSurfacePaintContext> _drawPlot;
    private readonly ChartPlotPainter _plotPainter = new();
    private readonly ChartStyleCache _styles = new();
    private Node? _rootNode;

    public CoreChartView()
    {
        _drawPlot = DrawPlot;
    }

    public IReadOnlyList<double?> Series { get; set; } = [];

    public bool Dark { get; set; }

    public float Width { get; set; } = 160;

    public float Height { get; set; } = 56;

    public State<int>? LiveRevision { get; set; }

    internal int StyleCacheEntryCount => _styles.EntryCount;

    protected override Node Build()
    {
        if (LiveRevision is not null)
        {
            _ = LiveRevision.Value;
        }

        _rootNode ??= new DrawingSurface
        {
            Class = "wt-core-chart-svg",
            Ref = _plotRef,
            Draw = _drawPlot,
            ClipToBounds = true,
            Style = "display:block;width:100%;height:100%;",
        };
        if (_plotRef.Current is DrawingSurfaceElement surface)
        {
            surface.InvalidatePaint();
        }

        return _rootNode;
    }

    protected override void OnUnmount()
    {
        _styles.Clear();
        _rootNode = null;
        base.OnUnmount();
    }

    private void DrawPlot(DrawingSurfacePaintContext ctx)
    {
        Rect rect = ctx.ContentBox;
        if (rect.Width <= 1f || rect.Height <= 1f)
        {
            return;
        }

        _plotPainter.PaintCore(ctx.DrawingContext, rect, Width, Height, Series, Dark, _styles);
    }

    protected override bool PropsEqual(Component other) =>
        other is CoreChartView chart
        && ReferenceEquals(Series, chart.Series)
        && Dark == chart.Dark
        && Width.Equals(chart.Width)
        && Height.Equals(chart.Height)
        && ReferenceEquals(LiveRevision, chart.LiveRevision);

    protected override void AdoptProps(Component other)
    {
        if (other is not CoreChartView chart)
        {
            return;
        }

        Series = chart.Series;
        Dark = chart.Dark;
        Width = chart.Width;
        Height = chart.Height;
        LiveRevision = chart.LiveRevision;
    }
}

/// <summary>Compact history sparkline painted by the shared chart ink painter.</summary>
internal sealed class SparklineChartView : Component
{
    private readonly Ref<Element> _plotRef = new();
    private readonly Action<DrawingSurfacePaintContext> _draw;
    private readonly ChartPlotPainter _plotPainter = new();
    private readonly ChartStyleCache _styles = new();
    private Node? _rootNode;

    public SparklineChartView()
    {
        _draw = DrawPlot;
    }

    public IReadOnlyList<double?> Series { get; set; } = [];

    public string Color { get; set; } = "#3b82f6";

    public bool Dark { get; set; }

    public float Width { get; set; } = 140;

    public float Height { get; set; } = 26;

    protected override Node Build()
    {
        _rootNode ??= new DrawingSurface
        {
            Class = "wt-spark-svg",
            Ref = _plotRef,
            Draw = _draw,
            ClipToBounds = true,
            Style = "display:block;width:100%;height:100%;",
        };
        if (_plotRef.Current is DrawingSurfaceElement surface)
        {
            surface.InvalidatePaint();
        }

        return _rootNode;
    }

    protected override void OnUnmount()
    {
        _styles.Clear();
        _rootNode = null;
        base.OnUnmount();
    }

    private void DrawPlot(DrawingSurfacePaintContext ctx)
    {
        Rect rect = ctx.ContentBox;
        if (rect.Width <= 1f || rect.Height <= 1f)
        {
            return;
        }

        _plotPainter.PaintSparkline(ctx.DrawingContext, rect, Width, Height, Series, Color, Dark, _styles);
    }

    protected override bool PropsEqual(Component other) =>
        other is SparklineChartView chart
        && ReferenceEquals(Series, chart.Series)
        && Color == chart.Color
        && Dark == chart.Dark
        && Width.Equals(chart.Width)
        && Height.Equals(chart.Height);

    protected override void AdoptProps(Component other)
    {
        if (other is not SparklineChartView chart)
        {
            return;
        }

        Series = chart.Series;
        Color = chart.Color;
        Dark = chart.Dark;
        Width = chart.Width;
        Height = chart.Height;
    }
}

/// <summary>Static area chart surface without hover overlay, used by detail cards that repaint with snapshot data.</summary>
internal sealed class StaticChartAreaView : Component
{
    private readonly Ref<Element> _plotRef = new();
    private readonly Action<DrawingSurfacePaintContext> _draw;
    private readonly ChartPlotPainter _plotPainter = new();
    private readonly ChartStyleCache _styles = new();
    private Node? _rootNode;

    public StaticChartAreaView()
    {
        _draw = DrawPlot;
    }

    public IReadOnlyList<double?> SeriesA { get; set; } = [];

    public IReadOnlyList<double?>? SeriesB { get; set; }

    public double Max { get; set; } = 100;

    public string ColorA { get; set; } = "#3b82f6";

    public string? ColorB { get; set; }

    public bool Dark { get; set; }

    public float Width { get; set; } = 620;

    public float Height { get; set; } = 180;

    public State<int>? LiveRevision { get; set; }

    protected override Node Build()
    {
        if (LiveRevision is not null)
        {
            _ = LiveRevision.Value;
        }

        _rootNode ??= new DrawingSurface
        {
            Class = "wt-chart-svg",
            Ref = _plotRef,
            Draw = _draw,
            ClipToBounds = true,
            Style = "display:block;width:100%;height:100%;",
        };
        if (_plotRef.Current is DrawingSurfaceElement surface)
        {
            surface.InvalidatePaint();
        }

        return _rootNode;
    }

    protected override void OnUnmount()
    {
        _styles.Clear();
        _rootNode = null;
        base.OnUnmount();
    }

    private void DrawPlot(DrawingSurfacePaintContext ctx)
    {
        Rect rect = ctx.ContentBox;
        if (rect.Width <= 1f || rect.Height <= 1f)
        {
            return;
        }

        var view = new ChartSeriesView(SeriesA, SeriesB, Max);
        _plotPainter.PaintArea(ctx.DrawingContext, rect, Width, Height, in view, ColorA, ColorB, Dark, mini: false, _styles);
    }

    protected override bool PropsEqual(Component other) =>
        other is StaticChartAreaView chart
        && ReferenceEquals(SeriesA, chart.SeriesA)
        && ReferenceEquals(SeriesB, chart.SeriesB)
        && Max.Equals(chart.Max)
        && ColorA == chart.ColorA
        && ColorB == chart.ColorB
        && Dark == chart.Dark
        && Width.Equals(chart.Width)
        && Height.Equals(chart.Height)
        && ReferenceEquals(LiveRevision, chart.LiveRevision);

    protected override void AdoptProps(Component other)
    {
        if (other is not StaticChartAreaView chart)
        {
            return;
        }

        SeriesA = chart.SeriesA;
        SeriesB = chart.SeriesB;
        Max = chart.Max;
        ColorA = chart.ColorA;
        ColorB = chart.ColorB;
        Dark = chart.Dark;
        Width = chart.Width;
        Height = chart.Height;
        LiveRevision = chart.LiveRevision;
    }
}

/// <summary>Static hollow logical-processor index built once and reused while its numeral is unchanged.</summary>
internal sealed class CoreIndexView : Component
{
    public string Text { get; set; } = string.Empty;

    protected override Node Build() => Charts.CoreIndex(Text);

    protected override bool PropsEqual(Component other) =>
        other is CoreIndexView view
        && string.Equals(Text, view.Text, StringComparison.Ordinal);

    protected override void AdoptProps(Component other)
    {
        if (other is CoreIndexView view)
        {
            Text = view.Text;
        }
    }
}
