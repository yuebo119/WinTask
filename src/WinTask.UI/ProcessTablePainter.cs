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

internal static class ProcessTableLayout
{
    public static double ColumnWidth(ProcessColumnKey key, IReadOnlyDictionary<ProcessColumnKey, double>? widths)
    {
        if (key == ProcessColumnKey.Name)
        {
            return ProcessColumnLayout.DefaultWidth(key);
        }

        return widths is not null && widths.TryGetValue(key, out double custom)
            ? ProcessColumnLayout.ClampWidth(key, custom)
            : ProcessColumnLayout.DefaultWidth(key);
    }

    public static double FixedWidth(IReadOnlyList<ProcessColumnKey> columns, IReadOnlyDictionary<ProcessColumnKey, double>? widths)
    {
        double total = 0;
        for (int i = 0; i < columns.Count; i++)
        {
            ProcessColumnKey key = columns[i];
            if (key != ProcessColumnKey.Name)
            {
                total += ColumnWidth(key, widths);
            }
        }

        return total;
    }

    public static bool HasName(IReadOnlyList<ProcessColumnKey> columns)
    {
        for (int i = 0; i < columns.Count; i++)
        {
            if (columns[i] == ProcessColumnKey.Name)
            {
                return true;
            }
        }

        return false;
    }

    public static double MinWidth(IReadOnlyList<ProcessColumnKey> columns, IReadOnlyDictionary<ProcessColumnKey, double>? widths)
    {
        double fixedWidth = FixedWidth(columns, widths);
        return fixedWidth + (HasName(columns) ? ProcessColumnLayout.MinNameWidth : 0);
    }

    public static double NameWidth(IReadOnlyList<ProcessColumnKey> columns, IReadOnlyDictionary<ProcessColumnKey, double>? widths, double viewportWidth)
    {
        if (!HasName(columns))
        {
            return 0;
        }

        double fixedWidth = FixedWidth(columns, widths);
        double contentWidth = Math.Max(viewportWidth, fixedWidth + ProcessColumnLayout.MinNameWidth);
        return contentWidth - fixedWidth;
    }
}

internal sealed class ProcessTablePalette
{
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

    public static ProcessTablePalette Resolve(bool dark, bool highContrast) => (dark, highContrast) switch
    {
        (false, false) => Light,
        (true, false) => Dark,
        (false, true) => LightHighContrast,
        (true, true) => DarkHighContrast,
    };

    private static readonly ProcessTablePalette Light = new()
    {
        CardBg = Color.FromRgb(255, 255, 255),
        Fg = Color.FromRgb(24, 24, 27),
        Fg2 = Color.FromRgb(63, 63, 70),
        Muted = Color.FromRgb(246, 246, 248),
        MutedFg = Color.FromRgb(107, 107, 118),
        Muted2 = Color.FromRgb(155, 155, 166),
        Border = Color.FromRgb(229, 229, 234),
        BorderSubtle = Color.FromRgb(239, 239, 243),
        Primary = Color.FromRgb(37, 99, 235),
        Hover = Color.FromRgb(245, 245, 247),
        Selected = Color.FromRgb(237, 243, 255),
        GroupBg = Color.FromRgba(15, 23, 42, 6),
        HeatLowBg = Color.FromRgba(250, 204, 21, 31),
        HeatMidBg = Color.FromRgba(250, 204, 21, 64),
        HeatHighBg = Color.FromRgba(249, 115, 22, 54),
        HeatCriticalBg = Color.FromRgba(239, 68, 68, 59),
        HeatFg = Color.FromRgb(63, 63, 70),
        Success = Color.FromRgb(22, 163, 74),
        SuccessSoft = Color.FromRgb(240, 253, 244),
        SuccessBorder = Color.FromRgb(187, 247, 208),
        Danger = Color.FromRgb(220, 38, 38),
        DangerSoft = Color.FromRgb(254, 242, 242),
        DangerBorder = Color.FromRgb(254, 202, 202),
    };

    private static readonly ProcessTablePalette Dark = new()
    {
        CardBg = Color.FromRgb(18, 18, 22),
        Fg = Color.FromRgb(244, 244, 245),
        Fg2 = Color.FromRgb(212, 212, 216),
        Muted = Color.FromRgb(24, 24, 29),
        MutedFg = Color.FromRgb(156, 156, 168),
        Muted2 = Color.FromRgb(108, 108, 120),
        Border = Color.FromRgb(38, 38, 46),
        BorderSubtle = Color.FromRgb(28, 28, 35),
        Primary = Color.FromRgb(96, 165, 250),
        Hover = Color.FromRgb(26, 26, 33),
        Selected = Color.FromRgb(21, 33, 54),
        GroupBg = Color.FromRgba(255, 255, 255, 8),
        HeatLowBg = Color.FromRgba(250, 204, 21, 20),
        HeatMidBg = Color.FromRgba(250, 204, 21, 41),
        HeatHighBg = Color.FromRgba(249, 115, 22, 51),
        HeatCriticalBg = Color.FromRgba(239, 68, 68, 66),
        HeatFg = Color.FromRgb(228, 228, 231),
        Success = Color.FromRgb(74, 222, 128),
        SuccessSoft = Color.FromRgba(74, 222, 128, 26),
        SuccessBorder = Color.FromRgba(74, 222, 128, 66),
        Danger = Color.FromRgb(248, 113, 113),
        DangerSoft = Color.FromRgba(248, 113, 113, 26),
        DangerBorder = Color.FromRgba(248, 113, 113, 66),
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
        SingleLine(12.5f, FontWeight.Normal),
        SingleLine(12.5f, FontWeight.Medium),
        SingleLine(12.5f, FontWeight.SemiBold),
        SingleLine(11.5f, FontWeight.Normal),
        SingleLine(11.5f, FontWeight.Medium),
        SingleLine(10f, FontWeight.Bold),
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
        TextStyle = new TextStyle { FontSize = size, FontWeight = weight },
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

        ProcessTablePalette palette = ProcessTablePalette.Resolve(table.Dark, table.HighContrast);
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

        IReadOnlyList<ProcessColumnKey> columns = table.Columns;
        double nameWidth = ProcessTableLayout.NameWidth(columns, table.Widths, viewportWidth);
        double fixedWidth = ProcessTableLayout.FixedWidth(columns, table.Widths);
        double contentWidth = Math.Max(viewportWidth, fixedWidth + (ProcessTableLayout.HasName(columns) ? ProcessColumnLayout.MinNameWidth : 0));
        double scrollX = Math.Clamp(table.ScrollController.OffsetX, 0, Math.Max(0, contentWidth - viewportWidth));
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

        for (int rowIndex = first; rowIndex <= last; rowIndex++)
        {
            _paintedRows++;
            ProcessViewRow viewRow = rows[rowIndex];
            ProcessRowView row = viewRow.Row;
            float y = (float)(rowIndex * (double)rowHeight - scrollY);
            float rowHeightF = rowHeight;
            bool isSelected = viewRow.IsProcess && selected.Contains(row.Key);
            bool isHovered = !viewRow.IsSection && rowIndex == hoverIndex;
            Color rowBg = isSelected ? palette.Selected : isHovered ? palette.Hover : viewRow.IsGroup ? palette.GroupBg : viewRow.IsSection ? palette.Muted : palette.CardBg;

            if (!rowBg.Equals(palette.CardBg))
            {
                dc.FillRect(new Rect(0, y, viewportWidthF, rowHeightF), rowBg);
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
                for (int c = 0; c < columns.Count; c++)
                {
                    ProcessColumnKey key = columns[c];
                    double columnWidth = key == ProcessColumnKey.Name
                        ? nameWidth
                        : ProcessTableLayout.ColumnWidth(key, table.Widths);
                    if (key != ProcessColumnKey.Name && columnWidth > 0)
                    {
                        float visualX = (float)(contentX - scrollX);
                        if (visualX + columnWidth > nameWidth && visualX < viewportWidth)
                        {
                            DrawDataCell(dc, engine, palette, key, row, visualX, y, (float)columnWidth, rowHeightF, totalMemory, table);
                        }
                    }

                    contentX += columnWidth;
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

            Color separator = palette.HighContrast ? palette.Border : palette.BorderSubtle;
            dc.FillRect(new Rect(0, y + rowHeightF - 1f, viewportWidthF, 1f), separator);
            if (viewRow.IsGroup)
            {
                dc.FillRect(new Rect(0, y, viewportWidthF, 1f), palette.BorderSubtle);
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
            dc.PaintLayout(sectionLayout, new Point(10f, centerY - sectionLayout.Height * 0.5f), palette.MutedFg);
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

        float iconSize = 20f;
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
            int colorIndex = WtIcons.AppColorIndex(row.Name, viewRow.GroupKey);
            Color glyphBg = s_glyphColors[Math.Abs(colorIndex) % s_glyphColors.Length];
            var glyphRect = new Rect(x, iconY, iconSize, iconSize);
            dc.FillRoundRect(new RoundRect(glyphRect, 5f), glyphBg);
            string letter = WtIcons.FirstGlyph(row.Name);
            TextLayout glyph = Layout(engine, letter, StyleGlyph, iconSize);
            dc.PaintLayout(glyph, new Point(x + (iconSize - glyph.Width) * 0.5f, iconY + (iconSize - glyph.Height) * 0.5f), Color.White);
        }

        x += iconSize + 7f;
        float rightReserve = viewRow.IsGroup ? 8f : 28f;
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
            TextLayout more = Layout(engine, "⋯", StyleStatus, 20f);
            dc.PaintLayout(more, new Point(width - 22f - more.Width, centerY - more.Height * 0.5f), palette.MutedFg);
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
        ProcessTable table)
    {
        float centerY = y + rowHeight * 0.5f;
        ResourceDisplayMode mode = table.ResourcePercentMode ? ResourceDisplayMode.Percent : ResourceDisplayMode.Actual;
        switch (key)
        {
            case ProcessColumnKey.Status:
                DrawStatusCell(dc, engine, palette, row.Status, x, y, width, rowHeight);
                break;
            case ProcessColumnKey.Power:
                DrawPowerCell(dc, engine, palette, row.Power, x, y, width, rowHeight);
                break;
            case ProcessColumnKey.Cpu:
                DrawNumericCell(dc, engine, palette, FormatPercent(row.CpuPercent), row.CpuPercent, HeatMap.Classify(key, row.CpuPercent), x, centerY, width);
                break;
            case ProcessColumnKey.CpuUtility:
                DrawNumericCell(dc, engine, palette, FormatPercent(row.CpuUtilityPercent), row.CpuUtilityPercent, HeatMap.Classify(key, row.CpuUtilityPercent), x, centerY, width);
                break;
            case ProcessColumnKey.Memory:
                if (table.ResourcePercentMode)
                {
                    double? percent = ProcessCellFormatter.Percent(row.MemoryBytes, totalMemory);
                    DrawNumericCell(dc, engine, palette, MetricFormatter.FormatPercent(percent), percent, HeatMap.Classify(key, percent, 100), x, centerY, width);
                }
                else
                {
                    DrawNumericCell(dc, engine, palette, MetricFormatter.FormatProcessMemory(row.MemoryBytes), row.MemoryBytes, HeatMap.Classify(key, row.MemoryBytes, totalMemory), x, centerY, width);
                }

                break;
            case ProcessColumnKey.Disk:
                if (table.ResourcePercentMode)
                {
                    double? percent = ProcessCellFormatter.Percent(row.DiskBytesPerSecond, table.TotalDiskBytesPerSecond);
                    DrawNumericCell(dc, engine, palette, MetricFormatter.FormatPercent(percent), percent, HeatMap.Classify(ProcessColumnKey.Cpu, percent), x, centerY, width);
                }
                else
                {
                    DrawNumericCell(dc, engine, palette, MetricFormatter.FormatBytesPerSecond(row.DiskBytesPerSecond), row.DiskBytesPerSecond, HeatMap.Classify(key, row.DiskBytesPerSecond), x, centerY, width);
                }

                break;
            case ProcessColumnKey.Network:
                if (table.ResourcePercentMode)
                {
                    double? percent = ProcessCellFormatter.Percent(row.NetworkMbps, table.TotalNetworkMbps);
                    DrawNumericCell(dc, engine, palette, MetricFormatter.FormatPercent(percent), percent, HeatMap.Classify(ProcessColumnKey.Cpu, percent), x, centerY, width);
                }
                else
                {
                    DrawNumericCell(dc, engine, palette, MetricFormatter.FormatNetworkRate(row.NetworkMbps), row.NetworkMbps, HeatMap.Classify(key, row.NetworkMbps), x, centerY, width);
                }

                break;
            case ProcessColumnKey.Gpu:
                DrawNumericCell(dc, engine, palette, FormatPercent(row.GpuPercent), row.GpuPercent, HeatMap.Classify(key, row.GpuPercent), x, centerY, width);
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
        Color border = display == "效率模式" ? palette.SuccessBorder : display == "无响应" ? palette.DangerBorder : palette.Border;
        Color fg = display == "效率模式" ? palette.Success : display == "无响应" ? palette.Danger : palette.MutedFg;
        float badgeMax = Math.Max(8f, width - 32f);
        TextLayout text = Layout(engine, Loc.T(display), StyleBadge, badgeMax);
        float pillWidth = Math.Min(width - 20f, text.Width + 12f);
        var pill = new Rect(left, centerY - 10f, Math.Max(12f, pillWidth), 20f);
        dc.FillRoundRect(new RoundRect(pill, 5f), bg);
        dc.StrokeRoundRect(new RoundRect(pill, 5f), border, new Stroke(1f));
        dc.PaintLayout(text, new Point(left + 6f, centerY - text.Height * 0.5f), fg);
    }

    private void DrawNumericCell(
        DrawingContext dc,
        TextEngine engine,
        ProcessTablePalette palette,
        string text,
        double? value,
        HeatLevel level,
        float x,
        float centerY,
        float width)
    {
        bool noPill = value is null || value.Value <= 0;
        float maxText = Math.Max(8f, width - (noPill ? 20f : 34f));
        TextLayout layout = Layout(engine, text, noPill ? StyleBody : StyleBodyMedium, maxText);
        float right = x + width - 10f;
        if (noPill)
        {
            dc.PaintLayout(layout, new Point(right - layout.Width, centerY - layout.Height * 0.5f), palette.Muted2);
            return;
        }

        _paintedHeatCells++;
        Color bg = level switch
        {
            HeatLevel.Low => palette.HeatLowBg,
            HeatLevel.Medium => palette.HeatMidBg,
            HeatLevel.High => palette.HeatHighBg,
            HeatLevel.Critical => palette.HeatCriticalBg,
            _ => palette.HeatLowBg,
        };
        float pillWidth = layout.Width + 14f;
        var pill = new Rect(right - pillWidth, centerY - 10f, pillWidth, 20f);
        dc.FillRoundRect(new RoundRect(pill, 5f), bg);
        dc.PaintLayout(layout, new Point(pill.X + 7f, centerY - layout.Height * 0.5f), palette.HeatFg);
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
