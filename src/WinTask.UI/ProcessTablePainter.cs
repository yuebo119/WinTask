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
                min[i] = ProcessColumnLayout.AutoMinNameWidth;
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

    public Color BitnessBg { get; init; }

    public Color BitnessBorder { get; init; }

    public Color Border { get; init; }

    public Color BorderSubtle { get; init; }

    public Color Primary { get; init; }

    public Color Hover { get; init; }

    public Color Selected { get; init; }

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
                Selected = dark ? Color.FromRgb(52, 61, 85) : Color.FromRgb(238, 240, 255),
            },
            AccentColor.Teal => palette with
            {
                Accent = accent,
                Primary = dark ? Color.FromRgb(94, 234, 212) : Color.FromRgb(13, 148, 136),
                Selected = dark ? Color.FromRgb(43, 67, 63) : Color.FromRgb(230, 247, 245),
            },
            AccentColor.Rose => palette with
            {
                Accent = accent,
                Primary = dark ? Color.FromRgb(251, 113, 133) : Color.FromRgb(225, 29, 72),
                Selected = dark ? Color.FromRgb(72, 50, 61) : Color.FromRgb(253, 238, 241),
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
        BitnessBg = Color.FromRgb(244, 244, 245),
        BitnessBorder = Color.FromRgb(228, 228, 231),
        Border = Color.FromRgb(220, 220, 222),
        BorderSubtle = Color.FromRgba(0, 0, 0, 14),
        Primary = Color.FromRgb(59, 130, 246),
        Hover = Color.FromRgb(237, 237, 238),
        Selected = Color.FromRgb(237, 242, 251),
        SectionBg = Color.FromRgb(250, 250, 250),
        HeatLowBg = Color.FromRgba(250, 204, 21, 36),
        HeatMidBg = Color.FromRgba(250, 204, 21, 61),
        HeatHighBg = Color.FromRgba(249, 115, 22, 51),
        HeatCriticalBg = Color.FromRgba(239, 68, 68, 56),
        HeatFg = Color.FromRgb(59, 60, 66),
        Success = Color.FromRgb(22, 163, 74),
        SuccessSoft = Color.FromRgba(22, 163, 74, 26),
        SuccessBorder = Color.FromRgba(22, 163, 74, 56),
        Danger = Color.FromRgb(159, 74, 67),
        DangerSoft = Color.FromRgba(159, 74, 67, 26),
        DangerBorder = Color.FromRgba(159, 74, 67, 61),
        TooltipBg = Color.FromRgb(255, 255, 255),
        TooltipBorder = Color.FromRgb(216, 219, 226),
    };

    private static readonly ProcessTablePalette Dark = new()
    {
        CardBg = Color.FromRgb(43, 43, 45),
        Fg = Color.FromRgb(237, 237, 240),
        Fg2 = Color.FromRgb(212, 212, 217),
        Muted = Color.FromRgb(52, 52, 55),
        MutedFg = Color.FromRgb(169, 169, 177),
        Muted2 = Color.FromRgb(133, 133, 142),
        BitnessBg = Color.FromRgb(48, 48, 51),
        BitnessBorder = Color.FromRgb(61, 61, 64),
        Border = Color.FromRgb(85, 85, 90),
        BorderSubtle = Color.FromRgb(61, 61, 64),
        Primary = Color.FromRgb(122, 169, 255),
        Hover = Color.FromRgb(57, 57, 60),
        Selected = Color.FromRgb(54, 70, 90),
        SectionBg = Color.FromRgb(43, 43, 45),
        HeatLowBg = Color.FromRgba(250, 204, 21, 22),
        HeatMidBg = Color.FromRgba(250, 204, 21, 38),
        HeatHighBg = Color.FromRgba(249, 115, 22, 50),
        HeatCriticalBg = Color.FromRgba(239, 68, 68, 66),
        HeatFg = Color.FromRgb(240, 240, 242),
        Success = Color.FromRgb(95, 208, 138),
        SuccessSoft = Color.FromRgba(95, 208, 138, 36),
        SuccessBorder = Color.FromRgba(95, 208, 138, 71),
        Danger = Color.FromRgb(217, 154, 147),
        DangerSoft = Color.FromRgba(217, 154, 147, 31),
        DangerBorder = Color.FromRgba(217, 154, 147, 66),
        TooltipBg = Color.FromRgb(61, 61, 64),
        TooltipBorder = Color.FromRgb(85, 85, 90),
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
        BitnessBg = Light.BitnessBg,
        BitnessBorder = Light.BitnessBorder,
        Border = Color.FromRgb(0, 0, 0),
        BorderSubtle = Light.BorderSubtle,
        Primary = Light.Primary,
        Hover = Color.FromRgba(0, 0, 0, 20),
        Selected = Color.FromRgba(0, 0, 255, 41),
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
        BitnessBg = Dark.BitnessBg,
        BitnessBorder = Dark.BitnessBorder,
        Border = Color.FromRgb(255, 255, 255),
        BorderSubtle = Dark.BorderSubtle,
        Primary = Dark.Primary,
        Hover = Color.FromRgba(255, 255, 255, 31),
        Selected = Color.FromRgba(147, 197, 253, 71),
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
    private const byte StyleGroupName = 1;
    private const byte StyleStatus = 2;
    private const byte StyleBadge = 3;
    private const byte StyleGlyph = 4;
    private const byte StyleTooltipTitle = 5;
    private const byte StyleTooltipBody = 6;
    private const byte StyleTooltipPath = 7;
    private const byte StyleTooltipMeta = 8;
    private const byte StyleSectionName = 9;
    private const byte StyleBitness = 10;
    private const float BitnessBadgeReserve = 46f;
    private const float BitnessBadgeHeight = 15f;
    private const float BitnessBadgePadX = 4f;
    private const float BitnessBadgeGap = 4f;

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
        SingleLine(13f, FontWeight.SemiBold),
        SingleLine(12f, FontWeight.Normal),
        SingleLine(12f, FontWeight.Medium),
        SingleLine(11f, FontWeight.Bold),
        SingleLine(12.5f, FontWeight.SemiBold),
        Wrapped(11.5f, FontWeight.Normal, 2),
        MonoWrapped(11f, FontWeight.Normal, 2),
        SingleLine(11f, FontWeight.Normal),
        SingleLine(13.5f, FontWeight.SemiBold),
        SingleLine(10f, FontWeight.SemiBold),
    ];

    private readonly Dictionary<TextKey, TextLayout> _textCache = new();
    private readonly Queue<TextKey> _textOrder = new();
    private readonly Dictionary<CellTextKey, string> _cellTextCache = new();
    private readonly Queue<CellTextKey> _cellTextOrder = new();
    private const int MaxCellTextCacheEntries = 2048;
    private string? _cellCulture;
    private TextEngine? _engine;
    private int _paintedRows;
    private int _paintedHeatCells;
    private int _paintedImages;
    private int _paintedGlyphs;
    private bool _cacheEnglish;
    private bool _cacheSensitive;
    private int _cacheViewVersion = -1;
    private int _lastSectionDraggedCells;
    private int _lastDataDraggedCells;
    private double _lastDragOffset;

    internal int LastSectionDraggedCells => _lastSectionDraggedCells;

    internal int LastDataDraggedCells => _lastDataDraggedCells;

    internal double LastDragOffsetX => _lastDragOffset;

    internal int TextCacheCount => _textCache.Count;

    internal int CellTextCacheCount => _cellTextCache.Count;

    internal bool CacheUsesEnglish => _cacheEnglish;

    internal bool CacheUsesSensitive => _cacheSensitive;

    internal int CacheViewVersion => _cacheViewVersion;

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
        bool english = Loc.IsEnglish;
        bool sensitive = SensitiveDisplay.IsVisible(table.Model);
        int viewVersion = table.BuildCount;
        if (english != _cacheEnglish || sensitive != _cacheSensitive || viewVersion != _cacheViewVersion)
        {
            _cacheEnglish = english;
            _cacheSensitive = sensitive;
            _cacheViewVersion = viewVersion;
            _textCache.Clear();
            _textOrder.Clear();
            _cellTextCache.Clear();
            _cellTextOrder.Clear();
        }

        dc.FillRect(box, palette.CardBg);
        table.LastHoverTooltipText = string.Empty;
        _paintedRows = 0;
        _paintedHeatCells = 0;
        _paintedImages = 0;
        _paintedGlyphs = 0;
        _lastSectionDraggedCells = 0;
        _lastDataDraggedCells = 0;
        _lastDragOffset = table.DragColumnOffsetX;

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

        string culture = CultureInfo.CurrentCulture.Name;
        if (!string.Equals(_cellCulture, culture, StringComparison.Ordinal))
        {
            _cellCulture = culture;
            _cellTextCache.Clear();
            _cellTextOrder.Clear();
        }

        float viewportWidthF = viewportWidth;
        ProcessColumnKey? dragKey = table.DragColumnKey;
        double dragOffsetX = table.DragColumnOffsetX;

        for (int rowIndex = first; rowIndex <= last; rowIndex++)
        {
            _paintedRows++;
            ProcessViewRow viewRow = rows[rowIndex];
            ProcessRowView row = viewRow.Row;
            float y = (float)(rowIndex * (double)rowHeight - scrollY);
            float rowHeightF = rowHeight;
            bool isSelected = viewRow.IsProcess && selected.Contains(row.Key);
            bool isHovered = !viewRow.IsSection && rowIndex == hoverIndex;
            Color rowBg = isSelected ? palette.Selected : isHovered ? palette.Hover : viewRow.IsSection ? palette.SectionBg : palette.CardBg;

            if (!rowBg.Equals(palette.CardBg))
            {
                dc.FillRect(new Rect(0, y, viewportWidthF, rowHeightF), rowBg);
            }

            if (viewRow.IsSection)
            {
                double sectionContentX = 0d;
                double sectionDragPreviewX = 0d;
                double sectionDragWidth = 0d;
                for (int c = 0; c < columns.Count; c++)
                {
                    ProcessColumnKey key = columns[c];
                    double columnWidth = c < layout.Widths.Length ? layout.Widths[c] : 0d;
                    if (dragKey is { } dragged && key == dragged)
                    {
                        sectionDragPreviewX = sectionContentX;
                        sectionDragWidth = columnWidth;
                    }
                    else if (columnWidth > 0 && sectionContentX < viewportWidth)
                    {
                        DrawSectionCell(dc, engine, palette, table, viewRow, key, row, sectionContentX, y, columnWidth, rowHeightF, totalMemory, isSelected, isHovered);
                    }

                    sectionContentX += columnWidth;
                }

                if (dragKey is { } activeSectionDrag && sectionDragWidth > 0)
                {
                    double sectionDragX = sectionDragPreviewX + dragOffsetX;
                    if (sectionDragX < viewportWidth)
                    {
                        var dragRect = new Rect((float)sectionDragX, y, (float)sectionDragWidth, rowHeightF);
                        dc.FillRect(dragRect, rowBg);
                        DrawSectionCell(dc, engine, palette, table, viewRow, activeSectionDrag, row, sectionDragX, y, sectionDragWidth, rowHeightF, totalMemory, isSelected, isHovered);
                        _lastSectionDraggedCells++;
                    }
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
                        DrawDataCell(dc, engine, palette, key, row, visualX, y, (float)columnWidth, rowHeightF, totalMemory, table);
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
                        DrawDataCell(dc, engine, palette, activeDrag, row, dragX, y, (float)dragWidth, rowHeightF, totalMemory, table);
                    }

                    _lastDataDraggedCells++;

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

        int hoverCardRow = table.HoverCardRowIndex;
        float hoverCardOpacity = table.HoverCardOpacity;
        if (hoverCardRow >= 0 && hoverCardRow < rows.Length && table.DragColumnKey is null && hoverCardOpacity > 0.01f)
        {
            ProcessViewRow hovered = rows[hoverCardRow];
            if (!hovered.IsSection)
            {
                DrawHoverTooltip(dc, engine, palette, table, hovered, table.HoverCardPointer, hoverCardOpacity, viewportWidth, viewportHeight);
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
            DrawSectionHeader(dc, engine, palette, viewRow, cellX, centerY, width);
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
        Bitmap? bitmap = table.Model?.Icons.GetBitmap(viewRow.IconKey, row.Name, viewRow.Row.PackageLogoPath ?? row.PackageLogoPath ?? row.Path);
        if (bitmap is not null && !bitmap.IsDisposed)
        {
            _paintedImages++;
            dc.DrawImage(bitmap, new Rect(cellX + x, iconY, iconSize, iconSize), ImageSampling.Linear);
        }
        else
        {
            _paintedGlyphs++;
            int colorIndex = WtIcons.AppColorIndex(row.Name, groupKey: viewRow.IconColorKey ?? viewRow.GroupKey);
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
                remaining -= BitnessBadgeReserve;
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
            primaryAvailable = show32Bit ? Math.Max(8f, available - BitnessBadgeReserve) : available;
        }

        Color nameColor = viewRow.IsGroup ? palette.Fg : palette.Fg2;
        TextLayout nameLayout = Layout(engine, title, viewRow.IsGroup ? StyleGroupName : StyleBody, primaryAvailable);
        dc.PaintLayout(nameLayout, new Point(cellX + x, centerY - nameLayout.Height * 0.5f), nameColor);
        float cursorX = x + Math.Min(nameLayout.Width, primaryAvailable) + BitnessBadgeGap;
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
                DrawMoreButton(dc, palette, cellX, width, centerY, isHovered);
            }
        }
    }

    private void DrawSectionHeader(
        DrawingContext dc,
        TextEngine engine,
        ProcessTablePalette palette,
        ProcessViewRow viewRow,
        float cellX,
        float centerY,
        float width)
    {
        float cx = cellX + 10f;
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

        string countText = viewRow.ChildCount.ToString(CultureInfo.InvariantCulture);
        TextLayout countLayout = Layout(engine, countText, StyleStatus, 32f);
        float pillWidth = Math.Max(22f, countLayout.Width + 12f);
        float maxLabelWidth = Math.Max(8f, width - 10f - 28f - pillWidth - 12f);
        TextLayout labelLayout = Layout(engine, Loc.T(viewRow.Row.Name), StyleSectionName, maxLabelWidth);
        float labelX = cellX + 28f;
        dc.PaintLayout(labelLayout, new Point(labelX, centerY - labelLayout.Height * 0.5f), palette.Fg);
        float pillX = labelX + labelLayout.Width + 8f;
        const float pillHeight = 18f;
        var pill = new Rect(pillX, centerY - (pillHeight * 0.5f), pillWidth, pillHeight);
        dc.FillRoundRect(new RoundRect(pill, 9f), palette.Muted);
        if (palette.HighContrast)
        {
            dc.StrokeRoundRect(new RoundRect(pill, 9f), palette.Border, new Stroke(1.5f));
        }

        dc.PaintLayout(countLayout, new Point(pillX + ((pillWidth - countLayout.Width) * 0.5f), centerY - countLayout.Height * 0.5f), palette.Fg2);
    }

    private float DrawSearchHitChip(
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
        Point pointer,
        float opacity,
        float viewportWidth,
        float viewportHeight)
    {
        ProcessRowView row = viewRow.Row;
        string title = ProcessNameUi.Title(row);
        string? exeHint = ProcessNameUi.ExeHint(row);
        string? searchHint = ProcessNameUi.SearchHint(viewRow, table.SearchText);
        bool showSensitive = SensitiveDisplay.IsVisible(table.Model);
        string? excerpt = null;
        if (searchHint is not null)
        {
            bool sensitiveField = viewRow.SearchMatchField is ProcessSearchMatchField.Path or ProcessSearchMatchField.CommandLine or ProcessSearchMatchField.UserName;
            if (showSensitive || !sensitiveField)
            {
                ProcessRowView source = viewRow.SearchMatchSource.IsValid ? viewRow.SearchMatchSource : row;
                excerpt = ProcessViewLogic.SearchMatchExcerpt(source, viewRow.SearchMatchField, table.SearchText);
            }
        }

        string displayTitle = exeHint is null ? title : title + " (" + exeHint + ")";
        bool hasPath = !string.IsNullOrWhiteSpace(row.Path);
        string pathText = hasPath ? SensitiveDisplay.Text(showSensitive, row.Path!) : Loc.T("路径不可用");
        string meta = BuildHoverMeta(viewRow, row, showSensitive);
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

        const float PointerGapX = 16f;
        const float PointerGapY = 18f;
        float left = pointer.X + PointerGapX;
        if (left + boxWidth > viewportWidth - 8f)
        {
            left = pointer.X - PointerGapX - boxWidth;
        }

        float top = pointer.Y + PointerGapY;
        if (top + boxHeight > viewportHeight - 8f)
        {
            top = pointer.Y - PointerGapY - boxHeight;
        }

        left = Math.Clamp(left, 8f, Math.Max(8f, viewportWidth - boxWidth - 8f));
        top = Math.Clamp(top, 8f, Math.Max(8f, viewportHeight - boxHeight - 8f));
        var box = new Rect(left, top, boxWidth, boxHeight);
        Color fg = palette.Fg.WithAlpha(opacity);
        Color fg2 = palette.Fg2.WithAlpha(opacity);
        Color mutedFg = palette.MutedFg.WithAlpha(opacity);
        Color primary = palette.Primary.WithAlpha(opacity);
        dc.FillRoundRect(new RoundRect(box, 8f), palette.TooltipBg.WithAlpha(opacity));
        dc.StrokeRoundRect(new RoundRect(box, 8f), palette.TooltipBorder.WithAlpha(opacity), new Stroke(1f));

        float textX = left + PadX;
        float cursorY = top + PadY;
        dc.PaintLayout(titleLayout, new Point(textX, cursorY), fg);
        dc.PaintLayout(rightLayout, new Point(left + boxWidth - PadX - rightLayout.Width, cursorY + (titleLayout.Height - rightLayout.Height) * 0.5f), mutedFg);
        cursorY += titleLayout.Height + LineGap;
        dc.PaintLayout(pathLayout, new Point(textX, cursorY), hasPath ? fg2 : mutedFg);
        cursorY += pathLayout.Height;
        if (metaLayout is not null)
        {
            cursorY += LineGap;
            dc.PaintLayout(metaLayout, new Point(textX, cursorY), mutedFg);
            cursorY += metaLayout.Height;
        }

        if (searchTitleLayout is not null)
        {
            cursorY += SectionGap;
            dc.PaintLayout(searchTitleLayout, new Point(textX, cursorY), primary);
            cursorY += searchTitleLayout.Height;
            if (excerptLayout is not null)
            {
                cursorY += LineGap;
                dc.PaintLayout(excerptLayout, new Point(textX, cursorY), fg2);
            }
        }
    }

    private static string BuildHoverMeta(ProcessViewRow viewRow, ProcessRowView row, bool showSensitive)
    {
        var parts = new List<string>(5);
        if (!viewRow.IsGroup && !string.IsNullOrWhiteSpace(row.UserName))
        {
            parts.Add(Loc.T("用户") + " " + SensitiveDisplay.Text(showSensitive, row.UserName));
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
        TextLayout textLayout = Layout(engine, text, StyleBitness, 48f);
        float badgeWidth = Math.Min(textLayout.Width + (BitnessBadgePadX * 2f), 48f);
        if (cursorX + badgeWidth > width - rightReserve)
        {
            return cursorX;
        }

        var rect = new Rect(cellX + cursorX, centerY - (BitnessBadgeHeight * 0.5f), badgeWidth, BitnessBadgeHeight);
        var round = new RoundRect(rect, 3f);
        dc.FillRoundRect(round, palette.BitnessBg);
        dc.StrokeRoundRect(round, palette.HighContrast ? palette.Border : palette.BitnessBorder, new Stroke(palette.HighContrast ? 1.5f : 1f));
        dc.PaintLayout(
            textLayout,
            new Point(cellX + cursorX + BitnessBadgePadX, centerY - (textLayout.Height * 0.5f)),
            palette.MutedFg);
        return cursorX + badgeWidth + 5f;
    }

    private static void DrawMoreButton(DrawingContext dc, ProcessTablePalette palette, float cellX, float nameWidth, float centerY, bool emphasized)
    {
        const float dotSize = 2.6f;
        const float spacing = 5f;
        float centerX = cellX + nameWidth - 18f;
        Color dotColor = emphasized ? palette.Fg2 : palette.MutedFg;
        for (int i = -1; i <= 1; i++)
        {
            float x = centerX + (i * spacing) - (dotSize * 0.5f);
            var dot = new Rect(x, centerY - (dotSize * 0.5f), dotSize, dotSize);
            dc.FillRoundRect(new RoundRect(dot, dotSize * 0.5f), dotColor);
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
        switch (key)
        {
            case ProcessColumnKey.Status:
                DrawStatusCell(dc, engine, palette, row.Status, x, y, width, rowHeight);
                break;
            case ProcessColumnKey.Power:
                DrawPowerCell(dc, engine, palette, row.Power, x, y, width, rowHeight);
                break;
            case ProcessColumnKey.Cpu:
                DrawNumericCell(dc, engine, palette, CellText(key, row, table, totalMemory), row.CpuPercent, ProcessColumnKey.Cpu, row.CpuPercent, totalMemory, x, y, width, rowHeight);
                break;
            case ProcessColumnKey.CpuUtility:
                DrawNumericCell(dc, engine, palette, CellText(key, row, table, totalMemory), row.CpuUtilityPercent, ProcessColumnKey.CpuUtility, row.CpuUtilityPercent, totalMemory, x, y, width, rowHeight);
                break;
            case ProcessColumnKey.Memory:
                {
                    double? display = table.ResourcePercentMode
                        ? ProcessCellFormatter.Percent(row.MemoryBytes, totalMemory)
                        : row.MemoryBytes;
                    DrawNumericCell(dc, engine, palette, CellText(key, row, table, totalMemory), display, ProcessColumnKey.Memory, row.MemoryBytes, totalMemory, x, y, width, rowHeight);
                    break;
                }
            case ProcessColumnKey.Disk:
                // Disk stays real read+write throughput in both modes; heat map classifies the actual rate.
                DrawNumericCell(dc, engine, palette, CellText(key, row, table, totalMemory), row.DiskBytesPerSecond, ProcessColumnKey.Disk, row.DiskBytesPerSecond, totalMemory, x, y, width, rowHeight);
                break;
            case ProcessColumnKey.Network:
                {
                    double? display = table.ResourcePercentMode
                        ? ProcessCellFormatter.Percent(row.NetworkMbps, table.TotalNetworkCapacityMbps)
                        : row.NetworkMbps;
                    DrawNumericCell(dc, engine, palette, CellText(key, row, table, totalMemory), display, ProcessColumnKey.Network, row.NetworkMbps, totalMemory, x, y, width, rowHeight);
                    break;
                }
            case ProcessColumnKey.Gpu:
                DrawNumericCell(dc, engine, palette, CellText(key, row, table, totalMemory), row.GpuPercent, ProcessColumnKey.Gpu, row.GpuPercent, totalMemory, x, y, width, rowHeight);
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

    private void DrawSectionMetricCell(
        DrawingContext dc,
        TextEngine engine,
        ProcessTablePalette palette,
        ProcessTable table,
        ProcessColumnKey key,
        ProcessRowView row,
        float x,
        float y,
        float width,
        float rowHeight,
        double totalMemory)
    {
        double? display = key switch
        {
            ProcessColumnKey.Cpu => row.CpuPercent,
            ProcessColumnKey.CpuUtility => row.CpuUtilityPercent,
            ProcessColumnKey.Memory => table.ResourcePercentMode
                ? ProcessCellFormatter.Percent(row.MemoryBytes, totalMemory)
                : row.MemoryBytes,
            ProcessColumnKey.Disk => row.DiskBytesPerSecond,
            ProcessColumnKey.Network => table.ResourcePercentMode
                ? ProcessCellFormatter.Percent(row.NetworkMbps, table.TotalNetworkCapacityMbps)
                : row.NetworkMbps,
            ProcessColumnKey.Gpu => row.GpuPercent,
            _ => null,
        };
        string text = CellText(key, row, table, totalMemory);
        float centerY = y + rowHeight * 0.5f;
        float maxText = Math.Max(8f, width - 20f);
        bool hasValue = display is > 0;
        TextLayout layout = Layout(engine, text, StyleBody, maxText);
        dc.PaintLayout(layout, new Point(x + width - 10f - layout.Width, centerY - layout.Height * 0.5f), hasValue ? palette.Fg2 : palette.Muted2);
    }

    private string CellText(ProcessColumnKey key, ProcessRowView row, ProcessTable table, double totalMemory)
    {
        bool percent = table.ResourcePercentMode;
        bool showSensitive = SensitiveDisplay.IsVisible(table.Model);
        double? number = null;
        double? number2 = 0;
        string? text = null;
        switch (key)
        {
            case ProcessColumnKey.Cpu:
                number = row.CpuPercent;
                break;
            case ProcessColumnKey.CpuUtility:
                number = row.CpuUtilityPercent;
                break;
            case ProcessColumnKey.Memory:
                number = row.MemoryBytes;
                number2 = percent ? totalMemory : 0;
                break;
            case ProcessColumnKey.Disk:
                number = row.DiskBytesPerSecond;
                break;
            case ProcessColumnKey.Network:
                number = row.NetworkMbps;
                number2 = percent ? table.TotalNetworkCapacityMbps : 0;
                break;
            case ProcessColumnKey.Gpu:
                number = row.GpuPercent;
                break;
            case ProcessColumnKey.Status:
                text = row.Status;
                break;
            case ProcessColumnKey.SessionId:
                number = row.SessionId;
                break;
            case ProcessColumnKey.Power:
                number = row.Power is { } powerLevel ? (int)powerLevel : null;
                break;
            case ProcessColumnKey.UserName:
                text = row.UserName;
                break;
            case ProcessColumnKey.Priority:
                number = row.PriorityClass;
                break;
            case ProcessColumnKey.Threads:
                number = row.ThreadCount;
                break;
            case ProcessColumnKey.Handles:
                number = row.HandleCount;
                break;
            case ProcessColumnKey.WorkingSet:
                number = row.WorkingSetBytes;
                break;
            case ProcessColumnKey.Commit:
                number = row.CommitBytes;
                break;
            case ProcessColumnKey.DiskRead:
                number = row.ReadBytesPerSecond;
                break;
            case ProcessColumnKey.DiskWrite:
                number = row.WriteBytesPerSecond;
                break;
            case ProcessColumnKey.NetworkSend:
                number = row.NetworkSendBytesPerSecond;
                break;
            case ProcessColumnKey.NetworkReceive:
                number = row.NetworkReceiveBytesPerSecond;
                break;
            case ProcessColumnKey.GpuEngine:
                text = row.GpuEngine;
                break;
            case ProcessColumnKey.GpuMemory:
                number = row.GpuDedicatedMemoryBytes;
                break;
            case ProcessColumnKey.CommandLine:
                text = row.CommandLine;
                break;
            case ProcessColumnKey.Publisher:
                text = row.Publisher;
                break;
            case ProcessColumnKey.Path:
                text = row.Path;
                break;
            case ProcessColumnKey.ParentPid:
                number = row.ParentPid;
                break;
            case ProcessColumnKey.Signature:
                text = row.Signature;
                break;
        }

        var cacheKey = new CellTextKey(
            row.Key,
            row.Name,
            key,
            percent,
            showSensitive,
            _cacheEnglish,
            _cacheViewVersion,
            number,
            number2,
            text);
        if (_cellTextCache.TryGetValue(cacheKey, out string? cached))
        {
            return cached;
        }

        string formatted = key switch
        {
            ProcessColumnKey.Cpu => MetricFormatter.FormatPercent(row.CpuPercent),
            ProcessColumnKey.CpuUtility => MetricFormatter.FormatPercent(row.CpuUtilityPercent),
            ProcessColumnKey.Memory => percent
                ? MetricFormatter.FormatPercent(ProcessCellFormatter.Percent(row.MemoryBytes, totalMemory))
                : MetricFormatter.FormatProcessMemory(row.MemoryBytes),
            ProcessColumnKey.Disk => MetricFormatter.FormatBytesPerSecond(row.DiskBytesPerSecond),
            ProcessColumnKey.Network => percent
                ? MetricFormatter.FormatPercent(ProcessCellFormatter.Percent(row.NetworkMbps, table.TotalNetworkCapacityMbps))
                : MetricFormatter.FormatNetworkRate(row.NetworkMbps),
            ProcessColumnKey.Gpu => MetricFormatter.FormatPercent(row.GpuPercent),
            _ => ProcessCellFormatter.Text(
                key,
                row,
                percent ? ResourceDisplayMode.Percent : ResourceDisplayMode.Actual,
                totalMemory,
                table.TotalNetworkCapacityMbps),
        };
        if (!showSensitive && key is ProcessColumnKey.Path or ProcessColumnKey.CommandLine or ProcessColumnKey.UserName)
        {
            formatted = SensitiveDisplay.Text(false, formatted);
        }

        // LRU-style bounded eviction instead of clearing the whole cache at a threshold: metric
        // values change every tick, so a full clear discarded still-reusable static cells too.
        while (_cellTextCache.Count >= MaxCellTextCacheEntries && _cellTextOrder.Count > 0)
        {
            CellTextKey oldest = _cellTextOrder.Dequeue();
            _cellTextCache.Remove(oldest);
        }

        _cellTextCache[cacheKey] = formatted;
        _cellTextOrder.Enqueue(cacheKey);
        return formatted;
    }

    private readonly record struct CellTextKey(
        ProcessKey ProcessKey,
        string Name,
        ProcessColumnKey Column,
        bool Percent,
        bool ShowSensitive,
        bool English,
        int ViewVersion,
        double? Number,
        double? Number2,
        string? Text);

    private static bool IsHeatColumn(ProcessColumnKey key) => key is ProcessColumnKey.Cpu or ProcessColumnKey.CpuUtility or ProcessColumnKey.Memory
        or ProcessColumnKey.Disk or ProcessColumnKey.Network or ProcessColumnKey.Gpu;

    private static Color HeatTint(ProcessColumnKey key, HeatLevel level, ProcessTablePalette palette)
    {
        (byte r, byte g, byte b) = key switch
        {
            ProcessColumnKey.Cpu or ProcessColumnKey.CpuUtility => ((byte)59, (byte)130, (byte)246),
            ProcessColumnKey.Memory => ((byte)139, (byte)92, (byte)246),
            ProcessColumnKey.Disk => ((byte)16, (byte)185, (byte)129),
            ProcessColumnKey.Network => ((byte)245, (byte)158, (byte)11),
            ProcessColumnKey.Gpu => ((byte)6, (byte)182, (byte)212),
            _ => ((byte)59, (byte)130, (byte)246),
        };
        double alpha = level switch
        {
            HeatLevel.Low => palette.IsDark ? 0.045 : 0.04,
            HeatLevel.Medium => palette.IsDark ? 0.075 : 0.075,
            HeatLevel.High => palette.IsDark ? 0.115 : 0.12,
            HeatLevel.Critical => palette.IsDark ? 0.17 : 0.17,
            _ => 0,
        };
        if (palette.HighContrast)
        {
            alpha = Math.Min(0.58, alpha + 0.05);
        }

        return Color.FromRgba(r, g, b, (byte)Math.Clamp((int)Math.Round(alpha * 255d), 0, 255));
    }

    private static void PaintHeatCell(DrawingContext dc, ProcessTablePalette palette, Rect rect, ProcessColumnKey key, HeatLevel level)
    {
        dc.FillRect(rect, HeatTint(key, level, palette));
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

    private void DrawSectionCell(
        DrawingContext dc,
        TextEngine engine,
        ProcessTablePalette palette,
        ProcessTable table,
        ProcessViewRow viewRow,
        ProcessColumnKey key,
        ProcessRowView row,
        double x,
        float y,
        double columnWidth,
        float rowHeight,
        double totalMemory,
        bool isSelected,
        bool isHovered)
    {
        float visualX = (float)x;
        if (key == ProcessColumnKey.Name)
        {
            DrawNameCell(dc, engine, palette, table, viewRow, visualX, y, (float)columnWidth, rowHeight, isSelected, isHovered);
        }
        else if (IsHeatColumn(key))
        {
            DrawSectionMetricCell(dc, engine, palette, table, key, row, visualX, y, (float)columnWidth, rowHeight, totalMemory);
        }
    }

    private void DrawNumericCell(
        DrawingContext dc,
        TextEngine engine,
        ProcessTablePalette palette,
        string text,
        double? value,
        ProcessColumnKey heatKey,
        double? heatValue,
        double totalMemory,
        float x,
        float y,
        float width,
        float rowHeight)
    {
        float centerY = y + rowHeight * 0.5f;
        bool hasValue = value is > 0;
        float maxText = Math.Max(8f, width - 20f);
        TextLayout layout = Layout(engine, text, StyleBody, maxText);
        float right = x + width - 10f;
        if (!hasValue)
        {
            dc.PaintLayout(layout, new Point(right - layout.Width, centerY - layout.Height * 0.5f), palette.Muted2);
            return;
        }

        HeatLevel level = heatValue is > 0 ? HeatMap.Classify(heatKey, heatValue, totalMemory) : HeatLevel.None;
        if (level != HeatLevel.None)
        {
            PaintHeatCell(dc, palette, new Rect(x, y, width, rowHeight), heatKey, level);
            _paintedHeatCells++;
            dc.PaintLayout(layout, new Point(right - layout.Width, centerY - layout.Height * 0.5f), palette.Fg2);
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
        TextLayout text = Layout(engine, label, StyleBody, maxText);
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
        var key = new TextKey(text, style, width, _cacheEnglish, _cacheSensitive, _cacheViewVersion);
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

    private readonly record struct TextKey(
        string Text,
        byte Style,
        int Width,
        bool English,
        bool ShowSensitive,
        int ViewVersion);
}

internal static class DrawingContextTextExtensions
{
    public static void PaintLayout(this DrawingContext dc, TextLayout layout, Point origin, Color color) =>
        layout.Paint(dc, origin, new Paint(color));
}
