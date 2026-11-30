using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadarUnitTests.PageModels;

/// <summary>UC-06 A5 (US05 AC1): dragging the points of a drawn area.</summary>
public partial class MapPageModelTests
{
    private static readonly GeoPoint SouthWestCorner = new(21.580, 105.800);
    private static readonly GeoPoint SouthEastCorner = new(21.580, 105.810);
    private static readonly GeoPoint NorthEastCorner = new(21.590, 105.810);

    // East of the triangle: moving a corner here keeps the area valid.
    private static readonly GeoPoint FurtherEast = new(21.581, 105.815);

    [Test]
    public async Task Dragging_APointWhileDrawing_ReshapesTheAreaAndCountsAgain()
    {
        await OpenAsync();
        await DrawTriangleAsync();
        _answer = _ => Task.FromResult(Result(2));

        await MoveAsync(1, FurtherEast);

        Assert.Multiple(() =>
        {
            Assert.That(_model.IsDrawing, Is.True);
            Assert.That(_model.Scene.AreaPoints,
                Is.EqualTo(new[] { SouthWestCorner, FurtherEast, NorthEastCorner }));
            Assert.That(_requests.Last().Polygon[1].Longitude, Is.EqualTo(FurtherEast.Longitude));
            Assert.That(_model.DrawStatusText, Is.EqualTo("3 of 20 points · 2 rooms inside"));
            Assert.That(_model.CanShowRooms, Is.True);
        });
    }

    [Test]
    public async Task Dragging_IntoCrossingEdges_ExplainsAndUndoPutsThePointBack()
    {
        await OpenAsync();
        await DrawTriangleAsync();
        await _model.TapMapCommand.ExecuteAsync(Tap(21.590, 105.800));
        var before = _requests.Count;

        // The south east corner dragged across the northern side.
        await MoveAsync(1, new GeoPoint(21.595, 105.805));

        Assert.Multiple(() =>
        {
            Assert.That(_model.DrawErrorText, Is.EqualTo("Edges can't cross. Move a point or undo."));
            Assert.That(_model.Scene.IsAreaInvalid, Is.True);
            Assert.That(_model.CanShowRooms, Is.False);
            Assert.That(_requests, Has.Count.EqualTo(before), "an invalid area is not counted");
        });

        await _model.UndoPointCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.Scene.AreaPoints, Has.Count.EqualTo(4), "undo takes back the move only");
            Assert.That(_model.Scene.AreaPoints[1], Is.EqualTo(SouthEastCorner));
            Assert.That(_model.DrawErrorText, Is.Empty);
            Assert.That(_model.CanShowRooms, Is.True);
        });
    }

    [Test]
    public async Task Dragging_WithTwoPoints_MovesWithoutSearching()
    {
        await OpenAsync();
        var before = _requests.Count;
        _model.StartDrawingCommand.Execute(null);
        await _model.TapMapCommand.ExecuteAsync(Tap(21.580, 105.800));
        await _model.TapMapCommand.ExecuteAsync(Tap(21.580, 105.810));

        await MoveAsync(0, FurtherEast);

        Assert.Multiple(() =>
        {
            Assert.That(_model.Scene.AreaPoints[0], Is.EqualTo(FurtherEast));
            Assert.That(_model.DrawErrorText, Is.Empty);
            Assert.That(_requests, Has.Count.EqualTo(before));
        });
    }

    [Test]
    public async Task Dragging_IsOfferedWhileDrawingOnly_NotOnAViewOrACircle()
    {
        await OpenAsync();
        Assert.That(_model.Scene.CanDragPoints, Is.False);

        await _model.SelectRadiusCommand.ExecuteAsync(_model.RadiusChips[1]);
        Assert.That(_model.Scene.CanDragPoints, Is.False);

        _model.StartDrawingCommand.Execute(null);
        Assert.That(_model.Scene.CanDragPoints, Is.True);
    }

    [Test]
    public async Task Dragging_OnACircle_ChangesNothing()
    {
        await OpenAsync();
        await _model.SelectRadiusCommand.ExecuteAsync(_model.RadiusChips[1]);
        var circle = _model.Scene.AreaPoints;
        var before = _requests.Count;

        await MoveAsync(0, FurtherEast);

        Assert.Multiple(() =>
        {
            Assert.That(_model.Scene.AreaPoints, Is.EqualTo(circle));
            Assert.That(_requests, Has.Count.EqualTo(before));
        });
    }

    private Task MoveAsync(int index, GeoPoint position) =>
        _model.MovePointCommand.ExecuteAsync(new MapPointMove(index, position));
}
