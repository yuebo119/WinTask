using System;
using System.Collections.Generic;
using AwAUI.Platform;
using AwAUI.UI;
using WinTask.Domain;
using WinTask.Engine;

namespace WinTask.UI;

/// <summary>
/// Shared live-resize controller for DOM-rendered management tables. Header and every row use
/// the same CSS grid template variable (--wt-mcols), updated in place while dragging; widths are
/// persisted on drop through the page callback. Layout always fits the viewport (no horizontal scrollbar).
/// </summary>
internal sealed class ManagementColumnResize
{
    // 0.5 px slack absorbs sub-pixel grid track rounding so the list never reports horizontal overflow.
    private const double ContentPadding = 28.5;
    private readonly IReadOnlyList<TableColumnSpec> _specs;
    private readonly Func<IReadOnlyDictionary<string, double>> _getPreferred;
    private readonly Action<IReadOnlyDictionary<string, double>> _commit;
    private readonly Ref<Element> _tableRef = new();
    private string? _dragKey;
    private long _pointerId;
    private double _startX;
    private double _startWidth;
    private double _previewWidth;
    private double _lastViewportWidth;
    private bool _dragging;
    private bool _moved;
    private Element? _captureTarget;
    private object? _interactionToken;

    public ManagementColumnResize(
        IReadOnlyList<TableColumnSpec> specs,
        Func<IReadOnlyDictionary<string, double>> getPreferred,
        Action<IReadOnlyDictionary<string, double>> commit)
    {
        _specs = specs;
        _getPreferred = getPreferred;
        _commit = commit;
    }

    public Ref<Element> TableRef => _tableRef;

    public TableColumnSpec? Spec(string key) => FindSpec(key);

    /// <summary>Current persisted/default width used for initial ARIA values before layout.</summary>
    public double PreferredWidth(string key)
    {
        TableColumnSpec? spec = FindSpec(key);
        if (spec is null)
        {
            return 0;
        }

        return _getPreferred().TryGetValue(key, out double custom)
            ? TableColumnLayout.Clamp(spec, custom)
            : Math.Clamp(spec.DefaultWidth, spec.MinWidth, spec.MaxWidth);
    }

    public void KeyDown(string key, KeyEvent e)
    {
        TableColumnSpec? spec = FindSpec(key);
        if (spec is null)
        {
            return;
        }

        if (e.Key == "Escape" && _dragging && _dragKey == key)
        {
            CancelDrag(key);
            e.PreventDefault();
            e.StopPropagation();
            return;
        }

        double current = PreferredWidth(key);
        double step = (e.Modifiers & KeyModifiers.Shift) != 0
            ? ResizeConstraints.SplitterLargeStep
            : ResizeConstraints.SplitterStep;
        switch (e.Key)
        {
            case "ArrowLeft":
                e.PreventDefault();
                CommitWidth(key, TableColumnLayout.Clamp(spec, current - step));
                break;
            case "ArrowRight":
                e.PreventDefault();
                CommitWidth(key, TableColumnLayout.Clamp(spec, current + step));
                break;
            case "Home":
            case "Enter":
                e.PreventDefault();
                Reset(key);
                break;
        }
    }

    public string BuildStyle(double viewportWidth = 0)
    {
        double width = viewportWidth > 0 ? viewportWidth : (_lastViewportWidth > 0 ? _lastViewportWidth : 1000d);
        _lastViewportWidth = width;
        TableColumnLayoutResult layout = Compute(width);
        return "--wt-mcols: " + layout.Tracks + ";";
    }

    public void ApplyToRoot()
    {
        if (_tableRef.Current is not { } root)
        {
            return;
        }

        double width = root.GetBoundingClientRect().Width;
        if (width <= 0)
        {
            return;
        }

        double contentWidth = Math.Max(120d, width - ContentPadding);
        _lastViewportWidth = contentWidth;
        if (_dragging)
        {
            return;
        }

        TableColumnLayoutResult layout = Compute(contentWidth);
        root.SetStyleOverride("--wt-mcols", layout.Tracks);
    }

    public void Begin(string key, PointerEvent e)
    {
        if (e.Button != PointerButtons.Left)
        {
            return;
        }

        double width = MeasureViewport();
        TableColumnLayoutResult layout = Compute(width);
        if (!layout.Widths.TryGetValue(key, out double current))
        {
            return;
        }

        e.PreventDefault();
        e.StopPropagation();
        _dragKey = key;
        _pointerId = e.PointerId;
        _startX = e.Position.X;
        _startWidth = current;
        _previewWidth = current;
        _dragging = true;
        _moved = false;
        _interactionToken = ResizeInteraction.Begin(() => CancelActiveDrag());
        _captureTarget = e.CurrentTarget ?? e.Target;
        _captureTarget?.Focus();
        _captureTarget?.SetPointerCapture(e.PointerId);
    }

    public void Move(string key, PointerEvent e)
    {
        if (!_dragging || _dragKey != key || e.PointerId != _pointerId)
        {
            return;
        }

        e.PreventDefault();
        e.StopPropagation();
        TableColumnSpec? spec = FindSpec(key);
        if (spec is null)
        {
            return;
        }

        double requested = TableColumnLayout.Clamp(spec, _startWidth + (e.Position.X - _startX));
        double viewport = MeasureViewport();
        _previewWidth = requested;
        _moved = true;
        e.CurrentTarget?.SetAttributeOverride("aria-valuenow", requested.ToString("0", System.Globalization.CultureInfo.InvariantCulture));
        TableColumnLayoutResult layout = TableColumnLayout.Compute(_specs, _getPreferred(), viewport, key, requested);
        if (_tableRef.Current is { } root)
        {
            root.SetStyleOverride("--wt-mcols", layout.Tracks);
        }
    }

    public void End(string key, PointerEvent e, bool cancel)
    {
        if (!_dragging || _dragKey != key)
        {
            return;
        }

        _captureTarget?.ReleasePointerCapture(e.PointerId);
        _captureTarget = null;
        ReleaseInteraction();
        bool moved = _moved;
        double previewWidth = _previewWidth;
        _dragging = false;
        _dragKey = null;
        _pointerId = 0;
        _moved = false;
        if (cancel || !moved)
        {
            RestoreLayout();
            return;
        }

        CommitWidth(key, previewWidth);
    }

    /// <summary>Escape during drag: restore the pre-drag layout and pointer capture without committing.</summary>
    public void CancelDrag(string key)
    {
        if (!_dragging || _dragKey != key)
        {
            return;
        }

        _captureTarget?.ReleasePointerCapture(_pointerId);
        _captureTarget = null;
        ReleaseInteraction();
        _dragging = false;
        _dragKey = null;
        _pointerId = 0;
        _moved = false;
        RestoreLayout();
    }

    /// <summary>Cancels the active drag from the shared Escape hook; returns false when idle.</summary>
    public bool CancelActiveDrag()
    {
        if (!_dragging || _dragKey is null)
        {
            return false;
        }

        CancelDrag(_dragKey);
        return true;
    }

    private void ReleaseInteraction()
    {
        if (_interactionToken is { } token)
        {
            ResizeInteraction.End(token);
            _interactionToken = null;
        }
    }

    /// <summary>Applies a keyboard-driven width change through the same fit-to-width layout as pointer drops.</summary>
    private void CommitWidth(string key, double requested)
    {
        double viewport = MeasureViewport();
        TableColumnLayoutResult layout = TableColumnLayout.Compute(_specs, _getPreferred(), viewport, key, requested);
        var next = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, double> pair in _getPreferred())
        {
            next[pair.Key] = pair.Value;
        }

        for (int i = 0; i < _specs.Count; i++)
        {
            if (!_specs[i].Elastic && layout.Widths.TryGetValue(_specs[i].Key, out double width))
            {
                next[_specs[i].Key] = width;
            }
        }

        _commit(next);
        if (_tableRef.Current is { } root)
        {
            root.SetStyleOverride("--wt-mcols", null);
        }
    }

    public void Reset(string key)
    {
        TableColumnSpec? spec = FindSpec(key);
        if (spec is null)
        {
            return;
        }

        var next = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, double> pair in _getPreferred())
        {
            if (!string.Equals(pair.Key, key, StringComparison.Ordinal))
            {
                next[pair.Key] = pair.Value;
            }
        }

        _commit(next);
        if (_tableRef.Current is { } root)
        {
            root.SetStyleOverride("--wt-mcols", null);
        }
    }

    private void RestoreLayout()
    {
        if (_tableRef.Current is { } root)
        {
            double width = root.GetBoundingClientRect().Width;
            double contentWidth = width > 0 ? Math.Max(120d, width - ContentPadding) : _lastViewportWidth;
            TableColumnLayoutResult layout = Compute(contentWidth);
            root.SetStyleOverride("--wt-mcols", layout.Tracks);
        }
    }

    private double MeasureViewport()
    {
        if (_tableRef.Current is { } root)
        {
            double width = root.GetBoundingClientRect().Width;
            if (width > 0)
            {
                return Math.Max(120d, width - ContentPadding);
            }
        }

        return _lastViewportWidth > 0 ? _lastViewportWidth : 1000d;
    }

    private TableColumnLayoutResult Compute(double viewportWidth)
    {
        if (_dragging && _dragKey is not null)
        {
            return TableColumnLayout.Compute(_specs, _getPreferred(), viewportWidth, _dragKey, _previewWidth);
        }

        return TableColumnLayout.Compute(_specs, _getPreferred(), viewportWidth);
    }

    private TableColumnSpec? FindSpec(string key)
    {
        for (int i = 0; i < _specs.Count; i++)
        {
            if (string.Equals(_specs[i].Key, key, StringComparison.Ordinal))
            {
                return _specs[i];
            }
        }

        return null;
    }
}
