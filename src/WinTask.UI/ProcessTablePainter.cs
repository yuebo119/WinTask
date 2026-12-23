using System;
using System.Collections.Generic;
using System.Globalization;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Graphics.Text;
using AwAUI.Text;
using AwAUI.UI;
using WinTask.Domain;
using WinTask.Engine;

namespace WinTask.UI;

internal sealed record ProcessTableColumnsLayout(
    ProcessColumnKey[] Columns,
    double[] Widths,
    double NameWidth,
    double TotalWidth,
    string Tracks);

internal static class ProcessTableLayout
{
    public static ProcessTableColumnsLayout Compute(
        IReadOnlyList<ProcessColumnKey> columns,
        IReadOnlyDictionary<ProcessColumnKey, double>? preferred,
        double viewportWidth,
        ProcessColumnKey? dragKey = null,
        double dragWidth = 0)
    {
        if (dragKey is { } dragging && dragWidth > 0 && columns.Count > 0 && viewportWidth > 1)
        {
            ProcessTableColumnsLayout baseline = Compute(columns, preferred, viewportWidth, null, 0);
            return ApplyDrag(columns, baseline, viewportWidth, dragging, dragWidth);
        }

        int count = columns.Count;
        var keys = new ProcessColumnKey[count];
        var pref = new double[count];
        var min = new double[count];
        var eff = new double[count];
        int nameIndex = -1;
        double fixedPrefSum = 0;
        double fixedMinSum = 0;
        for (int i = 0; i < count; i++)
        {
            ProcessColumnKey key = columns[i];
            keys[i] = key;
            if (key == ProcessColumnKey.Name)
            {
                nameIndex = i;
                min[i] = ProcessColumnLayout.MinNameWidth;
                continue;
            }

            double width = preferred is not null && preferred.TryGetValue(key, out double custom)
                ? ProcessColumnLayout.ClampWidth(key, custom)
                : ProcessColumnLayout.DefaultWidth(key);
            pref[i] = width;
            min[i] = ProcessColumnLayout.MinWidth(key);
            fixedPrefSum += width;
            fixedMinSum += min[i];
        }

        double viewport = Math.Max(1d, viewportWidth);
        if (nameIndex >= 0)
        {
            double available = Math.Max(0d, viewport - min[nameIndex]);
            if (fixedPrefSum <= available)
            {
                for (int i = 0; i < count; i++)
                {
                    if (i != nameIndex)
                    {
                        eff[i] = pref[i];
                    }
                }
            }
            else if (available >= fixedMinSum && fixedPrefSum > fixedMinSum)
            {
                double factor = (available - fixedMinSum) / (fixedPrefSum - fixedMinSum);
                for (int i = 0; i < count; i++)
                {
                    if (i != nameIndex)
                    {
                        eff[i] = min[i] + ((pref[i] - min[i]) * factor);
                    }
                }
            }
            else if (fixedMinSum > 0)
            {
                double factor = available / fixedMinSum;
                for (int i = 0; i < count; i++)
                {
                    if (i != nameIndex)
                    {
                        eff[i] = min[i] * factor;
                    }
                }
            }

            double fixedSum = 0;
            for (int i = 0; i < count; i++)
            {
                if (i != nameIndex)
                {
                    fixedSum += eff[i];
                }
            }

            double nameWidth = Math.Max(min[nameIndex], viewport - fixedSum);
            if (nameWidth > viewport)
            {
                nameWidth = viewport;
            }

            eff[nameIndex] = nameWidth;
        }
        else
        {
            if (fixedPrefSum <= viewport)
            {
                Array.Copy(pref, eff, count);
            }
            else if (viewport >= fixedMinSum && fixedPrefSum > fixedMinSum)
            {
                double factor = (viewport - fixedMinSum) / (fixedPrefSum - fixedMinSum);
                for (int i = 0; i < count; i++)
                {
                    eff[i] = min[i] + ((pref[i] - min[i]) * factor);
                }
            }
            else if (fixedMinSum > 0)
            {
                double factor = viewport / fixedMinSum;
                for (int i = 0; i < count; i++)
                {
                    eff[i] = min[i] * factor;
                }
            }
        }

        return BuildLayout(keys, eff);
    }

    private static ProcessTableColumnsLayout ApplyDrag(
        IReadOnlyList<ProcessColumnKey> columns,
        ProcessTableColumnsLayout baseline,
        double viewportWidth,
        ProcessColumnKey dragKey,
        double dragWidth)
    {
        int count = columns.Count;
        var keys = new ProcessColumnKey[count];
        var current = new double[count];
        var min = new double[count];
        var max = new double[count];
        var eff = new double[count];
        int dragIndex = -1;
        int nameIndex = -1;
        for (int i = 0; i < count; i++)
        {
            ProcessColumnKey key = columns[i];
            keys[i] = key;
            current[i] = i < baseline.Widths.Length ? baseline.Widths[i] : ProcessColumnLayout.DefaultWidth(key);
            eff[i] = current[i];
            if (key == ProcessColumnKey.Name)
            {
                nameIndex = i;
                min[i] = ProcessColumnLayout.MinNameWidth;
                max[i] = double.PositiveInfinity;
            }
            else
            {
                min[i] = ProcessColumnLayout.MinWidth(key);
                max[i] = ProcessColumnLayout.MaxWidth(key);
            }

            if (key == dragKey)
            {
                dragIndex = i;
            }
        }

        if (dragIndex < 0)
        {
            return baseline;
        }

        double viewport = Math.Max(1d, viewportWidth);
        if (dragIndex == nameIndex)
        {
            double otherMin = 0d;
            for (int i = 0; i < count; i++)
            {
                if (i != nameIndex)
                {
                    otherMin += min[i];
                }
            }

            double target = Math.Clamp(dragWidth, min[nameIndex], Math.Max(min[nameIndex], viewport - otherMin));
            eff[nameIndex] = target;
            DistributeOthers(eff, current, min, max, nameIndex, viewport - target);
            double otherSum = 0d;
            for (int i = 0; i < count; i++)
            {
                if (i != nameIndex)
                {
                    otherSum += eff[i];
                }
            }

            eff[nameIndex] = Math.Clamp(viewport - otherSum, min[nameIndex], viewport);
            return BuildLayout(keys, eff);
        }

        double minName = nameIndex >= 0 ? min[nameIndex] : 0d;
        double otherFixedMin = 0d;
        for (int i = 0; i < count; i++)
        {
            if (i != nameIndex && i != dragIndex)
            {
                otherFixedMin += min[i];
            }
        }

        double maxAvailable = Math.Max(min[dragIndex], viewport - minName - otherFixedMin);
        double targetWidth = Math.Clamp(dragWidth, min[dragIndex], Math.Max(min[dragIndex], Math.Min(max[dragIndex], maxAvailable)));
        eff[dragIndex] = targetWidth;
        double remaining = viewport - targetWidth;
        double currentOthers = 0d;
        for (int i = 0; i < count; i++)
        {
            if (i != dragIndex)
            {
                currentOthers += current[i];
            }
        }

        if (nameIndex >= 0)
        {
            double nameBase = current[nameIndex];
            if (remaining < currentOthers)
            {
                double deficit = currentOthers - remaining;
                double shrinkName = Math.Min(deficit, Math.Max(0d, nameBase - min[nameIndex]));
                eff[nameIndex] = nameBase - shrinkName;
                deficit -= shrinkName;
                if (deficit > 0.001d)
                {
                    ShrinkFixed(eff, current, min, deficit, nameIndex, dragIndex);
                }
            }
            else if (remaining > currentOthers)
            {
                eff[nameIndex] = nameBase + (remaining - currentOthers);
            }
        }
        else
        {
            DistributeOthers(eff, current, min, max, dragIndex, remaining);
        }

        return BuildLayout(keys, eff);
    }

    private static void ShrinkFixed(
        double[] eff,
        double[] current,
        double[] min,
        double deficit,
        int nameIndex,
        int dragIndex)
    {
        double reducible = 0d;
        for (int i = 0; i < eff.Length; i++)
        {
            if (i != nameIndex && i != dragIndex)
            {
                reducible += Math.Max(0d, current[i] - min[i]);
            }
        }

        double factor = reducible > 0d ? Math.Clamp(1d - (deficit / reducible), 0d, 1d) : 1d;
        for (int i = 0; i < eff.Length; i++)
        {
            if (i != nameIndex && i != dragIndex)
            {
                eff[i] = min[i] + (Math.Max(0d, current[i] - min[i]) * factor);
            }
        }
    }

    private static void DistributeOthers(
        double[] eff,
        double[] current,
        double[] min,
        double[] max,
        int excludedIndex,
        double budget)
    {
        double currentSum = 0d;
        double minSum = 0d;
        double maxSum = 0d;
        for (int i = 0; i < eff.Length; i++)
        {
            if (i == excludedIndex)
            {
                continue;
            }

            currentSum += current[i];
            minSum += min[i];
            maxSum += double.IsInfinity(max[i]) ? current[i] : max[i];
        }

        if (budget <= minSum)
        {
            double tight = minSum > 0d ? budget / minSum : 0d;
            for (int i = 0; i < eff.Length; i++)
            {
                if (i != excludedIndex)
                {
                    eff[i] = min[i] * tight;
                }
            }

            return;
        }

        if (budget < currentSum && currentSum > minSum)
        {
            double factor = (budget - minSum) / (currentSum - minSum);
            for (int i = 0; i < eff.Length; i++)
            {
                if (i != excludedIndex)
                {
                    eff[i] = min[i] + (Math.Max(0d, current[i] - min[i]) * factor);
                }
            }

            return;
        }

        if (budget > currentSum)
        {
            if (budget >= maxSum)
            {
                for (int i = 0; i < eff.Length; i++)
                {
                    if (i != excludedIndex)
                    {
                        eff[i] = double.IsInfinity(max[i]) ? current[i] : max[i];
                    }
                }

                return;
            }

            double room = maxSum - currentSum;
            double grow = room > 0d ? (budget - currentSum) / room : 0d;
            for (int i = 0; i < eff.Length; i++)
            {
                if (i != excludedIndex)
                {
                    double upper = double.IsInfinity(max[i]) ? current[i] : max[i];
                    eff[i] = current[i] + ((upper - current[i]) * Math.Clamp(grow, 0d, 1d));
                }
            }

            return;
        }

        for (int i = 0; i < eff.Length; i++)
        {
            if (i != excludedIndex)
            {
                eff[i] = current[i];
            }
        }
    }

    private static ProcessTableColumnsLayout BuildLayout(ProcessColumnKey[] keys, double[] eff)
    {
        int count = keys.Length;
        var tracks = new System.Text.StringBuilder(count * 10);
        double total = 0;
        int nameIndex = -1;
        for (int i = 0; i < count; i++)
        {
            if (keys[i] == ProcessColumnKey.Name)
            {
                nameIndex = i;
            }

            if (eff[i] < 0 || double.IsNaN(eff[i]))
            {
                eff[i] = 0;
            }

            if (i > 0)
            {
                tracks.Append(' ');
            }

            tracks.Append(eff[i].ToString("0.##", CultureInfo.InvariantCulture)).Append("px");
            total += eff[i];
        }

        return new ProcessTableColumnsLayout(keys, eff, nameIndex >= 0 ? eff[nameIndex] : 0, total, tracks.ToString());
    }
}

internal sealed record ProcessTablePalette
{
    public AccentColor Accent { get; init; } = AccentColor.System;
    public Color CardBg { get; init; }

    public Color Fg { get; init; }

    public Color Fg2 { get; init; }

    public Color Muted { get; init; }

    public Color MutedFg { get; init; }

    public Color Muted2 { get; init; }

    public Color Border { get; init; }

    public Color BorderSubtle { get; init; }

    public Color Primary { get; init; }

    public Color Hover { get; init; }

    public Color Selected { get; init; }

    public Color GroupBg { get; init; }

    public Color SectionBg { get; init; }

    public Color HeatLowBg { get; init; }

    public Color HeatMidBg { get; init; }

    public Color HeatHighBg { get; init; }

    public Color HeatCriticalBg { get; init; }

    public Color HeatFg { get; init; }

    public Color Success { get; init; }

    public Color SuccessSoft { get; init; }

    public Color SuccessBorder { get; init; }

    public Color Danger { get; init; }

    public Color DangerSoft { get; init; }

    public Color DangerBorder { get; init; }

    public bool HighContrast { get; init; }

    public bool IsDark { get; init; }

    public static ProcessTablePalette Resolve(bool dark, bool highContrast) => Resolve(dark, highContrast, AccentColor.System);

    public static ProcessTablePalette Resolve(bool dark, bool highContrast, AccentColor accent)
    {
        ProcessTablePalette palette = (dark, highContrast) switch
        {
            (false, false) => Light,
            (true, false) => Dark,
            (false, true) => LightHighContrast,
            (true, true) => DarkHighContrast,
        };
        if (highContrast || accent is AccentColor.System or AccentColor.Blue)
        {
            return palette;
        }

        return accent switch
        {
            AccentColor.Indigo => palette with
            {
                Accent = accent,
                Primary = dark ? Color.FromRgb(165, 180, 252) : Color.FromRgb(99, 102, 241),
                Selected = dark ? Color.FromRgb(35, 42, 82) : Color.FromRgb(238, 240, 255),
            },
            AccentColor.Teal => palette with
            {
                Accent = accent,
                Primary = dark ? Color.FromRgb(94, 234, 212) : Color.FromRgb(13, 148, 136),
                Selected = dark ? Color.FromRgb(22, 59, 58) : Color.FromRgb(230, 247, 245),
            },
            AccentColor.Rose => palette with
            {
                Accent = accent,
                Primary = dark ? Color.FromRgb(251, 113, 133) : Color.FromRgb(225, 29, 72),
                Selected = dark ? Color.FromRgb(63, 29, 43) : Color.FromRgb(253, 238, 241),
            },
            _ => palette,
        };
    }

    private static readonly ProcessTablePalette Light = new()
    {
        CardBg = Color.FromRgb(250, 250, 250),
        Fg = Color.FromRgb(27, 28, 34),
        Fg2 = Color.FromRgb(59, 60, 66),
        Muted = Color.FromRgb(238, 238, 239),
        MutedFg = Color.FromRgb(106, 107, 114),
        Muted2 = Color.FromRgb(154, 154, 161),
        Border = Color.FromRgb(220, 220, 222),
        BorderSubtle = Color.FromRgba(0, 0, 0, 14),
        Primary = Color.FromRgb(59, 130, 246),
        Hover = Color.FromRgb(237, 237, 238),
        Selected = Color.FromRgb(237, 242, 251),
        GroupBg = Color.FromRgba(0, 0, 0, 7),
        SectionBg = Color.FromRgb(250, 250, 250),
        HeatLowBg = Color.FromRgba(250, 204, 21, 36),
        HeatMidBg = Color.FromRgba(250, 204, 21, 61),
        HeatHighBg = Color.FromRgba(249, 115, 22, 51),
        HeatCriticalBg = Color.FromRgba(239, 68, 68, 56),
        HeatFg = Color.FromRgb(59, 60, 66),
        Success = Color.FromRgb(22, 163, 74),
        SuccessSoft = Color.FromRgba(22, 163, 74, 26),
        SuccessBorder = Color.FromRgba(22, 163, 74, 56),
        Danger = Color.FromRgb(220, 38, 38),
        DangerSoft = Color.FromRgba(220, 38, 38, 23),
        DangerBorder = Color.FromRgba(220, 38, 38, 56),
    };

    private static readonly ProcessTablePalette Dark = new()
    {
        CardBg = Color.FromRgb(25, 29, 37),
        Fg = Color.FromRgb(243, 245, 249),
        Fg2 = Color.FromRgb(200, 206, 217),
        Muted = Color.FromRgb(21, 25, 32),
        MutedFg = Color.FromRgb(141, 150, 168),
        Muted2 = Color.FromRgb(104, 113, 133),
        Border = Color.FromRgb(44, 50, 62),
        BorderSubtle = Color.FromRgba(255, 255, 255, 15),
        Primary = Color.FromRgb(106, 166, 255),
        Hover = Color.FromRgb(34, 40, 50),
        Selected = Color.FromRgb(30, 48, 79),
        GroupBg = Color.FromRgba(255, 255, 255, 7),
        SectionBg = Color.FromRgb(25, 29, 37),
        HeatLowBg = Color.FromRgba(250, 204, 21, 26),
        HeatMidBg = Color.FromRgba(250, 204, 21, 46),
        HeatHighBg = Color.FromRgba(249, 115, 22, 56),
        HeatCriticalBg = Color.FromRgba(239, 68, 68, 71),
        HeatFg = Color.FromRgb(232, 235, 242),
        Success = Color.FromRgb(92, 214, 141),
        SuccessSoft = Color.FromRgba(92, 214, 141, 31),
        SuccessBorder = Color.FromRgba(92, 214, 141, 61),
        Danger = Color.FromRgb(240, 123, 123),
        DangerSoft = Color.FromRgba(240, 123, 123, 31),
        DangerBorder = Color.FromRgba(240, 123, 123, 61),
        IsDark = true,
    };

    private static readonly ProcessTablePalette LightHighContrast = new()
    {
        CardBg = Light.CardBg,
        Fg = Light.Fg,
        Fg2 = Light.Fg2,
        Muted = Light.Muted,
        MutedFg = Color.FromRgb(39, 39, 42),
        Muted2 = Light.Muted2,
        Border = Color.FromRgb(0, 0, 0),
        BorderSubtle = Light.BorderSubtle,
        Primary = Light.Primary,
        Hover = Color.FromRgba(0, 0, 0, 20),
        Selected = Color.FromRgba(0, 0, 255, 41),
        GroupBg = Light.GroupBg,
        SectionBg = Light.SectionBg,
        HeatLowBg = Light.HeatLowBg,
        HeatMidBg = Light.HeatMidBg,
        HeatHighBg = Light.HeatHighBg,
        HeatCriticalBg = Light.HeatCriticalBg,
        HeatFg = Light.HeatFg,
        Success = Light.Success,
        SuccessSoft = Light.SuccessSoft,
        SuccessBorder = Light.SuccessBorder,
        Danger = Light.Danger,
        DangerSoft = Light.DangerSoft,
        DangerBorder = Light.DangerBorder,
        HighContrast = true,
    };

    private static readonly ProcessTablePalette DarkHighContrast = new()
    {
        CardBg = Dark.CardBg,
        Fg = Dark.Fg,
        Fg2 = Dark.Fg2,
        Muted = Dark.Muted,
        MutedFg = Color.FromRgb(244, 244, 245),
        Muted2 = Dark.Muted2,
        Border = Color.FromRgb(255, 255, 255),
        BorderSubtle = Dark.BorderSubtle,
        Primary = Dark.Primary,
        Hover = Color.FromRgba(255, 255, 255, 31),
        Selected = Color.FromRgba(147, 197, 253, 71),
        GroupBg = Dark.GroupBg,
        SectionBg = Dark.SectionBg,
        HeatLowBg = Dark.HeatLowBg,
        HeatMidBg = Dark.HeatMidBg,
        HeatHighBg = Dark.HeatHighBg,
        HeatCriticalBg = Dark.HeatCriticalBg,
        HeatFg = Dark.HeatFg,
        Success = Dark.Success,
        SuccessSoft = Dark.SuccessSoft,
        SuccessBorder = Dark.SuccessBorder,
        Danger = Dark.Danger,
        DangerSoft = Dark.DangerSoft,
        DangerBorder = Dark.DangerBorder,
        HighContrast = true,
        IsDark = true,
    };
}

/// <summary>
/// Paints visible process rows into a DrawingSurface. Layout/formatting is done only for visible
/// rows; text layouts are cached and scrolling invalidates paint without rebuilding components.
/// </summary>
internal sealed class ProcessTablePainter
{
    private const int MaxTextCacheEntries = 256;
    private static readonly Color[] s_glyphColors =
    [
        Color.FromRgb(249, 115, 22),
        Color.FromRgb(14, 165, 233),
        Color.FromRgb(239, 68, 68),
        Color.FromRgb(37, 99, 235),
        Color.FromRgb(124, 58, 237),
        Color.FromRgb(30, 58, 138),
        Color.FromRgb(236, 72, 153),
        Color.FromRgb(234, 179, 8),
        Color.FromRgb(51, 65, 85),
        Color.FromRgb(34, 197, 94),
        Color.FromRgb(2, 132, 199),
        Color.FromRgb(99, 102, 241),
    ];

    private static readonly Color[] s_powerColors =
    [
        Color.FromRgb(21, 128, 61),
        Color.FromRgb(77, 124, 15),
        Color.FromRgb(180, 83, 9),
        Color.FromRgb(194, 65, 12),
        Color.FromRgb(185, 28, 28),
    ];

    private static readonly Color s_powerOff = Color.FromRgba(155, 155, 166, 89);

    private const byte StyleBody = 0;
    private const byte StyleBodyMedium = 1;
    private const byte StyleGroupName = 2;
    private const byte StyleStatus = 3;
    private const byte StyleBadge = 4;
    private const byte StyleGlyph = 5;
    private const byte StylePower = 6;

    private static readonly ParagraphStyle[] s_styles =
    [
        SingleLine(13f, FontWeight.Normal),
        SingleLine(13f, FontWeight.Medium),
        SingleLine(13f, FontWeight.SemiBold),
        SingleLine(12f, FontWeight.Normal),
        SingleLine(12f, FontWeight.Medium),
        SingleLine(11f, FontWeight.Bold),
        SingleLine(12f, FontWeight.Normal),
    ];

    private readonly Dictionary<TextKey, TextLayout> _textCache = new();
    private readonly Queue<TextKey> _textOrder = new();
    private TextEngine? _engine;
    private int _paintedRows;
    private int _paintedHeatCells;
    private int _paintedImages;
    private int _paintedGlyphs;

    private static ParagraphStyle SingleLine(float size, FontWeight weight) => new()
    {
        TextStyle = new TextStyle { FontSize = size, FontWeight = weight, FontFamilies = TextEngineFactory.DefaultFontFamilies },
        MaxLines = 1,
        WhiteSpace = WhiteSpace.NoWrap,
        Ellipsis = ParagraphStyle.HorizontalEllipsis,
    };

    public void Paint(DrawingSurfacePaintContext ctx, ProcessTable table)
    {
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        try
        {
            PaintCore(ctx, table);
        }
        finally
        {
            table.Model?.Runtime.Meters.AddTablePaintAllocated((long)GC.GetAllocatedBytesForCurrentThread() - allocatedBefore);
        }
    }

    private void PaintCore(DrawingSurfacePaintContext ctx, ProcessTable table)
    {
        TextEngine engine = ctx.TextEngine;
        if (!ReferenceEquals(_engine, engine))
        {
            _engine = engine;
            _textCache.Clear();
            _textOrder.Clear();
        }

        Rect box = ctx.ContentBox;
        float viewportWidth = box.Width;
        float viewportHeight = box.Height;
        if (viewportWidth <= 1f || viewportHeight <= 1f)
        {
            return;
        }

        ProcessTablePalette palette = ProcessTablePalette.Resolve(table.Dark, table.HighContrast, table.Accent);
        DrawingContext dc = ctx.DrawingContext;
        dc.FillRect(box, palette.CardBg);
        _paintedRows = 0;
        _paintedHeatCells = 0;
        _paintedImages = 0;
        _paintedGlyphs = 0;

        ProcessViewRow[] rows = table.Rows;
        if (rows.Length == 0)
        {
            PublishStats(table);
            return;
        }

        IReadOnlyList<ProcessColumnKey> columns = table.ActiveColumns;
        ProcessTableColumnsLayout layout = table.GetActiveLayout(viewportWidth);
        double nameWidth = layout.NameWidth;
        double scrollX = 0d;
        int rowHeight = Math.Max(1, table.RowHeight);
        double totalHeight = rows.Length * (double)rowHeight;
        double scrollY = Math.Clamp(table.ScrollController.OffsetY, 0, Math.Max(0, totalHeight - viewportHeight));

        int first = Math.Clamp((int)Math.Floor(scrollY / rowHeight), 0, rows.Length - 1);
        int last = Math.Clamp((int)Math.Floor((scrollY + viewportHeight - 0.01) / rowHeight), first, rows.Length - 1);
        int hoverIndex = table.HoverRowIndex;
        HashSet<ProcessKey> selected = table.Selected;
        double totalMemory = table.TotalMemoryBytes;
        float nameWidthF = (float)nameWidth;
        float viewportWidthF = viewportWidth;
        ProcessColumnKey sortedKey = table.Model?.Ui.Peek().Sort.Key ?? ProcessColumnKey.Cpu;
        ProcessColumnKey? dragKey = table.DragColumnKey;
        double dragOffsetX = table.DragColumnOffsetX;
        double maxHeatValue = 0;
        if (IsHeatColumn(sortedKey))
        {
            for (int i = 0; i < rows.Length; i++)
            {
                if (rows[i].IsSection)
                {
                    continue;
                }

                double value = HeatValue(rows[i].Row, sortedKey, table.ResourcePercentMode, totalMemory, table.TotalDiskBytesPerSecond, table.TotalNetworkMbps);
                if (value > maxHeatValue)
                {
                    maxHeatValue = value;
                }
            }
        }

        for (int rowIndex = first; rowIndex <= last; rowIndex++)
        {
            _paintedRows++;
            ProcessViewRow viewRow = rows[rowIndex];
            ProcessRowView row = viewRow.Row;
            float y = (float)(rowIndex * (double)rowHeight - scrollY);
            float rowHeightF = rowHeight;
            bool isSelected = viewRow.IsProcess && selected.Contains(row.Key);
            bool isHovered = !viewRow.IsSection && rowIndex == hoverIndex;
            Color rowBg = isSelected ? palette.Selected : isHovered ? palette.Hover : viewRow.IsGroup ? palette.GroupBg : viewRow.IsSection ? palette.SectionBg : palette.CardBg;

            if (!rowBg.Equals(palette.CardBg))
            {
                dc.FillRect(new Rect(0, y, viewportWidthF, rowHeightF), rowBg);
            }

            if (viewRow.IsSection)
            {
                dc.FillRect(new Rect(10f, y, Math.Max(0f, viewportWidthF - 20f), 1f), palette.BorderSubtle);
            }

            // Non-name columns scroll horizontally and are clipped at the frozen name column.
            // Section headers only carry a label, matching Task Manager's Apps / Background / Windows headings.
            if (columns.Count > 0 && !viewRow.IsSection)
            {
                dc.Save();
                if (nameWidth > 0)
                {
                    dc.ClipRect(new Rect(nameWidthF, 0, Math.Max(0, viewportWidthF - nameWidthF), viewportHeight), antiAlias: false);
                }

                double contentX = 0;
                double dragPreviewX = 0;
                double dragWidth = 0;
                for (int c = 0; c < columns.Count; c++)
                {
                    ProcessColumnKey key = columns[c];
                    double columnWidth = c < layout.Widths.Length ? layout.Widths[c] : 0d;
                    if (dragKey is { } dragged && key == dragged)
                    {
                        dragPreviewX = contentX;
                        dragWidth = columnWidth;
                    }
                    else if (key != ProcessColumnKey.Name && columnWidth > 0)
                    {
                        float visualX = (float)(contentX - scrollX);
                        if (visualX + columnWidth > nameWidth && visualX < viewportWidth)
                        {
                            DrawDataCell(dc, engine, palette, key, row, visualX, y, (float)columnWidth, rowHeightF, totalMemory, sortedKey, maxHeatValue, table);
                        }
                    }

                    contentX += columnWidth;
                }

                if (dragKey is { } activeDrag && dragWidth > 0)
                {
                    float dragX = (float)(dragPreviewX + dragOffsetX - scrollX);
                    if (dragX + dragWidth > nameWidth && dragX < viewportWidth)
                    {
                        var dragRect = new Rect(dragX, y, (float)dragWidth, rowHeightF);
                        dc.FillRect(dragRect, palette.CardBg);
                        if (!rowBg.Equals(palette.CardBg))
                        {
                            dc.FillRect(dragRect, rowBg);
                        }

                        DrawDataCell(dc, engine, palette, activeDrag, row, dragX, y, (float)dragWidth, rowHeightF, totalMemory, sortedKey, maxHeatValue, table);
                        dc.FillRect(new Rect(dragX, y, 1f, rowHeightF), palette.Border);
                        dc.FillRect(new Rect(dragX + (float)dragWidth - 1f, y, 1f, rowHeightF), palette.Border);
                    }
                }

                dc.Restore();
            }

            // Frozen name column is painted last with an opaque background.
            if (nameWidth > 0)
            {
                float nameWidthFloat = nameWidthF;
                if (!rowBg.Equals(palette.CardBg))
                {
                    dc.FillRect(new Rect(0, y, nameWidthFloat, rowHeightF), rowBg);
                }

                DrawNameCell(dc, engine, palette, table, viewRow, y, nameWidthFloat, rowHeightF, isSelected, isHovered);
            }

            if (isSelected)
            {
                dc.FillRect(new Rect(0, y, 2.5f, rowHeightF), palette.Primary);
                if (palette.HighContrast)
                {
                    dc.StrokeRect(new Rect(1, y + 1, viewportWidthF - 2, rowHeightF - 2), palette.Primary, new Stroke(2f));
                }
            }
        }

        PublishStats(table);
    }

    private void PublishStats(ProcessTable table)
    {
        table.LastPaintedRows = _paintedRows;
        table.LastPaintedHeatCells = _paintedHeatCells;
        table.LastPaintedImages = _paintedImages;
        table.LastPaintedGlyphs = _paintedGlyphs;
    }

    private void DrawNameCell(
        DrawingContext dc,
        TextEngine engine,
        ProcessTablePalette palette,
        ProcessTable table,
        ProcessViewRow viewRow,
        float y,
        float width,
        float rowHeight,
        bool isSelected,
        bool isHovered)
    {
        ProcessRowView row = viewRow.Row;
        float centerY = y + rowHeight * 0.5f;
        if (viewRow.IsSection)
        {
            string label = string.Create(CultureInfo.InvariantCulture, $"{Loc.T(row.Name)} ({viewRow.ChildCount})");
            TextLayout sectionLayout = Layout(engine, label, StyleGroupName, Math.Max(8f, width - 20f));
            dc.PaintLayout(sectionLayout, new Point(10f, centerY - sectionLayout.Height * 0.5f), palette.Fg2);
            return;
        }

        float indent = 10f + (viewRow.Depth <= 0 ? 0f : 24f + (Math.Min(viewRow.Depth, 6) - 1) * 14f);
        float x = indent;
        if (viewRow.ChildCount > 0)
        {
            float cx = x + 6f;
            if (viewRow.IsExpanded)
            {
                dc.DrawLine(new Point(cx, centerY - 2.5f), new Point(cx + 4f, centerY + 1.5f), palette.MutedFg, new Stroke(1.5f));
                dc.DrawLine(new Point(cx + 4f, centerY + 1.5f), new Point(cx + 8f, centerY - 2.5f), palette.MutedFg, new Stroke(1.5f));
            }
            else
            {
                dc.DrawLine(new Point(cx + 1f, centerY - 4f), new Point(cx + 5f, centerY), palette.MutedFg, new Stroke(1.5f));
                dc.DrawLine(new Point(cx + 5f, centerY), new Point(cx + 1f, centerY + 4f), palette.MutedFg, new Stroke(1.5f));
            }

            x += 25f;
        }
        else
        {
            x += 21f;
        }

        float iconSize = rowHeight >= 32f ? 24f : 22f;
        float iconY = centerY - iconSize * 0.5f;
        Bitmap? bitmap = table.Model?.Icons.GetBitmap(viewRow.IconKey, row.Name, row.Path);
        if (bitmap is not null && !bitmap.IsDisposed)
        {
            _paintedImages++;
            dc.DrawImage(bitmap, new Rect(x, iconY, iconSize, iconSize), ImageSampling.Linear);
        }
        else
        {
            _paintedGlyphs++;
            int colorIndex = WtIcons.AppColorIndex(row.Name, groupKey: viewRow.GroupKey);
            Color glyphBg = s_glyphColors[Math.Abs(colorIndex) % s_glyphColors.Length];
            var glyphRect = new Rect(x, iconY, iconSize, iconSize);
            dc.FillRoundRect(new RoundRect(glyphRect, 4f), glyphBg);
            string letter = WtIcons.FirstGlyph(row.Name);
            TextLayout glyph = Layout(engine, letter, StyleGlyph, iconSize);
            dc.PaintLayout(glyph, new Point(x + (iconSize - glyph.Width) * 0.5f, iconY + (iconSize - glyph.Height) * 0.5f), Color.White);
        }

        x += iconSize + 8f;
        float rightReserve = viewRow.IsGroup ? 8f : 34f;
        float available = Math.Max(8f, width - x - rightReserve);
        string name = row.Name;
        Color nameColor = viewRow.IsGroup ? palette.Fg : palette.Fg2;
        TextLayout nameLayout = Layout(engine, name, viewRow.IsGroup ? StyleGroupName : StyleBody, available);
        dc.PaintLayout(nameLayout, new Point(x, centerY - nameLayout.Height * 0.5f), nameColor);

        if (viewRow.IsGroup)
        {
            string countText = string.Create(CultureInfo.InvariantCulture, $"({viewRow.ChildCount})");
            float countX = x + Math.Min(nameLayout.Width, available) + 5f;
            if (countX < width - 10f)
            {
                TextLayout countLayout = Layout(engine, countText, StyleStatus, Math.Max(8f, width - countX - 6f));
                dc.PaintLayout(countLayout, new Point(countX, centerY - countLayout.Height * 0.5f), palette.MutedFg);
            }
        }
        else if (isHovered || isSelected)
        {
            DrawMoreButton(dc, palette, width, centerY);
        }
    }

    private static void DrawMoreButton(DrawingContext dc, ProcessTablePalette palette, float nameWidth, float centerY)
    {
        const float buttonSize = 24f;
        const float margin = 6f;
        float buttonX = Math.Max(4f, nameWidth - margin - buttonSize);
        float buttonY = centerY - (buttonSize * 0.5f);
        var button = new Rect(buttonX, buttonY, buttonSize, buttonSize);
        dc.FillRoundRect(new RoundRect(button, 5f), palette.CardBg);
        dc.StrokeRoundRect(new RoundRect(button, 5f), palette.BorderSubtle, new Stroke(1f));
        float centerX = buttonX + (buttonSize * 0.5f);
        for (int i = -1; i <= 1; i++)
        {
            float dotX = centerX + (i * 5.5f) - 1.75f;
            var dot = new Rect(dotX, centerY - 1.75f, 3.5f, 3.5f);
            dc.FillRoundRect(new RoundRect(dot, 1.75f), palette.Fg2);
        }
    }

    private void DrawDataCell(
        DrawingContext dc,
        TextEngine engine,
        ProcessTablePalette palette,
        ProcessColumnKey key,
        ProcessRowView row,
        float x,
        float y,
        float width,
        float rowHeight,
        double totalMemory,
        ProcessColumnKey sortedKey,
        double maxHeatValue,
        ProcessTable table)
    {
        float centerY = y + rowHeight * 0.5f;
        ResourceDisplayMode mode = table.ResourcePercentMode ? ResourceDisplayMode.Percent : ResourceDisplayMode.Actual;
        bool gradient = key == sortedKey && IsHeatColumn(key);
        switch (key)
        {
            case ProcessColumnKey.Status:
                DrawStatusCell(dc, engine, palette, row.Status, x, y, width, rowHeight);
                break;
            case ProcessColumnKey.Power:
                DrawPowerCell(dc, engine, palette, row.Power, x, y, width, rowHeight);
                break;
            case ProcessColumnKey.Cpu:
                DrawNumericCell(dc, engine, palette, FormatPercent(row.CpuPercent), row.CpuPercent, gradient, maxHeatValue, x, y, width, rowHeight);
                break;
            case ProcessColumnKey.CpuUtility:
                DrawNumericCell(dc, engine, palette, FormatPercent(row.CpuUtilityPercent), row.CpuUtilityPercent, gradient, maxHeatValue, x, y, width, rowHeight);
                break;
            case ProcessColumnKey.Memory:
                if (table.ResourcePercentMode)
                {
                    double? percent = ProcessCellFormatter.Percent(row.MemoryBytes, totalMemory);
                    DrawNumericCell(dc, engine, palette, MetricFormatter.FormatPercent(percent), percent, gradient, maxHeatValue, x, y, width, rowHeight);
                }
                else
                {
                    DrawNumericCell(dc, engine, palette, MetricFormatter.FormatProcessMemory(row.MemoryBytes), row.MemoryBytes, gradient, maxHeatValue, x, y, width, rowHeight);
                }

                break;
            case ProcessColumnKey.Disk:
                if (table.ResourcePercentMode)
                {
                    double? percent = ProcessCellFormatter.Percent(row.DiskBytesPerSecond, table.TotalDiskBytesPerSecond);
                    DrawNumericCell(dc, engine, palette, MetricFormatter.FormatPercent(percent), percent, gradient, maxHeatValue, x, y, width, rowHeight);
                }
                else
                {
                    DrawNumericCell(dc, engine, palette, MetricFormatter.FormatBytesPerSecond(row.DiskBytesPerSecond), row.DiskBytesPerSecond, gradient, maxHeatValue, x, y, width, rowHeight);
                }

                break;
            case ProcessColumnKey.Network:
                if (table.ResourcePercentMode)
                {
                    double? percent = ProcessCellFormatter.Percent(row.NetworkMbps, table.TotalNetworkMbps);
                    DrawNumericCell(dc, engine, palette, MetricFormatter.FormatPercent(percent), percent, gradient, maxHeatValue, x, y, width, rowHeight);
                }
                else
                {
                    DrawNumericCell(dc, engine, palette, MetricFormatter.FormatNetworkRate(row.NetworkMbps), row.NetworkMbps, gradient, maxHeatValue, x, y, width, rowHeight);
                }

                break;
            case ProcessColumnKey.Gpu:
                DrawNumericCell(dc, engine, palette, FormatPercent(row.GpuPercent), row.GpuPercent, gradient, maxHeatValue, x, y, width, rowHeight);
                break;
            default:
                {
                    string text = ProcessCellFormatter.Text(key, row, mode, totalMemory, table.TotalDiskBytesPerSecond, table.TotalNetworkMbps);
                    if (key == ProcessColumnKey.Priority)
                    {
                        text = Loc.T(text);
                    }

                    bool right = key is ProcessColumnKey.Pid or ProcessColumnKey.SessionId or ProcessColumnKey.Threads or ProcessColumnKey.Handles or ProcessColumnKey.ParentPid;
                    bool muted = key is ProcessColumnKey.CommandLine or ProcessColumnKey.Path or ProcessColumnKey.Publisher or ProcessColumnKey.Signature
                        || text == MetricFormatter.NotAvailable;
                    DrawTextCell(dc, engine, palette, text, x, centerY, width, right, muted);
                    break;
                }
        }
    }

    private static bool IsHeatColumn(ProcessColumnKey key) => key is ProcessColumnKey.Cpu or ProcessColumnKey.CpuUtility or ProcessColumnKey.Memory
        or ProcessColumnKey.Disk or ProcessColumnKey.Network or ProcessColumnKey.Gpu;

    private static double HeatValue(
        ProcessRowView row,
        ProcessColumnKey key,
        bool percentMode,
        double totalMemory,
        double totalDisk,
        double totalNetwork) => key switch
        {
            ProcessColumnKey.Cpu => row.CpuPercent ?? 0,
            ProcessColumnKey.CpuUtility => row.CpuUtilityPercent ?? 0,
            ProcessColumnKey.Memory => percentMode
                ? ProcessCellFormatter.Percent(row.MemoryBytes, totalMemory) ?? 0
                : row.MemoryBytes ?? 0,
            ProcessColumnKey.Disk => percentMode
                ? ProcessCellFormatter.Percent(row.DiskBytesPerSecond, totalDisk) ?? 0
                : row.DiskBytesPerSecond ?? 0,
            ProcessColumnKey.Network => percentMode
                ? ProcessCellFormatter.Percent(row.NetworkMbps, totalNetwork) ?? 0
                : row.NetworkMbps ?? 0,
            ProcessColumnKey.Gpu => row.GpuPercent ?? 0,
            _ => 0,
        };

    private static Color GradientHeat(ProcessTablePalette palette, double ratio)
    {
        double t = Math.Pow(Math.Clamp(ratio, 0, 1), 0.78);
        int alpha = palette.HighContrast
            ? (int)Math.Round(20 + 90 * t)
            : palette.IsDark
                ? (int)Math.Round(8 + 48 * t)
                : (int)Math.Round(18 + 182 * t);
        return Color.FromRgba(245, 166, 35, (byte)Math.Clamp(alpha, 0, 255));
    }

    private void DrawTextCell(
        DrawingContext dc,
        TextEngine engine,
        ProcessTablePalette palette,
        string text,
        float x,
        float centerY,
        float width,
        bool rightAligned,
        bool muted)
    {
        float maxText = Math.Max(8f, width - 20f);
        TextLayout layout = Layout(engine, text, StyleBody, maxText);
        float drawX = rightAligned ? x + width - 10f - layout.Width : x + 10f;
        dc.PaintLayout(layout, new Point(drawX, centerY - layout.Height * 0.5f), muted ? palette.Muted2 : palette.Fg2);
    }

    private static string FormatPercent(double? value) => MetricFormatter.FormatPercent(value);

    private void DrawStatusCell(DrawingContext dc, TextEngine engine, ProcessTablePalette palette, string status, float x, float y, float width, float rowHeight)
    {
        string display = status is "效率模式" or "已挂起" or "无响应" ? status : "运行中";
        float centerY = y + rowHeight * 0.5f;
        float left = x + 10f;
        float maxTextWidth = Math.Max(8f, width - 20f);
        if (display == "运行中")
        {
            dc.FillCircle(new Point(left + 3f, centerY), 2.5f, palette.Success);
            TextLayout layout = Layout(engine, Loc.T(display), StyleStatus, Math.Max(8f, maxTextWidth - 10f));
            dc.PaintLayout(layout, new Point(left + 10f, centerY - layout.Height * 0.5f), palette.MutedFg);
            return;
        }

        Color bg = display == "效率模式" ? palette.SuccessSoft : display == "无响应" ? palette.DangerSoft : palette.Muted;
        Color fg = display == "效率模式" ? palette.Success : display == "无响应" ? palette.Danger : palette.MutedFg;
        float badgeMax = Math.Max(8f, width - 32f);
        TextLayout text = Layout(engine, Loc.T(display), StyleBadge, badgeMax);
        float pillWidth = Math.Min(width - 20f, text.Width + 14f);
        var pill = new Rect(left, centerY - 10f, Math.Max(12f, pillWidth), 20f);
        dc.FillRoundRect(new RoundRect(pill, 4f), bg);
        if (palette.HighContrast)
        {
            dc.StrokeRoundRect(new RoundRect(pill, 4f), palette.Border, new Stroke(1.5f));
        }

        dc.PaintLayout(text, new Point(left + 7f, centerY - text.Height * 0.5f), fg);
    }

    private void DrawNumericCell(
        DrawingContext dc,
        TextEngine engine,
        ProcessTablePalette palette,
        string text,
        double? value,
        bool gradient,
        double maxHeatValue,
        float x,
        float y,
        float width,
        float rowHeight)
    {
        float centerY = y + rowHeight * 0.5f;
        bool hasValue = value is > 0;
        float maxText = Math.Max(8f, width - 20f);
        TextLayout layout = Layout(engine, text, hasValue ? StyleBodyMedium : StyleBody, maxText);
        float right = x + width - 10f;
        if (!hasValue)
        {
            dc.PaintLayout(layout, new Point(right - layout.Width, centerY - layout.Height * 0.5f), palette.Muted2);
            return;
        }

        if (gradient && maxHeatValue > 0)
        {
            double ratio = Math.Clamp(value!.Value / maxHeatValue, 0, 1);
            dc.FillRect(new Rect(x, y, width, rowHeight), GradientHeat(palette, ratio));
            _paintedHeatCells++;
            dc.PaintLayout(layout, new Point(right - layout.Width, centerY - layout.Height * 0.5f), palette.HeatFg);
            return;
        }

        dc.PaintLayout(layout, new Point(right - layout.Width, centerY - layout.Height * 0.5f), palette.Fg2);
    }

    private void DrawPowerCell(DrawingContext dc, TextEngine engine, ProcessTablePalette palette, ProcessPowerLevel? power, float x, float y, float width, float rowHeight)
    {
        float centerY = y + rowHeight * 0.5f;
        if (power is null)
        {
            TextLayout none = Layout(engine, MetricFormatter.NotAvailable, StyleBody, Math.Max(8f, width - 20f));
            dc.PaintLayout(none, new Point(x + width - 10f - none.Width, centerY - none.Height * 0.5f), palette.Muted2);
            return;
        }

        int level = Math.Clamp((int)power.Value, 0, 4);
        string label = Loc.T(MetricFormatter.FormatPowerLevel(power.Value));
        float maxText = Math.Max(8f, width - 44f);
        TextLayout text = Layout(engine, label, StyleBodyMedium, maxText);
        float right = x + width - 10f;
        float textX = right - text.Width;
        float barsX = textX - 24f;
        float baseY = centerY + 6f;
        int activeBars = level + 1;
        for (int i = 0; i < 5; i++)
        {
            float barHeight = 4f + i * 2f;
            float barX = barsX + i * 4f;
            Color barColor = i < activeBars ? s_powerColors[level] : s_powerOff;
            dc.FillRect(new Rect(barX, baseY - barHeight, 3f, barHeight), barColor);
        }

        dc.PaintLayout(text, new Point(textX, centerY - text.Height * 0.5f), s_powerColors[level]);
    }

    private TextLayout Layout(TextEngine engine, string text, byte style, float maxWidth)
    {
        int width = Math.Clamp((int)MathF.Round(maxWidth), 1, 4096);
        var key = new TextKey(text, style, width);
        if (_textCache.TryGetValue(key, out TextLayout? cached))
        {
            return cached;
        }

        TextLayout layout = engine.CreateLayout(text, s_styles[style], width);
        if (_textCache.Count >= MaxTextCacheEntries && _textOrder.Count > 0)
        {
            TextKey oldest = _textOrder.Dequeue();
            _textCache.Remove(oldest);
        }

        _textCache[key] = layout;
        _textOrder.Enqueue(key);
        return layout;
    }

    private readonly record struct TextKey(string Text, byte Style, int Width);
}

internal static class DrawingContextTextExtensions
{
    public static void PaintLayout(this DrawingContext dc, TextLayout layout, Point origin, Color color) =>
        layout.Paint(dc, origin, new Paint(color));
}
