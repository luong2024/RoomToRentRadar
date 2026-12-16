using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadarUnitTests.PageModels;

/// <summary>T05.6: a room preview on another screen asks the map to show that room.</summary>
public partial class MapPageModelTests
{
    private static readonly GeoPoint RoomSpot = new(21.5720, 105.8250);

    [Test]
    public async Task InitializeAsync_FirstVisitWithRequestedRoom_CentresOnTheRoomNotTheUser()
    {
        var focus = new MapFocusStore();
        focus.Request(RoomSpot);
        Grant(new GeoPoint(21.59, 105.81));
        var model = CreateModel(mapFocus: focus);

        await model.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(model.Camera!.Center, Is.EqualTo(RoomSpot));
            Assert.That(model.Camera.WidthMeters, Is.EqualTo(IMapFocusStore.RoomViewWidthMeters));
        });
    }

    [Test]
    public async Task InitializeAsync_LaterVisitWithRequestedRoom_LeavesTheDrawnAreaAndCentresOnTheRoom()
    {
        var focus = new MapFocusStore();
        var model = CreateModel(mapFocus: focus);
        await model.InitializeAsync();
        await model.ViewportChangedCommand.ExecuteAsync(Screen(Ictu));
        model.StartDrawingCommand.Execute(null);

        focus.Request(RoomSpot);
        await model.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(model.Mode, Is.EqualTo(MapMode.Browse));
            Assert.That(model.Camera!.Center, Is.EqualTo(RoomSpot));
        });
    }

    [Test]
    public async Task InitializeAsync_WhenTheRoomViewArrives_SearchesAroundTheRoom()
    {
        var focus = new MapFocusStore();
        focus.Request(RoomSpot);
        var model = CreateModel(mapFocus: focus);
        await model.InitializeAsync();

        await model.ViewportChangedCommand.ExecuteAsync(Screen(RoomSpot.Latitude, RoomSpot.Longitude));

        Assert.That(_requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task RoomSheetPreview_Tapped_ShrinksTheSheetAndCentresOnTheRoom()
    {
        await OpenWithRoomsAsync();
        await TapPinAsync("a");
        await _model.OpenDetailsCommand.ExecuteAsync(null);

        await _model.Detail!.ShowOnMap!(RoomSpot);

        Assert.Multiple(() =>
        {
            Assert.That(_model.Panel, Is.EqualTo(MapPanel.Preview));
            Assert.That(_model.Camera!.Center, Is.EqualTo(RoomSpot));
        });
    }

    [Test]
    public async Task InitializeAsync_Guest_ConsumesPendingRoomFocusSoItDoesNotLeakToNextSignIn()
    {
        var focus = new MapFocusStore();
        focus.Request(RoomSpot);
        _session.CurrentRole.Returns((string?)null);
        var model = CreateModel(mapFocus: focus);

        await model.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(model.IsGuest, Is.True);
            Assert.That(focus.Consume(), Is.Null);
        });
    }
}
