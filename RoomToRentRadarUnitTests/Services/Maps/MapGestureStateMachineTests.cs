using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadarUnitTests.Services.Maps;

[TestFixture]
public class MapGestureStateMachineTests
{
    private const double Resolution = 2.0;

    private static readonly ScreenPoint Pin = new(100, 100);
    private static readonly ScreenPoint[] Area = [new(200, 200), new(230, 200), new(200, 260)];

    private MapGestureStateMachine _sut = null!;

    [SetUp]
    public void SetUp() => _sut = new MapGestureStateMachine();

    private PressResult Press(ScreenPoint touch, MapInteractionMode mode = MapInteractionMode.Interactive) =>
        _sut.OnPress(mode, touch, Pin, Area, Resolution);

    // A drag of the first area point that already moved.
    private void StartDragging()
    {
        Press(Area[0]);
        _sut.OnMove(new ScreenPoint(260, 200));
    }

    [Test]
    public void OnPress_PreviewMode_NeverStartsDrag()
    {
        var onPin = Press(Pin, MapInteractionMode.Preview);
        var onPoint = Press(Area[0], MapInteractionMode.Preview);

        Assert.Multiple(() =>
        {
            Assert.That(onPin.Handled, Is.False);
            Assert.That(onPoint.Handled, Is.False);
            Assert.That(_sut.Target, Is.Null);
            Assert.That(_sut.OnMove(new ScreenPoint(400, 400)).DragTo, Is.Null);
        });
    }

    [Test]
    public void OnPress_PinPickerMode_Within24DpOfDroppedPin_StartsDroppedPinDragAndIgnoresAreaPoints()
    {
        var onPoint = Press(Area[0], MapInteractionMode.PinPicker);
        Assert.That(onPoint.Handled, Is.False, "An area point is not draggable in a pin picker.");

        var nearPin = Press(new ScreenPoint(Pin.X + 24, Pin.Y), MapInteractionMode.PinPicker);

        Assert.Multiple(() =>
        {
            Assert.That(nearPin.Handled, Is.True);
            Assert.That(_sut.Target, Is.EqualTo(DragTarget.DroppedPin));
        });
    }

    [Test]
    public void OnPress_FurtherThan24Dp_LeavesTheTouchToTheMap()
    {
        var press = Press(new ScreenPoint(Pin.X + 25, Pin.Y));

        Assert.Multiple(() =>
        {
            Assert.That(press.Handled, Is.False);
            Assert.That(_sut.Target, Is.Null);
        });
    }

    [Test]
    public void OnPress_BetweenTwoAreaPoints_PicksTheNearer()
    {
        var press = Press(new ScreenPoint(220, 200));

        Assert.Multiple(() =>
        {
            Assert.That(press.Handled, Is.True);
            Assert.That(_sut.Target, Is.EqualTo(DragTarget.AreaPoint));
            Assert.That(_sut.Index, Is.EqualTo(1));
            Assert.That(_sut.PointCount, Is.EqualTo(3));
        });
    }

    [Test]
    public void OnMove_LessThan8DpSlop_DoesNotEmitDragPosition()
    {
        Press(Area[0]);

        var move = _sut.OnMove(new ScreenPoint(208, 200));

        Assert.Multiple(() =>
        {
            Assert.That(move.Handled, Is.True, "The map must not pan while a point is held.");
            Assert.That(move.DragTo, Is.Null);
        });
    }

    [Test]
    public void OnMove_Exceeds8DpSlop_UpdatesPositionAndPreservesFingerOffset()
    {
        // The finger is 10 dp to the left of the point it picked.
        Press(new ScreenPoint(190, 200));

        var first = _sut.OnMove(new ScreenPoint(199, 200));
        var back = _sut.OnMove(new ScreenPoint(191, 200));

        Assert.Multiple(() =>
        {
            Assert.That(first.DragTo, Is.EqualTo(new ScreenPoint(209, 200)));
            Assert.That(back.DragTo, Is.EqualTo(new ScreenPoint(201, 200)), "Once dragging, small moves count.");
        });
    }

    [Test]
    public void OnRelease_AfterValidDrag_EmitsMoveCommandAndSetsSwallowTap()
    {
        StartDragging();

        var release = _sut.OnRelease(new ScreenPoint(262, 201));

        Assert.Multiple(() =>
        {
            Assert.That(release.Handled, Is.True);
            Assert.That(release.Commit, Is.True);
            Assert.That(release.Target, Is.EqualTo(DragTarget.AreaPoint));
            Assert.That(release.Index, Is.Zero);
            Assert.That(_sut.ConsumeSwallowTap(), Is.True);
            Assert.That(_sut.ConsumeSwallowTap(), Is.False);
            Assert.That(_sut.Target, Is.Null);
        });
    }

    [Test]
    public void OnRelease_WithoutMoving_LeavesTheTapToTheMap()
    {
        Press(Area[0]);

        var release = _sut.OnRelease(Area[0]);

        Assert.Multiple(() =>
        {
            Assert.That(release.Handled, Is.False);
            Assert.That(release.Commit, Is.False);
            Assert.That(release.Target, Is.Null);
            Assert.That(_sut.ConsumeSwallowTap(), Is.False);
        });
    }

    [Test]
    public void OnRelease_LiftFurtherThan48Dp_CancelsWithoutEmittingMove()
    {
        StartDragging();

        var release = _sut.OnRelease(new ScreenPoint(260 + 49, 200));

        Assert.Multiple(() =>
        {
            Assert.That(release.Commit, Is.False);
            Assert.That(release.Target, Is.EqualTo(DragTarget.AreaPoint), "What was held has to be redrawn.");
            Assert.That(_sut.ConsumeSwallowTap(), Is.True);
        });
    }

    [Test]
    public void OnSecondaryPointerPressed_WhileDragging_CancelsDrag()
    {
        StartDragging();

        var sameFinger = _sut.OnSecondaryPointerPressed(1);
        var sameFingerAgain = _sut.OnSecondaryPointerPressed(1);
        var secondFinger = _sut.OnSecondaryPointerPressed(2);

        Assert.Multiple(() =>
        {
            Assert.That(sameFinger, Is.False, "The first finger reported is the one that drags.");
            Assert.That(sameFingerAgain, Is.False);
            Assert.That(secondFinger, Is.True);
            Assert.That(_sut.Target, Is.Null);
            Assert.That(_sut.OnRelease(new ScreenPoint(260, 200)).Commit, Is.False);
        });
    }

    [Test]
    public void OnZoomChanged_ExceedingPinchThreshold_CancelsDrag()
    {
        StartDragging();

        var noise = _sut.OnZoomChanged(Resolution * 1.0005);
        var pinch = _sut.OnZoomChanged(Resolution * 1.01);

        Assert.Multiple(() =>
        {
            Assert.That(noise, Is.False);
            Assert.That(pinch, Is.True);
            Assert.That(_sut.Target, Is.Null);
        });
    }

    [Test]
    public void OnPress_AfterAnUnreportedRelease_DropsTheOldDragAndItsSwallowedTap()
    {
        StartDragging();
        _sut.OnRelease(new ScreenPoint(260, 200));

        Press(new ScreenPoint(500, 500));

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Target, Is.Null);
            Assert.That(_sut.ConsumeSwallowTap(), Is.False);
        });
    }

    [Test]
    public void Cancel_WhileDragging_EndsTheDrag()
    {
        StartDragging();

        _sut.Cancel();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Target, Is.Null);
            Assert.That(_sut.OnMove(new ScreenPoint(300, 300)).Handled, Is.False);
        });
    }
}
