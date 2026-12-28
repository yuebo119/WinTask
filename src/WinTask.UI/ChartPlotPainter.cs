using System;
using System.Collections.Generic;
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
/// Draws area, sidebar mini and logical-processor charts with <see cref="DrawingContext"/> primitives.
/// Missing values break the series (never interpolated); view-box coordinates are mapped to the
/// surface content box like the previous stretched SVG, while stroke widths stay non-scaling.
/// </summary>
internal sealed class ChartPlotPainter
{
    private static readonly Stroke s_gridStroke = new(1f);
    private static readonly Stroke s_areaStrokeA = new(2.2f, StrokeCap.Round, StrokeJoin.Round);
    private static readonly Stroke s_areaStrokeB = new(1.8f, StrokeCap.Round, StrokeJoin.Round);
    private static readonly Stroke s_miniStrokeA = new(1.8f, StrokeCap.Round, StrokeJoin.Round);
    private static readonly Stroke s_miniStrokeB = new(1.5f, StrokeCap.Round, StrokeJoin.Round);
    private static readonly Stroke s_coreStroke = new(1.8f, StrokeCap.Round, StrokeJoin.Round);
    private Point[] _points = new Point[320];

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
                AreaChartStyle bStyle = styles.GetAreaStyle(bColorHex, dark, height, mini);
                if (mini)
                {
                    EndpointMarker? markerB = ValueEndpointMarker(seriesB!, start, end, safeMax, bColorHex);
                    if (markerB is { } mb)
                    {
                        PaintSeries(dc, seriesB!, start, end, bColorHex, bStyle, safeMax, vbW, vbH, sx, sy, s_miniStrokeB, mb.OuterRadius, mb, growthMarker: false, view.Timestamps);
                    }
                }
                else
                {
                    PaintSeries(dc, seriesB!, start, end, bColorHex, bStyle, safeMax, vbW, vbH, sx, sy, s_areaStrokeB, (float)PlotGeometry.DefaultRightPad, null, growthMarker: true, view.Timestamps);
                }
            }

            AreaChartStyle aStyle = styles.GetAreaStyle(colorA, dark, height, mini);
            if (mini)
            {
                EndpointMarker? markerA = ValueEndpointMarker(seriesA, start, end, safeMax, colorA);
                PaintSeries(dc, seriesA, start, end, colorA, aStyle, safeMax, vbW, vbH, sx, sy, s_miniStrokeA, markerA?.OuterRadius ?? 0f, markerA, growthMarker: false, view.Timestamps);
            }
            else
            {
                PaintSeries(dc, seriesA, start, end, colorA, aStyle, safeMax, vbW, vbH, sx, sy, s_areaStrokeA, (float)PlotGeometry.DefaultRightPad, null, growthMarker: true, view.Timestamps);
            }
        }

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

        float vbW = Math.Max(1f, viewWidth);
        float vbH = Math.Max(1f, viewHeight);
        float sx = width / vbW;
        float sy = height / vbH;
        CoreChartStyle style = styles.GetCoreStyle(dark, height);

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
            EnsureCapacity(Math.Min(count, maxPoints) + 2);
            int cursor = 0;
            int segmentStart = 0;
            if (count <= maxPoints)
            {
                for (int i = 0; i < count; i++)
                {
                    double? value = series[i];
                    if (IsInvalid(value))
                    {
                        if (cursor > segmentStart)
                        {
                            FlushCoreSegment(dc, _points, segmentStart, cursor - segmentStart, baseline, style, sx, sy);
                            segmentStart = cursor;
                        }

                        continue;
                    }

                    AppendCorePoint(_points, ref cursor, i, value!.Value, count, padX, padY, plotW, plotH, sx, sy);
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
                            FlushCoreSegment(dc, _points, segmentStart, cursor - segmentStart, baseline, style, sx, sy);
                            segmentStart = cursor;
                        }

                        continue;
                    }

                    if (minIndex == maxIndex)
                    {
                        AppendCorePoint(_points, ref cursor, minIndex, minValue, count, padX, padY, plotW, plotH, sx, sy);
                    }
                    else if (minIndex < maxIndex)
                    {
                        AppendCorePoint(_points, ref cursor, minIndex, minValue, count, padX, padY, plotW, plotH, sx, sy);
                        AppendCorePoint(_points, ref cursor, maxIndex, maxValue, count, padX, padY, plotW, plotH, sx, sy);
                    }
                    else
                    {
                        AppendCorePoint(_points, ref cursor, maxIndex, maxValue, count, padX, padY, plotW, plotH, sx, sy);
                        AppendCorePoint(_points, ref cursor, minIndex, minValue, count, padX, padY, plotW, plotH, sx, sy);
                    }
                }
            }

            if (cursor > segmentStart)
            {
                FlushCoreSegment(dc, _points, segmentStart, cursor - segmentStart, baseline, style, sx, sy);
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
        float x = (float)(padX + (count <= 1 ? plotW : plotW * index / (count - 1d))) * sx;
        float clamped = (float)Math.Clamp(value / 100d, 0d, 1d);
        float y = (float)(padY + plotH - (clamped * plotH)) * sy;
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
        Stroke stroke,
        float rightPad,
        EndpointMarker? valueMarker,
        bool growthMarker,
        IReadOnlyList<long?>? timestamps = null)
    {
        int count = end - start;
        if (count <= 0)
        {
            return;
        }

        PlotGeometry geometry = PlotGeometry.ForArea(new Rect(0, 0, vbW, vbH), vbW, vbH, rightPad);
        bool useTimeAxis = PlotGeometry.TryGetTimeRange(timestamps, start, count, out long minTimestamp, out long maxTimestamp);
        float baseline = (float)geometry.PlotBottom * sy;
        EnsureCapacity(count);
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
                    FlushSegment(dc, _points, segmentStart, cursor - segmentStart, baseline, style, stroke, sx, sy);
                    segmentStart = cursor;
                }

                continue;
            }

            double y = geometry.ViewY(value!.Value, max);
            _points[cursor++] = new Point((float)x * sx, (float)y * sy);
            lastValid = i;
            lastValidX = x;
            lastValidY = y;
        }

        if (cursor > segmentStart)
        {
            FlushSegment(dc, _points, segmentStart, cursor - segmentStart, baseline, style, stroke, sx, sy);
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
        else if (growthMarker)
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

    private static void FlushSegment(
        DrawingContext dc,
        Point[] points,
        int start,
        int count,
        float baseline,
        AreaChartStyle style,
        Stroke stroke,
        float sx,
        float sy)
    {
        if (count <= 0)
        {
            return;
        }

        ReadOnlySpan<Point> span = points.AsSpan(start, count);
        if (count == 1)
        {
            Point p = span[0];
            dc.FillEllipse(new Rect(p.X - (2f * sx), p.Y - (2f * sy), 4f * sx, 4f * sy), style.BaseColor);
            return;
        }

        dc.FillArea(span, baseline, style.FillPaint, false);
        dc.DrawPolyline(span, style.StrokePaint, stroke);
    }

    private static void FlushCoreSegment(
        DrawingContext dc,
        Point[] points,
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

        ReadOnlySpan<Point> span = points.AsSpan(start, count);
        if (count == 1)
        {
            Point p = span[0];
            dc.FillEllipse(new Rect(p.X - (2f * sx), p.Y - (2f * sy), 4f * sx, 4f * sy), style.TopColor);
            return;
        }

        dc.FillArea(span, baseline, style.FillPaint, false);
        dc.DrawPolyline(span, style.StrokePaint, s_coreStroke);
    }

    private static void FillMarkerEllipse(DrawingContext dc, double centerX, double centerY, float radius, float sx, float sy, Color color)
    {
        float rx = radius * sx;
        float ry = radius * sy;
        dc.FillEllipse(new Rect((float)centerX - rx, (float)centerY - ry, rx * 2f, ry * 2f), color);
    }

    private void EnsureCapacity(int needed)
    {
        if (_points.Length < needed)
        {
            _points = new Point[Math.Max(needed, _points.Length * 2)];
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
}
