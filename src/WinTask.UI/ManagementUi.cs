using System;
using System.Collections.Generic;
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
        Ref<Element>? rowRef = null)
    {
        var row = new Div
        {
            Class = "wt-mt-row" + (selected ? " selected" : string.Empty) + (group ? " group" : string.Empty),
            Style = style,
            Ref = rowRef,
            Role = Role.Row,
            OnClick = onClick,
            OnDoubleClick = onDoubleClick,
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
}
