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
    private Point[] _points = new Point[320];
    private float[] _ratios = new float[320];

    private enum InkProfile : byte
    {
        AreaPrimary,
        AreaSecondary,
        MiniPrimary,
        MiniSecondary,
        Core,
    }

    private static (float MinWidth, float MaxWidth, int TargetChunks) StrokeSpec(InkProfile profile) =>
        profile switch
        {
            InkProfile.AreaPrimary => (1.30f, 3.00f, 16),
            InkProfile.AreaSecondary => (1.15f, 2.55f, 16),
            InkProfile.MiniPrimary => (1.10f, 2.45f, 8),
            InkProfile.MiniSecondary => (1.00f, 2.10f, 8),
            _ => (1.00f, 2.15f, 4),
        };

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
                PaintSeries(dc, seriesB!, start, end, bStyle, safeMax, vbW, vbH, sx, sy, mini ? InkProfile.MiniSecondary : InkProfile.AreaSecondary, view.Timestamps);
            }

            AreaChartStyle aStyle = styles.GetAreaStyle(colorA, dark, height, mini);
            PaintSeries(dc, seriesA, start, end, aStyle, safeMax, vbW, vbH, sx, sy, mini ? InkProfile.MiniPrimary : InkProfile.AreaPrimary, view.Timestamps);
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
            EndpointMarker? marker = ResolveEndpointMarker(InkProfile.Core, series, 0, count, 100d, style.StrokeRamp, style.BaseColor);
            const float padX = 1.5f;
            const float padY = 2f;
            float rightPad = Math.Max(padX, marker?.OuterRadius ?? padX);
            float plotW = Math.Max(1f, vbW - padX - rightPad);
            float plotH = Math.Max(1f, vbH - (padY * 2f));
            float baseline = (padY + plotH) * sy;
            int maxPoints = Math.Clamp((int)Math.Ceiling(width), 48, 180);
            EnsureCapacity(count + 2);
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
                            FlushCoreSegment(dc, _points, _ratios, segmentStart, cursor - segmentStart, baseline, style, sx, sy);
                            segmentStart = cursor;
                        }

                        continue;
                    }

                    AppendCorePoint(_points, _ratios, ref cursor, i, value!.Value, count, padX, padY, plotW, plotH, sx, sy);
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
                            FlushCoreSegment(dc, _points, _ratios, segmentStart, cursor - segmentStart, baseline, style, sx, sy);
                            segmentStart = cursor;
                        }

                        continue;
                    }

                    if (minIndex == maxIndex)
                    {
                        bool includeLast = lastValidIndex >= from && lastValidIndex < to && lastValidIndex != minIndex;
                        if (includeLast && lastValidIndex < minIndex)
                        {
                            AppendCorePoint(_points, _ratios, ref cursor, lastValidIndex, series[lastValidIndex]!.Value, count, padX, padY, plotW, plotH, sx, sy);
                            AppendCorePoint(_points, _ratios, ref cursor, minIndex, minValue, count, padX, padY, plotW, plotH, sx, sy);
                        }
                        else
                        {
                            AppendCorePoint(_points, _ratios, ref cursor, minIndex, minValue, count, padX, padY, plotW, plotH, sx, sy);
                            if (includeLast)
                            {
                                AppendCorePoint(_points, _ratios, ref cursor, lastValidIndex, series[lastValidIndex]!.Value, count, padX, padY, plotW, plotH, sx, sy);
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

                        AppendCorePoint(_points, _ratios, ref cursor, i1, series[i1]!.Value, count, padX, padY, plotW, plotH, sx, sy);
                        AppendCorePoint(_points, _ratios, ref cursor, i2, series[i2]!.Value, count, padX, padY, plotW, plotH, sx, sy);
                        if (i3 >= 0)
                        {
                            AppendCorePoint(_points, _ratios, ref cursor, i3, series[i3]!.Value, count, padX, padY, plotW, plotH, sx, sy);
                        }
                    }
                }
            }

            if (cursor > segmentStart)
            {
                FlushCoreSegment(dc, _points, _ratios, segmentStart, cursor - segmentStart, baseline, style, sx, sy);
            }

            if (marker is { } m && lastValidIndex >= 0 && !IsInvalid(series[lastValidIndex]))
            {
                double lastValue = series[lastValidIndex]!.Value;
                double markerX = padX + (count <= 1 ? plotW : plotW * lastValidIndex / (count - 1d));
                double markerY = padY + plotH - (Math.Clamp(lastValue / 100d, 0d, 1d) * plotH);
                markerX = Math.Clamp(markerX, m.OuterRadius, Math.Max(m.OuterRadius, vbW - m.OuterRadius));
                markerY = Math.Clamp(markerY, m.OuterRadius, Math.Max(m.OuterRadius, vbH - m.OuterRadius));
                FillMarkerEllipse(dc, markerX * sx, markerY * sy, m.OuterRadius, sx, sy, m.HaloColor);
                FillMarkerEllipse(dc, markerX * sx, markerY * sy, m.InnerRadius, sx, sy, m.CoreColor);
            }
        }

        dc.Restore();
    }

    private static void AppendCorePoint(
        Point[] points,
        float[] ratios,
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
        points[cursor] = new Point(x, y);
        ratios[cursor] = ratio;
        cursor++;
    }

    private void PaintSeries(
        DrawingContext dc,
        IReadOnlyList<double?> series,
        int start,
        int end,
        AreaChartStyle style,
        double max,
        float vbW,
        float vbH,
        float sx,
        float sy,
        InkProfile profile,
        IReadOnlyList<long?>? timestamps = null)
    {
        int count = end - start;
        if (count <= 0)
        {
            return;
        }

        EndpointMarker? marker = ResolveEndpointMarker(profile, series, start, end, max, style.StrokeRamp, style.BaseColor);
        bool mini = profile is InkProfile.MiniPrimary or InkProfile.MiniSecondary;
        float rightPad = mini ? marker?.OuterRadius ?? 0f : (float)PlotGeometry.DefaultRightPad;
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
                    FlushSegment(dc, _points, _ratios, segmentStart, cursor - segmentStart, baseline, style, profile, sx, sy);
                    segmentStart = cursor;
                }

                continue;
            }

            double y = geometry.ViewY(value!.Value, max);
            _points[cursor] = new Point((float)x * sx, (float)y * sy);
            _ratios[cursor] = (float)Math.Clamp(value.Value / max, 0d, 1d);
            cursor++;
            lastValid = i;
            lastValidX = x;
            lastValidY = y;
        }

        if (cursor > segmentStart)
        {
            FlushSegment(dc, _points, _ratios, segmentStart, cursor - segmentStart, baseline, style, profile, sx, sy);
        }

        if (lastValid < 0 || marker is not { } shape)
        {
            return;
        }

        double markerX = Math.Clamp(lastValidX, shape.OuterRadius, Math.Max(shape.OuterRadius, vbW - shape.OuterRadius));
        double markerY = Math.Clamp(lastValidY, shape.OuterRadius, Math.Max(shape.OuterRadius, vbH - shape.OuterRadius));
        FillMarkerEllipse(dc, markerX * sx, markerY * sy, shape.OuterRadius, sx, sy, shape.HaloColor);
        FillMarkerEllipse(dc, markerX * sx, markerY * sy, shape.InnerRadius, sx, sy, shape.CoreColor);
    }

    private static void FlushSegment(
        DrawingContext dc,
        Point[] points,
        float[] ratios,
        int start,
        int count,
        float baseline,
        AreaChartStyle style,
        InkProfile profile,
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
            DrawSinglePoint(dc, span[0], ratios[start], style.StrokeRamp, sx, sy);
            return;
        }

        dc.FillArea(span, baseline, style.FillPaint, false);
        DrawInkStroke(dc, points, ratios, start, count, style.StrokeRamp, profile, sx, sy);
    }

    private static void FlushCoreSegment(
        DrawingContext dc,
        Point[] points,
        float[] ratios,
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
            DrawSinglePoint(dc, span[0], ratios[start], style.StrokeRamp, sx, sy);
            return;
        }

        dc.FillArea(span, baseline, style.FillPaint, false);
        DrawInkStroke(dc, points, ratios, start, count, style.StrokeRamp, InkProfile.Core, sx, sy);
    }

    private static void DrawSinglePoint(DrawingContext dc, Point point, float ratio, Color[] ramp, float sx, float sy)
    {
        float t = Math.Clamp(ratio, 0f, 1f);
        float radius = 1.35f + (1.00f * (float)ChartColors.InkEmphasis(t));
        Color color = ChartColors.RampColor(ramp, t).WithAlpha(1f);
        dc.FillEllipse(new Rect(point.X - (radius * sx), point.Y - (radius * sy), radius * 2f * sx, radius * 2f * sy), color);
    }

    private static void DrawInkStroke(
        DrawingContext dc,
        Point[] points,
        float[] ratios,
        int start,
        int count,
        Color[] ramp,
        InkProfile profile,
        float sx,
        float sy)
    {
        int edges = count - 1;
        if (edges <= 0)
        {
            return;
        }

        (float minWidth, float maxWidth, int targetChunks) = StrokeSpec(profile);
        int chunks = Math.Min(edges, Math.Min(targetChunks, Math.Max(1, edges / 2)));
        for (int chunkIndex = 0; chunkIndex < chunks; chunkIndex++)
        {
            int edgeStart = chunkIndex * edges / chunks;
            int edgeEnd = (chunkIndex + 1) * edges / chunks;
            int from = start + edgeStart;
            int to = start + edgeEnd;
            double sum = 0d;
            double peak = 0d;
            for (int i = from; i <= to; i++)
            {
                double ratio = ratios[i];
                sum += ratio;
                if (ratio > peak)
                {
                    peak = ratio;
                }
            }

            double mean = sum / (to - from + 1);
            double t = Math.Clamp(mean + ((peak - mean) * 0.25d), 0d, 1d);
            float width = minWidth + ((maxWidth - minWidth) * (float)ChartColors.InkEmphasis(t));
            Color color = ChartColors.RampColor(ramp, t);
            ReadOnlySpan<Point> span = points.AsSpan(from, to - from + 1);
            dc.DrawPolyline(span, new Paint(color), new Stroke(width, StrokeCap.Round, StrokeJoin.Round));
        }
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
            int size = Math.Max(needed, _points.Length * 2);
            _points = new Point[size];
            _ratios = new float[size];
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

    private static EndpointMarker? ResolveEndpointMarker(
        InkProfile profile,
        IReadOnlyList<double?> series,
        int start,
        int end,
        double max,
        Color[] ramp,
        Color baseColor)
    {
        int last = -1;
        double lastValue = 0d;
        for (int i = end - 1; i >= start; i--)
        {
            if (!IsInvalid(series[i]))
            {
                last = i;
                lastValue = series[i]!.Value;
                break;
            }
        }

        if (last < 0)
        {
            return null;
        }

        double ratio = Math.Clamp(lastValue / (max > 0 ? max : 1d), 0d, 1d);
        double growth = EndpointGrowth(series, start, end);
        float r = (float)ChartColors.InkEmphasis(ratio);
        float g = (float)growth;
        (float outerBase, float outerRatio, float outerGrowth, float innerBase, float innerRatio, float innerGrowth, float haloBase, float haloRatio, float haloGrowth) = profile switch
        {
            InkProfile.AreaPrimary => (2.15f, 0.95f, 0.25f, 1.60f, 0.60f, 0.22f, 0.15f, 0.18f, 0.07f),
            InkProfile.AreaSecondary => (2.00f, 0.90f, 0.22f, 1.50f, 0.55f, 0.18f, 0.14f, 0.17f, 0.06f),
            InkProfile.MiniPrimary => (2.05f, 1.15f, 0.20f, 1.55f, 0.65f, 0.18f, 0.15f, 0.20f, 0.07f),
            InkProfile.MiniSecondary => (1.95f, 1.05f, 0.20f, 1.48f, 0.60f, 0.16f, 0.14f, 0.18f, 0.06f),
            _ => (1.20f, 0.50f, 0.20f, 0.85f, 0.35f, 0.15f, 0.08f, 0.12f, 0.06f),
        };
        float outerRadius = outerBase + (outerRatio * r) + (outerGrowth * g);
        float innerRadius = innerBase + (innerRatio * r) + (innerGrowth * g);
        float haloOpacity = Math.Clamp(haloBase + (haloRatio * r) + (haloGrowth * g), 0.06f, 0.42f);
        Color coreColor = ChartColors.RampColor(ramp, Math.Clamp((0.22d + (0.70d * ratio) + (0.20d * growth)), 0d, 1d)).WithAlpha(1f);
        Color haloColor = baseColor.WithAlpha(haloOpacity);
        return new EndpointMarker(outerRadius, innerRadius, haloColor, coreColor);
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

    private readonly record struct EndpointMarker(float OuterRadius, float InnerRadius, Color HaloColor, Color CoreColor);
}
