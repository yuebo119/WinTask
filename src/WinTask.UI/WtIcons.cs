using System;
using AwAUI.Svg;

namespace WinTask.UI;

/// <summary>
/// Line-icon documents aligned with the WinTask prototype. Built from the same 24px stroke geometry as
/// Lucide so stroke color inherits the current text color and scales cleanly at every DPI.
/// </summary>
internal static class WtIcons
{
    public static readonly SvgDocument Apps = Parse(
        "<rect x=\"3\" y=\"3\" width=\"7\" height=\"7\" rx=\"1.5\"/><rect x=\"14\" y=\"3\" width=\"7\" height=\"7\" rx=\"1.5\"/>" +
        "<rect x=\"14\" y=\"14\" width=\"7\" height=\"7\" rx=\"1.5\"/><rect x=\"3\" y=\"14\" width=\"7\" height=\"7\" rx=\"1.5\"/>");

    public static readonly SvgDocument Tree = Parse(
        "<line x1=\"6\" x2=\"6\" y1=\"3\" y2=\"15\"/><circle cx=\"18\" cy=\"6\" r=\"3\"/><circle cx=\"6\" cy=\"18\" r=\"3\"/><path d=\"M18 9a9 9 0 0 1-9 9\"/>");

    public static readonly SvgDocument List = Parse(
        "<line x1=\"8\" x2=\"21\" y1=\"6\" y2=\"6\"/><line x1=\"8\" x2=\"21\" y1=\"12\" y2=\"12\"/><line x1=\"8\" x2=\"21\" y1=\"18\" y2=\"18\"/>" +
        "<line x1=\"3\" x2=\"3.01\" y1=\"6\" y2=\"6\"/><line x1=\"3\" x2=\"3.01\" y1=\"12\" y2=\"12\"/><line x1=\"3\" x2=\"3.01\" y1=\"18\" y2=\"18\"/>");

    public static readonly SvgDocument Pause = Parse(
        "<rect x=\"14\" y=\"4\" width=\"4\" height=\"16\" rx=\"1\"/><rect x=\"6\" y=\"4\" width=\"4\" height=\"16\" rx=\"1\"/>");

    public static readonly SvgDocument Play = Parse("<polygon points=\"6 3 20 12 6 21 6 3\"/>");

    public static readonly SvgDocument Columns = Parse(
        "<rect width=\"18\" height=\"18\" x=\"3\" y=\"3\" rx=\"2\"/><path d=\"M12 3v18\"/>");

    public static readonly SvgDocument Cpu = Parse(
        "<rect x=\"4\" y=\"4\" width=\"16\" height=\"16\" rx=\"2\"/><rect x=\"9\" y=\"9\" width=\"6\" height=\"6\"/>" +
        "<path d=\"M15 2v2M9 2v2M15 20v2M9 20v2M2 15h2M2 9h2M20 15h2M20 9h2\"/>");

    public static readonly SvgDocument Memory = Parse(
        "<path d=\"M6 19v-3M10 19v-3M14 19v-3M18 19v-3M8 11V9M12 11V9M16 11V9\"/><rect x=\"2\" y=\"6\" width=\"20\" height=\"8\" rx=\"2\"/>");

    public static readonly SvgDocument Disk = Parse(
        "<line x1=\"22\" x2=\"2\" y1=\"12\" y2=\"12\"/><path d=\"M5.45 5.11 2 12v6a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2v-6l-3.45-6.89A2 2 0 0 0 16.76 4H7.24a2 2 0 0 0-1.79 1.11z\"/>" +
        "<line x1=\"6\" x2=\"6.01\" y1=\"16\" y2=\"16\"/><line x1=\"10\" x2=\"10.01\" y1=\"16\" y2=\"16\"/>");

    public static readonly SvgDocument Network = Parse("<path d=\"M22 12h-4l-3 9L9 3l-3 9H2\"/>");

    public static readonly SvgDocument Gpu = Parse(
        "<rect x=\"2\" y=\"3\" width=\"20\" height=\"14\" rx=\"2\"/><line x1=\"8\" x2=\"16\" y1=\"21\" y2=\"21\"/><line x1=\"12\" x2=\"12\" y1=\"17\" y2=\"21\"/>");

    public static readonly SvgDocument Battery = Parse(
        "<rect width=\"16\" height=\"10\" x=\"2\" y=\"7\" rx=\"2\" ry=\"2\"/><line x1=\"22\" x2=\"22\" y1=\"11\" y2=\"13\"/>" +
        "<line x1=\"6\" x2=\"6\" y1=\"11\" y2=\"13\"/><line x1=\"10\" x2=\"10\" y1=\"11\" y2=\"13\"/>");

    public static readonly SvgDocument Zap = Parse(
        "<path d=\"M4 14a1 1 0 0 1-.78-1.63l9.9-10.2a.5.5 0 0 1 .86.46l-1.92 6.02A1 1 0 0 0 13 10h7a1 1 0 0 1 .78 1.63l-9.9 10.2a.5.5 0 0 1-.86-.46l1.92-6.02A1 1 0 0 0 11 14z\"/>");

    public static readonly SvgDocument Shield = Parse(
        "<path d=\"M20 13c0 5-3.5 7.5-7.66 8.95a1 1 0 0 1-.67-.01C7.5 20.5 4 18 4 13V6a1 1 0 0 1 1-1c2 0 4.5-1.2 6.24-2.72a1.17 1.17 0 0 1 1.52 0C14.51 3.81 17 5 19 5a1 1 0 0 1 1 1z\"/>");

    public static readonly SvgDocument Leaf = Parse(
        "<path d=\"M11 20A7 7 0 0 1 9.8 6.1C15.5 5 17 4.48 19 2c1 2 2 4.18 2 8 0 5.5-4.78 10-10 10Z\"/>" +
        "<path d=\"M2 21c0-3 1.85-5.36 5.08-6C9.5 14.52 12 13 13 12\"/>");

    public static readonly SvgDocument Server = Parse(
        "<rect width=\"20\" height=\"8\" x=\"2\" y=\"2\" rx=\"2\"/><rect width=\"20\" height=\"8\" x=\"2\" y=\"14\" rx=\"2\"/>" +
        "<line x1=\"6\" x2=\"6.01\" y1=\"6\" y2=\"6\"/><line x1=\"6\" x2=\"6.01\" y1=\"18\" y2=\"18\"/>");

    public static readonly SvgDocument Rocket = Parse(
        "<path d=\"M4.5 16.5c-1.5 1.26-2 5-2 5s3.74-.5 5-2c.71-.84.7-2.13-.09-2.91a2.18 2.18 0 0 0-2.91-.09z\"/>" +
        "<path d=\"m12 15-3-3a22 22 0 0 1 2-3.95A12.88 12.88 0 0 1 22 2c0 2.72-.78 7.5-6 11a22.35 22.35 0 0 1-4 2z\"/>" +
        "<path d=\"M9 12H4s.55-3.03 2-4c1.62-1.08 5 0 5 0\"/><path d=\"M12 15v5s3.03-.55 4-2c1.08-1.62 0-5 0-5\"/>");

    public static readonly SvgDocument Plug = Parse("<path d=\"M12 22v-5M9 8V2M15 8V2M18 8v5a4 4 0 0 1-4 4h-4a4 4 0 0 1-4-4V8Z\"/>");

    public static readonly SvgDocument History = Parse(
        "<path d=\"M3 12a9 9 0 1 0 3-6.7L3 8\"/><path d=\"M3 3v5h5\"/><path d=\"M12 7v5l3 2\"/>");

    public static readonly SvgDocument Sliders = Parse(
        "<line x1=\"4\" x2=\"4\" y1=\"21\" y2=\"14\"/><line x1=\"4\" x2=\"4\" y1=\"10\" y2=\"3\"/><line x1=\"12\" x2=\"12\" y1=\"21\" y2=\"12\"/>" +
        "<line x1=\"12\" x2=\"12\" y1=\"8\" y2=\"3\"/><line x1=\"20\" x2=\"20\" y1=\"21\" y2=\"16\"/><line x1=\"20\" x2=\"20\" y1=\"12\" y2=\"3\"/>" +
        "<line x1=\"2\" x2=\"6\" y1=\"14\" y2=\"14\"/><line x1=\"10\" x2=\"14\" y1=\"8\" y2=\"8\"/><line x1=\"18\" x2=\"22\" y1=\"16\" y2=\"16\"/>");

    public static readonly SvgDocument Keyboard = Parse(
        "<rect width=\"20\" height=\"16\" x=\"2\" y=\"4\" rx=\"2\"/>" +
        "<path d=\"M6 8h.01M10 8h.01M14 8h.01M18 8h.01M8 12h.01M12 12h.01M16 12h.01M7 16h10\"/>");

    public static readonly SvgDocument Power = Parse("<path d=\"M12 2v10\"/><path d=\"M18.4 6.6a9 9 0 1 1-12.77.04\"/>");

    public static readonly SvgDocument Thermometer = Parse("<path d=\"M14 4v10.54a4 4 0 1 1-4 0V4a2 2 0 0 1 4 0Z\"/>");

    public static readonly SvgDocument Bluetooth = Parse("<path d=\"m7 7 10 10-5 5V2l5 5L7 17\"/>");

    public static readonly SvgDocument Wifi = Parse(
        "<path d=\"M5 12.55a11 11 0 0 1 14.08 0M8.53 16.11a6 6 0 0 1 6.95 0M12 20h.01\"/>");

    public static readonly SvgDocument Terminal = Parse("<path d=\"m4 17 6-6-6-6\"/><path d=\"M12 19h8\"/>");

    public static readonly SvgDocument User = Parse(
        "<path d=\"M19 21v-2a4 4 0 0 0-4-4H9a4 4 0 0 0-4 4v2\"/><circle cx=\"12\" cy=\"7\" r=\"4\"/>");

    public static readonly SvgDocument External = Parse(
        "<path d=\"M15 3h6v6M10 14 21 3M18 13v6a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h6\"/>");

    public static readonly SvgDocument Globe = Parse(
        "<circle cx=\"12\" cy=\"12\" r=\"10\"/><path d=\"M2 12h20\"/>" +
        "<path d=\"M12 2a15.3 15.3 0 0 1 4 10 15.3 15.3 0 0 1-4 10 15.3 15.3 0 0 1-4-10 15.3 15.3 0 0 1 4-10\"/>");

    public static readonly SvgDocument BookOpen = Parse(
        "<path d=\"M12 7v14\"/><path d=\"M3 18a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1h5a4 4 0 0 1 4 4 4 4 0 0 1 4-4h5a1 1 0 0 1 1 1v13a1 1 0 0 1-1 1h-6a3 3 0 0 0-3 3 3 3 0 0 0-3-3z\"/>");

    public static readonly SvgDocument Scale = Parse(
        "<path d=\"m16 16 3-8 3 8c-.87.65-1.92 1-3 1s-2.13-.35-3-1Z\"/>" +
        "<path d=\"m2 16 3-8 3 8c-.87.65-1.92 1-3 1s-2.13-.35-3-1Z\"/>" +
        "<path d=\"M7 21h10M12 3v18M3 7h2c2 0 5-1 7-2 2 1 5 2 7 2h2\"/>");

    public static readonly SvgDocument Package = Parse(
        "<path d=\"m7.5 4.27 9 5.15\"/>" +
        "<path d=\"M21 8a2 2 0 0 0-1-1.73l-7-4a2 2 0 0 0-2 0l-7 4A2 2 0 0 0 3 8v8a2 2 0 0 0 1 1.73l7 4a2 2 0 0 0 2 0l7-4A2 2 0 0 0 21 16Z\"/>" +
        "<path d=\"m3.3 7 8.7 5 8.7-5M12 22V12\"/>");

    public static readonly SvgDocument MessageCircle = Parse(
        "<path d=\"M7.9 20A9 9 0 1 0 4 16.1L2 22Z\"/>");

    public static readonly SvgDocument FileText = Parse(
        "<path d=\"M15 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V7Z\"/>" +
        "<path d=\"M14 2v4a2 2 0 0 0 2 2h4M10 9H8M16 13H8M16 17H8\"/>");

    public static readonly SvgDocument Clock = Parse("<circle cx=\"12\" cy=\"12\" r=\"9\"/><path d=\"M12 7v5l3 2\"/>");

    public static readonly SvgDocument Square = Parse("<rect x=\"5\" y=\"5\" width=\"14\" height=\"14\" rx=\"1.5\"/>");

    public static readonly SvgDocument Restore = Parse(
        "<rect x=\"8\" y=\"8\" width=\"14\" height=\"14\" rx=\"2\"/><path d=\"M4 16c-1.1 0-2-.9-2-2V4c0-1.1.9-2 2-2h10c1.1 0 2 .9 2 2\"/>");

    public static readonly SvgDocument Command = Parse(
        "<path d=\"M15 6v12a3 3 0 1 0 3-3H6a3 3 0 1 0 3 3V6a3 3 0 1 0-3 3h12a3 3 0 1 0-3-3\"/>");

    public static readonly SvgDocument Minimize = Parse("<path d=\"M5 12h14\"/>");

    public static readonly SvgDocument ArrowUp = Parse("<path d=\"M12 19V5M5 12l7-7 7 7\"/>");

    public static readonly SvgDocument ArrowDown = Parse("<path d=\"M12 5v14M19 12l-7 7-7-7\"/>");

    public static readonly SvgDocument Alert = Parse(
        "<path d=\"m21.73 18-8-14a2 2 0 0 0-3.48 0l-8 14A2 2 0 0 0 4 21h16a2 2 0 0 0 1.73-3\"/><path d=\"M12 9v4M12 17h.01\"/>");

    public static readonly SvgDocument Info = Parse("<circle cx=\"12\" cy=\"12\" r=\"10\"/><path d=\"M12 16v-4M12 8h.01\"/>");

    public static readonly SvgDocument Check = Parse("<path d=\"M20 6 9 17l-5-5\"/>");

    public static readonly SvgDocument Search = Parse("<circle cx=\"11\" cy=\"11\" r=\"8\"/><path d=\"m21 21-4.3-4.3\"/>");

    public static readonly SvgDocument Eye = Parse(
        "<path d=\"M2.062 12.348a1 1 0 0 1 0-.696 10.75 10.75 0 0 1 19.876 0 1 1 0 0 1 0 .696 10.75 10.75 0 0 1-19.876 0\"/><circle cx=\"12\" cy=\"12\" r=\"3\"/>");

    public static readonly SvgDocument EyeOff = Parse(
        "<path d=\"M10.733 5.076a10.744 10.744 0 0 1 11.205 6.575 1 1 0 0 1 0 .696 10.747 10.747 0 0 1-1.444 2.49\"/>" +
        "<path d=\"M14.084 14.158a3 3 0 0 1-4.242-4.242\"/>" +
        "<path d=\"M17.479 17.499a10.75 10.75 0 0 1-15.417-5.151 1 1 0 0 1 0-.696 10.75 10.75 0 0 1 4.446-5.143\"/>" +
        "<path d=\"m2 2 20 20\"/>");

    public static readonly SvgDocument Crosshair = Parse(
        "<circle cx=\"12\" cy=\"12\" r=\"10\"/><line x1=\"22\" x2=\"18\" y1=\"12\" y2=\"12\"/><line x1=\"6\" x2=\"2\" y1=\"12\" y2=\"12\"/>" +
        "<line x1=\"12\" x2=\"12\" y1=\"6\" y2=\"2\"/><line x1=\"12\" x2=\"12\" y1=\"22\" y2=\"18\"/>");

    public static readonly SvgDocument Settings = Parse(
        "<path d=\"M12.22 2h-.44a2 2 0 0 0-2 2v.18a2 2 0 0 1-1 1.73l-.43.25a2 2 0 0 1-2 0l-.15-.08a2 2 0 0 0-2.73.73l-.22.38a2 2 0 0 0 .73 2.73l.15.1a2 2 0 0 1 1 1.72v.51a2 2 0 0 1-1 1.74l-.15.09a2 2 0 0 0-.73 2.73l.22.38a2 2 0 0 0 2.73.73l.15-.08a2 2 0 0 1 2 0l.43.25a2 2 0 0 1 1 1.73V20a2 2 0 0 0 2 2h.44a2 2 0 0 0 2-2v-.18a2 2 0 0 1 1-1.73l.43-.25a2 2 0 0 1 2 0l.15.08a2 2 0 0 0 2.73-.73l.22-.39a2 2 0 0 0-.73-2.73l-.15-.08a2 2 0 0 1-1-1.74v-.5a2 2 0 0 1 1-1.74l.15-.09a2 2 0 0 0 .73-2.73l-.22-.38a2 2 0 0 0-2.73-.73l-.15.08a2 2 0 0 1-2 0l-.43-.25a2 2 0 0 1-1-1.73V4a2 2 0 0 0-2-2z\"/><circle cx=\"12\" cy=\"12\" r=\"3\"/>");

    public static readonly SvgDocument X = Parse("<path d=\"M18 6 6 18M6 6l12 12\"/>");

    public static readonly SvgDocument Ellipsis = Parse(
        "<circle cx=\"5\" cy=\"12\" r=\"1.4\" fill=\"currentColor\" stroke=\"none\"/><circle cx=\"12\" cy=\"12\" r=\"1.4\" fill=\"currentColor\" stroke=\"none\"/><circle cx=\"19\" cy=\"12\" r=\"1.4\" fill=\"currentColor\" stroke=\"none\"/>");

    public static readonly SvgDocument Plus = Parse("<path d=\"M5 12h14M12 5v14\"/>");

    public static readonly SvgDocument Copy = Parse(
        "<rect width=\"14\" height=\"14\" x=\"8\" y=\"8\" rx=\"2\"/><path d=\"M4 16c-1.1 0-2-.9-2-2V4c0-1.1.9-2 2-2h10c1.1 0 2 .9 2 2\"/>");

    public static readonly SvgDocument Folder = Parse(
        "<path d=\"M20 20a2 2 0 0 0 2-2V8a2 2 0 0 0-2-2h-7.9a2 2 0 0 1-1.69-.9L9.6 3.9A2 2 0 0 0 7.93 3H4a2 2 0 0 0-2 2v13a2 2 0 0 0 2 2Z\"/>");

    public static readonly SvgDocument Sun = Parse(
        "<circle cx=\"12\" cy=\"12\" r=\"4\"/><path d=\"M12 2v2M12 20v2M4.93 4.93l1.41 1.41M17.66 17.66l1.41 1.41M2 12h2M20 12h2M6.34 17.66l-1.41 1.41M19.07 4.93l-1.41 1.41\"/>");

    public static readonly SvgDocument Moon = Parse("<path d=\"M12 3a6 6 0 0 0 9 9 9 9 0 1 1-9-9Z\"/>");

    public static readonly SvgDocument Refresh = Parse("<path d=\"M21 12a9 9 0 1 1-2.64-6.36\"/><path d=\"M21 3v6h-6\"/>");

    public static readonly SvgDocument ChevronRight = Parse("<path d=\"m9 18 6-6-6-6\"/>");

    public static readonly SvgDocument ChevronDown = Parse("<path d=\"m6 9 6 6 6-6\"/>");

    public static readonly SvgDocument ChevronUp = Parse("<path d=\"m18 15-6-6-6 6\"/>");

    private static readonly SvgDocument[] s_powerBars = BuildPowerBars();

    public static SvgDocument PowerBars(int onCount) => s_powerBars[Math.Clamp(onCount, 0, 5)];

    private static SvgDocument[] BuildPowerBars()
    {
        var docs = new SvgDocument[6];
        for (int on = 0; on <= 5; on++)
        {
            var sb = new System.Text.StringBuilder("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"19\" height=\"12\" viewBox=\"0 0 19 12\" fill=\"none\">");
            int[] heights = [4, 6, 8, 10, 12];
            for (int i = 0; i < 5; i++)
            {
                double opacity = i < on ? 1 : 0.22;
                sb.Append("<rect x=\"").Append(i * 4).Append("\" y=\"").Append(12 - heights[i]).Append("\" width=\"3\" height=\"")
                    .Append(heights[i]).Append("\" rx=\"1\" fill=\"currentColor\" fill-opacity=\"").Append(opacity.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)).Append("\"/>");
            }

            sb.Append("</svg>");
            docs[on] = SvgDocument.Parse(sb.ToString(), null);
        }

        return docs;
    }

    public static readonly SvgDocument BrandMark = SvgDocument.Parse(
        "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"64\" height=\"64\" viewBox=\"0 0 1024 1024\">" +
        "<rect x=\"64\" y=\"64\" width=\"896\" height=\"896\" rx=\"224\" fill=\"#3485F2\"/>" +
        "<path d=\"M236 362 392 672 512 452 632 672 788 362\" fill=\"none\" stroke=\"#FFFFFF\" stroke-width=\"92\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>" +
        "<circle cx=\"792\" cy=\"258\" r=\"42\" fill=\"#34D399\"/></svg>", null);

    private static SvgDocument Parse(string body) => SvgDocument.Parse(
        "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"24\" height=\"24\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" " +
        "stroke-width=\"2\" stroke-linecap=\"round\" stroke-linejoin=\"round\">" + body + "</svg>", null);

    private static readonly string[] s_paletteHints =
    [
        "blender", "edge", "chrome", "code", "zcode", "steam", "figma", "explorer", "terminal", "spotify",
        "docker", "discord", "firefox", "office", "word", "excel", "powerpoint", "wechat", "qq", "electron",
    ];

    /// <summary>Stable palette index 0–11 for an app/group so the same group keeps its color across rows.</summary>
    public static int AppColorIndex(string? name, string? groupKey = null)
    {
        string key = string.IsNullOrEmpty(groupKey) ? name ?? string.Empty : groupKey;
        string lower = key.ToLowerInvariant();
        for (int i = 0; i < s_paletteHints.Length; i++)
        {
            if (lower.Contains(s_paletteHints[i], StringComparison.Ordinal))
            {
                return i % 12;
            }
        }

        uint hash = 2166136261;
        for (int i = 0; i < lower.Length; i++)
        {
            hash ^= lower[i];
            hash *= 16777619;
        }

        return (int)(hash % 12);
    }

    public static string FirstGlyph(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return "?";
        }

        char c = char.ToUpperInvariant(name[0]);
        return char.IsLetterOrDigit(c) ? c.ToString() : "?";
    }
}
