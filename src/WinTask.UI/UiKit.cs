using System;
using System.Globalization;
using AwAUI.UI;
using WinTask.Domain;

namespace WinTask.UI;

/// <summary>Small DOM-like helpers shared by the WinTask UI components.</summary>
internal static class UiKit
{
    public static Div Button(string label, Action onClick, string extraClass = "", string? ariaLabel = null, bool disabled = false, string? tooltip = null)
    {
        var button = new Div
        {
            Class = "wt-btn" + (string.IsNullOrEmpty(extraClass) ? string.Empty : " " + extraClass) + (disabled ? " disabled" : string.Empty),
            Role = Role.Button,
            TabIndex = disabled ? -1 : 0,
            AriaLabel = ariaLabel ?? label,
            Children = [new Text(label)],
        };
        if (!disabled)
        {
            button.OnClick = e =>
            {
                e.StopPropagation();
                onClick();
            };
        }

        if (!string.IsNullOrEmpty(tooltip) || (disabled && !string.IsNullOrEmpty(ariaLabel)))
        {
            button.Attributes["title"] = tooltip ?? ariaLabel;
        }

        return button;
    }

    public static Div IconButton(string glyph, Action onClick, string ariaLabel, bool active = false, string? tooltip = null)
    {
        var button = new Div
        {
            Class = "wt-icon-btn" + (active ? " active" : string.Empty),
            Role = Role.Button,
            TabIndex = 0,
            AriaLabel = ariaLabel,
            Children = [new Text(glyph)],
        };
        button.OnClick = e =>
        {
            e.StopPropagation();
            onClick();
        };
        if (!string.IsNullOrEmpty(tooltip))
        {
            button.Attributes["title"] = tooltip;
        }

        return button;
    }

    public static Div Badge(string text, string extraClass = "") => new()
    {
        Class = "wt-status-badge" + (string.IsNullOrEmpty(extraClass) ? string.Empty : " " + extraClass),
        Children = [new Text(text)],
    };

    public static Div Chip(string text) => new()
    {
        Class = "wt-chip",
        Children = [new Text(text)],
    };

    public static Div Kv(string key, string? value, string extraClass = "")
    {
        return new Div
        {
            Class = "wt-kv-row",
            Children =
            [
                new Text(key) { Class = "wt-kv-key" },
                new Text(string.IsNullOrEmpty(value) ? MetricFormatter.NotAvailable : value) { Class = "wt-kv-value" + (string.IsNullOrEmpty(extraClass) ? string.Empty : " " + extraClass) },
            ],
        };
    }

    /// <summary>Returns a copy of a ProcessRow with resolved metadata merged in for display.</summary>
    public static ProcessRow MergeMetadata(ProcessRow row, ProcessMetadata? metadata) => metadata is null
        ? row
        : row with
        {
            Path = metadata.Path ?? row.Path,
            CommandLine = metadata.CommandLine ?? row.CommandLine,
            UserName = metadata.UserName ?? row.UserName,
            UserSid = metadata.UserSid ?? row.UserSid,
            Publisher = metadata.Publisher ?? row.Publisher,
            Signature = metadata.Signature ?? row.Signature,
            IsElevated = metadata.IsElevated ?? row.IsElevated,
            HasVisibleWindow = metadata.HasVisibleWindow ?? row.HasVisibleWindow,
        };

    public static string FormatCount(int? value, IFormatProvider? provider = null) =>
        value is null ? MetricFormatter.NotAvailable : value.Value.ToString("N0", provider ?? CultureInfo.CurrentCulture);

    public static string FormatStartTime(DateTimeOffset? start) =>
        start is null ? MetricFormatter.NotAvailable : start.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture);
}
