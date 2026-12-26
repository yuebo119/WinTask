using System;
using System.Globalization;
using AwAUI.Platform;
using AwAUI.UI;
using WinTask.Domain;

namespace WinTask.UI;

/// <summary>
/// Shared pointer/keyboard separator used by resizable panels. Keeps pointer capture, clamping,
/// double-click reset, transient preview and ARIA attributes consistent across splitters.
/// </summary>
internal sealed class SplitterHandle
{
    private const double DoubleClickMs = 400;

    private long _lastPointerDownMs;
    private long _pointerId;
    private double _startAxis;
    private double _startValue;
    private double _currentValue;
    private double _dragScale = 1;
    private bool _dragging;
    private bool _moved;
    private Element? _handleElement;
    private Element? _captureTarget;
    private object? _interactionToken;

    public bool Vertical { get; init; } = true;

    public string ExtraClass { get; init; } = string.Empty;

    public Func<double, string> AriaLabel { get; init; } = static value => value.ToString("0", CultureInfo.InvariantCulture);

    public string Tooltip { get; init; } = string.Empty;

    public double Min { get; init; }

    public double Max { get; init; }

    public double Step { get; init; } = ResizeConstraints.SplitterStep;

    public double LargeStep { get; init; } = ResizeConstraints.SplitterLargeStep;

    /// <summary>+1 when moving right/down increases the value, -1 when moving left/up increases it.</summary>
    public double Direction { get; init; } = 1;

    public Func<double> GetValue { get; init; } = static () => 0;

    public Func<double>? GetAvailableMax { get; init; }

    public Func<double>? GetDragScale { get; init; }

    public Action<double>? Preview { get; init; }

    public Action<double>? Commit { get; init; }

    public Action? Cancel { get; init; }

    public Action? Reset { get; init; }

    public double? DraggingValue => _dragging ? _currentValue : null;

    /// <summary>Escape/cancel path shared by the handle key handler and the owning page's preview hook.</summary>
    public bool CancelActiveDrag()
    {
        if (!_dragging)
        {
            return false;
        }

        double restore = _startValue;
        _captureTarget?.ReleasePointerCapture(_pointerId);
        _lastPointerDownMs = 0;
        FinishDrag(restoreValue: restore, keepAriaValue: false);
        Cancel?.Invoke();
        return true;
    }

    public Div Build()
    {
        double current = CurrentValue();
        string classes = "wt-splitter wt-splitter-" + (Vertical ? "v" : "h");
        if (!string.IsNullOrEmpty(ExtraClass))
        {
            classes += " " + ExtraClass;
        }

        var handle = new Div
        {
            Class = classes,
            Role = Role.Separator,
            TabIndex = 0,
            AriaLabel = AriaLabel(current),
            Style = _dragging ? "--wt-splitter-active: var(--wt-primary);" : string.Empty,
            OnPointerDown = OnPointerDown,
            OnPointerMove = OnPointerMove,
            OnPointerUp = OnPointerUp,
            OnPointerCancel = OnPointerCancelCore,
            OnKeyDown = OnKeyDown,
            Children = [new Div { Class = "wt-splitter-line" }],
        };
        handle.Attributes["aria-orientation"] = Vertical ? "vertical" : "horizontal";
        handle.Attributes["aria-valuemin"] = FormatValue(Min);
        handle.Attributes["aria-valuemax"] = FormatValue(EffectiveMax());
        handle.Attributes["aria-valuenow"] = FormatValue(current);
        if (!string.IsNullOrEmpty(Tooltip))
        {
            handle.Attributes["title"] = Tooltip;
        }

        return handle;
    }

    private static string FormatValue(double value) => value.ToString("0", CultureInfo.InvariantCulture);

    private double EffectiveMax()
    {
        double available = GetAvailableMax?.Invoke() ?? Max;
        if (!double.IsFinite(available))
        {
            available = Max;
        }

        return Math.Clamp(Math.Min(Max, available), Min, Max);
    }

    private double CurrentValue()
    {
        double current = GetValue();
        if (!double.IsFinite(current))
        {
            current = Min;
        }

        return Math.Clamp(current, Min, EffectiveMax());
    }

    private void OnPointerDown(PointerEvent e)
    {
        if (e.Button != PointerButtons.Left)
        {
            return;
        }

        e.PreventDefault();
        e.StopPropagation();
        long now = Environment.TickCount64;
        if (now - _lastPointerDownMs <= DoubleClickMs)
        {
            _lastPointerDownMs = 0;
            Reset?.Invoke();
            return;
        }

        _lastPointerDownMs = now;
        double current = CurrentValue();
        double scale = GetDragScale?.Invoke() ?? 1;
        _pointerId = e.PointerId;
        _startAxis = Vertical ? e.Position.X : e.Position.Y;
        _startValue = current;
        _currentValue = current;
        _dragScale = double.IsFinite(scale) && scale > 0 ? scale : 1;
        _dragging = true;
        _moved = false;
        _interactionToken = ResizeInteraction.Begin(() => CancelActiveDrag());
        _handleElement = e.CurrentTarget;
        _captureTarget = e.Target ?? e.CurrentTarget;
        _handleElement?.Focus();
        _handleElement?.SetStyleOverride("--wt-splitter-active", "var(--wt-primary)");
        _captureTarget?.SetPointerCapture(e.PointerId);
    }

    private void OnPointerMove(PointerEvent e)
    {
        if (!_dragging || e.PointerId != _pointerId)
        {
            return;
        }

        double axis = (Vertical ? e.Position.X : e.Position.Y) - _startAxis;
        double next = Math.Clamp(_startValue + (axis * Direction * _dragScale), Min, EffectiveMax());
        if (Math.Abs(next - _currentValue) < 0.05)
        {
            return;
        }

        _moved = true;
        _currentValue = next;
        _handleElement?.SetAttributeOverride("aria-valuenow", FormatValue(next));
        Preview?.Invoke(next);
    }

    private void OnPointerUp(PointerEvent e)
    {
        if (!_dragging || e.PointerId != _pointerId)
        {
            return;
        }

        bool moved = _moved;
        double finalValue = _currentValue;
        _captureTarget?.ReleasePointerCapture(e.PointerId);
        FinishDrag(restoreValue: finalValue, keepAriaValue: true);
        if (moved)
        {
            _lastPointerDownMs = 0;
            Commit?.Invoke(finalValue);
        }
    }

    private void OnPointerCancelCore(PointerEvent e)
    {
        if (!_dragging || e.PointerId != _pointerId)
        {
            return;
        }

        _captureTarget?.ReleasePointerCapture(e.PointerId);
        double restore = _startValue;
        _lastPointerDownMs = 0;
        FinishDrag(restoreValue: restore, keepAriaValue: false);
        Cancel?.Invoke();
    }

    private void FinishDrag(double restoreValue, bool keepAriaValue)
    {
        if (_interactionToken is { } token)
        {
            ResizeInteraction.End(token);
            _interactionToken = null;
        }

        _handleElement?.SetStyleOverride("--wt-splitter-active", null);
        _handleElement?.SetAttributeOverride("aria-valuenow", keepAriaValue ? FormatValue(restoreValue) : null);
        _dragging = false;
        _moved = false;
        _pointerId = 0;
        _handleElement = null;
        _captureTarget = null;
    }

    private void OnKeyDown(KeyEvent e)
    {
        if (e.Key == "Escape" && CancelActiveDrag())
        {
            e.PreventDefault();
            e.StopPropagation();
            return;
        }

        double current = CurrentValue();
        double step = (e.Modifiers & KeyModifiers.Shift) != 0 ? LargeStep : Step;
        double axisStep = 0;
        if (Vertical)
        {
            axisStep = e.Key switch
            {
                "ArrowRight" => step,
                "ArrowLeft" => -step,
                _ => 0,
            };
        }
        else
        {
            axisStep = e.Key switch
            {
                "ArrowDown" => step,
                "ArrowUp" => -step,
                _ => 0,
            };
        }

        if (axisStep != 0)
        {
            e.PreventDefault();
            double next = Math.Clamp(current + (axisStep * Direction), Min, EffectiveMax());
            if (Math.Abs(next - current) >= 0.05)
            {
                Commit?.Invoke(next);
            }

            return;
        }

        if (e.Key is "Home" or "Enter")
        {
            e.PreventDefault();
            Reset?.Invoke();
        }
    }
}
