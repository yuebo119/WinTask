using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using AwAUI.Svg;
using AwAUI.UI;

namespace WinTask.UI;

/// <summary>
/// Lightweight SVG line/area charts used by the performance page, sidebar sparklines and detail sheet.
/// Missing values break the line instead of being interpolated (metrics spec: no fabricated points).
/// </summary>
internal static class Charts
{
    public static Node Sparkline(IReadOnlyList<double?> series, string color, float width = 64, float height = 20, string extraClass = "")
    {
        int count = series.Count;
        int start = Math.Max(0, count - 40);
        while (start < count && series[start] is null)
        {
            start++;
        }

        var sb = new StringBuilder(512);
        AppendSvgHeader(sb, width, height);
        if (start < count)
        {
            AppendSeries(sb, series, start, count, 0, 0, width, height, color, fill: true, strokeWidth: 1.7f);
        }

        AppendSvgFooter(sb);
        return new Svg(SvgDocument.Parse(sb.ToString(), null))
        {
            Class = string.IsNullOrEmpty(extraClass) ? "wt-spark-svg" : "wt-spark-svg " + extraClass,
            Style = "width:100%;height:100%;display:block;",
            Role = Role.None,
        };
    }

    /// <summary>Compact fixed-scale area chart for the performance resource list (Task Manager style).</summary>
    public static Node MiniChart(
        IReadOnlyList<double?> seriesA,
        IReadOnlyList<double?>? seriesB,
        double max,
        string colorA,
        string? colorB,
        float width = 68,
        float height = 38)
    {
        var sb = new StringBuilder(1024);
        AppendSvgHeader(sb, width, height);
        double safeMax = max > 0 ? max : 1;
        int start = FirstNonNull(seriesA, 0, seriesA.Count);
        if (seriesB is { Count: > 0 })
        {
            start = Math.Min(start, FirstNonNull(seriesB, 0, seriesB.Count));
        }

        int end = seriesA.Count;
        if (seriesB is { Count: > 0 })
        {
            end = Math.Min(end, seriesB.Count);
        }

        if (start < end)
        {
            if (seriesB is { Count: > 0 })
            {
                AppendSeries(sb, seriesB, start, end, 1, 1, width, height, colorB ?? "#f59e0b", fill: true, strokeWidth: 1.4f, max: safeMax);
            }

            AppendSeries(sb, seriesA, start, end, 1, 1, width, height, colorA, fill: true, strokeWidth: 1.6f, max: safeMax);
        }

        AppendSvgFooter(sb);
        return new Svg(SvgDocument.Parse(sb.ToString(), null))
        {
            Class = "wt-mini-chart-svg",
            Style = "width:100%;height:100%;display:block;",
            Role = Role.None,
        };
    }

    public static Node Area(IReadOnlyList<double?> seriesA, IReadOnlyList<double?>? seriesB, double max, string colorA, string? colorB, float width = 620, float height = 160)
    {
        var sb = new StringBuilder(2048);
        AppendSvgHeader(sb, width, height);
        // Horizontal gridlines at 0/25/50/75/100%.
        for (int i = 0; i <= 4; i++)
        {
            double y = height * i / 4d;
            sb.Append("<line x1=\"0\" y1=\"").Append(F(y)).Append("\" x2=\"").Append(F(width)).Append("\" y2=\"").Append(F(y))
                .Append("\" stroke=\"#e9e9ef\" stroke-width=\"1\" vector-effect=\"non-scaling-stroke\"/>");
        }

        double safeMax = max > 0 ? max : 1;
        int start = FirstNonNull(seriesA, 0, seriesA.Count);
        if (seriesB is { Count: > 0 })
        {
            start = Math.Min(start, FirstNonNull(seriesB, 0, seriesB.Count));
        }

        int end = seriesA.Count;
        if (seriesB is { Count: > 0 })
        {
            end = Math.Min(end, seriesB.Count);
        }

        if (start < end)
        {
            if (seriesB is { Count: > 0 })
            {
                AppendSeries(sb, seriesB, start, end, 0, 0, width, height, colorB ?? "#f59e0b", fill: true, strokeWidth: 1.8f, max: safeMax);
            }

            AppendSeries(sb, seriesA, start, end, 0, 0, width, height, colorA, fill: true, strokeWidth: 2.1f, max: safeMax);
        }

        AppendSvgFooter(sb);
        return new Svg(SvgDocument.Parse(sb.ToString(), null))
        {
            Class = "wt-chart-svg",
            Style = "width:100%;height:100%;display:block;",
            Role = Role.None,
        };
    }

    private static void AppendSvgHeader(StringBuilder sb, float width, float height)
    {
        sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 ").Append(F(width)).Append(' ').Append(F(height))
            .Append("\" preserveAspectRatio=\"none\" fill=\"none\">");
    }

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

    private static void AppendSvgFooter(StringBuilder sb) => sb.Append("</svg>");

    private static void AppendSeries(
        StringBuilder sb,
        IReadOnlyList<double?> series,
        int start,
        int end,
        float padX,
        float padY,
        float width,
        float height,
        string color,
        bool fill,
        float strokeWidth,
        double max = 0)
    {
        int count = end - start;
        if (count <= 0)
        {
            return;
        }

        if (max <= 0)
        {
            max = 1;
            for (int i = start; i < end; i++)
            {
                if (series[i] is { } v && v > max)
                {
                    max = v;
                }
            }
        }

        double plotW = width - padX * 2;
        double plotH = height - padY * 2;
        var points = new List<(double X, double Y)>(count);
        double lastX = padX;
        int index = 0;
        for (int i = start; i < end; i++)
        {
            double? value = series[i];
            double x = padX + (count <= 1 ? plotW : plotW * index / (count - 1d));
            lastX = x;
            if (value is null || double.IsNaN(value.Value) || double.IsInfinity(value.Value))
            {
                FlushSegment(sb, points, color, fill, strokeWidth, padY + plotH);
                points.Clear();
            }
            else
            {
                double clamped = Math.Clamp(value.Value / max, 0, 1);
                points.Add((x, padY + plotH - clamped * plotH));
            }

            index++;
        }

        FlushSegment(sb, points, color, fill, strokeWidth, padY + plotH);

        // Draw the latest value point as a subtle marker.
        for (int i = end - 1; i >= start; i--)
        {
            if (series[i] is { } last && !double.IsNaN(last))
            {
                double clamped = Math.Clamp(last / max, 0, 1);
                double y = padY + plotH - clamped * plotH;
                sb.Append("<circle cx=\"").Append(F(lastX)).Append("\" cy=\"").Append(F(y)).Append("\" r=\"2\" fill=\"").Append(color).Append("\"/>");
                break;
            }
        }
    }

    private static void FlushSegment(StringBuilder sb, List<(double X, double Y)> points, string color, bool fill, float strokeWidth, double bottom)
    {
        if (points.Count == 0)
        {
            return;
        }

        if (fill && points.Count >= 2)
        {
            sb.Append("<polygon points=\"").Append(F(points[0].X)).Append(',').Append(F(bottom));
            for (int i = 0; i < points.Count; i++)
            {
                sb.Append(' ').Append(F(points[i].X)).Append(',').Append(F(points[i].Y));
            }

            sb.Append(' ').Append(F(points[^1].X)).Append(',').Append(F(bottom)).Append("\" fill=\"").Append(color).Append("\" fill-opacity=\"0.13\"/>");
        }

        if (points.Count == 1)
        {
            sb.Append("<circle cx=\"").Append(F(points[0].X)).Append("\" cy=\"").Append(F(points[0].Y)).Append("\" r=\"2\" fill=\"").Append(color).Append("\"/>");
            return;
        }

        sb.Append("<polyline points=\"");
        for (int i = 0; i < points.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(' ');
            }

            sb.Append(F(points[i].X)).Append(',').Append(F(points[i].Y));
        }

        sb.Append("\" fill=\"none\" stroke=\"").Append(color).Append("\" stroke-width=\"").Append(F(strokeWidth))
            .Append("\" stroke-linejoin=\"round\" stroke-linecap=\"round\" vector-effect=\"non-scaling-stroke\"/>");
    }

    private static string F(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
