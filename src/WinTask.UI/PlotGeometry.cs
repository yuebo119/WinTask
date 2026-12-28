using System;
using System.Collections.Generic;
using AwAUI;

namespace WinTask.UI;

/// <summary>
/// Shared coordinate mapping for area curves, crosshair, tooltip dots and nearest-point
/// hit-testing. Keeping one geometry prevents the overlay from drifting away from the painted
/// line when series contain missing leading samples, padding or a different DPR.
/// </summary>
internal readonly struct PlotGeometry
{
    public const double DefaultRightPad = 4.8d;
    public const double DefaultVerticalPad = 3.4d;

    private PlotGeometry(Rect box, float viewWidth, float viewHeight, double plotWidth, double plotHeight, double verticalPad)
    {
        Box = box;
        ViewWidth = Math.Max(1f, viewWidth);
        ViewHeight = Math.Max(1f, viewHeight);
        PlotWidth = Math.Max(1d, plotWidth);
        PlotHeight = Math.Max(1d, plotHeight);
        VerticalPad = verticalPad;
        ScaleX = box.Width / ViewWidth;
        ScaleY = box.Height / ViewHeight;
    }

    public Rect Box { get; }

    public float ViewWidth { get; }

    public float ViewHeight { get; }

    public double PlotWidth { get; }

    public double PlotHeight { get; }

    public double VerticalPad { get; }

    public float ScaleX { get; }

    public float ScaleY { get; }

    public double PlotLeft => 0d;

    public double PlotTop => VerticalPad;

    public double PlotBottom => VerticalPad + PlotHeight;

    public static PlotGeometry ForArea(
        Rect box,
        float viewWidth,
        float viewHeight,
        double rightPad = DefaultRightPad,
        double verticalPad = DefaultVerticalPad)
    {
        float vbW = Math.Max(1f, viewWidth);
        float vbH = Math.Max(1f, viewHeight);
        // 保留旧 painter 的 float 减法顺序，避免右内边距出现 1 通道舍入差。
        double plotWidth = Math.Max(1d, vbW - (float)rightPad);
        double plotHeight = Math.Max(1d, vbH - (verticalPad * 2d));
        return new PlotGeometry(box, vbW, vbH, plotWidth, plotHeight, verticalPad);
    }

    public double ViewX(int index, int count) =>
        count <= 1 ? PlotWidth : PlotWidth * Math.Clamp(index, 0, count - 1) / (count - 1d);

    public double ViewY(double value, double max)
    {
        double safeMax = max > 0d && double.IsFinite(max) ? max : 1d;
        double ratio = value / safeMax;
        double clamped = double.IsNaN(ratio) ? 0d : Math.Clamp(ratio, 0d, 1d);
        return PlotTop + PlotHeight - (clamped * PlotHeight);
    }

    public double LocalX(int index, int count) => ViewX(index, count) * ScaleX;

    public double LocalY(double value, double max) => ViewY(value, max) * ScaleY;

    public double LocalBaseline => PlotBottom * ScaleY;

    public float SurfaceX(int index, int count) => Box.X + (float)LocalX(index, count);

    public float SurfaceY(double value, double max) => Box.Y + (float)LocalY(value, max);

    public int NearestIndex(float surfaceX, int count)
    {
        if (count <= 1)
        {
            return 0;
        }

        double localX = ScaleX > 0f ? (surfaceX - Box.X) / ScaleX : 0d;
        double ratio = localX / PlotWidth;
        int index = (int)Math.Round(ratio * (count - 1));
        return Math.Clamp(index, 0, count - 1);
    }

    /// <summary>
    /// Real-time horizontal mapping helper. Returns true only when at least two valid timestamps
    /// span a positive duration in [start, start+count); otherwise callers keep index spacing.
    /// </summary>
    public static bool TryGetTimeRange(
        IReadOnlyList<long?>? timestamps,
        int start,
        int count,
        out long minTimestamp,
        out long maxTimestamp)
    {
        minTimestamp = 0;
        maxTimestamp = 0;
        if (timestamps is null || count <= 1 || start < 0 || start + count > timestamps.Count)
        {
            return false;
        }

        long min = long.MaxValue;
        long max = long.MinValue;
        int valid = 0;
        for (int i = start; i < start + count; i++)
        {
            if (timestamps[i] is { } value)
            {
                valid++;
                if (value < min)
                {
                    min = value;
                }

                if (value > max)
                {
                    max = value;
                }
            }
        }

        if (valid < 2 || max <= min)
        {
            return false;
        }

        minTimestamp = min;
        maxTimestamp = max;
        return true;
    }

    public double ViewXForTime(long timestamp, long minTimestamp, long maxTimestamp)
    {
        if (maxTimestamp <= minTimestamp)
        {
            return 0d;
        }

        double ratio = Math.Clamp((timestamp - minTimestamp) / (double)(maxTimestamp - minTimestamp), 0d, 1d);
        return ratio * PlotWidth;
    }

    public double ViewXForPoint(
        int index,
        int count,
        IReadOnlyList<long?>? timestamps,
        int start,
        bool useTimeAxis,
        long minTimestamp,
        long maxTimestamp)
    {
        if (useTimeAxis && timestamps is not null && start + index < timestamps.Count && timestamps[start + index] is { } timestamp)
        {
            return ViewXForTime(timestamp, minTimestamp, maxTimestamp);
        }

        return ViewX(index, count);
    }

    public int NearestIndexForTime(
        float surfaceX,
        IReadOnlyList<long?> timestamps,
        int start,
        int count,
        long minTimestamp,
        long maxTimestamp)
    {
        if (count <= 1)
        {
            return 0;
        }

        double localX = ScaleX > 0f ? (surfaceX - Box.X) / ScaleX : 0d;
        double ratio = Math.Clamp(localX / PlotWidth, 0d, 1d);
        long target = minTimestamp + (long)Math.Round(ratio * (maxTimestamp - minTimestamp));
        int best = 0;
        long bestDistance = long.MaxValue;
        for (int i = 0; i < count; i++)
        {
            int sourceIndex = start + i;
            if (sourceIndex >= timestamps.Count || timestamps[sourceIndex] is not { } timestamp)
            {
                continue;
            }

            long distance = Math.Abs(timestamp - target);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = i;
            }
        }

        return best;
    }
}
