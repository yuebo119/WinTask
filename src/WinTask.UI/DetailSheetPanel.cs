using System;
using System.Globalization;
using AwAUI.Platform;
using AwAUI.UI;

namespace WinTask.UI;

/// <summary>Non-modal detail sheet with draggable left edge (360–640 px) and bottom-drawer height (40–90%).</summary>
public sealed class DetailSheetPanel : Component
{
    private const double MinWidth = 360;
    private const double MaxWidth = 640;
    private const double DefaultWidth = 448;
    private const double MinHeightPercent = 40;
    private const double MaxHeightPercent = 90;
    private const double DefaultHeightPercent = 72;

    private readonly Ref<Element> _panelRef = new();
    private bool _vertical;
    private long _pointerId;
    private double _startX;
    private double _startY;
    private double _startWidth;
    private double _startPercent;
    private double _startPanelHeight;
    private double _dragWidth;
    private double _dragPercent;
    private long _lastResetTime;

    public AppModel? Model { get; set; }

    public bool Animated { get; set; }

    public bool Leaving { get; set; }

    public string AriaLabel { get; set; } = "详情";

    public Node? Header { get; set; }

    public Node? Actions { get; set; }

    public Node? Body { get; set; }

    protected override Node Build()
    {
        AppModel? model = Model;
        UiState ui = model?.Ui.Peek() ?? new UiState();
        string style = string.Create(
            CultureInfo.InvariantCulture,
            $"--wt-sheet-w:{ui.DetailSheetWidth:0.#}px;--wt-sheet-h:{ui.DetailSheetHeightPercent:0.#}%;");
        var children = new NodeList();
        if (Header is not null)
        {
            children.Add(Header);
        }

        if (Actions is not null)
        {
            children.Add(Actions);
        }

        if (Body is not null)
        {
            children.Add(Body);
        }

        children.Add(new Div
        {
            Class = "wt-sheet-resizer-v",
            Role = Role.Separator,
            TabIndex = 0,
            AriaLabel = "调整详情面板宽度",
            OnPointerDown = e => OnResizeDown(e, vertical: true),
            OnPointerMove = OnResizeMove,
            OnPointerUp = OnResizeUp,
            OnPointerCancel = OnResizeCancel,
            OnKeyDown = OnResizeKey,
        });
        children.Add(new Div
        {
            Class = "wt-sheet-resizer-h",
            Role = Role.Separator,
            TabIndex = 0,
            AriaLabel = "调整详情面板高度",
            OnPointerDown = e => OnResizeDown(e, vertical: false),
            OnPointerMove = OnResizeMove,
            OnPointerUp = OnResizeUp,
            OnPointerCancel = OnResizeCancel,
            OnKeyDown = OnResizeKey,
        });

        var panel = new Div
        {
            Class = "wt-sheet-panel" + (Leaving ? " wt-sheet-leave" : Animated ? " wt-sheet-enter" : string.Empty),
            AriaLabel = AriaLabel,
            Ref = _panelRef,
            Style = style,
            Children = children,
        };
        panel.Attributes["role"] = "complementary";
        return Loc.Apply(panel);
    }

    protected override bool PropsEqual(Component other)
    {
        if (other is not DetailSheetPanel panel)
        {
            return false;
        }

        return ReferenceEquals(Model, panel.Model)
            && Animated == panel.Animated
            && Leaving == panel.Leaving
            && AriaLabel == panel.AriaLabel
            && ReferenceEquals(Header, panel.Header)
            && ReferenceEquals(Actions, panel.Actions)
            && ReferenceEquals(Body, panel.Body);
    }

    protected override void AdoptProps(Component other)
    {
        if (other is not DetailSheetPanel panel)
        {
            return;
        }

        Model = panel.Model;
        Animated = panel.Animated;
        Leaving = panel.Leaving;
        AriaLabel = panel.AriaLabel;
        Header = panel.Header;
        Actions = panel.Actions;
        Body = panel.Body;
    }

    private void OnResizeDown(PointerEvent e, bool vertical)
    {
        if (e.Button != PointerButtons.Left || Model is null)
        {
            return;
        }

        e.PreventDefault();
        e.StopPropagation();
        long now = Environment.TickCount64;
        if (now - _lastResetTime <= 400)
        {
            _lastResetTime = 0;
            ResetToDefault();
            return;
        }

        _lastResetTime = now;
        UiState ui = Model.Ui.Peek();
        _vertical = vertical;
        _pointerId = e.PointerId;
        _startX = e.Position.X;
        _startY = e.Position.Y;
        _startWidth = ui.DetailSheetWidth;
        _startPercent = ui.DetailSheetHeightPercent;
        _dragWidth = _startWidth;
        _dragPercent = _startPercent;
        _startPanelHeight = Math.Max(1, _panelRef.Current?.GetBoundingClientRect().Height ?? 1);
        e.Target?.SetPointerCapture(e.PointerId);
    }

    private void OnResizeMove(PointerEvent e)
    {
        if (e.PointerId != _pointerId || _panelRef.Current is not { } panel)
        {
            return;
        }

        if (_vertical)
        {
            double width = Math.Clamp(_startWidth + (_startX - e.Position.X), MinWidth, MaxWidth);
            if (Math.Abs(width - _dragWidth) < 0.5)
            {
                return;
            }

            _dragWidth = width;
            panel.SetStyleOverride("--wt-sheet-w", width.ToString("0.#", CultureInfo.InvariantCulture) + "px");
        }
        else
        {
            double delta = _startY - e.Position.Y;
            double percent = Math.Clamp(_startPercent * (_startPanelHeight + delta) / _startPanelHeight, MinHeightPercent, MaxHeightPercent);
            if (Math.Abs(percent - _dragPercent) < 0.1)
            {
                return;
            }

            _dragPercent = percent;
            panel.SetStyleOverride("--wt-sheet-h", percent.ToString("0.#", CultureInfo.InvariantCulture) + "%");
        }
    }

    private void OnResizeUp(PointerEvent e)
    {
        if (e.PointerId != _pointerId)
        {
            return;
        }

        e.Target?.ReleasePointerCapture(e.PointerId);
        _pointerId = 0;
        if (Model is not null)
        {
            if (_vertical)
            {
                Model.SetDetailSheetWidth(_dragWidth);
            }
            else
            {
                Model.SetDetailSheetHeightPercent(_dragPercent);
            }
        }
    }

    private void OnResizeCancel(PointerEvent e)
    {
        if (e.PointerId != _pointerId)
        {
            return;
        }

        _pointerId = 0;
        if (Model is not null && _panelRef.Current is { } panel)
        {
            UiState ui = Model.Ui.Peek();
            panel.SetStyleOverride("--wt-sheet-w", ui.DetailSheetWidth.ToString("0.#", CultureInfo.InvariantCulture) + "px");
            panel.SetStyleOverride("--wt-sheet-h", ui.DetailSheetHeightPercent.ToString("0.#", CultureInfo.InvariantCulture) + "%");
        }
    }

    private void OnResizeKey(KeyEvent e)
    {
        if (Model is null)
        {
            return;
        }

        UiState ui = Model.Ui.Peek();
        double step = (e.Modifiers & KeyModifiers.Shift) != 0 ? 48 : 16;
        switch (e.Key)
        {
            case "ArrowLeft":
                Model.SetDetailSheetWidth(ui.DetailSheetWidth + step);
                e.PreventDefault();
                break;
            case "ArrowRight":
                Model.SetDetailSheetWidth(ui.DetailSheetWidth - step);
                e.PreventDefault();
                break;
            case "ArrowUp":
                Model.SetDetailSheetHeightPercent(ui.DetailSheetHeightPercent + 6);
                e.PreventDefault();
                break;
            case "ArrowDown":
                Model.SetDetailSheetHeightPercent(ui.DetailSheetHeightPercent - 6);
                e.PreventDefault();
                break;
            case "Home":
            case "Enter":
                ResetToDefault();
                e.PreventDefault();
                break;
        }
    }

    private void ResetToDefault()
    {
        if (Model is null)
        {
            return;
        }

        Model.SetDetailSheetWidth(DefaultWidth);
        Model.SetDetailSheetHeightPercent(DefaultHeightPercent);
    }
}
