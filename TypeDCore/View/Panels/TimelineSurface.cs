using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using TypeDCore.ViewModel.Panels;

namespace TypeDCore.View.Panels;

internal sealed class TimelineSurface : Control
{
    internal const double Padding = 12;
    internal const double RulerHeight = 32;
    internal const double LayerHeight = 36;
    private IPointer _dragging;
    private bool _movingKeyframe;
    private bool _movingEvent;
    private readonly TimelinePanelViewModel viewModel;
    private readonly Action<Action> _edit;
    private Rect? _viewport;
    private static readonly IBrush SelectionBrush = new SolidColorBrush(Color.Parse("#304080C0"));
    private static readonly IBrush MarkerBrush = new SolidColorBrush(Color.Parse("#E4B85A"));
    private static readonly IBrush EventBrush = new SolidColorBrush(Color.Parse("#D47FE5"));
    private static readonly Pen GridPen = new(new SolidColorBrush(Color.Parse("#50808080")));
    private static readonly Pen PlayheadPen = new(new SolidColorBrush(Color.Parse("#ED6969")), 2);
    private static readonly Pen InterpolationPen = new(new SolidColorBrush(Color.Parse("#55C8BD")), 4);

    internal TimelineSurface(TimelinePanelViewModel model, Action<Action> edit)
    {
        viewModel = model;
        _edit = edit;
        Focusable = true;
        EffectiveViewportChanged += (_, e) =>
        {
            _viewport = e.EffectiveViewport;
            InvalidateVisual();
        };
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var step = 1;
        while (step * viewModel.PixelsPerFrame < 64)
            step *= 2;
        var foreground = GetValue(TextBlock.ForegroundProperty) ?? Brushes.Gray;
        var viewport = _viewport ?? new Rect(Bounds.Size);
        var lockedMarkers = new List<Point>();
        var firstFrame = Math.Max(0, (int)Math.Floor((viewport.Left - Padding) / viewModel.PixelsPerFrame / step) * step);
        var lastFrame = Math.Min(viewModel.EndFrame,
            (int)Math.Ceiling((viewport.Right - Padding) / viewModel.PixelsPerFrame));
        for (var frame = firstFrame; frame <= lastFrame; frame += step)
        {
            var x = X(frame);
            context.DrawLine(GridPen, new Point(x, 20), new Point(x, Bounds.Height));
            context.DrawText(new FormattedText(frame.ToString(CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(FontFamily.Default), 11, foreground), new Point(x + 3, 3));
        }
        for (var index = 0; index < viewModel.Layers.Count; index++)
        {
            var layer = viewModel.Layers[index];
            var top = RulerHeight + index * LayerHeight;
            if (top + LayerHeight < viewport.Top || top > viewport.Bottom) continue;
            if (ReferenceEquals(layer, viewModel.SelectedLayer))
                context.FillRectangle(SelectionBrush, new Rect(0, top, Bounds.Width, LayerHeight));
            context.DrawLine(GridPen, new Point(0, top), new Point(Bounds.Width, top));
            context.DrawText(new FormattedText(layer.Name ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(FontFamily.Default), 10, foreground), new Point(Math.Max(0, viewport.Left) + 4, top + 1));
            int? previous = null;
            foreach (var frame in layer.Keyframes)
            {
                if (previous.HasValue && layer.Poses.TryGetValue(previous.Value, out var pose) && pose.Interpolate
                    && X(frame) >= viewport.Left && X(previous.Value) <= viewport.Right)
                    context.DrawLine(InterpolationPen, new Point(X(previous.Value), top + LayerHeight / 2),
                        new Point(X(frame), top + LayerHeight / 2));
                previous = frame;
            }
            foreach (var frame in layer.Keyframes)
            {
                if (X(frame) + 6 < viewport.Left || X(frame) - 6 > viewport.Right) continue;
                var center = new Point(X(frame), top + LayerHeight / 2);
                var geometry = new StreamGeometry();
                using (var path = geometry.Open())
                {
                    path.BeginFigure(center + new Vector(0, -6), true);
                    path.LineTo(center + new Vector(6, 0));
                    path.LineTo(center + new Vector(0, 6));
                    path.LineTo(center + new Vector(-6, 0));
                    path.EndFigure(true);
                }
                var selected = ReferenceEquals(layer, viewModel.SelectedLayer) && frame == viewModel.SelectedKeyframe;
                context.DrawGeometry(selected ? Brushes.White : MarkerBrush, null, geometry);
                if (layer.Poses.TryGetValue(frame, out var pose) && pose.Locked) lockedMarkers.Add(center);
            }
            foreach (var marker in layer.Events)
            {
                if (X(marker.Frame) + 5 < viewport.Left || X(marker.Frame) - 5 > viewport.Right) continue;
                var center = new Point(X(marker.Frame), top + LayerHeight - 6);
                context.FillRectangle(ReferenceEquals(marker, viewModel.SelectedEvent) ? Brushes.White : EventBrush,
                    new Rect(center.X - 4, center.Y - 4, 8, 8));
            }
        }
        context.DrawLine(PlayheadPen, new Point(X(viewModel.CurrentFrame), 0),
            new Point(X(viewModel.CurrentFrame), Bounds.Height));
        foreach (var center in lockedMarkers) context.DrawEllipse(Brushes.Black, null, center, 2, 2);
    }

    internal (TimelineLayer Layer, int? Keyframe, int Frame, TypeOEngine.Typedeaf.Core.Entities.Drawables.AnimationEvent Event) HitTestTimeline(Point point)
    {
        var index = (int)Math.Floor((point.Y - RulerHeight) / LayerHeight);
        var layer = index >= 0 && index < viewModel.Layers.Count ? viewModel.Layers[index] : null;
        var marker = layer != null && Math.Abs(point.Y - (RulerHeight + (index + 1) * LayerHeight - 6)) <= 5
            ? layer.Events.Where(item => Math.Abs(X(item.Frame) - point.X) <= 6)
                .OrderBy(item => Math.Abs(X(item.Frame) - point.X)).FirstOrDefault()
            : null;
        var keyframe = marker == null && layer != null && Math.Abs(point.Y - (RulerHeight + (index + 0.5) * LayerHeight)) <= 10
            ? layer.Keyframes.Where(frame => Math.Abs(X(frame) - point.X) <= 8)
                .OrderBy(frame => Math.Abs(X(frame) - point.X)).Cast<int?>().FirstOrDefault()
            : null;
        return (layer, keyframe, FrameAt(point.X), marker);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Focus();
        var hit = HitTestTimeline(e.GetPosition(this));
        _movingKeyframe = false;
        _movingEvent = false;
        viewModel.Pause();
        if (hit.Layer != null)
        {
            viewModel.SelectedLayer = hit.Layer;
            if (hit.Event != null)
            {
                viewModel.SelectEvent(hit.Layer, hit.Event);
                _movingEvent = true;
            }
            else if (hit.Keyframe.HasValue)
            {
                viewModel.SelectKeyframe(hit.Layer, hit.Keyframe.Value);
                _movingKeyframe = true;
            }
        }
        if (!_movingKeyframe && !_movingEvent) viewModel.SelectFrame(hit.Frame);
        _dragging = e.Pointer;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!ReferenceEquals(_dragging, e.Pointer)) return;
        var frame = FrameAt(e.GetPosition(this).X);
        if (_movingEvent) _edit(() => viewModel.MoveEvent(frame));
        else if (_movingKeyframe) _edit(() => viewModel.MoveKeyframe(frame));
        else viewModel.CurrentFrame = frame;
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!ReferenceEquals(_dragging, e.Pointer)) return;
        _dragging = null;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragging = null;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || (e.KeyModifiers & ~KeyModifiers.Shift) != 0) return;
        if (e.Key == Key.Delete && e.KeyModifiers == KeyModifiers.None)
        {
            viewModel.Pause();
            _edit(viewModel.SelectedEvent != null ? viewModel.RemoveEvent : viewModel.RemoveKeyframe);
        }
        else if (e.Key is Key.Left or Key.Right)
        {
            viewModel.Pause();
            var direction = e.Key == Key.Left ? -1 : 1;
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && viewModel.SelectedEvent != null)
                _edit(() => viewModel.MoveEvent(viewModel.SelectedEvent.Frame + direction));
            else if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && viewModel.SelectedKeyframe.HasValue)
                _edit(() => viewModel.MoveKeyframe(viewModel.SelectedKeyframe.Value + direction));
            else viewModel.Step(direction);
        }
        else return;
        e.Handled = true;
        var index = viewModel.SelectedLayer == null ? 0 : viewModel.Layers.IndexOf(viewModel.SelectedLayer);
        this.BringIntoView(new Rect(Math.Max(0, X(viewModel.CurrentFrame) - 8),
            RulerHeight + index * LayerHeight, 16, LayerHeight));
    }

    private double X(int frame) => Padding + frame * viewModel.PixelsPerFrame;
    private int FrameAt(double x) => (int)Math.Clamp(Math.Round((x - Padding) / viewModel.PixelsPerFrame), 0, viewModel.EndFrame);
}
