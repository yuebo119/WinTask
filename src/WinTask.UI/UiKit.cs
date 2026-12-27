using System;
using System.Globalization;
using System.IO;
using AwAUI.Svg;
using AwAUI.UI;
using WinTask.Domain;
using WinTask.Engine;

namespace WinTask.UI;

/// <summary>Small DOM-like helpers shared by the WinTask UI components.</summary>
internal static class UiKit
{
    private static byte[]? s_brandIconBytes;
    private static bool s_brandIconLoaded;

    public static Svg Icon(SvgDocument? document, float size = 16, string extraClass = "")
    {
        string dim = size.ToString("0.#", CultureInfo.InvariantCulture) + "px";
        var svg = new Svg(document)
        {
            Class = string.IsNullOrEmpty(extraClass) ? "wt-ico" : "wt-ico " + extraClass,
            Style = "width:" + dim + ";height:" + dim + ";",
            Role = Role.None,
        };
        svg.Attributes["aria-hidden"] = "true";
        return svg;
    }

    public static Span AppGlyph(string? name, string? groupKey = null, bool large = false, bool group = false)
    {
        int color = WtIcons.AppColorIndex(name, groupKey);
        return new Span(WtIcons.FirstGlyph(name))
        {
            Class = "wt-app-glyph wt-app-c" + color.ToString(CultureInfo.InvariantCulture)
                + (large ? " lg" : string.Empty) + (group ? " group" : string.Empty),
        };
    }

    public static Node ProcessIcon(ImageSource? icon, string? name, string? groupKey = null, bool large = false, bool group = false)
    {
        if (icon is null)
        {
            return AppGlyph(name, groupKey, large, group);
        }

        float size = large ? 40f : 24f;
        var image = new Image
        {
            Source = icon,
            Width = size,
            Height = size,
            Alt = string.Empty,
            Class = "wt-app-icon" + (large ? " lg" : string.Empty),
            Role = Role.None,
        };
        image.Attributes["aria-hidden"] = "true";
        return image;
    }

    public static Node PowerBars(ProcessPowerLevel? power, string label)
    {
        string cls = power switch
        {
            ProcessPowerLevel.VeryLow => "p0",
            ProcessPowerLevel.Low => "p1",
            ProcessPowerLevel.Medium => "p2",
            ProcessPowerLevel.High => "p3",
            ProcessPowerLevel.VeryHigh => "p4",
            _ => "pna",
        };
        return new Div
        {
            Class = "wt-power " + cls,
            Children =
            [
                new Text(string.IsNullOrEmpty(label) ? MetricFormatter.NotAvailable : label),
            ],
        };
    }

    public static Svg BrandMark(float size, string extraClass = "")
    {
        string dim = size.ToString("0.#", CultureInfo.InvariantCulture) + "px";
        var svg = new Svg(WtIcons.BrandMark)
        {
            Class = string.IsNullOrEmpty(extraClass) ? "wt-brand-mark" : "wt-brand-mark " + extraClass,
            Style = "width:" + dim + ";height:" + dim + ";",
            Role = Role.None,
        };
        svg.Attributes["aria-hidden"] = "true";
        return svg;
    }

    public static Node BrandIcon(float size, string extraClass = "")
    {
        byte[]? bytes = LoadBrandIcon();
        if (bytes is null)
        {
            return new Div
            {
                Class = "wt-brand-logo" + (string.IsNullOrEmpty(extraClass) ? string.Empty : " " + extraClass),
                Children = [new Text("W")],
            };
        }

        return new Image
        {
            Source = ImageSource.FromBytes(bytes, "wintask-brand"),
            Alt = "WinTask 图标",
            Width = size,
            Height = size,
            Class = string.IsNullOrEmpty(extraClass) ? "wt-brand-img" : "wt-brand-img " + extraClass,
        };
    }

    private static byte[]? LoadBrandIcon()
    {
        if (s_brandIconLoaded)
        {
            return s_brandIconBytes;
        }

        s_brandIconLoaded = true;
        try
        {
            using Stream? stream = typeof(UiKit).Assembly.GetManifestResourceStream("WinTask.UI.brand-icon.png");
            if (stream is not null)
            {
                using var buffer = new MemoryStream();
                stream.CopyTo(buffer);
                s_brandIconBytes = buffer.ToArray();
            }
        }
        catch (IOException)
        {
            s_brandIconBytes = null;
        }

        return s_brandIconBytes;
    }

    public static Div Button(string label, Action onClick, string extraClass = "", string? ariaLabel = null, bool disabled = false, string? tooltip = null, SvgDocument? icon = null, bool toolbar = false)
    {
        var children = new NodeList();
        if (icon is not null)
        {
            children.Add(Icon(icon, 16));
        }

        var labelNode = new Text(label);
        if (toolbar)
        {
            labelNode.Class = "wt-btn-label";
        }

        children.Add(labelNode);
        var button = new Div
        {
            Class = "wt-btn"
                + (string.IsNullOrEmpty(extraClass) ? string.Empty : " " + extraClass)
                + (toolbar ? " wt-toolbar-btn" : string.Empty)
                + (disabled ? " disabled" : string.Empty),
            Role = Role.Button,
            TabIndex = disabled ? -1 : 0,
            AriaLabel = ariaLabel ?? label,
            Children = children,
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

        if (toolbar && !string.IsNullOrEmpty(tooltip))
        {
            button.Children.Add(new Div { Class = "wt-tip", Children = [new Text(tooltip)] });
        }

        return button;
    }

    public static Div IconButton(string glyph, Action onClick, string ariaLabel, bool active = false, string? tooltip = null)
    {
        return IconButton((Node)new Text(glyph), onClick, ariaLabel, active, tooltip);
    }

    public static Div IconButton(SvgDocument icon, Action onClick, string ariaLabel, bool active = false, string? tooltip = null, float size = 18)
    {
        return IconButton(Icon(icon, size), onClick, ariaLabel, active, tooltip);
    }

    public static Div IconButton(Node content, Action onClick, string ariaLabel, bool active = false, string? tooltip = null)
    {
        var button = new Div
        {
            Class = "wt-icon-btn" + (active ? " active" : string.Empty),
            Role = Role.Button,
            TabIndex = 0,
            AriaLabel = ariaLabel,
            Children = [content],
        };
        button.OnClick = e =>
        {
            e.StopPropagation();
            onClick();
        };
        if (!string.IsNullOrEmpty(tooltip))
        {
            button.Attributes["title"] = tooltip;
            button.Children.Add(new Div { Class = "wt-tip", Children = [new Text(tooltip)] });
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
            DisplayName = string.IsNullOrWhiteSpace(metadata.PackageDisplayName) ? metadata.DisplayName ?? row.DisplayName : metadata.PackageDisplayName,
            ApplicationName = string.IsNullOrWhiteSpace(metadata.PackageDisplayName) ? metadata.ApplicationName ?? row.ApplicationName : metadata.PackageDisplayName,
            PackageGroupKey = Grouping.PackageKeyFor(metadata) ?? row.PackageGroupKey,
            PackageLogoPath = metadata.PackageLogoPath ?? row.PackageLogoPath,
            Flags = metadata.IsCritical is { } critical
                ? critical ? row.Flags | ProcessFlags.Critical : row.Flags & ~ProcessFlags.Critical
                : row.Flags,
        };

    public static string FormatCount(int? value, IFormatProvider? provider = null) =>
        value is null ? MetricFormatter.NotAvailable : value.Value.ToString("N0", provider ?? CultureInfo.CurrentCulture);

    public static string FormatStartTime(DateTimeOffset? start) =>
        start is null ? MetricFormatter.NotAvailable : start.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture);
}
