using System.Collections.Generic;

namespace WinTask.Domain;

/// <summary>One metric row in the tray hover card.</summary>
public sealed record TrayMetric(
    string Label,
    string Value,
    string? Detail = null,
    double? Ratio = null,
    string? AccentColor = null);

/// <summary>
/// Tray hover card model: only the metric rows (CPU / memory / processes). No title, icon,
/// status badge or footer hint is drawn; native tooltip is intentionally not used to avoid a
/// second display.
/// </summary>
public sealed record TrayCard(IReadOnlyList<TrayMetric> Metrics);
