using System.Globalization;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadarUnitTests.PageModels;

/// <summary>SCR-MAP-01 / UC-06 steps 5-6 (US05 AC3): pins, the preview card, the room sheet and the list.</summary>
public partial class MapPageModelTests
{
    // ----------------------------------------------------------------- pins

    [Test]
    public async Task Results_BecomePinsWithShortPrices()
    {
        _answer = _ => Task.FromResult(Rooms(Room("a", 2_500_000), Room("b", 950_000, 21.59, 105.81)));

        await OpenAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_model.Scene.Pins.Select(p => p.RoomId), Is.EqualTo(new[] { "a", "b" }));
            Assert.That(_model.Scene.Pins.Select(p => p.Label), Is.EqualTo(new[] { "2.5M", "950k" }));
            Assert.That(_model.Scene.Pins[1].Position, Is.EqualTo(new GeoPoint(21.59, 105.81)));
            Assert.That(_model.Scene.SelectedRoomId, Is.Null);
            Assert.That(_model.Panel, Is.EqualTo(MapPanel.None));
        });
    }

    [Test]
    public async Task ANewSearch_RemovesThePinsUntilTheAnswerArrives()
    {
        await OpenAsync();
        var slow = new TaskCompletionSource<AreaSearchResultDto>();
        _answer = _ => slow.Task;

        var search = _model.SelectRadiusCommand.ExecuteAsync(_model.RadiusChips[1]);
        Assert.That(_model.Scene.Pins, Is.Empty);

        slow.SetResult(Rooms(Room("a")));
        await search;
        Assert.That(_model.Scene.Pins, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task StartingToDraw_RemovesThePinsAndClosesTheCard()
    {
        await OpenWithRoomsAsync();
        await TapPinAsync("a");

        _model.StartDrawingCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.Scene.Pins, Is.Empty);
            Assert.That(_model.Panel, Is.EqualTo(MapPanel.None));
            Assert.That(_model.ShowListButton, Is.False);
        });
    }

    // ----------------------------------------------------------------- preview card

    [Test]
    public async Task TappingAPin_ShowsThatRoomsCard()
    {
        await OpenWithRoomsAsync();
        var before = _requests.Count;

        await TapPinAsync("b");

        Assert.Multiple(() =>
        {
            Assert.That(_model.Panel, Is.EqualTo(MapPanel.Preview));
            Assert.That(_model.ShowPreview, Is.True);
            Assert.That(_model.IsNoPanel, Is.False);
            Assert.That(_model.ShowTopRow, Is.True);
            Assert.That(_model.SelectedRoom!.Id, Is.EqualTo("b"));
            Assert.That(_model.Scene.SelectedRoomId, Is.EqualTo("b"));
            Assert.That(_model.SelectedRoom.PriceText, Is.EqualTo("950k/mo"));
            Assert.That(_model.SelectedRoom.DistanceText, Is.EqualTo("0.5 km to ICTU"));
            Assert.That(_model.SelectedRoom.MetaText, Is.EqualTo("20 m² · Boarding room"));
            // BR-SRCH-07: the card needs no further request.
            Assert.That(_requests, Has.Count.EqualTo(before));
        });
        await _rooms.DidNotReceive().GetRoomDetailAsync(
            Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task TappingTheEmptyMap_ClosesTheCard()
    {
        await OpenWithRoomsAsync();
        await TapPinAsync("a");

        await _model.TapMapCommand.ExecuteAsync(Tap(21.58, 105.80));

        Assert.Multiple(() =>
        {
            Assert.That(_model.Panel, Is.EqualTo(MapPanel.None));
            Assert.That(_model.SelectedRoom, Is.Null);
            Assert.That(_model.Scene.SelectedRoomId, Is.Null);
        });
    }

    [Test]
    public async Task Guest_TappingAPinDoesNothing()
    {
        _session.CurrentRole.Returns((string?)null);
        await _model.InitializeAsync();

        await _model.TapPinCommand.ExecuteAsync(Cluster(Pin("a")));

        Assert.That(_model.Panel, Is.EqualTo(MapPanel.None));
    }

    // ----------------------------------------------------------------- pins that share a bubble

    [Test]
    public async Task TappingABubble_ZoomsInOnItsRooms()
    {
        await OpenWithRoomsAsync();
        var before = _model.Camera!.Version;
        var group = Cluster(Pin("a", 21.5800, 105.8000), Pin("b", 21.5800, 105.8020));

        await _model.TapPinCommand.ExecuteAsync(group);

        Assert.Multiple(() =>
        {
            Assert.That(_model.Camera!.Version, Is.GreaterThan(before));
            Assert.That(_model.Camera.Center, Is.EqualTo(group.Center));
            Assert.That(_model.Camera.WidthMeters, Is.EqualTo(group.ZoomWidthMeters));
            Assert.That(_model.Panel, Is.EqualTo(MapPanel.None));
        });
    }

    [Test]
    public async Task TappingABubbleOfOnePlace_ListsThoseRooms()
    {
        await OpenWithRoomsAsync();
        var before = _model.Camera;

        await _model.TapPinCommand.ExecuteAsync(Cluster(Pin("c"), Pin("a")));

        Assert.Multiple(() =>
        {
            Assert.That(_model.Panel, Is.EqualTo(MapPanel.List));
            Assert.That(_model.ListRooms.Select(r => r.Id), Is.EqualTo(new[] { "a", "c" }), "server order");
            Assert.That(_model.ListTitle, Is.EqualTo("2 rooms at this place"));
            Assert.That(_model.Camera, Is.SameAs(before));
        });
    }

    // ----------------------------------------------------------------- searching again

    [Test]
    public async Task SearchingAgain_KeepsTheCardOfARoomStillFound()
    {
        await OpenWithRoomsAsync();
        await TapPinAsync("b");
        _answer = _ => Task.FromResult(Rooms(Room("b", 900_000)));

        _criteria.Apply(_criteria.Current with { MaxRentVnd = 1_000_000 });

        Assert.Multiple(() =>
        {
            Assert.That(_model.Panel, Is.EqualTo(MapPanel.Preview));
            Assert.That(_model.SelectedRoom!.PriceText, Is.EqualTo("900k/mo"));
            Assert.That(_model.Scene.SelectedRoomId, Is.EqualTo("b"));
        });
    }

    [Test]
    public async Task SearchingAgain_ClosesTheCardOfARoomNoLongerFound()
    {
        await OpenWithRoomsAsync();
        await TapPinAsync("b");
        _answer = _ => Task.FromResult(Rooms(Room("a")));

        _criteria.Apply(_criteria.Current with { MaxRentVnd = 5_000_000 });

        Assert.Multiple(() =>
        {
            Assert.That(_model.Panel, Is.EqualTo(MapPanel.None));
            Assert.That(_model.SelectedRoom, Is.Null);
        });
    }

    [Test]
    public async Task AFailedSearch_ClosesTheCardSoTheErrorCanBeSeen()
    {
        await OpenWithRoomsAsync();
        await TapPinAsync("b");
        _answer = _ => throw Offline();

        _criteria.Apply(_criteria.Current with { MaxRentVnd = 5_000_000 });

        Assert.Multiple(() =>
        {
            Assert.That(_model.Panel, Is.EqualTo(MapPanel.None));
            Assert.That(_model.HasError, Is.True);
        });
    }

    [Test]
    public async Task ChangingCampus_ClosesTheCard()
    {
        await OpenWithRoomsAsync();
        await TapPinAsync("a");

        Select(Tnut);
        _criteria.SetCampus("TNUT", "TNUT");

        Assert.That(_model.Panel, Is.EqualTo(MapPanel.None));
    }

    // ----------------------------------------------------------------- room sheet

    [Test]
    public async Task OpeningTheCard_ShowsTheSheetAndLoadsTheRoomForTheCampus()
    {
        await OpenWithRoomsAsync();
        await TapPinAsync("b");
        var camera = _model.Camera;

        await _model.OpenDetailsCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.Panel, Is.EqualTo(MapPanel.Details));
            Assert.That(_model.ShowDetails, Is.True);
            Assert.That(_model.ShowTopRow, Is.False);
            Assert.That(_model.Detail!.RoomId, Is.EqualTo("b"));
            Assert.That(_model.Detail.CampusId, Is.EqualTo("ICTU"));
            Assert.That(_model.Camera, Is.SameAs(camera), "the map stays where it was");
        });
        await _rooms.Received(1).GetRoomDetailAsync("b", "ICTU", Arg.Any<CancellationToken>());
        // The user never left the map.
        await _navigation.DidNotReceive().GoToAsync(Arg.Any<string>(), Arg.Any<IDictionary<string, object>?>());
    }

    [Test]
    public async Task ARoomThatCannotBeLoaded_KeepsTheSheetAndSaysSo()
    {
        await OpenWithRoomsAsync();
        await TapPinAsync("b");
        _rooms.GetRoomDetailAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<RoomDetailDto>(Offline()));

        await _model.OpenDetailsCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.Panel, Is.EqualTo(MapPanel.Details));
            Assert.That(_model.SelectedRoom!.Id, Is.EqualTo("b"));
            Assert.That(_model.Detail!.HasError, Is.True);
        });
    }

    [Test]
    public async Task ReopeningTheSameRoom_LoadsAgainOnlyAfterAFailure()
    {
        await OpenWithRoomsAsync();
        await TapPinAsync("b");
        _rooms.GetRoomDetailAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<RoomDetailDto>(Offline()));
        await _model.OpenDetailsCommand.ExecuteAsync(null);
        _rooms.GetRoomDetailAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Detail("b")));

        await _model.DragSheetDownCommand.ExecuteAsync(null);
        await _model.OpenDetailsCommand.ExecuteAsync(null);
        var loaded = _model.Detail;
        await _model.DragSheetDownCommand.ExecuteAsync(null);
        await _model.OpenDetailsCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.Detail, Is.SameAs(loaded));
            Assert.That(_model.Detail!.HasError, Is.False);
        });
        await _rooms.Received(2).GetRoomDetailAsync("b", "ICTU", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task TappingAnotherPin_AboveTheSheet_ShowsThatRoomsCard()
    {
        await OpenWithRoomsAsync();
        await TapPinAsync("a");
        await _model.OpenDetailsCommand.ExecuteAsync(null);

        await TapPinAsync("b");

        Assert.Multiple(() =>
        {
            Assert.That(_model.Panel, Is.EqualTo(MapPanel.Preview));
            Assert.That(_model.SelectedRoom!.Id, Is.EqualTo("b"));
            Assert.That(_model.Detail, Is.Null);
        });
    }

    [Test]
    public async Task DraggingTheSheet_MovesBetweenCardHalfAndFull()
    {
        await OpenWithRoomsAsync();
        await TapPinAsync("a");
        var seen = new List<MapPanel>();

        foreach (var up in new[] { true, true, true, false, false, false, false })
        {
            await (up ? _model.DragSheetUpCommand : _model.DragSheetDownCommand).ExecuteAsync(null);
            seen.Add(_model.Panel);
        }

        Assert.That(seen, Is.EqualTo(new[]
        {
            MapPanel.Details, MapPanel.FullDetails, MapPanel.FullDetails,
            MapPanel.Details, MapPanel.Preview, MapPanel.None, MapPanel.None
        }));
    }

    [Test]
    public async Task Back_ClosesOneLayerAtATimeAndThenLeavesTheApp()
    {
        await OpenWithRoomsAsync();
        await TapPinAsync("a");
        await _model.DragSheetUpCommand.ExecuteAsync(null);
        await _model.DragSheetUpCommand.ExecuteAsync(null);

        var steps = Enumerable.Range(0, 4).Select(_ => (_model.HandleBack(), _model.Panel)).ToList();

        Assert.That(steps, Is.EqualTo(new[]
        {
            (true, MapPanel.Details), (true, MapPanel.Preview), (true, MapPanel.None), (false, MapPanel.None)
        }));
    }

    [Test]
    public async Task ClosingTheSheet_ForgetsTheRoom()
    {
        await OpenWithRoomsAsync();
        await TapPinAsync("a");
        await _model.OpenDetailsCommand.ExecuteAsync(null);

        _model.CloseRoomCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.Panel, Is.EqualTo(MapPanel.None));
            Assert.That(_model.SelectedRoom, Is.Null);
            Assert.That(_model.Detail, Is.Null);
        });
    }

    // ----------------------------------------------------------------- list (UC-06 step 6)

    [TestCase("distance", "Sorted by distance")]
    [TestCase("newest", "Sorted by distance")]
    [TestCase("price_asc", "Price: low to high")]
    [TestCase("price_desc", "Price: high to low")]
    public async Task List_ShowsTheResultsInTheServersOrderAndNamesTheSort(string sort, string expected)
    {
        _criteria.Apply(_criteria.Current with { Sort = sort });
        await OpenWithRoomsAsync();

        _model.ShowRoomListCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.ShowList, Is.True);
            Assert.That(_model.ListRooms.Select(r => r.Id), Is.EqualTo(new[] { "a", "b", "c" }));
            Assert.That(_model.ListTitle, Is.EqualTo("3 rooms"));
            Assert.That(_model.ListSortText, Is.EqualTo(expected));
        });
    }

    [Test]
    public async Task List_WithNothingFound_IsEmpty()
    {
        _answer = _ => Task.FromResult(Result(0));
        await OpenAsync();

        _model.ShowRoomListCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.ListRooms, Is.Empty);
            Assert.That(_model.ShowListEmpty, Is.True);
            Assert.That(_model.ListTitle, Is.EqualTo("0 rooms"));
            Assert.That(_model.ListEmptyText, Is.EqualTo(AppResources.GetString("Map_NoResults")));
        });
    }

    [Test]
    public async Task List_WhenViewTooLargeToSearch_AsksToZoomIn()
    {
        _answer = _ => Task.FromResult(Result(0));
        await ClearTriangleWhileZoomedOutAsync();

        _model.ShowRoomListCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.ShowList, Is.True);
            Assert.That(_model.ShowListEmpty, Is.True);
            Assert.That(_model.ListTitle, Is.EqualTo("Zoom in to search"));
            Assert.That(_model.ListEmptyText, Is.EqualTo("Zoom in to search"));
        });

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(_model.ListTitle, Is.EqualTo("Phóng to để tìm"));
            Assert.That(_model.ListEmptyText, Is.EqualTo("Phóng to để tìm"));
        });
    }

    [Test]
    public async Task List_OfAnEmptyRadiusViewedFromFarAway_StillSaysThereAreNoRooms()
    {
        _answer = _ => Task.FromResult(Result(0));
        await OpenAsync();
        await _model.SelectRadiusCommand.ExecuteAsync(_model.RadiusChips[1]);
        await _model.ViewportChangedCommand.ExecuteAsync(ZoomedOut);

        _model.ShowRoomListCommand.Execute(null);

        // The radius was searched and holds nothing; the size of the view has nothing to do with it.
        Assert.Multiple(() =>
        {
            Assert.That(_model.ListTitle, Is.EqualTo("0 rooms"));
            Assert.That(_model.ListEmptyText, Does.StartWith("No rooms here yet"));
        });
    }

    [Test]
    public async Task TruncatedList_HidesNoticeAtOnePlaceAndShowsItAgainInFullList()
    {
        _answer = _ => Task.FromResult(new AreaSearchResultDto(
            [Room("a", 2_500_000), Room("b", 950_000), Room("c", 3_000_000, 21.60, 105.82)],
            350,
            Truncated: true));
        await OpenAsync();

        _model.ShowRoomListCommand.Execute(null);
        Assert.That(_model.ShowListTruncated, Is.True);

        _model.HandleBack();
        await _model.TapPinCommand.ExecuteAsync(Cluster(Pin("c"), Pin("a")));
        Assert.That(_model.ShowListTruncated, Is.False);

        _model.HandleBack();
        _model.ShowRoomListCommand.Execute(null);
        Assert.That(_model.ShowListTruncated, Is.True);
    }

    [Test]
    public async Task ClosingTheList_ReturnsToTheCardThatWasOpen()
    {
        await OpenWithRoomsAsync();
        await TapPinAsync("b");
        _model.ShowRoomListCommand.Execute(null);

        Assert.That(_model.HandleBack(), Is.True);

        Assert.Multiple(() =>
        {
            Assert.That(_model.Panel, Is.EqualTo(MapPanel.Preview));
            Assert.That(_model.SelectedRoom!.Id, Is.EqualTo("b"));
        });
    }

    [Test]
    public async Task ChoosingFromTheList_ShowsTheRoomAboveTheSheet()
    {
        await OpenWithRoomsAsync();
        await _model.ViewportChangedCommand.ExecuteAsync(Screen(Ictu));
        _model.ShowRoomListCommand.Execute(null);

        await _model.OpenFromListCommand.ExecuteAsync("c");

        Assert.Multiple(() =>
        {
            Assert.That(_model.Panel, Is.EqualTo(MapPanel.Details));
            Assert.That(_model.Scene.SelectedRoomId, Is.EqualTo("c"));
            Assert.That(_model.Detail!.RoomId, Is.EqualTo("c"));
            // The screen is 0.02 degrees tall: the room sits a quarter above its middle.
            Assert.That(_model.Camera!.Center.Latitude, Is.EqualTo(21.60 - 0.005).Within(1e-9));
            Assert.That(_model.Camera.Center.Longitude, Is.EqualTo(105.82).Within(1e-9));
        });
    }

    // ----------------------------------------------------------------- sharing, language, sign-in

    [Test]
    public async Task Share_SendsTheRoomWithItsFullPrice()
    {
        await OpenWithRoomsAsync();
        await TapPinAsync("a");

        await _model.ShareRoomCommand.ExecuteAsync(null);

        await _share.Received(1).ShareAsync("Room a", "Room a - 2,500,000 ₫ (0.5 km to ICTU)");
    }

    [Test]
    public async Task Share_WithTheRoomLoaded_SendsItsAddress()
    {
        await OpenWithRoomsAsync();
        await TapPinAsync("a");
        _rooms.GetRoomDetailAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Detail("a")));
        await _model.OpenDetailsCommand.ExecuteAsync(null);

        await _model.ShareRoomCommand.ExecuteAsync(null);

        await _share.Received(1).ShareAsync(
            "Room a", Arg.Is<string>(text => text.Contains("Z115", StringComparison.Ordinal)));
    }

    [Test]
    public async Task ChangingLanguage_RewritesPinsCardAndList()
    {
        await OpenWithRoomsAsync();
        await TapPinAsync("a");
        _model.ShowRoomListCommand.Execute(null);

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(_model.Scene.Pins[0].Label, Is.EqualTo("2,5 tr"));
            Assert.That(_model.SelectedRoom!.PriceText, Is.EqualTo("2,5 tr/tháng"));
            Assert.That(_model.ListRooms[0].PriceText, Is.EqualTo("2,5 tr/tháng"));
            Assert.That(_model.ListTitle, Is.EqualTo("3 phòng"));
            Assert.That(_model.ListSortText, Is.EqualTo("Sắp xếp theo khoảng cách"));
        });
    }

    [Test]
    public async Task AnotherSignIn_ForgetsTheOpenRoom()
    {
        await OpenWithRoomsAsync();
        await TapPinAsync("a");
        await _model.OpenDetailsCommand.ExecuteAsync(null);

        _session.RoleChanged += Raise.Event();
        await _model.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_model.Panel, Is.EqualTo(MapPanel.None));
            Assert.That(_model.Detail, Is.Null);
            Assert.That(_model.Scene.Pins, Is.Empty);
        });
    }

    // ----------------------------------------------------------------- helpers

    // Rooms a and b are near the campus, c is two kilometres north-east.
    private async Task OpenWithRoomsAsync()
    {
        _answer = _ => Task.FromResult(Rooms(
            Room("a", 2_500_000), Room("b", 950_000, 21.586, 105.808), Room("c", 3_000_000, 21.60, 105.82)));
        await OpenAsync();
    }

    private Task TapPinAsync(string roomId) =>
        _model.TapPinCommand.ExecuteAsync(new PinCluster([_model.Scene.Pins.Single(p => p.RoomId == roomId)]));

    private static MapPin Pin(string id, double latitude = 21.58, double longitude = 105.80) =>
        new(id, new GeoPoint(latitude, longitude), "2M");

    private static PinCluster Cluster(params MapPin[] pins) => new(pins);

    private static RoomCardDto Room(
        string id, long rent = 2_500_000, double latitude = 21.58, double longitude = 105.80) => new(
        id, $"Room {id}", rent, 20, RoomType.BoardingRoom, 0.5, true, ListingStatus.Available,
        null, latitude, longitude, null, false, Furnishing.Basic);

    private static AreaSearchResultDto Rooms(params RoomCardDto[] rooms) => new(rooms, rooms.Length, false);

    private static RoomDetailDto Detail(string id) => new(
        id, $"Room {id}", null, RoomType.BoardingRoom, ListingStatus.Available, true, 2_500_000, 2_500_000, 20,
        2, Furnishing.Basic, null, new AddressDto("Z115", "Quyết Thắng", "TP. Thái Nguyên"),
        new GeoPointDto(21.58, 105.80), 0.5,
        new UtilitiesView(3500, 100_000, WaterPriceUnit.PerPerson, 0, 50_000, null, 2_950_000),
        [], new SafetyDto(0, false, []), null, [],
        new LandlordContactDto("landlord", "Landlord", true, DateTime.UtcNow, null, null), false, null,
        DateTime.UtcNow);
}
