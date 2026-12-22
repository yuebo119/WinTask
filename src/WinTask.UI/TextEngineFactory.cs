using AwAUI.Text;

namespace WinTask.UI;

/// <summary>
/// Shared text-engine configuration for the desktop app and deterministic golden shots.
/// Uses the Windows UI font stack so DirectWrite/GDI glyph rasterization (including ClearType
/// when enabled in Windows) selects Segoe UI Variable on Windows 11 and Segoe UI on Windows 10,
/// with Microsoft YaHei UI for CJK fallback.
/// </summary>
public static class TextEngineFactory
{
    public static readonly string[] DefaultFontFamilies =
    [
        "Segoe UI Variable Text",
        "Segoe UI",
        "Microsoft YaHei UI",
        "Microsoft YaHei",
        "sans-serif",
    ];

    public static DefaultTextEngine Create() =>
        new(SystemFonts.CreateCollection(), defaultFontFamilies: DefaultFontFamilies, shapeCacheEntries: 1024);
}
