using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using AwAUI.Svg;
using AwAUI.UI;

namespace WinTask.UI;

/// <summary>
/// Lightweight SVG line/area charts used by the performance page, sidebar sparklines and detail sheet.
/// Missing values break the line instead of being interpolated (metrics spec: no fabricated points).
/// </summary>
internal static class Charts
{
    private static int s_coreChartId;
    private static int s_areaChartId;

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

    /// <summary>
    /// Task Manager-style logical processor mini chart: 3 horizontal reference lines, vertical gradient
    /// fill and a stroke that brightens toward the top (higher utilization). Missing samples break the line.
    /// </summary>
    public static Node CoreChart(IReadOnlyList<double?> series, bool dark, float width = 160, float height = 56)
    {
        int id = Interlocked.Increment(ref s_coreChartId);
        string strokeId = "wtCoreStroke" + id.ToString(CultureInfo.InvariantCulture);
        string fillId = "wtCoreFill" + id.ToString(CultureInfo.InvariantCulture);
        string topColor = dark ? "#c4e8ff" : "#1d4ed8";
        string midColor = dark ? "#7fc1ff" : "#3b82f6";
        string bottomColor = dark ? "#3b82f6" : "#7cc0ff";
        string fillColor = dark ? "#3b82f6" : "#60a5fa";

        var sb = new StringBuilder(1024);
        AppendSvgHeader(sb, width, height);
        sb.Append("<defs><linearGradient id=\"").Append(strokeId).Append("\" gradientUnits=\"userSpaceOnUse\" x1=\"0\" y1=\"")
            .Append(F(height)).Append("\" x2=\"0\" y2=\"0\">")
            .Append("<stop offset=\"0\" stop-color=\"").Append(bottomColor).Append("\"/>")
            .Append("<stop offset=\"0.55\" stop-color=\"").Append(midColor).Append("\"/>")
            .Append("<stop offset=\"1\" stop-color=\"").Append(topColor).Append("\"/>")
            .Append("</linearGradient>")
            .Append("<linearGradient id=\"").Append(fillId).Append("\" gradientUnits=\"userSpaceOnUse\" x1=\"0\" y1=\"")
            .Append(F(height)).Append("\" x2=\"0\" y2=\"0\">")
            .Append("<stop offset=\"0\" stop-color=\"").Append(fillColor).Append("\" stop-opacity=\"0.02\"/>")
            .Append("<stop offset=\"1\" stop-color=\"").Append(fillColor).Append("\" stop-opacity=\"0.32\"/>")
            .Append("</linearGradient></defs>");

        string gridOpacity = dark ? "0.13" : "0.11";
        for (int i = 1; i <= 3; i++)
        {
            double y = height * i / 4d;
            sb.Append("<line x1=\"0\" y1=\"").Append(F(y)).Append("\" x2=\"").Append(F(width)).Append("\" y2=\"").Append(F(y))
                .Append("\" stroke=\"").Append(dark ? "#8c8c94" : "#94a3b8").Append("\" stroke-opacity=\"").Append(gridOpacity).Append("\" stroke-width=\"1\" vector-effect=\"non-scaling-stroke\"/>");
        }

        int count = series.Count;
        if (count > 0)
        {
            const float padX = 1.5f;
            const float padY = 2f;
            float plotW = Math.Max(1f, width - (padX * 2f));
            float plotH = Math.Max(1f, height - (padY * 2f));
            float bottom = padY + plotH;
            var points = new List<(double X, double Y)>(count);
            for (int i = 0; i < count; i++)
            {
                double? value = series[i];
                double x = padX + (count <= 1 ? plotW : plotW * i / (count - 1d));
                if (value is null || double.IsNaN(value.Value) || double.IsInfinity(value.Value))
                {
                    FlushCoreSegment(sb, points, strokeId, fillId, bottom, topColor);
                    points.Clear();
                }
                else
                {
                    double clamped = Math.Clamp(value.Value / 100d, 0d, 1d);
                    points.Add((x, padY + plotH - (clamped * plotH)));
                }
            }

            FlushCoreSegment(sb, points, strokeId, fillId, bottom, topColor);
        }

        AppendSvgFooter(sb);
        return new Svg(SvgDocument.Parse(sb.ToString(), null))
        {
            Class = "wt-core-chart-svg",
            Style = "width:100%;height:100%;display:block;",
            Role = Role.None,
        };
    }

    private static void FlushCoreSegment(
        StringBuilder sb,
        List<(double X, double Y)> points,
        string strokeId,
        string fillId,
        double bottom,
        string topColor)
    {
        if (points.Count == 0)
        {
            return;
        }

        if (points.Count == 1)
        {
            sb.Append("<circle cx=\"").Append(F(points[0].X)).Append("\" cy=\"").Append(F(points[0].Y))
                .Append("\" r=\"2\" fill=\"").Append(topColor).Append("\"/>");
            return;
        }

        sb.Append("<polygon points=\"").Append(F(points[0].X)).Append(',').Append(F(bottom));
        for (int i = 0; i < points.Count; i++)
        {
            sb.Append(' ').Append(F(points[i].X)).Append(',').Append(F(points[i].Y));
        }

        sb.Append(' ').Append(F(points[^1].X)).Append(',').Append(F(bottom))
            .Append("\" fill=\"url(#").Append(fillId).Append(")\"/>");
        sb.Append("<polyline points=\"");
        for (int i = 0; i < points.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(' ');
            }

            sb.Append(F(points[i].X)).Append(',').Append(F(points[i].Y));
        }

        sb.Append("\" fill=\"none\" stroke=\"url(#").Append(strokeId)
            .Append(")\" stroke-width=\"1.8\" stroke-linejoin=\"round\" stroke-linecap=\"round\" vector-effect=\"non-scaling-stroke\"/>");
    }

    /// <summary>Compact fixed-scale area chart for the performance resource list (Task Manager style).</summary>
    public static Node MiniChart(
        IReadOnlyList<double?> seriesA,
        IReadOnlyList<double?>? seriesB,
        double max,
        string colorA,
        string? colorB,
        float width = 100,
        float height = 58,
        bool dark = false)
    {
        int id = Interlocked.Increment(ref s_areaChartId);
        string strokeA = "wtMiniStrokeA" + id.ToString(CultureInfo.InvariantCulture);
        string fillA = "wtMiniFillA" + id.ToString(CultureInfo.InvariantCulture);
        string strokeB = "wtMiniStrokeB" + id.ToString(CultureInfo.InvariantCulture);
        string fillB = "wtMiniFillB" + id.ToString(CultureInfo.InvariantCulture);
        var sb = new StringBuilder(1536);
        AppendSvgHeader(sb, width, height);
        sb.Append("<defs>");
        AppendAreaGradients(sb, strokeA, fillA, colorA, dark, height, dark ? 0.45 : 0.24);
        bool hasB = seriesB is { Count: > 0 };
        if (hasB)
        {
            AppendAreaGradients(sb, strokeB, fillB, colorB ?? "#f59e0b", dark, height, dark ? 0.34 : 0.2);
        }

        sb.Append("</defs>");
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
                AppendSeries(sb, seriesB, start, end, 2, 2, width, height, colorB ?? "#f59e0b", fill: true, strokeWidth: 1.5f, max: safeMax, strokePaint: strokeB, fillPaint: fillB);
            }

            AppendSeries(sb, seriesA, start, end, 2, 2, width, height, colorA, fill: true, strokeWidth: 1.8f, max: safeMax, strokePaint: strokeA, fillPaint: fillA);
        }

        AppendSvgFooter(sb);
        return new Svg(SvgDocument.Parse(sb.ToString(), null))
        {
            Class = "wt-mini-chart-svg",
            Style = "width:100%;height:100%;display:block;",
            Role = Role.None,
        };
    }

    public static Node Area(
        IReadOnlyList<double?> seriesA,
        IReadOnlyList<double?>? seriesB,
        double max,
        string colorA,
        string? colorB,
        float width = 620,
        float height = 180,
        bool dark = false)
    {
        int id = Interlocked.Increment(ref s_areaChartId);
        string strokeA = "wtAreaStrokeA" + id.ToString(CultureInfo.InvariantCulture);
        string fillA = "wtAreaFillA" + id.ToString(CultureInfo.InvariantCulture);
        string strokeB = "wtAreaStrokeB" + id.ToString(CultureInfo.InvariantCulture);
        string fillB = "wtAreaFillB" + id.ToString(CultureInfo.InvariantCulture);
        var sb = new StringBuilder(3072);
        AppendSvgHeader(sb, width, height);
        sb.Append("<defs>");
        AppendAreaGradients(sb, strokeA, fillA, colorA, dark, height);
        bool hasB = seriesB is { Count: > 0 };
        if (hasB)
        {
            AppendAreaGradients(sb, strokeB, fillB, colorB ?? "#f59e0b", dark, height);
        }

        sb.Append("</defs>");

        // Horizontal guides only: keeps the trend readable while removing vertical line clutter.
        string gridColor = dark ? "#8c8c94" : "#94a3b8";
        for (int i = 1; i <= 3; i++)
        {
            double y = height * i / 4d;
            sb.Append("<line x1=\"0\" y1=\"").Append(F(y)).Append("\" x2=\"").Append(F(width)).Append("\" y2=\"").Append(F(y))
                .Append("\" stroke=\"").Append(gridColor).Append("\" stroke-opacity=\"").Append(dark ? "0.14" : "0.12")
                .Append("\" stroke-width=\"1\" vector-effect=\"non-scaling-stroke\"/>");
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
            if (hasB)
            {
                AppendSeries(sb, seriesB!, start, end, 0, 2, width, height, colorB ?? "#f59e0b", fill: true, strokeWidth: 1.8f, max: safeMax, strokePaint: strokeB, fillPaint: fillB);
            }

            AppendSeries(sb, seriesA, start, end, 0, 2, width, height, colorA, fill: true, strokeWidth: 2.2f, max: safeMax, strokePaint: strokeA, fillPaint: fillA);
        }

        AppendSvgFooter(sb);
        return new Svg(SvgDocument.Parse(sb.ToString(), null))
        {
            Class = "wt-chart-svg",
            Style = "width:100%;height:100%;display:block;",
            Role = Role.None,
        };
    }

    private static void AppendAreaGradients(StringBuilder sb, string strokeId, string fillId, string color, bool dark, float height, double? darkFillTop = null)
    {
        (string top, string mid, string bottom) = AreaGradientColors(color, dark);
        sb.Append("<linearGradient id=\"").Append(strokeId).Append("\" gradientUnits=\"userSpaceOnUse\" x1=\"0\" y1=\"")
            .Append(F(height)).Append("\" x2=\"0\" y2=\"0\">")
            .Append("<stop offset=\"0\" stop-color=\"").Append(bottom).Append("\"/>")
            .Append("<stop offset=\"0.28\" stop-color=\"").Append(mid).Append("\"/>")
            .Append("<stop offset=\"0.72\" stop-color=\"").Append(top).Append("\"/>")
            .Append("<stop offset=\"1\" stop-color=\"").Append(top).Append("\"/>")
            .Append("</linearGradient>");
        string midOpacity = dark ? "0.14" : "0.06";
        string highOpacity = dark ? "0.32" : "0.18";
        string topOpacity = dark ? "0.38" : "0.22";
        if (darkFillTop is { } boost)
        {
            double scale = boost / 0.38;
            midOpacity = (0.14 * scale).ToString("0.##", CultureInfo.InvariantCulture);
            highOpacity = (0.32 * scale).ToString("0.##", CultureInfo.InvariantCulture);
            topOpacity = boost.ToString("0.##", CultureInfo.InvariantCulture);
        }

        sb.Append("<linearGradient id=\"").Append(fillId).Append("\" gradientUnits=\"userSpaceOnUse\" x1=\"0\" y1=\"")
            .Append(F(height)).Append("\" x2=\"0\" y2=\"0\">")
            .Append("<stop offset=\"0\" stop-color=\"").Append(bottom).Append("\" stop-opacity=\"0.015\"/>")
            .Append("<stop offset=\"0.3\" stop-color=\"").Append(mid).Append("\" stop-opacity=\"").Append(midOpacity).Append("\"/>")
            .Append("<stop offset=\"0.75\" stop-color=\"").Append(top).Append("\" stop-opacity=\"").Append(highOpacity).Append("\"/>")
            .Append("<stop offset=\"1\" stop-color=\"").Append(top).Append("\" stop-opacity=\"").Append(topOpacity).Append("\"/>")
            .Append("</linearGradient>");
    }

    private static (string Top, string Mid, string Bottom) AreaGradientColors(string color, bool dark)
    {
        if (!TryParseHexColor(color, out int r, out int g, out int b))
        {
            r = 59;
            g = 130;
            b = 246;
        }

        if (dark)
        {
            return (
                MixColor(r, g, b, 255, 255, 255, 0.64),
                MixColor(r, g, b, 255, 255, 255, 0.34),
                ToHex(r, g, b));
        }

        return (
            MixColor(r, g, b, 0, 0, 0, 0.22),
            MixColor(r, g, b, 255, 255, 255, 0.03),
            MixColor(r, g, b, 255, 255, 255, 0.12));
    }

    private static bool TryParseHexColor(string value, out int r, out int g, out int b)
    {
        r = 0;
        g = 0;
        b = 0;
        if (value.Length != 7 || value[0] != '#')
        {
            return false;
        }

        return int.TryParse(value.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r)
            && int.TryParse(value.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g)
            && int.TryParse(value.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b);
    }

    private static string MixColor(int r, int g, int b, int tr, int tg, int tb, double amount)
    {
        int mr = (int)Math.Round(r + ((tr - r) * amount));
        int mg = (int)Math.Round(g + ((tg - g) * amount));
        int mb = (int)Math.Round(b + ((tb - b) * amount));
        return ToHex(Math.Clamp(mr, 0, 255), Math.Clamp(mg, 0, 255), Math.Clamp(mb, 0, 255));
    }

    private static string ToHex(int r, int g, int b) =>
        string.Create(CultureInfo.InvariantCulture, $"#{r:X2}{g:X2}{b:X2}");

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
        double max = 0,
        string? strokePaint = null,
        string? fillPaint = null)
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
                FlushSegment(sb, points, color, fill, strokeWidth, padY + plotH, strokePaint, fillPaint);
                points.Clear();
            }
            else
            {
                double clamped = Math.Clamp(value.Value / max, 0, 1);
                points.Add((x, padY + plotH - clamped * plotH));
            }

            index++;
        }

        FlushSegment(sb, points, color, fill, strokeWidth, padY + plotH, strokePaint, fillPaint);

        // Draw the latest value point as a subtle marker.
        for (int i = end - 1; i >= start; i--)
        {
            if (series[i] is { } last && !double.IsNaN(last))
            {
                double clamped = Math.Clamp(last / max, 0, 1);
                double y = padY + plotH - clamped * plotH;
                sb.Append("<circle cx=\"").Append(F(lastX)).Append("\" cy=\"").Append(F(y)).Append("\" r=\"4\" fill=\"").Append(color).Append("\" fill-opacity=\"0.18\"/>");
                sb.Append("<circle cx=\"").Append(F(lastX)).Append("\" cy=\"").Append(F(y)).Append("\" r=\"2\" fill=\"").Append(color).Append("\"/>");
                break;
            }
        }
    }

    private static void FlushSegment(
        StringBuilder sb,
        List<(double X, double Y)> points,
        string color,
        bool fill,
        float strokeWidth,
        double bottom,
        string? strokePaint = null,
        string? fillPaint = null)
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

            if (fillPaint is not null)
            {
                sb.Append(' ').Append(F(points[^1].X)).Append(',').Append(F(bottom)).Append("\" fill=\"url(#").Append(fillPaint).Append(")\"/>");
            }
            else
            {
                sb.Append(' ').Append(F(points[^1].X)).Append(',').Append(F(bottom)).Append("\" fill=\"").Append(color).Append("\" fill-opacity=\"0.15\"/>");
            }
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

        sb.Append("\" fill=\"none\" stroke=\"").Append(strokePaint is not null ? "url(#" + strokePaint + ")" : color).Append("\" stroke-width=\"").Append(F(strokeWidth))
            .Append("\" stroke-linejoin=\"round\" stroke-linecap=\"round\" vector-effect=\"non-scaling-stroke\"/>");
    }

    private static string F(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
