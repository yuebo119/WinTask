using System;
using System.Collections.Generic;
using System.Globalization;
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

    public static Div SearchBox(
        string value,
        string placeholder,
        Action<string> onInput,
        Ref<Element>? searchRef = null,
        bool toolbar = false,
        Action<string>? onSubmit = null)
    {
        var input = new Input
        {
            Value = value,
            Placeholder = placeholder,
            AriaLabel = placeholder,
            Ref = searchRef,
            OnInput = e => onInput(e.Value),
        };
        if (onSubmit is not null)
        {
            input.OnSubmit = e => onSubmit(e.Value);
        }

        NodeList children =
        [
            UiKit.Icon(WtIcons.Search, 16, "wt-search-icon"),
            input,
        ];
        if (toolbar)
        {
            children.Add(new Span("Ctrl F") { Class = "wt-kbd" });
        }

        return new Div
        {
            Class = "wt-search",
            Children = children,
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

    public static Div HeaderCell(string text, string extraClass = "", Action? onClick = null, bool sorted = false, bool descending = false)
    {
        var cell = new Div
        {
            Class = "wt-mt-cell wt-mt-hcell" + (string.IsNullOrEmpty(extraClass) ? string.Empty : " " + extraClass),
            Children = HeaderChildren(text, onClick is not null, sorted, descending),
        };
        cell.Attributes["role"] = "columnheader";
        WireSortableHeader(cell, text, onClick, sorted, descending);
        return cell;
    }

    public static Div ResizableHeaderCell(
        ManagementColumnResize resize,
        string key,
        string text,
        string extraClass = "",
        Action? onClick = null,
        bool sorted = false,
        bool descending = false)
    {
        var resizer = new Div
        {
            Class = "wt-col-resizer wt-mt-resizer",
            Role = Role.Separator,
            TabIndex = 0,
        };
        resizer.Attributes["aria-label"] = "调整" + text + "列宽";
        TableColumnSpec? spec = resize.Spec(key);
        resizer.Attributes["aria-valuemin"] = (spec?.MinWidth ?? 0).ToString("0", CultureInfo.InvariantCulture);
        resizer.Attributes["aria-valuemax"] = (spec?.MaxWidth ?? 0).ToString("0", CultureInfo.InvariantCulture);
        resizer.Attributes["aria-valuenow"] = resize.PreferredWidth(key).ToString("0", CultureInfo.InvariantCulture);
        resizer.OnPointerDown = e => resize.Begin(key, e);
        resizer.OnPointerMove = e => resize.Move(key, e);
        resizer.OnPointerUp = e => resize.End(key, e, cancel: false);
        resizer.OnPointerCancel = e => resize.End(key, e, cancel: true);
        resizer.OnKeyDown = e => resize.KeyDown(key, e);
        resizer.OnDoubleClick = e =>
        {
            e.PreventDefault();
            e.StopPropagation();
            resize.Reset(key);
        };
        resizer.OnClick = e => e.StopPropagation();
        NodeList children = HeaderChildren(text, onClick is not null, sorted, descending);
        children.Add(resizer);
        var cell = new Div
        {
            Class = "wt-mt-cell wt-mt-hcell" + (string.IsNullOrEmpty(extraClass) ? string.Empty : " " + extraClass),
            Children = children,
        };
        cell.Attributes["role"] = "columnheader";
        WireSortableHeader(cell, text, onClick, sorted, descending);
        return cell;
    }

    private static NodeList HeaderChildren(string text, bool sortable, bool sorted, bool descending)
    {
        var children = new NodeList
        {
            new Span(text) { Class = "wt-mt-cell-text" },
        };
        if (sortable)
        {
            AwAUI.Svg.SvgDocument icon = sorted && descending ? WtIcons.ArrowDown : WtIcons.ArrowUp;
            string iconClass = sorted ? "wt-sort-arrow" : "wt-sort-arrow wt-sort-idle";
            children.Add(UiKit.Icon(icon, 12, iconClass));
        }

        return children;
    }

    private static void WireSortableHeader(Div cell, string text, Action? onClick, bool sorted, bool descending)
    {
        if (onClick is null)
        {
            return;
        }

        cell.Class += " sortable" + (sorted ? " sorted" : string.Empty);
        cell.TabIndex = 0;
        cell.OnClick = e =>
        {
            e.StopPropagation();
            onClick();
        };
        cell.OnKeyDown = e =>
        {
            if (e.Key is "Enter" or " ")
            {
                e.PreventDefault();
                e.StopPropagation();
                onClick();
            }
        };
        if (sorted)
        {
            cell.Attributes["aria-sort"] = descending ? "descending" : "ascending";
        }

        cell.Attributes["title"] = "点击按" + text + "排序";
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
            main.Children.Add(new Div { Class = "wt-sheet-icon", Children = [icon] });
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

    public static Div SheetCardHead(string title, string? sub = null)
    {
        var children = new NodeList
        {
            new Text(title) { Class = "wt-detail-card-title" },
        };
        if (!string.IsNullOrWhiteSpace(sub))
        {
            children.Add(new Text(sub) { Class = "wt-detail-card-sub" });
        }

        return new Div { Class = "wt-detail-card-head", Children = children };
    }

    public static Div DetailStat(string label, string value, string? sub = null)
    {
        var children = new NodeList
        {
            new Text(label) { Class = "wt-detail-stat-label" },
            new Text(value) { Class = "wt-detail-stat-value" },
        };
        if (!string.IsNullOrWhiteSpace(sub))
        {
            children.Add(new Text(sub) { Class = "wt-detail-stat-sub" });
        }

        return new Div { Class = "wt-detail-stat", Children = children };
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
        head.Children.Add(new Text(string.IsNullOrWhiteSpace(title) ? "—" : Loc.Protected(title)) { Class = "wt-row-tip-title" });
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            head.Children.Add(new Text(Loc.Protected(subtitle)) { Class = "wt-row-tip-sub" });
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
                line.Children.Add(new Text(string.IsNullOrWhiteSpace(field.Value) ? "—" : Loc.Protected(field.Value))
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
/// Shows one hover card at a time above the management page. Cards trigger on the name cell only,
/// wait a short delay, fade in/out and follow the pointer using page-relative coordinates.
/// Cards are prebuilt per rendered row and toggled with style overrides, so hovering never rebuilds the table.
/// </summary>
internal sealed class RowTipController
{
    private readonly Ref<Element> _pageRef = new();
    private Ref<Element>? _activeRef;
    private Element? _activeTip;
    private UIClock? _clock;
    private bool _reduceMotion;
    private Action<Action>? _requestAfterLayout;
    private Point _pointer;
    private double _tipWidth;
    private double _tipHeight;
    private RowTipPhase _phase;
    private double _phaseStartMs;
    private IDisposable? _timer;
    private int _version;

    public Ref<Element> PageRootRef => _pageRef;

    public void Enter(Ref<Element> tipRef, PointerEvent e, UIClock? clock, bool reduceMotion, Action<Action>? requestAfterLayout)
    {
        Element? tip = tipRef.Current;
        if (tip is null)
        {
            return;
        }

        if (_activeTip is not null && !ReferenceEquals(_activeTip, tip))
        {
            _activeTip.SetStyleOverride("display", "none");
        }

        CancelTimer();
        _version++;
        _activeRef = tipRef;
        _activeTip = tip;
        _clock = clock;
        _reduceMotion = reduceMotion;
        _requestAfterLayout = requestAfterLayout;
        _pointer = e.Position;
        _tipWidth = 0;
        _tipHeight = 0;
        if (clock is null)
        {
            ShowTipNow(tip);
            return;
        }

        _phase = RowTipPhase.Pending;
        _phaseStartMs = clock.Now.TotalMilliseconds;
        ScheduleTimer(HoverCardTiming.ShowDelayMs, OnShowDelayElapsed);
    }

    public void Move(Ref<Element> tipRef, PointerEvent e)
    {
        if (_activeRef is null || !ReferenceEquals(_activeRef.Current, tipRef.Current))
        {
            return;
        }

        _pointer = e.Position;
        if (_activeTip is { } tip && _phase is RowTipPhase.FadingIn or RowTipPhase.Visible)
        {
            PositionTip(tip);
        }
    }

    public void Leave(Ref<Element> tipRef)
    {
        if (_activeRef is null || !ReferenceEquals(_activeRef.Current, tipRef.Current) || _activeTip is not { } tip)
        {
            return;
        }

        if (_phase is RowTipPhase.Pending or RowTipPhase.Hidden || _reduceMotion)
        {
            HideTipImmediately(tip);
            ResetState();
            return;
        }

        if (_phase == RowTipPhase.FadingOut)
        {
            return;
        }

        CancelTimer();
        _phase = RowTipPhase.FadingOut;
        _phaseStartMs = ClockNowMs;
        ScheduleTick();
    }

    public void Hide()
    {
        CancelTimer();
        if (_activeTip is { } tip)
        {
            HideTipImmediately(tip);
        }

        ResetState();
    }

    private void OnShowDelayElapsed()
    {
        if (_phase != RowTipPhase.Pending || _activeTip is not { } tip)
        {
            return;
        }

        if (_reduceMotion)
        {
            ShowTipNow(tip);
            return;
        }

        _phase = RowTipPhase.FadingIn;
        _phaseStartMs = ClockNowMs;
        PositionTip(tip);
        tip.SetStyleOverride("display", "flex");
        tip.SetStyleOverride("opacity", "0");
        _requestAfterLayout?.Invoke(() => AfterShown(tip));
        ScheduleTick();
    }

    private void ShowTipNow(Element tip)
    {
        CancelTimer();
        _phase = RowTipPhase.Visible;
        PositionTip(tip);
        tip.SetStyleOverride("display", "flex");
        tip.SetStyleOverride("opacity", "1");
        _requestAfterLayout?.Invoke(() => AfterShown(tip));
    }

    private void AfterShown(Element tip)
    {
        if (!ReferenceEquals(_activeTip, tip))
        {
            return;
        }

        Rect tipRect = tip.GetBoundingClientRect();
        if (tipRect.Width > 0 && tipRect.Height > 0)
        {
            _tipWidth = tipRect.Width;
            _tipHeight = tipRect.Height;
        }

        PositionTip(tip);
    }

    private void ScheduleTick()
    {
        if (!ScheduleTimer(HoverCardTiming.TickMs, Tick))
        {
            FinishAnimation();
        }
    }

    private void Tick()
    {
        if (_activeTip is not { } tip)
        {
            return;
        }

        double elapsed = ClockNowMs - _phaseStartMs;
        if (_phase == RowTipPhase.FadingIn)
        {
            if (elapsed >= HoverCardTiming.FadeInMs)
            {
                _phase = RowTipPhase.Visible;
                tip.SetStyleOverride("opacity", "1");
                return;
            }

            tip.SetStyleOverride("opacity", HoverCardTiming.FadeInAlpha(elapsed).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            ScheduleTick();
        }
        else if (_phase == RowTipPhase.FadingOut)
        {
            if (elapsed >= HoverCardTiming.FadeOutMs)
            {
                HideTipImmediately(tip);
                ResetState();
                return;
            }

            tip.SetStyleOverride("opacity", HoverCardTiming.FadeOutAlpha(elapsed).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            ScheduleTick();
        }
    }

    private void FinishAnimation()
    {
        if (_activeTip is not { } tip)
        {
            return;
        }

        if (_phase == RowTipPhase.FadingIn)
        {
            _phase = RowTipPhase.Visible;
            tip.SetStyleOverride("opacity", "1");
        }
        else if (_phase == RowTipPhase.FadingOut)
        {
            HideTipImmediately(tip);
            ResetState();
        }
    }

    private void PositionTip(Element tip)
    {
        Element? page = _pageRef.Current;
        if (page is null)
        {
            return;
        }

        Rect pageRect = page.GetBoundingClientRect();
        if (pageRect.Width <= 0 || pageRect.Height <= 0)
        {
            return;
        }

        double pointerX = _pointer.X - pageRect.Left;
        double pointerY = _pointer.Y - pageRect.Top;
        const double GapX = 16d;
        const double GapY = 18d;
        double left = pointerX + GapX;
        double top = pointerY + GapY;
        if (_tipWidth > 0 && left + _tipWidth > pageRect.Width - 8d)
        {
            left = pointerX - GapX - _tipWidth;
        }

        if (_tipHeight > 0 && top + _tipHeight > pageRect.Height - 8d)
        {
            top = pointerY - GapY - _tipHeight;
        }

        left = Math.Clamp(left, 8d, Math.Max(8d, pageRect.Width - _tipWidth - 8d));
        top = Math.Clamp(top, 8d, Math.Max(8d, pageRect.Height - _tipHeight - 8d));
        tip.SetStyleOverride("left", left.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "px");
        tip.SetStyleOverride("top", top.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "px");
    }

    private bool ScheduleTimer(int delayMs, Action callback)
    {
        UIClock? clock = _clock;
        if (clock is null)
        {
            return false;
        }

        int version = _version;
        _timer = clock.Schedule(TimeSpan.FromMilliseconds(delayMs), () =>
        {
            if (version != _version)
            {
                return;
            }

            _timer = null;
            callback();
        });
        return true;
    }

    private void CancelTimer()
    {
        _timer?.Dispose();
        _timer = null;
    }

    private void ResetState()
    {
        CancelTimer();
        _version++;
        _phase = RowTipPhase.Hidden;
        _activeRef = null;
        _activeTip = null;
        _tipWidth = 0;
        _tipHeight = 0;
    }

    private double ClockNowMs => _clock?.Now.TotalMilliseconds ?? 0d;

    private static void HideTipImmediately(Element tip)
    {
        tip.SetStyleOverride("display", "none");
        tip.SetStyleOverride("opacity", "0");
    }

    private enum RowTipPhase
    {
        Hidden = 0,
        Pending = 1,
        FadingIn = 2,
        Visible = 3,
        FadingOut = 4,
    }
}
