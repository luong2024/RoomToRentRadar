using System.Windows.Input;
using Mapsui;
using Mapsui.Extensions;
using Mapsui.Manipulations;
using Mapsui.Projections;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Services.Maps.Core;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace RoomToRentRadar.Pages.Controls;

// UC-06 A5: a touch that starts on a point of the area moves that point; anywhere else it moves the map.
// UC-30 step 3: the same gesture moves the dropped pin of the listing editor.
// The map redraws what the finger holds and tells the page only where it was let go.
public sealed partial class RoomMap
{
    public static readonly BindableProperty PointMovedCommandProperty = BindableProperty.Create(
        nameof(PointMovedCommand), typeof(ICommand), typeof(RoomMap));

    public static readonly BindableProperty DroppedPinMovedCommandProperty = BindableProperty.Create(
        nameof(DroppedPinMovedCommand), typeof(ICommand), typeof(RoomMap));

    // A finger that moved less than this tapped the point.
    private const double DragSlop = 8.0;

    // The finger lifts where it last was; a lift further away than this is another finger.
    private const double LiftReach = 48.0;

    // A zoom change larger than this share means two fingers are on the map.
    private const double PinchZoomShare = 0.001;

    private PointDrag? _drag;
    // The library still reports a short drag as a tap, which must not add or open anything.
    private bool _swallowTap;

    /// <summary>Executed with a <see cref="MapPointMove"/> when a dragged point is let go.</summary>
    public ICommand? PointMovedCommand
    {
        get => (ICommand?)GetValue(PointMovedCommandProperty);
        set => SetValue(PointMovedCommandProperty, value);
    }

    /// <summary>Executed with a <see cref="GeoPoint"/> when the dragged house pin is let go.</summary>
    public ICommand? DroppedPinMovedCommand
    {
        get => (ICommand?)GetValue(DroppedPinMovedCommandProperty);
        set => SetValue(DroppedPinMovedCommandProperty, value);
    }

    private void WatchDragging()
    {
        var map = _control.Map;
        map.PointerPressed += OnPointerPressed;
        map.PointerMoved += OnPointerMoved;
        map.PointerReleased += OnPointerReleased;
        _control.SizeChanged += OnMapResized;

        // Only the drawing surface reports a second finger and a touch the system takes away.
        switch (_control.Content)
        {
            case SKGLView surface:
                surface.Touch += OnSurfaceTouch;
                break;
            case SKCanvasView canvas:
                canvas.Touch += OnSurfaceTouch;
                break;
        }
    }

    private void UnwatchDragging()
    {
        var map = _control.Map;
        map.PointerPressed -= OnPointerPressed;
        map.PointerMoved -= OnPointerMoved;
        map.PointerReleased -= OnPointerReleased;
        _control.SizeChanged -= OnMapResized;
        switch (_control.Content)
        {
            case SKGLView surface:
                surface.Touch -= OnSurfaceTouch;
                break;
            case SKCanvasView canvas:
                canvas.Touch -= OnSurfaceTouch;
                break;
        }

        _drag = null;
    }

    private void OnPointerPressed(object? sender, MapEventArgs e)
    {
        // A drag whose end was never reported ends here.
        CancelDrag();
        _swallowTap = false;

        if (Scene is not { } scene)
        {
            return;
        }

        // A touch that starts on the dropped pin drags the pin; the area points take no part.
        if (scene.CanDragDroppedPin && scene.DroppedPin is { } pin)
        {
            var location = _control.Map.Navigator.Viewport.WorldToScreen(ToWorld(pin.Position));
            if (Distance(location.X, location.Y, e.ScreenPosition) <= TapRadius)
            {
                _drag = new PointDrag(
                    DragTarget.DroppedPin, -1, 0, e.ScreenPosition,
                    (location.X - e.ScreenPosition.X, location.Y - e.ScreenPosition.Y),
                    _control.Map.Navigator.Viewport.Resolution);
                e.Handled = true;
                return;
            }
        }

        if (!scene.CanDragPoints)
        {
            return;
        }

        var viewport = _control.Map.Navigator.Viewport;
        var nearest = -1;
        var reach = TapRadius;
        var offset = (X: 0.0, Y: 0.0);
        for (var i = 0; i < scene.AreaPoints.Count; i++)
        {
            var point = viewport.WorldToScreen(ToWorld(scene.AreaPoints[i]));
            var distance = Distance(point.X, point.Y, e.ScreenPosition);
            if (distance <= reach)
            {
                nearest = i;
                reach = distance;
                offset = (point.X - e.ScreenPosition.X, point.Y - e.ScreenPosition.Y);
            }
        }

        if (nearest >= 0)
        {
            _drag = new PointDrag(
                DragTarget.AreaPoint, nearest, scene.AreaPoints.Count, e.ScreenPosition, offset, viewport.Resolution);
            e.Handled = true;
        }
    }

    private void OnPointerMoved(object? sender, MapEventArgs e)
    {
        if (_drag is not { } drag || e.GestureType == GestureType.Hover)
        {
            return;
        }

        // The map stays still under the finger.
        e.Handled = true;
        if (drag.Position is null && Distance(drag.Start.X, drag.Start.Y, e.ScreenPosition) <= DragSlop)
        {
            return;
        }

        // The point keeps its distance from the finger, so it does not jump when the drag starts.
        var world = _control.Map.Navigator.Viewport.ScreenToWorld(
            e.ScreenPosition.X + drag.Offset.X, e.ScreenPosition.Y + drag.Offset.Y);
        var (longitude, latitude) = SphericalMercator.ToLonLat(world.X, world.Y);
        if (TryPoint(latitude, longitude) is not { } position)
        {
            return;
        }

        _drag = drag with { Position = position, Last = e.ScreenPosition };
        RedrawDragged(drag.Target);
    }

    private void OnPointerReleased(object? sender, MapEventArgs e)
    {
        if (_drag is not { } drag)
        {
            return;
        }

        _drag = null;
        if (drag.Position is not { } position)
        {
            // It never moved: the tap that follows is handled as usual.
            return;
        }

        e.Handled = true;
        _swallowTap = true;
        if (Distance(drag.Last.X, drag.Last.Y, e.ScreenPosition) <= LiftReach)
        {
            if (drag.Target == DragTarget.DroppedPin)
            {
                DroppedPinMovedCommand?.Execute(position);
            }
            else
            {
                PointMovedCommand?.Execute(new MapPointMove(drag.Index, position));
            }
        }

        // Shows what the page answered, or the point back in its place.
        RedrawDragged(drag.Target);
    }

    private void OnSurfaceTouch(object? sender, SKTouchEventArgs e)
    {
        if (_drag is not { } drag)
        {
            return;
        }

        if (e.ActionType == SKTouchAction.Pressed)
        {
            // The map handled this press first, so the first finger seen here is the dragging one.
            if (drag.Finger is null)
            {
                _drag = drag with { Finger = e.Id };
            }
            else if (drag.Finger != e.Id)
            {
                CancelDrag();
            }
        }
        else if (e.ActionType == SKTouchAction.Cancelled)
        {
            CancelDrag();
        }
    }

    private bool SwallowTapAfterDrag(MapEventArgs e)
    {
        if (!_swallowTap)
        {
            return false;
        }

        _swallowTap = false;
        e.Handled = true;
        return true;
    }

    // Pinching changes the zoom; the point goes back and the map follows the two fingers.
    private void CancelDragAfterZoom()
    {
        if (_drag is { } drag && Math.Abs(_control.Map.Navigator.Viewport.Resolution - drag.Resolution) >
            PinchZoomShare * drag.Resolution)
        {
            CancelDrag();
        }
    }

    private void OnMapResized(object? sender, EventArgs e) => CancelDrag();

    private void CancelDrag()
    {
        if (_drag is not { } drag)
        {
            return;
        }

        _drag = null;
        if (drag.Position is not null)
        {
            RedrawDragged(drag.Target);
        }
    }

    // Draws what the finger holds until the page answers with the new scene.
    private void RedrawDragged(DragTarget target)
    {
        if (_released)
        {
            return;
        }

        if (target == DragTarget.DroppedPin)
        {
            DrawPins();
        }
        else
        {
            DrawArea(Scene ?? MapScene.Empty);
        }

        _control.Map.RefreshGraphics();
    }

    // While a point is dragged the shape follows the finger, also when the page redraws the scene.
    private void DrawArea(MapScene scene)
    {
        if (_drag is { Target: DragTarget.AreaPoint } drag &&
            (!scene.CanDragPoints || scene.AreaPoints.Count != drag.Count))
        {
            _drag = null;
        }

        int? held = null;
        if (_drag is { Target: DragTarget.AreaPoint, Position: { } position } dragged)
        {
            var points = scene.AreaPoints.ToArray();
            points[dragged.Index] = position;
            held = dragged.Index;
            // Red as soon as the shape breaks a rule, before the finger lifts.
            scene = scene with
            {
                AreaPoints = points,
                IsAreaInvalid = points.Length >= GeoPolygon.MinVertices && GeoPolygon.FindIssue(points) is not null
            };
        }

        _areaLayer.Features = AreaFeatures(scene, held).ToArray();
        _areaLayer.DataHasChanged();
    }

    private static double Distance(double x, double y, ScreenPosition other) =>
        double.Hypot(x - other.X, y - other.Y);

    /// <summary>What the finger holds while a drag runs.</summary>
    private enum DragTarget
    {
        AreaPoint,
        DroppedPin
    }

    private sealed record PointDrag(
        DragTarget Target, int Index, int Count, ScreenPosition Start, (double X, double Y) Offset, double Resolution)
    {
        /// <summary>Where the dragged thing is now; null until the finger moved far enough.</summary>
        public GeoPoint? Position { get; init; }

        public ScreenPosition Last { get; init; }

        public long? Finger { get; init; }
    }
}
