using System.Globalization;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Abstractions.Rooms;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Pages.Controls.Cards.Models;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Campuses;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Device.Core;
using RoomToRentRadar.Services.Favourites.Core;
using RoomToRentRadar.Services.Maps.Core;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Search.Core;

namespace RoomToRentRadarUnitTests.PageModels;

[TestFixture]
public class FavouriteIntegrationPageModelTests
{
    private IAppSession _appSession = null!;
    private INavigationService _navigation = null!;
    private IFavouriteGateway _favouriteGateway = null!;
    private IFavouriteFeedbackService _feedback = null!;
    private ManualDelayProvider _delayProvider = null!;
    private FavouriteCoordinator _coordinator = null!;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("en-US"));
        _appSession = Substitute.For<IAppSession>();
        _appSession.CurrentRole.Returns("Student");
        _navigation = Substitute.For<INavigationService>();
        _favouriteGateway = Substitute.For<IFavouriteGateway>();
        _feedback = Substitute.For<IFavouriteFeedbackService>();
        _delayProvider = new ManualDelayProvider();
        _coordinator = new FavouriteCoordinator(_favouriteGateway, _appSession, _delayProvider, _feedback);
    }

    [TearDown]
    public void TearDown()
    {
        _coordinator.Dispose();
        LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("en-US"));
    }

    [Test]
    public async Task MainLandingPageModel_ToggleBookmarkCommand_WhenSignedIn_UpdatesCardAndCallsGateway()
    {
        var roomGateway = Substitute.For<IRoomGateway>();
        roomGateway.SearchRoomsAsync(Arg.Any<RoomSearchRequest>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<RoomCardDto>([SampleRoom("room-1", isFavourite: false)], 1, 1, 20));

        var sut = new MainLandingPageModel(roomGateway, _navigation, new SearchCriteriaStore(), favouriteCoordinator: _coordinator);
        await sut.InitializeAsync();

        await sut.ToggleBookmarkCommand.ExecuteAsync("room-1");

        Assert.That(sut.Rooms[0].IsBookmarked, Is.True);
        await _favouriteGateway.Received(1).AddFavouriteAsync("room-1", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task MainLandingPageModel_ToggleBookmarkCommand_WhenGuest_RequiresSignIn()
    {
        _appSession.CurrentRole.Returns((string?)null);
        var roomGateway = Substitute.For<IRoomGateway>();
        roomGateway.SearchRoomsAsync(Arg.Any<RoomSearchRequest>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<RoomCardDto>([SampleRoom("room-1", isFavourite: false)], 1, 1, 20));

        var sut = new MainLandingPageModel(roomGateway, _navigation, new SearchCriteriaStore(), favouriteCoordinator: _coordinator);
        await sut.InitializeAsync();

        await sut.ToggleBookmarkCommand.ExecuteAsync("room-1");

        await _navigation.Received(1).RequireSignInAsync("//" + AppRoutes.Explore);
        await _favouriteGateway.DidNotReceiveWithAnyArgs().AddFavouriteAsync(default!);
    }

    [Test]
    public async Task RoomDetailPageModel_ToggleFavouriteCommand_WhenCoordinatorProvided_TogglesAndShowsUndoOnRemove()
    {
        var detailGateway = Substitute.For<IRoomDetailGateway>();
        var travelGateway = Substitute.For<IRoomTravelTimesGateway>();
        var sessionStore = Substitute.For<ISessionStore>();
        var deviceActions = Substitute.For<IDeviceActions>();
        detailGateway.GetRoomDetailAsync("room-1", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(SampleDetail("room-1", isFavourite: true));

        using var sut = new RoomDetailPageModel(
            detailGateway,
            travelGateway,
            sessionStore,
            _navigation,
            deviceActions,
            CreateSeenAcknowledgement(),
            _favouriteGateway,
            favouriteCoordinator: _coordinator)
        {
            RoomId = "room-1",
            CampusId = "ICTU"
        };

        await sut.InitializeAsync();
        Assert.That(sut.IsFavourite, Is.True);

        await sut.ToggleFavouriteCommand.ExecuteAsync(null);

        Assert.That(sut.IsFavourite, Is.False);
        await _feedback.Received(1).ShowUndoRemovedAsync("Room room-1", Arg.Any<Func<Task>>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task MapPageModel_ToggleSaveRoomCommand_WhenSignedIn_UpdatesSelectedRoom()
    {
        var roomGateway = Substitute.For<IRoomGateway>();
        var campusSelection = Substitute.For<ICampusSelectionService>();
        campusSelection.SelectedCampusId.Returns("ICTU");
        var location = Substitute.For<ILocationService>();
        var preferences = Substitute.For<IPreferencesStore>();
        var share = Substitute.For<IShareService>();
        var directions = Substitute.For<IDirectionsGateway>();
        var screen = Substitute.For<IScreenService>();
        var detailFactory = () => new RoomDetailPageModel(
            Substitute.For<IRoomDetailGateway>(),
            Substitute.For<IRoomTravelTimesGateway>(),
            Substitute.For<ISessionStore>(),
            _navigation,
            Substitute.For<IDeviceActions>(),
            CreateSeenAcknowledgement());

        var sut = new MapPageModel(
            roomGateway,
            campusSelection,
            new SearchCriteriaStore(),
            _appSession,
            _navigation,
            location,
            preferences,
            share,
            detailFactory,
            directions,
            screen,
            favouriteCoordinator: _coordinator);

        sut.SelectedRoom = new RoomCardDisplayModel { Id = "room-1", Title = "Room 1", IsBookmarked = false };

        await sut.ToggleSaveRoomCommand.ExecuteAsync(null);

        Assert.That(sut.SelectedRoom!.IsBookmarked, Is.True);
        await _favouriteGateway.Received(1).AddFavouriteAsync("room-1", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task MapPageModel_ToggleSaveRoomCommand_WhenReopeningListOrReselectingPin_PreservesBookmarkedState()
    {
        var roomGateway = Substitute.For<IRoomGateway>();
        roomGateway.SearchRoomsInAreaAsync(Arg.Any<AreaSearchRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AreaSearchResultDto([SampleRoom("room-1", isFavourite: false)], 1, false));
        var campusSelection = Substitute.For<ICampusSelectionService>();
        campusSelection.SelectedCampusId.Returns("ICTU");
        campusSelection.GetCampusesAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns([new CampusDto("ICTU", "ICTU", "ICTU", 21.5851, 105.8066, true)]);
        var location = Substitute.For<ILocationService>();
        var preferences = Substitute.For<IPreferencesStore>();
        var share = Substitute.For<IShareService>();
        var directions = Substitute.For<IDirectionsGateway>();
        var screen = Substitute.For<IScreenService>();
        var detailFactory = () => new RoomDetailPageModel(
            Substitute.For<IRoomDetailGateway>(),
            Substitute.For<IRoomTravelTimesGateway>(),
            Substitute.For<ISessionStore>(),
            _navigation,
            Substitute.For<IDeviceActions>(),
            CreateSeenAcknowledgement());

        var sut = new MapPageModel(
            roomGateway,
            campusSelection,
            new SearchCriteriaStore(),
            _appSession,
            _navigation,
            location,
            preferences,
            share,
            detailFactory,
            directions,
            screen,
            favouriteCoordinator: _coordinator);

        await sut.InitializeAsync();
        await sut.SelectRadiusCommand.ExecuteAsync(sut.RadiusChips[0]);
        await sut.TapPinCommand.ExecuteAsync(new PinCluster([sut.Scene.Pins.Single()]));
        await sut.ToggleSaveRoomCommand.ExecuteAsync(null);
        sut.CloseRoomCommand.Execute(null);

        sut.ShowRoomListCommand.Execute(null);

        Assert.That(sut.ListRooms, Has.Count.EqualTo(1));
        Assert.That(sut.ListRooms[0].IsBookmarked, Is.True);
        Assert.That(_coordinator.IsFavourite("room-1"), Is.True);

        await sut.TapPinCommand.ExecuteAsync(new PinCluster([sut.Scene.Pins.Single()]));
        Assert.That(sut.SelectedRoom!.IsBookmarked, Is.True);
    }

    private static RoomCardDto SampleRoom(string id, bool isFavourite) => new(
        id, $"Room {id}", 2_500_000, 25, RoomType.BoardingRoom, 1.0, true,
        ListingStatus.Available, null, 21.5851, 105.8066, null, isFavourite);

    private static RoomDetailDto SampleDetail(string id, bool isFavourite) => new(
        Id: id,
        Title: $"Room {id}",
        Description: "Desc",
        RoomType: RoomType.BoardingRoom,
        Status: ListingStatus.Available,
        IsVerified: true,
        MonthlyRentVnd: 2_500_000,
        DepositVnd: 2_500_000,
        AreaM2: 25,
        MaxOccupants: 2,
        Furnishing: Furnishing.Full,
        AvailableFrom: null,
        Address: new AddressDto("Address", "Quyet Thang", "Thai Nguyen"),
        Location: new GeoPointDto(21.5851, 105.8066),
        DistanceKm: 1.0,
        Utilities: new UtilitiesView(3500, 100000, WaterPriceUnit.PerPerson, 0, 50000, null, 2_950_000),
        Amenities: [Amenity.Wifi],
        Safety: new SafetyDto(4, true, [SafetyFeature.Cctv]),
        HouseRules: null,
        Photos: [],
        Landlord: new LandlordContactDto("ll-1", "Landlord", true, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), null, null),
        IsFavourite: isFavourite,
        PublishedAtUtc: DateTime.UtcNow.AddDays(-5),
        LastUpdatedAtUtc: DateTime.UtcNow);

    private static IHouseRulesAcknowledgement CreateSeenAcknowledgement()
    {
        var acknowledgement = Substitute.For<IHouseRulesAcknowledgement>();
        acknowledgement.HasSeen(Arg.Any<string>()).Returns(true);
        return acknowledgement;
    }

    private sealed class ManualDelayProvider : IDelayProvider
    {
        public Task DelayAsync(TimeSpan delay, CancellationToken ct = default)
        {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            ct.Register(() => tcs.TrySetCanceled(ct));
            return tcs.Task;
        }
    }
}
