using System.Globalization;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Abstractions.Rooms;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Favourites;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Compare.Core;
using RoomToRentRadar.Services.Device.Core;
using RoomToRentRadar.Services.Favourites.Core;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Search.Core;

namespace RoomToRentRadarUnitTests.PageModels;

/// <summary>
/// US10 / UC-13 cross-screen synchronization tests for Compare entry points across
/// <see cref="MainLandingPageModel"/>, <see cref="RoomDetailPageModel"/>, and <see cref="SavedPageModel"/>.
/// </summary>
[TestFixture]
public class CompareEntryPointsIntegrationTests
{
    private InMemoryTrayStore _trayStore = null!;
    private CompareTrayService _trayService = null!;
    private IDeviceActions _deviceActions = null!;

    [SetUp]
    public void SetUp()
    {
        AppResources.Culture = CultureInfo.GetCultureInfo("en-US");
        _trayStore = new InMemoryTrayStore();
        _trayService = new CompareTrayService(_trayStore);
        _deviceActions = Substitute.For<IDeviceActions>();
    }

    [TearDown]
    public void TearDown() => AppResources.Culture = CultureInfo.GetCultureInfo("en-US");

    [Test]
    public async Task ToggleCompare_AcrossExploreDetailAndSaved_SyncsStateAndReplacesFourthRoom()
    {
        // 1. Explore
        var roomGateway = Substitute.For<IRoomGateway>();
        roomGateway.SearchRoomsAsync(Arg.Any<RoomToRentRadar.Ports.Contracts.Requests.Rooms.RoomSearchRequest>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<RoomCardDto>(
            [
                Card("r1", "Explore Room 1"),
                Card("r2", "Explore Room 2"),
                Card("r3", "Explore Room 3"),
                Card("r4", "Explore Room 4")
            ], 4, 1, 20));
        var exploreNav = Substitute.For<INavigationService>();
        var explore = new MainLandingPageModel(
            roomGateway, exploreNav, new SearchCriteriaStore(),
            compareTrayService: _trayService, deviceActions: _deviceActions);
        await explore.InitializeAsync();

        // 2. Room Detail (for r2)
        var detailGateway = Substitute.For<IRoomDetailGateway>();
        detailGateway.GetRoomDetailAsync("r2", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(Detail("r2", "Explore Room 2"));
        var travelGateway = Substitute.For<IRoomTravelTimesGateway>();
        travelGateway.GetRoomTravelTimesAsync("r2", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new TravelTimesDto("ICTU", 0.8, false, []));
        var sessionStore = Substitute.For<ISessionStore>();
        var detail = new RoomDetailPageModel(
            detailGateway, travelGateway, sessionStore, Substitute.For<INavigationService>(), _deviceActions,
            Substitute.For<IHouseRulesAcknowledgement>(), compareTrayService: _trayService)
        {
            RoomId = "r2"
        };
        await detail.InitializeAsync();

        // 3. Saved / Favourites (for r3)
        var appSession = Substitute.For<IAppSession>();
        appSession.CurrentRole.Returns("Student");
        var favGateway = Substitute.For<IFavouriteGateway>();
        favGateway.ListMyFavouritesAsync(Arg.Any<string?>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<FavouriteDto>(
            [
                new FavouriteDto(Card("r3", "Explore Room 3"), new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc))
            ], 1, 1, 20));
        var favNav = Substitute.For<INavigationService>();
        var campusSelection = Substitute.For<ICampusSelectionService>();
        campusSelection.SelectedCampusId.Returns("ICTU");
        using var favCoordinator = new FavouriteCoordinator(
            favGateway, appSession, Substitute.For<IDelayProvider>(), Substitute.For<IFavouriteFeedbackService>());
        var saved = new SavedPageModel(
            appSession, favNav, favGateway, favCoordinator, campusSelection,
            compareTrayService: _trayService, deviceActions: _deviceActions);
        await saved.RefreshListCommand.ExecuteAsync(null);

        // Act: add r1 from Explore, r2 from Detail, r3 from Saved
        await explore.ToggleCompareCommand.ExecuteAsync("r1");
        await detail.ToggleCompareCommand.ExecuteAsync(null);
        await saved.ToggleCompareCommand.ExecuteAsync("r3");

        Assert.Multiple(() =>
        {
            Assert.That(_trayService.Count, Is.EqualTo(3));
            Assert.That(explore.CompareCount, Is.EqualTo(3));
            Assert.That(explore.Rooms[0].IsInCompare, Is.True);
            Assert.That(explore.Rooms[1].IsInCompare, Is.True);
            Assert.That(explore.Rooms[2].IsInCompare, Is.True);
            Assert.That(detail.IsInCompare, Is.True);
            Assert.That(saved.CompareCount, Is.EqualTo(3));
            Assert.That(saved.Favourites[0].Card.IsInCompare, Is.True);
        });

        // Act: 4th room from Explore prompts replacement -> user replaces r2 -> Detail immediately flips off
        _deviceActions.DisplayActionSheetAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string[]>())
            .Returns("Explore Room 2");

        await explore.ToggleCompareCommand.ExecuteAsync("r4");

        Assert.Multiple(() =>
        {
            Assert.That(_trayService.Items.Select(i => i.RoomId), Is.EqualTo(new[] { "r1", "r4", "r3" }));
            Assert.That(detail.IsInCompare, Is.False);
            Assert.That(explore.Rooms[1].IsInCompare, Is.False);
            Assert.That(explore.Rooms[3].IsInCompare, Is.True);
        });

        // Act: Open Compare from Saved floating bar
        await saved.OpenCompareCommand.ExecuteAsync(null);
        await favNav.Received(1).GoToAsync(AppRoutes.Compare, null);

        detail.Dispose();
    }

    private static RoomCardDto Card(string id, string title) => new(
        id, title, 2_000_000, 22, RoomType.BoardingRoom, 0.9, true, ListingStatus.Available,
        null, 21.586, 105.807, new DateTime(2026, 11, 20, 8, 0, 0, DateTimeKind.Utc), false, Furnishing.Basic);

    private static RoomDetailDto Detail(string id, string title) => new(
        id, title, "Description", RoomType.BoardingRoom, ListingStatus.Available, true,
        2_000_000, 2_000_000, 22, 2, Furnishing.Basic, new DateOnly(2026, 11, 1),
        new AddressDto("123 Z115", "Tân Thịnh", "TP. Thái Nguyên"),
        new GeoPointDto(21.586, 105.807), 0.9,
        new UtilitiesView(3_500, 15_000, WaterPriceUnit.PerCubicMeter, 100_000, 50_000, null, 2_560_000),
        [Amenity.Wifi], new SafetyDto(3, true, [SafetyFeature.Cctv]), null, [],
        new LandlordContactDto("ll-1", "Landlord", true, new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), null, null),
        false, new DateTime(2026, 11, 2, 0, 0, 0, DateTimeKind.Utc), new DateTime(2026, 11, 10, 0, 0, 0, DateTimeKind.Utc));

    private sealed class InMemoryTrayStore : ICompareTrayStore
    {
        private List<CompareTrayItem> _items = [];

        public Task<IReadOnlyList<CompareTrayItem>> LoadAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CompareTrayItem>>(_items.ToList());

        public Task SaveAsync(IReadOnlyList<CompareTrayItem> items, CancellationToken ct = default)
        {
            _items = items.ToList();
            return Task.CompletedTask;
        }
    }
}
