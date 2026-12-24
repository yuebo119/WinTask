using System;
using System.Collections.Generic;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using WinTask.Domain;
using WinTask.Engine;

namespace WinTask.UI;

/// <summary>Shared small DOM helpers for the 0.2.0 Services / Startup / Connections pages.</summary>
internal static class ManagementUi
{
    public static string StartTypeText(ServiceInfo service) =>
        Loc.T(ServiceViewLogic.StartTypeText(service), "starttype");

    public static Div SearchBox(string value, string placeholder, Action<string> onInput, Ref<Element>? searchRef = null)
    {
        var input = new Input
        {
            Value = value,
            Placeholder = placeholder,
            AriaLabel = placeholder,
            Ref = searchRef,
            OnInput = e => onInput(e.Value),
        };
        return new Div
        {
            Class = "wt-search wt-mt-search",
            Children =
            [
                UiKit.Icon(WtIcons.Search, 16, "wt-search-icon"),
                input,
            ],
        };
    }

    public static Div Segmented(params (string Label, bool Active, Action OnClick)[] items)
    {
        var seg = new Div { Class = "wt-seg", Role = Role.Group };
        foreach ((string label, bool active, Action onClick) in items)
        {
            var button = new Div
            {
                Class = "wt-seg-btn" + (active ? " active" : string.Empty),
                Role = Role.Button,
                TabIndex = 0,
                AriaLabel = label,
                Children = [new Text(label)],
            };
            button.OnClick = e =>
            {
                e.StopPropagation();
                onClick();
            };
            seg.Children.Add(button);
        }

        return seg;
    }

    public static Div Cell(string text, string extraClass = "", string? title = null)
    {
        var cell = new Div
        {
            Class = "wt-mt-cell" + (string.IsNullOrEmpty(extraClass) ? string.Empty : " " + extraClass),
            Children = [new Span(text) { Class = "wt-mt-cell-text" }],
        };
        cell.Attributes["role"] = "gridcell";
        if (!string.IsNullOrEmpty(title))
        {
            cell.Attributes["title"] = title;
        }

        return cell;
    }

    public static Div HeaderCell(string text, string extraClass = "", Action? onClick = null)
    {
        var cell = new Div
        {
            Class = "wt-mt-cell wt-mt-hcell" + (string.IsNullOrEmpty(extraClass) ? string.Empty : " " + extraClass),
            Children = [new Span(text) { Class = "wt-mt-cell-text" }],
        };
        cell.Attributes["role"] = "columnheader";
        if (onClick is not null)
        {
            cell.OnClick = e =>
            {
                e.StopPropagation();
                onClick();
            };
        }

        return cell;
    }

    public static Div ResizableHeaderCell(ManagementColumnResize resize, string key, string text, string extraClass = "", Action? onClick = null)
    {
        var resizer = new Div
        {
            Class = "wt-col-resizer wt-mt-resizer",
            Role = Role.Separator,
            TabIndex = 0,
        };
        resizer.Attributes["aria-label"] = "调整" + text + "列宽";
        resizer.OnPointerDown = e => resize.Begin(key, e);
        resizer.OnPointerMove = e => resize.Move(key, e);
        resizer.OnPointerUp = e => resize.End(key, e, cancel: false);
        resizer.OnPointerCancel = e => resize.End(key, e, cancel: true);
        resizer.OnDoubleClick = e =>
        {
            e.PreventDefault();
            e.StopPropagation();
            resize.Reset(key);
        };
        resizer.OnClick = e => e.StopPropagation();
        var cell = new Div
        {
            Class = "wt-mt-cell wt-mt-hcell" + (string.IsNullOrEmpty(extraClass) ? string.Empty : " " + extraClass),
            Children = [new Span(text) { Class = "wt-mt-cell-text" }, resizer],
        };
        cell.Attributes["role"] = "columnheader";
        if (onClick is not null)
        {
            cell.OnClick = e =>
            {
                e.StopPropagation();
                onClick();
            };
        }

        return cell;
    }

    public static Div Row(
        string style,
        bool selected,
        bool group = false,
        Action<PointerEvent>? onClick = null,
        Action<PointerEvent>? onDoubleClick = null,
        Action<PointerEvent>? onRightClick = null,
        IEnumerable<Node>? cells = null,
        string? ariaLabel = null,
        Ref<Element>? rowRef = null,
        Action<PointerEvent>? onPointerEnter = null,
        Action<PointerEvent>? onPointerLeave = null)
    {
        var row = new Div
        {
            Class = "wt-mt-row" + (selected ? " selected" : string.Empty) + (group ? " group" : string.Empty),
            Style = style,
            Ref = rowRef,
            Role = Role.Row,
            OnClick = onClick,
            OnDoubleClick = onDoubleClick,
            OnPointerEnter = onPointerEnter,
            OnPointerLeave = onPointerLeave,
            OnPointerDown = e =>
            {
                if (e.Button == PointerButtons.Right)
                {
                    e.PreventDefault();
                    e.StopPropagation();
                    onRightClick?.Invoke(e);
                }
            },
        };
        if (ariaLabel is not null)
        {
            row.AriaLabel = ariaLabel;
            row.Attributes["aria-label"] = ariaLabel;
        }

        if (selected)
        {
            row.Attributes["aria-selected"] = "true";
        }

        if (cells is not null)
        {
            foreach (Node cell in cells)
            {
                row.Children.Add(cell);
            }
        }

        return row;
    }

    public static Div EmptyState(string title, string sub, string icon = "")
    {
        var children = new NodeList();
        if (!string.IsNullOrEmpty(icon))
        {
            children.Add(new Div { Class = "wt-mt-empty-ico", Children = [new Text(icon)] });
        }

        children.Add(new Text(title) { Class = "wt-empty-title" });
        children.Add(new Text(sub) { Class = "wt-empty-sub" });
        return new Div { Class = "wt-mt-empty", Children = children };
    }

    public static Node SheetHeader(string title, string sub, NodeList badges, Action onClose, Node? icon = null)
    {
        var main = new Div { Class = "wt-sheet-head-main" };
        if (icon is not null)
        {
            main.Children.Add(icon);
        }

        var badgeHost = new Div { Class = "wt-sheet-badges", Children = badges };
        var titleBlock = new Div
        {
            Class = "wt-sheet-title-block",
            Children =
            [
                new Text(title) { Class = "wt-sheet-title" },
                new Text(sub) { Class = "wt-sheet-sub" },
                badgeHost,
            ],
        };
        main.Children.Add(titleBlock);
        return new Div
        {
            Class = "wt-sheet-header",
            Children = [main, UiKit.IconButton(WtIcons.X, onClose, "关闭详情", size: 17)],
        };
    }

    public static Node Sheet(AppModel model, string aria, Node header, Node? actions, NodeList body)
    {
        return new DetailSheetPanel
        {
            Model = model,
            AriaLabel = aria,
            Header = header,
            Actions = actions,
            Body = new Div { Class = "wt-sheet-body", Children = body },
        };
    }

    public static string ServiceStateClass(ServiceState state) => state switch
    {
        ServiceState.Running => "efficiency",
        ServiceState.Stopped => string.Empty,
        ServiceState.Paused => "suspended",
        ServiceState.StartPending or ServiceState.StopPending or ServiceState.PausePending or ServiceState.ContinuePending => "efficiency",
        _ => string.Empty,
    };

    public static string ConnectionStateClass(ConnectionState state) => state switch
    {
        ConnectionState.Established => "efficiency",
        ConnectionState.Listen => "running",
        ConnectionState.TimeWait or ConnectionState.CloseWait or ConnectionState.FinWait1 or ConnectionState.FinWait2 or ConnectionState.LastAck or ConnectionState.Closing => "suspended",
        _ => string.Empty,
    };

    internal static bool IsIconPath(string? path) =>
        !string.IsNullOrWhiteSpace(path)
        && (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".cpl", StringComparison.OrdinalIgnoreCase));

    internal readonly record struct HoverField(string Label, string Value, bool Mono = false);

    /// <summary>Builds one hidden hover detail card for a management row; shown by <see cref="RowTipController"/>.</summary>
    internal static Div HoverTip(Ref<Element> tipRef, string title, string? subtitle, IReadOnlyList<HoverField> fields, string? note = null)
    {
        var tip = new Div
        {
            Class = "wt-row-tip",
            Ref = tipRef,
            Style = "display:none;",
        };
        tip.Attributes["role"] = "tooltip";
        tip.Attributes["aria-hidden"] = "true";
        var head = new Div { Class = "wt-row-tip-head" };
        head.Children.Add(new Text(string.IsNullOrWhiteSpace(title) ? "—" : title) { Class = "wt-row-tip-title" });
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            head.Children.Add(new Text(subtitle!) { Class = "wt-row-tip-sub" });
        }

        tip.Children.Add(head);
        if (fields.Count > 0)
        {
            var kv = new Div { Class = "wt-row-tip-kv" };
            for (int i = 0; i < fields.Count; i++)
            {
                HoverField field = fields[i];
                var line = new Div { Class = "wt-row-tip-field" };
                line.Children.Add(new Text(field.Label) { Class = "wt-row-tip-label" });
                line.Children.Add(new Text(string.IsNullOrWhiteSpace(field.Value) ? "—" : field.Value)
                {
                    Class = field.Mono ? "wt-row-tip-value mono" : "wt-row-tip-value",
                });
                kv.Children.Add(line);
            }

            tip.Children.Add(kv);
        }

        if (!string.IsNullOrWhiteSpace(note))
        {
            tip.Children.Add(new Text(Shorten(note!, 220)) { Class = "wt-row-tip-note" });
        }

        return tip;
    }

    private static string Shorten(string text, int max)
    {
        if (text.Length <= max)
        {
            return text;
        }

        return text[..(max - 1)] + "…";
    }
}

/// <summary>
/// Shows one hover card at a time above the management page using page-relative absolute coordinates.
/// Cards are prebuilt per rendered row and toggled with style overrides, so hovering never rebuilds the table.
/// </summary>
internal sealed class RowTipController
{
    private readonly Ref<Element> _pageRef = new();
    private Element? _active;

    public Ref<Element> PageRootRef => _pageRef;

    public void Show(Ref<Element> tipRef, PointerEvent e, Action<Action>? requestAfterLayout)
    {
        Element? tip = tipRef.Current;
        Element? page = _pageRef.Current;
        Element? row = e.CurrentTarget;
        if (tip is null || page is null || row is null)
        {
            return;
        }

        if (_active is not null && !ReferenceEquals(_active, tip))
        {
            _active.SetStyleOverride("display", "none");
        }

        Rect rowRect = row.GetBoundingClientRect();
        Rect pageRect = page.GetBoundingClientRect();
        if (rowRect.Width <= 0 || rowRect.Height <= 0 || pageRect.Width <= 0 || pageRect.Height <= 0)
        {
            return;
        }

        _active = tip;
        tip.SetStyleOverride("left", (rowRect.Left - pageRect.Left + 16).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "px");
        tip.SetStyleOverride("top", (rowRect.Bottom - pageRect.Top + 6).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "px");
        tip.SetStyleOverride("display", "block");
        requestAfterLayout?.Invoke(() => Adjust(tip, rowRect, pageRect));
    }

    private void Adjust(Element tip, Rect rowRect, Rect pageRect)
    {
        if (!ReferenceEquals(_active, tip))
        {
            return;
        }

        Rect tipRect = tip.GetBoundingClientRect();
        if (tipRect.Width <= 0 || tipRect.Height <= 0)
        {
            return;
        }

        double left = rowRect.Left - pageRect.Left + 16;
        left = Math.Clamp(left, 8, Math.Max(8, pageRect.Width - tipRect.Width - 8));
        double top = rowRect.Bottom - pageRect.Top + 6;
        if (top + tipRect.Height > pageRect.Height - 8)
        {
            top = rowRect.Top - pageRect.Top - tipRect.Height - 6;
        }

        top = Math.Clamp(top, 8, Math.Max(8, pageRect.Height - tipRect.Height - 8));
        tip.SetStyleOverride("left", left.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "px");
        tip.SetStyleOverride("top", top.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "px");
    }

    public void Hide(Ref<Element> tipRef)
    {
        if (tipRef.Current is { } tip && ReferenceEquals(_active, tip))
        {
            Hide();
        }
    }

    public void Hide()
    {
        _active?.SetStyleOverride("display", "none");
        _active = null;
    }
}
