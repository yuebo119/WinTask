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

        if (preferred is not null && preferred.Count > 0 && HasAllWidths(columns, preferred))
        {
            return ComputeExplicit(columns, preferred, viewportWidth);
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

    private static bool HasAllWidths(IReadOnlyList<ProcessColumnKey> columns, IReadOnlyDictionary<ProcessColumnKey, double> preferred)
    {
        for (int i = 0; i < columns.Count; i++)
        {
            if (!preferred.ContainsKey(columns[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static ProcessTableColumnsLayout ComputeExplicit(
        IReadOnlyList<ProcessColumnKey> columns,
        IReadOnlyDictionary<ProcessColumnKey, double> preferred,
        double viewportWidth)
    {
        int count = columns.Count;
        var keys = new ProcessColumnKey[count];
        var eff = new double[count];
        var min = new double[count];
        double sum = 0d;
        double minSum = 0d;
        for (int i = 0; i < count; i++)
        {
            ProcessColumnKey key = columns[i];
            keys[i] = key;
            double width = ProcessColumnLayout.ClampWidth(key, preferred.TryGetValue(key, out double custom) ? custom : ProcessColumnLayout.DefaultWidth(key));
            eff[i] = width;
            min[i] = ProcessColumnLayout.MinWidth(key);
            sum += width;
            minSum += min[i];
        }

        double viewport = Math.Max(1d, viewportWidth);
        if (sum > viewport)
        {
            if (viewport >= minSum && sum > minSum)
            {
                double factor = (viewport - minSum) / (sum - minSum);
                for (int i = 0; i < count; i++)
                {
                    eff[i] = min[i] + ((eff[i] - min[i]) * factor);
                }
            }
            else if (minSum > 0d)
            {
                double factor = viewport / minSum;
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
        for (int i = 0; i < count; i++)
        {
            ProcessColumnKey key = columns[i];
            keys[i] = key;
            current[i] = i < baseline.Widths.Length ? baseline.Widths[i] : ProcessColumnLayout.DefaultWidth(key);
            eff[i] = current[i];
            min[i] = ProcessColumnLayout.MinWidth(key);
            max[i] = ProcessColumnLayout.MaxWidth(key);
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
        double leftSum = 0d;
        for (int i = 0; i < dragIndex; i++)
        {
            leftSum += current[i];
        }

        double rightMinSum = 0d;
        double rightCurrentSum = 0d;
        for (int i = dragIndex + 1; i < count; i++)
        {
            rightMinSum += min[i];
            rightCurrentSum += current[i];
        }

        double maxFeasible = Math.Max(min[dragIndex], viewport - leftSum - rightMinSum);
        double target = Math.Clamp(dragWidth, min[dragIndex], Math.Max(min[dragIndex], Math.Min(max[dragIndex], maxFeasible)));
        eff[dragIndex] = target;

        double rightBudget = Math.Max(0d, viewport - leftSum - target);
        if (rightBudget >= rightCurrentSum)
        {
            for (int i = dragIndex + 1; i < count; i++)
            {
                eff[i] = current[i];
            }
        }
        else if (rightBudget <= rightMinSum)
        {
            double tight = rightMinSum > 0d ? rightBudget / rightMinSum : 0d;
            for (int i = dragIndex + 1; i < count; i++)
            {
                eff[i] = min[i] * tight;
            }
        }
        else
        {
            double factor = (rightBudget - rightMinSum) / (rightCurrentSum - rightMinSum);
            for (int i = dragIndex + 1; i < count; i++)
            {
                eff[i] = min[i] + (Math.Max(0d, current[i] - min[i]) * factor);
            }
        }

        return BuildLayout(keys, eff);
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

    public Color TooltipBg { get; init; }

    public Color TooltipBorder { get; init; }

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
                Selected = dark ? Color.FromRgb(45, 45, 63) : Color.FromRgb(238, 240, 255),
            },
            AccentColor.Teal => palette with
            {
                Accent = accent,
                Primary = dark ? Color.FromRgb(94, 234, 212) : Color.FromRgb(13, 148, 136),
                Selected = dark ? Color.FromRgb(36, 58, 56) : Color.FromRgb(230, 247, 245),
            },
            AccentColor.Rose => palette with
            {
                Accent = accent,
                Primary = dark ? Color.FromRgb(251, 113, 133) : Color.FromRgb(225, 29, 72),
                Selected = dark ? Color.FromRgb(59, 42, 51) : Color.FromRgb(253, 238, 241),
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
        TooltipBg = Color.FromRgb(255, 255, 255),
        TooltipBorder = Color.FromRgb(216, 219, 226),
    };

    private static readonly ProcessTablePalette Dark = new()
    {
        CardBg = Color.FromRgb(28, 28, 28),
        Fg = Color.FromRgb(237, 237, 237),
        Fg2 = Color.FromRgb(198, 198, 198),
        Muted = Color.FromRgb(32, 32, 32),
        MutedFg = Color.FromRgb(149, 149, 149),
        Muted2 = Color.FromRgb(111, 111, 111),
        Border = Color.FromRgb(50, 50, 50),
        BorderSubtle = Color.FromRgba(255, 255, 255, 15),
        Primary = Color.FromRgb(122, 169, 255),
        Hover = Color.FromRgb(37, 37, 37),
        Selected = Color.FromRgb(42, 50, 61),
        GroupBg = Color.FromRgba(255, 255, 255, 8),
        SectionBg = Color.FromRgb(28, 28, 28),
        HeatLowBg = Color.FromRgba(250, 204, 21, 26),
        HeatMidBg = Color.FromRgba(250, 204, 21, 46),
        HeatHighBg = Color.FromRgba(249, 115, 22, 56),
        HeatCriticalBg = Color.FromRgba(239, 68, 68, 71),
        HeatFg = Color.FromRgb(236, 236, 236),
        Success = Color.FromRgb(95, 208, 138),
        SuccessSoft = Color.FromRgba(95, 208, 138, 33),
        SuccessBorder = Color.FromRgba(95, 208, 138, 66),
        Danger = Color.FromRgb(240, 138, 138),
        DangerSoft = Color.FromRgba(240, 138, 138, 33),
        DangerBorder = Color.FromRgba(240, 138, 138, 66),
        TooltipBg = Color.FromRgb(42, 42, 42),
        TooltipBorder = Color.FromRgb(64, 64, 64),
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
        TooltipBg = Light.TooltipBg,
        TooltipBorder = Color.FromRgb(0, 0, 0),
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
        TooltipBg = Dark.TooltipBg,
        TooltipBorder = Color.FromRgb(255, 255, 255),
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
    private const byte StyleTooltipTitle = 7;
    private const byte StyleTooltipBody = 8;
    private const byte StyleTooltipPath = 9;
    private const byte StyleTooltipMeta = 10;

    private static readonly string[] s_monoFamilies =
    [
        "Cascadia Mono",
        "Consolas",
        "Courier New",
        "Microsoft YaHei UI",
        "Microsoft YaHei",
        "monospace",
    ];

    private static readonly ParagraphStyle[] s_styles =
    [
        SingleLine(13f, FontWeight.Normal),
        SingleLine(13f, FontWeight.Medium),
        SingleLine(13f, FontWeight.SemiBold),
        SingleLine(12f, FontWeight.Normal),
        SingleLine(12f, FontWeight.Medium),
        SingleLine(11f, FontWeight.Bold),
        SingleLine(12f, FontWeight.Normal),
        SingleLine(12.5f, FontWeight.SemiBold),
        Wrapped(11.5f, FontWeight.Normal, 2),
        MonoWrapped(11f, FontWeight.Normal, 2),
        SingleLine(11f, FontWeight.Normal),
    ];

    private readonly Dictionary<TextKey, TextLayout> _textCache = new();
    private readonly Queue<TextKey> _textOrder = new();
    private readonly Dictionary<CellTextKey, string> _cellTextCache = new();
    private ProcessViewRow[]? _cellTextRows;
    private double _cellTotalMemory;
    private double _cellTotalDisk;
    private double _cellTotalNetwork;
    private TextEngine? _engine;
    private bool _heatCached;
    private ProcessViewRow[]? _heatRows;
    private ProcessColumnKey _heatKey;
    private bool _heatPercentMode;
    private double _heatTotalMemory;
    private double _heatTotalDisk;
    private double _heatTotalNetwork;
    private double _heatMaxValue;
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

    private static ParagraphStyle Wrapped(float size, FontWeight weight, int maxLines) => new()
    {
        TextStyle = new TextStyle { FontSize = size, FontWeight = weight, FontFamilies = TextEngineFactory.DefaultFontFamilies },
        MaxLines = maxLines,
        WhiteSpace = WhiteSpace.Normal,
        Ellipsis = ParagraphStyle.HorizontalEllipsis,
    };

    private static ParagraphStyle MonoWrapped(float size, FontWeight weight, int maxLines) => new()
    {
        TextStyle = new TextStyle { FontSize = size, FontWeight = weight, FontFamilies = s_monoFamilies },
        MaxLines = maxLines,
        WhiteSpace = WhiteSpace.Normal,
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
        table.LastHoverTooltipText = string.Empty;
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
        int rowHeight = Math.Max(1, table.RowHeight);
        double totalHeight = rows.Length * (double)rowHeight;
        double scrollY = Math.Clamp(table.ScrollController.OffsetY, 0, Math.Max(0, totalHeight - viewportHeight));

        int first = Math.Clamp((int)Math.Floor(scrollY / rowHeight), 0, rows.Length - 1);
        int last = Math.Clamp((int)Math.Floor((scrollY + viewportHeight - 0.01) / rowHeight), first, rows.Length - 1);
        int hoverIndex = table.HoverRowIndex;
        HashSet<ProcessKey> selected = table.Selected;
        double totalMemory = table.TotalMemoryBytes;

        if (!ReferenceEquals(_cellTextRows, rows)
            || !_cellTotalMemory.Equals(totalMemory)
            || !_cellTotalDisk.Equals(table.TotalDiskBytesPerSecond)
            || !_cellTotalNetwork.Equals(table.TotalNetworkMbps))
        {
            _cellTextRows = rows;
            _cellTotalMemory = totalMemory;
            _cellTotalDisk = table.TotalDiskBytesPerSecond;
            _cellTotalNetwork = table.TotalNetworkMbps;
            _cellTextCache.Clear();
        }

        float viewportWidthF = viewportWidth;
        float hoverNameX = 0f;
        double hoverNameAcc = 0d;
        for (int c = 0; c < columns.Count; c++)
        {
            if (columns[c] == ProcessColumnKey.Name)
            {
                hoverNameX = (float)hoverNameAcc;
                break;
            }

            if (c < layout.Widths.Length)
            {
                hoverNameAcc += layout.Widths[c];
            }
        }

        ProcessColumnKey sortedKey = table.Model?.Ui.Peek().Sort.Key ?? ProcessColumnKey.Cpu;
        ProcessColumnKey? dragKey = table.DragColumnKey;
        double dragOffsetX = table.DragColumnOffsetX;
        double maxHeatValue = 0;
        if (IsHeatColumn(sortedKey))
        {
            maxHeatValue = GetMaxHeatValue(
                table,
                rows,
                sortedKey,
                table.ResourcePercentMode,
                totalMemory,
                table.TotalDiskBytesPerSecond,
                table.TotalNetworkMbps);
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
                double sectionX = 0d;
                for (int c = 0; c < columns.Count; c++)
                {
                    double columnWidth = c < layout.Widths.Length ? layout.Widths[c] : 0d;
                    if (columns[c] == ProcessColumnKey.Name)
                    {
                        if (columnWidth > 0)
                        {
                            DrawNameCell(dc, engine, palette, table, viewRow, (float)sectionX, y, (float)columnWidth, rowHeightF, isSelected, isHovered);
                        }

                        break;
                    }

                    sectionX += columnWidth;
                }

                continue;
            }

            double contentX = 0d;
            double dragPreviewX = 0d;
            double dragWidth = 0d;
            for (int c = 0; c < columns.Count; c++)
            {
                ProcessColumnKey key = columns[c];
                double columnWidth = c < layout.Widths.Length ? layout.Widths[c] : 0d;
                if (dragKey is { } dragged && key == dragged)
                {
                    dragPreviewX = contentX;
                    dragWidth = columnWidth;
                }
                else if (columnWidth > 0 && contentX < viewportWidth)
                {
                    float visualX = (float)contentX;
                    if (key == ProcessColumnKey.Name)
                    {
                        DrawNameCell(dc, engine, palette, table, viewRow, visualX, y, (float)columnWidth, rowHeightF, isSelected, isHovered);
                    }
                    else
                    {
                        DrawDataCell(dc, engine, palette, key, row, visualX, y, (float)columnWidth, rowHeightF, totalMemory, sortedKey, maxHeatValue, table);
                    }
                }

                contentX += columnWidth;
            }

            if (dragKey is { } activeDrag && dragWidth > 0)
            {
                float dragX = (float)(dragPreviewX + dragOffsetX);
                if (dragX < viewportWidth)
                {
                    var dragRect = new Rect(dragX, y, (float)dragWidth, rowHeightF);
                    dc.FillRect(dragRect, palette.CardBg);
                    if (!rowBg.Equals(palette.CardBg))
                    {
                        dc.FillRect(dragRect, rowBg);
                    }

                    if (activeDrag == ProcessColumnKey.Name)
                    {
                        DrawNameCell(dc, engine, palette, table, viewRow, dragX, y, (float)dragWidth, rowHeightF, isSelected, isHovered);
                    }
                    else
                    {
                        DrawDataCell(dc, engine, palette, activeDrag, row, dragX, y, (float)dragWidth, rowHeightF, totalMemory, sortedKey, maxHeatValue, table);
                    }

                    dc.FillRect(new Rect(dragX, y, 1f, rowHeightF), palette.Border);
                    dc.FillRect(new Rect(dragX + (float)dragWidth - 1f, y, 1f, rowHeightF), palette.Border);
                }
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

        if (hoverIndex >= 0 && hoverIndex < rows.Length && table.DragColumnKey is null)
        {
            ProcessViewRow hovered = rows[hoverIndex];
            if (!hovered.IsSection)
            {
                float hoverTop = (float)(hoverIndex * (double)rowHeight - scrollY);
                if (hoverTop + rowHeight > 0f && hoverTop < viewportHeight)
                {
                    DrawHoverTooltip(dc, engine, palette, table, hovered, hoverNameX, hoverTop, rowHeight, viewportWidth, viewportHeight);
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
        float cellX,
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
            dc.PaintLayout(sectionLayout, new Point(cellX + 10f, centerY - sectionLayout.Height * 0.5f), palette.Fg2);
            return;
        }

        float indent = 10f + (viewRow.Depth <= 0 ? 0f : 24f + (Math.Min(viewRow.Depth, 6) - 1) * 14f);
        float x = indent;
        if (viewRow.ChildCount > 0)
        {
            float cx = cellX + x + 6f;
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
        string title = ProcessNameUi.Title(row);
        Bitmap? bitmap = table.Model?.Icons.GetBitmap(viewRow.IconKey, title, row.Path);
        if (bitmap is not null && !bitmap.IsDisposed)
        {
            _paintedImages++;
            dc.DrawImage(bitmap, new Rect(cellX + x, iconY, iconSize, iconSize), ImageSampling.Linear);
        }
        else
        {
            _paintedGlyphs++;
            int colorIndex = WtIcons.AppColorIndex(row.Name, groupKey: viewRow.GroupKey);
            Color glyphBg = s_glyphColors[Math.Abs(colorIndex) % s_glyphColors.Length];
            var glyphRect = new Rect(cellX + x, iconY, iconSize, iconSize);
            dc.FillRoundRect(new RoundRect(glyphRect, 4f), glyphBg);
            string letter = WtIcons.FirstGlyph(title);
            TextLayout glyph = Layout(engine, letter, StyleGlyph, iconSize);
            dc.PaintLayout(glyph, new Point(cellX + x + (iconSize - glyph.Width) * 0.5f, iconY + (iconSize - glyph.Height) * 0.5f), Color.White);
        }

        x += iconSize + 8f;
        float rightReserve = viewRow.IsGroup ? 8f : 34f;
        float available = Math.Max(8f, width - x - rightReserve);
        bool show32Bit = row.Is32Bit;
        string countText = viewRow.IsGroup ? string.Create(CultureInfo.InvariantCulture, $"({viewRow.ChildCount})") : string.Empty;
        TextLayout? countLayout = null;
        TextLayout? chipLayout = null;
        float primaryAvailable;
        string? exeHint = ProcessNameUi.ExeHint(row);
        string? searchHint = ProcessNameUi.SearchHint(viewRow, table.SearchText);
        if (searchHint is not null)
        {
            float remaining = available;
            if (show32Bit)
            {
                remaining -= 46f;
            }

            if (viewRow.IsGroup)
            {
                countLayout = Layout(engine, countText, StyleStatus, 52f);
                remaining -= Math.Min(countLayout.Width, 52f) + 5f;
            }

            float chipTextBudget = Math.Max(24f, Math.Min(240f, remaining - 96f));
            chipLayout = Layout(engine, searchHint, StyleBadge, chipTextBudget);
            remaining -= chipLayout.Width + 32f;
            primaryAvailable = Math.Max(8f, remaining);
        }
        else
        {
            primaryAvailable = show32Bit ? Math.Max(8f, available - 46f) : available;
        }

        Color nameColor = viewRow.IsGroup ? palette.Fg : palette.Fg2;
        TextLayout nameLayout = Layout(engine, title, viewRow.IsGroup ? StyleGroupName : StyleBody, primaryAvailable);
        dc.PaintLayout(nameLayout, new Point(cellX + x, centerY - nameLayout.Height * 0.5f), nameColor);
        float cursorX = x + Math.Min(nameLayout.Width, primaryAvailable) + 5f;
        if (show32Bit)
        {
            cursorX = DrawBitnessBadge(dc, engine, palette, cellX, cursorX, centerY, width, rightReserve);
        }

        if (viewRow.IsGroup)
        {
            countLayout ??= Layout(engine, countText, StyleStatus, Math.Max(8f, width - cursorX - 6f));
            if (cursorX < width - 10f)
            {
                dc.PaintLayout(countLayout, new Point(cellX + cursorX, centerY - countLayout.Height * 0.5f), palette.MutedFg);
                cursorX += Math.Min(countLayout.Width, Math.Max(8f, width - cursorX)) + 5f;
            }

            if (chipLayout is not null)
            {
                cursorX = DrawSearchHitChip(dc, palette, chipLayout, cellX, cursorX, centerY, width, rightReserve);
            }

            if (!string.IsNullOrEmpty(exeHint) && cursorX < width - 12f)
            {
                TextLayout exeLayout = Layout(engine, exeHint!, StyleStatus, Math.Max(8f, width - cursorX - 8f));
                dc.PaintLayout(exeLayout, new Point(cellX + cursorX, centerY - exeLayout.Height * 0.5f), palette.MutedFg);
            }
        }
        else
        {
            if (chipLayout is not null)
            {
                cursorX = DrawSearchHitChip(dc, palette, chipLayout, cellX, cursorX, centerY, width, rightReserve);
            }

            string? reason = viewRow.Depth > 0 && viewRow.GroupReason != ProcessGroupReason.None
                ? Loc.T(ProcessPage.GroupReasonShort(viewRow.GroupReason))
                : null;
            string secondary = JoinNameHints(exeHint, reason);
            if (secondary.Length > 0 && cursorX < width - 12f)
            {
                TextLayout secondaryLayout = Layout(engine, secondary, StyleStatus, Math.Max(8f, width - cursorX - 38f));
                dc.PaintLayout(secondaryLayout, new Point(cellX + cursorX, centerY - secondaryLayout.Height * 0.5f), palette.MutedFg);
            }

            if (isHovered || isSelected)
            {
                DrawMoreButton(dc, palette, cellX, width, centerY);
            }
        }
    }

    private static float DrawSearchHitChip(
        DrawingContext dc,
        ProcessTablePalette palette,
        TextLayout layout,
        float cellX,
        float cursorX,
        float centerY,
        float width,
        float rightReserve)
    {
        const float PadLeft = 5f;
        const float PadRight = 7f;
        const float IconSize = 10f;
        const float IconGap = 4f;
        const float ChipHeight = 18f;
        float chipWidth = PadLeft + IconSize + IconGap + layout.Width + PadRight;
        if (cursorX + chipWidth > width - rightReserve - 2f)
        {
            return cursorX;
        }

        var rect = new Rect(cellX + cursorX, centerY - ChipHeight * 0.5f, chipWidth, ChipHeight);
        Color bg = palette.Primary.WithAlpha(palette.IsDark ? 0.2f : 0.11f);
        Color border = palette.Primary.WithAlpha(palette.HighContrast ? 0.65f : 0.32f);
        dc.FillRoundRect(new RoundRect(rect, 5f), bg);
        dc.StrokeRoundRect(new RoundRect(rect, 5f), border, new Stroke(1f));
        float iconLeft = cellX + cursorX + PadLeft;
        DrawSearchGlyph(dc, iconLeft, centerY, palette.Primary);
        dc.PaintLayout(layout, new Point(iconLeft + IconSize + IconGap, centerY - layout.Height * 0.5f), palette.Fg);
        return cursorX + chipWidth + 6f;
    }

    private static void DrawSearchGlyph(DrawingContext dc, float left, float centerY, Color color)
    {
        const float CenterX = 4.6f;
        const float CenterYOffset = -0.4f;
        const float Radius = 3f;
        Span<Point> ring = stackalloc Point[13];
        for (int i = 0; i < ring.Length; i++)
        {
            double angle = i * (Math.PI * 2d / 12d);
            ring[i] = new Point(
                left + CenterX + (float)(Math.Cos(angle) * Radius),
                centerY + CenterYOffset + (float)(Math.Sin(angle) * Radius));
        }

        var paint = new Paint(color);
        var stroke = new Stroke(1.35f);
        dc.DrawPolyline(ring, paint, stroke);
        dc.DrawLine(
            new Point(left + CenterX + 2.2f, centerY + CenterYOffset + 2.2f),
            new Point(left + CenterX + 4.7f, centerY + CenterYOffset + 4.7f),
            paint,
            stroke);
    }

    private static string JoinNameHints(string? first, string? second)
    {
        if (string.IsNullOrEmpty(first))
        {
            return second ?? string.Empty;
        }

        return string.IsNullOrEmpty(second) ? first! : first + " · " + second;
    }

    private void DrawHoverTooltip(
        DrawingContext dc,
        TextEngine engine,
        ProcessTablePalette palette,
        ProcessTable table,
        ProcessViewRow viewRow,
        float nameX,
        float rowTop,
        float rowHeight,
        float viewportWidth,
        float viewportHeight)
    {
        ProcessRowView row = viewRow.Row;
        string title = ProcessNameUi.Title(row);
        string? exeHint = ProcessNameUi.ExeHint(row);
        string? searchHint = ProcessNameUi.SearchHint(viewRow, table.SearchText);
        string? excerpt = null;
        if (searchHint is not null)
        {
            ProcessRowView source = viewRow.SearchMatchSource.IsValid ? viewRow.SearchMatchSource : row;
            excerpt = ProcessViewLogic.SearchMatchExcerpt(source, viewRow.SearchMatchField, table.SearchText);
        }

        string displayTitle = exeHint is null ? title : title + " (" + exeHint + ")";
        bool hasPath = !string.IsNullOrWhiteSpace(row.Path);
        string pathText = hasPath ? row.Path! : Loc.T("路径不可用");
        string meta = BuildHoverMeta(viewRow, row);
        string rightText = viewRow.IsGroup
            ? string.Create(CultureInfo.InvariantCulture, $"{viewRow.ChildCount} ") + Loc.T("个进程")
            : "PID " + row.Pid.ToString(CultureInfo.InvariantCulture);
        table.LastHoverTooltipText = displayTitle + "\n" + pathText + "\n" + meta + "\n" + rightText
            + (searchHint is null ? string.Empty : "\n" + Loc.T("搜索命中：") + searchHint + (string.IsNullOrEmpty(excerpt) ? string.Empty : "\n" + excerpt));

        const float PadX = 12f;
        const float PadY = 10f;
        const float LineGap = 4f;
        const float SectionGap = 7f;
        const float RightGap = 14f;
        float maxWidth = Math.Min(520f, Math.Max(200f, viewportWidth - 24f));
        float textWidth = Math.Max(120f, maxWidth - PadX * 2f);
        TextLayout rightLayout = Layout(engine, rightText, StyleTooltipMeta, 150f);
        float titleWidth = Math.Max(60f, textWidth - rightLayout.Width - RightGap);
        TextLayout titleLayout = Layout(engine, displayTitle, StyleTooltipTitle, titleWidth);
        TextLayout pathLayout = Layout(engine, pathText, StyleTooltipPath, textWidth);
        TextLayout? metaLayout = meta.Length == 0 ? null : Layout(engine, meta, StyleTooltipMeta, textWidth);
        string? searchTitle = searchHint is null ? null : Loc.T("搜索命中：") + searchHint;
        TextLayout? searchTitleLayout = searchTitle is null ? null : Layout(engine, searchTitle, StyleTooltipMeta, textWidth);
        TextLayout? excerptLayout = string.IsNullOrEmpty(excerpt) ? null : Layout(engine, excerpt!, StyleTooltipBody, textWidth);

        float contentWidth = Math.Max(titleLayout.Width + RightGap + rightLayout.Width, pathLayout.Width);
        if (metaLayout is not null)
        {
            contentWidth = Math.Max(contentWidth, metaLayout.Width);
        }

        if (searchTitleLayout is not null)
        {
            contentWidth = Math.Max(contentWidth, searchTitleLayout.Width);
        }

        if (excerptLayout is not null)
        {
            contentWidth = Math.Max(contentWidth, excerptLayout.Width);
        }

        float boxWidth = Math.Min(maxWidth, Math.Max(220f, contentWidth + PadX * 2f));
        float boxHeight = PadY * 2f + titleLayout.Height + LineGap + pathLayout.Height;
        if (metaLayout is not null)
        {
            boxHeight += LineGap + metaLayout.Height;
        }

        if (searchTitleLayout is not null)
        {
            boxHeight += SectionGap + searchTitleLayout.Height;
            if (excerptLayout is not null)
            {
                boxHeight += LineGap + excerptLayout.Height;
            }
        }

        float left = Math.Clamp(nameX + 14f, 8f, Math.Max(8f, viewportWidth - boxWidth - 8f));
        float below = rowTop + rowHeight + 6f;
        float above = rowTop - boxHeight - 6f;
        float top = below + boxHeight <= viewportHeight - 6f ? below : above;
        top = Math.Clamp(top, 6f, Math.Max(6f, viewportHeight - boxHeight - 6f));
        var box = new Rect(left, top, boxWidth, boxHeight);
        dc.FillRoundRect(new RoundRect(box, 8f), palette.TooltipBg);
        dc.StrokeRoundRect(new RoundRect(box, 8f), palette.TooltipBorder, new Stroke(1f));

        float textX = left + PadX;
        float cursorY = top + PadY;
        dc.PaintLayout(titleLayout, new Point(textX, cursorY), palette.Fg);
        dc.PaintLayout(rightLayout, new Point(left + boxWidth - PadX - rightLayout.Width, cursorY + (titleLayout.Height - rightLayout.Height) * 0.5f), palette.MutedFg);
        cursorY += titleLayout.Height + LineGap;
        dc.PaintLayout(pathLayout, new Point(textX, cursorY), hasPath ? palette.Fg2 : palette.MutedFg);
        cursorY += pathLayout.Height;
        if (metaLayout is not null)
        {
            cursorY += LineGap;
            dc.PaintLayout(metaLayout, new Point(textX, cursorY), palette.MutedFg);
            cursorY += metaLayout.Height;
        }

        if (searchTitleLayout is not null)
        {
            cursorY += SectionGap;
            dc.PaintLayout(searchTitleLayout, new Point(textX, cursorY), palette.Primary);
            cursorY += searchTitleLayout.Height;
            if (excerptLayout is not null)
            {
                cursorY += LineGap;
                dc.PaintLayout(excerptLayout, new Point(textX, cursorY), palette.Fg2);
            }
        }
    }

    private static string BuildHoverMeta(ProcessViewRow viewRow, ProcessRowView row)
    {
        var parts = new List<string>(7);
        if (!viewRow.IsGroup && !string.IsNullOrWhiteSpace(row.UserName))
        {
            parts.Add(Loc.T("用户") + " " + row.UserName);
        }

        if (row.MemoryBytes is { } memory)
        {
            parts.Add(Loc.T("内存") + " " + MetricFormatter.FormatProcessMemory(memory));
        }

        if (row.CpuPercent is { } cpu)
        {
            parts.Add("CPU " + MetricFormatter.FormatPercent(cpu));
        }

        if (row.IsProtected)
        {
            parts.Add(Loc.T("受保护"));
        }

        if (row.IsEfficiencyMode)
        {
            parts.Add(Loc.T("效率模式"));
        }

        if (row.IsSuspended)
        {
            parts.Add(Loc.T("已挂起"));
        }
        else if (string.Equals(row.Status, "无响应", StringComparison.Ordinal))
        {
            parts.Add(Loc.T("无响应"));
        }

        if (row.IsElevated)
        {
            parts.Add(Loc.T("管理员"));
        }

        if (row.Is32Bit)
        {
            parts.Add(Loc.T("32 位"));
        }

        return string.Join(" · ", parts);
    }

    private float DrawBitnessBadge(
        DrawingContext dc,
        TextEngine engine,
        ProcessTablePalette palette,
        float cellX,
        float cursorX,
        float centerY,
        float width,
        float rightReserve)
    {
        string text = Loc.T("32 位");
        TextLayout textLayout = Layout(engine, text, StyleStatus, 48f);
        float badgeWidth = Math.Min(textLayout.Width + 10f, 56f);
        const float badgeHeight = 16f;
        if (cursorX + badgeWidth > width - rightReserve)
        {
            return cursorX;
        }

        var rect = new Rect(cellX + cursorX, centerY - badgeHeight * 0.5f, badgeWidth, badgeHeight);
        dc.FillRoundRect(new RoundRect(rect, 4f), palette.Muted);
        dc.PaintLayout(textLayout, new Point(cellX + cursorX + 5f, centerY - textLayout.Height * 0.5f), palette.MutedFg);
        return cursorX + badgeWidth + 5f;
    }

    private static void DrawMoreButton(DrawingContext dc, ProcessTablePalette palette, float cellX, float nameWidth, float centerY)
    {
        const float buttonSize = 24f;
        const float margin = 6f;
        float buttonX = Math.Max(cellX + 4f, cellX + nameWidth - margin - buttonSize);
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
                DrawNumericCell(dc, engine, palette, CellText(key, row, table, totalMemory), row.CpuPercent, gradient, maxHeatValue, x, y, width, rowHeight);
                break;
            case ProcessColumnKey.CpuUtility:
                DrawNumericCell(dc, engine, palette, CellText(key, row, table, totalMemory), row.CpuUtilityPercent, gradient, maxHeatValue, x, y, width, rowHeight);
                break;
            case ProcessColumnKey.Memory:
                if (table.ResourcePercentMode)
                {
                    double? percent = ProcessCellFormatter.Percent(row.MemoryBytes, totalMemory);
                    DrawNumericCell(dc, engine, palette, CellText(key, row, table, totalMemory), percent, gradient, maxHeatValue, x, y, width, rowHeight);
                }
                else
                {
                    DrawNumericCell(dc, engine, palette, CellText(key, row, table, totalMemory), row.MemoryBytes, gradient, maxHeatValue, x, y, width, rowHeight);
                }

                break;
            case ProcessColumnKey.Disk:
                if (table.ResourcePercentMode)
                {
                    double? percent = ProcessCellFormatter.Percent(row.DiskBytesPerSecond, table.TotalDiskBytesPerSecond);
                    DrawNumericCell(dc, engine, palette, CellText(key, row, table, totalMemory), percent, gradient, maxHeatValue, x, y, width, rowHeight);
                }
                else
                {
                    DrawNumericCell(dc, engine, palette, CellText(key, row, table, totalMemory), row.DiskBytesPerSecond, gradient, maxHeatValue, x, y, width, rowHeight);
                }

                break;
            case ProcessColumnKey.Network:
                if (table.ResourcePercentMode)
                {
                    double? percent = ProcessCellFormatter.Percent(row.NetworkMbps, table.TotalNetworkMbps);
                    DrawNumericCell(dc, engine, palette, CellText(key, row, table, totalMemory), percent, gradient, maxHeatValue, x, y, width, rowHeight);
                }
                else
                {
                    DrawNumericCell(dc, engine, palette, CellText(key, row, table, totalMemory), row.NetworkMbps, gradient, maxHeatValue, x, y, width, rowHeight);
                }

                break;
            case ProcessColumnKey.Gpu:
                DrawNumericCell(dc, engine, palette, CellText(key, row, table, totalMemory), row.GpuPercent, gradient, maxHeatValue, x, y, width, rowHeight);
                break;
            default:
                {
                    string text = CellText(key, row, table, totalMemory);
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

    private double GetMaxHeatValue(
        ProcessTable table,
        ProcessViewRow[] rows,
        ProcessColumnKey key,
        bool percentMode,
        double totalMemory,
        double totalDisk,
        double totalNetwork)
    {
        if (_heatCached
            && ReferenceEquals(_heatRows, rows)
            && _heatKey == key
            && _heatPercentMode == percentMode
            && _heatTotalMemory.Equals(totalMemory)
            && _heatTotalDisk.Equals(totalDisk)
            && _heatTotalNetwork.Equals(totalNetwork))
        {
            return _heatMaxValue;
        }

        double max = 0;
        for (int i = 0; i < rows.Length; i++)
        {
            if (rows[i].IsSection)
            {
                continue;
            }

            double value = HeatValue(rows[i].Row, key, percentMode, totalMemory, totalDisk, totalNetwork);
            if (value > max)
            {
                max = value;
            }
        }

        _heatCached = true;
        _heatRows = rows;
        _heatKey = key;
        _heatPercentMode = percentMode;
        _heatTotalMemory = totalMemory;
        _heatTotalDisk = totalDisk;
        _heatTotalNetwork = totalNetwork;
        _heatMaxValue = max;
        return max;
    }

    private string CellText(ProcessColumnKey key, ProcessRowView row, ProcessTable table, double totalMemory)
    {
        bool percent = table.ResourcePercentMode;
        var cacheKey = new CellTextKey(row.Key, row.Name, key, percent);
        if (_cellTextCache.TryGetValue(cacheKey, out string? cached))
        {
            return cached;
        }

        string text = key switch
        {
            ProcessColumnKey.Cpu => MetricFormatter.FormatPercent(row.CpuPercent),
            ProcessColumnKey.CpuUtility => MetricFormatter.FormatPercent(row.CpuUtilityPercent),
            ProcessColumnKey.Memory => percent
                ? MetricFormatter.FormatPercent(ProcessCellFormatter.Percent(row.MemoryBytes, totalMemory))
                : MetricFormatter.FormatProcessMemory(row.MemoryBytes),
            ProcessColumnKey.Disk => percent
                ? MetricFormatter.FormatPercent(ProcessCellFormatter.Percent(row.DiskBytesPerSecond, table.TotalDiskBytesPerSecond))
                : MetricFormatter.FormatBytesPerSecond(row.DiskBytesPerSecond),
            ProcessColumnKey.Network => percent
                ? MetricFormatter.FormatPercent(ProcessCellFormatter.Percent(row.NetworkMbps, table.TotalNetworkMbps))
                : MetricFormatter.FormatNetworkRate(row.NetworkMbps),
            ProcessColumnKey.Gpu => MetricFormatter.FormatPercent(row.GpuPercent),
            _ => ProcessCellFormatter.Text(
                key,
                row,
                percent ? ResourceDisplayMode.Percent : ResourceDisplayMode.Actual,
                totalMemory,
                table.TotalDiskBytesPerSecond,
                table.TotalNetworkMbps),
        };

        if (_cellTextCache.Count >= 2048)
        {
            _cellTextCache.Clear();
        }

        _cellTextCache[cacheKey] = text;
        return text;
    }

    private readonly record struct CellTextKey(ProcessKey ProcessKey, string Name, ProcessColumnKey Column, bool Percent);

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
