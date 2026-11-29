using System.Globalization;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Campuses;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Maps.Core;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Search.Core;

namespace RoomToRentRadarUnitTests.PageModels;

/// <summary>SCR-MAP-01 / UC-06 (US05): what the map page searches and shows.</summary>
[TestFixture]
public class MapPageModelTests
{
    private static readonly CampusDto Ictu = new("ICTU", "ICT University", "ICTU", 21.5851, 105.8066, true);
    private static readonly CampusDto Tnut = new("TNUT", "Industrial University", "TNUT", 21.54954, 105.84350, false);

    private IRoomGateway _rooms = null!;
    private ICampusSelectionService _campus = null!;
    private IAppSession _session = null!;
    private INavigationService _navigation = null!;
    private SearchCriteriaStore _criteria = null!;
    private List<AreaSearchRequest> _requests = null!;
    private Func<AreaSearchRequest, Task<AreaSearchResultDto>> _answer = null!;
    private MapPageModel _model = null!;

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
        _model = new MapPageModel(_rooms, _campus, _criteria, _session, _navigation, TimeSpan.Zero);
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
            Assert.That(_requests, Is.Empty);
        });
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
            Assert.That(_model.DrawErrorText, Is.EqualTo("Edges can't cross. Undo the last point."));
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
            Assert.That(_model.ResultSubtitle, Is.EqualTo("Inside the area you drew"));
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

    // ----------------------------------------------------------------- helpers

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
