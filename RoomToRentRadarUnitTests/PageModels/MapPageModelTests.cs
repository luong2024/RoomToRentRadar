using System.Globalization;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Abstractions.Rooms;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Campuses;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Device.Core;
using RoomToRentRadar.Services.Maps.Core;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Search.Core;

namespace RoomToRentRadarUnitTests.PageModels;

/// <summary>SCR-MAP-01 / UC-06 (US05): what the map page searches and shows.</summary>
[TestFixture]
public partial class MapPageModelTests
{
    private static readonly CampusDto Ictu = new("ICTU", "ICT University", "ICTU", 21.5851, 105.8066, true);
    private static readonly CampusDto Tnut = new("TNUT", "Industrial University", "TNUT", 21.54954, 105.84350, false);

    private IRoomGateway _rooms = null!;
    private IRoomDetailGateway _roomDetails = null!;
    private IRoomTravelTimesGateway _travelTimes = null!;
    private ICampusSelectionService _campus = null!;
    private IAppSession _session = null!;
    private INavigationService _navigation = null!;
    private SearchCriteriaStore _criteria = null!;
    private ILocationService _location = null!;
    private MemoryPreferences _preferences = null!;
    private List<AreaSearchRequest> _requests = null!;
    private Func<AreaSearchRequest, Task<AreaSearchResultDto>> _answer = null!;
    private MapPageModel _model = null!;
    private IDirectionsGateway _directions = null!;
    private IShareService _share = null!;
    private ISessionStore _sessionStore = null!;
    private IHouseRulesAcknowledgement _houseRulesAcknowledgement = null!;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
        _rooms = Substitute.For<IRoomGateway>();
        _campus = Substitute.For<ICampusSelectionService>();
        _session = Substitute.For<IAppSession>();
        _navigation = Substitute.For<INavigationService>();
        _criteria = new SearchCriteriaStore();
        _requests = [];
        _answer = _ => Task.FromResult(Result(7));

        Select(Ictu);
        _criteria.SetCampus("ICTU", "ICTU");
        _campus.GetCampusesAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<CampusDto>>([Ictu, Tnut]));
        _session.CurrentRole.Returns("Student");
        _rooms.SearchRoomsInAreaAsync(Arg.Any<AreaSearchRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var request = call.Arg<AreaSearchRequest>();
                _requests.Add(request);
                return _answer(request);
            });
        _location = Substitute.For<ILocationService>();
        _location.GetCurrentAsync(Arg.Any<CancellationToken>()).Returns(new LocationReading(null));
        // By default the user chose "Not now" earlier, so the map opens at the campus without asking.
        _preferences = new MemoryPreferences();
        _preferences.SetString("map.locationExplained", "1");
        _directions = Substitute.For<IDirectionsGateway>();
        _directions.GetRoomDirectionsAsync(Arg.Any<string>(), Arg.Any<DirectionsRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var req = call.Arg<DirectionsRequest>();
                return Task.FromResult(new DirectionsDto(req.Mode, false, 200, 300, 60, [], []));
            });
        _share = Substitute.For<IShareService>();
        _sessionStore = Substitute.For<ISessionStore>();
        _houseRulesAcknowledgement = Substitute.For<IHouseRulesAcknowledgement>();
        _houseRulesAcknowledgement.HasSeen(Arg.Any<string>()).Returns(true);
        _roomDetails = Substitute.For<IRoomDetailGateway>();
        _roomDetails.GetRoomDetailAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(call => _rooms.GetRoomDetailAsync(
                call.ArgAt<string>(0), call.ArgAt<string?>(1), call.ArgAt<CancellationToken>(2)));
        _roomDetails.GetSimilarRoomsAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(call => _rooms.GetSimilarRoomsAsync(
                call.ArgAt<string>(0), call.ArgAt<string?>(1), call.ArgAt<CancellationToken>(2)));
        _travelTimes = Substitute.For<IRoomTravelTimesGateway>();
        _travelTimes.GetRoomTravelTimesAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(call => _rooms.GetRoomTravelTimesAsync(
                call.ArgAt<string>(0), call.ArgAt<string?>(1), call.ArgAt<CancellationToken>(2)));
        _model = CreateModel();
    }

    [TearDown]
    public void TearDown() => LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));

    // ----------------------------------------------------------------- guests (BR-AUTH-07)

    [Test]
    public async Task Guest_SeesThePromptAndNothingIsSearched()
    {
        _session.CurrentRole.Returns((string?)null);

        await _model.InitializeAsync();
        await _model.ViewportChangedCommand.ExecuteAsync(Screen(Ictu));
        await _model.SelectRadiusCommand.ExecuteAsync(_model.RadiusChips[1]);
        _model.StartDrawingCommand.Execute(null);
        await _model.TapMapCommand.ExecuteAsync(Tap(21.58, 105.80));

        Assert.Multiple(() =>
        {
            Assert.That(_model.IsGuest, Is.True);
            Assert.That(_model.IsDrawing, Is.False);
            Assert.That(_model.ShowLocationPrompt, Is.False);
            Assert.That(_requests, Is.Empty);
        });
        await _location.DidNotReceive().IsGrantedAsync();
        await _location.DidNotReceive().RequestAsync();
    }

    [Test]
    public async Task Guest_ButtonsGoToSignInRegisterAndTheList()
    {
        _session.CurrentRole.Returns((string?)null);
        await _model.InitializeAsync();

        await _model.SignInCommand.ExecuteAsync(null);
        await _model.CreateAccountCommand.ExecuteAsync(null);
        await _model.BackToListCommand.ExecuteAsync(null);

        await _navigation.Received(1).RequireSignInAsync("//map");
        await _navigation.Received(1).GoToAsync(AppRoutes.RoleSelection, Arg.Any<IDictionary<string, object>?>());
        await _navigation.Received(1).GoToTabAsync(AppRoutes.Explore);
    }

    [Test]
    public async Task SigningInThenReturning_LoadsTheMap()
    {
        _session.CurrentRole.Returns((string?)null);
        await _model.InitializeAsync();

        _session.CurrentRole.Returns("Student");
        await _model.InitializeAsync();
        await _model.ViewportChangedCommand.ExecuteAsync(Screen(Ictu));

        Assert.Multiple(() =>
        {
            Assert.That(_model.IsGuest, Is.False);
            Assert.That(_requests, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task SigningOut_ClearsTheResultsAndShowsThePrompt()
    {
        await OpenAsync();

        _session.CurrentRole.Returns((string?)null);
        await _model.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_model.IsGuest, Is.True);
            Assert.That(_model.ShowResultChip, Is.False);
            Assert.That(_model.Scene.AreaPoints, Is.Empty);
        });
    }

    [Test]
    public async Task AnotherSignIn_ForgetsThePreviousVisitorsMap()
    {
        await OpenAsync();
        await DrawTriangleAsync();
        await _model.ShowRoomsCommand.ExecuteAsync(null);

        _session.RoleChanged += Raise.Event();
        await _model.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_model.Scene.AreaPoints, Is.Empty);
            Assert.That(_model.Mode, Is.EqualTo(MapMode.Browse));
            Assert.That(_model.ShowAreaCard, Is.False);
        });
    }

    // ----------------------------------------------------------------- leaving and returning

    [Test]
    public async Task LeavingThePage_KeepsTheViewForTheNextVisit()
    {
        await OpenAsync();
        await _model.ViewportChangedCommand.ExecuteAsync(Screen(21.60, 105.83));
        var before = _model.Camera!.Version;

        _model.RememberView();

        Assert.Multiple(() =>
        {
            Assert.That(_model.Camera!.Version, Is.GreaterThan(before));
            Assert.That(_model.Camera.Center.Latitude, Is.EqualTo(21.60).Within(1e-9));
            // The screen is 0.014 degrees of longitude wide, about 1.45 km at this latitude.
            Assert.That(_model.Camera.WidthMeters, Is.EqualTo(1450).Within(20));
        });
    }

    [Test]
    public async Task LeavingWhileTheMapIsStillMoving_KeepsTheDestination()
    {
        await _model.InitializeAsync();
        await _model.ViewportChangedCommand.ExecuteAsync(Screen(21.02, 105.83));
        var destination = _model.Camera;

        _model.RememberView();

        Assert.That(_model.Camera, Is.SameAs(destination));
    }

    // ----------------------------------------------------------------- location (BR-LOC-01, -02)

    [Test]
    public async Task FirstOpen_ExplainsBeforeAsking()
    {
        _preferences.Remove("map.locationExplained");

        await _model.InitializeAsync();
        await _model.ViewportChangedCommand.ExecuteAsync(Screen(Ictu));

        Assert.Multiple(() =>
        {
            Assert.That(_model.ShowLocationPrompt, Is.True);
            Assert.That(_requests, Is.Empty);
        });
        await _location.DidNotReceive().RequestAsync();
    }

    [Test]
    public async Task Allow_AsksTheSystemAndStartsAtTheUser()
    {
        _preferences.Remove("map.locationExplained");
        await _model.InitializeAsync();
        var here = new GeoPoint(21.5700, 105.8100);
        _location.RequestAsync().Returns(_ =>
        {
            Grant(here);
            return Task.FromResult(true);
        });

        await _model.AllowLocationCommand.ExecuteAsync(null);
        await _model.ViewportChangedCommand.ExecuteAsync(Screen(here.Latitude, here.Longitude));

        Assert.Multiple(() =>
        {
            Assert.That(_model.ShowLocationPrompt, Is.False);
            Assert.That(_model.Camera!.Center, Is.EqualTo(here));
            Assert.That(_model.Scene.UserPosition, Is.EqualTo(here));
            Assert.That(_requests, Has.Count.EqualTo(1));
            Assert.That(_model.ShowLocationOff, Is.False);
        });
        await _location.Received(1).RequestAsync();
        await _location.Received(1).StartWatchingAsync();
    }

    [Test]
    public async Task Allow_Refused_StartsAtTheCampusAndSaysSo()
    {
        _preferences.Remove("map.locationExplained");
        await _model.InitializeAsync();
        _location.RequestAsync().Returns(false);

        await _model.AllowLocationCommand.ExecuteAsync(null);
        await _model.ViewportChangedCommand.ExecuteAsync(Screen(Ictu));

        Assert.Multiple(() =>
        {
            Assert.That(_model.Camera!.Center, Is.EqualTo(new GeoPoint(Ictu.Latitude, Ictu.Longitude)));
            Assert.That(_model.ShowLocationOff, Is.True);
            Assert.That(_model.LocationOffText, Is.EqualTo("Location is off. Showing rooms around ICTU."));
            Assert.That(_requests, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task NotNow_StartsAtTheCampusAndIsNotAskedAgain()
    {
        _preferences.Remove("map.locationExplained");
        await _model.InitializeAsync();

        await _model.SkipLocationCommand.ExecuteAsync(null);
        await _model.ViewportChangedCommand.ExecuteAsync(Screen(Ictu));
        var next = CreateModel();
        await next.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_requests, Has.Count.EqualTo(1));
            Assert.That(_model.ShowLocationOff, Is.False);
            Assert.That(next.ShowLocationPrompt, Is.False);
        });
        await _location.DidNotReceive().RequestAsync();
    }

    [Test]
    public async Task AlreadyAllowed_StartsAtTheUserWithoutAsking()
    {
        _preferences.Remove("map.locationExplained");
        var here = new GeoPoint(21.5900, 105.8000);
        Grant(here);

        await _model.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_model.ShowLocationPrompt, Is.False);
            Assert.That(_model.Camera!.Center, Is.EqualTo(here));
        });
        await _location.DidNotReceive().RequestAsync();
    }

    [Test]
    public async Task NoRoomsAroundTheUser_OffersTheCampus()
    {
        var hanoi = new GeoPoint(21.0285, 105.8542);
        Grant(hanoi);
        _answer = _ => Task.FromResult(Result(0));
        await _model.InitializeAsync();

        await _model.ViewportChangedCommand.ExecuteAsync(Screen(hanoi.Latitude, hanoi.Longitude));

        Assert.Multiple(() =>
        {
            Assert.That(_model.ShowNoRoomsNearby, Is.True);
            Assert.That(_model.ShowEmptyResult, Is.False, "one message, not two");
            Assert.That(_model.NoRoomsNearbyText, Does.StartWith("You are about 62 km from ICTU."));
            Assert.That(_model.ShowCampusRoomsText, Is.EqualTo("Show rooms around ICTU"));
        });

        _answer = _ => Task.FromResult(Result(7));
        _model.ShowCampusRoomsCommand.Execute(null);
        await _model.ViewportChangedCommand.ExecuteAsync(Screen(Ictu));

        Assert.Multiple(() =>
        {
            Assert.That(_model.ShowNoRoomsNearby, Is.False);
            Assert.That(_model.ResultText, Is.EqualTo("7 rooms on the map"));
            Assert.That(_requests.Last().Polygon[0].Latitude, Is.EqualTo(Ictu.Latitude - 0.01).Within(1e-9));
        });
    }

    [Test]
    public async Task NoRoomsAtTheCampus_IsAnOrdinaryEmptyState()
    {
        _answer = _ => Task.FromResult(Result(0));

        await OpenAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_model.ShowNoRoomsNearby, Is.False);
            Assert.That(_model.ShowEmptyResult, Is.True);
        });
    }

    [Test]
    public async Task NoRoomsWithTheCampusOnScreen_DoesNotOfferToGoThere()
    {
        var nearby = new GeoPoint(Ictu.Latitude + 0.003, Ictu.Longitude);
        Grant(nearby);
        _answer = _ => Task.FromResult(Result(0));
        await _model.InitializeAsync();

        await _model.ViewportChangedCommand.ExecuteAsync(Screen(nearby.Latitude, nearby.Longitude));

        Assert.Multiple(() =>
        {
            Assert.That(_model.ShowNoRoomsNearby, Is.False);
            Assert.That(_model.ShowEmptyResult, Is.True);
        });
    }

    [Test]
    public async Task LeavingThePageWhileThePositionIsRead_DoesNotStartWatching()
    {
        var position = new TaskCompletionSource<LocationReading>();
        _location.IsGrantedAsync().Returns(true);
        _location.GetCurrentAsync(Arg.Any<CancellationToken>()).Returns(position.Task);
        var opening = _model.InitializeAsync();

        _model.StopLocationUpdates();
        position.SetResult(new LocationReading(new GeoPoint(21.5900, 105.8000)));
        await opening;

        await _location.DidNotReceive().StartWatchingAsync();
    }

    [TestCase(false, false, false, false, TestName = "NeedsSettings_FirstRequestDismissed_No")]
    [TestCase(true, true, false, false, TestName = "NeedsSettings_SecondRefusalInTheDialog_No")]
    [TestCase(true, false, true, false, TestName = "NeedsSettings_RefusedAfterOnlyThisTime_No")]
    [TestCase(true, false, false, true, TestName = "NeedsSettings_NoDialogShown_Yes")]
    public void NeedsSettings_FollowsThePermissionState(
        bool askedBefore, bool rationaleBefore, bool rationaleAfter, bool expected)
    {
        Assert.That(
            LocationPermissionFlow.NeedsSettings(askedBefore, rationaleBefore, rationaleAfter),
            Is.EqualTo(expected));
    }

    [Test]
    public async Task Locate_Allowed_CentresOnTheUser()
    {
        await OpenAsync();
        var here = new GeoPoint(21.5600, 105.8200);
        Grant(here);

        await _model.LocateCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.Camera!.Center, Is.EqualTo(here));
            Assert.That(_model.Scene.UserPosition, Is.EqualTo(here));
        });
    }

    [Test]
    public async Task Locate_NeverAsked_AsksTheSystem()
    {
        await OpenAsync();
        _location.RequestAsync().Returns(false);

        await _model.LocateCommand.ExecuteAsync(null);

        await _location.Received(1).RequestAsync();
        _location.DidNotReceive().OpenSettings(Arg.Any<bool>());
        Assert.That(_model.ShowLocationOff, Is.True);
    }

    [Test]
    public async Task Locate_RefusedForGood_OpensTheAppSettings()
    {
        await OpenAsync();
        _preferences.SetString("map.locationAsked", "1");
        _location.RequestAsync().Returns(false);

        await _model.LocateCommand.ExecuteAsync(null);

        _location.Received(1).OpenSettings(false);
    }

    [Test]
    public async Task Locate_AfterOnlyThisTimeRanOut_AsksAgainInsteadOfOpeningSettings()
    {
        await OpenAsync();
        _preferences.SetString("map.locationAsked", "1");
        var here = new GeoPoint(21.5600, 105.8200);
        _location.RequestAsync().Returns(_ =>
        {
            Grant(here);
            return Task.FromResult(true);
        });

        await _model.LocateCommand.ExecuteAsync(null);

        Assert.That(_model.Camera!.Center, Is.EqualTo(here));
        _location.DidNotReceive().OpenSettings(Arg.Any<bool>());
    }

    [Test]
    public async Task DeviceLocationOff_ShowsTheBannerAndOpensDeviceSettings()
    {
        _location.IsGrantedAsync().Returns(true);
        _location.GetCurrentAsync(Arg.Any<CancellationToken>()).Returns(new LocationReading(null, ServicesOff: true));
        await OpenAsync();
        Assert.That(_model.ShowLocationOff, Is.True);

        await _model.TurnOnLocationCommand.ExecuteAsync(null);

        _location.Received(1).OpenSettings(true);
    }

    [Test]
    public async Task Watching_MovesTheDotUntilThePageIsLeft()
    {
        Grant(new GeoPoint(21.5900, 105.8000));
        await OpenAsync();
        var next = new GeoPoint(21.5910, 105.8010);

        _location.PositionChanged += Raise.Event<EventHandler<GeoPoint>>(_location, next);
        Assert.That(_model.Scene.UserPosition, Is.EqualTo(next));

        _model.StopLocationUpdates();
        _location.PositionChanged += Raise.Event<EventHandler<GeoPoint>>(_location, new GeoPoint(21.6, 105.9));

        Assert.That(_model.Scene.UserPosition, Is.EqualTo(next));
        _location.Received().StopWatching();
    }

    [Test]
    public async Task ReturningAfterPermissionWasTakenAway_RemovesTheDot()
    {
        Grant(new GeoPoint(21.5900, 105.8000));
        await OpenAsync();
        _location.IsGrantedAsync().Returns(false);

        await _model.InitializeAsync();

        Assert.That(_model.Scene.UserPosition, Is.Null);
    }

    [Test]
    public async Task SlowPosition_DoesNotOverrideWhatTheUserStartedDoing()
    {
        var position = new TaskCompletionSource<LocationReading>();
        _location.IsGrantedAsync().Returns(true);
        _location.GetCurrentAsync(Arg.Any<CancellationToken>()).Returns(position.Task);
        var opening = _model.InitializeAsync();
        await _model.SelectRadiusCommand.ExecuteAsync(_model.RadiusChips[1]);

        position.SetResult(new LocationReading(new GeoPoint(21.0285, 105.8542)));
        await opening;

        Assert.Multiple(() =>
        {
            Assert.That(_model.Camera!.Center, Is.EqualTo(new GeoPoint(Ictu.Latitude, Ictu.Longitude)));
            Assert.That(_model.Mode, Is.EqualTo(MapMode.Radius));
            Assert.That(_requests, Has.Count.EqualTo(1));
        });
    }

    // ----------------------------------------------------------------- opening and the visible area

    [Test]
    public async Task Open_CentresOnTheCampusAndSearchesWhatIsOnScreen()
    {
        await _model.InitializeAsync();
        Assert.That(_requests, Is.Empty, "waits for the map to report the screen");

        await _model.ViewportChangedCommand.ExecuteAsync(Screen(Ictu));

        Assert.Multiple(() =>
        {
            Assert.That(_model.Camera!.Center, Is.EqualTo(new GeoPoint(Ictu.Latitude, Ictu.Longitude)));
            Assert.That(_model.Scene.Campus!.Label, Is.EqualTo("ICTU"));
            Assert.That(_requests.Single().CampusId, Is.EqualTo("ICTU"));
            Assert.That(_requests.Single().Polygon, Has.Count.EqualTo(4));
            Assert.That(_model.ResultText, Is.EqualTo("7 rooms on the map"));
            Assert.That(_model.ShowResultChip, Is.True);
        });
    }

    [Test]
    public async Task Open_IgnoresAScreenThatIsNotYetAtTheCampus()
    {
        await _model.InitializeAsync();

        // The map reports the whole world, then another town, before the camera arrives.
        await _model.ViewportChangedCommand.ExecuteAsync(new MapViewport(new(-60, -170), new(60, 170)));
        await _model.ViewportChangedCommand.ExecuteAsync(Screen(21.02, 105.83));

        Assert.That(_requests, Is.Empty);
    }

    // The camera can jump while the user is dragging, so the first report may be somewhere else.

    [Test]
    public async Task MovingTheMapBeforeTheCameraArrives_OffersToSearchThere()
    {
        await _model.InitializeAsync();

        await _model.ViewportChangedCommand.ExecuteAsync(Screen(21.62, 105.84));

        Assert.Multiple(() =>
        {
            Assert.That(_requests, Is.Empty);
            Assert.That(_model.ShowSearchThisArea, Is.True);
            Assert.That(_model.CanSearchThisArea, Is.True);
        });

        await _model.SearchThisAreaCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_requests.Single().Polygon[0].Latitude, Is.EqualTo(21.61).Within(1e-9));
            Assert.That(_model.ShowSearchThisArea, Is.False);
        });

        // The user chose this view: passing over the old destination starts nothing by itself.
        await _model.ViewportChangedCommand.ExecuteAsync(Screen(Ictu));

        Assert.Multiple(() =>
        {
            Assert.That(_requests, Has.Count.EqualTo(1));
            Assert.That(_model.ShowSearchThisArea, Is.True);
        });
    }

    [TestCase(21.59, 105.81)]
    [TestCase(21.90, 106.20)]
    public async Task ZoomingOutBeforeTheCameraArrives_SaysToZoomIn(double latitude, double longitude)
    {
        await _model.InitializeAsync();

        await _model.ViewportChangedCommand.ExecuteAsync(new MapViewport(
            new(latitude - 0.09, longitude - 0.07), new(latitude + 0.09, longitude + 0.07)));

        Assert.Multiple(() =>
        {
            Assert.That(_requests, Is.Empty);
            Assert.That(_model.ShowSearchThisArea, Is.True);
            Assert.That(_model.CanSearchThisArea, Is.False);
            Assert.That(_model.SearchThisAreaText, Is.EqualTo("Zoom in to search"));
        });
    }

    [Test]
    public async Task TheCameraArrivingAfterAnotherReport_SearchesAndRemovesTheOffer()
    {
        await _model.InitializeAsync();
        await _model.ViewportChangedCommand.ExecuteAsync(Screen(21.02, 105.83));

        await _model.ViewportChangedCommand.ExecuteAsync(Screen(Ictu));

        Assert.Multiple(() =>
        {
            Assert.That(_requests, Has.Count.EqualTo(1));
            Assert.That(_model.ShowSearchThisArea, Is.False);
        });
    }

    [Test]
    public async Task ReturningToThePage_DoesNotSearchAgain()
    {
        await OpenAsync();

        await _model.InitializeAsync();
        await _model.ViewportChangedCommand.ExecuteAsync(Screen(Ictu));

        Assert.That(_requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task CampusListUnavailable_StartsAtTheDefaultCampus()
    {
        _campus.SelectedCampus.Returns((CampusDto?)null);
        _campus.GetCampusesAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns<Task<IReadOnlyList<CampusDto>>>(_ => throw Offline());

        await _model.InitializeAsync();

        Assert.That(_model.Camera!.Center, Is.EqualTo(new GeoPoint(21.5851, 105.8066)));
    }

    [Test]
    public async Task MovingTheMap_OffersToSearchThisArea()
    {
        await OpenAsync();

        await _model.ViewportChangedCommand.ExecuteAsync(Screen(21.60, 105.83));

        Assert.Multiple(() =>
        {
            Assert.That(_model.ShowSearchThisArea, Is.True);
            Assert.That(_model.CanSearchThisArea, Is.True);
            Assert.That(_requests, Has.Count.EqualTo(1), "nothing is searched until the user asks");
        });

        await _model.SearchThisAreaCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_requests, Has.Count.EqualTo(2));
            Assert.That(_requests[1].Polygon[0].Latitude, Is.EqualTo(21.59).Within(1e-9));
            Assert.That(_model.ShowSearchThisArea, Is.False);
        });
    }

    [Test]
    public async Task ZoomedFarOut_SearchThisAreaIsDisabled()
    {
        await OpenAsync();

        await _model.ViewportChangedCommand.ExecuteAsync(new MapViewport(new(21.0, 105.0), new(22.0, 106.5)));
        await _model.SearchThisAreaCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.ShowSearchThisArea, Is.True);
            Assert.That(_model.CanSearchThisArea, Is.False);
            Assert.That(_model.SearchThisAreaText, Is.EqualTo("Zoom in to search"));
            Assert.That(_requests, Has.Count.EqualTo(1));
        });
    }

    // ----------------------------------------------------------------- quick radius (BR-SRCH-09)

    [Test]
    public async Task Radius_SearchesACircleAroundTheCampus()
    {
        await OpenAsync();
        _answer = _ => Task.FromResult(Result(3));

        await _model.SelectRadiusCommand.ExecuteAsync(_model.RadiusChips[1]);

        var polygon = _requests.Last().Polygon;
        Assert.Multiple(() =>
        {
            Assert.That(polygon, Has.Count.EqualTo(20));
            Assert.That(
                polygon.Select(p => MapGeometry.DistanceMeters(
                    new GeoPoint(Ictu.Latitude, Ictu.Longitude), new GeoPoint(p.Latitude, p.Longitude))),
                Is.All.EqualTo(500.0).Within(1.0).Percent);
            Assert.That(_model.RadiusChips[1].IsSelected, Is.True);
            Assert.That(_model.ResultText, Is.EqualTo("3 rooms within 500 m"));
            Assert.That(_model.ResultSubtitle, Is.EqualTo("Measured from ICTU, your campus"));
            Assert.That(_model.ShowAreaCard, Is.True);
            Assert.That(_model.Scene.IsAreaClosed, Is.True);
        });
    }

    [Test]
    public async Task Radius_ChosenAgain_GoesBackToTheScreen()
    {
        await OpenAsync();
        await _model.SelectRadiusCommand.ExecuteAsync(_model.RadiusChips[1]);

        await _model.SelectRadiusCommand.ExecuteAsync(_model.RadiusChips[1]);

        Assert.Multiple(() =>
        {
            Assert.That(_model.RadiusChips.Any(chip => chip.IsSelected), Is.False);
            Assert.That(_model.Scene.AreaPoints, Is.Empty);
            Assert.That(_requests.Last().Polygon, Has.Count.EqualTo(4));
            Assert.That(_model.IsBrowsing, Is.True);
        });
    }

    [Test]
    public async Task ChangingCampus_RedrawsTheRadiusAroundItWithOneSearch()
    {
        await OpenAsync();
        await _model.SelectRadiusCommand.ExecuteAsync(_model.RadiusChips[0]);
        var before = _requests.Count;

        Select(Tnut);
        _criteria.SetCampus("TNUT", "TNUT");

        Assert.Multiple(() =>
        {
            Assert.That(_requests, Has.Count.EqualTo(before + 1));
            Assert.That(_requests.Last().CampusId, Is.EqualTo("TNUT"));
            Assert.That(_requests.Last().Polygon[0].Latitude, Is.EqualTo(Tnut.Latitude).Within(1e-6));
            Assert.That(_model.Scene.Campus!.Label, Is.EqualTo("TNUT"));
            Assert.That(_model.Camera!.Center.Latitude, Is.EqualTo(Tnut.Latitude));
            Assert.That(_model.CampusName, Is.EqualTo("TNUT"));
        });
    }

    [Test]
    public async Task ChangingCampus_WhileBrowsing_MovesThereAndSearchesTheScreen()
    {
        await OpenAsync();

        Select(Tnut);
        _criteria.SetCampus("TNUT", "TNUT");
        await _model.ViewportChangedCommand.ExecuteAsync(Screen(Tnut));

        Assert.Multiple(() =>
        {
            Assert.That(_requests, Has.Count.EqualTo(2));
            Assert.That(_requests[1].CampusId, Is.EqualTo("TNUT"));
        });
    }

    [Test]
    public async Task ChangingCampus_WithDrawnArea_ClearsAreaMovesToCampusAndSearches()
    {
        await OpenAsync();
        await DrawTriangleAsync();
        await _model.ShowRoomsCommand.ExecuteAsync(null);
        var before = _requests.Count;

        Select(Tnut);
        _criteria.SetCampus("TNUT", "TNUT");
        await _model.ViewportChangedCommand.ExecuteAsync(Screen(Tnut));

        Assert.Multiple(() =>
        {
            Assert.That(_model.Mode, Is.EqualTo(MapMode.Browse));
            Assert.That(_model.Scene.AreaPoints, Is.Empty);
            Assert.That(_model.Scene.IsAreaClosed, Is.False);
            Assert.That(_model.ShowAreaCard, Is.False);
            Assert.That(_model.Camera!.Center.Latitude, Is.EqualTo(Tnut.Latitude));
            Assert.That(_model.Scene.Campus!.Label, Is.EqualTo("TNUT"));
            Assert.That(_requests, Has.Count.EqualTo(before + 1));
            Assert.That(_requests.Last().CampusId, Is.EqualTo("TNUT"));
            Assert.That(_requests.Last().Polygon[0].Latitude, Is.LessThan(Tnut.Latitude));
        });
    }

    [Test]
    public async Task ChangingCampus_WhileDrawing_KeepsVerticesAndCamera()
    {
        await OpenAsync();
        await DrawTriangleAsync();
        var cameraBefore = _model.Camera;
        var requestsBefore = _requests.Count;

        Select(Tnut);
        _criteria.SetCampus("TNUT", "TNUT");

        Assert.Multiple(() =>
        {
            Assert.That(_model.Mode, Is.EqualTo(MapMode.Drawing));
            Assert.That(_model.Scene.AreaPoints, Has.Count.EqualTo(3));
            Assert.That(_model.Camera, Is.EqualTo(cameraBefore));
            Assert.That(_model.Scene.Campus!.Label, Is.EqualTo("TNUT"));
            Assert.That(_requests.Count, Is.GreaterThanOrEqualTo(requestsBefore));
        });
    }

    // ----------------------------------------------------------------- filters (US05 AC2)

    [Test]
    public async Task ChangingFilters_SearchesTheSameAreaAgain()
    {
        await OpenAsync();
        await _model.SelectRadiusCommand.ExecuteAsync(_model.RadiusChips[2]);
        var area = _requests.Last().Polygon;
        var before = _requests.Count;

        _criteria.Apply(_criteria.Current with { MaxRentVnd = 2_000_000, Sort = "price_asc" });

        Assert.Multiple(() =>
        {
            Assert.That(_requests, Has.Count.EqualTo(before + 1));
            Assert.That(_requests.Last().MaxRentVnd, Is.EqualTo(2_000_000));
            Assert.That(_requests.Last().Sort, Is.EqualTo("price_asc"));
            Assert.That(_requests.Last().Polygon, Is.EqualTo(area));
            Assert.That(_model.ActiveFilterCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task FiltersAndCampusOpenTheirScreens()
    {
        await OpenAsync();

        await _model.OpenFiltersCommand.ExecuteAsync(null);
        await _model.OpenCampusCommand.ExecuteAsync(null);

        await _navigation.Received(1).GoToAsync(AppRoutes.SearchFilters, Arg.Any<IDictionary<string, object>?>());
        await _navigation.Received(1).GoToAsync(AppRoutes.AccountCampus, Arg.Any<IDictionary<string, object>?>());
    }

    // ----------------------------------------------------------------- drawing (US05 AC1, BR-SRCH-07)

    [Test]
    public async Task Drawing_CountsRoomsOnceTheShapeIsValid()
    {
        await OpenAsync();
        var before = _requests.Count;
        _answer = _ => Task.FromResult(Result(2));

        _model.StartDrawingCommand.Execute(null);
        await _model.TapMapCommand.ExecuteAsync(Tap(21.580, 105.800));
        await _model.TapMapCommand.ExecuteAsync(Tap(21.580, 105.810));
        Assert.Multiple(() =>
        {
            Assert.That(_requests, Has.Count.EqualTo(before), "two points are not an area");
            Assert.That(_model.DrawStatusText, Is.EqualTo("2 of 20 points"));
            Assert.That(_model.CanShowRooms, Is.False);
            Assert.That(_model.DrawErrorText, Is.Empty);
        });

        await _model.TapMapCommand.ExecuteAsync(Tap(21.590, 105.810));

        Assert.Multiple(() =>
        {
            Assert.That(_requests, Has.Count.EqualTo(before + 1));
            Assert.That(_requests.Last().Polygon, Has.Count.EqualTo(3));
            Assert.That(_model.DrawStatusText, Is.EqualTo("3 of 20 points · 2 rooms inside"));
            Assert.That(_model.CanShowRooms, Is.True);
            Assert.That(_model.Scene.ShowAreaPoints, Is.True);
        });
    }

    [Test]
    public async Task Drawing_CrossingEdges_ExplainsAndDoesNotSearch()
    {
        await OpenAsync();
        _model.StartDrawingCommand.Execute(null);
        await _model.TapMapCommand.ExecuteAsync(Tap(21.580, 105.800));
        await _model.TapMapCommand.ExecuteAsync(Tap(21.590, 105.810));
        await _model.TapMapCommand.ExecuteAsync(Tap(21.580, 105.810));
        var before = _requests.Count;

        await _model.TapMapCommand.ExecuteAsync(Tap(21.590, 105.800));
        await _model.ShowRoomsCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_requests, Has.Count.EqualTo(before));
            Assert.That(_model.DrawErrorText, Is.EqualTo("Edges can't cross. Move a point or undo."));
            Assert.That(_model.HasDrawError, Is.True);
            Assert.That(_model.CanShowRooms, Is.False);
            Assert.That(_model.Scene.IsAreaInvalid, Is.True);
            Assert.That(_model.IsDrawing, Is.True);
        });
    }

    [Test]
    public async Task Drawing_TapTheFirstPoint_SearchesTheArea()
    {
        await OpenAsync();
        await DrawTriangleAsync();
        _answer = _ => Task.FromResult(Result(1));

        await _model.TapMapCommand.ExecuteAsync(Tap(21.580, 105.800));

        Assert.Multiple(() =>
        {
            Assert.That(_model.IsDrawing, Is.False);
            Assert.That(_model.ShowAreaCard, Is.True);
            Assert.That(_model.ResultText, Is.EqualTo("1 room in this area"));
            Assert.That(_model.Scene.ShowAreaPoints, Is.False);
            Assert.That(_requests.Last().Polygon, Has.Count.EqualTo(3));
        });
    }

    [Test]
    public async Task Drawing_ShowRooms_SearchesTheArea()
    {
        await OpenAsync();
        await DrawTriangleAsync();

        await _model.ShowRoomsCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.IsDrawing, Is.False);
            Assert.That(_model.ResultText, Is.EqualTo("7 rooms in this area"));
            Assert.That(_model.ResultSubtitle, Is.EqualTo("Inside the area you drew · drag a point to edit"));
        });
    }

    [Test]
    public async Task Drawing_UndoAndClear_UpdateTheShape()
    {
        await OpenAsync();
        await DrawTriangleAsync();

        await _model.UndoPointCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(_model.Scene.AreaPoints, Has.Count.EqualTo(2));
            Assert.That(_model.CanShowRooms, Is.False);
            Assert.That(_model.CanUndo, Is.True);
        });

        await _model.ClearDrawingCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(_model.Scene.AreaPoints, Is.Empty);
            Assert.That(_model.CanUndo, Is.False);
            Assert.That(_model.IsDrawing, Is.True);
        });
    }

    [Test]
    public async Task Drawing_Cancel_ReturnsToTheScreenResults()
    {
        await OpenAsync();
        await DrawTriangleAsync();

        await _model.CancelDrawingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.IsBrowsing, Is.True);
            Assert.That(_model.Scene.AreaPoints, Is.Empty);
            Assert.That(_requests.Last().Polygon, Has.Count.EqualTo(4));
        });
    }

    [Test]
    public async Task ClearArea_AfterDrawing_ReturnsToTheScreenResults()
    {
        await OpenAsync();
        await DrawTriangleAsync();
        await _model.ShowRoomsCommand.ExecuteAsync(null);

        await _model.ClearAreaCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.IsBrowsing, Is.True);
            Assert.That(_model.Scene.AreaPoints, Is.Empty);
            Assert.That(_model.ResultText, Is.EqualTo("7 rooms on the map"));
        });
    }

    // UC-06 A1 with BR-SRCH-10: the view left behind is larger than 100 km².

    [Test]
    public async Task ClearAreaWhileZoomedOut_SaysToZoomInAndSearchesTheFirstViewThatCanBe()
    {
        await ClearTriangleWhileZoomedOutAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_model.ShowSearchThisArea, Is.True);
            Assert.That(_model.CanSearchThisArea, Is.False);
            Assert.That(_model.SearchThisAreaText, Is.EqualTo("Zoom in to search"));
        });
        var before = _requests.Count;

        // Still too large, then zoomed in away from where the map was sent last.
        await _model.ViewportChangedCommand.ExecuteAsync(ZoomedOut);
        await _model.ViewportChangedCommand.ExecuteAsync(Screen(21.62, 105.84));

        Assert.Multiple(() =>
        {
            Assert.That(_requests, Has.Count.EqualTo(before + 1));
            Assert.That(_requests[^1].Polygon, Has.Count.EqualTo(4));
            Assert.That(_requests[^1].Polygon[0].Latitude, Is.EqualTo(21.61).Within(1e-9));
            Assert.That(_model.ShowSearchThisArea, Is.False);
            Assert.That(_model.CanSearchThisArea, Is.True);
            Assert.That(_model.ResultText, Is.EqualTo("7 rooms on the map"));
        });

        // From here on the map behaves as usual: a move offers a search instead of starting one.
        await _model.ViewportChangedCommand.ExecuteAsync(Screen(21.66, 105.80));

        Assert.Multiple(() =>
        {
            Assert.That(_requests, Has.Count.EqualTo(before + 1));
            Assert.That(_model.ShowSearchThisArea, Is.True);
        });
    }

    [Test]
    public async Task ClearAreaWhileZoomedOut_ForgetsTheClearedArea()
    {
        await ClearTriangleWhileZoomedOutAsync();
        var before = _requests.Count;

        _criteria.Apply(_criteria.Current with { MaxRentVnd = 3_000_000 });
        await _model.RetrySearchCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_requests, Has.Count.EqualTo(before));
            Assert.That(_model.HasResult, Is.False);
        });

        await _model.ViewportChangedCommand.ExecuteAsync(Screen(21.62, 105.84));

        Assert.That(_requests[^1].MaxRentVnd, Is.EqualTo(3_000_000));
    }

    [Test]
    public async Task ClearAreaWhileZoomedOut_IgnoresAnAnswerStillOnItsWay()
    {
        await OpenAsync();
        var slow = new TaskCompletionSource<AreaSearchResultDto>();
        _answer = _ => slow.Task;
        var radius = _model.SelectRadiusCommand.ExecuteAsync(_model.RadiusChips[1]);
        await _model.ViewportChangedCommand.ExecuteAsync(ZoomedOut);

        await _model.ClearAreaCommand.ExecuteAsync(null);
        slow.SetResult(Result(3));
        await radius;

        Assert.Multiple(() =>
        {
            Assert.That(_model.HasResult, Is.False);
            Assert.That(_model.IsSearching, Is.False);
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ClearAreaWhileZoomedOut_ThenAnotherMode_DoesNotSearchTheViewOnZoom(bool radius)
    {
        await ClearTriangleWhileZoomedOutAsync();
        if (radius)
        {
            await _model.SelectRadiusCommand.ExecuteAsync(_model.RadiusChips[1]);
        }
        else
        {
            _model.StartDrawingCommand.Execute(null);
        }

        var before = _requests.Count;

        await _model.ViewportChangedCommand.ExecuteAsync(Screen(21.62, 105.84));

        Assert.Multiple(() =>
        {
            Assert.That(_requests, Has.Count.EqualTo(before));
            Assert.That(_model.ShowSearchThisArea, Is.False);
            Assert.That(_model.Mode, Is.EqualTo(radius ? MapMode.Radius : MapMode.Drawing));
        });
    }

    [Test]
    public async Task CancelDrawingBeforeAnySearch_OnATooLargeView_DisablesSearchThisArea()
    {
        // The first report is too large, so the pending first search never looks at it.
        await _model.InitializeAsync();
        await _model.ViewportChangedCommand.ExecuteAsync(ZoomedOut);
        _model.StartDrawingCommand.Execute(null);

        await _model.CancelDrawingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.ShowSearchThisArea, Is.True);
            Assert.That(_model.CanSearchThisArea, Is.False);
            Assert.That(_requests, Is.Empty);
        });
    }

    [Test]
    public async Task ClearAreaWhileZoomedOut_KeepsThatViewWhenThePageIsLeft()
    {
        await ClearTriangleWhileZoomedOutAsync();

        _model.RememberView();

        Assert.That(_model.Camera!.Center, Is.EqualTo(ZoomedOut.Center));
    }

    [Test]
    public async Task SlowPosition_AfterADrawingIsCancelledZoomedOut_DoesNotMoveTheMap()
    {
        var position = new TaskCompletionSource<LocationReading>();
        _location.IsGrantedAsync().Returns(true);
        _location.GetCurrentAsync(Arg.Any<CancellationToken>()).Returns(position.Task);
        var opening = _model.InitializeAsync();
        await _model.ViewportChangedCommand.ExecuteAsync(ZoomedOut);
        _model.StartDrawingCommand.Execute(null);
        await _model.CancelDrawingCommand.ExecuteAsync(null);

        position.SetResult(new LocationReading(new GeoPoint(21.0285, 105.8542)));
        await opening;

        Assert.That(_model.Camera!.Center, Is.EqualTo(new GeoPoint(Ictu.Latitude, Ictu.Longitude)));
    }

    // ----------------------------------------------------------------- results and failures

    [Test]
    public async Task NewerSearch_WinsEvenWhenTheOlderOneAnswersLast()
    {
        await OpenAsync();
        var slow = new TaskCompletionSource<AreaSearchResultDto>();
        _answer = _ => slow.Task;
        var first = _model.SelectRadiusCommand.ExecuteAsync(_model.RadiusChips[0]);
        _answer = _ => Task.FromResult(Result(4));

        await _model.SelectRadiusCommand.ExecuteAsync(_model.RadiusChips[3]);
        slow.SetResult(Result(99));
        await first;

        Assert.Multiple(() =>
        {
            Assert.That(_model.ResultText, Is.EqualTo("4 rooms within 2 km"));
            Assert.That(_model.IsSearching, Is.False);
        });
    }

    [Test]
    public async Task ANewerSearch_CancelsTheOlderRequest()
    {
        await OpenAsync();
        var tokens = new List<CancellationToken>();
        var slow = new TaskCompletionSource<AreaSearchResultDto>();
        _rooms.SearchRoomsInAreaAsync(Arg.Any<AreaSearchRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                tokens.Add(call.Arg<CancellationToken>());
                return tokens.Count == 1 ? slow.Task : Task.FromResult(Result(1));
            });

        var first = _model.SelectRadiusCommand.ExecuteAsync(_model.RadiusChips[0]);
        await _model.SelectRadiusCommand.ExecuteAsync(_model.RadiusChips[1]);
        slow.SetCanceled(tokens[0]);
        await first;

        Assert.Multiple(() =>
        {
            Assert.That(tokens[0].IsCancellationRequested, Is.True);
            Assert.That(_model.HasError, Is.False);
        });
    }

    [Test]
    public async Task MoreThanTwoHundred_ShowsTheZoomHint()
    {
        _answer = _ => Task.FromResult(new AreaSearchResultDto([], 350, true));

        await OpenAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_model.IsTruncated, Is.True);
            Assert.That(_model.ResultText, Is.EqualTo("350 rooms on the map"));
        });
    }

    [Test]
    public async Task NoRooms_ShowsTheEmptyState()
    {
        _answer = _ => Task.FromResult(Result(0));

        await OpenAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_model.IsEmptyResult, Is.True);
            Assert.That(_model.HasError, Is.False);
        });
    }

    [Test]
    public async Task EmptyArea_ShowsOneCardWithAWayOut()
    {
        await OpenAsync();
        Assert.That(_model.ShowClearInEmptyState, Is.False);
        _answer = _ => Task.FromResult(Result(0));

        await _model.SelectRadiusCommand.ExecuteAsync(_model.RadiusChips[1]);

        Assert.Multiple(() =>
        {
            Assert.That(_model.ShowEmptyResult, Is.True);
            Assert.That(_model.ShowClearInEmptyState, Is.True);
            Assert.That(_model.ShowAreaCard, Is.False);
            Assert.That(_model.ShowResultChip, Is.False);
        });
    }

    [Test]
    public async Task ServerError_ShowsTheMappedMessage()
    {
        _answer = _ => throw new ApiException(
            "bad", System.Net.HttpStatusCode.BadRequest, ProblemCodes.CampusNotFound);

        await OpenAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_model.ErrorText, Is.EqualTo("That campus could not be found."));
            Assert.That(_model.IsOffline, Is.False);
            Assert.That(_model.ShowResultChip, Is.False);
        });
    }

    [Test]
    public async Task Offline_KeepsTheDrawnAreaAndRetriesIt()
    {
        await OpenAsync();
        await DrawTriangleAsync();
        _answer = _ => throw Offline();

        await _model.ShowRoomsCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.IsOffline, Is.True);
            Assert.That(_model.ErrorText, Is.EqualTo("No internet connection."));
            Assert.That(_model.Scene.AreaPoints, Has.Count.EqualTo(3));
            Assert.That(_model.ShowAreaKept, Is.True);
        });

        _answer = _ => Task.FromResult(Result(2));
        await _model.RetrySearchCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.HasError, Is.False);
            Assert.That(_model.ResultText, Is.EqualTo("2 rooms in this area"));
            Assert.That(_requests.Last().Polygon, Has.Count.EqualTo(3));
        });
    }

    [Test]
    public async Task TimeoutNotAskedFor_IsReportedAsAnError()
    {
        _answer = _ => Task.FromException<AreaSearchResultDto>(new TaskCanceledException("timeout"));

        await OpenAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_model.HasError, Is.True);
            Assert.That(_model.IsSearching, Is.False);
        });
    }

    [Test]
    public async Task ChangingLanguage_RewritesTheTexts()
    {
        await OpenAsync();
        await _model.SelectRadiusCommand.ExecuteAsync(_model.RadiusChips[1]);

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(_model.ResultText, Is.EqualTo("7 phòng trong bán kính 500 m"));
            Assert.That(_model.ResultSubtitle, Is.EqualTo("Tính từ ICTU, trường bạn chọn"));
            Assert.That(_model.SearchThisAreaText, Is.EqualTo("Tìm trong khu vực này"));
        });
    }

    [Test]
    public async Task ContactRoomCommand_OpensSheetWhenUnseenAndExpandsWhenSeenOrLoading()
    {
        _sessionStore.HasValidTokenAsync().Returns(true);
        _houseRulesAcknowledgement.HasSeen("a").Returns(false);
        var rules = new HouseRulesDto(
            "22:00", "06:00", "23:30", GuestPolicy.DaytimeOnly, null,
            CookingPolicy.SharedKitchenOnly, true, null, false, false, null, 1, DateTime.UtcNow);
        var roomWithRules = Detail("a") with { HouseRules = rules };

        await OpenWithRoomsAsync();
        await TapPinAsync("a");

        // 1. Detail still loading -> falls back to expanding sheet
        var pendingDetail = new TaskCompletionSource<RoomDetailDto>();
        _rooms.GetRoomDetailAsync("a", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(pendingDetail.Task);
        var openTask = _model.OpenDetailsCommand.ExecuteAsync(null);
        await _model.ContactRoomCommand.ExecuteAsync(null);
        Assert.That(_model.Panel, Is.EqualTo(MapPanel.FullDetails));

        pendingDetail.SetResult(roomWithRules);
        await openTask;
        _model.HandleBack(); // FullDetails -> Details
        Assert.That(_model.Panel, Is.EqualTo(MapPanel.Details));

        // 2. Detail loaded & unseen -> opens house rules sheet and stays on Details
        await _model.ContactRoomCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(_model.Detail!.IsHouseRulesSheetOpen, Is.True);
            Assert.That(_model.Panel, Is.EqualTo(MapPanel.Details));
        });

        // 3. After closing & seen -> ContactRoomCommand expands to FullDetails without sheet
        _model.Detail!.CloseHouseRulesSheet();
        _houseRulesAcknowledgement.HasSeen("a").Returns(true);
        await _model.ContactRoomCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(_model.Detail.IsHouseRulesSheetOpen, Is.False);
            Assert.That(_model.Panel, Is.EqualTo(MapPanel.FullDetails));
        });
    }

    [Test]
    public async Task SaveArea_WithDrawnArea_StagesPolygonDraftAndNavigates()
    {
        var draftStore = new SavedSearchDraftStore();
        _model = CreateModel(draftStore);

        await OpenAsync();
        await DrawTriangleAsync();
        await _model.ShowRoomsCommand.ExecuteAsync(null);

        await _model.SaveAreaCommand.ExecuteAsync(null);

        var draft = draftStore.ConsumePendingDraft();
        Assert.Multiple(() =>
        {
            Assert.That(draft, Is.Not.Null);
            Assert.That(draft!.IsAreaSearch, Is.True);
            Assert.That(draft.Criteria.Polygon, Has.Count.EqualTo(3));
        });
        await _navigation.Received(1).GoToAsync(AppRoutes.SavedSearches, null);
    }

    [Test]
    public async Task Initialize_WithPendingSavedArea_LoadsAndSearchesPolygon()
    {
        var draftStore = new SavedSearchDraftStore();
        draftStore.SetPendingMapArea(new PendingMapAreaDraft(
            "ICTU",
            "ICTU",
            [
                new GeoPointDto(21.580, 105.800),
                new GeoPointDto(21.580, 105.810),
                new GeoPointDto(21.590, 105.810)
            ]));
        _model = CreateModel(draftStore);

        await _model.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_model.Mode, Is.EqualTo(MapMode.Area));
            Assert.That(_model.Scene.AreaPoints, Has.Count.EqualTo(3));
            Assert.That(_requests, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task HandleBack_AndCloseRoom_CloseHouseRulesSheetSafely()
    {
        _sessionStore.HasValidTokenAsync().Returns(true);
        _houseRulesAcknowledgement.HasSeen("a").Returns(false);
        var rules = new HouseRulesDto(
            "22:00", "06:00", "23:30", GuestPolicy.DaytimeOnly, null,
            CookingPolicy.SharedKitchenOnly, true, null, false, false, null, 1, DateTime.UtcNow);
        _rooms.GetRoomDetailAsync("a", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Detail("a") with { HouseRules = rules }));

        await OpenWithRoomsAsync();
        await TapPinAsync("a");
        await _model.OpenDetailsCommand.ExecuteAsync(null);
        await _model.ContactRoomCommand.ExecuteAsync(null);
        Assert.That(_model.Detail!.IsHouseRulesSheetOpen, Is.True);

        // First Back closes only the house rules sheet, leaving Details open
        bool handled = _model.HandleBack();
        Assert.Multiple(() =>
        {
            Assert.That(handled, Is.True);
            Assert.That(_model.Detail.IsHouseRulesSheetOpen, Is.False);
            Assert.That(_model.Panel, Is.EqualTo(MapPanel.Details));
        });

        // Reopen sheet, then CloseRoom drops Detail completely
        await _model.ContactRoomCommand.ExecuteAsync(null);
        Assert.That(_model.Detail.IsHouseRulesSheetOpen, Is.True);
        _model.CloseRoomCommand.Execute(null);
        Assert.Multiple(() =>
        {
            Assert.That(_model.Panel, Is.EqualTo(MapPanel.None));
            Assert.That(_model.Detail, Is.Null);
        });
    }

    [Test]
    public async Task Initialize_WithPendingSavedAreaForDifferentCampus_UsesSavedSearchCampus()
    {
        Select(Ictu);
        _campus.CachedCampuses.Returns([Ictu, Tnut]);
        var draftStore = new SavedSearchDraftStore();
        draftStore.SetPendingMapArea(new PendingMapAreaDraft(
            "TNUT",
            "TNUT",
            [
                new GeoPointDto(21.545, 105.840),
                new GeoPointDto(21.545, 105.850),
                new GeoPointDto(21.555, 105.850)
            ]));
        _model = CreateModel(draftStore);

        await _model.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_requests, Has.Count.EqualTo(1));
            Assert.That(_requests[0].CampusId, Is.EqualTo("TNUT"));
            Assert.That(_model.CampusName, Is.EqualTo("TNUT"));
            Assert.That(_model.Scene.Campus?.Label, Is.EqualTo("TNUT"));
        });
    }

    // ----------------------------------------------------------------- T00.24 M1-M7: campus of active search & null marker

    [Test]
    public async Task M1_Initialize_WhenCriteriaCampusDiffersFromSelectedCampus_FollowsCriteriaCampus()
    {
        Select(Ictu);
        _criteria.Apply(new RoomSearchCriteria { CampusId = "TNUT", CampusDisplayName = "TNUT" });

        await _model.InitializeAsync();
        await _model.ViewportChangedCommand.ExecuteAsync(Screen(Tnut));

        Assert.Multiple(() =>
        {
            Assert.That(_model.CampusName, Is.EqualTo("TNUT"));
            Assert.That(_requests.Single().CampusId, Is.EqualTo("TNUT"));
            Assert.That(_model.Scene.Campus, Is.Not.Null);
            Assert.That(_model.Scene.Campus!.Label, Is.EqualTo("TNUT"));
            Assert.That(_model.Scene.Campus.Position, Is.EqualTo(new GeoPoint(Tnut.Latitude, Tnut.Longitude)));
        });
    }

    [Test]
    public async Task M2_OnCriteriaChanged_WhenCriteriaCampusChanges_ResearchesUpdatesMarkerAndDropsSelection()
    {
        _answer = _ => Task.FromResult(Rooms(Room("a")));
        await OpenWithRoomsAsync();
        await TapPinAsync("a");
        Assert.That(_model.SelectedRoom, Is.Not.Null);

        _criteria.SetCampus("TNUT", "TNUT");
        await _model.ViewportChangedCommand.ExecuteAsync(Screen(Tnut));

        Assert.Multiple(() =>
        {
            Assert.That(_model.SelectedRoom, Is.Null);
            Assert.That(_model.Panel, Is.EqualTo(MapPanel.None));
            Assert.That(_model.CampusName, Is.EqualTo("TNUT"));
            Assert.That(_model.Scene.Campus, Is.Not.Null);
            Assert.That(_model.Scene.Campus!.Label, Is.EqualTo("TNUT"));
            Assert.That(_model.Scene.Campus.Position, Is.EqualTo(new GeoPoint(Tnut.Latitude, Tnut.Longitude)));
            Assert.That(_requests.Last().CampusId, Is.EqualTo("TNUT"));
        });
    }

    [Test]
    public async Task M3_StartDirections_WhenCriteriaCampusIsTnutAndNoUserLocation_StartsFromTnut()
    {
        Select(Ictu);
        _criteria.Apply(new RoomSearchCriteria { CampusId = "TNUT", CampusDisplayName = "TNUT" });
        _answer = _ => Task.FromResult(Rooms(Room("a", 2_000_000, Tnut.Latitude + 0.001, Tnut.Longitude + 0.001)));
        DirectionsRequest? captured = null;
        _directions.GetRoomDirectionsAsync("a", Arg.Do<DirectionsRequest>(r => captured = r), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var req = call.Arg<DirectionsRequest>();
                return Task.FromResult(new DirectionsDto(req.Mode, false, 200, 300, 60, [], []));
            });

        await _model.InitializeAsync();
        await _model.ViewportChangedCommand.ExecuteAsync(Screen(Tnut));
        await TapPinAsync("a");
        await _model.StartDirectionsCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.Directions.OriginText, Is.EqualTo("TNUT"));
            Assert.That(captured, Is.Not.Null);
            Assert.That(captured!.Origin.Latitude, Is.EqualTo(Tnut.Latitude).Within(1e-6));
            Assert.That(captured.Origin.Longitude, Is.EqualTo(Tnut.Longitude).Within(1e-6));
        });
    }

    [Test]
    public async Task M4_OpenDetails_WhenCriteriaCampusIsTnut_PassesTnutCampusId()
    {
        Select(Ictu);
        _criteria.Apply(new RoomSearchCriteria { CampusId = "TNUT", CampusDisplayName = "TNUT" });
        _answer = _ => Task.FromResult(Rooms(Room("a", 2_000_000, Tnut.Latitude + 0.001, Tnut.Longitude + 0.001)));
        _rooms.GetRoomDetailAsync("a", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Detail("a")));

        await _model.InitializeAsync();
        await _model.ViewportChangedCommand.ExecuteAsync(Screen(Tnut));
        await TapPinAsync("a");
        await _model.OpenDetailsCommand.ExecuteAsync(null);

        await _rooms.Received(1).GetRoomDetailAsync("a", "TNUT", Arg.Any<CancellationToken>());
        Assert.That(_model.Detail!.CampusId, Is.EqualTo("TNUT"));
    }

    [Test]
    public async Task M5_Initialize_WhenCriteriaCampusIdIsNull_UsesSelectedCampus()
    {
        Select(Tnut);
        _criteria.Apply(new RoomSearchCriteria { CampusId = null, CampusDisplayName = "ICTU" });

        await _model.InitializeAsync();
        await _model.ViewportChangedCommand.ExecuteAsync(Screen(Tnut));

        Assert.Multiple(() =>
        {
            Assert.That(_model.CampusName, Is.EqualTo("TNUT"));
            Assert.That(_requests.Single().CampusId, Is.EqualTo("TNUT"));
            Assert.That(_model.Scene.Campus!.Position, Is.EqualTo(new GeoPoint(Tnut.Latitude, Tnut.Longitude)));
        });
    }

    [Test]
    public async Task M6_Initialize_WhenCampusListUnavailableAndSelectedCampusNull_LeavesCampusMarkerNull()
    {
        _campus.SelectedCampus.Returns((CampusDto?)null);
        _campus.SelectedCampusId.Returns("TNUT");
        _campus.CachedCampuses.Returns((IReadOnlyList<CampusDto>?)null);
        _criteria.Apply(new RoomSearchCriteria { CampusId = "TNUT", CampusDisplayName = "TNUT" });
        _campus.GetCampusesAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns<Task<IReadOnlyList<CampusDto>>>(_ => throw Offline());

        await _model.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_model.Scene.Campus, Is.Null);
            Assert.That(_model.Camera!.Center, Is.EqualTo(new GeoPoint(21.5851, 105.8066)));
        });
    }

    [Test]
    public async Task M7_Initialize_AfterM6WhenCampusesLoadAndCriteriaChanges_PlacesTnutMarkerAtTnutCoordinates()
    {
        _campus.SelectedCampus.Returns((CampusDto?)null);
        _campus.SelectedCampusId.Returns("ICTU");
        _campus.CachedCampuses.Returns((IReadOnlyList<CampusDto>?)null);
        _criteria.Apply(new RoomSearchCriteria { CampusId = "ICTU", CampusDisplayName = "ICTU" });
        _campus.GetCampusesAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => Task.FromException<IReadOnlyList<CampusDto>>(Offline()),
                _ => Task.FromResult<IReadOnlyList<CampusDto>>([Ictu, Tnut]));

        await _model.InitializeAsync();
        Assert.That(_model.Scene.Campus, Is.Null);

        await _model.InitializeAsync();
        _criteria.SetCampus("TNUT", "TNUT");

        Assert.Multiple(() =>
        {
            Assert.That(_model.Scene.Campus, Is.Not.Null);
            Assert.That(_model.Scene.Campus!.Label, Is.EqualTo("TNUT"));
            Assert.That(_model.Scene.Campus.Position, Is.EqualTo(new GeoPoint(Tnut.Latitude, Tnut.Longitude)));
        });
    }

    // ----------------------------------------------------------------- helpers

    private MapPageModel CreateModel(ISavedSearchDraftStore? savedSearchDraftStore = null, IMapFocusStore? mapFocus = null) => new(
        _rooms, _campus, _criteria, _session, _navigation, _location, _preferences, _share,
        () => new RoomDetailPageModel(_roomDetails, _travelTimes, _sessionStore, _navigation, Substitute.For<IDeviceActions>(), _houseRulesAcknowledgement),
        _directions, Substitute.For<IScreenService>(), TimeSpan.Zero,
        savedSearchDraftStore: savedSearchDraftStore,
        mapFocus: mapFocus);

    private void Grant(GeoPoint position)
    {
        _location.IsGrantedAsync().Returns(true);
        _location.GetCurrentAsync(Arg.Any<CancellationToken>()).Returns(new LocationReading(position));
    }

    private sealed class MemoryPreferences : IPreferencesStore
    {
        private readonly Dictionary<string, string> _values = [];

        public string? GetString(string key) => _values.GetValueOrDefault(key);

        public void SetString(string key, string value) => _values[key] = value;

        public void Remove(string key) => _values.Remove(key);
    }

    private async Task OpenAsync()
    {
        await _model.InitializeAsync();
        await _model.ViewportChangedCommand.ExecuteAsync(Screen(Ictu));
    }

    private async Task DrawTriangleAsync()
    {
        _model.StartDrawingCommand.Execute(null);
        await _model.TapMapCommand.ExecuteAsync(Tap(21.580, 105.800));
        await _model.TapMapCommand.ExecuteAsync(Tap(21.580, 105.810));
        await _model.TapMapCommand.ExecuteAsync(Tap(21.590, 105.810));
    }

    // About 270 km² around ICTU: too large to search.
    private static MapViewport ZoomedOut => new(new GeoPoint(21.50, 105.74), new GeoPoint(21.67, 105.88));

    private async Task ClearTriangleWhileZoomedOutAsync()
    {
        await OpenAsync();
        await DrawTriangleAsync();
        await _model.ShowRoomsCommand.ExecuteAsync(null);
        await _model.ViewportChangedCommand.ExecuteAsync(ZoomedOut);
        await _model.ClearAreaCommand.ExecuteAsync(null);
    }

    private void Select(CampusDto campus)
    {
        _campus.SelectedCampus.Returns(campus);
        _campus.SelectedCampusId.Returns(campus.Id);
    }

    private static ApiException Offline() => new("offline", 0, ApiErrorCodes.NetworkError);

    private static MapTap Tap(double latitude, double longitude) => new(new GeoPoint(latitude, longitude), 30);

    private static MapViewport Screen(CampusDto campus) => Screen(campus.Latitude, campus.Longitude);

    private static MapViewport Screen(double latitude, double longitude) => new(
        new GeoPoint(latitude - 0.01, longitude - 0.007),
        new GeoPoint(latitude + 0.01, longitude + 0.007));

    private static AreaSearchResultDto Result(int count) => new(
        Enumerable.Range(0, count).Select(i => new RoomCardDto(
            $"room-{i}", "Room", 2_000_000, 20, RoomType.BoardingRoom, 0.5, true, ListingStatus.Available,
            null, 21.58, 105.80, null, false)).ToArray(),
        count,
        false);
}
