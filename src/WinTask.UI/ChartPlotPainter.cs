using System;
using System.Collections.Generic;
using System.Numerics;
using AwAUI;
using AwAUI.Graphics;

namespace WinTask.UI;

/// <summary>Read-only chart series input resolved at paint time (no per-frame copies).</summary>
internal readonly struct ChartSeriesView
{
    public ChartSeriesView(
        IReadOnlyList<double?> seriesA,
        IReadOnlyList<double?>? seriesB,
        double max,
        Func<double>? maxProvider = null,
        IReadOnlyList<long?>? timestamps = null)
    {
        SeriesA = seriesA;
        SeriesB = seriesB;
        Max = max;
        MaxProvider = maxProvider;
        Timestamps = timestamps;
    }

    public IReadOnlyList<double?> SeriesA { get; }

    public IReadOnlyList<double?>? SeriesB { get; }

    public double Max { get; }

    public Func<double>? MaxProvider { get; }

    public IReadOnlyList<long?>? Timestamps { get; }

    public double ResolveMax() => Math.Max(1, MaxProvider is null ? Max : MaxProvider());
}

/// <summary>
/// Draws area, sidebar mini, logical-processor and history sparkline charts with
/// <see cref="DrawingContext"/> primitives. The line uses the 0.3.0 stretched-SVG ink effect:
/// a non-uniform transform makes flat segments thicker than steep segments, while the gradient
/// paint, matching fills, grids and endpoint markers stay aligned with the screen geometry.
/// Monotone cubic transitions curve smoothly between samples without overshooting; missing values
/// still break the series (never interpolated).
/// </summary>
internal sealed class ChartPlotPainter
{
    private const float SmoothStepPixels = 3f;
    private const int MaxSubstepsPerEdge = 24;
    private const double MinEdgeWidth = 1e-4d;

    private static readonly Stroke s_gridStroke = new(1f);

    // Ink profiles: the local Y axis is divided by Aspect, then the stroke is painted through
    // Matrix3x2.CreateScale(1, Aspect), so horizontal runs are Aspect times thicker than vertical
    // runs while joins and caps keep the old stretched-SVG calligraphic taper.
    private static readonly InkProfile s_areaInkA = new(3.1f, new Stroke(1.75f, StrokeCap.Round, StrokeJoin.Round));
    private static readonly InkProfile s_areaInkB = new(3.1f, new Stroke(1.45f, StrokeCap.Round, StrokeJoin.Round));
    private static readonly InkProfile s_miniInkA = new(2f, new Stroke(1f, StrokeCap.Round, StrokeJoin.Round));
    private static readonly InkProfile s_miniInkB = new(2f, new Stroke(0.85f, StrokeCap.Round, StrokeJoin.Round));
    private static readonly InkProfile s_coreInk = new(1.9f, new Stroke(0.95f, StrokeCap.Round, StrokeJoin.Round));
    private static readonly InkProfile s_sparkInk = new(1.9f, new Stroke(0.95f, StrokeCap.Round, StrokeJoin.Round));

    private Point[] _nodes = new Point[320];
    private Point[] _renderPoints = new Point[512];
    private double[] _slopes = new double[64];

    /// <summary>Count of contiguous valid segments painted by the latest Paint call (test/diagnostic hook).</summary>
    internal int LastSegmentCount { get; private set; }

    public void PaintArea(
        DrawingContext dc,
        Rect box,
        float viewWidth,
        float viewHeight,
        in ChartSeriesView view,
        string colorA,
        string? colorB,
        bool dark,
        bool mini,
        ChartStyleCache styles)
    {
        float width = box.Width;
        float height = box.Height;
        if (width <= 1f || height <= 1f)
        {
            return;
        }

        LastSegmentCount = 0;
        float vbW = Math.Max(1f, viewWidth);
        float vbH = Math.Max(1f, viewHeight);
        float sx = width / vbW;
        float sy = height / vbH;
        double max = view.ResolveMax();
        double safeMax = max > 0 ? max : 1;

        dc.Save();
        dc.Translate(box.X, box.Y);
        dc.ClipRect(new Rect(0, 0, width, height));

        if (!mini)
        {
            Color grid = ChartStyleCache.GridColor(dark);
            for (int i = 1; i <= 3; i++)
            {
                float y = (float)(vbH * i / 4d) * sy;
                dc.DrawLine(new Point(0, y), new Point(width, y), grid, s_gridStroke);
            }
        }

        IReadOnlyList<double?> seriesA = view.SeriesA;
        IReadOnlyList<double?>? seriesB = view.SeriesB;
        bool hasB = seriesB is { Count: > 0 };
        int start = FirstNonNull(seriesA, 0, seriesA.Count);
        if (hasB)
        {
            start = Math.Min(start, FirstNonNull(seriesB!, 0, seriesB!.Count));
        }

        int end = seriesA.Count;
        if (hasB)
        {
            end = Math.Min(end, seriesB!.Count);
        }

        if (start < end)
        {
            if (hasB)
            {
                string bColorHex = colorB ?? "#f59e0b";
                InkProfile inkB = mini ? s_miniInkB : s_areaInkB;
                AreaChartStyle bStyle = styles.GetAreaStyle(bColorHex, dark, height / inkB.Aspect, mini);
                PaintSeries(dc, seriesB!, start, end, bColorHex, bStyle, safeMax, vbW, vbH, sx, sy, inkB, mini, view.Timestamps);
            }

            InkProfile inkA = mini ? s_miniInkA : s_areaInkA;
            AreaChartStyle aStyle = styles.GetAreaStyle(colorA, dark, height / inkA.Aspect, mini);
            PaintSeries(dc, seriesA, start, end, colorA, aStyle, safeMax, vbW, vbH, sx, sy, inkA, mini, view.Timestamps);
        }

        dc.Restore();
    }

    /// <summary>Paints the compact 40-point history sparkline with the shared ink profile.</summary>
    public void PaintSparkline(
        DrawingContext dc,
        Rect box,
        float viewWidth,
        float viewHeight,
        IReadOnlyList<double?> series,
        string colorHex,
        bool dark,
        ChartStyleCache styles)
    {
        float width = box.Width;
        float height = box.Height;
        if (width <= 1f || height <= 1f)
        {
            return;
        }

        LastSegmentCount = 0;
        int count = series.Count;
        int start = Math.Max(0, count - 40);
        while (start < count && IsInvalid(series[start]))
        {
            start++;
        }

        if (start >= count)
        {
            return;
        }

        double max = 1;
        for (int i = start; i < count; i++)
        {
            if (series[i] is { } value && !double.IsNaN(value) && !double.IsInfinity(value) && value > max)
            {
                max = value;
            }
        }

        float vbW = Math.Max(1f, viewWidth);
        float vbH = Math.Max(1f, viewHeight);
        float sx = width / vbW;
        float sy = height / vbH;

        dc.Save();
        dc.Translate(box.X, box.Y);
        dc.ClipRect(new Rect(0, 0, width, height));
        AreaChartStyle style = styles.GetAreaStyle(colorHex, dark, height / s_sparkInk.Aspect, mini: true);
        PaintSeries(dc, series, start, count, colorHex, style, max, vbW, vbH, sx, sy, s_sparkInk, mini: true, timestamps: null);
        dc.Restore();
    }

    public void PaintCore(DrawingContext dc, Rect box, float viewWidth, float viewHeight, IReadOnlyList<double?> series, bool dark, ChartStyleCache styles)
    {
        float width = box.Width;
        float height = box.Height;
        if (width <= 1f || height <= 1f)
        {
            return;
        }

        LastSegmentCount = 0;
        float vbW = Math.Max(1f, viewWidth);
        float vbH = Math.Max(1f, viewHeight);
        float sx = width / vbW;
        float sy = height / vbH;
        CoreChartStyle style = styles.GetCoreStyle(dark, height / s_coreInk.Aspect);

        dc.Save();
        dc.Translate(box.X, box.Y);
        dc.ClipRect(new Rect(0, 0, width, height));

        Color grid = ChartStyleCache.CoreGridColor(dark);
        for (int i = 1; i <= 3; i++)
        {
            float y = (float)(vbH * i / 4d) * sy;
            dc.DrawLine(new Point(0, y), new Point(width, y), grid, s_gridStroke);
        }

        int count = series.Count;
        if (count > 0)
        {
            const float padX = 1.5f;
            const float padY = 2f;
            float plotW = Math.Max(1f, vbW - (padX * 2f));
            float plotH = Math.Max(1f, vbH - (padY * 2f));
            float baseline = (padY + plotH) * sy;
            int maxPoints = Math.Clamp((int)Math.Ceiling(width), 48, 180);
            EnsureNodeCapacity(Math.Max(count, (((maxPoints / 2) + 1) * 3) + 2));
            int cursor = 0;
            int segmentStart = 0;
            int lastValidIndex = -1;
            for (int i = count - 1; i >= 0; i--)
            {
                if (!IsInvalid(series[i]))
                {
                    lastValidIndex = i;
                    break;
                }
            }

            if (count <= maxPoints)
            {
                for (int i = 0; i < count; i++)
                {
                    double? value = series[i];
                    if (IsInvalid(value))
                    {
                        if (cursor > segmentStart)
                        {
                            FlushCoreSegment(dc, _nodes, segmentStart, cursor - segmentStart, baseline, style, sx, sy);
                            segmentStart = cursor;
                        }

                        continue;
                    }

                    AppendCorePoint(_nodes, ref cursor, i, value!.Value, count, padX, padY, plotW, plotH, sx, sy);
                }
            }
            else
            {
                // A 300-point window rendered into a narrow logical core card only needs about two
                // vertices per rendered DIP column. Buckets keep both the minimum and maximum sample
                // (preserving peaks/valleys), and break the line when a bucket contains missing data
                // instead of interpolating across gaps.
                int buckets = Math.Max(1, maxPoints / 2);
                for (int bucket = 0; bucket < buckets; bucket++)
                {
                    int from = (int)((long)bucket * count / buckets);
                    int to = (int)((long)(bucket + 1) * count / buckets);
                    bool hasInvalid = false;
                    int minIndex = -1;
                    int maxIndex = -1;
                    double minValue = double.MaxValue;
                    double maxValue = double.MinValue;
                    for (int i = from; i < to; i++)
                    {
                        double? value = series[i];
                        if (IsInvalid(value))
                        {
                            hasInvalid = true;
                            continue;
                        }

                        double numeric = value!.Value;
                        if (numeric < minValue)
                        {
                            minValue = numeric;
                            minIndex = i;
                        }

                        if (numeric > maxValue)
                        {
                            maxValue = numeric;
                            maxIndex = i;
                        }
                    }

                    if (hasInvalid || minIndex < 0)
                    {
                        if (cursor > segmentStart)
                        {
                            FlushCoreSegment(dc, _nodes, segmentStart, cursor - segmentStart, baseline, style, sx, sy);
                            segmentStart = cursor;
                        }

                        continue;
                    }

                    if (minIndex == maxIndex)
                    {
                        bool includeLast = lastValidIndex >= from && lastValidIndex < to && lastValidIndex != minIndex;
                        if (includeLast && lastValidIndex < minIndex)
                        {
                            AppendCorePoint(_nodes, ref cursor, lastValidIndex, series[lastValidIndex]!.Value, count, padX, padY, plotW, plotH, sx, sy);
                            AppendCorePoint(_nodes, ref cursor, minIndex, minValue, count, padX, padY, plotW, plotH, sx, sy);
                        }
                        else
                        {
                            AppendCorePoint(_nodes, ref cursor, minIndex, minValue, count, padX, padY, plotW, plotH, sx, sy);
                            if (includeLast)
                            {
                                AppendCorePoint(_nodes, ref cursor, lastValidIndex, series[lastValidIndex]!.Value, count, padX, padY, plotW, plotH, sx, sy);
                            }
                        }
                    }
                    else
                    {
                        int i1 = minIndex;
                        int i2 = maxIndex;
                        int i3 = lastValidIndex >= from && lastValidIndex < to && lastValidIndex != minIndex && lastValidIndex != maxIndex
                            ? lastValidIndex
                            : -1;
                        if (i2 < i1)
                        {
                            (i1, i2) = (i2, i1);
                        }

                        if (i3 >= 0)
                        {
                            if (i3 < i2)
                            {
                                (i2, i3) = (i3, i2);
                            }

                            if (i2 < i1)
                            {
                                (i1, i2) = (i2, i1);
                            }
                        }

                        AppendCorePoint(_nodes, ref cursor, i1, series[i1]!.Value, count, padX, padY, plotW, plotH, sx, sy);
                        AppendCorePoint(_nodes, ref cursor, i2, series[i2]!.Value, count, padX, padY, plotW, plotH, sx, sy);
                        if (i3 >= 0)
                        {
                            AppendCorePoint(_nodes, ref cursor, i3, series[i3]!.Value, count, padX, padY, plotW, plotH, sx, sy);
                        }
                    }
                }
            }

            if (cursor > segmentStart)
            {
                FlushCoreSegment(dc, _nodes, segmentStart, cursor - segmentStart, baseline, style, sx, sy);
            }
        }

        dc.Restore();
    }

    private static void AppendCorePoint(
        Point[] points,
        ref int cursor,
        int index,
        double value,
        int count,
        float padX,
        float padY,
        float plotW,
        float plotH,
        float sx,
        float sy)
    {
        float ratio = (float)Math.Clamp(value / 100d, 0d, 1d);
        float x = (float)(padX + (count <= 1 ? plotW : plotW * index / (count - 1d))) * sx;
        float y = (float)(padY + plotH - (ratio * plotH)) * sy;
        points[cursor++] = new Point(x, y);
    }

    private void PaintSeries(
        DrawingContext dc,
        IReadOnlyList<double?> series,
        int start,
        int end,
        string colorHex,
        AreaChartStyle style,
        double max,
        float vbW,
        float vbH,
        float sx,
        float sy,
        InkProfile ink,
        bool mini,
        IReadOnlyList<long?>? timestamps = null)
    {
        int count = end - start;
        if (count <= 0)
        {
            return;
        }

        EndpointMarker? valueMarker = mini ? ValueEndpointMarker(series, start, end, max, colorHex) : null;
        float rightPad = mini ? valueMarker?.OuterRadius ?? 0f : (float)PlotGeometry.DefaultRightPad;
        PlotGeometry geometry = PlotGeometry.ForArea(new Rect(0, 0, vbW, vbH), vbW, vbH, rightPad);
        bool useTimeAxis = PlotGeometry.TryGetTimeRange(timestamps, start, count, out long minTimestamp, out long maxTimestamp);
        float baseline = (float)geometry.PlotBottom * sy;
        EnsureNodeCapacity(count);
        int cursor = 0;
        int segmentStart = 0;
        int lastValid = -1;
        double lastValidX = 0;
        double lastValidY = 0;
        for (int i = start; i < end; i++)
        {
            double? value = series[i];
            double x = geometry.ViewXForPoint(i - start, count, timestamps, start, useTimeAxis, minTimestamp, maxTimestamp);
            if (IsInvalid(value))
            {
                if (cursor > segmentStart)
                {
                    FlushSegment(dc, _nodes, segmentStart, cursor - segmentStart, baseline, style, ink, sx, sy);
                    segmentStart = cursor;
                }

                continue;
            }

            double y = geometry.ViewY(value!.Value, max);
            _nodes[cursor++] = new Point((float)x * sx, (float)y * sy);
            lastValid = i;
            lastValidX = x;
            lastValidY = y;
        }

        if (cursor > segmentStart)
        {
            FlushSegment(dc, _nodes, segmentStart, cursor - segmentStart, baseline, style, ink, sx, sy);
        }

        if (lastValid < 0)
        {
            return;
        }

        if (valueMarker is { } marker)
        {
            FillMarkerEllipse(dc, lastValidX * sx, lastValidY * sy, marker.OuterRadius, sx, sy, style.BaseColor.WithAlpha(marker.HaloOpacity));
            FillMarkerEllipse(dc, lastValidX * sx, lastValidY * sy, marker.InnerRadius, sx, sy, marker.CoreColor);
        }
        else if (!mini)
        {
            double growth = EndpointGrowth(series, start, end);
            float outerRadius = 2.4f + (0.9f * (float)growth);
            float innerRadius = 1.6f + (0.55f * (float)growth);
            double markerX = Math.Clamp(lastValidX, outerRadius, Math.Max(outerRadius, vbW - outerRadius));
            double markerY = Math.Clamp(lastValidY, outerRadius, Math.Max(outerRadius, vbH - outerRadius));
            float glowOpacity = (float)(0.14 + (0.18 * growth));
            Color coreColor = ChartColors.Darken(colorHex, growth * 0.10);
            FillMarkerEllipse(dc, markerX * sx, markerY * sy, outerRadius, sx, sy, style.BaseColor.WithAlpha(glowOpacity));
            FillMarkerEllipse(dc, markerX * sx, markerY * sy, innerRadius, sx, sy, coreColor);
        }
    }

    private void FlushSegment(
        DrawingContext dc,
        Point[] nodes,
        int start,
        int count,
        float baseline,
        AreaChartStyle style,
        InkProfile ink,
        float sx,
        float sy)
    {
        if (count <= 0)
        {
            return;
        }

        LastSegmentCount++;
        if (count == 1)
        {
            Point p = nodes[start];
            dc.FillEllipse(new Rect(p.X - (2f * sx), p.Y - (2f * sy), 4f * sx, 4f * sy), style.BaseColor);
            return;
        }

        int rendered = FillSmoothTransition(nodes.AsSpan(start, count), ref _renderPoints, ref _slopes);
        float aspect = ink.Aspect;
        for (int i = 0; i < rendered; i++)
        {
            Point point = _renderPoints[i];
            _renderPoints[i] = new Point(point.X, point.Y / aspect);
        }

        ReadOnlySpan<Point> span = _renderPoints.AsSpan(0, rendered);
        dc.Save();
        dc.Transform(Matrix3x2.CreateScale(1f, aspect));
        dc.FillArea(span, baseline / aspect, style.FillPaint, false);
        dc.DrawPolyline(span, style.StrokePaint, ink.Stroke);
        dc.Restore();
    }

    private void FlushCoreSegment(
        DrawingContext dc,
        Point[] nodes,
        int start,
        int count,
        float baseline,
        CoreChartStyle style,
        float sx,
        float sy)
    {
        if (count <= 0)
        {
            return;
        }

        LastSegmentCount++;
        if (count == 1)
        {
            Point p = nodes[start];
            dc.FillEllipse(new Rect(p.X - (2f * sx), p.Y - (2f * sy), 4f * sx, 4f * sy), style.TopColor);
            return;
        }

        int rendered = FillSmoothTransition(nodes.AsSpan(start, count), ref _renderPoints, ref _slopes);
        float aspect = s_coreInk.Aspect;
        for (int i = 0; i < rendered; i++)
        {
            Point point = _renderPoints[i];
            _renderPoints[i] = new Point(point.X, point.Y / aspect);
        }

        ReadOnlySpan<Point> span = _renderPoints.AsSpan(0, rendered);
        dc.Save();
        dc.Transform(Matrix3x2.CreateScale(1f, aspect));
        dc.FillArea(span, baseline / aspect, style.FillPaint, false);
        dc.DrawPolyline(span, style.StrokePaint, s_coreInk.Stroke);
        dc.Restore();
    }

    /// <summary>
    /// Samples a monotone cubic (PCHIP) transition through <paramref name="nodes"/> into
    /// <paramref name="output"/> and returns the number of rendered points. Nodes are surface-local
    /// pixels with non-decreasing X. Two-node runs are already linear and pass through unchanged;
    /// denser edges are subdivided at roughly <see cref="SmoothStepPixels"/>. The interpolation is
    /// clamped to each edge's endpoint range so transitions never overshoot real samples.
    /// </summary>
    internal static int FillSmoothTransition(ReadOnlySpan<Point> nodes, ref Point[] output, ref double[] slopes)
    {
        int count = nodes.Length;
        if (count <= 0)
        {
            return 0;
        }

        if (count <= 2)
        {
            if (output.Length < count)
            {
                output = new Point[Math.Max(count, output.Length * 2)];
            }

            for (int i = 0; i < count; i++)
            {
                output[i] = nodes[i];
            }

            return count;
        }

        if (slopes.Length < count)
        {
            slopes = new double[Math.Max(count, slopes.Length * 2)];
        }

        for (int i = 0; i < count; i++)
        {
            if (i == 0)
            {
                slopes[0] = Secant(nodes[0], nodes[1]);
            }
            else if (i == count - 1)
            {
                slopes[count - 1] = Secant(nodes[count - 2], nodes[count - 1]);
            }
            else
            {
                Point previous = nodes[i - 1];
                Point current = nodes[i];
                Point next = nodes[i + 1];
                double h0 = current.X - previous.X;
                double h1 = next.X - current.X;
                double d0 = h0 > MinEdgeWidth ? (current.Y - previous.Y) / h0 : 0d;
                double d1 = h1 > MinEdgeWidth ? (next.Y - current.Y) / h1 : 0d;
                if (h0 <= MinEdgeWidth || h1 <= MinEdgeWidth || d0 * d1 <= 0d)
                {
                    slopes[i] = 0d;
                }
                else
                {
                    double w1 = (2d * h1) + h0;
                    double w2 = h1 + (2d * h0);
                    slopes[i] = (w1 + w2) / ((w1 / d0) + (w2 / d1));
                }
            }
        }

        int needed = 1;
        for (int i = 0; i < count - 1; i++)
        {
            needed += EdgeSubsteps(nodes[i], nodes[i + 1]);
        }

        if (output.Length < needed)
        {
            output = new Point[Math.Max(needed, output.Length * 2)];
        }

        int cursor = 0;
        output[cursor++] = nodes[0];
        for (int i = 0; i < count - 1; i++)
        {
            Point from = nodes[i];
            Point to = nodes[i + 1];
            int substeps = EdgeSubsteps(from, to);
            if (substeps <= 1)
            {
                output[cursor++] = to;
                continue;
            }

            double dx = to.X - from.X;
            double m0 = slopes[i] * dx;
            double m1 = slopes[i + 1] * dx;
            double low = Math.Min(from.Y, to.Y);
            double high = Math.Max(from.Y, to.Y);
            for (int step = 1; step < substeps; step++)
            {
                double t = step / (double)substeps;
                double t2 = t * t;
                double t3 = t2 * t;
                double h00 = (2d * t3) - (3d * t2) + 1d;
                double h10 = t3 - (2d * t2) + t;
                double h01 = (-2d * t3) + (3d * t2);
                double h11 = t3 - t2;
                double y = (h00 * from.Y) + (h10 * m0) + (h01 * to.Y) + (h11 * m1);
                y = Math.Clamp(y, low, high);
                output[cursor++] = new Point((float)(from.X + (dx * t)), (float)y);
            }

            output[cursor++] = to;
        }

        return cursor;
    }

    private static int EdgeSubsteps(Point from, Point to)
    {
        double dx = to.X - from.X;
        if (dx <= MinEdgeWidth)
        {
            return 1;
        }

        return Math.Clamp((int)Math.Ceiling(dx / SmoothStepPixels), 1, MaxSubstepsPerEdge);
    }

    private static double Secant(Point from, Point to)
    {
        double dx = to.X - from.X;
        return dx > MinEdgeWidth ? (to.Y - from.Y) / dx : 0d;
    }

    private static void FillMarkerEllipse(DrawingContext dc, double centerX, double centerY, float radius, float sx, float sy, Color color)
    {
        float rx = radius * sx;
        float ry = radius * sy;
        dc.FillEllipse(new Rect((float)centerX - rx, (float)centerY - ry, rx * 2f, ry * 2f), color);
    }

    private void EnsureNodeCapacity(int needed)
    {
        if (_nodes.Length < needed)
        {
            _nodes = new Point[Math.Max(needed, _nodes.Length * 2)];
        }
    }

    private static bool IsInvalid(double? value) =>
        value is null || double.IsNaN(value.Value) || double.IsInfinity(value.Value);

    private static int FirstNonNull(IReadOnlyList<double?> series, int start, int end)
    {
        for (int i = start; i < end; i++)
        {
            if (series[i] is not null)
            {
                return i;
            }
        }

        return end;
    }

    private static EndpointMarker? ValueEndpointMarker(IReadOnlyList<double?> series, int start, int end, double max, string color)
    {
        for (int i = end - 1; i >= start; i--)
        {
            if (series[i] is { } value && !double.IsNaN(value) && !double.IsInfinity(value))
            {
                double ratio = max > 0 ? value / max : 0;
                double clamped = double.IsNaN(ratio) ? 0 : Math.Clamp(ratio, 0, 1);
                float outerRadius = 2.25f + (1.15f * (float)clamped);
                float innerRadius = 1.75f + (0.65f * (float)clamped);
                float haloOpacity = (float)(0.15 + (0.20 * clamped));
                Color coreColor = ChartColors.Darken(color, 0.02 + (0.14 * clamped));
                return new EndpointMarker(outerRadius, innerRadius, haloOpacity, coreColor);
            }
        }

        return null;
    }

    private static double EndpointGrowth(IReadOnlyList<double?> series, int start, int end)
    {
        int last = -1;
        int previous = -1;
        for (int i = end - 1; i >= start; i--)
        {
            if (series[i] is { } value && !double.IsNaN(value) && !double.IsInfinity(value))
            {
                if (last < 0)
                {
                    last = i;
                }
                else
                {
                    previous = i;
                    break;
                }
            }
        }

        if (last < 0 || previous < 0)
        {
            return 0;
        }

        double delta = series[last]!.Value - series[previous]!.Value;
        if (delta <= 0)
        {
            return 0;
        }

        double fastestRise = delta;
        int lastValid = -1;
        for (int i = start; i < end; i++)
        {
            if (series[i] is { } value && !double.IsNaN(value) && !double.IsInfinity(value))
            {
                if (lastValid >= 0)
                {
                    double step = value - series[lastValid]!.Value;
                    if (step > fastestRise)
                    {
                        fastestRise = step;
                    }
                }

                lastValid = i;
            }
            else
            {
                lastValid = -1;
            }
        }

        return Math.Clamp(delta / fastestRise, 0, 1);
    }

    private readonly record struct EndpointMarker(float OuterRadius, float InnerRadius, float HaloOpacity, Color CoreColor);

    private readonly record struct InkProfile(float Aspect, Stroke Stroke);
}
