using System;
using System.Collections.Generic;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Text;

namespace WinTask.UI;

/// <summary>Area/mini chart gradient paints and colors resolved from a series color, theme and plot height.</summary>
internal sealed class AreaChartStyle
{
    public AreaChartStyle(
        Paint strokePaint,
        Paint fillPaint,
        Color baseColor,
        Color topColor,
        Color midColor,
        Color bottomColor)
    {
        StrokePaint = strokePaint;
        FillPaint = fillPaint;
        BaseColor = baseColor;
        TopColor = topColor;
        MidColor = midColor;
        BottomColor = bottomColor;
    }

    public Paint StrokePaint { get; }

    public Paint FillPaint { get; }

    public Color BaseColor { get; }

    public Color TopColor { get; }

    public Color MidColor { get; }

    public Color BottomColor { get; }

    public long LastUse { get; set; }
}

/// <summary>Core mini chart gradient paints and accent colors resolved from theme and plot height.</summary>
internal sealed class CoreChartStyle
{
    public CoreChartStyle(
        Paint strokePaint,
        Paint fillPaint,
        Color baseColor,
        Color topColor,
        Color midColor,
        Color bottomColor)
    {
        StrokePaint = strokePaint;
        FillPaint = fillPaint;
        BaseColor = baseColor;
        TopColor = topColor;
        MidColor = midColor;
        BottomColor = bottomColor;
    }

    public Paint StrokePaint { get; }

    public Paint FillPaint { get; }

    public Color BaseColor { get; }

    public Color TopColor { get; }

    public Color MidColor { get; }

    public Color BottomColor { get; }

    public long LastUse { get; set; }
}

/// <summary>
/// Per-component bounded LRU cache for chart brushes, gradient paints and text layouts.
/// UI-thread only (single writer); cleared when the owning component unmounts.
/// </summary>
internal sealed class ChartStyleCache
{
    private const int MaxAreaStyles = 12;
    private const int MaxCoreStyles = 6;
    private const int MaxTextLayouts = 24;

    private readonly Dictionary<AreaStyleKey, AreaChartStyle> _areaStyles = new();
    private readonly Dictionary<CoreStyleKey, CoreChartStyle> _coreStyles = new();
    private readonly Dictionary<TextLayoutKey, TextLayoutEntry> _textLayouts = new();
    private TextEngine? _textEngine;
    private long _clock;

    internal int EntryCount => _areaStyles.Count + _coreStyles.Count + _textLayouts.Count;

    public static Color GridColor(bool dark) =>
        (dark ? Color.FromRgb(140, 140, 148) : Color.FromRgb(148, 163, 184)).WithAlpha(dark ? 0.14f : 0.12f);

    public static Color CoreGridColor(bool dark) =>
        (dark ? Color.FromRgb(140, 140, 148) : Color.FromRgb(148, 163, 184)).WithAlpha(dark ? 0.13f : 0.11f);

    public AreaChartStyle GetAreaStyle(string colorHex, bool dark, float height, bool mini)
    {
        var key = new AreaStyleKey(colorHex, dark, height, mini);
        if (_areaStyles.TryGetValue(key, out AreaChartStyle? existing))
        {
            existing.LastUse = ++_clock;
            return existing;
        }

        if (_areaStyles.Count >= MaxAreaStyles)
        {
            RemoveOldestAreaStyle();
        }

        AreaChartStyle created = CreateAreaStyle(colorHex, dark, height, mini);
        created.LastUse = ++_clock;
        _areaStyles[key] = created;
        return created;
    }

    public CoreChartStyle GetCoreStyle(bool dark, float height)
    {
        var key = new CoreStyleKey(dark, height);
        if (_coreStyles.TryGetValue(key, out CoreChartStyle? existing))
        {
            existing.LastUse = ++_clock;
            return existing;
        }

        if (_coreStyles.Count >= MaxCoreStyles)
        {
            RemoveOldestCoreStyle();
        }

        CoreChartStyle created = CreateCoreStyle(dark, height);
        created.LastUse = ++_clock;
        _coreStyles[key] = created;
        return created;
    }

    public TextLayout GetTextLayout(TextEngine engine, string text, byte styleId, ParagraphStyle style, float maxWidth)
    {
        if (!ReferenceEquals(_textEngine, engine))
        {
            _textLayouts.Clear();
            _textEngine = engine;
        }

        var key = new TextLayoutKey(text, styleId, maxWidth);
        if (_textLayouts.TryGetValue(key, out TextLayoutEntry? existing))
        {
            existing.LastUse = ++_clock;
            return existing.Layout;
        }

        if (_textLayouts.Count >= MaxTextLayouts)
        {
            RemoveOldestTextLayout();
        }

        TextLayout layout = engine.CreateLayout(text, style, maxWidth);
        _textLayouts[key] = new TextLayoutEntry(layout) { LastUse = ++_clock };
        return layout;
    }

    public void Clear()
    {
        _areaStyles.Clear();
        _coreStyles.Clear();
        _textLayouts.Clear();
        _textEngine = null;
    }

    private static AreaChartStyle CreateAreaStyle(string colorHex, bool dark, float height, bool mini)
    {
        (Color baseColor, Color top, Color mid, Color bottom) = ChartColors.ResolveAreaGradient(colorHex, dark);
        float midOpacity;
        float highOpacity;
        float topOpacity;
        if (mini)
        {
            double boost = dark ? 0.45 : 0.24;
            double scale = boost / 0.38;
            midOpacity = (float)Math.Round(0.14 * scale, 2);
            highOpacity = (float)Math.Round(0.32 * scale, 2);
            topOpacity = (float)boost;
        }
        else
        {
            midOpacity = dark ? 0.14f : 0.06f;
            highOpacity = dark ? 0.32f : 0.18f;
            topOpacity = dark ? 0.38f : 0.22f;
        }

        GradientStop[] strokeStops =
        [
            new(0f, bottom),
            new(0.28f, mid),
            new(0.72f, top),
            new(1f, top),
        ];
        GradientStop[] fillStops =
        [
            new(0f, bottom.WithAlpha(0.015f)),
            new(0.3f, mid.WithAlpha(midOpacity)),
            new(0.75f, top.WithAlpha(highOpacity)),
            new(1f, top.WithAlpha(topOpacity)),
        ];
        var strokeBrush = new LinearGradientBrush(new Point(0, height), new Point(0, 0), strokeStops, SpreadMode.Pad);
        var fillBrush = new LinearGradientBrush(new Point(0, height), new Point(0, 0), fillStops, SpreadMode.Pad);
        return new AreaChartStyle(new Paint(strokeBrush), new Paint(fillBrush), baseColor, top, mid, bottom);
    }

    private static CoreChartStyle CreateCoreStyle(bool dark, float height)
    {
        Color top = ChartColors.ParseHex(dark ? "#c4e8ff" : "#1d4ed8");
        Color mid = ChartColors.ParseHex(dark ? "#7fc1ff" : "#3b82f6");
        Color bottom = ChartColors.ParseHex(dark ? "#3b82f6" : "#7cc0ff");
        Color baseColor = ChartColors.ParseHex("#3b82f6");
        Color fill = ChartColors.ParseHex(dark ? "#3b82f6" : "#60a5fa");
        GradientStop[] strokeStops =
        [
            new(0f, bottom),
            new(0.55f, mid),
            new(1f, top),
        ];
        GradientStop[] fillStops =
        [
            new(0f, fill.WithAlpha(0.02f)),
            new(1f, fill.WithAlpha(0.32f)),
        ];
        var strokeBrush = new LinearGradientBrush(new Point(0, height), new Point(0, 0), strokeStops, SpreadMode.Pad);
        var fillBrush = new LinearGradientBrush(new Point(0, height), new Point(0, 0), fillStops, SpreadMode.Pad);
        return new CoreChartStyle(new Paint(strokeBrush), new Paint(fillBrush), baseColor, top, mid, bottom);
    }

    private void RemoveOldestAreaStyle()
    {
        AreaStyleKey oldestKey = default;
        long oldest = long.MaxValue;
        foreach ((AreaStyleKey key, AreaChartStyle value) in _areaStyles)
        {
            if (value.LastUse < oldest)
            {
                oldest = value.LastUse;
                oldestKey = key;
            }
        }

        _areaStyles.Remove(oldestKey);
    }

    private void RemoveOldestCoreStyle()
    {
        CoreStyleKey oldestKey = default;
        long oldest = long.MaxValue;
        foreach ((CoreStyleKey key, CoreChartStyle value) in _coreStyles)
        {
            if (value.LastUse < oldest)
            {
                oldest = value.LastUse;
                oldestKey = key;
            }
        }

        _coreStyles.Remove(oldestKey);
    }

    private void RemoveOldestTextLayout()
    {
        TextLayoutKey oldestKey = default;
        long oldest = long.MaxValue;
        foreach ((TextLayoutKey key, TextLayoutEntry value) in _textLayouts)
        {
            if (value.LastUse < oldest)
            {
                oldest = value.LastUse;
                oldestKey = key;
            }
        }

        _textLayouts.Remove(oldestKey);
    }

    private readonly record struct AreaStyleKey(string ColorHex, bool Dark, float Height, bool Mini);

    private readonly record struct CoreStyleKey(bool Dark, float Height);

    private readonly record struct TextLayoutKey(string Text, byte StyleId, float MaxWidth);

    private sealed class TextLayoutEntry
    {
        public TextLayoutEntry(TextLayout layout) => Layout = layout;

        public TextLayout Layout { get; }

        public long LastUse { get; set; }
    }
}

/// <summary>Allocation-free color helpers matching the SVG chart palette math.</summary>
internal static class ChartColors
{
    private static readonly Color s_default = Color.FromRgb(59, 130, 246);

    public static Color ParseHex(string? value)
    {
        if (!TryParseHex(value, out int r, out int g, out int b))
        {
            return s_default;
        }

        return Color.FromRgb((byte)r, (byte)g, (byte)b);
    }

    public static (Color Base, Color Top, Color Mid, Color Bottom) ResolveAreaGradient(string? colorHex, bool dark)
    {
        int r;
        int g;
        int b;
        if (TryParseHex(colorHex, out int sr, out int sg, out int sb))
        {
            (r, g, b) = (sr, sg, sb);
        }
        else
        {
            (r, g, b) = (59, 130, 246);
        }

        Color baseColor = Color.FromRgb((byte)r, (byte)g, (byte)b);
        if (dark)
        {
            return (
                baseColor,
                Mix(r, g, b, 255, 255, 255, 0.64),
                Mix(r, g, b, 255, 255, 255, 0.34),
                Color.FromRgb((byte)r, (byte)g, (byte)b));
        }

        return (
            baseColor,
            Mix(r, g, b, 0, 0, 0, 0.22),
            Mix(r, g, b, 255, 255, 255, 0.03),
            Mix(r, g, b, 255, 255, 255, 0.12));
    }

    public static Color Darken(string? colorHex, double amount)
    {
        if (!TryParseHex(colorHex, out int r, out int g, out int b) || amount <= 0)
        {
            return ParseHex(colorHex);
        }

        double factor = 1d - Math.Clamp(amount, 0, 0.35);
        int mr = (int)Math.Round(r * factor);
        int mg = (int)Math.Round(g * factor);
        int mb = (int)Math.Round(b * factor);
        return Color.FromRgb((byte)Math.Clamp(mr, 0, 255), (byte)Math.Clamp(mg, 0, 255), (byte)Math.Clamp(mb, 0, 255));
    }

    public static Color Mix(Color from, Color to, double amount)
    {
        double t = Math.Clamp(double.IsNaN(amount) ? 0d : amount, 0d, 1d);
        return Color.FromRgba(
            (byte)Math.Clamp(Math.Round((from.R + ((to.R - from.R) * t)) * 255d), 0, 255),
            (byte)Math.Clamp(Math.Round((from.G + ((to.G - from.G) * t)) * 255d), 0, 255),
            (byte)Math.Clamp(Math.Round((from.B + ((to.B - from.B) * t)) * 255d), 0, 255),
            (byte)Math.Clamp(Math.Round((from.A + ((to.A - from.A) * t)) * 255d), 0, 255));
    }

    private static Color Mix(int r, int g, int b, int tr, int tg, int tb, double amount)
    {
        int mr = (int)Math.Round(r + ((tr - r) * amount));
        int mg = (int)Math.Round(g + ((tg - g) * amount));
        int mb = (int)Math.Round(b + ((tb - b) * amount));
        return Color.FromRgb((byte)Math.Clamp(mr, 0, 255), (byte)Math.Clamp(mg, 0, 255), (byte)Math.Clamp(mb, 0, 255));
    }

    private static bool TryParseHex(string? value, out int r, out int g, out int b)
    {
        r = 0;
        g = 0;
        b = 0;
        if (value is null || value.Length != 7 || value[0] != '#')
        {
            return false;
        }

        return int.TryParse(value.AsSpan(1, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out r)
            && int.TryParse(value.AsSpan(3, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out g)
            && int.TryParse(value.AsSpan(5, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out b);
    }
}
