using System.Globalization;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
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
    public async Task Dragging_IsOfferedForADrawnArea_NotForAViewOrACircle()
    {
        await OpenAsync();
        Assert.That(_model.Scene.CanDragPoints, Is.False);

        await _model.SelectRadiusCommand.ExecuteAsync(_model.RadiusChips[1]);
        Assert.That(_model.Scene.CanDragPoints, Is.False);

        _model.StartDrawingCommand.Execute(null);
        Assert.That(_model.Scene.CanDragPoints, Is.True);

        await _model.CancelDrawingCommand.ExecuteAsync(null);
        Assert.That(_model.Scene.CanDragPoints, Is.False);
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

    // ----------------------------------------------------------------- editing a searched area

    [Test]
    public async Task SearchedArea_ShowsPointsThatCanBeDragged()
    {
        await SearchTriangleAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_model.Scene.CanDragPoints, Is.True);
            Assert.That(_model.Scene.ShowAreaPoints, Is.False);
            Assert.That(_model.Scene.IsEditingArea, Is.False);
            Assert.That(_model.ResultSubtitle, Is.EqualTo("Inside the area you drew · drag a point to edit"));
        });
    }

    [Test]
    public async Task Editing_StartsWithTheFirstDrag_AndKeepsTheShownResults()
    {
        await SearchTriangleAsync();
        _answer = _ => Task.FromResult(Result(2));

        await MoveAsync(1, FurtherEast);

        Assert.Multiple(() =>
        {
            Assert.That(_model.IsEditing, Is.True);
            Assert.That(_model.Scene.AreaPoints[1], Is.EqualTo(FurtherEast));
            Assert.That(_model.Scene.IsEditingArea, Is.True);
            Assert.That(_model.Scene.CanDragPoints, Is.True);
            Assert.That(_model.Scene.Pins, Has.Count.EqualTo(7), "kept, the map hides them");
            Assert.That(_model.DrawTitleText, Is.EqualTo("Edit your area"));
            Assert.That(_model.DrawHintText, Is.EqualTo("Drag the points, then tap Done."));
            Assert.That(_model.DrawStatusText, Is.EqualTo("2 rooms inside"));
            Assert.That(_model.ShowDrawStatus, Is.True);
            Assert.That(_model.ResultText, Is.EqualTo("7 rooms in this area"));
            Assert.That(_model.CanUndo, Is.True);
            Assert.That(_model.CanShowRooms, Is.True);
        });
    }

    [Test]
    public async Task Editing_HidesWhatWouldGetInTheWay()
    {
        await SearchTriangleAsync();
        var changed = new List<string?>();
        _model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        await MoveAsync(1, FurtherEast);

        Assert.Multiple(() =>
        {
            Assert.That(_model.IsShapingArea, Is.True);
            Assert.That(_model.ShowTabBar, Is.False);
            Assert.That(_model.ShowControls, Is.False);
            Assert.That(_model.ShowTopRow, Is.False);
            Assert.That(_model.ShowListButton, Is.False);
            Assert.That(_model.ShowAreaCard, Is.False);
            Assert.That(_model.ShowResultChip, Is.False);
            Assert.That(_model.ShowLocateButton, Is.False);
            // The page only redraws what it is told about.
            Assert.That(changed, Is.SupersetOf(new[]
            {
                nameof(_model.IsEditing), nameof(_model.IsShapingArea), nameof(_model.ShowTabBar),
                nameof(_model.ShowControls), nameof(_model.ShowTopRow), nameof(_model.ShowAreaCard),
                nameof(_model.ShowEmptyResult), nameof(_model.ShowErrorCard), nameof(_model.ShowTruncated),
                nameof(_model.ShowSearching), nameof(_model.ShowDrawStatus), nameof(_model.ShowDragHint)
            }));
        });
    }

    [Test]
    public async Task Editing_Done_SearchesTheNewArea()
    {
        await SearchTriangleAsync();
        await MoveAsync(1, FurtherEast);
        _answer = _ => Task.FromResult(Result(3));
        var before = _requests.Count;

        await _model.FinishEditingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_requests, Has.Count.EqualTo(before + 1));
            Assert.That(_requests.Last().Polygon[1].Longitude, Is.EqualTo(FurtherEast.Longitude));
            Assert.That(_model.IsEditing, Is.False);
            Assert.That(_model.ShowTabBar, Is.True);
            Assert.That(_model.ShowAreaCard, Is.True);
            Assert.That(_model.ResultText, Is.EqualTo("3 rooms in this area"));
            Assert.That(_model.Scene.AreaPoints[1], Is.EqualTo(FurtherEast));
            Assert.That(_model.Scene.IsEditingArea, Is.False);
            Assert.That(_model.Scene.CanDragPoints, Is.True);
        });
    }

    [Test]
    public async Task Editing_Cancel_BringsBackTheAreaAndItsResultsWithoutSearching()
    {
        await SearchTriangleAsync();
        _answer = _ => Task.FromResult(Result(2));
        await MoveAsync(1, FurtherEast);
        var before = _requests.Count;

        await _model.CancelEditingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_requests, Has.Count.EqualTo(before));
            Assert.That(_model.IsEditing, Is.False);
            Assert.That(_model.Scene.AreaPoints[1], Is.EqualTo(SouthEastCorner));
            Assert.That(_model.Scene.IsEditingArea, Is.False);
            Assert.That(_model.ResultText, Is.EqualTo("7 rooms in this area"));
            Assert.That(_model.Scene.Pins, Has.Count.EqualTo(7));
            Assert.That(_model.ShowAreaCard, Is.True);
            Assert.That(_model.ShowTabBar, Is.True);
        });
    }

    [Test]
    public async Task Editing_Back_Cancels()
    {
        await SearchTriangleAsync();
        await MoveAsync(1, FurtherEast);

        var handled = _model.HandleBack();

        Assert.Multiple(() =>
        {
            Assert.That(handled, Is.True);
            Assert.That(_model.IsEditing, Is.False);
            Assert.That(_model.Scene.AreaPoints[1], Is.EqualTo(SouthEastCorner));
            Assert.That(_model.HandleBack(), Is.False, "nothing is left to close");
        });
    }

    [Test]
    public async Task Editing_AnInvalidArea_ExplainsAndBlocksDone()
    {
        await OpenAsync();
        await DrawTriangleAsync();
        await _model.TapMapCommand.ExecuteAsync(Tap(21.590, 105.800));
        await _model.ShowRoomsCommand.ExecuteAsync(null);
        await MoveAsync(1, new GeoPoint(21.595, 105.805));
        var before = _requests.Count;

        await _model.FinishEditingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.IsEditing, Is.True);
            Assert.That(_model.CanShowRooms, Is.False);
            Assert.That(_model.DrawErrorText, Is.EqualTo("Edges can't cross. Move a point or undo."));
            Assert.That(_model.Scene.IsAreaInvalid, Is.True);
            Assert.That(_model.ShowDrawStatus, Is.False, "no count for an invalid area");
            Assert.That(_requests, Has.Count.EqualTo(before));
        });

        await _model.CancelEditingCommand.ExecuteAsync(null);
        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(_model.DrawErrorText, Is.Empty, "the message must not come back with a new language");
            Assert.That(_model.Scene.IsAreaInvalid, Is.False);
        });
    }

    [Test]
    public async Task Editing_Undo_GoesBackOneMoveAndNoFurtherThanTheStart()
    {
        await SearchTriangleAsync();
        await MoveAsync(1, FurtherEast);
        await MoveAsync(2, new GeoPoint(21.592, 105.812));

        await _model.UndoPointCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(_model.Scene.AreaPoints[1], Is.EqualTo(FurtherEast));
            Assert.That(_model.Scene.AreaPoints[2], Is.EqualTo(NorthEastCorner));
            Assert.That(_model.CanUndo, Is.True);
        });

        await _model.UndoPointCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(_model.Scene.AreaPoints[1], Is.EqualTo(SouthEastCorner));
            Assert.That(_model.IsEditing, Is.True);
            Assert.That(_model.CanUndo, Is.False);
        });
    }

    [Test]
    public async Task Editing_DoneWithNothingChanged_ReturnsWithoutSearching()
    {
        await SearchTriangleAsync();
        await MoveAsync(1, FurtherEast);
        await _model.UndoPointCommand.ExecuteAsync(null);
        var before = _requests.Count;

        await _model.FinishEditingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_requests, Has.Count.EqualTo(before));
            Assert.That(_model.IsEditing, Is.False);
            Assert.That(_model.ShowAreaCard, Is.True);
        });
    }

    [Test]
    public async Task Editing_IgnoresTheOtherMapActions()
    {
        await SearchTriangleAsync();
        await MoveAsync(1, FurtherEast);
        var before = _requests.Count;
        var points = _model.Scene.AreaPoints;

        await _model.TapMapCommand.ExecuteAsync(Tap(21.585, 105.802));
        await _model.TapPinCommand.ExecuteAsync(new PinCluster([_model.Scene.Pins[0]]));
        _model.ShowRoomListCommand.Execute(null);
        _model.StartDrawingCommand.Execute(null);
        await _model.SelectRadiusCommand.ExecuteAsync(_model.RadiusChips[1]);
        await _model.ClearAreaCommand.ExecuteAsync(null);
        await _model.ClearDrawingCommand.ExecuteAsync(null);
        await _model.RetrySearchCommand.ExecuteAsync(null);
        await _model.ShowRoomsCommand.ExecuteAsync(null);
        await _model.SearchThisAreaCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.IsEditing, Is.True);
            Assert.That(_model.Panel, Is.EqualTo(MapPanel.None));
            Assert.That(_model.Scene.AreaPoints, Is.EqualTo(points));
            Assert.That(_requests, Has.Count.EqualTo(before));
        });
    }

    [Test]
    public async Task Editing_ACampusChange_DropsTheEditAndGoesToTheNewCampus()
    {
        await SearchTriangleAsync();
        await MoveAsync(1, FurtherEast);

        Select(Tnut);
        _criteria.SetCampus("TNUT", "TNUT");

        Assert.Multiple(() =>
        {
            Assert.That(_model.IsEditing, Is.False);
            Assert.That(_model.IsBrowsing, Is.True);
            Assert.That(_model.Scene.AreaPoints, Is.Empty);
            Assert.That(_model.Scene.CanDragPoints, Is.False);
            Assert.That(_model.Scene.IsEditingArea, Is.False);
            Assert.That(_model.ShowTabBar, Is.True);
            Assert.That(_model.Camera!.Center.Latitude, Is.EqualTo(Tnut.Latitude).Within(1e-6));
        });
    }

    [Test]
    public async Task Editing_AFilterChange_CountsAgain_AndCancelSearchesTheOldAreaAgain()
    {
        await SearchTriangleAsync();
        await MoveAsync(1, FurtherEast);
        var before = _requests.Count;

        _criteria.Apply(_criteria.Current with { MaxRentVnd = 3_000_000 });
        await WaitForAsync(() => _requests.Count == before + 1);
        Assert.That(_requests.Last().Polygon[1].Longitude, Is.EqualTo(FurtherEast.Longitude));

        _answer = _ => Task.FromResult(Result(4));
        await _model.CancelEditingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_requests.Last().Polygon[1].Longitude, Is.EqualTo(SouthEastCorner.Longitude));
            Assert.That(_requests.Last().MaxRentVnd, Is.EqualTo(3_000_000));
            Assert.That(_model.ResultText, Is.EqualTo("4 rooms in this area"));
        });
    }

    [Test]
    public async Task Editing_SigningOut_ForgetsTheArea()
    {
        await SearchTriangleAsync();
        await MoveAsync(1, FurtherEast);

        _session.CurrentRole.Returns((string?)null);
        _session.RoleChanged += Raise.Event();
        await _model.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_model.IsGuest, Is.True);
            Assert.That(_model.IsEditing, Is.False);
            Assert.That(_model.Scene.AreaPoints, Is.Empty);
            Assert.That(_model.Scene.CanDragPoints, Is.False);
            Assert.That(_model.Scene.IsEditingArea, Is.False);
        });
    }

    [Test]
    public async Task Dragging_IsOffWhileACardOrTheListIsOpen()
    {
        await SearchTriangleAsync();

        await _model.TapPinCommand.ExecuteAsync(new PinCluster([_model.Scene.Pins[0]]));
        Assert.That(_model.Scene.CanDragPoints, Is.False);
        await MoveAsync(1, FurtherEast);
        Assert.That(_model.IsEditing, Is.False);

        _model.HandleBack();
        Assert.That(_model.Scene.CanDragPoints, Is.True);

        _model.ShowRoomListCommand.Execute(null);
        Assert.That(_model.Scene.CanDragPoints, Is.False);
    }

    [Test]
    public async Task Editing_AnAreaWithNoRooms_SaysItCanBeDragged()
    {
        _answer = _ => Task.FromResult(Result(0));
        await OpenAsync();
        Assert.That(_model.ShowDragHint, Is.False, "a view has no points");
        await DrawTriangleAsync();
        await _model.ShowRoomsCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(_model.ShowEmptyResult, Is.True);
            Assert.That(_model.ShowDragHint, Is.True);
        });

        await MoveAsync(1, FurtherEast);

        Assert.Multiple(() =>
        {
            Assert.That(_model.ShowEmptyResult, Is.False);
            Assert.That(_model.ShowDragHint, Is.False);
        });
    }

    [Test]
    public async Task Editing_AfterAFailedSearch_HidesTheErrorUntilCancelled()
    {
        await OpenAsync();
        await DrawTriangleAsync();
        _answer = _ => throw Offline();
        await _model.ShowRoomsCommand.ExecuteAsync(null);
        Assert.That(_model.ShowErrorCard, Is.True);

        await MoveAsync(1, FurtherEast);
        Assert.Multiple(() =>
        {
            Assert.That(_model.ShowErrorCard, Is.False);
            Assert.That(_model.DrawStatusText, Is.Empty, "the count failed, so nothing is claimed");
            Assert.That(_model.CanShowRooms, Is.True);
        });

        await _model.CancelEditingCommand.ExecuteAsync(null);
        Assert.That(_model.ShowErrorCard, Is.True);
    }

    [Test]
    public async Task Editing_WhileCounting_SaysSo()
    {
        await SearchTriangleAsync();
        var pending = new TaskCompletionSource<AreaSearchResultDto>();
        _answer = _ => pending.Task;

        var move = MoveAsync(1, FurtherEast);
        Assert.That(_model.DrawStatusText, Is.EqualTo("Counting rooms…"));

        pending.SetResult(Result(1));
        await move;

        Assert.That(_model.DrawStatusText, Is.EqualTo("1 room inside"));
    }

    [Test]
    public async Task Editing_AnAnswerForTheOldAreaArrivingLate_IsShownAfterCancel()
    {
        await OpenAsync();
        await DrawTriangleAsync();
        var pending = new TaskCompletionSource<AreaSearchResultDto>();
        _answer = _ => pending.Task;
        var search = _model.ShowRoomsCommand.ExecuteAsync(null);
        Assert.That(_model.ShowSearching, Is.True);

        _answer = _ => Task.FromResult(Result(2));
        await MoveAsync(1, FurtherEast);
        Assert.That(_model.ShowSearching, Is.False);

        pending.SetResult(Result(5));
        await search;
        Assert.Multiple(() =>
        {
            Assert.That(_model.IsEditing, Is.True);
            Assert.That(_model.ShowAreaCard, Is.False);
            Assert.That(_model.DrawStatusText, Is.EqualTo("2 rooms inside"));
        });

        await _model.CancelEditingCommand.ExecuteAsync(null);
        Assert.That(_model.ResultText, Is.EqualTo("5 rooms in this area"));
    }

    [Test]
    public async Task Editing_ChangingLanguage_RewritesTheTexts()
    {
        await SearchTriangleAsync();
        await MoveAsync(1, FurtherEast);

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(_model.DrawTitleText, Is.EqualTo("Sửa vùng tìm phòng"));
            Assert.That(_model.DrawHintText, Is.EqualTo("Kéo các điểm rồi bấm Xong."));
            Assert.That(_model.DrawStatusText, Is.EqualTo("7 phòng bên trong"));
        });
    }

    private async Task SearchTriangleAsync()
    {
        await OpenAsync();
        await DrawTriangleAsync();
        await _model.ShowRoomsCommand.ExecuteAsync(null);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.That(condition(), Is.True);
    }

    private Task MoveAsync(int index, GeoPoint position) =>
        _model.MovePointCommand.ExecuteAsync(new MapPointMove(index, position));
}
