using System.Globalization;
using System.Net;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NUnit.Framework;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Abstractions.Rooms;
using RoomToRentRadar.Client.Adapters.Mocks;
using RoomToRentRadar.Client.Adapters.Session;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Pages.Controls.RoomDetail.Models;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Device.Core;
using RoomToRentRadar.Services.Favourites.Core;
using RoomToRentRadar.Services.Maps.Core;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.PageModels;

[TestFixture]
public class RoomDetailPageModelTests
{
    private IRoomDetailGateway _roomDetailGateway = null!;
    private IRoomTravelTimesGateway _roomTravelTimesGateway = null!;
    private ISessionStore _sessionStore = null!;
    private INavigationService _navigation = null!;
    private IDeviceActions _deviceActions = null!;
    private IHouseRulesAcknowledgement _houseRulesAcknowledgement = null!;
    private IFavouriteGateway _favouriteGateway = null!;
    private RoomDetailPageModel _sut = null!;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));

        _roomDetailGateway = Substitute.For<IRoomDetailGateway>();
        _roomTravelTimesGateway = Substitute.For<IRoomTravelTimesGateway>();
        _sessionStore = Substitute.For<ISessionStore>();
        _navigation = Substitute.For<INavigationService>();
        _deviceActions = Substitute.For<IDeviceActions>();
        _houseRulesAcknowledgement = Substitute.For<IHouseRulesAcknowledgement>();
        _houseRulesAcknowledgement.HasSeen(Arg.Any<string>()).Returns(true);
        _favouriteGateway = Substitute.For<IFavouriteGateway>();

        _sessionStore.HasValidTokenAsync().Returns(false);
        _sessionStore.GetCachedUserProfileAsync().Returns((UserProfileDto?)null);

        _sut = new RoomDetailPageModel(_roomDetailGateway, _roomTravelTimesGateway, _sessionStore, _navigation, _deviceActions, _houseRulesAcknowledgement, _favouriteGateway)
        {
            RoomId = "room-test-1",
            CampusId = "ictu",
            CampusName = "ICTU"
        };
    }

    [TearDown]
    public void TearDown()
    {
        _sut?.Dispose();
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
    }

    [Test]
    public async Task InitializeAsync_WhenRoomIsAvailable_PopulatesDetailsAndAllSections()
    {
        // Arrange
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: new DateOnly(2099, 12, 1),
            distanceKm: 1.2,
            landlordPhone: null); // Hidden for guests (BR-CNT-01)

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        _roomTravelTimesGateway.GetRoomTravelTimesAsync("room-test-1", "ictu").Returns(new TravelTimesDto(
            CampusId: "ICTU",
            StraightLineDistanceKm: 1.2,
            IsFallback: false,
            Items:
            [
                new TravelTimeItemDto(TravelMode.Motorbike, 1850, 480, false),
                new TravelTimeItemDto(TravelMode.Bus, 1850, 1140, true),
                new TravelTimeItemDto(TravelMode.Walking, 1500, 1500, false)
            ]));

        // Act
        await _sut.InitializeAsync();

        // Assert - Basic State
        Assert.That(_sut.IsLoading, Is.False);
        Assert.That(_sut.HasError, Is.False);
        Assert.That(_sut.IsNotFound, Is.False);
        Assert.That(_sut.IsContentVisible, Is.True);
        Assert.That(_sut.IsAvailable, Is.True);
        Assert.That(_sut.IsUnavailable, Is.False);

        // Assert - Header & Pricing
        Assert.That(_sut.Title, Is.EqualTo("Private room with balcony near ICTU"));
        Assert.That(_sut.PriceFormatted, Is.EqualTo("2.5M"));
        Assert.That(_sut.PeriodFormatted, Is.EqualTo("/mo"));
        Assert.That(_sut.DepositFormatted, Is.EqualTo("Deposit 2.5M VND (1 month)"));
        Assert.That(_sut.StatusBadgeText, Is.EqualTo("Verified · Available"));

        // Assert - Key Facts (6 cards grouped into 2 rows of 3)
        Assert.That(_sut.KeyFacts, Has.Count.EqualTo(6));
        Assert.That(_sut.KeyFactRows, Has.Count.EqualTo(2));
        Assert.That(_sut.KeyFactRows[0].First.Value, Is.EqualTo("25 m²"));
        Assert.That(_sut.KeyFactRows[0].Second!.Value, Is.EqualTo("Boarding room"));
        Assert.That(_sut.KeyFactRows[0].Third!.Value, Is.EqualTo("2 people"));
        Assert.That(_sut.KeyFactRows[1].First.Value, Is.EqualTo("Full"));
        Assert.That(_sut.KeyFactRows[1].Second!.Value, Is.EqualTo("1 Dec 2099"));
        Assert.That(_sut.KeyFactRows[1].Third!.Value, Is.EqualTo("1.2 km"));
        Assert.That(_sut.KeyFacts[0].Value, Is.EqualTo("25 m²"));
        Assert.That(_sut.KeyFacts[1].Value, Is.EqualTo("Boarding room"));
        Assert.That(_sut.KeyFacts[2].Value, Is.EqualTo("2 people"));
        Assert.That(_sut.KeyFacts[3].Value, Is.EqualTo("Full"));
        Assert.That(_sut.KeyFacts[4].Value, Is.EqualTo("1 Dec 2099"));
        Assert.That(_sut.KeyFacts[5].Value, Is.EqualTo("1.2 km"));

        // Assert - Monthly Costs (5 breakdown rows + estimated total)
        Assert.That(_sut.CostBreakdownRows, Has.Count.EqualTo(5));
        Assert.That(_sut.CostBreakdownRows[0].ValueFormatted, Is.EqualTo("2,500,000 ₫")); // Rent
        Assert.That(_sut.CostBreakdownRows[1].ValueFormatted, Is.EqualTo("3,500 ₫ / kWh")); // Electricity
        Assert.That(_sut.CostBreakdownRows[2].ValueFormatted, Is.EqualTo("100,000 ₫ / person")); // Water
        Assert.That(_sut.CostBreakdownRows[3].ValueFormatted, Is.EqualTo("Included")); // Internet
        Assert.That(_sut.CostBreakdownRows[4].ValueFormatted, Is.EqualTo("50,000 ₫")); // Parking
        Assert.That(_sut.EstimatedTotalFormatted, Is.EqualTo("~2.95M/mo"));

        // Assert - Amenities (11 provided, top 8 displayed initially)
        Assert.That(_sut.AmenitiesDisplayList, Has.Count.EqualTo(8));
        Assert.That(_sut.HasMoreAmenities, Is.True);
        Assert.That(_sut.SeeAllAmenitiesText, Is.EqualTo("See all 11 amenities"));

        // Assert - Safety
        Assert.That(_sut.SafetyScoreFormatted, Is.EqualTo("4/5 · Verified"));
        Assert.That(_sut.SafetyChecklist, Has.Count.EqualTo(5));

        // Assert - House Rules
        Assert.That(_sut.HouseRulesList, Has.Count.EqualTo(7));
        Assert.That(_sut.HouseRulesList[0].Title, Is.EqualTo("Quiet hours"));
        Assert.That(_sut.HouseRulesList[0].Detail, Is.EqualTo("22:00 – 06:00"));
        Assert.That(_sut.HouseRulesList[1].Title, Is.EqualTo("Curfew"));
        Assert.That(_sut.HouseRulesList[1].Detail, Is.EqualTo("23:30 (gate closes)"));
        Assert.That(_sut.HouseRulesList[2].Title, Is.EqualTo("Guests"));
        Assert.That(_sut.HouseRulesList[2].Detail, Is.EqualTo("Daytime only"));
        Assert.That(_sut.HouseRulesList[3].Title, Is.EqualTo("Cooking"));
        Assert.That(_sut.HouseRulesList[3].Detail, Is.EqualTo("Shared kitchen only"));
        Assert.That(_sut.HouseRulesList[4].Title, Is.EqualTo("Parking"));
        Assert.That(_sut.HouseRulesList[4].Detail, Is.EqualTo("Motorbikes in the yard, one per room"));
        Assert.That(_sut.HouseRulesList[5].Title, Is.EqualTo("Pets"));
        Assert.That(_sut.HouseRulesList[5].Detail, Is.EqualTo("Not allowed"));
        Assert.That(_sut.HouseRulesList[6].Title, Is.EqualTo("Smoking"));
        Assert.That(_sut.HouseRulesList[6].Detail, Is.EqualTo("Not allowed"));

        // Assert - Commute Times
        Assert.That(_sut.CommuteTimes, Has.Count.EqualTo(3));
        Assert.That(_sut.HasTravelTimes, Is.True);
        Assert.That(_sut.IsCommuteFallback, Is.False);
        Assert.That(_sut.CommuteTimes[0].Mode, Is.EqualTo(TravelMode.Motorbike));
        Assert.That(_sut.CommuteTimes[0].TimeFormatted, Is.EqualTo("8 mins"));
        Assert.That(_sut.CommuteTimes[0].DistanceFormatted, Is.EqualTo("1.9 km"));
        Assert.That(_sut.CommuteTimes[1].Mode, Is.EqualTo(TravelMode.Bus));
        Assert.That(_sut.CommuteTimes[1].TimeFormatted, Is.EqualTo("~19 mins"));
        Assert.That(_sut.CommuteTimes[2].Mode, Is.EqualTo(TravelMode.Walking));
        Assert.That(_sut.CommuteTimes[2].TimeFormatted, Is.EqualTo("25 mins"));
        Assert.That(_sut.CommuteTimes[2].DistanceFormatted, Is.EqualTo("1.5 km"));

        // Assert - Landlord Contact Privacy for Guest (AC4 & BR-CNT-01)
        Assert.That(_sut.IsSignedIn, Is.False);
        Assert.That(_sut.LandlordName, Is.EqualTo("Nguyễn Thị Hoa"));
        Assert.That(_sut.LandlordInitials, Is.EqualTo("NH"));
        Assert.That(_sut.LandlordPhoneNumber, Is.Null);
        Assert.That(_sut.CanCall, Is.False);
    }

    [Test]
    public async Task InitializeAsync_WhenRoomIsUnavailable_LoadsSimilarRoomsAndSetsUnavailableBanner()
    {
        // Arrange (SCR-ROOM-01-UNAVAILABLE: Marked rented)
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Rented,
            isVerified: true,
            monthlyRent: 1800000,
            deposit: 1800000,
            areaM2: 18.0,
            maxOccupants: 1,
            furnishing: Furnishing.Basic,
            availableFrom: null,
            distanceKm: 1.6,
            landlordPhone: null);

        var similarRooms = new List<RoomCardDto>
        {
            new("sim-1", "Room near Tân Thịnh market", 1900000, 20.0, RoomType.BoardingRoom, 0.4, true, ListingStatus.Available, null, 21.588597, 105.808, DateTime.UtcNow, false),
            new("sim-2", "Boarding room, Bắc Sơn street", 1700000, 18.0, RoomType.BoardingRoom, 0.9, false, ListingStatus.Available, null, 21.593094, 105.808, DateTime.UtcNow, false)
        };

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        _roomDetailGateway.GetSimilarRoomsAsync("room-test-1", "ictu").Returns(similarRooms);

        // Act
        await _sut.InitializeAsync();

        // Assert
        Assert.That(_sut.IsAvailable, Is.False);
        Assert.That(_sut.IsUnavailable, Is.True);
        Assert.That(_sut.UnavailableBannerText, Does.Contain("This room is no longer available. It was marked as rented"));
        Assert.That(_sut.UnavailableSummaryFormatted, Is.EqualTo("1.8M/mo · 18 m² · Boarding room"));
        Assert.That(_sut.ContactDisabledText, Is.EqualTo("Contact is disabled for unavailable rooms"));
        Assert.That(_sut.SimilarRooms, Has.Count.EqualTo(2));
        Assert.That(_sut.SimilarRooms[0].Title, Is.EqualTo("Room near Tân Thịnh market"));
        Assert.That(_sut.SimilarRooms[0].PriceFormatted, Is.EqualTo("1.9M/mo"));
        Assert.That(_sut.SimilarRooms[0].DistanceFormatted, Is.EqualTo("0.4 km from this room"));
    }

    [Test]
    public async Task InitializeAsync_WhenRoomIsUnpublished_SetsGeneralUnavailableBannerAndClearsOnAvailable()
    {
        // Arrange
        var unpublishedRoom = CreateSampleRoom(
            status: ListingStatus.Unpublished,
            isVerified: true,
            monthlyRent: 2800000,
            deposit: 2800000,
            areaM2: 28.0,
            maxOccupants: 3,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.0,
            landlordPhone: null);

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(unpublishedRoom);
        _roomDetailGateway.GetSimilarRoomsAsync("room-test-1", "ictu").Returns(new List<RoomCardDto>
        {
            new("sim-1", "Similar", 2700000, 26.0, RoomType.BoardingRoom, 0.5, true, ListingStatus.Available, null, 21.5, 105.8, DateTime.UtcNow, false)
        });

        // Act
        await _sut.InitializeAsync();

        // Assert - Unpublished state
        Assert.That(_sut.IsUnavailable, Is.True);
        Assert.That(_sut.UnavailableBannerText, Is.EqualTo("This room is no longer available."));
        Assert.That(_sut.HasSimilarRooms, Is.True);

        // Act - Reload as Available room
        var availableRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.2,
            landlordPhone: null);
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(availableRoom);
        await _sut.InitializeAsync();

        // Assert - Stale similar rooms are cleared
        Assert.That(_sut.IsAvailable, Is.True);
        Assert.That(_sut.IsUnavailable, Is.False);
        Assert.That(_sut.HasSimilarRooms, Is.False);
        Assert.That(_sut.SimilarRooms, Is.Empty);
    }

    [Test]
    public async Task InitializeAsync_WhenRoomNotFound_SetsIsNotFound()
    {
        // Arrange
        _roomDetailGateway.GetRoomDetailAsync("missing-id", Arg.Any<string?>())
            .ThrowsAsync(new ApiException("Room not found", HttpStatusCode.NotFound));

        _sut.RoomId = "missing-id";

        // Act
        await _sut.InitializeAsync();

        // Assert
        Assert.That(_sut.IsNotFound, Is.True);
        Assert.That(_sut.HasError, Is.False);
        Assert.That(_sut.IsLoading, Is.False);
        Assert.That(_sut.IsContentVisible, Is.False);
        Assert.That(_sut.ErrorMessage, Is.EqualTo(AppResources.GetString("RoomDetail_NotFoundMessage")));
    }

    [Test]
    public async Task InitializeAsync_WhenGatewayThrowsGeneralException_SetsHasError()
    {
        // Arrange
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu")
            .ThrowsAsync(new InvalidOperationException("Network connection failed"));

        // Act
        await _sut.InitializeAsync();

        // Assert
        Assert.That(_sut.HasError, Is.True);
        Assert.That(_sut.IsNotFound, Is.False);
        Assert.That(_sut.IsLoading, Is.False);
        Assert.That(_sut.IsContentVisible, Is.False);
        Assert.That(_sut.ErrorMessage, Is.EqualTo(AppResources.GetString("Error_Unexpected")));
        Assert.That(_sut.ErrorMessage, Does.Not.Contain("Network connection failed"));
    }

    [Test]
    public async Task InitializeAsync_WhenUserIsSignedIn_RevealsLandlordPhone()
    {
        // Arrange
        _sessionStore.HasValidTokenAsync().Returns(true);

        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.0,
            landlordPhone: "0912345678");

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        _roomTravelTimesGateway.GetRoomTravelTimesAsync("room-test-1", "ictu").Returns(new TravelTimesDto(
            CampusId: "ICTU",
            StraightLineDistanceKm: 1.2,
            IsFallback: false,
            Items:
            [
                new TravelTimeItemDto(TravelMode.Motorbike, 1850, 480, false),
                new TravelTimeItemDto(TravelMode.Bus, 1850, 1140, true),
                new TravelTimeItemDto(TravelMode.Walking, 1500, 1500, false)
            ]));

        // Act
        await _sut.InitializeAsync();

        // Assert
        Assert.That(_sut.IsSignedIn, Is.True);
        Assert.That(_sut.LandlordPhoneNumber, Is.EqualTo("0912345678"));
        Assert.That(_sut.CanCall, Is.True);
        Assert.That(_sut.CanZalo, Is.True);
        Assert.That(_sut.LandlordZaloUrl, Is.EqualTo("https://zalo.me/0912345678"));
    }

    [Test]
    public async Task ToggleAllAmenities_ExpandsToAllAndCollapsesToEight()
    {
        // Arrange
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.0,
            landlordPhone: null);

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        await _sut.InitializeAsync();

        Assert.That(_sut.AmenitiesDisplayList, Has.Count.EqualTo(8));
        Assert.That(_sut.AmenityRows, Has.Count.EqualTo(4));
        Assert.That(_sut.IsAllAmenitiesExpanded, Is.False);

        // Act 1 - Expand
        _sut.ToggleAllAmenities();

        // Assert 1
        Assert.That(_sut.IsAllAmenitiesExpanded, Is.True);
        Assert.That(_sut.AmenitiesDisplayList, Has.Count.EqualTo(11));
        Assert.That(_sut.AmenityRows, Has.Count.EqualTo(6));
        Assert.That(_sut.SeeAllAmenitiesText, Is.EqualTo("Collapse amenities"));

        // Act 2 - Collapse
        _sut.ToggleAllAmenities();

        // Assert 2
        Assert.That(_sut.IsAllAmenitiesExpanded, Is.False);
        Assert.That(_sut.AmenitiesDisplayList, Has.Count.EqualTo(8));
        Assert.That(_sut.AmenityRows, Has.Count.EqualTo(4));
        Assert.That(_sut.SeeAllAmenitiesText, Is.EqualTo("See all 11 amenities"));
    }

    [Test]
    public async Task CallLandlordAsync_WhenGuest_PromptsSignInAndNavigatesToLogin()
    {
        // Arrange
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.0,
            landlordPhone: null);

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        await _sut.InitializeAsync();

        _deviceActions
            .DisplayAlertAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>())
            .Returns(true);

        // Act
        await _sut.CallLandlordAsync();

        // Assert
        await _deviceActions.Received(1).DisplayAlertAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>());
        await _navigation.Received(1).GoToAsync("//login");
    }

    [Test]
    public async Task CallLandlordAsync_WhenSignedIn_InvokesPhoneDialer()
    {
        // Arrange
        _sessionStore.HasValidTokenAsync().Returns(true);

        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.0,
            landlordPhone: "0912345678");

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        await _sut.InitializeAsync();

        // Act
        await _sut.CallLandlordAsync();

        // Assert
        await _deviceActions.Received(1).DialPhoneAsync("0912345678");
    }

    [Test]
    public async Task OpenZaloAsync_WhenSignedIn_InvokesLauncherWithZaloUrl()
    {
        // Arrange
        _sessionStore.HasValidTokenAsync().Returns(true);

        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.0,
            landlordPhone: "0912345678");

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        await _sut.InitializeAsync();

        // Act
        await _sut.OpenZaloAsync();

        // Assert
        await _deviceActions.Received(1).OpenUriAsync("https://zalo.me/0912345678");
    }

    [Test]
    public async Task ToggleFavouriteAsync_WhenSignedIn_TogglesStateAndCallsGateway()
    {
        // Arrange
        _sessionStore.HasValidTokenAsync().Returns(true);

        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.0,
            landlordPhone: "0912345678");

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        await _sut.InitializeAsync();

        Assert.That(_sut.IsFavourite, Is.False);

        // Act 1 - Add favourite
        await _sut.ToggleFavouriteAsync();

        // Assert 1
        Assert.That(_sut.IsFavourite, Is.True);
        await _favouriteGateway.Received(1).AddFavouriteAsync("room-test-1");

        // Act 2 - Remove favourite
        await _sut.ToggleFavouriteAsync();

        // Assert 2
        Assert.That(_sut.IsFavourite, Is.False);
        await _favouriteGateway.Received(1).RemoveFavouriteAsync("room-test-1");
    }

    [Test]
    public async Task ToggleFavouriteAsync_WhenGatewayThrows_RollsBackState()
    {
        // Arrange
        _sessionStore.HasValidTokenAsync().Returns(true);

        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.0,
            landlordPhone: "0912345678");

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        await _sut.InitializeAsync();

        _favouriteGateway.AddFavouriteAsync("room-test-1")
            .ThrowsAsync(new InvalidOperationException("Gateway timeout"));

        // Act
        await _sut.ToggleFavouriteAsync();

        // Assert - Rolled back to false
        Assert.That(_sut.IsFavourite, Is.False);
    }

    [Test]
    public async Task SelectSimilarRoomAsync_NavigatesToRoomDetailRoute()
    {
        // Act
        await _sut.SelectSimilarRoomAsync("sim-999");

        // Assert
        await _navigation.Received(1).GoToAsync($"{AppRoutes.RoomDetail}?roomId=sim-999&campusId=ictu");
    }

    [Test]
    public async Task SelectSimilarRoomAsync_WhenCampusIdIsNull_OmitsCampusQueryParameter()
    {
        _sut.CampusId = null;

        await _sut.SelectSimilarRoomAsync("sim-999");

        await _navigation.Received(1).GoToAsync($"{AppRoutes.RoomDetail}?roomId=sim-999");
    }

    [Test]
    public async Task ReportListingAsync_WhenTapped_NavigatesToReportRoute()
    {
        // Arrange
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.0,
            landlordPhone: null);

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        await _sut.InitializeAsync();

        // Act
        await _sut.ReportListingAsync();

        // Assert
        await _navigation.Received(1).GoToAsync($"{AppRoutes.RoomReport}?roomId=room-test-1&landlordId=landlord-1");
    }

    [Test]
    public async Task InitializeAsync_WhenTravelTimesThrowsTaskCanceledException_ShowsStraightLineFallbackWithoutPageError()
    {
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.2,
            landlordPhone: null);

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        _roomTravelTimesGateway.GetRoomTravelTimesAsync("room-test-1", "ictu").Throws(new TaskCanceledException("Body read timed out"));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasError, Is.False);
            Assert.That(_sut.IsContentVisible, Is.True);
            Assert.That(_sut.HasTravelTimes, Is.False);
            Assert.That(_sut.IsCommuteFallback, Is.True);
            Assert.That(_sut.StraightLineNotice, Does.Contain("1.2 km"));
        });
    }

    [Test]
    public async Task InitializeAsync_WhenSimilarRoomsThrowsTaskCanceledException_StillLoadsTravelTimesWithoutPageError()
    {
        var rentedRoom = CreateSampleRoom(
            status: ListingStatus.Rented,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 0.8,
            landlordPhone: null);

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(rentedRoom);
        _roomDetailGateway.GetSimilarRoomsAsync("room-test-1", "ictu").Throws(new TaskCanceledException("Body read timed out"));
        _roomTravelTimesGateway.GetRoomTravelTimesAsync("room-test-1", "ictu").Returns(CreateSampleTravelTimes("ICTU", 0.8));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasError, Is.False);
            Assert.That(_sut.IsContentVisible, Is.True);
            Assert.That(_sut.HasSimilarRooms, Is.False);
            Assert.That(_sut.HasTravelTimes, Is.True);
        });
    }

    [Test]
    public async Task ToggleFavouriteAsync_WhenGatewayThrowsTaskCanceledException_RollsBackWithoutThrowing()
    {
        _sessionStore.HasValidTokenAsync().Returns(true);
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.0,
            landlordPhone: null);

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        _favouriteGateway.AddFavouriteAsync("room-test-1").Throws(new TaskCanceledException("Timed out"));
        await _sut.InitializeAsync();

        Assert.DoesNotThrowAsync(() => _sut.ToggleFavouriteAsync());
        Assert.That(_sut.IsFavourite, Is.False);
    }

    [TestCase(ListingStatus.Rented)]
    [TestCase(ListingStatus.Unpublished)]
    public async Task ReportListingAsync_WhenRoomIsUnavailable_StillNavigatesToReportRoute(ListingStatus status)
    {
        // Arrange (US12 AC1: report action available on every viewable listing)
        var testRoom = CreateSampleRoom(
            status: status,
            isVerified: true,
            monthlyRent: 1800000,
            deposit: 1800000,
            areaM2: 18.0,
            maxOccupants: 1,
            furnishing: Furnishing.Basic,
            availableFrom: null,
            distanceKm: 1.6,
            landlordPhone: null);

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        await _sut.InitializeAsync();

        // Act
        await _sut.ReportListingAsync();

        // Assert
        Assert.That(_sut.IsUnavailable, Is.True);
        await _navigation.Received(1).GoToAsync($"{AppRoutes.RoomReport}?roomId=room-test-1&landlordId=landlord-1");
    }

    [Test]
    public async Task ReportListingAsync_WhenRoomIsNull_DoesNotNavigateOrThrow()
    {
        // Act
        await _sut.ReportListingAsync();

        // Assert
        await _navigation.DidNotReceiveWithAnyArgs().GoToAsync(default!);
    }

    [Test]
    public async Task ReportListingAsync_WhenRoomDtoIdIsWhitespace_FallsBackToQueryRoomId()
    {
        // Arrange
        _sut.RoomId = "room-fallback-1";
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.0,
            landlordPhone: null) with
        {
            Id = "   "
        };

        _roomDetailGateway.GetRoomDetailAsync("room-fallback-1", "ictu").Returns(testRoom);
        await _sut.InitializeAsync();

        // Act
        await _sut.ReportListingAsync();

        // Assert
        await _navigation.Received(1).GoToAsync($"{AppRoutes.RoomReport}?roomId=room-fallback-1&landlordId=landlord-1");
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public async Task ReportListingAsync_WhenBothRoomDtoIdAndQueryRoomIdAreMissing_DoesNotNavigateOrThrow(string? missingId)
    {
        // Arrange
        _sut.RoomId = missingId ?? string.Empty;
        _sut.Room = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.0,
            landlordPhone: null) with
        {
            Id = missingId!
        };

        // Act
        await _sut.ReportListingAsync();

        // Assert
        await _navigation.DidNotReceiveWithAnyArgs().GoToAsync(default!);
    }

    [Test]
    public async Task ReportListingAsync_WhenRoomIdContainsSpecialCharacters_EscapesQueryParameter()
    {
        // Arrange
        const string rawId = "room/a&b=1";
        _sut.RoomId = rawId;
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.0,
            landlordPhone: null) with
        {
            Id = rawId
        };

        _roomDetailGateway.GetRoomDetailAsync(rawId, "ictu").Returns(testRoom);
        await _sut.InitializeAsync();

        // Act
        await _sut.ReportListingAsync();

        // Assert
        await _navigation.Received(1).GoToAsync($"{AppRoutes.RoomReport}?roomId={Uri.EscapeDataString(rawId)}&landlordId=landlord-1");
    }

    [Test]
    public async Task ReportListingAsync_WhenNavigationThrows_DoesNotCrashAndAllowsRetry()
    {
        // Arrange
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.0,
            landlordPhone: null);

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        await _sut.InitializeAsync();

        _navigation.GoToAsync(Arg.Any<string>())
            .Returns(
                _ => Task.FromException(new InvalidOperationException("Shell not ready")),
                _ => Task.CompletedTask);

        // Act
        await _sut.ReportListingAsync();
        await _sut.ReportListingAsync();

        // Assert
        await _navigation.Received(2).GoToAsync($"{AppRoutes.RoomReport}?roomId=room-test-1&landlordId=landlord-1");
    }

    [Test]
    public async Task ReportListingAsync_WhenCalledConcurrently_NavigatesOnlyOnce()
    {
        // Arrange
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.0,
            landlordPhone: null);

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        await _sut.InitializeAsync();

        var pendingNavigation = new TaskCompletionSource();
        _navigation.GoToAsync(Arg.Any<string>()).Returns(_ => pendingNavigation.Task);

        // Act
        var firstTap = _sut.ReportListingAsync();
        var secondTap = _sut.ReportListingAsync();
        pendingNavigation.SetResult();
        await Task.WhenAll(firstTap, secondTap);

        // Assert
        await _navigation.Received(1).GoToAsync($"{AppRoutes.RoomReport}?roomId=room-test-1&landlordId=landlord-1");
    }

    [Test]
    public async Task CultureChange_ToVietnamese_UpdatesAllLocalizedStrings()
    {
        // Arrange
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.2,
            landlordPhone: null);

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        await _sut.InitializeAsync();

        Assert.That(_sut.StatusBadgeText, Is.EqualTo("Verified · Available"));

        // Act - Switch culture to Vietnamese
        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        // Assert
        Assert.That(_sut.StatusBadgeText, Is.EqualTo("Đã xác minh · Còn phòng"));
        Assert.That(_sut.PeriodFormatted, Is.EqualTo("/tháng"));
        Assert.That(_sut.KeyFacts[0].Label, Is.EqualTo("Diện tích"));
        Assert.That(_sut.KeyFacts[1].Label, Is.EqualTo("Loại phòng"));
        Assert.That(_sut.HouseRulesList[0].Title, Is.EqualTo("Giờ yên tĩnh"));
        Assert.That(_sut.HouseRulesList[1].Title, Is.EqualTo("Giờ giới nghiêm"));
    }

    [Test]
    public async Task PopulateMonthlyCosts_WithVariousUnits_FormatsWaterAndElectricityCorrectly()
    {
        // Arrange
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2000000,
            deposit: 2000000,
            areaM2: 20.0,
            maxOccupants: 1,
            furnishing: Furnishing.Basic,
            availableFrom: null,
            distanceKm: 1.0,
            landlordPhone: null) with
        {
            Utilities = new UtilitiesView(
                ElectricityPriceVndPerKwh: null,
                WaterPriceVnd: 15000,
                WaterPriceUnit: WaterPriceUnit.PerCubicMeter,
                InternetFeeVnd: 50000,
                ParkingFeeVnd: null,
                OtherFeesNote: null,
                EstimatedMonthlyTotalVnd: 2200000)
        };

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        _roomTravelTimesGateway.GetRoomTravelTimesAsync("room-test-1", "ictu").Returns(new TravelTimesDto(
            CampusId: "ICTU",
            StraightLineDistanceKm: 1.2,
            IsFallback: false,
            Items:
            [
                new TravelTimeItemDto(TravelMode.Motorbike, 1850, 480, false),
                new TravelTimeItemDto(TravelMode.Bus, 1850, 1140, true),
                new TravelTimeItemDto(TravelMode.Walking, 1500, 1500, false)
            ]));

        // Act
        await _sut.InitializeAsync();

        // Assert
        Assert.That(_sut.CostBreakdownRows[1].ValueFormatted, Is.EqualTo("Included")); // Electricity null -> Included
        Assert.That(_sut.CostBreakdownRows[2].ValueFormatted, Is.EqualTo("15,000 ₫ / m³")); // Water per m3
        Assert.That(_sut.CostBreakdownRows[3].ValueFormatted, Is.EqualTo("50,000 ₫")); // Internet
        Assert.That(_sut.CostBreakdownRows[4].ValueFormatted, Is.EqualTo("Free")); // Parking null -> Free
    }

    [Test]
    public async Task PopulateSafety_WithUnverifiedAndPartialFeatures_FormatsScoreAndChecklist()
    {
        // Arrange
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: false,
            monthlyRent: 2000000,
            deposit: 2000000,
            areaM2: 20.0,
            maxOccupants: 1,
            furnishing: Furnishing.Basic,
            availableFrom: null,
            distanceKm: 1.0,
            landlordPhone: null) with
        {
            Safety = new SafetyDto(2, false, [SafetyFeature.Cctv, SafetyFeature.FireSafety])
        };

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        _roomTravelTimesGateway.GetRoomTravelTimesAsync("room-test-1", "ictu").Returns(new TravelTimesDto(
            CampusId: "ICTU",
            StraightLineDistanceKm: 1.2,
            IsFallback: false,
            Items:
            [
                new TravelTimeItemDto(TravelMode.Motorbike, 1850, 480, false),
                new TravelTimeItemDto(TravelMode.Bus, 1850, 1140, true),
                new TravelTimeItemDto(TravelMode.Walking, 1500, 1500, false)
            ]));

        // Act
        await _sut.InitializeAsync();

        // Assert
        Assert.That(_sut.SafetyScoreFormatted, Is.EqualTo("2/5 · Unverified"));
        Assert.That(_sut.IsSafetyVerified, Is.False);
        Assert.That(_sut.SafetyChecklist, Has.Count.EqualTo(5));
        Assert.That(_sut.SafetyChecklist[0].IsVerified, Is.True); // CCTV
        Assert.That(_sut.SafetyChecklist[1].IsVerified, Is.False); // Secure entrance
        Assert.That(_sut.SafetyChecklist[2].IsVerified, Is.True); // Fire safety
    }

    [Test]
    public async Task PopulateSafety_WhenScoreIsZero_KeepsZeroAndDoesNotDefaultToFour()
    {
        // Arrange (BR-LST-08: zero safety score must never be inflated to 4/5)
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2000000,
            deposit: 2000000,
            areaM2: 20.0,
            maxOccupants: 1,
            furnishing: Furnishing.Basic,
            availableFrom: null,
            distanceKm: 1.0,
            landlordPhone: null) with
        {
            Safety = new SafetyDto(0, false, [])
        };

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        _roomTravelTimesGateway.GetRoomTravelTimesAsync("room-test-1", "ictu").Returns(CreateSampleTravelTimes("ICTU", 1.2));

        // Act
        await _sut.InitializeAsync();

        // Assert
        Assert.That(_sut.SafetyScoreFormatted, Is.EqualTo("0/5 · Unverified"));
        Assert.That(_sut.IsSafetyVerified, Is.False);
    }

    [Test]
    public async Task PopulateDescription_WhenAvailableAndNonEmpty_SetsShowDescriptionTrue()
    {
        // Arrange (US02 AC1)
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.2,
            landlordPhone: null);

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        _roomTravelTimesGateway.GetRoomTravelTimesAsync("room-test-1", "ictu").Returns(CreateSampleTravelTimes("ICTU", 1.2));

        // Act - Available with description
        await _sut.InitializeAsync();
        Assert.That(_sut.Description, Is.EqualTo("Beautiful spacious room with full natural light and private balcony."));
        Assert.That(_sut.HasDescription, Is.True);
        Assert.That(_sut.ShowDescription, Is.True);

        // Act - Available with blank description
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom with { Description = "   " });
        await _sut.InitializeAsync();
        Assert.That(_sut.HasDescription, Is.False);
        Assert.That(_sut.ShowDescription, Is.False);

        // Act - Unavailable hides description
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom with { Status = ListingStatus.Rented });
        await _sut.InitializeAsync();
        Assert.That(_sut.ShowDescription, Is.False);
    }

    [Test]
    public async Task RefreshAsync_DoesNotShowLoadingSkeletonAndResetsIsBusy()
    {
        // Arrange
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.2,
            landlordPhone: null);

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        _roomTravelTimesGateway.GetRoomTravelTimesAsync("room-test-1", "ictu").Returns(CreateSampleTravelTimes("ICTU", 1.2));
        await _sut.InitializeAsync();

        var seenIsLoadingTrue = false;
        _sut.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RoomDetailPageModel.IsLoading) && _sut.IsLoading)
            {
                seenIsLoadingTrue = true;
            }
        };

        // Act
        await _sut.RefreshAsync();

        // Assert
        Assert.That(seenIsLoadingTrue, Is.False);
        Assert.That(_sut.IsLoading, Is.False);
        Assert.That(_sut.IsBusy, Is.False);
    }

    [Test]
    public async Task PopulateHouseRules_WhenNullOrPartial_HandlesGracefully()
    {
        // Arrange
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2000000,
            deposit: 2000000,
            areaM2: 20.0,
            maxOccupants: 1,
            furnishing: Furnishing.Basic,
            availableFrom: null,
            distanceKm: 1.0,
            landlordPhone: null) with
        {
            HouseRules = null
        };

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        _roomTravelTimesGateway.GetRoomTravelTimesAsync("room-test-1", "ictu").Returns(new TravelTimesDto(
            CampusId: "ICTU",
            StraightLineDistanceKm: 1.2,
            IsFallback: false,
            Items:
            [
                new TravelTimeItemDto(TravelMode.Motorbike, 1850, 480, false),
                new TravelTimeItemDto(TravelMode.Bus, 1850, 1140, true),
                new TravelTimeItemDto(TravelMode.Walking, 1500, 1500, false)
            ]));

        // Act
        await _sut.InitializeAsync();

        // Assert
        Assert.That(_sut.HasHouseRules, Is.False);
        Assert.That(_sut.HouseRulesList, Is.Empty);
    }

    [Test]
    public async Task HeroGallery_PhotoNavigationAnd360Indicator()
    {
        // Arrange
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2000000,
            deposit: 2000000,
            areaM2: 20.0,
            maxOccupants: 1,
            furnishing: Furnishing.Basic,
            availableFrom: null,
            distanceKm: 1.0,
            landlordPhone: null);

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        _roomTravelTimesGateway.GetRoomTravelTimesAsync("room-test-1", "ictu").Returns(new TravelTimesDto(
            CampusId: "ICTU",
            StraightLineDistanceKm: 1.2,
            IsFallback: false,
            Items:
            [
                new TravelTimeItemDto(TravelMode.Motorbike, 1850, 480, false),
                new TravelTimeItemDto(TravelMode.Bus, 1850, 1140, true),
                new TravelTimeItemDto(TravelMode.Walking, 1500, 1500, false)
            ]));

        // Act
        await _sut.InitializeAsync();

        // Assert
        Assert.That(_sut.HasPhotos, Is.True);
        Assert.That(_sut.Is360Available, Is.True);
        Assert.That(_sut.PhotoCounterText, Is.EqualTo("1 / 2"));
        Assert.That(_sut.CurrentPhotoIndexZeroBased, Is.EqualTo(0));
        Assert.That(_sut.HeroCoverUrl, Is.EqualTo("orig1.jpg"));

        // Act - Swipe to second photo in CarouselView
        _sut.CurrentPhotoIndexZeroBased = 1;

        // Assert - Counter updates to 2 / 2
        Assert.That(_sut.CurrentPhotoIndex, Is.EqualTo(2));
        Assert.That(_sut.PhotoCounterText, Is.EqualTo("2 / 2"));
    }

    [Test]
    public async Task Open360ViewAsync_WhenTapped_NavigatesToGalleryInPanoramaMode()
    {
        // Act
        await _sut.Open360ViewAsync();

        // Assert
        await _navigation.Received(1).GoToAsync("room/gallery?roomId=room-test-1&campusId=ictu&mode=panorama");
    }

    [Test]
    public async Task OpenGalleryAsync_WhenTapped_NavigatesToGalleryAtCurrentPhoto()
    {
        // Act
        await _sut.OpenGalleryAsync();

        // Assert
        await _navigation.Received(1).GoToAsync("room/gallery?roomId=room-test-1&campusId=ictu&index=1");
    }

    [Test]
    public async Task ShareListingAsync_WhenTapped_InvokesDeviceShareWithTitleAndPrice()
    {
        // Arrange
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.0,
            landlordPhone: null);

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        await _sut.InitializeAsync();

        // Act
        await _sut.ShareListingAsync();

        // Assert
        await _deviceActions.Received(1).ShareTextAsync(
            "Private room with balcony near ICTU",
            Arg.Is<string>(text =>
                text.Contains("Private room with balcony near ICTU", StringComparison.Ordinal) &&
                text.Contains("2,500,000 ₫", StringComparison.Ordinal)));
    }

    [Test]
    public async Task GoBackAsync_WhenTapped_NavigatesBack()
    {
        // Act
        await _sut.GoBackAsync();

        // Assert
        await _navigation.Received(1).GoBackAsync();
    }

    [Test]
    public async Task MessageLandlordAsync_WhenSignedIn_NavigatesToMessagesRoute()
    {
        // Arrange
        _sessionStore.HasValidTokenAsync().Returns(true);

        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.0,
            landlordPhone: "0912345678");

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        await _sut.InitializeAsync();

        // Act
        await _sut.MessageLandlordAsync();

        // Assert
        await _navigation.Received(1).GoToAsync("chat/conversation?roomId=room-test-1");
    }

    [Test]
    public async Task MessageLandlordAsync_WhenGuest_PromptsSignIn()
    {
        // Arrange
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.0,
            landlordPhone: null);

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        await _sut.InitializeAsync();

        _deviceActions
            .DisplayAlertAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>())
            .Returns(false);

        // Act
        await _sut.MessageLandlordAsync();

        // Assert
        await _deviceActions.Received(1).DisplayAlertAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>());
    }

    [Test]
    public async Task EmptyRoomId_SetsIsNotFoundImmediately()
    {
        // Arrange
        _sut.RoomId = "   ";

        // Act
        await _sut.InitializeAsync();

        // Assert
        Assert.That(_sut.IsNotFound, Is.True);
        Assert.That(_sut.IsLoading, Is.False);
        Assert.That(_sut.IsContentVisible, Is.False);
    }

    [Test]
    public async Task Dispose_UnsubscribesFromLocalizedStrings_NoLongerUpdatesOnCultureChange()
    {
        // Arrange
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.0,
            landlordPhone: null);

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        await _sut.InitializeAsync();
        Assert.That(_sut.StatusBadgeText, Is.EqualTo("Verified · Available"));

        // Act - Dispose the ViewModel
        _sut.Dispose();

        // Change culture to Vietnamese
        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        // Assert - Badge text must NOT update because handler was unsubscribed on Dispose
        Assert.That(_sut.StatusBadgeText, Is.EqualTo("Verified · Available"));
    }

    [Test]
    public async Task PreviewUnavailableDemoAsync_NavigatesToRentedSeedRoom()
    {
        await _sut.PreviewUnavailableDemoAsync();

        await _navigation.Received(1).GoToAsync($"{AppRoutes.RoomDetail}?roomId=seed-da-thue&campusId=ictu");
    }

    [Test]
    public void IsGuest_WhenSignedInChanges_UpdatesCorrectly()
    {
        // Assert initial guest state
        Assert.That(_sut.IsSignedIn, Is.False);
        Assert.That(_sut.IsGuest, Is.True);

        // Act & Assert when user is signed in
        _sut.IsSignedIn = true;
        Assert.That(_sut.IsGuest, Is.False);

        // Act & Assert when user signs out
        _sut.IsSignedIn = false;
        Assert.That(_sut.IsGuest, Is.True);
    }

    [Test]
    public async Task PromptSignInAsync_WhenAccepted_NavigatesToLogin()
    {
        // Arrange
        _deviceActions
            .DisplayAlertAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>())
            .Returns(true);

        // Act
        await _sut.PromptSignInAsync();

        // Assert
        await _deviceActions.Received(1).DisplayAlertAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>());
        await _navigation.Received(1).GoToAsync("//login");
    }

    [Test]
    public async Task InitializeAsync_WhenTravelTimesReturnsFallback_ShowsStraightLineNoticeAndHidesGrid()
    {
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.2,
            landlordPhone: null);

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ICTU").Returns(testRoom);
        _roomTravelTimesGateway.GetRoomTravelTimesAsync("room-test-1", "ICTU")
            .Returns(new TravelTimesDto("TNUS", 1.7, IsFallback: true, Items: []));

        _sut.CampusId = null;
        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasTravelTimes, Is.False);
            Assert.That(_sut.IsCommuteFallback, Is.True);
            Assert.That(_sut.CommuteTimes, Is.Empty);
            Assert.That(_sut.CampusName, Is.EqualTo("TNUS"));
            Assert.That(_sut.CommuteHeaderFormatted, Is.EqualTo("Getting to TNUS · 1.7 km"));
            Assert.That(_sut.StraightLineNotice, Is.EqualTo("Straight-line distance: 1.7 km to TNUS · travel times are unavailable right now"));
        });
    }

    [Test]
    public async Task InitializeAsync_WhenTravelTimesGatewayFails_DoesNotFabricateMinutesAndShowsFallbackNotice()
    {
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.4,
            landlordPhone: null);

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        _roomTravelTimesGateway.GetRoomTravelTimesAsync("room-test-1", "ictu")
            .ThrowsAsync(new ApiException("Service unavailable", HttpStatusCode.ServiceUnavailable));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasTravelTimes, Is.False);
            Assert.That(_sut.IsCommuteFallback, Is.True);
            Assert.That(_sut.CommuteTimes, Is.Empty);
            Assert.That(_sut.CampusName, Is.EqualTo("ICTU"));
            Assert.That(_sut.StraightLineNotice, Is.EqualTo("Straight-line distance: 1.4 km to ICTU · travel times are unavailable right now"));
        });
    }

    [Test]
    public async Task CultureChange_WithLoadedTravelTimes_RelocalizesModesWithoutRefetching()
    {
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.2,
            landlordPhone: null);

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        _roomTravelTimesGateway.GetRoomTravelTimesAsync("room-test-1", "ictu").Returns(CreateSampleTravelTimes("ICTU", 1.2));

        await _sut.InitializeAsync();
        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasTravelTimes, Is.True);
            Assert.That(_sut.CommuteTimes, Has.Count.EqualTo(3));
            Assert.That(_sut.CommuteTimes[0].Label, Is.EqualTo("Xe máy"));
            Assert.That(_sut.CommuteTimes[0].TimeFormatted, Is.EqualTo("5 phút"));
            Assert.That(_sut.CommuteTimes[1].Label, Is.EqualTo("Xe buýt (dự tính)"));
            Assert.That(_sut.CommuteTimes[1].TimeFormatted, Is.EqualTo("~18 phút"));
            Assert.That(_sut.CommuteTimes[2].Label, Is.EqualTo("Đi bộ"));
            Assert.That(_sut.CommuteTimes[2].TimeFormatted, Is.EqualTo("20 phút"));
        });
    }

    [Test]
    public async Task InitializeAsync_TravelTimesWithMetersAndKm_FormatsDistanceAndDurationPerMode()
    {
        var testRoom = CreateSampleRoom(
            ListingStatus.Available, true, 2500000, 2500000, 25.0, 2, Furnishing.Full, null, 0.5, null);
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        _roomTravelTimesGateway.GetRoomTravelTimesAsync("room-test-1", "ictu").Returns(new TravelTimesDto(
            CampusId: "ICTU",
            StraightLineDistanceKm: 0.5,
            IsFallback: false,
            Items:
            [
                new TravelTimeItemDto(TravelMode.Motorbike, 850, 120, false),
                new TravelTimeItemDto(TravelMode.Bus, 850, 792, true),
                new TravelTimeItemDto(TravelMode.Walking, 1240, 900, false)
            ]));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasTravelTimes, Is.True);
            Assert.That(_sut.IsCommuteFallback, Is.False);
            Assert.That(_sut.CommuteTimes, Has.Count.EqualTo(3));
            Assert.That(_sut.CommuteTimes[0].DistanceFormatted, Is.EqualTo("850 m"));
            Assert.That(_sut.CommuteTimes[0].TimeFormatted, Is.EqualTo("2 mins"));
            Assert.That(_sut.CommuteTimes[1].DistanceFormatted, Is.EqualTo("850 m"));
            Assert.That(_sut.CommuteTimes[1].TimeFormatted, Is.EqualTo("~13 mins"));
            Assert.That(_sut.CommuteTimes[2].DistanceFormatted, Is.EqualTo("1.2 km"));
            Assert.That(_sut.CommuteTimes[2].TimeFormatted, Is.EqualTo("15 mins"));
        });
    }

    [Test]
    public async Task InitializeAsync_WhenOtherFeesNotePresent_ExposesFormattedOtherFeesNote()
    {
        var baseRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.2,
            landlordPhone: null);

        var testRoom = baseRoom with
        {
            Utilities = baseRoom.Utilities with { OtherFeesNote = "Rác 20.000 đ/tháng" }
        };
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.CostBreakdownRows, Has.Count.EqualTo(5));
            Assert.That(_sut.HasOtherFeesNote, Is.True);
            Assert.That(_sut.OtherFeesNoteFormatted, Is.EqualTo("Other fees: Rác 20.000 đ/tháng"));
        });
    }

    [Test]
    public async Task PopulateHouseRules_WhenGuestNoteParkingUnavailableAndOtherRulesPresent_PopulatesAllFields()
    {
        var baseRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.2,
            landlordPhone: null);

        var testRoom = baseRoom with
        {
            HouseRules = new HouseRulesDto(
                QuietHoursStart: null,
                QuietHoursEnd: null,
                CurfewTime: null,
                GuestPolicy: GuestPolicy.DaytimeOnly,
                GuestPolicyNote: "Leave before 21:00",
                CookingPolicy: CookingPolicy.Allowed,
                ParkingAvailable: false,
                ParkingRules: null,
                PetsAllowed: true,
                SmokingAllowed: true,
                OtherRules: "Keep shared hallway clean",
                VersionNumber: 1,
                UpdatedAtUtc: DateTime.UtcNow)
        };
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HouseRulesList, Has.Count.EqualTo(6));
            Assert.That(_sut.HouseRulesList[0].Detail, Is.EqualTo("Daytime only · Leave before 21:00"));
            Assert.That(_sut.HouseRulesList[2].Detail, Is.EqualTo("No motorbike parking"));
            Assert.That(_sut.HouseRulesList[3].Title, Is.EqualTo("Pets"));
            Assert.That(_sut.HouseRulesList[3].Detail, Is.EqualTo("Allowed"));
            Assert.That(_sut.HouseRulesList[4].Title, Is.EqualTo("Smoking"));
            Assert.That(_sut.HouseRulesList[4].Detail, Is.EqualTo("Allowed"));
            Assert.That(_sut.HouseRulesList[5].Title, Is.EqualTo("Other rules"));
            Assert.That(_sut.HouseRulesList[5].Detail, Is.EqualTo("Keep shared hallway clean"));
        });
    }

    [Test]
    public async Task PopulateAmenities_WhenElevatorAndDryingAreaPresent_UsesLocalizedNames()
    {
        var baseRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.2,
            landlordPhone: null);

        var testRoom = baseRoom with
        {
            Amenities = [Amenity.Elevator, Amenity.DryingArea]
        };
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.AmenitiesDisplayList[0].Name, Is.EqualTo("Elevator"));
            Assert.That(_sut.AmenitiesDisplayList[1].Name, Is.EqualTo("Drying area"));
        });

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.AmenitiesDisplayList[0].Name, Is.EqualTo("Thang máy"));
            Assert.That(_sut.AmenitiesDisplayList[1].Name, Is.EqualTo("Khu phơi đồ"));
        });
    }

    [Test]
    public async Task InitializeAsync_WhenRoomIsUnpublished_SetsUnpublishedStatusBadge()
    {
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Unpublished,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.2,
            landlordPhone: null);
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        _roomDetailGateway.GetSimilarRoomsAsync("room-test-1", "ictu").Returns([]);

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.StatusBadgeText, Is.EqualTo(AppResources.GetString("RoomDetail_StatusUnpublished")));
            Assert.That(_sut.UpdatedAgoText, Is.EqualTo("Updated 3 days ago"));
            Assert.That(_sut.IsUnavailable, Is.True);
        });
    }

    [Test]
    public async Task InitializeAsync_WhenGatewayThrowsNetworkApiException_MapsLocalizedErrorMessage()
    {
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu")
            .ThrowsAsync(new ApiException("SocketException: raw stack", 0, ApiErrorCodes.NetworkError));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasError, Is.True);
            Assert.That(_sut.ErrorMessage, Is.EqualTo(AppResources.GetString("Error_NETWORK_ERROR")));
            Assert.That(_sut.ErrorMessage, Does.Not.Contain("SocketException"));
        });
    }

    // T00.18: an amount the short form cannot show exactly is written in full (ui-ux-spec §6).
    [Test]
    public async Task InitializeAsync_WithAnOddRent_ShowsTheExactAmount()
    {
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2454321,
            deposit: 2454321,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: new DateOnly(2020, 1, 15),
            distanceKm: 1.2,
            landlordPhone: null);
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.PriceFormatted, Is.EqualTo("2,454,321 ₫"));
            Assert.That(_sut.PeriodFormatted, Is.EqualTo("/mo"));
            Assert.That(_sut.PriceShortFormatted, Is.EqualTo("2,454,321 ₫/mo"));
            Assert.That(_sut.DepositFormatted, Is.EqualTo("Deposit 2,454,321 VND (1 month)"));
            Assert.That(_sut.DepositShortFormatted, Is.EqualTo("Deposit 2,454,321 VND"));
            Assert.That(_sut.CostBreakdownRows[0].ValueFormatted, Is.EqualTo("2,454,321 ₫"));
            Assert.That(_sut.KeyFacts[4].Value, Is.EqualTo("15 Jan 2020"));
        });
    }

    // T00.18: dates older than seven days are written as dates (ui-ux-spec §6).
    [TestCase("en-US", "d MMM yyyy", "Updated {0}", "marked as rented on {0}.")]
    [TestCase("vi-VN", "dd/MM/yyyy", "Cập nhật {0}", "đã thuê ngày {0}.")]
    public async Task InitializeAsync_WithAnOldListing_ShowsTheUpdateDate(
        string culture, string pattern, string updated, string banner)
    {
        var cultureInfo = new CultureInfo(culture);
        LocalizedStrings.Instance.SetCulture(cultureInfo);
        var lastUpdated = DateTime.UtcNow.AddDays(-24);
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Rented,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.2,
            landlordPhone: null) with { LastUpdatedAtUtc = lastUpdated };
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        _roomDetailGateway.GetSimilarRoomsAsync("room-test-1", "ictu").Returns([]);

        await _sut.InitializeAsync();

        var date = lastUpdated.ToString(pattern, cultureInfo);
        Assert.Multiple(() =>
        {
            Assert.That(_sut.UpdatedAgoText, Is.EqualTo(string.Format(updated, date)));
            Assert.That(_sut.UnavailableBannerText, Does.EndWith(string.Format(banner, date)));
        });
    }

    [Test]
    public async Task InitializeAsync_WhenCultureIsVietnamese_FormatsShortPricesDistancesAndDatesPerLocale()
    {
        var viCulture = new CultureInfo("vi-VN");
        LocalizedStrings.Instance.SetCulture(viCulture);

        var availableDate = new DateOnly(2099, 12, 1);
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Rented,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 950000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: availableDate,
            distanceKm: 1.2,
            landlordPhone: null);
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        _roomDetailGateway.GetSimilarRoomsAsync("room-test-1", "ictu").Returns(
        [
            new("sim-950k", "Phòng sinh viên", 950000, 18.0, RoomType.BoardingRoom, 0.4, true, ListingStatus.Available, null, 21.588597, 105.808, DateTime.UtcNow, false)
        ]);

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.PriceShortFormatted, Is.EqualTo("2,5 tr/tháng"));
            Assert.That(_sut.DepositShortFormatted, Is.EqualTo("Cọc 950k"));
            Assert.That(_sut.EstimatedTotalFormatted, Is.EqualTo("~2,95 tr/tháng"));
            Assert.That(_sut.KeyFacts[4].Value, Is.EqualTo("01/12/2099"));
            Assert.That(_sut.KeyFacts[5].Value, Is.EqualTo("1,2 km"));
            Assert.That(_sut.SimilarRooms[0].PriceFormatted, Is.EqualTo("950k/tháng"));
            Assert.That(_sut.SimilarRooms[0].DistanceFormatted, Is.EqualTo("Cách phòng này 0,4 km"));
            Assert.That(_sut.LandlordBadge, Does.Contain(testRoom.Landlord.MemberSinceUtc.ToString("MMM yyyy", viCulture)));
            Assert.That(_sut.StraightLineNotice, Does.Contain("1,2 km"));
        });
    }

    [Test]
    public async Task InitializeAsync_WithNonDefaultCampusId_UpdatesKeyFactsCampusLabelOnFirstLoad()
    {
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.8,
            landlordPhone: null);
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "TNUT").Returns(testRoom);

        using var sut = new RoomDetailPageModel(_roomDetailGateway, _roomTravelTimesGateway, _sessionStore, _navigation, _deviceActions, _houseRulesAcknowledgement, _favouriteGateway)
        {
            RoomId = "room-test-1",
            CampusId = "TNUT"
        };

        await sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(sut.CampusName, Is.EqualTo("TNUT"));
            Assert.That(sut.KeyFacts[5].Label, Is.EqualTo("To TNUT"));
            Assert.That(sut.KeyFacts[5].Value, Is.EqualTo("1.8 km"));
            Assert.That(sut.CommuteHeaderFormatted, Does.StartWith("Getting to TNUT"));
        });
    }

    [Test]
    public async Task InitializeAsync_WhenCampusIdIsNullAndUserSignedIn_UsesProfileSelectedCampus()
    {
        _sut.CampusId = null;
        _sut.CampusName = "ICTU";
        _sessionStore.HasValidTokenAsync().Returns(true);
        _sessionStore.GetCachedUserProfileAsync().Returns(new UserProfileDto(
            "u-1", "student@ictu.edu.vn", "Student", "Student", "Local", null, "DTC01", true,
            DateTime.UtcNow, SelectedCampusId: "TNUS", PreferredLanguage: "en"));

        var testRoom = CreateSampleRoom(
            ListingStatus.Available, true, 2500000, 2500000, 25.0, 2, Furnishing.Full, null, 2.4, null);
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "TNUS").Returns(testRoom);
        _roomTravelTimesGateway.GetRoomTravelTimesAsync("room-test-1", "TNUS").Returns(new TravelTimesDto(
            "TNUS", 2.4, false,
            [
                new TravelTimeItemDto(TravelMode.Motorbike, 3100, 380, false),
                new TravelTimeItemDto(TravelMode.Bus, 3100, 1208, true),
                new TravelTimeItemDto(TravelMode.Walking, 2700, 1940, false)
            ]));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.CampusName, Is.EqualTo("TNUS"));
            Assert.That(_sut.KeyFacts[5].Label, Is.EqualTo("To TNUS"));
            Assert.That(_sut.CommuteHeaderFormatted, Does.Contain("TNUS"));
            Assert.That(_sut.HasTravelTimes, Is.True);
        });
        await _roomDetailGateway.Received(1).GetRoomDetailAsync("room-test-1", "TNUS");
        await _roomTravelTimesGateway.Received(1).GetRoomTravelTimesAsync("room-test-1", "TNUS");
    }

    // ----------------------------------------------------------------- map preview (T05.6)

    private static RoomDetailDto PreviewRoom() => CreateSampleRoom(
        ListingStatus.Available, true, 2500000, 2500000, 25.0, 2, Furnishing.Full, null, 1.2, null);

    [Test]
    public async Task LoadRoom_PopulatesLocationPreviewSceneWithRoomPinAndCameraCenteredOnRoom()
    {
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(PreviewRoom());

        await _sut.InitializeAsync();

        var room = new GeoPoint(21.585, 105.808);
        Assert.Multiple(() =>
        {
            Assert.That(_sut.LocationPreviewScene.Pins, Has.Count.EqualTo(1));
            Assert.That(_sut.LocationPreviewScene.Pins[0].Position, Is.EqualTo(room));
            Assert.That(_sut.LocationPreviewScene.Pins[0].Label, Is.EqualTo(_sut.PriceFormatted));
            Assert.That(_sut.LocationPreviewCamera!.Center, Is.EqualTo(room));
            Assert.That(_sut.LocationPreviewCamera.WidthMeters, Is.EqualTo(IMapFocusStore.RoomViewWidthMeters));
        });
    }

    [Test]
    public async Task OpenLocationOnMapCommand_NavigatesToMapWithRoomCoordinates()
    {
        var focus = new MapFocusStore();
        using var sut = new RoomDetailPageModel(_roomDetailGateway, _roomTravelTimesGateway, _sessionStore, _navigation, _deviceActions, _houseRulesAcknowledgement, mapFocus: focus)
        {
            RoomId = "room-test-1",
            CampusId = "ictu"
        };
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(PreviewRoom());
        await sut.InitializeAsync();

        await sut.OpenLocationOnMapCommand.ExecuteAsync(null);

        Assert.That(focus.Consume(), Is.EqualTo(new GeoPoint(21.585, 105.808)));
        await _navigation.Received(1).GoToTabAsync(AppRoutes.Map);
    }

    [Test]
    public async Task OpenLocationOnMapCommand_WhenAlreadyOverTheMap_UsesTheMapAndDoesNotNavigate()
    {
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(PreviewRoom());
        GeoPoint? shown = null;
        _sut.ShowOnMap = point =>
        {
            shown = point;
            return Task.CompletedTask;
        };
        await _sut.InitializeAsync();

        await _sut.OpenLocationOnMapCommand.ExecuteAsync(null);

        Assert.That(shown, Is.EqualTo(new GeoPoint(21.585, 105.808)));
        await _navigation.DidNotReceive().GoToTabAsync(Arg.Any<string>());
    }

    [Test]
    public async Task OpenLocationOnMapCommand_BeforeTheRoomLoads_DoesNothing()
    {
        await _sut.OpenLocationOnMapCommand.ExecuteAsync(null);

        await _navigation.DidNotReceive().GoToTabAsync(Arg.Any<string>());
    }

    private static TravelTimesDto CreateSampleTravelTimes(string campusId, double straightLineKm) => new(
        CampusId: campusId,
        StraightLineDistanceKm: straightLineKm,
        IsFallback: false,
        Items:
        [
            new(TravelMode.Motorbike, 1850, 300, false),
            new(TravelMode.Bus, 1850, 1080, true),
            new(TravelMode.Walking, 1620, 1180, false)
        ]);

    [Test]
    public async Task InitializeAsync_WhenCampusIdIsNullAndSearchStoreHasCampus_UsesSearchStoreCampus()
    {
        var searchStore = new RoomToRentRadar.Services.Search.Core.SearchCriteriaStore();
        searchStore.SetCampus("TNUE", "TNUE");
        using var sut = new RoomDetailPageModel(_roomDetailGateway, _roomTravelTimesGateway, _sessionStore, _navigation, _deviceActions, _houseRulesAcknowledgement, _favouriteGateway, searchStore)
        {
            RoomId = "room-test-1"
        };

        var testRoom = CreateSampleRoom(
            ListingStatus.Available, true, 2500000, 2500000, 25.0, 2, Furnishing.Full, null, 3.1, null);
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "TNUE").Returns(testRoom);
        _roomTravelTimesGateway.GetRoomTravelTimesAsync("room-test-1", "TNUE").Returns(
            new TravelTimesDto("TNUE", 3.1, true, Array.Empty<TravelTimeItemDto>()));

        await sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(sut.CampusName, Is.EqualTo("TNUE"));
            Assert.That(sut.IsCommuteFallback, Is.True);
            Assert.That(sut.HasTravelTimes, Is.False);
        });
        await _roomTravelTimesGateway.Received(1).GetRoomTravelTimesAsync("room-test-1", "TNUE");
    }

    [Test]
    public async Task InitializeAsync_WhenTravelTimesFallback_HidesCommuteGridAndShowsStraightLineNotice()
    {
        var testRoom = CreateSampleRoom(
            ListingStatus.Available, true, 2500000, 2500000, 25.0, 2, Furnishing.Full, null, 1.2, null);
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        _roomTravelTimesGateway.GetRoomTravelTimesAsync("room-test-1", "ictu").Returns(
            new TravelTimesDto("ICTU", 1.2, IsFallback: true, Items: Array.Empty<TravelTimeItemDto>()));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasError, Is.False);
            Assert.That(_sut.IsCommuteFallback, Is.True);
            Assert.That(_sut.HasTravelTimes, Is.False);
            Assert.That(_sut.CommuteTimes, Is.Empty);
            Assert.That(_sut.StraightLineNotice, Does.Contain("1.2 km"));
            Assert.That(_sut.StraightLineNotice, Does.Contain("ICTU"));
        });
    }

    [Test]
    public async Task InitializeAsync_WhenTravelTimesGatewayThrows_HidesCommuteGridAndShowsStraightLineNotice()
    {
        var testRoom = CreateSampleRoom(
            ListingStatus.Available, true, 2500000, 2500000, 25.0, 2, Furnishing.Full, null, 1.4, null);
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        _roomTravelTimesGateway.GetRoomTravelTimesAsync("room-test-1", "ictu")
            .Returns(Task.FromException<TravelTimesDto>(new HttpRequestException("Timeout")));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasError, Is.False);
            Assert.That(_sut.IsContentVisible, Is.True);
            Assert.That(_sut.IsCommuteFallback, Is.True);
            Assert.That(_sut.HasTravelTimes, Is.False);
            Assert.That(_sut.CommuteTimes, Is.Empty);
            Assert.That(_sut.StraightLineNotice, Does.Contain("1.4 km"));
        });
    }

    [Test]
    public async Task CultureChanged_UpdatesCommuteTimesAndStraightLineNoticeToVietnamese()
    {
        var testRoom = CreateSampleRoom(
            ListingStatus.Available, true, 2500000, 2500000, 25.0, 2, Furnishing.Full, null, 1.2, null);
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        _roomTravelTimesGateway.GetRoomTravelTimesAsync("room-test-1", "ictu").Returns(new TravelTimesDto(
            "ICTU", 1.2, false,
            [
                new TravelTimeItemDto(TravelMode.Motorbike, 1850, 480, false),
                new TravelTimeItemDto(TravelMode.Bus, 1850, 1140, true),
                new TravelTimeItemDto(TravelMode.Walking, 1500, 1500, false)
            ]));

        await _sut.InitializeAsync();

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(_sut.CommuteTimes[0].Label, Is.EqualTo("Xe máy"));
            Assert.That(_sut.CommuteTimes[0].TimeFormatted, Is.EqualTo("8 phút"));
            Assert.That(_sut.CommuteTimes[0].DistanceFormatted, Is.EqualTo("1,9 km"));
            Assert.That(_sut.CommuteTimes[1].Label, Is.EqualTo("Xe buýt (dự tính)"));
            Assert.That(_sut.CommuteTimes[1].TimeFormatted, Is.EqualTo("~19 phút"));
            Assert.That(_sut.CommuteTimes[2].Label, Is.EqualTo("Đi bộ"));
            Assert.That(_sut.CommuteHeaderFormatted, Does.Contain("Đến ICTU"));
            Assert.That(_sut.StraightLineNotice, Does.Contain("1,2 km"));
        });
    }

    [TestCase("en-US", null, "Parking available")]
    [TestCase("en-US", "", "Parking available")]
    [TestCase("en-US", "   ", "Parking available")]
    [TestCase("vi-VN", null, "Có chỗ để xe")]
    [TestCase("vi-VN", "", "Có chỗ để xe")]
    [TestCase("vi-VN", "   ", "Có chỗ để xe")]
    public void BuildHouseRules_WhenParkingAvailableWithoutRules_ReturnsParkingAvailableWithoutInventedText(
        string culture,
        string? parkingRules,
        string expectedDetail)
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo(culture));
        var rules = new HouseRulesDto(
            QuietHoursStart: null,
            QuietHoursEnd: null,
            CurfewTime: null,
            GuestPolicy: GuestPolicy.Allowed,
            GuestPolicyNote: null,
            CookingPolicy: CookingPolicy.Allowed,
            ParkingAvailable: true,
            ParkingRules: parkingRules,
            PetsAllowed: false,
            SmokingAllowed: false,
            OtherRules: null,
            VersionNumber: 1,
            UpdatedAtUtc: DateTime.UtcNow);

        var items = RoomDetailSectionMapper.BuildHouseRules(rules);
        var parking = items.Single(i => i.Title == AppResources.GetString("HouseRule_Parking"));

        Assert.That(parking.Detail, Is.EqualTo(expectedDetail));
    }

    [Test]
    public void BuildHouseRules_WhenParkingHasRulesOrUnavailable_ReturnsLandlordTextOrNoParking()
    {
        var withText = new HouseRulesDto(
            null, null, null, GuestPolicy.Allowed, null, CookingPolicy.Allowed,
            ParkingAvailable: true, ParkingRules: "  In the basement  ",
            PetsAllowed: false, SmokingAllowed: false, OtherRules: null,
            VersionNumber: 1, UpdatedAtUtc: DateTime.UtcNow);

        var unavailable = withText with { ParkingAvailable = false, ParkingRules = "Ignored" };

        var withTextItems = RoomDetailSectionMapper.BuildHouseRules(withText);
        var unavailableItems = RoomDetailSectionMapper.BuildHouseRules(unavailable);

        Assert.Multiple(() =>
        {
            Assert.That(withTextItems.Single(i => i.Title == "Parking").Detail, Is.EqualTo("In the basement"));
            Assert.That(unavailableItems.Single(i => i.Title == "Parking").Detail, Is.EqualTo("No motorbike parking"));
        });
    }

    [TestCase("en-US", null, "Not allowed")]
    [TestCase("en-US", "quiet", "Not allowed · quiet")]
    [TestCase("vi-VN", null, "Không cho phép")]
    [TestCase("vi-VN", "yên tĩnh", "Không cho phép · yên tĩnh")]
    public void BuildHouseRules_WhenGuestsNotAllowed_ReturnsNotAllowedWithOptionalNote(
        string culture,
        string? note,
        string expectedDetail)
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo(culture));
        var rules = new HouseRulesDto(
            null, null, null, GuestPolicy.NotAllowed, note, CookingPolicy.Allowed,
            ParkingAvailable: true, ParkingRules: "Yard",
            PetsAllowed: false, SmokingAllowed: false, OtherRules: null,
            VersionNumber: 1, UpdatedAtUtc: DateTime.UtcNow);

        var items = RoomDetailSectionMapper.BuildHouseRules(rules);
        var guests = items.Single(i => i.Title == AppResources.GetString("HouseRule_Guests"));

        Assert.That(guests.Detail, Is.EqualTo(expectedDetail));
    }

    [Test]
    public async Task ContactCommands_WhenFirstContactAndUnseen_OpenSheetWithoutCallingAction()
    {
        _sessionStore.HasValidTokenAsync().Returns(true);
        _houseRulesAcknowledgement.HasSeen("room-test-1").Returns(false);

        var testRoom = CreateSampleRoom(
            status: ListingStatus.Available,
            isVerified: true,
            monthlyRent: 2500000,
            deposit: 2500000,
            areaM2: 25.0,
            maxOccupants: 2,
            furnishing: Furnishing.Full,
            availableFrom: null,
            distanceKm: 1.0,
            landlordPhone: "0912345678");
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        await _sut.InitializeAsync();

        await _sut.CallLandlordAsync();
        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsHouseRulesSheetOpen, Is.True);
            Assert.That(_sut.HouseRulesSheet, Is.Not.Null);
            Assert.That(_sut.HouseRulesSheet!.Title, Is.EqualTo("Before you contact Nguyễn Thị Hoa"));
            Assert.That(_sut.HouseRulesSheet.QuietHoursValue, Is.EqualTo("22:00 – 06:00"));
            Assert.That(_sut.HouseRulesSheet.CurfewValue, Is.EqualTo("23:30"));
            Assert.That(_sut.HouseRulesSheet.GuestsValue, Is.EqualTo("daytime only"));
            Assert.That(_sut.HouseRulesSheet.CookingValue, Is.EqualTo("shared kitchen only"));
        });
        await _deviceActions.DidNotReceiveWithAnyArgs().DialPhoneAsync(default!);

        _sut.IsHouseRulesSheetOpen = false;
        await _sut.OpenZaloAsync();
        Assert.That(_sut.IsHouseRulesSheetOpen, Is.True);
        await _deviceActions.DidNotReceiveWithAnyArgs().OpenUriAsync(default!);

        _sut.IsHouseRulesSheetOpen = false;
        await _sut.MessageLandlordAsync();
        Assert.That(_sut.IsHouseRulesSheetOpen, Is.True);
        await _navigation.DidNotReceiveWithAnyArgs().GoToAsync(default!);

        _houseRulesAcknowledgement.DidNotReceiveWithAnyArgs().MarkSeen(default!);
    }

    [Test]
    public async Task ConfirmCommands_MarkSeenCloseSheetRunActionOnceAndBypassSheetAfterwards()
    {
        _sessionStore.HasValidTokenAsync().Returns(true);
        var acknowledgement = new HouseRulesAcknowledgement(new InMemoryPreferencesStore());
        using var sut = new RoomDetailPageModel(
            _roomDetailGateway, _roomTravelTimesGateway, _sessionStore, _navigation, _deviceActions, acknowledgement, _favouriteGateway)
        {
            RoomId = "room-confirm-1",
            CampusId = "ictu"
        };

        var testRoom = CreateSampleRoom(
            ListingStatus.Available, true, 2500000, 2500000, 25.0, 2, Furnishing.Full, null, 1.0, "0912345678")
            with { Id = "room-confirm-1" };
        _roomDetailGateway.GetRoomDetailAsync("room-confirm-1", "ictu").Returns(testRoom);
        await sut.InitializeAsync();

        await sut.CallLandlordAsync();
        Assert.That(sut.IsHouseRulesSheetOpen, Is.True);

        await sut.ConfirmCallAsync();
        Assert.Multiple(() =>
        {
            Assert.That(acknowledgement.HasSeen("room-confirm-1"), Is.True);
            Assert.That(sut.IsHouseRulesSheetOpen, Is.False);
        });
        await _deviceActions.Received(1).DialPhoneAsync("0912345678");

        await sut.CallLandlordAsync();
        Assert.That(sut.IsHouseRulesSheetOpen, Is.False);
        await _deviceActions.Received(2).DialPhoneAsync("0912345678");

        // Reset via a fresh room id for Zalo and Chat confirmation flows.
        var room2 = testRoom with { Id = "room-confirm-2" };
        sut.RoomId = "room-confirm-2";
        _roomDetailGateway.GetRoomDetailAsync("room-confirm-2", "ictu").Returns(room2);
        await sut.InitializeAsync();

        await sut.OpenZaloAsync();
        await sut.ConfirmZaloAsync();
        Assert.Multiple(() =>
        {
            Assert.That(acknowledgement.HasSeen("room-confirm-2"), Is.True);
            Assert.That(sut.IsHouseRulesSheetOpen, Is.False);
        });
        await _deviceActions.Received(1).OpenUriAsync("https://zalo.me/0912345678");

        await sut.OpenZaloAsync();
        await _deviceActions.Received(2).OpenUriAsync("https://zalo.me/0912345678");

        var room3 = testRoom with { Id = "room-confirm-3" };
        sut.RoomId = "room-confirm-3";
        _roomDetailGateway.GetRoomDetailAsync("room-confirm-3", "ictu").Returns(room3);
        await sut.InitializeAsync();

        await sut.MessageLandlordAsync();
        await sut.ConfirmChatAsync();
        Assert.Multiple(() =>
        {
            Assert.That(acknowledgement.HasSeen("room-confirm-3"), Is.True);
            Assert.That(sut.IsHouseRulesSheetOpen, Is.False);
        });
        await _navigation.Received(1).GoToAsync("chat/conversation?roomId=room-confirm-3");

        await sut.MessageLandlordAsync();
        await _navigation.Received(2).GoToAsync("chat/conversation?roomId=room-confirm-3");
    }

    [Test]
    public async Task CloseHouseRulesSheet_DoesNotMarkSeenOrRunAction_ReopensOnNextTap()
    {
        _sessionStore.HasValidTokenAsync().Returns(true);
        var acknowledgement = new HouseRulesAcknowledgement(new InMemoryPreferencesStore());
        using var sut = new RoomDetailPageModel(
            _roomDetailGateway, _roomTravelTimesGateway, _sessionStore, _navigation, _deviceActions, acknowledgement, _favouriteGateway)
        {
            RoomId = "room-test-1",
            CampusId = "ictu"
        };

        var testRoom = CreateSampleRoom(
            ListingStatus.Available, true, 2500000, 2500000, 25.0, 2, Furnishing.Full, null, 1.0, "0912345678");
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        await sut.InitializeAsync();

        await sut.CallLandlordAsync();
        Assert.That(sut.IsHouseRulesSheetOpen, Is.True);

        sut.CloseHouseRulesSheet();

        Assert.Multiple(() =>
        {
            Assert.That(sut.IsHouseRulesSheetOpen, Is.False);
            Assert.That(acknowledgement.HasSeen("room-test-1"), Is.False);
        });
        await _deviceActions.DidNotReceiveWithAnyArgs().DialPhoneAsync(default!);

        await sut.CallLandlordAsync();
        Assert.That(sut.IsHouseRulesSheetOpen, Is.True);
    }

    [Test]
    public async Task ContactCommands_WhenNoRulesGuestUnavailableOrAlreadySeen_DoNotOpenSheet()
    {
        _houseRulesAcknowledgement.HasSeen("room-test-1").Returns(false);

        // 1. Guest -> prompts sign-in, no sheet
        var availableRoom = CreateSampleRoom(
            ListingStatus.Available, true, 2500000, 2500000, 25.0, 2, Furnishing.Full, null, 1.0, null);
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(availableRoom);
        await _sut.InitializeAsync();
        await _sut.MessageLandlordAsync();
        Assert.That(_sut.IsHouseRulesSheetOpen, Is.False);
        await _deviceActions.Received(1).DisplayAlertAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>());

        // 2. Signed in, no house rules -> goes straight to dialer
        _sessionStore.HasValidTokenAsync().Returns(true);
        var noRulesRoom = CreateSampleRoom(
            ListingStatus.Available, true, 2500000, 2500000, 25.0, 2, Furnishing.Full, null, 1.0, "0912345678")
            with { HouseRules = null };
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(noRulesRoom);
        await _sut.InitializeAsync();
        await _sut.CallLandlordAsync();
        Assert.That(_sut.IsHouseRulesSheetOpen, Is.False);
        await _deviceActions.Received(1).DialPhoneAsync("0912345678");

        // 3. Unavailable room -> sheet never opens
        var rentedRoom = CreateSampleRoom(
            ListingStatus.Rented, true, 2500000, 2500000, 25.0, 2, Furnishing.Full, null, 1.0, "0912345678");
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(rentedRoom);
        await _sut.InitializeAsync();
        Assert.That(_sut.TryOpenHouseRulesSheet(), Is.False);
        Assert.That(_sut.IsHouseRulesSheetOpen, Is.False);

        // 4. Already seen -> goes straight to Zalo
        _houseRulesAcknowledgement.HasSeen("room-test-1").Returns(true);
        var seenRoom = CreateSampleRoom(
            ListingStatus.Available, true, 2500000, 2500000, 25.0, 2, Furnishing.Full, null, 1.0, "0912345678");
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(seenRoom);
        await _sut.InitializeAsync();
        await _sut.OpenZaloAsync();
        Assert.That(_sut.IsHouseRulesSheetOpen, Is.False);
        await _deviceActions.Received(1).OpenUriAsync("https://zalo.me/0912345678");
    }

    [Test]
    public async Task HouseRulesSheet_ReloadClosesSheet_AndCultureChangeUpdatesContentInVietnamese()
    {
        _sessionStore.HasValidTokenAsync().Returns(true);
        _houseRulesAcknowledgement.HasSeen("room-test-1").Returns(false);

        var testRoom = CreateSampleRoom(
            ListingStatus.Available, true, 2500000, 2500000, 25.0, 2, Furnishing.Full, null, 1.0, "0912345678");
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        await _sut.InitializeAsync();

        await _sut.CallLandlordAsync();
        Assert.That(_sut.IsHouseRulesSheetOpen, Is.True);

        // Switch culture while sheet is open
        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsHouseRulesSheetOpen, Is.True);
            Assert.That(_sut.HouseRulesSheet!.Title, Is.EqualTo("Trước khi liên hệ Nguyễn Thị Hoa"));
            Assert.That(_sut.HouseRulesSheet.GuestsValue, Is.EqualTo("chỉ ban ngày"));
            Assert.That(_sut.HouseRulesSheet.CookingValue, Is.EqualTo("chỉ dùng bếp chung"));
        });

        // Reloading closes open sheet
        await _sut.InitializeAsync();
        Assert.That(_sut.IsHouseRulesSheetOpen, Is.False);
    }

    [Test]
    public async Task BuildHouseRulesSheet_AndContactAvailability_HideMissingOptionalRowsAndZaloButton()
    {
        _sessionStore.HasValidTokenAsync().Returns(true);
        _houseRulesAcknowledgement.HasSeen("room-test-1").Returns(false);

        var partialRules = new HouseRulesDto(
            QuietHoursStart: "22:00",
            QuietHoursEnd: null,
            CurfewTime: "   ",
            GuestPolicy: GuestPolicy.DaytimeOnly,
            GuestPolicyNote: "until 21:00",
            CookingPolicy: CookingPolicy.NotAllowed,
            ParkingAvailable: true,
            ParkingRules: null,
            PetsAllowed: false,
            SmokingAllowed: false,
            OtherRules: null,
            VersionNumber: 1,
            UpdatedAtUtc: DateTime.UtcNow);

        var roomWithoutZalo = CreateSampleRoom(
            ListingStatus.Available, true, 2500000, 2500000, 25.0, 2, Furnishing.Full, null, 1.0, "0912345678")
            with
        {
            HouseRules = partialRules,
            Landlord = new LandlordContactDto("landlord-1", "Nguyễn Thị Hoa", true, DateTime.UtcNow, "0912345678", null)
        };
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(roomWithoutZalo);
        await _sut.InitializeAsync();
        await _sut.CallLandlordAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsHouseRulesSheetOpen, Is.True);
            Assert.That(_sut.HouseRulesSheet!.HasQuietHours, Is.False);
            Assert.That(_sut.HouseRulesSheet.HasCurfew, Is.False);
            Assert.That(_sut.HouseRulesSheet.GuestsValue, Is.EqualTo("daytime only · until 21:00"));
            Assert.That(_sut.HouseRulesSheet.CookingValue, Is.EqualTo("not allowed"));
            Assert.That(_sut.CanCall, Is.True);
            Assert.That(_sut.CanZalo, Is.False);
        });
    }

    [Test]
    public async Task LoadSimilarRoomsAsync_WhenCampusDistanceDiffersFromRoomDistance_ShowsDistanceFromViewedRoom()
    {
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Rented,
            isVerified: true,
            monthlyRent: 1800000,
            deposit: 1800000,
            areaM2: 18.0,
            maxOccupants: 1,
            furnishing: Furnishing.Basic,
            availableFrom: null,
            distanceKm: 1.6,
            landlordPhone: null);

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        _roomDetailGateway.GetSimilarRoomsAsync("room-test-1", "ictu").Returns(
        [
            // Campus DistanceKm is 0.3, while distance from viewed room (21.585, 105.808) is ~0.167 km -> 0.2 km.
            new("sim-z115", "Phòng trọ Sinh viên Z115", 1500000, 18.0, RoomType.BoardingRoom, 0.3, true, ListingStatus.Available, null, 21.586502, 105.808, DateTime.UtcNow, false)
        ]);

        await _sut.InitializeAsync();

        Assert.That(_sut.SimilarRooms, Has.Count.EqualTo(1));
        Assert.That(_sut.SimilarRooms[0].DistanceFormatted, Is.EqualTo("0.2 km from this room"));
    }

    [Test]
    public async Task LoadSimilarRoomsAsync_WhenNearTwoKmFromViewedRoom_ShowsRoundedDistanceFromViewedRoom()
    {
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Rented,
            isVerified: true,
            monthlyRent: 1800000,
            deposit: 1800000,
            areaM2: 18.0,
            maxOccupants: 1,
            furnishing: Furnishing.Basic,
            availableFrom: null,
            distanceKm: 1.6,
            landlordPhone: null);

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        _roomDetailGateway.GetSimilarRoomsAsync("room-test-1", "ictu").Returns(
        [
            // Campus DistanceKm is 2.1, while distance from viewed room (21.585, 105.808) is ~1.978 km -> 2.0 km.
            new("sim-tnue", "Phòng trọ gần ĐH Sư phạm TNUE", 1700000, 20.0, RoomType.BoardingRoom, 2.1, true, ListingStatus.Available, null, 21.602789, 105.808, DateTime.UtcNow, false)
        ]);

        await _sut.InitializeAsync();

        Assert.That(_sut.SimilarRooms, Has.Count.EqualTo(1));
        Assert.That(_sut.SimilarRooms[0].DistanceFormatted, Is.EqualTo("2.0 km from this room"));
    }

    [Test]
    public async Task LoadSimilarRoomsAsync_WhenDistanceRoundsToZeroInEnglish_ShowsLessThanZeroPointOne()
    {
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Rented,
            isVerified: true,
            monthlyRent: 1800000,
            deposit: 1800000,
            areaM2: 18.0,
            maxOccupants: 1,
            furnishing: Furnishing.Basic,
            availableFrom: null,
            distanceKm: 1.6,
            landlordPhone: null);

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        _roomDetailGateway.GetSimilarRoomsAsync("room-test-1", "ictu").Returns(
        [
            new("sim-same", "Phòng cùng khu trọ", 1800000, 18.0, RoomType.BoardingRoom, 0.5, true, ListingStatus.Available, null, 21.585, 105.808, DateTime.UtcNow, false)
        ]);

        await _sut.InitializeAsync();

        Assert.That(_sut.SimilarRooms, Has.Count.EqualTo(1));
        Assert.That(_sut.SimilarRooms[0].DistanceFormatted, Is.EqualTo("< 0.1 km from this room"));
    }

    [Test]
    public async Task LoadSimilarRoomsAsync_WhenDistanceRoundsToZeroInVietnamese_ShowsLocalizedLessThanZeroPointOne()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        var testRoom = CreateSampleRoom(
            status: ListingStatus.Rented,
            isVerified: true,
            monthlyRent: 1800000,
            deposit: 1800000,
            areaM2: 18.0,
            maxOccupants: 1,
            furnishing: Furnishing.Basic,
            availableFrom: null,
            distanceKm: 1.6,
            landlordPhone: null);

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        _roomDetailGateway.GetSimilarRoomsAsync("room-test-1", "ictu").Returns(
        [
            new("sim-same", "Phòng cùng khu trọ", 1800000, 18.0, RoomType.BoardingRoom, 0.5, true, ListingStatus.Available, null, 21.585, 105.808, DateTime.UtcNow, false)
        ]);

        await _sut.InitializeAsync();

        Assert.That(_sut.SimilarRooms, Has.Count.EqualTo(1));
        Assert.That(_sut.SimilarRooms[0].DistanceFormatted, Is.EqualTo("Cách phòng này < 0,1 km"));
    }

    [Test]
    public async Task LoadSimilarRoomsAsync_WhenServerReturnsCards_PreservesServerOrder()
    {
        var testRoom = CreateSampleRoom(
            status: ListingStatus.Rented,
            isVerified: true,
            monthlyRent: 1800000,
            deposit: 1800000,
            areaM2: 18.0,
            maxOccupants: 1,
            furnishing: Furnishing.Basic,
            availableFrom: null,
            distanceKm: 1.6,
            landlordPhone: null);

        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(testRoom);
        _roomDetailGateway.GetSimilarRoomsAsync("room-test-1", "ictu").Returns(
        [
            new("sim-farther", "Phòng xa hơn", 1800000, 18.0, RoomType.BoardingRoom, 1.5, true, ListingStatus.Available, null, 21.595, 105.808, DateTime.UtcNow, false),
            new("sim-closer", "Phòng gần hơn", 1800000, 18.0, RoomType.BoardingRoom, 0.2, true, ListingStatus.Available, null, 21.586, 105.808, DateTime.UtcNow, false)
        ]);

        await _sut.InitializeAsync();

        Assert.That(_sut.SimilarRooms.Select(r => r.Id).ToArray(), Is.EqualTo(new[] { "sim-farther", "sim-closer" }));
    }
    private static RoomDetailDto CreateSampleRoom(
        ListingStatus status,
        bool isVerified,
        long monthlyRent,
        long deposit,
        double areaM2,
        int maxOccupants,
        Furnishing furnishing,
        DateOnly? availableFrom,
        double distanceKm,
        string? landlordPhone)
    {
        return new RoomDetailDto(
            Id: "room-test-1",
            Title: "Private room with balcony near ICTU",
            Description: "Beautiful spacious room with full natural light and private balcony.",
            RoomType: RoomType.BoardingRoom,
            Status: status,
            IsVerified: isVerified,
            MonthlyRentVnd: monthlyRent,
            DepositVnd: deposit,
            AreaM2: areaM2,
            MaxOccupants: maxOccupants,
            Furnishing: furnishing,
            AvailableFrom: availableFrom,
            Address: new AddressDto("Ngõ 12, đường Z115", "Quyết Thắng", "TP. Thái Nguyên"),
            Location: new GeoPointDto(21.585, 105.808),
            DistanceKm: distanceKm,
            Utilities: new UtilitiesView(
                ElectricityPriceVndPerKwh: 3500,
                WaterPriceVnd: 100000,
                WaterPriceUnit: WaterPriceUnit.PerPerson,
                InternetFeeVnd: 0,
                ParkingFeeVnd: 50000,
                OtherFeesNote: null,
                EstimatedMonthlyTotalVnd: 2950000),
            Amenities: new List<Amenity>
            {
                Amenity.AirConditioner,
                Amenity.WaterHeater,
                Amenity.PrivateBathroom,
                Amenity.Wifi,
                Amenity.Bed,
                Amenity.Fridge,
                Amenity.MotorbikeParking,
                Amenity.Wardrobe,
                Amenity.Desk,
                Amenity.Balcony,
                Amenity.WashingMachine
            },
            Safety: new SafetyDto(
                Score: 4,
                IsVerified: true,
                Features: new List<SafetyFeature>
                {
                    SafetyFeature.Cctv,
                    SafetyFeature.SecureEntrance,
                    SafetyFeature.FireSafety,
                    SafetyFeature.OwnerOrGuardOnSite
                }),
            HouseRules: new HouseRulesDto(
                QuietHoursStart: "22:00",
                QuietHoursEnd: "06:00",
                CurfewTime: "23:30",
                GuestPolicy: GuestPolicy.DaytimeOnly,
                GuestPolicyNote: null,
                CookingPolicy: CookingPolicy.SharedKitchenOnly,
                ParkingAvailable: true,
                ParkingRules: "Motorbikes in the yard, one per room",
                PetsAllowed: false,
                SmokingAllowed: false,
                OtherRules: null,
                VersionNumber: 1,
                UpdatedAtUtc: DateTime.UtcNow.AddDays(-3)),
            Photos: new List<PhotoDto>
            {
                new("photo-1", PhotoKind.Standard, "thumb1.jpg", "med1.jpg", "orig1.jpg", 800, 600, 0),
                new("photo-2", PhotoKind.Panorama, "thumb2.jpg", "med2.jpg", "orig2.jpg", 1920, 1080, 1)
            },
            Landlord: new LandlordContactDto(
                Id: "landlord-1",
                DisplayName: "Nguyễn Thị Hoa",
                IsVerified: true,
                MemberSinceUtc: new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
                PhoneNumber: landlordPhone,
                ZaloUrl: landlordPhone != null ? $"https://zalo.me/{landlordPhone}" : null),
            IsFavourite: false,
            PublishedAtUtc: DateTime.UtcNow.AddDays(-10),
            LastUpdatedAtUtc: DateTime.UtcNow.AddDays(-3)
        );
    }

    [Test]
    public async Task InitializeAsync_WhenCacheExistsAndNetworkReturnsIdentical_ShowsCacheWithoutSkeletonAndPreservesPhotoAndAmenities()
    {
        var cachedDetail = CreateSampleRoom(ListingStatus.Available, true, 2_500_000, 2_500_000, 25.0, 2, Furnishing.Full, new DateOnly(2099, 12, 1), 1.2, null) with { Title = "Cached Studio" };
        var cacheReader = Substitute.For<ICachedRoomReader>();
        cacheReader.PeekRoomDetailAsync("room-test-1", "ictu", Arg.Any<CancellationToken>())
            .Returns(cachedDetail);

        var tcs = new TaskCompletionSource<RoomDetailDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(tcs.Task);
        _roomTravelTimesGateway.GetRoomTravelTimesAsync("room-test-1", "ictu").Returns(new TravelTimesDto("ICTU", 1.2, true, []));

        var sut = new RoomDetailPageModel(
            _roomDetailGateway,
            _roomTravelTimesGateway,
            _sessionStore,
            _navigation,
            _deviceActions,
            _houseRulesAcknowledgement,
            _favouriteGateway,
            cachedRoomReader: cacheReader)
        {
            RoomId = "room-test-1",
            CampusId = "ictu"
        };

        var initTask = sut.InitializeAsync();
        await WaitUntilAsync(() => sut.Room is not null);

        Assert.Multiple(() =>
        {
            Assert.That(sut.IsLoading, Is.False);
            Assert.That(sut.IsBusy, Is.False);
            Assert.That(sut.IsContentVisible, Is.True);
            Assert.That(sut.IsOffline, Is.False);
            Assert.That(sut.Title, Is.EqualTo("Cached Studio"));
        });

        sut.CurrentPhotoIndex = 2;
        sut.ToggleAllAmenitiesCommand.Execute(null);
        Assert.That(sut.IsAllAmenitiesExpanded, Is.True);

        tcs.SetResult(cachedDetail with { });
        await initTask;

        Assert.Multiple(() =>
        {
            Assert.That(sut.IsContentVisible, Is.True);
            Assert.That(sut.IsOffline, Is.False);
            Assert.That(sut.HasRefreshError, Is.False);
            Assert.That(sut.CurrentPhotoIndex, Is.EqualTo(2));
            Assert.That(sut.IsAllAmenitiesExpanded, Is.True);
        });
    }

    [Test]
    public async Task InitializeAsync_WhenCacheExistsAndOffline_KeepsContentAndSetsIsOfflineTrue()
    {
        var cachedDetail = CreateSampleRoom(ListingStatus.Available, true, 2_500_000, 2_500_000, 25.0, 2, Furnishing.Full, new DateOnly(2099, 12, 1), 1.2, null) with { Title = "Saved Detail" };
        var cacheReader = Substitute.For<ICachedRoomReader>();
        cacheReader.PeekRoomDetailAsync("room-test-1", "ictu", Arg.Any<CancellationToken>()).Returns(cachedDetail);
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu")
            .ThrowsAsync(new ApiException("offline", 0, ApiErrorCodes.NetworkError));

        var sut = new RoomDetailPageModel(
            _roomDetailGateway, _roomTravelTimesGateway, _sessionStore, _navigation, _deviceActions, _houseRulesAcknowledgement, _favouriteGateway,
            cachedRoomReader: cacheReader)
        { RoomId = "room-test-1", CampusId = "ictu" };

        await sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(sut.IsContentVisible, Is.True);
            Assert.That(sut.IsOffline, Is.True);
            Assert.That(sut.HasError, Is.False);
            Assert.That(sut.HasRefreshError, Is.False);
            Assert.That(sut.Title, Is.EqualTo("Saved Detail"));
        });
    }

    [Test]
    public async Task InitializeAsync_WhenCacheExistsAnd404_TransitionsToNotFoundAndDropsContent()
    {
        var cachedDetail = CreateSampleRoom(ListingStatus.Available, true, 2_500_000, 2_500_000, 25.0, 2, Furnishing.Full, new DateOnly(2099, 12, 1), 1.2, null) with { Title = "Deleted Listing" };
        var cacheReader = Substitute.For<ICachedRoomReader>();
        cacheReader.PeekRoomDetailAsync("room-test-1", "ictu", Arg.Any<CancellationToken>()).Returns(cachedDetail);
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu")
            .ThrowsAsync(new ApiException("Not found", HttpStatusCode.NotFound, ProblemCodes.RoomNotFound));

        var sut = new RoomDetailPageModel(
            _roomDetailGateway, _roomTravelTimesGateway, _sessionStore, _navigation, _deviceActions, _houseRulesAcknowledgement, _favouriteGateway,
            cachedRoomReader: cacheReader)
        { RoomId = "room-test-1", CampusId = "ictu" };

        await sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(sut.IsNotFound, Is.True);
            Assert.That(sut.IsContentVisible, Is.False);
            Assert.That(sut.IsOffline, Is.False);
            Assert.That(sut.Room, Is.Null);
        });
    }

    [Test]
    public async Task InitializeAsync_WhenNoCacheAndOffline_ShowsErrorWithoutOfflineBanner()
    {
        var cacheReader = Substitute.For<ICachedRoomReader>();
        cacheReader.PeekRoomDetailAsync("room-test-1", "ictu", Arg.Any<CancellationToken>())
            .Returns((RoomDetailDto?)null);
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu")
            .ThrowsAsync(new ApiException("offline", 0, ApiErrorCodes.NetworkError));

        var sut = new RoomDetailPageModel(
            _roomDetailGateway, _roomTravelTimesGateway, _sessionStore, _navigation, _deviceActions, _houseRulesAcknowledgement, _favouriteGateway,
            cachedRoomReader: cacheReader)
        { RoomId = "room-test-1", CampusId = "ictu" };

        await sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(sut.HasError, Is.True);
            Assert.That(sut.IsContentVisible, Is.False);
            Assert.That(sut.IsOffline, Is.False);
            Assert.That(sut.HasRefreshError, Is.False);
        });
    }

    [Test]
    public async Task InitializeAsync_WhenCacheExistsAndServer500_KeepsContentAndSetsHasRefreshErrorTrue()
    {
        var cachedDetail = CreateSampleRoom(ListingStatus.Available, true, 2_500_000, 2_500_000, 25.0, 2, Furnishing.Full, new DateOnly(2099, 12, 1), 1.2, null) with { Title = "Cached Room" };
        var cacheReader = Substitute.For<ICachedRoomReader>();
        cacheReader.PeekRoomDetailAsync("room-test-1", "ictu", Arg.Any<CancellationToken>()).Returns(cachedDetail);
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu")
            .ThrowsAsync(new ApiException("Server error", HttpStatusCode.InternalServerError, ProblemCodes.InternalError));

        var sut = new RoomDetailPageModel(
            _roomDetailGateway, _roomTravelTimesGateway, _sessionStore, _navigation, _deviceActions, _houseRulesAcknowledgement, _favouriteGateway,
            cachedRoomReader: cacheReader)
        { RoomId = "room-test-1", CampusId = "ictu" };

        await sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(sut.IsContentVisible, Is.True);
            Assert.That(sut.HasError, Is.False);
            Assert.That(sut.IsOffline, Is.False);
            Assert.That(sut.HasRefreshError, Is.True);
            Assert.That(sut.RefreshErrorMessage, Is.Not.Empty);
        });
    }

    [Test]
    public async Task InitializeAsync_WhenLoadedFromCache_DoesNotCallTrackRoomState_WhileNetworkDoes()
    {
        var coordinator = Substitute.For<IFavouriteCoordinator>();
        coordinator.IsFavourite("room-test-1").Returns(true);

        var cachedDetail = CreateSampleRoom(ListingStatus.Available, true, 2_500_000, 2_500_000, 25.0, 2, Furnishing.Full, new DateOnly(2099, 12, 1), 1.2, null) with { Title = "Cached Room", IsFavourite = false };
        var cacheReader = Substitute.For<ICachedRoomReader>();
        cacheReader.PeekRoomDetailAsync("room-test-1", "ictu", Arg.Any<CancellationToken>()).Returns(cachedDetail);

        var tcs = new TaskCompletionSource<RoomDetailDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(tcs.Task);
        _roomTravelTimesGateway.GetRoomTravelTimesAsync("room-test-1", "ictu").Returns(new TravelTimesDto("ICTU", 1.2, true, []));

        var sut = new RoomDetailPageModel(
            _roomDetailGateway,
            _roomTravelTimesGateway,
            _sessionStore,
            _navigation,
            _deviceActions,
            _houseRulesAcknowledgement,
            _favouriteGateway,
            favouriteCoordinator: coordinator,
            cachedRoomReader: cacheReader)
        {
            RoomId = "room-test-1",
            CampusId = "ictu"
        };

        var initTask = sut.InitializeAsync();
        await WaitUntilAsync(() => sut.Room is not null);

        coordinator.DidNotReceive().TrackRoomState(Arg.Any<string>(), Arg.Any<bool>());
        Assert.That(sut.IsFavourite, Is.True);

        tcs.SetResult(cachedDetail with { IsFavourite = true });
        await initTask;

        coordinator.Received(1).TrackRoomState("room-test-1", true);
        Assert.That(sut.IsFavourite, Is.True);
    }

    [TestCase("Landlord", "other-user", false)]
    [TestCase("Admin", "admin-1", false)]
    [TestCase("Student", "landlord-1", false)]
    [TestCase("Student", "student-1", true)]
    public async Task InitializeAsync_SignedInRoleAndOwnership_SetsCanStartChat(
        string role,
        string userId,
        bool expectedCanStartChat)
    {
        _sessionStore.HasValidTokenAsync().Returns(true);
        _sessionStore.GetCachedUserProfileAsync().Returns(new UserProfileDto(
            userId, $"{userId}@ictu.edu.vn", "Test User", role, "Local", null, null, true, DateTime.UtcNow));

        var room = CreateSampleRoom(ListingStatus.Available, true, 2_500_000, 2_500_000, 25.0, 2, Furnishing.Full, null, 1.0, "0912345678");
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(room);

        await _sut.InitializeAsync();
        await _sut.MessageLandlordAsync();

        Assert.That(_sut.CanStartChat, Is.EqualTo(expectedCanStartChat));
        if (expectedCanStartChat)
        {
            await _navigation.Received(1).GoToAsync("chat/conversation?roomId=room-test-1");
        }
        else
        {
            await _navigation.DidNotReceiveWithAnyArgs().GoToAsync(default!);
        }
    }

    [Test]
    public async Task CultureChanged_WhenRoomIsNotFound_RefreshesErrorMessage()
    {
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu")
            .Throws(new ApiException("Not found", HttpStatusCode.NotFound, ProblemCodes.RoomNotFound));

        await _sut.InitializeAsync();
        Assert.That(_sut.IsNotFound, Is.True);
        var englishError = _sut.ErrorMessage;

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.That(_sut.ErrorMessage, Is.Not.EqualTo(englishError));
        Assert.That(_sut.ErrorMessage, Is.EqualTo(AppResources.GetString("RoomDetail_NotFoundMessage", new CultureInfo("vi-VN"))));
    }

    #region Report Landlord Entry Point (US18 / T18.2, UC-19, AC1-AC2, BR-RPT-06, BR-AUTH-07)

    [Test]
    public async Task InitializeAsync_WhenGuestViewsAvailableRoom_AllowsReportingLandlordInsideCardOnly()
    {
        _sessionStore.HasValidTokenAsync().Returns(false);
        var room = CreateSampleRoom(ListingStatus.Available, true, 2_500_000, 2_500_000, 25.0, 2, Furnishing.Full, null, 1.0, null);
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(room);

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.CanReportLandlord, Is.True);
            Assert.That(_sut.ShowUnavailableReportLandlord, Is.False);
        });
    }

    [TestCase(ListingStatus.Rented)]
    [TestCase(ListingStatus.Unpublished)]
    public async Task InitializeAsync_WhenRoomIsUnavailableAndNotOwnLandlord_ShowsFallbackReportLandlordAction(ListingStatus status)
    {
        _sessionStore.HasValidTokenAsync().Returns(true);
        _sessionStore.GetCachedUserProfileAsync().Returns(new UserProfileDto(
            "student-1", "student@ictu.edu.vn", "Student", "Student", "Local", null, null, true, DateTime.UtcNow));
        var room = CreateSampleRoom(status, true, 2_500_000, 2_500_000, 25.0, 2, Furnishing.Full, null, 1.0, null);
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(room);

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.CanReportLandlord, Is.True);
            Assert.That(_sut.ShowUnavailableReportLandlord, Is.True);
        });
    }

    [TestCase(ListingStatus.Available)]
    [TestCase(ListingStatus.Rented)]
    public async Task InitializeAsync_WhenSignedInAsOwnLandlord_HidesReportLandlordAndBlocksNavigation(ListingStatus status)
    {
        _sessionStore.HasValidTokenAsync().Returns(true);
        _sessionStore.GetCachedUserProfileAsync().Returns(new UserProfileDto(
            "landlord-1", "landlord@ictu.edu.vn", "Nguyễn Thị Hoa", "Landlord", "Local", null, null, true, DateTime.UtcNow));
        var room = CreateSampleRoom(status, true, 2_500_000, 2_500_000, 25.0, 2, Furnishing.Full, null, 1.0, "0912345678");
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(room);

        await _sut.InitializeAsync();
        await _sut.ReportLandlordAsync();
        await _sut.ReportListingAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.CanReportLandlord, Is.False);
            Assert.That(_sut.CanReportListing, Is.False);
            Assert.That(_sut.ShowUnavailableReportLandlord, Is.False);
        });
        await _navigation.DidNotReceiveWithAnyArgs().GoToAsync(default!);
    }

    [Test]
    public async Task ReportListingAsync_WhenLandlordIdIsBlank_OmitsLandlordIdQueryParameter()
    {
        var baseRoom = CreateSampleRoom(ListingStatus.Available, true, 2_500_000, 2_500_000, 25.0, 2, Furnishing.Full, null, 1.0, null);
        var roomWithoutLandlordId = baseRoom with { Landlord = baseRoom.Landlord with { Id = "  " } };
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(roomWithoutLandlordId);

        await _sut.InitializeAsync();
        await _sut.ReportListingAsync();

        Assert.That(_sut.CanReportListing, Is.True);
        await _navigation.Received(1).GoToAsync($"{AppRoutes.RoomReport}?roomId=room-test-1");
    }

    [Test]
    public async Task ReportLandlordAsync_WhenAllowed_NavigatesToUserReportRouteWithLandlordDetails()
    {
        _sessionStore.HasValidTokenAsync().Returns(true);
        _sessionStore.GetCachedUserProfileAsync().Returns(new UserProfileDto(
            "student-1", "student@ictu.edu.vn", "Student", "Student", "Local", null, null, true, DateTime.UtcNow));
        var room = CreateSampleRoom(ListingStatus.Available, true, 2_500_000, 2_500_000, 25.0, 2, Furnishing.Full, null, 1.0, "0912345678");
        _roomDetailGateway.GetRoomDetailAsync("room-test-1", "ictu").Returns(room);

        await _sut.InitializeAsync();
        await _sut.ReportLandlordAsync();

        var expectedRoute =
            $"{AppRoutes.UserReport}?targetType=User&userId=landlord-1&targetName={Uri.EscapeDataString("Nguyễn Thị Hoa")}&targetRole=Landlord";
        await _navigation.Received(1).GoToAsync(expectedRoute);
    }

    #endregion

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 2000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }
        Assert.That(condition(), Is.True, "Timed out waiting for condition.");
    }
}
