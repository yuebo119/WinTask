using System.Collections.Generic;

namespace WinTask.Domain;

public enum TrayCardStatus
{
    Live = 0,
    Paused = 1,
    Stale = 2,
}

/// <summary>One metric row in the unified tray hover card.</summary>
public sealed record TrayMetric(
    string Label,
    string Value,
    string? Detail = null,
    double? Ratio = null,
    string? AccentColor = null);

/// <summary>
/// Unified tray hover card model: header (title + status), metric rows with optional progress
/// bars, and a footer hint. Native tooltip is intentionally not used to avoid a second display.
/// </summary>
public sealed record TrayCard(
    string Title,
    IReadOnlyList<TrayMetric> Metrics,
    TrayCardStatus Status = TrayCardStatus.Live,
    string? StatusText = null,
    string? Hint = null);
