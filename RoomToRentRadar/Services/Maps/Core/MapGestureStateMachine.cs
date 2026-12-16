namespace RoomToRentRadar.Services.Maps.Core;

/// <summary>A place on the screen, in device independent units.</summary>
public readonly record struct ScreenPoint(double X, double Y);

/// <summary>What the finger holds while a drag runs.</summary>
public enum DragTarget
{
    AreaPoint,
    DroppedPin
}

/// <summary><paramref name="Handled"/>: the touch picked something up, so the map must not take it.</summary>
public readonly record struct PressResult(bool Handled);

/// <summary>
/// <paramref name="Handled"/>: the map must stay still. <paramref name="DragTo"/>: where the held thing
/// is now, or null while the finger has not moved far enough to drag.
/// </summary>
public readonly record struct MoveResult(bool Handled, ScreenPoint? DragTo);

/// <summary>
/// The end of a drag that moved. <paramref name="Commit"/> is false when the lift came from too far
/// away to be the dragging finger; what was held is then only redrawn.
/// </summary>
public readonly record struct ReleaseResult(bool Handled, bool Commit, DragTarget? Target, int Index);

/// <summary>
/// UC-06 A5 and UC-30 step 3: a touch that starts on a point of the area, or on the house pin, moves it;
/// anywhere else it moves the map. This decides which, and knows nothing about the map library.
/// </summary>
public sealed class MapGestureStateMachine
{
    /// <summary>Touch radius used to recognise a touch on a point (about a fingertip).</summary>
    public const double TapRadius = 24.0;

    // A finger that moved less than this tapped the point.
    private const double DragSlop = 8.0;

    // The finger lifts where it last was; a lift further away than this is another finger.
    private const double LiftReach = 48.0;

    // A zoom change larger than this share means two fingers are on the map.
    private const double PinchZoomShare = 0.001;

    private Drag? _drag;
    // The library still reports a short drag as a tap, which must not add or open anything.
    private bool _swallowTap;

    /// <summary>What is held, or null when nothing is.</summary>
    public DragTarget? Target => _drag?.Target;

    /// <summary>The held area point.</summary>
    public int Index => _drag?.Index ?? -1;

    /// <summary>How many points the area had when the held one was picked up.</summary>
    public int PointCount => _drag?.PointCount ?? 0;

    /// <param name="droppedPin">The house pin on screen, or null when it cannot be dragged.</param>
    /// <param name="areaPoints">The area points on screen; empty when they cannot be dragged.</param>
    public PressResult OnPress(
        MapInteractionMode mode, ScreenPoint touch, ScreenPoint? droppedPin,
        IReadOnlyList<ScreenPoint> areaPoints, double resolution)
    {
        // A drag whose end was never reported ends here.
        _drag = null;
        _swallowTap = false;

        if (mode == MapInteractionMode.Preview)
        {
            return new PressResult(false);
        }

        // A touch that starts on the house pin drags the pin; the area points take no part.
        if (droppedPin is { } pin && Distance(pin, touch) <= TapRadius)
        {
            _drag = new Drag(DragTarget.DroppedPin, -1, 0, touch, OffsetFrom(touch, pin), resolution);
            return new PressResult(true);
        }

        if (mode != MapInteractionMode.Interactive)
        {
            return new PressResult(false);
        }

        var nearest = -1;
        var reach = TapRadius;
        for (var i = 0; i < areaPoints.Count; i++)
        {
            var distance = Distance(areaPoints[i], touch);
            if (distance <= reach)
            {
                nearest = i;
                reach = distance;
            }
        }

        if (nearest < 0)
        {
            return new PressResult(false);
        }

        _drag = new Drag(
            DragTarget.AreaPoint, nearest, areaPoints.Count, touch, OffsetFrom(touch, areaPoints[nearest]), resolution);
        return new PressResult(true);
    }

    public MoveResult OnMove(ScreenPoint touch)
    {
        if (_drag is not { } drag)
        {
            return new MoveResult(false, null);
        }

        if (!drag.HasMoved && Distance(drag.Start, touch) <= DragSlop)
        {
            return new MoveResult(true, null);
        }

        _drag = drag with { HasMoved = true, Last = touch };
        // The point keeps its distance from the finger, so it does not jump when the drag starts.
        return new MoveResult(true, new ScreenPoint(touch.X + drag.Offset.X, touch.Y + drag.Offset.Y));
    }

    public ReleaseResult OnRelease(ScreenPoint touch)
    {
        var drag = _drag;
        _drag = null;

        // It never moved: the tap that follows is handled as usual.
        if (drag is not { HasMoved: true })
        {
            return new ReleaseResult(false, false, null, -1);
        }

        _swallowTap = true;
        return new ReleaseResult(true, Distance(drag.Last, touch) <= LiftReach, drag.Target, drag.Index);
    }

    /// <summary>Called for every finger that comes down while something is held.</summary>
    /// <returns>True when a second finger ended the drag.</returns>
    public bool OnSecondaryPointerPressed(long pointerId)
    {
        if (_drag is not { } drag)
        {
            return false;
        }

        // The map handled the press first, so the first finger seen here is the dragging one.
        if (drag.Finger is null)
        {
            _drag = drag with { Finger = pointerId };
            return false;
        }

        if (drag.Finger == pointerId)
        {
            return false;
        }

        _drag = null;
        return true;
    }

    /// <returns>True when the zoom changed enough to end the drag: two fingers are pinching.</returns>
    public bool OnZoomChanged(double newResolution)
    {
        if (_drag is not { } drag || Math.Abs(newResolution - drag.Resolution) <= PinchZoomShare * drag.Resolution)
        {
            return false;
        }

        _drag = null;
        return true;
    }

    /// <returns>True once for the tap that follows a drag.</returns>
    public bool ConsumeSwallowTap()
    {
        var swallow = _swallowTap;
        _swallowTap = false;
        return swallow;
    }

    public void Cancel() => _drag = null;

    private static ScreenPoint OffsetFrom(ScreenPoint touch, ScreenPoint held) =>
        new(held.X - touch.X, held.Y - touch.Y);

    private static double Distance(ScreenPoint a, ScreenPoint b) => double.Hypot(a.X - b.X, a.Y - b.Y);

    private sealed record Drag(
        DragTarget Target, int Index, int PointCount, ScreenPoint Start, ScreenPoint Offset, double Resolution)
    {
        /// <summary>The finger went far enough for this to be a drag.</summary>
        public bool HasMoved { get; init; }

        public ScreenPoint Last { get; init; }

        public long? Finger { get; init; }
    }
}
