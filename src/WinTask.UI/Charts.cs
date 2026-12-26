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

    internal readonly record struct EndpointMarkerStyle(
        float OuterRadius,
        float InnerRadius,
        double HaloOpacity,
        string CoreColor);

    internal static EndpointMarkerStyle EndpointStyleForRatio(double ratio, string color)
    {
        double clamped = double.IsNaN(ratio) ? 0 : Math.Clamp(ratio, 0, 1);
        float outerRadius = 2.25f + (1.15f * (float)clamped);
        float innerRadius = 1.75f + (0.65f * (float)clamped);
        double haloOpacity = 0.15 + (0.20 * clamped);
        return new EndpointMarkerStyle(
            outerRadius,
            innerRadius,
            haloOpacity,
            DarkenColor(color, 0.02 + (0.14 * clamped)));
    }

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
            AppendSeries(sb, series, start, count, 1.5f, 3.4f, width, height, color, fill: true, strokeWidth: 1.7f, rightPad: 4.8f);
        }

        AppendSvgFooter(sb);
        return new Svg(SvgDocument.Parse(sb.ToString(), null))
        {
            Class = string.IsNullOrEmpty(extraClass) ? "wt-spark-svg" : "wt-spark-svg " + extraClass,
            Style = "width:100%;height:100%;display:block;",
            Role = Role.None,
        };
    }

    private readonly record struct HollowDigit(float FirstX, float FirstY, string Path);

    private const float CoreIndexCellWidth = 40f;
    private const float CoreIndexAdvance = 44f;
    private const float CoreIndexHeight = 58f;

    // Segoe UI Bold digit outlines extracted as relative path commands (numerals stay hollow at any scale).
    private static readonly HollowDigit[] s_hollowDigits =
    [
        new(19.69f, 0.19f, "q-19.69 0 -19.69 27.65 q0 14.35 5.33 21.87 q5.33 7.52 15.44 7.52 q19.23 0 19.23 -28.12 q0 -14 -5.25 -21.46 q-5.25 -7.46 -15.06 -7.46 zm0.54 47.77 q-7.88 0 -7.88 -19.81 q0 -18.65 7.73 -18.65 q7.54 0 7.54 19.23 q0 19.23 -7.38 19.23 z"), // 0
        new(31.92f, 57.54f, "l0 -56.38 l-12.12 0 l0 42.69 q-1 -0.88 -2.37 -1.67 q-1.37 -0.79 -2.9 -1.42 q-1.54 -0.63 -3.19 -1.08 q-1.65 -0.44 -3.27 -0.63 l0 10.23 q4.73 1.38 8.92 3.54 q4.19 2.15 7.58 4.73 l7.35 0 z"), // 1
        new(14.92f, 11.23f, "l23.38 0 l0 -10.08 l-36.69 0 l0 4.15 q0 4.23 1.42 7.6 q1.42 3.37 3.58 6.04 q2.15 2.67 4.71 4.73 q2.56 2.06 4.87 3.71 q2.42 1.73 4.25 3.31 q1.83 1.58 3.08 3.13 q1.25 1.56 1.87 3.15 q0.62 1.6 0.62 3.4 q0 3.54 -2 5.35 q-2 1.81 -6.12 1.81 q-7.12 0 -13.62 -5.65 l0 10.69 q7.19 4.65 16.23 4.65 q4.19 0 7.52 -1.1 q3.33 -1.1 5.63 -3.13 q2.31 -2.04 3.52 -4.94 q1.21 -2.9 1.21 -6.48 q0 -3.81 -1.17 -6.77 q-1.17 -2.96 -3.12 -5.38 q-1.94 -2.42 -4.48 -4.44 q-2.54 -2.02 -5.27 -3.9 q-1.85 -1.31 -3.56 -2.6 q-1.71 -1.29 -3.02 -2.54 q-1.31 -1.25 -2.08 -2.44 q-0.77 -1.19 -0.77 -2.27 z"), // 2
        new(2.42f, 2.96f, "l0 10.58 q5.54 -4.04 12.92 -4.04 q4.65 0 7.25 2 q2.6 2 2.6 5.58 q0 3.69 -3.21 5.69 q-3.21 2 -8.83 2 l-5.12 0 l0 9.31 l4.73 0 q10.77 0 10.77 7.15 q0 6.73 -8.27 6.73 q-5.54 0 -10.77 -3.58 l0 9.92 q5.81 2.92 13.54 2.92 q8.46 0 13.17 -3.81 q4.71 -3.81 4.71 -9.88 q0 -10.81 -10.96 -13.54 l0 -0.19 q5.85 -0.73 9.23 -4.25 q3.38 -3.52 3.38 -8.63 q0 -7.73 -5.65 -12.23 q-5.65 -4.5 -15.62 -4.5 q-8.54 0 -13.88 2.77 z"), // 3
        new(34.25f, 56.31f, "l0 -34.77 l6.62 0 l0 -9.08 l-6.62 0 l0 -11.31 l-11.08 0 l0 11.31 l-24.04 0 l0 9.5 q3.19 3.58 6.62 7.83 q3.42 4.25 6.62 8.75 q3.19 4.5 5.94 9.06 q2.75 4.56 4.67 8.71 l11.27 0 zm-24.23 -34.77 l13.15 0 l0 19.27 q-1.35 -2.5 -2.92 -5.06 q-1.58 -2.56 -3.31 -5.04 q-1.73 -2.48 -3.5 -4.81 q-1.77 -2.33 -3.42 -4.37 z"), // 4
        new(2.67f, 2.58f, "l0 10.38 q5.65 -3.46 12.04 -3.46 q4.81 0 7.52 2.29 q2.71 2.29 2.71 6.21 q0 8.19 -11.58 8.19 q-4.27 0 -9.85 -0.65 l2.08 30.77 l29.19 0 l0 -9.92 l-19.92 0 l-0.77 -11.04 q2.96 0.23 5.12 0.23 q8.5 0 13.31 -4.46 q4.81 -4.46 4.81 -12 q0 -8.35 -5.73 -13.63 q-5.73 -5.29 -15.54 -5.29 q-7.96 0 -13.38 2.38 z"), // 5
        new(39.42f, 19.5f, "q0 -4.08 -1.42 -7.62 q-1.42 -3.54 -3.96 -6.13 q-2.54 -2.6 -6.04 -4.08 q-3.5 -1.48 -7.65 -1.48 q-4.65 0 -8.33 1.73 q-3.67 1.73 -6.21 5.02 q-2.54 3.29 -3.88 8.06 q-1.35 4.77 -1.35 10.81 q0 7.12 1.75 12.9 q1.75 5.79 5 9.9 q3.25 4.12 7.87 6.37 q4.62 2.25 10.38 2.25 q6.38 0 9.92 -1.5 l0 -10.15 q-4.19 2.38 -9.15 2.38 q-3.08 0 -5.58 -1.19 q-2.5 -1.19 -4.29 -3.38 q-1.79 -2.19 -2.81 -5.29 q-1.02 -3.1 -1.1 -6.9 l0.23 0 q3.92 5.42 11.58 5.42 q3.42 0 6.19 -1.23 q2.77 -1.23 4.73 -3.48 q1.96 -2.25 3.04 -5.4 q1.08 -3.15 1.08 -7 zm-11.88 -0.77 q0 8.88 -7.27 8.88 q-1.65 0 -3 -0.62 q-1.35 -0.62 -2.31 -1.73 q-0.96 -1.12 -1.48 -2.63 q-0.52 -1.52 -0.52 -3.37 q0 -2.04 0.54 -3.81 q0.54 -1.77 1.52 -3.1 q0.98 -1.33 2.33 -2.1 q1.35 -0.77 3 -0.77 q1.65 0 2.98 0.67 q1.33 0.67 2.27 1.88 q0.94 1.21 1.44 2.92 q0.5 1.71 0.5 3.75 z"), // 6
        new(39.19f, 49.31f, "q-3.69 -6.65 -6.62 -12.48 q-2.92 -5.83 -5.15 -11.5 q-2.23 -5.67 -3.81 -11.54 q-1.58 -5.87 -2.58 -12.63 l-12.69 0 q1.08 6.42 2.85 12.38 q1.77 5.96 4.1 11.56 q2.33 5.6 5.15 10.9 q2.83 5.31 5.98 10.38 l-25.62 0 l0 9.92 l38.38 0 l0 -7 z"), // 7
        new(0.42f, 16f, "q0 2.31 0.67 4.44 q0.67 2.13 2.02 3.96 q1.35 1.83 3.37 3.27 q2.02 1.44 4.75 2.37 q-4.19 2.08 -6.5 5.33 q-2.31 3.25 -2.31 7.21 q0 3.15 1.33 5.85 q1.33 2.69 3.67 4.65 q2.35 1.96 5.6 3.06 q3.25 1.1 7.1 1.1 q3.92 0 7.19 -1.1 q3.27 -1.1 5.63 -3.04 q2.37 -1.94 3.67 -4.6 q1.31 -2.65 1.31 -5.77 q0 -3.92 -2.46 -7.13 q-2.46 -3.21 -6.81 -5.29 q2.69 -0.92 4.73 -2.37 q2.04 -1.44 3.42 -3.29 q1.38 -1.85 2.08 -4.02 q0.69 -2.17 0.69 -4.52 q0 -3.54 -1.42 -6.44 q-1.42 -2.9 -4.02 -5 q-2.6 -2.1 -6.19 -3.25 q-3.6 -1.15 -7.94 -1.15 q-4.27 0 -7.87 1.13 q-3.6 1.13 -6.19 3.21 q-2.6 2.08 -4.06 4.98 q-1.46 2.9 -1.46 6.4 zm11.5 1.04 q0 -1.88 0.58 -3.38 q0.58 -1.5 1.65 -2.54 q1.08 -1.04 2.56 -1.6 q1.48 -0.56 3.33 -0.56 q1.77 0 3.25 0.58 q1.48 0.58 2.56 1.62 q1.08 1.04 1.69 2.54 q0.62 1.5 0.62 3.35 q0 1.65 -0.58 3.15 q-0.58 1.5 -1.65 2.6 q-1.08 1.1 -2.56 1.75 q-1.48 0.65 -3.33 0.65 q-1.73 0 -3.23 -0.6 q-1.5 -0.6 -2.58 -1.69 q-1.08 -1.1 -1.69 -2.6 q-0.62 -1.5 -0.62 -3.27 zm1.69 24.42 q0 -1.46 0.52 -2.75 q0.52 -1.29 1.4 -2.23 q0.88 -0.94 2.1 -1.48 q1.21 -0.54 2.56 -0.54 q1.38 0 2.58 0.54 q1.19 0.54 2.1 1.5 q0.9 0.96 1.42 2.23 q0.52 1.27 0.52 2.73 q0 1.5 -0.5 2.79 q-0.5 1.29 -1.4 2.23 q-0.9 0.94 -2.12 1.48 q-1.21 0.54 -2.6 0.54 q-1.46 0 -2.67 -0.56 q-1.21 -0.56 -2.08 -1.5 q-0.87 -0.94 -1.35 -2.23 q-0.48 -1.29 -0.48 -2.75 z"), // 8
        new(39.4f, 31.38f, "q0 -7.35 -1.62 -13.13 q-1.62 -5.79 -4.71 -9.79 q-3.1 -4 -7.56 -6.13 q-4.46 -2.13 -10.12 -2.13 q-6.77 0 -11.65 2.15 l0 10 q4.35 -2.85 10.46 -2.85 q6.27 0 9.81 4.27 q3.54 4.27 3.58 12.35 l-0.23 0.08 q-3.65 -5.42 -11.12 -5.42 q-3.38 0 -6.25 1.27 q-2.87 1.27 -4.96 3.52 q-2.1 2.25 -3.27 5.37 q-1.17 3.12 -1.17 6.85 q0 4.35 1.42 7.92 q1.42 3.58 3.98 6.15 q2.56 2.58 6.13 3.98 q3.58 1.4 7.92 1.4 q4.5 0 8.08 -1.75 q3.58 -1.75 6.1 -5.06 q2.52 -3.31 3.85 -8.12 q1.33 -4.81 1.33 -10.92 zm-12.27 6.46 q0 2.12 -0.54 3.98 q-0.54 1.87 -1.5 3.21 q-0.96 1.35 -2.35 2.13 q-1.38 0.79 -3.04 0.79 q-1.58 0 -2.9 -0.69 q-1.33 -0.69 -2.29 -1.9 q-0.96 -1.21 -1.5 -2.9 q-0.54 -1.69 -0.54 -3.65 q0 -2.15 0.54 -3.83 q0.54 -1.67 1.52 -2.83 q0.98 -1.15 2.37 -1.75 q1.38 -0.6 3.08 -0.6 q1.62 0 2.92 0.63 q1.31 0.63 2.25 1.71 q0.94 1.08 1.46 2.54 q0.52 1.46 0.52 3.15 z"), // 9
    ];

    /// <summary>
    /// Hollow outlined logical-processor index. Segoe UI Bold digit contours are stroked only (no fill)
    /// and scale with the hosting chart tile; color comes from CSS currentColor.
    /// </summary>
    public static Svg CoreIndex(string text)
    {
        var svg = new Svg(SvgDocument.Parse(CoreIndexMarkup(text), null))
        {
            Class = "wt-core-index-svg",
            Role = Role.None,
        };
        svg.Attributes["aria-hidden"] = "true";
        return svg;
    }

    internal static string CoreIndexMarkup(string text)
    {
        int count = text.Length;
        float width = count <= 1 ? CoreIndexCellWidth : ((count - 1) * CoreIndexAdvance) + CoreIndexCellWidth;
        var sb = new StringBuilder(1024);
        sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 ").Append(F(width)).Append(' ').Append(F(CoreIndexHeight))
            .Append("\" preserveAspectRatio=\"xMidYMid meet\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"3.2\" stroke-linejoin=\"round\">");
        for (int i = 0; i < count; i++)
        {
            char ch = text[i];
            if (ch is < '0' or > '9')
            {
                continue;
            }

            HollowDigit digit = s_hollowDigits[ch - '0'];
            float penX = i * CoreIndexAdvance;
            sb.Append("<path transform=\"translate(").Append(F(penX)).Append(' ').Append(F(CoreIndexHeight))
                .Append(") scale(1 -1)\" d=\"M").Append(F(digit.FirstX)).Append(' ').Append(F(digit.FirstY)).Append(' ').Append(digit.Path).Append("\"/>");
        }

        return sb.Append("</svg>").ToString();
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
        string markup = MiniChartMarkup(seriesA, seriesB, max, colorA, colorB, width, height, dark);
        return new Svg(SvgDocument.Parse(markup, null))
        {
            Class = "wt-mini-chart-svg",
            Style = "width:100%;height:100%;display:block;",
            Role = Role.None,
        };
    }

    internal static string MiniChartMarkup(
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
                string bColor = colorB ?? "#f59e0b";
                EndpointMarkerStyle? styleB = ValueEndpointStyle(seriesB, start, end, safeMax, bColor);
                if (styleB is { } markerB)
                {
                    AppendSeries(sb, seriesB, start, end, 0f, 3.4f, width, height, bColor, fill: true, strokeWidth: 1.5f, max: safeMax, strokePaint: strokeB, fillPaint: fillB, rightPad: markerB.OuterRadius, endpointStyle: markerB);
                }
            }

            EndpointMarkerStyle? styleA = ValueEndpointStyle(seriesA, start, end, safeMax, colorA);
            AppendSeries(sb, seriesA, start, end, 0f, 3.4f, width, height, colorA, fill: true, strokeWidth: 1.8f, max: safeMax, strokePaint: strokeA, fillPaint: fillA, rightPad: styleA?.OuterRadius ?? 0f, endpointStyle: styleA);
        }

        AppendSvgFooter(sb);
        return sb.ToString();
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
                AppendSeries(sb, seriesB!, start, end, 0, 3.4f, width, height, colorB ?? "#f59e0b", fill: true, strokeWidth: 1.8f, max: safeMax, strokePaint: strokeB, fillPaint: fillB, rightPad: 4.8f);
            }

            AppendSeries(sb, seriesA, start, end, 0, 3.4f, width, height, colorA, fill: true, strokeWidth: 2.2f, max: safeMax, strokePaint: strokeA, fillPaint: fillA, rightPad: 4.8f);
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
        string? fillPaint = null,
        float? rightPad = null,
        EndpointMarkerStyle? endpointStyle = null)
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

        double plotW = Math.Max(1d, width - padX - (rightPad ?? padX));
        double plotH = Math.Max(1d, height - padY * 2);
        double baseline = padY + plotH;
        var points = new List<(double X, double Y)>(count);
        int index = 0;
        int lastValid = -1;
        double lastValidX = padX;
        double lastValidY = padY;
        for (int i = start; i < end; i++)
        {
            double? value = series[i];
            double x = padX + (count <= 1 ? plotW : plotW * index / (count - 1d));
            if (value is null || double.IsNaN(value.Value) || double.IsInfinity(value.Value))
            {
                FlushSegment(sb, points, color, fill, strokeWidth, baseline, strokePaint, fillPaint);
                points.Clear();
            }
            else
            {
                double clamped = Math.Clamp(value.Value / max, 0, 1);
                double y = padY + plotH - (clamped * plotH);
                points.Add((x, y));
                lastValid = i;
                lastValidX = x;
                lastValidY = y;
            }

            index++;
        }

        FlushSegment(sb, points, color, fill, strokeWidth, baseline, strokePaint, fillPaint);

        // Draw the latest value point as a dynamic marker: sidebar mini charts pass a value-scaled
        // style, while main charts and sparklines use the growth-scaled style. Anchor it to the last
        // actual sample so trailing missing samples never pull the marker away from the plotted line.
        if (lastValid >= 0)
        {
            if (endpointStyle is { } style)
            {
                // The series plot width already reserves the endpoint radius, so the line ends at the
                // marker center and both reach the right edge together without a separate clamp offset.
                AppendEndpointMarker(sb, lastValidX, lastValidY, color, style.OuterRadius, style.InnerRadius, style.HaloOpacity, style.CoreColor);
            }
            else
            {
                double growth = EndpointGrowth(series, start, end);
                float outerRadius = 2.4f + (0.9f * (float)growth);
                float innerRadius = 1.6f + (0.55f * (float)growth);
                double markerX = Math.Clamp(lastValidX, outerRadius, Math.Max(outerRadius, width - outerRadius));
                double markerY = Math.Clamp(lastValidY, outerRadius, Math.Max(outerRadius, height - outerRadius));
                double glowOpacity = 0.14 + (0.18 * growth);
                string coreColor = DarkenColor(color, growth * 0.10);
                AppendEndpointMarker(sb, markerX, markerY, color, outerRadius, innerRadius, glowOpacity, coreColor);
            }
        }
    }

    private static void AppendEndpointMarker(
        StringBuilder sb,
        double x,
        double y,
        string color,
        float outerRadius,
        float innerRadius,
        double haloOpacity,
        string coreColor)
    {
        sb.Append("<circle cx=\"").Append(F(x)).Append("\" cy=\"").Append(F(y)).Append("\" r=\"").Append(F(outerRadius)).Append("\" fill=\"").Append(color).Append("\" fill-opacity=\"").Append(F(haloOpacity)).Append("\"/>");
        sb.Append("<circle cx=\"").Append(F(x)).Append("\" cy=\"").Append(F(y)).Append("\" r=\"").Append(F(innerRadius)).Append("\" fill=\"").Append(coreColor).Append("\"/>");
    }

    private static EndpointMarkerStyle? ValueEndpointStyle(
        IReadOnlyList<double?> series,
        int start,
        int end,
        double max,
        string color)
    {
        for (int i = end - 1; i >= start; i--)
        {
            if (series[i] is { } value && !double.IsNaN(value) && !double.IsInfinity(value))
            {
                return EndpointStyleForRatio(max > 0 ? value / max : 0, color);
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

        // Normalize the latest rise against the fastest rise in the visible window so the
        // endpoint responds to momentum consistently across metrics and units.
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

    private static string DarkenColor(string color, double amount)
    {
        if (amount <= 0 || color.Length != 7 || color[0] != '#')
        {
            return color;
        }

        if (!byte.TryParse(color.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r)
            || !byte.TryParse(color.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g)
            || !byte.TryParse(color.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
        {
            return color;
        }

        double factor = 1d - Math.Clamp(amount, 0, 0.35);
        return ToHex((int)Math.Round(r * factor), (int)Math.Round(g * factor), (int)Math.Round(b * factor));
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
