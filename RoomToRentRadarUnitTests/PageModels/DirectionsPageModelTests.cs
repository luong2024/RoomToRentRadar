using System.Globalization;
using System.Net;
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

/// <summary>SCR-MAP-02 / UC-18 (T05.4): directions preview, active guidance, off-route, arrival, lifecycle.</summary>
[TestFixture]
public class DirectionsPageModelTests
{
    private const double MetersPerLat = 110_574.0;
    private static readonly CampusDto Ictu = new("ICTU", "ICT University", "ICTU", 21.5851, 105.8066, true);
    private static readonly CampusDto Tnut = new("TNUT", "Industrial University", "TNUT", 21.54954, 105.84350, false);

    private IRoomGateway _rooms = null!;
    private IRoomDetailGateway _roomDetails = null!;
    private IRoomTravelTimesGateway _travelTimes = null!;
    private IDirectionsGateway _directionsGateway = null!;
    private ICampusSelectionService _campus = null!;
    private ISearchCriteriaStore _criteria = null!;
    private IAppSession _session = null!;
    private INavigationService _navigation = null!;
    private ILocationService _location = null!;
    private IScreenService _screen = null!;
    private IPreferencesStore _preferences = null!;
    private IShareService _share = null!;
    private ISessionStore _sessionStore = null!;
    private DateTimeOffset _now;
    private MapPageModel _map = null!;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
        _rooms = Substitute.For<IRoomGateway>();
        _directionsGateway = Substitute.For<IDirectionsGateway>();
        _campus = Substitute.For<ICampusSelectionService>();
        _criteria = new SearchCriteriaStore();
        _session = Substitute.For<IAppSession>();
        _navigation = Substitute.For<INavigationService>();
        _location = Substitute.For<ILocationService>();
        _screen = Substitute.For<IScreenService>();
        _preferences = new MemoryPreferences();
        _preferences.SetString("map.locationExplained", "1");
        _share = Substitute.For<IShareService>();
        _sessionStore = Substitute.For<ISessionStore>();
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
        _now = new DateTimeOffset(2026, 11, 30, 14, 28, 0, TimeSpan.FromHours(7));

        _campus.SelectedCampus.Returns(Ictu);
        _campus.SelectedCampusId.Returns(Ictu.Id);
        _criteria.SetCampus("ICTU", "ICTU");
        _campus.GetCampusesAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<CampusDto>>([Ictu, Tnut]));
        _session.CurrentRole.Returns("Student");

        _rooms.SearchRoomsInAreaAsync(Arg.Any<AreaSearchRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new AreaSearchResultDto([TargetRoom()], 1, false)));

        GrantPrecise(OffsetMeters(0, 0));

        _directionsGateway.GetRoomDirectionsAsync(
                Arg.Any<string>(), Arg.Any<DirectionsRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var req = call.Arg<DirectionsRequest>();
                return Task.FromResult(BuildRoute(req.Mode, isFallback: false));
            });

        _map = CreateMap();
    }

    [TearDown]
    public void TearDown() => LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));

    [TestCase(MapPanel.Preview)]
    [TestCase(MapPanel.Details)]
    [TestCase(MapPanel.FullDetails)]
    public async Task StartDirections_PreservesPreviousPanelAndMapOverlaysOnBack(MapPanel openingPanel)
    {
        await OpenMapWithSelectionAsync(openingPanel);
        await _map.SelectRadiusCommand.ExecuteAsync(_map.RadiusChips[0]);
        var pinsBefore = _map.Scene.Pins.Count;
        var areaBefore = _map.Scene.AreaPoints.Count;

        await _map.StartDirectionsCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_map.Directions.IsOpen, Is.True);
            Assert.That(_map.Directions.IsPreview, Is.True);
            Assert.That(_map.ShowTopRow, Is.False);
            Assert.That(_map.ShowControls, Is.False);
            Assert.That(_map.ShowTabBar, Is.False);
            Assert.That(_map.ShowPreview, Is.False);
            Assert.That(_map.ShowDetails, Is.False);
            Assert.That(_map.ShowFullDetails, Is.False);
            Assert.That(_map.Scene.Route, Is.Not.Null);
        });

        Assert.That(_map.HandleBack(), Is.True);

        Assert.Multiple(() =>
        {
            Assert.That(_map.Directions.IsOpen, Is.False);
            Assert.That(_map.Panel, Is.EqualTo(openingPanel));
            Assert.That(_map.ShowTabBar, Is.True);
            Assert.That(_map.Scene.Route, Is.Null);
            Assert.That(_map.Scene.Pins, Has.Count.EqualTo(pinsBefore));
            Assert.That(_map.Scene.AreaPoints, Has.Count.EqualTo(areaBefore));
        });
    }

    [Test]
    public async Task StartDirections_WithPreciseLocation_LoadsBothModesAndSwitchesWithoutExtraApiCall()
    {
        await OpenMapWithSelectionAsync(MapPanel.Preview);

        await _map.StartDirectionsCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_map.Directions.OriginIsUserLocation, Is.True);
            Assert.That(_map.Directions.OriginText, Is.EqualTo("Your location"));
            Assert.That(_map.Directions.DestinationText, Is.EqualTo("Room r1"));
            Assert.That(_map.Directions.CanStart, Is.True);
            Assert.That(_map.Directions.NeedsPreciseLocation, Is.False);
            Assert.That(_map.Directions.SelectedMode, Is.EqualTo(TravelMode.Motorbike));
            Assert.That(_map.Directions.MotorbikeDurationText, Is.EqualTo("2 min"));
            Assert.That(_map.Directions.WalkingDurationText, Is.EqualTo("6 min"));
            Assert.That(_map.Directions.ShowEstimateNote, Is.True);
            Assert.That(_map.Directions.SummaryText, Is.EqualTo("Fastest route, via Đường A and Đường Z115"));
        });

        _directionsGateway.ClearReceivedCalls();

        await _map.Directions.SelectModeCommand.ExecuteAsync(TravelMode.Walking);

        Assert.Multiple(() =>
        {
            Assert.That(_map.Directions.SelectedMode, Is.EqualTo(TravelMode.Walking));
            Assert.That(_map.Directions.DurationText, Is.EqualTo("6 min"));
            Assert.That(_map.Directions.ShowEstimateNote, Is.False);
        });
        await _directionsGateway.DidNotReceiveWithAnyArgs()
            .GetRoomDirectionsAsync(default!, default!, default);
    }

    [Test]
    public async Task StartDirections_WhenCoarseOrUnpermitted_PreviewsFromCampusAndDisablesStart()
    {
        // D7: IsGrantedAsync = true (approximate/coarse allowed on Android) but IsPreciseGrantedAsync = false.
        _location.IsGrantedAsync().Returns(true);
        _location.IsPreciseGrantedAsync().Returns(false);
        _location.GetCurrentAsync(Arg.Any<CancellationToken>()).Returns(new LocationReading(OffsetMeters(0, 0)));

        await OpenMapWithSelectionAsync(MapPanel.Preview);
        await _map.StartDirectionsCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_map.Directions.IsPreview, Is.True);
            Assert.That(_map.Directions.OriginIsUserLocation, Is.False);
            Assert.That(_map.Directions.OriginText, Is.EqualTo("ICTU"));
            Assert.That(_map.Directions.NeedsPreciseLocation, Is.True);
            Assert.That(_map.Directions.CanStart, Is.False);
        });
    }

    [Test]
    public async Task StartDirections_WhenFallbackReturned_ShowsStraightLineNotice()
    {
        _directionsGateway.GetRoomDirectionsAsync(
                Arg.Any<string>(), Arg.Any<DirectionsRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(BuildRoute(TravelMode.Motorbike, isFallback: true, straightLineMeters: 62_400)));
        await OpenMapWithSelectionAsync(MapPanel.Preview);

        await _map.StartDirectionsCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_map.Directions.IsFallback, Is.True);
            Assert.That(_map.Directions.FallbackMessage, Does.Contain("62.4 km"));
            Assert.That(_map.Scene.Route!.IsFallback, Is.True);
        });
    }

    [TestCase(HttpStatusCode.TooManyRequests, ProblemCodes.RateLimited, false)]
    [TestCase((HttpStatusCode)0, ApiErrorCodes.NetworkError, true)]
    public async Task StartDirections_RateLimitOrOffline_ShowsErrorAndRecoversOnRetry(
        HttpStatusCode status, string code, bool expectOffline)
    {
        var call = 0;
        _directionsGateway.GetRoomDirectionsAsync(
                Arg.Any<string>(), Arg.Any<DirectionsRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                if (Interlocked.Increment(ref call) <= 2)
                {
                    return Task.FromException<DirectionsDto>(new ApiException("err", status, code));
                }

                return Task.FromResult(BuildRoute(TravelMode.Motorbike, isFallback: false));
            });

        await OpenMapWithSelectionAsync(MapPanel.Preview);
        await _map.StartDirectionsCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_map.Directions.HasError, Is.True);
            Assert.That(_map.Directions.IsOffline, Is.EqualTo(expectOffline));
            Assert.That(_map.Directions.ErrorText, Is.Not.Empty);
        });

        await _map.Directions.RetryCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_map.Directions.HasError, Is.False);
            Assert.That(_map.Directions.IsPreview, Is.True);
        });
    }

    [Test]
    public async Task StartDirections_WhenUnauthorized_PromptsSignIn()
    {
        _directionsGateway.GetRoomDirectionsAsync(
                Arg.Any<string>(), Arg.Any<DirectionsRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<DirectionsDto>(
                new ApiException("unauth", HttpStatusCode.Unauthorized, ProblemCodes.Unauthorized)));
        await OpenMapWithSelectionAsync(MapPanel.Preview);

        await _map.StartDirectionsCommand.ExecuteAsync(null);

        Assert.That(_map.Directions.IsOpen, Is.False);
        await _navigation.Received(1).RequireSignInAsync("//" + AppRoutes.Map);
    }

    [Test]
    public async Task StartDirections_StaleResponseAfterClose_IsIgnored()
    {
        var tcs = new TaskCompletionSource<DirectionsDto>();
        _directionsGateway.GetRoomDirectionsAsync(
                Arg.Any<string>(), Arg.Any<DirectionsRequest>(), Arg.Any<CancellationToken>())
            .Returns(tcs.Task);
        await OpenMapWithSelectionAsync(MapPanel.Preview);

        var loadTask = _map.StartDirectionsCommand.ExecuteAsync(null);
        Assert.That(_map.Directions.IsLoading, Is.True);

        _map.HandleBack();
        tcs.SetResult(BuildRoute(TravelMode.Motorbike, isFallback: false));
        await loadTask;

        Assert.Multiple(() =>
        {
            Assert.That(_map.Directions.IsOpen, Is.False);
            Assert.That(_map.Scene.Route, Is.Null);
        });
    }

    [Test]
    public async Task StartGuidance_TracksProgressKeepsScreenAwakeAndSupportsBackLayers()
    {
        await OpenMapWithSelectionAsync(MapPanel.Preview);
        await _map.StartDirectionsCommand.ExecuteAsync(null);
        await _map.Directions.StartGuidanceCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_map.Directions.IsNavigating, Is.True);
            Assert.That(_map.Directions.NextTurnInstruction, Does.Contain("Turn right"));
            Assert.That(_map.Directions.HasFollowingStep, Is.True);
            Assert.That(_map.Directions.FollowingInstruction, Does.Contain("Then arrive"));
            Assert.That(_map.Directions.ShowReCentre, Is.False);
        });
        _screen.Received(1).SetKeepScreenOn(true);
        await _location.Received(1).StartWatchingAsync(true);

        // Panning away shows Re-centre; tapping it re-enables follow.
        _map.Directions.NotifyMapPannedCommand.Execute(null);
        Assert.That(_map.Directions.ShowReCentre, Is.True);
        _map.Directions.ReCentreCommand.Execute(null);
        Assert.That(_map.Directions.ShowReCentre, Is.False);

        // Open steps -> Back closes steps -> Back returns to preview -> Back returns to card.
        _map.Directions.OpenStepsCommand.Execute(null);
        Assert.That(_map.Directions.IsStepsOpen, Is.True);

        Assert.That(_map.HandleBack(), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(_map.Directions.IsStepsOpen, Is.False);
            Assert.That(_map.Directions.IsNavigating, Is.True);
        });

        Assert.That(_map.HandleBack(), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(_map.Directions.IsPreview, Is.True);
            Assert.That(_map.Directions.IsNavigating, Is.False);
        });
        _screen.Received().SetKeepScreenOn(false);

        Assert.That(_map.HandleBack(), Is.True);
        Assert.That(_map.Directions.IsOpen, Is.False);
    }

    [Test]
    public async Task ActiveGuidance_OffRoute3Times_ReroutesWith15sCooldownAndKeepsOldRouteOnFailure()
    {
        await OpenMapWithSelectionAsync(MapPanel.Preview);
        await _map.StartDirectionsCommand.ExecuteAsync(null);
        await _map.Directions.StartGuidanceCommand.ExecuteAsync(null);

        var rerouteTcs = new TaskCompletionSource<DirectionsDto>();
        var rerouteCalls = 0;
        _directionsGateway.GetRoomDirectionsAsync(
                Arg.Any<string>(), Arg.Any<DirectionsRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                rerouteCalls++;
                return rerouteCalls == 1
                    ? rerouteTcs.Task
                    : Task.FromException<DirectionsDto>(new ApiException("down", 0, ApiErrorCodes.NetworkError));
            });

        // Three off-route readings > 50 m trigger reroute.
        RaiseReading(OffsetMeters(80, 20));
        RaiseReading(OffsetMeters(80, 40));
        RaiseReading(OffsetMeters(80, 60));

        Assert.Multiple(() =>
        {
            Assert.That(rerouteCalls, Is.EqualTo(1));
            Assert.That(_map.Directions.IsRerouting, Is.True);
            Assert.That(_map.Directions.RouteBannerText, Is.EqualTo("Off route, finding a new one…"));
        });

        // Reroute succeeds.
        rerouteTcs.SetResult(BuildRoute(TravelMode.Motorbike, isFallback: false, distanceMeters: 500));
        await Task.Yield();
        Assert.That(_map.Directions.IsRerouting, Is.False);

        // Cooldown: another 3 off-route readings within 15 s must NOT call API again.
        _now = _now.AddSeconds(10);
        RaiseReading(OffsetMeters(180, 20));
        RaiseReading(OffsetMeters(180, 40));
        RaiseReading(OffsetMeters(180, 60));
        Assert.That(rerouteCalls, Is.EqualTo(1));

        // After 15 s, failing reroute keeps existing route and shows non-blocking status (UC-18 A2).
        _now = _now.AddSeconds(6);
        RaiseReading(OffsetMeters(180, 80));
        await Task.Yield();
        Assert.Multiple(() =>
        {
            Assert.That(rerouteCalls, Is.EqualTo(2));
            Assert.That(_map.Directions.IsNavigating, Is.True);
            Assert.That(_map.Directions.IsRerouting, Is.False);
            Assert.That(_map.Directions.RouteBannerText, Is.Not.Empty);
            Assert.That(_map.Scene.Route, Is.Not.Null);
        });
    }

    [Test]
    public async Task ActiveGuidance_Within30MetersOfRoom_MarksArrivedAndReleasesScreen()
    {
        await OpenMapWithSelectionAsync(MapPanel.Preview);
        await _map.StartDirectionsCommand.ExecuteAsync(null);
        await _map.Directions.StartGuidanceCommand.ExecuteAsync(null);

        RaiseReading(OffsetMeters(185, 200), accuracyMeters: 5);

        Assert.Multiple(() =>
        {
            Assert.That(_map.Directions.IsArrived, Is.True);
            Assert.That(_map.Directions.IsNavigating, Is.False);
            Assert.That(_map.Directions.ArrivedText, Is.Not.Empty);
        });
        _screen.Received().SetKeepScreenOn(false);
    }

    [Test]
    public async Task Lifecycle_StopAndResume_PausesGuidanceAndRecalculatesWhenPreciseGranted()
    {
        _location.IsGrantedAsync().Returns(true);
        _location.IsPreciseGrantedAsync().Returns(false);

        await OpenMapWithSelectionAsync(MapPanel.Preview);
        await _map.StartDirectionsCommand.ExecuteAsync(null);
        Assert.That(_map.Directions.CanStart, Is.False);

        _map.StopLocationUpdates();
        _screen.Received().SetKeepScreenOn(false);

        // User enables Precise location in system settings and returns.
        GrantPrecise(OffsetMeters(0, 0));
        _directionsGateway.ClearReceivedCalls();

        await _map.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_map.Directions.OriginIsUserLocation, Is.True);
            Assert.That(_map.Directions.CanStart, Is.True);
        });
        await _directionsGateway.Received(2)
            .GetRoomDirectionsAsync("r1", Arg.Any<DirectionsRequest>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ChangingCampusLanguageSignOut_AndIgnoringMapTapsWhileOpen()
    {
        _location.IsGrantedAsync().Returns(true);
        _location.IsPreciseGrantedAsync().Returns(false);

        await OpenMapWithSelectionAsync(MapPanel.Preview);
        await _map.StartDirectionsCommand.ExecuteAsync(null);
        Assert.That(_map.Directions.OriginText, Is.EqualTo("ICTU"));

        // Changing campus recalculates campus-based preview.
        _campus.SelectedCampus.Returns(Tnut);
        _campus.SelectedCampusId.Returns(Tnut.Id);
        _criteria.SetCampus("TNUT", "TNUT");
        await Task.Yield();
        Assert.That(_map.Directions.OriginText, Is.EqualTo("TNUT"));

        // Changing language rewrites instruction texts.
        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        Assert.That(_map.Directions.OriginText, Is.EqualTo("TNUT"));
        Assert.That(_map.Directions.SummaryText, Does.Contain("Tuyến nhanh nhất"));

        // Map/Pin taps do nothing while directions are active.
        await _map.TapMapCommand.ExecuteAsync(new MapTap(OffsetMeters(0, 0), 30));
        await _map.TapPinCommand.ExecuteAsync(new PinCluster([new MapPin("r1", OffsetMeters(200, 200), "2.5M")]));
        Assert.That(_map.Directions.IsOpen, Is.True);

        // Sign out closes directions cleanly.
        _session.CurrentRole.Returns((string?)null);
        _session.RoleChanged += Raise.Event();
        await _map.InitializeAsync();
        Assert.That(_map.Directions.IsOpen, Is.False);
    }

    [Test]
    public async Task Preview_AnnouncesStartOnceTheRouteHasArrived()
    {
        await OpenMapWithSelectionAsync(MapPanel.Preview);
        // What a button bound to the model sees: the value at the last notification about it.
        var seenCanStart = false;
        var seenDetails = false;
        _map.Directions.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DirectionsPageModel.CanStart))
            {
                seenCanStart = _map.Directions.CanStart;
            }

            if (e.PropertyName == nameof(DirectionsPageModel.ShowRouteDetails))
            {
                seenDetails = _map.Directions.ShowRouteDetails;
            }
        };

        await _map.StartDirectionsCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(seenCanStart, Is.True);
            Assert.That(seenDetails, Is.True);
        });
    }

    [Test]
    public async Task Fallback_OffersNoGuidanceStepsOrDurations()
    {
        _directionsGateway.GetRoomDirectionsAsync(
                Arg.Any<string>(), Arg.Any<DirectionsRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(Fallback(call.Arg<DirectionsRequest>().Mode)));
        await OpenMapWithSelectionAsync(MapPanel.Preview);

        await _map.StartDirectionsCommand.ExecuteAsync(null);
        await _map.Directions.StartGuidanceCommand.ExecuteAsync(null);
        _map.Directions.OpenStepsCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_map.Directions.IsNavigating, Is.False);
            Assert.That(_map.Directions.CanStart, Is.False);
            Assert.That(_map.Directions.IsStepsOpen, Is.False);
            Assert.That(_map.Directions.ShowRouteDetails, Is.False);
            Assert.That(_map.Directions.ShowEstimateNote, Is.False);
            Assert.That(_map.Directions.ShowFallbackBanner, Is.True);
            Assert.That(_map.Directions.MotorbikeDurationText, Is.EqualTo("–"));
            Assert.That(_map.Directions.DurationText, Is.Empty);
            // The straight line between the two ends is still drawn.
            Assert.That(_map.Scene.Route!.Path, Has.Count.EqualTo(2));
        });
    }

    [Test]
    public async Task Loading_DrawsNoRouteAndKeepsNothingOfTheLastVisit()
    {
        await OpenMapWithSelectionAsync(MapPanel.Preview);
        await _map.StartDirectionsCommand.ExecuteAsync(null);
        _map.HandleBack();
        var pending = new TaskCompletionSource<DirectionsDto>();
        _directionsGateway.GetRoomDirectionsAsync(
                Arg.Any<string>(), Arg.Any<DirectionsRequest>(), Arg.Any<CancellationToken>())
            .Returns(pending.Task);

        var loading = _map.StartDirectionsCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_map.Directions.IsLoading, Is.True);
            Assert.That(_map.Scene.Route!.Path, Is.Empty);
            Assert.That(_map.Directions.MotorbikeDurationText, Is.EqualTo("–"));
            Assert.That(_map.ShowTabBar, Is.False);
            Assert.That(_map.IsNoPanel, Is.False);
        });
        pending.SetResult(BuildRoute(TravelMode.Motorbike, isFallback: false));
        await loading;
    }

    [Test]
    public async Task Reroute_ThatReturnsOnlyAStraightLine_KeepsTheRoute()
    {
        await OpenMapWithSelectionAsync(MapPanel.Preview);
        await _map.StartDirectionsCommand.ExecuteAsync(null);
        await _map.Directions.StartGuidanceCommand.ExecuteAsync(null);
        var routeBefore = _map.Scene.Route!.Path;
        _directionsGateway.GetRoomDirectionsAsync(
                Arg.Any<string>(), Arg.Any<DirectionsRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Fallback(TravelMode.Motorbike)));

        RaiseReading(OffsetMeters(80, 20));
        RaiseReading(OffsetMeters(80, 40));
        RaiseReading(OffsetMeters(80, 60));
        await Task.Yield();

        Assert.Multiple(() =>
        {
            Assert.That(_map.Directions.IsNavigating, Is.True);
            Assert.That(_map.Directions.IsRerouting, Is.False);
            Assert.That(_map.Directions.RouteBannerText, Does.StartWith("Couldn't update the route"));
            Assert.That(_map.Scene.Route!.Path, Is.EqualTo(routeBefore));
        });
    }

    [Test]
    public async Task Guidance_BeforeTheLastTurn_DoesNotClaimArrival()
    {
        await OpenMapWithSelectionAsync(MapPanel.Preview);
        await _map.StartDirectionsCommand.ExecuteAsync(null);
        await _map.Directions.StartGuidanceCommand.ExecuteAsync(null);

        // On the second leg, still 100 m from the room.
        RaiseReading(OffsetMeters(100, 200));

        Assert.That(_map.Directions.NextTurnInstruction, Is.EqualTo("Arrive at the room"));
    }

    [Test]
    public async Task Camera_FitsThePreviewFollowsGuidanceUntilMovedAndReturnsToTheOldView()
    {
        await OpenMapWithSelectionAsync(MapPanel.Preview);
        var before = _map.Camera;

        await _map.StartDirectionsCommand.ExecuteAsync(null);
        var preview = _map.Camera!;
        await _map.Directions.StartGuidanceCommand.ExecuteAsync(null);
        RaiseReading(OffsetMeters(0, 60));
        var following = _map.Camera!;
        _map.MapMovedByUserCommand.Execute(null);
        RaiseReading(OffsetMeters(0, 90));
        var afterMove = _map.Camera!;
        _map.Directions.ReCentreCommand.Execute(null);
        var recentred = _map.Camera!;
        _map.Directions.EndGuidanceCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(preview.Version, Is.GreaterThan(before?.Version ?? 0));
            Assert.That(following.WidthMeters, Is.EqualTo(350));
            Assert.That(following.Center, Is.EqualTo(OffsetMeters(0, 60)));
            Assert.That(afterMove, Is.EqualTo(following), "a moved map is left alone");
            Assert.That(recentred.Center, Is.EqualTo(OffsetMeters(0, 90)));
            // The view that was on screen when directions opened.
            Assert.That(_map.Camera!.Center.Latitude, Is.EqualTo(21.585).Within(0.0001));
        });
    }

    [Test]
    public async Task WhileDirecting_ViewportReportsNeverSearch()
    {
        await OpenMapWithSelectionAsync(MapPanel.Preview);
        await _map.StartDirectionsCommand.ExecuteAsync(null);
        _rooms.ClearReceivedCalls();

        await _map.ViewportChangedCommand.ExecuteAsync(
            new MapViewport(new GeoPoint(21.60, 105.83), new GeoPoint(21.61, 105.84)));

        Assert.That(_map.ShowSearchThisArea, Is.False);
        await _rooms.DidNotReceiveWithAnyArgs().SearchRoomsInAreaAsync(default!, default);
    }

    [Test]
    public async Task CampusChangedWhileDirecting_IsAppliedToTheMapAfterClosing()
    {
        await OpenMapWithSelectionAsync(MapPanel.Preview);
        await _map.StartDirectionsCommand.ExecuteAsync(null);

        _campus.SelectedCampus.Returns(Tnut);
        _campus.SelectedCampusId.Returns(Tnut.Id);
        _criteria.SetCampus("TNUT", "TNUT");
        var campusWhileOpen = _map.CampusName;
        _map.Directions.EndGuidanceCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(campusWhileOpen, Is.EqualTo("ICTU"));
            Assert.That(_map.CampusName, Is.EqualTo("TNUT"));
            Assert.That(_map.Panel, Is.EqualTo(MapPanel.None));
            Assert.That(_map.Camera!.Center, Is.EqualTo(new GeoPoint(Tnut.Latitude, Tnut.Longitude)));
        });
    }

    [Test]
    public async Task SignOutWhileDirecting_LeavesNoRouteAndWatchesNothing()
    {
        await OpenMapWithSelectionAsync(MapPanel.Preview);
        await _map.StartDirectionsCommand.ExecuteAsync(null);
        await _map.Directions.StartGuidanceCommand.ExecuteAsync(null);
        _session.CurrentRole.Returns((string?)null);
        _session.RoleChanged += Raise.Event();
        _location.ClearReceivedCalls();

        await _map.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_map.Directions.IsOpen, Is.False);
            Assert.That(_map.Scene.Route, Is.Null);
            Assert.That(_map.Scene.UserPosition, Is.Null);
            Assert.That(_map.IsGuest, Is.True);
        });
        await _location.DidNotReceiveWithAnyArgs().StartWatchingAsync(default);
    }

    [TestCase(false, false, false, false, TestName = "TurnOnPrecise_FirstRequestRefused_StaysInTheApp")]
    [TestCase(true, false, true, false, TestName = "TurnOnPrecise_DialogJustRefused_StaysInTheApp")]
    [TestCase(true, false, false, true, TestName = "TurnOnPrecise_DialogNoLongerShown_OpensTheSettings")]
    public async Task TurnOnPreciseLocation_OpensSettingsOnlyWithoutADialog(
        bool askedBefore, bool rationaleBefore, bool rationaleAfter, bool opensSettings)
    {
        _location.IsPreciseGrantedAsync().Returns(false);
        await OpenMapWithSelectionAsync(MapPanel.Preview);
        await _map.StartDirectionsCommand.ExecuteAsync(null);
        if (askedBefore)
        {
            _preferences.SetString("map.locationAsked", "1");
        }
        else
        {
            _preferences.Remove("map.locationAsked");
        }

        _location.ShouldShowRationale().Returns(rationaleBefore, rationaleAfter);

        await _map.Directions.TurnOnPreciseLocationCommand.ExecuteAsync(null);

        _location.Received(opensSettings ? 1 : 0).OpenSettings(false);
    }

    [Test]
    public async Task Arrow_FollowsTheDirectionTravelledNotTheDeviceCourse()
    {
        await OpenMapWithSelectionAsync(MapPanel.Preview);
        await _map.StartDirectionsCommand.ExecuteAsync(null);
        await _map.Directions.StartGuidanceCommand.ExecuteAsync(null);
        var atStart = _map.Scene.Route!.HeadingDegrees;

        // East along the second leg, while the device keeps reporting north.
        RaiseReading(OffsetMeters(20, 200), course: 0);
        RaiseReading(OffsetMeters(60, 200), course: 0);
        var moving = _map.Scene.Route!.HeadingDegrees;
        // A metre of jitter backwards turns nothing.
        RaiseReading(OffsetMeters(59, 200), course: 0);

        Assert.Multiple(() =>
        {
            // The first leg of the test route runs north.
            Assert.That(Math.Min(atStart!.Value, 360 - atStart.Value), Is.LessThan(0.5));
            Assert.That(moving, Is.EqualTo(90).Within(0.5));
            Assert.That(_map.Scene.Route!.HeadingDegrees, Is.EqualTo(moving));
        });
    }

    [Test]
    public async Task CommandsThatArriveAfterClosing_DoNotReopenDirections()
    {
        _location.IsPreciseGrantedAsync().Returns(false);
        await OpenMapWithSelectionAsync(MapPanel.Preview);
        await _map.StartDirectionsCommand.ExecuteAsync(null);
        var dialog = new TaskCompletionSource<bool>();
        _location.RequestAsync().Returns(dialog.Task);
        var asking = _map.Directions.TurnOnPreciseLocationCommand.ExecuteAsync(null);

        _map.HandleBack();
        _location.IsPreciseGrantedAsync().Returns(true);
        dialog.SetResult(true);
        await asking;
        await _map.Directions.RetryCommand.ExecuteAsync(null);
        await _map.Directions.SelectModeCommand.ExecuteAsync(TravelMode.Walking);
        _map.Directions.OpenStepsCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_map.Directions.IsOpen, Is.False);
            Assert.That(_map.Directions.IsStepsOpen, Is.False);
            Assert.That(_map.Scene.Route, Is.Null);
            Assert.That(_map.ShowTabBar, Is.True);
        });
    }

    [Test]
    public async Task ModeSwitch_DuringGuidance_ChangesNothing()
    {
        await OpenMapWithSelectionAsync(MapPanel.Preview);
        await _map.StartDirectionsCommand.ExecuteAsync(null);
        await _map.Directions.StartGuidanceCommand.ExecuteAsync(null);

        await _map.Directions.SelectModeCommand.ExecuteAsync(TravelMode.Walking);

        Assert.Multiple(() =>
        {
            Assert.That(_map.Directions.IsNavigating, Is.True);
            Assert.That(_map.Directions.SelectedMode, Is.EqualTo(TravelMode.Motorbike));
        });
    }

    [Test]
    public async Task Reload_ClosesTheStepList()
    {
        _location.IsPreciseGrantedAsync().Returns(false);
        await OpenMapWithSelectionAsync(MapPanel.Preview);
        await _map.StartDirectionsCommand.ExecuteAsync(null);
        _map.Directions.OpenStepsCommand.Execute(null);
        GrantPrecise(OffsetMeters(0, 0));
        _directionsGateway.GetRoomDirectionsAsync(
                Arg.Any<string>(), Arg.Any<DirectionsRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<DirectionsDto>(new ApiException("net", 0, ApiErrorCodes.NetworkError)));

        await _map.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_map.Directions.HasError, Is.True);
            Assert.That(_map.Directions.IsStepsOpen, Is.False);
        });
    }

    private MapPageModel CreateMap() => new(
        _rooms, _campus, _criteria, _session, _navigation, _location, _preferences, _share,
        () => new RoomDetailPageModel(_roomDetails, _travelTimes, _sessionStore, _navigation, Substitute.For<IDeviceActions>(), Substitute.For<IHouseRulesAcknowledgement>()),
        _directionsGateway,
        _screen,
        TimeSpan.Zero,
        TimeSpan.FromSeconds(15),
        () => _now);

    private async Task OpenMapWithSelectionAsync(MapPanel targetPanel)
    {
        await _map.InitializeAsync();
        await _map.ViewportChangedCommand.ExecuteAsync(
            new MapViewport(new GeoPoint(21.575, 105.799), new GeoPoint(21.595, 105.814)));
        await _map.TapPinCommand.ExecuteAsync(new PinCluster([_map.Scene.Pins.Single()]));
        if (targetPanel is MapPanel.Details or MapPanel.FullDetails)
        {
            _rooms.GetRoomDetailAsync("r1", Arg.Any<string?>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new RoomDetailDto(
                    "r1", "Room r1", null, RoomType.BoardingRoom, ListingStatus.Available, true,
                    2_500_000, 2_500_000, 20, 2, Furnishing.Basic, null,
                    new AddressDto("Z115", "Quyết Thắng", "Thái Nguyên"),
                    new GeoPointDto(OffsetMeters(200, 200).Latitude, OffsetMeters(200, 200).Longitude),
                    0.5,
                    new UtilitiesView(3500, 100_000, WaterPriceUnit.PerPerson, 0, 50_000, null, 2_950_000),
                    [], new SafetyDto(0, false, []), null, [],
                    new LandlordContactDto("l1", "Hoa", true, DateTime.UtcNow, null, null), false, null, DateTime.UtcNow)));
            await _map.OpenDetailsCommand.ExecuteAsync(null);
        }

        if (targetPanel == MapPanel.FullDetails)
        {
            await _map.DragSheetUpCommand.ExecuteAsync(null);
        }
    }

    private void GrantPrecise(GeoPoint position)
    {
        _location.IsGrantedAsync().Returns(true);
        _location.IsPreciseGrantedAsync().Returns(true);
        _location.GetCurrentAsync(Arg.Any<CancellationToken>()).Returns(new LocationReading(position, false, 8));
    }

    private void RaiseReading(GeoPoint position, double accuracyMeters = 8, double? course = null)
    {
        var reading = new LocationReading(position, false, accuracyMeters, course);
        _location.ReadingChanged += Raise.Event<EventHandler<LocationReading>>(this, reading);
    }

    private static DirectionsDto Fallback(TravelMode mode) =>
        new(mode, true, 282, 0, 0, [], []);

    private static RoomCardDto TargetRoom()
    {
        var dest = OffsetMeters(200, 200);
        return new RoomCardDto(
            "r1", "Room r1", 2_500_000, 20, RoomType.BoardingRoom, 0.5, true,
            ListingStatus.Available, null, dest.Latitude, dest.Longitude, null, false, Furnishing.Basic);
    }

    private static DirectionsDto BuildRoute(
        TravelMode mode,
        bool isFallback,
        int distanceMeters = 400,
        int straightLineMeters = 282) => new(
        mode,
        isFallback,
        straightLineMeters,
        distanceMeters,
        mode == TravelMode.Motorbike ? 120 : 360,
        [PointDto(0, 0), PointDto(0, 200), PointDto(200, 200)],
        [
            new DirectionStepDto(ManeuverType.Depart, "Đường A", 200, mode == TravelMode.Motorbike ? 60 : 180, 0, 1, null),
            new DirectionStepDto(ManeuverType.TurnRight, "Đường Z115", 200, mode == TravelMode.Motorbike ? 60 : 180, 1, 2, null),
            new DirectionStepDto(ManeuverType.Arrive, "Đường Z115", 0, 0, 2, 2, null)
        ]);

    private static GeoPoint OffsetMeters(double eastMeters, double northMeters)
    {
        var mPerLon = 111_320.0 * Math.Cos(21.5851 * Math.PI / 180.0);
        return new GeoPoint(21.5851 + northMeters / MetersPerLat, 105.8066 + eastMeters / mPerLon);
    }

    private static GeoPointDto PointDto(double eastMeters, double northMeters)
    {
        var p = OffsetMeters(eastMeters, northMeters);
        return new GeoPointDto(p.Latitude, p.Longitude);
    }

    private sealed class MemoryPreferences : IPreferencesStore
    {
        private readonly Dictionary<string, string> _values = [];
        public string? GetString(string key) => _values.GetValueOrDefault(key);
        public void SetString(string key, string value) => _values[key] = value;
        public void Remove(string key) => _values.Remove(key);
    }
}
