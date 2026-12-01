using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadarUnitTests.Services.Maps;

/// <summary>UC-06 / BR-SRCH-07: tapping points to draw a search area.</summary>
[TestFixture]
public class MapDrawingTests
{
    // About 24 dp at street zoom.
    private const double Tolerance = 30.0;

    private static readonly GeoPoint A = new(21.580, 105.800);
    private static readonly GeoPoint B = new(21.580, 105.810);
    private static readonly GeoPoint C = new(21.590, 105.810);
    private static readonly GeoPoint D = new(21.590, 105.800);

    // About 11 m north of A: the same finger tap.
    private static readonly GeoPoint NearA = new(21.5801, 105.800);

    [Test]
    public void Empty_HasNoPointsAndNeedsMore()
    {
        Assert.Multiple(() =>
        {
            Assert.That(MapDrawing.Empty.Points, Is.Empty);
            Assert.That(MapDrawing.Empty.IsClosed, Is.False);
            Assert.That(MapDrawing.Empty.Issue, Is.EqualTo(PolygonIssue.VertexCount));
        });
    }

    [Test]
    public void Tap_AddsPointsInOrderWithoutChangingTheOriginal()
    {
        var first = Draw(A);
        var second = first.Tap(B, Tolerance, out var result);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(DrawingTap.Added));
            Assert.That(second.Points, Is.EqualTo(new[] { A, B }));
            Assert.That(first.Points, Is.EqualTo(new[] { A }));
        });
    }

    [Test]
    public void Issue_ThreeValidPoints_IsNull()
    {
        Assert.That(Draw(A, B, C).Issue, Is.Null);
    }

    [Test]
    public void Tap_OnTheFirstPoint_ClosesAValidArea()
    {
        var closed = Draw(A, B, C).Tap(NearA, Tolerance, out var result);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(DrawingTap.Closed));
            Assert.That(closed.IsClosed, Is.True);
            Assert.That(closed.Points, Is.EqualTo(new[] { A, B, C }));
        });
    }

    [Test]
    public void Tap_OnTheFirstPointOfACrossingShape_KeepsItOpen()
    {
        var bowTie = Draw(A, C, B, D);

        var after = bowTie.Tap(NearA, Tolerance, out var result);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(DrawingTap.CannotClose));
            Assert.That(after.IsClosed, Is.False);
            Assert.That(after.Issue, Is.EqualTo(PolygonIssue.SelfIntersecting));
        });
    }

    [Test]
    public void Tap_TwiceOnTheSamePlace_IsIgnored()
    {
        var one = Draw(A);

        var after = one.Tap(NearA, Tolerance, out var result);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(DrawingTap.TooClose));
            Assert.That(after.Points, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void Tap_NearTheLastPoint_IsIgnored()
    {
        var after = Draw(A, B).Tap(new GeoPoint(21.5801, 105.810), Tolerance, out var result);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(DrawingTap.TooClose));
            Assert.That(after.Points, Has.Count.EqualTo(2));
        });
    }

    [Test]
    public void Tap_NearTheFirstOfOnlyTwoPoints_IsIgnored()
    {
        var after = Draw(A, B).Tap(NearA, Tolerance, out var result);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(DrawingTap.TooClose));
            Assert.That(after.IsClosed, Is.False);
        });
    }

    // A point is something to drag: a touch on it never puts a second point beside it.
    [Test]
    public void Tap_OnAPointInTheMiddle_IsIgnored()
    {
        var drawing = Draw(A, B, C, D);

        var after = drawing.Tap(new GeoPoint(21.5801, 105.810), Tolerance, out var result);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(DrawingTap.TooClose));
            Assert.That(after, Is.SameAs(drawing));
        });
    }

    [Test]
    public void Tap_TheTwentyFirstPoint_IsRefused()
    {
        var full = Circle(20);

        var after = full.Tap(new GeoPoint(21.70, 105.80), Tolerance, out var result);

        Assert.Multiple(() =>
        {
            Assert.That(full.Points, Has.Count.EqualTo(20));
            Assert.That(result, Is.EqualTo(DrawingTap.LimitReached));
            Assert.That(after.Points, Has.Count.EqualTo(20));
        });
    }

    [Test]
    public void Tap_OnTheFirstPointWithTwentyPoints_StillCloses()
    {
        var full = Circle(20);

        var closed = full.Tap(full.Points[0], Tolerance, out var result);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(DrawingTap.Closed));
            Assert.That(closed.IsClosed, Is.True);
        });
    }

    [Test]
    public void Tap_AfterClosing_IsIgnored()
    {
        var closed = Draw(A, B, C).Close();

        var after = closed.Tap(D, Tolerance, out var result);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(DrawingTap.Ignored));
            Assert.That(after.Points, Has.Count.EqualTo(3));
        });
    }

    [Test]
    public void Close_ValidArea_Closes()
    {
        Assert.That(Draw(A, B, C).Close().IsClosed, Is.True);
    }

    [Test]
    public void Close_TwoPoints_StaysOpen()
    {
        Assert.That(Draw(A, B).Close().IsClosed, Is.False);
    }

    [Test]
    public void Close_AreaOverOneHundredSquareKilometres_StaysOpen()
    {
        var huge = Draw(new GeoPoint(21.0, 105.0), new GeoPoint(21.0, 106.0), new GeoPoint(22.0, 106.0));

        Assert.Multiple(() =>
        {
            Assert.That(huge.Issue, Is.EqualTo(PolygonIssue.AreaOutOfRange));
            Assert.That(huge.Close().IsClosed, Is.False);
        });
    }

    [Test]
    public void Undo_RemovesTheLastPointAndReopens()
    {
        var undone = Draw(A, B, C).Close().Undo();

        Assert.Multiple(() =>
        {
            Assert.That(undone.IsClosed, Is.False);
            Assert.That(undone.Points, Is.EqualTo(new[] { A, B }));
        });
    }

    [Test]
    public void Undo_Empty_StaysEmpty()
    {
        Assert.That(MapDrawing.Empty.Undo().Points, Is.Empty);
    }

    // ---------------------------------------------------------------- moving points (UC-06 A5)

    // East of B and C: moving a corner here keeps the area valid.
    private static readonly GeoPoint East = new(21.585, 105.815);

    [Test]
    public void Move_ReplacesOnePointKeepingTheOrderAndTheOriginal()
    {
        var drawing = Draw(A, B, C);

        var moved = drawing.Move(1, East);

        Assert.Multiple(() =>
        {
            Assert.That(moved.Points, Is.EqualTo(new[] { A, East, C }));
            Assert.That(drawing.Points, Is.EqualTo(new[] { A, B, C }));
            Assert.That(moved.Issue, Is.Null);
        });
    }

    [Test]
    public void Move_IntoACrossingShape_ReportsIt()
    {
        // A B C D is a square; putting B beyond the C-D side crosses it.
        var moved = Draw(A, B, C, D).Move(1, new GeoPoint(21.595, 105.805));

        Assert.That(moved.Issue, Is.EqualTo(PolygonIssue.SelfIntersecting));
    }

    [Test]
    public void Move_OntoAnotherPoint_ReportsIt()
    {
        var moved = Draw(A, B, C).Move(1, A);

        Assert.That(moved.Issue, Is.EqualTo(PolygonIssue.DuplicateVertex));
    }

    [Test]
    public void Move_BeyondTheAreaLimit_ReportsIt()
    {
        var moved = Draw(A, B, C).Move(1, new GeoPoint(21.580, 108.0));

        Assert.That(moved.Issue, Is.EqualTo(PolygonIssue.AreaOutOfRange));
    }

    [TestCase(-1)]
    [TestCase(3)]
    public void Move_APointThatDoesNotExist_ChangesNothing(int index)
    {
        var drawing = Draw(A, B, C);

        Assert.That(drawing.Move(index, East), Is.SameAs(drawing));
    }

    [Test]
    public void Move_ToTheSamePlace_IsNotAChange()
    {
        var drawing = Draw(A, B, C);

        Assert.That(drawing.Move(1, new GeoPoint(B.Latitude, B.Longitude)), Is.SameAs(drawing));
    }

    [Test]
    public void Move_ReopensAClosedArea()
    {
        Assert.That(Draw(A, B, C).Close().Move(1, East).IsClosed, Is.False);
    }

    [Test]
    public void Undo_AfterAMove_PutsThePointBack()
    {
        var undone = Draw(A, B, C).Move(1, East).Undo();

        Assert.That(undone.Points, Is.EqualTo(new[] { A, B, C }));
    }

    [Test]
    public void Undo_StepsBackOneChangeAtATime()
    {
        var changed = Draw(A, B).Move(0, D).Tap(C, Tolerance, out _).Move(1, East);

        var first = changed.Undo();
        var second = first.Undo();
        var third = second.Undo();
        var fourth = third.Undo();

        Assert.Multiple(() =>
        {
            Assert.That(first.Points, Is.EqualTo(new[] { D, B, C }));
            Assert.That(second.Points, Is.EqualTo(new[] { D, B }));
            Assert.That(third.Points, Is.EqualTo(new[] { A, B }));
            Assert.That(fourth.Points, Is.EqualTo(new[] { A }));
        });
    }

    [Test]
    public void CanUndo_FollowsTheChanges()
    {
        var one = Draw(A);

        Assert.Multiple(() =>
        {
            Assert.That(MapDrawing.Empty.CanUndo, Is.False);
            Assert.That(one.CanUndo, Is.True);
            Assert.That(one.Undo().CanUndo, Is.False);
        });
    }

    [Test]
    public void StartEditing_ReopensTheAreaWithNothingToUndo()
    {
        var editing = Draw(A, B, C).Close().StartEditing();

        Assert.Multiple(() =>
        {
            Assert.That(editing.IsClosed, Is.False);
            Assert.That(editing.Points, Is.EqualTo(new[] { A, B, C }));
            Assert.That(editing.CanUndo, Is.False);
            Assert.That(editing.Undo(), Is.SameAs(editing));
        });
    }

    [Test]
    public void Undo_WhileEditing_StopsAtTheAreaThatWasOpened()
    {
        var editing = Draw(A, B, C).Close().StartEditing().Move(1, East);

        var undone = editing.Undo();

        Assert.Multiple(() =>
        {
            Assert.That(undone.Points, Is.EqualTo(new[] { A, B, C }));
            Assert.That(undone.CanUndo, Is.False);
        });
    }

    private static MapDrawing Draw(params GeoPoint[] points)
    {
        var drawing = MapDrawing.Empty;
        foreach (var point in points)
        {
            drawing = drawing.Tap(point, Tolerance, out _);
        }

        return drawing;
    }

    private static MapDrawing Circle(int count) => Draw(Enumerable.Range(0, count)
        .Select(i => new GeoPoint(
            21.58 + 0.01 * Math.Sin(2 * Math.PI * i / count),
            105.80 + 0.01 * Math.Cos(2 * Math.PI * i / count)))
        .ToArray());
}
