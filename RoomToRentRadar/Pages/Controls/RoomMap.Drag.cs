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

// UC-06 A5 / UC-30 step 3. MapGestureStateMachine decides what a touch holds; this part turns map
// events into screen points for it, redraws what the finger holds and tells the page where it was let go.
public sealed partial class RoomMap
{
    public static readonly BindableProperty PointMovedCommandProperty = BindableProperty.Create(
        nameof(PointMovedCommand), typeof(ICommand), typeof(RoomMap));

    public static readonly BindableProperty DroppedPinMovedCommandProperty = BindableProperty.Create(
        nameof(DroppedPinMovedCommand), typeof(ICommand), typeof(RoomMap));

    private readonly MapGestureStateMachine _gestures = new();

    // What is drawn under the finger; null until it moved far enough to drag.
    private HeldDrag? _held;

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

        DropHeld();
    }

    private void OnPointerPressed(object? sender, MapEventArgs e)
    {
        // A drag whose end was never reported ends here.
        CancelDrag();

        var scene = Scene ?? MapScene.Empty;
        var viewport = _control.Map.Navigator.Viewport;
        ScreenPoint? pin = scene.CanDragDroppedPin && scene.DroppedPin is { } dropped
            ? OnScreen(viewport, dropped.Position)
            : null;
        ScreenPoint[] points = scene.CanDragPoints
            ? scene.AreaPoints.Select(point => OnScreen(viewport, point)).ToArray()
            : [];

        if (_gestures.OnPress(InteractionMode, Touch(e), pin, points, viewport.Resolution).Handled)
        {
            e.Handled = true;
        }
    }

    private void OnPointerMoved(object? sender, MapEventArgs e)
    {
        if (e.GestureType == GestureType.Hover)
        {
            return;
        }

        var move = _gestures.OnMove(Touch(e));
        if (!move.Handled)
        {
            return;
        }

        // The map stays still under the finger.
        e.Handled = true;
        if (move.DragTo is not { } to || _gestures.Target is not { } target)
        {
            return;
        }

        var world = _control.Map.Navigator.Viewport.ScreenToWorld(to.X, to.Y);
        var (longitude, latitude) = SphericalMercator.ToLonLat(world.X, world.Y);
        if (TryPoint(latitude, longitude) is not { } position)
        {
            return;
        }

        _held = new HeldDrag(target, _gestures.Index, position);
        RedrawDragged(target);
    }

    private void OnPointerReleased(object? sender, MapEventArgs e)
    {
        var release = _gestures.OnRelease(Touch(e));
        var held = _held;
        _held = null;
        if (!release.Handled || release.Target is not { } target)
        {
            return;
        }

        e.Handled = true;
        if (release.Commit && held is not null)
        {
            if (target == DragTarget.DroppedPin)
            {
                DroppedPinMovedCommand?.Execute(held.Position);
            }
            else
            {
                PointMovedCommand?.Execute(new MapPointMove(held.Index, held.Position));
            }
        }

        // Shows what the page answered, or the point back in its place.
        RedrawDragged(target);
    }

    private void OnSurfaceTouch(object? sender, SKTouchEventArgs e)
    {
        if (e.ActionType == SKTouchAction.Pressed)
        {
            KeepParentFromScrolling();
            if (_gestures.OnSecondaryPointerPressed(e.Id))
            {
                CancelDrag();
            }
        }
        else if (e.ActionType == SKTouchAction.Cancelled)
        {
            CancelDrag();
        }
    }

    // A map inside a scrolling page keeps its touches, so the page does not steal a drag. A preview map
    // leaves them alone: swiping over it scrolls the page.
    private void KeepParentFromScrolling()
    {
#if ANDROID
        if (InteractionMode != MapInteractionMode.Preview)
        {
            MapTouchInterceptor.KeepTouch(Handler?.PlatformView as global::Android.Views.View);
        }
#endif
    }

    private bool SwallowTapAfterDrag(MapEventArgs e)
    {
        if (!_gestures.ConsumeSwallowTap())
        {
            return false;
        }

        e.Handled = true;
        return true;
    }

    // Pinching changes the zoom; the point goes back and the map follows the two fingers.
    private void CancelDragAfterZoom()
    {
        if (_gestures.OnZoomChanged(_control.Map.Navigator.Viewport.Resolution))
        {
            CancelDrag();
        }
    }

    private void OnMapResized(object? sender, EventArgs e) => CancelDrag();

    private void CancelDrag()
    {
        var held = _held;
        DropHeld();
        if (held is not null)
        {
            RedrawDragged(held.Target);
        }
    }

    private void DropHeld()
    {
        _gestures.Cancel();
        _held = null;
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
        if (_gestures.Target == DragTarget.AreaPoint &&
            (!scene.CanDragPoints || scene.AreaPoints.Count != _gestures.PointCount))
        {
            DropHeld();
        }

        int? heldIndex = null;
        if (_held is { Target: DragTarget.AreaPoint } dragged)
        {
            var points = scene.AreaPoints.ToArray();
            points[dragged.Index] = dragged.Position;
            heldIndex = dragged.Index;
            // Red as soon as the shape breaks a rule, before the finger lifts.
            scene = scene with
            {
                AreaPoints = points,
                IsAreaInvalid = points.Length >= GeoPolygon.MinVertices && GeoPolygon.FindIssue(points) is not null
            };
        }

        _areaLayer.Features = AreaFeatures(scene, heldIndex).ToArray();
        _areaLayer.DataHasChanged();
    }

    private static ScreenPoint Touch(MapEventArgs e) => new(e.ScreenPosition.X, e.ScreenPosition.Y);

    private static ScreenPoint OnScreen(Viewport viewport, GeoPoint point)
    {
        var screen = viewport.WorldToScreen(ToWorld(point));
        return new ScreenPoint(screen.X, screen.Y);
    }

    private sealed record HeldDrag(DragTarget Target, int Index, GeoPoint Position);
}
