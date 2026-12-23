using System;
using System.Globalization;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using WinTask.Domain;

namespace WinTask.UI;

/// <summary>
/// Scrollable About pane with an always-visible custom scrollbar. The controller lives with the
/// component so the scroll position survives the shell's periodic snapshot rebuilds.
/// </summary>
public sealed class AboutPane : Component
{
    private const double MinThumbHeight = 28d;

    private ScrollController _controller = new();
    private double _savedScrollX;
    private double _savedScrollY;
    private bool _restoreScroll;
    private readonly Ref<Element> _viewportRef = new();
    private readonly Ref<Element> _trackRef = new();
    private readonly Ref<Element> _thumbRef = new();
    private bool _dragging;
    private long _dragPointerId;
    private double _dragStartY;
    private double _dragStartOffset;

    public AppModel? Model { get; set; }

    protected override void OnUnmount()
    {
        _savedScrollX = _controller.OffsetX;
        _savedScrollY = _controller.OffsetY;
        _restoreScroll = _savedScrollX > 0.5 || _savedScrollY > 0.5;
        // Drop the unmounted scroll element reference held by the controller.
        _controller = new ScrollController();
        _dragging = false;
        base.OnUnmount();
    }

    private void ScheduleScrollRestore()
    {
        if (!_restoreScroll)
        {
            return;
        }

        _restoreScroll = false;
        double x = _savedScrollX;
        double y = _savedScrollY;
        Root?.RequestAfterLayout(() => _controller.JumpTo(x, y));
    }

    protected override Node Build()
    {
        Loc.Use(Model?.Settings.Language.Preference ?? LanguagePreference.SimplifiedChinese);
        AppModel? model = Model;
        if (model is null)
        {
            return new Div { Class = "wt-about-pane" };
        }

        UiState ui = model.Ui.Value;
        var viewport = new Div
        {
            Class = "wt-about-scroll",
            Ref = _viewportRef,
            ScrollController = _controller,
            OnScroll = _ => UpdateScrollbar(),
            Children = Overlays.BuildAboutContent(model, ui),
        };
        var thumb = new Div
        {
            Class = "wt-about-thumb",
            Ref = _thumbRef,
            OnPointerDown = OnThumbPointerDown,
            OnPointerMove = OnThumbPointerMove,
            OnPointerUp = OnThumbPointerUp,
            OnPointerCancel = OnThumbPointerCancel,
        };
        var track = new Div
        {
            Class = "wt-about-scrollbar",
            Ref = _trackRef,
            OnPointerDown = OnTrackPointerDown,
            Children = [thumb],
        };
        track.Attributes["aria-hidden"] = "true";
        Root?.RequestAfterLayout(UpdateScrollbar);
        ScheduleScrollRestore();
        return Loc.Apply(new Div { Class = "wt-about-pane", Children = [viewport, track] });
    }

    private void UpdateScrollbar()
    {
        Element? viewport = _viewportRef.Current;
        Element? track = _trackRef.Current;
        Element? thumb = _thumbRef.Current;
        if (viewport is null || track is null || thumb is null)
        {
            return;
        }

        double viewportHeight = viewport.GetBoundingClientRect().Height;
        double trackHeight = track.GetBoundingClientRect().Height;
        double maxOffset = Math.Max(0d, _controller.MaxOffset.Y);
        if (viewportHeight <= 0d || trackHeight <= 0d)
        {
            return;
        }

        if (maxOffset <= 0.5d)
        {
            track.SetStyleOverride("opacity", "0");
            track.SetStyleOverride("pointer-events", "none");
            thumb.SetStyleOverride("display", "none");
            return;
        }

        double contentHeight = viewportHeight + maxOffset;
        double thumbHeight = Math.Clamp(
            trackHeight * viewportHeight / contentHeight,
            Math.Min(MinThumbHeight, trackHeight),
            trackHeight);
        double scrollable = Math.Max(1d, trackHeight - thumbHeight);
        double ratio = Math.Clamp(_controller.OffsetY / maxOffset, 0d, 1d);
        double top = ratio * scrollable;

        track.SetStyleOverride("opacity", "1");
        track.SetStyleOverride("pointer-events", "auto");
        thumb.SetStyleOverride("display", "block");
        thumb.SetStyleOverride("height", thumbHeight.ToString("0.##", CultureInfo.InvariantCulture) + "px");
        thumb.SetStyleOverride("transform", "translateY(" + top.ToString("0.##", CultureInfo.InvariantCulture) + "px)");
    }

    private void OnThumbPointerDown(PointerEvent e)
    {
        if (e.Button != PointerButtons.Left)
        {
            return;
        }

        e.PreventDefault();
        e.StopPropagation();
        _dragging = true;
        _dragPointerId = e.PointerId;
        _dragStartY = e.Position.Y;
        _dragStartOffset = _controller.OffsetY;
        e.Target?.SetPointerCapture(e.PointerId);
    }

    private void OnThumbPointerMove(PointerEvent e)
    {
        if (!_dragging || e.PointerId != _dragPointerId)
        {
            return;
        }

        double trackHeight = _trackRef.Current?.GetBoundingClientRect().Height ?? 0d;
        double thumbHeight = _thumbRef.Current?.GetBoundingClientRect().Height ?? 0d;
        double range = Math.Max(1d, trackHeight - thumbHeight);
        double maxOffset = Math.Max(0d, _controller.MaxOffset.Y);
        if (maxOffset <= 0d)
        {
            return;
        }

        double delta = e.Position.Y - _dragStartY;
        double next = Math.Clamp(_dragStartOffset + (delta * maxOffset / range), 0d, maxOffset);
        _controller.JumpTo(0d, next);
        UpdateScrollbar();
    }

    private void OnThumbPointerUp(PointerEvent e)
    {
        if (!_dragging || e.PointerId != _dragPointerId)
        {
            return;
        }

        _dragging = false;
        e.Target?.ReleasePointerCapture(e.PointerId);
        UpdateScrollbar();
    }

    private void OnThumbPointerCancel(PointerEvent e)
    {
        if (!_dragging || e.PointerId != _dragPointerId)
        {
            return;
        }

        _dragging = false;
        e.Target?.ReleasePointerCapture(e.PointerId);
        UpdateScrollbar();
    }

    private void OnTrackPointerDown(PointerEvent e)
    {
        if (e.Button != PointerButtons.Left)
        {
            return;
        }

        e.PreventDefault();
        e.StopPropagation();
        Element? track = _trackRef.Current;
        Element? thumb = _thumbRef.Current;
        if (track is null || thumb is null)
        {
            return;
        }

        double maxOffset = Math.Max(0d, _controller.MaxOffset.Y);
        Rect trackRect = track.GetBoundingClientRect();
        double thumbHeight = thumb.GetBoundingClientRect().Height;
        double range = trackRect.Height - thumbHeight;
        if (maxOffset <= 0d || range <= 0d)
        {
            return;
        }

        double ratio = Math.Clamp((e.Position.Y - trackRect.Top - (thumbHeight / 2d)) / range, 0d, 1d);
        _controller.JumpTo(0d, ratio * maxOffset);
        UpdateScrollbar();
    }
}
