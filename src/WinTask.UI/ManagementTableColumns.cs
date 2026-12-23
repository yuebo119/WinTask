using System;
using System.Collections.Generic;
using AwAUI.Platform;
using AwAUI.UI;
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
        (e.CurrentTarget ?? e.Target)?.SetPointerCapture(e.PointerId);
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

        (e.CurrentTarget ?? e.Target)?.ReleasePointerCapture(e.PointerId);
        bool moved = _moved;
        _dragging = false;
        _dragKey = null;
        _pointerId = 0;
        _moved = false;
        if (cancel || !moved)
        {
            RestoreLayout();
            return;
        }

        double viewport = MeasureViewport();
        TableColumnLayoutResult layout = TableColumnLayout.Compute(_specs, _getPreferred(), viewport, key, _previewWidth);
        TableColumnSpec? dragged = FindSpec(key);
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

        _ = dragged;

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
