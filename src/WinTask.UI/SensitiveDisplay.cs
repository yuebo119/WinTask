using System;
using WinTask.Domain;

namespace WinTask.UI;

/// <summary>Centralized privacy masking for paths, command lines, accounts and network addresses.</summary>
internal static class SensitiveDisplay
{
    public const string RedactedText = "已脱敏";

    public static bool IsVisible(AppModel? model) => model is null || model.Settings.Privacy.ShowSensitiveInfo;

    public static string Text(bool visible, string? value)
    {
        if (visible || string.IsNullOrWhiteSpace(value) || string.Equals(value, MetricFormatter.NotAvailable, StringComparison.Ordinal))
        {
            return value ?? string.Empty;
        }

        return Loc.T(RedactedText);
    }

    public static string Text(AppModel model, string? value) => Text(model.Settings.Privacy.ShowSensitiveInfo, value);
}
