using System;

namespace WinTask.Domain;

/// <summary>
/// Single source of truth for every drag-resize constraint: the main window, the detail sheet,
/// the performance sidebar and the shared splitter interaction steps. UI drag handlers, settings
/// normalization, the shell host and stylesheet guards all read these values so minimum sizes
/// cannot drift between layers.
/// </summary>
public static class ResizeConstraints
{
    // ---- main window (borderless drag-resize, DIP) ----
    public const double WindowMinWidth = 800;
    public const double WindowMinHeight = 520;
    public const double WindowMaxWidth = 8192;
    public const double WindowMaxHeight = 8192;
    public const double WindowDefaultWidth = 1240;
    public const double WindowDefaultHeight = 800;

    // ---- shared splitter interaction ----
    public const double SplitterHitThickness = 8;
    public const double SplitterStep = 16;
    public const double SplitterLargeStep = 48;
    public const double SplitterPercentStep = 6;
    public const double SplitterPercentLargeStep = 12;

    // ---- detail sheet (right-side panel) ----
    public const double SheetMinWidth = 320;
    public const double SheetDefaultWidth = 448;
    public const double SheetMaxWidth = 640;
    /// <summary>Minimum content area kept visible while widening the right-side sheet.</summary>
    public const double SheetMainMinWidth = 300;

    // ---- detail sheet bottom drawer (fallback below 800 px; the 800x520 minimum window keeps the right-side sheet) ----
    public const double SheetMinHeightPercent = 30;
    public const double SheetDefaultHeightPercent = 72;
    public const double SheetMaxHeightPercent = 90;

    // ---- performance page resource sidebar ----
    public const double SidebarMinWidth = 220;
    public const double SidebarDefaultWidth = 300;
    public const double SidebarMaxWidth = 460;
    /// <summary>Minimum main chart width kept visible while widening the resource sidebar.</summary>
    public const double SidebarMainMinWidth = 520;
    public const double SidebarSplitterWidth = SplitterHitThickness;

    /// <summary>Restores a persisted window width, falling back to the default outside the valid range.</summary>
    public static double WindowWidthOrDefault(double width) =>
        double.IsFinite(width) && width is >= WindowMinWidth and <= WindowMaxWidth ? width : WindowDefaultWidth;

    /// <summary>Restores a persisted window height, falling back to the default outside the valid range.</summary>
    public static double WindowHeightOrDefault(double height) =>
        double.IsFinite(height) && height is >= WindowMinHeight and <= WindowMaxHeight ? height : WindowDefaultHeight;

    public static double ClampSheetWidth(double width) =>
        double.IsFinite(width) ? Math.Clamp(width, SheetMinWidth, SheetMaxWidth) : SheetDefaultWidth;

    public static double ClampSheetHeightPercent(double percent) =>
        double.IsFinite(percent) ? Math.Clamp(percent, SheetMinHeightPercent, SheetMaxHeightPercent) : SheetDefaultHeightPercent;

    public static double ClampSidebarWidth(double? width) =>
        width is { } requested && double.IsFinite(requested)
            ? Math.Clamp(requested, SidebarMinWidth, SidebarMaxWidth)
            : SidebarDefaultWidth;

    /// <summary>Effective sheet width cap for the current content width; keeps the main area ≥300 px.</summary>
    public static double SheetMaxWidthFor(double contentWidth) =>
        double.IsFinite(contentWidth) && contentWidth > 0
            ? Math.Clamp(contentWidth - SheetMainMinWidth, SheetMinWidth, SheetMaxWidth)
            : SheetMaxWidth;

    /// <summary>Effective sidebar width cap for the current perf content width; keeps the main area ≥520 px.</summary>
    public static double SidebarMaxWidthFor(double perfWidth) =>
        double.IsFinite(perfWidth) && perfWidth > 0
            ? Math.Clamp(perfWidth - SidebarSplitterWidth - SidebarMainMinWidth, SidebarMinWidth, SidebarMaxWidth)
            : SidebarMaxWidth;
}
