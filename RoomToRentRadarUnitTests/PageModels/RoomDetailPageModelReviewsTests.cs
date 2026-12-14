using System.Globalization;
using System.Net;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Abstractions.Rooms;
using RoomToRentRadar.Client.Adapters.Session;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reviews;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Reviews;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Device.Core;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.PageModels;

[TestFixture]
public class RoomDetailPageModelReviewsTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 8, 9, 0, 0, DateTimeKind.Utc);

    private IRoomDetailGateway _roomDetailGateway = null!;
    private IRoomTravelTimesGateway _roomTravelTimesGateway = null!;
    private ISessionStore _sessionStore = null!;
    private INavigationService _navigation = null!;
    private IDeviceActions _deviceActions = null!;
    private IHouseRulesAcknowledgement _houseRulesAcknowledgement = null!;
    private IRoomReviewGateway _reviewGateway = null!;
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
        _reviewGateway = Substitute.For<IRoomReviewGateway>();

        _roomDetailGateway.GetRoomDetailAsync("room-1", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(CreateSampleRoom("room-1", "landlord-1"));
        _roomTravelTimesGateway.GetRoomTravelTimesAsync("room-1", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new TravelTimesDto("ictu", 1.0, false, []));

        _sessionStore.HasValidTokenAsync().Returns(false);
        _sessionStore.GetCachedUserProfileAsync().Returns((UserProfileDto?)null);

        _sut = CreateSut();
    }

    [TearDown]
    public void TearDown()
    {
        _sut?.Dispose();
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
    }

    private RoomDetailPageModel CreateSut() =>
        new(
            _roomDetailGateway,
            _roomTravelTimesGateway,
            _sessionStore,
            _navigation,
            _deviceActions,
            _houseRulesAcknowledgement,
            roomReviewGateway: _reviewGateway)
        {
            RoomId = "room-1",
            CampusId = "ictu"
        };

    [Test]
    public async Task InitializeAsync_PopulatesRatingSummaryBreakdownAndNewestFirstReviews()
    {
        var page = new RoomReviewsPageDto(
            new RoomRatingSummaryDto(4.5, 4, new StarBreakdownDto(2, 2, 0, 0, 0), RatingTier.High),
            new PagedResult<RoomReviewDto>(
                [
                    new RoomReviewDto("rev-2", "room-1", "stu-2", "Bob", 5, "Great!", FixedNow, FixedNow, "1"),
                    new RoomReviewDto("rev-1", "room-1", "stu-1", "Alice", 4, null, FixedNow.AddHours(-2), FixedNow.AddHours(-2), "1")
                ],
                TotalCount: 4,
                PageNumber: 1,
                PageSize: 10));

        _reviewGateway.ListReviewsAsync("room-1", 1, 10, Arg.Any<CancellationToken>()).Returns(page);

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasReviews, Is.True);
            Assert.That(_sut.HasNoReviews, Is.False);
            Assert.That(_sut.HasMoreReviews, Is.True);
            Assert.That(_sut.RatingSummary, Is.Not.Null);
            Assert.That(_sut.RatingSummary!.AverageText, Is.EqualTo("4.5"));
            Assert.That(_sut.RatingSummary.TotalReviews, Is.EqualTo(4));
            Assert.That(_sut.RatingSummary.StarRows, Has.Count.EqualTo(5));
            Assert.That(_sut.RatingSummary.StarRows[0].Stars, Is.EqualTo(5));
            Assert.That(_sut.RatingSummary.StarRows[0].Ratio, Is.EqualTo(0.5).Within(0.001));
            Assert.That(_sut.Reviews, Has.Count.EqualTo(2));
            Assert.That(_sut.Reviews[0].Id, Is.EqualTo("rev-2"));
            Assert.That(_sut.Reviews[0].HasComment, Is.True);
            Assert.That(_sut.Reviews[1].HasComment, Is.False);
        });
    }

    [Test]
    public async Task LoadMoreReviewsAsync_AppendsNextPageAndClearsHasMoreWhenExhausted()
    {
        var page1 = new RoomReviewsPageDto(
            new RoomRatingSummaryDto(4.0, 3, new StarBreakdownDto(1, 1, 1, 0, 0), RatingTier.High),
            new PagedResult<RoomReviewDto>(
                [
                    new RoomReviewDto("rev-3", "room-1", "stu-3", "C", 5, "Nice", FixedNow, FixedNow, "1"),
                    new RoomReviewDto("rev-2", "room-1", "stu-2", "B", 4, "Ok", FixedNow.AddHours(-1), FixedNow.AddHours(-1), "1")
                ],
                TotalCount: 3, PageNumber: 1, PageSize: 10));

        var page2 = new RoomReviewsPageDto(
            page1.Summary,
            new PagedResult<RoomReviewDto>(
                [new RoomReviewDto("rev-1", "room-1", "stu-1", "A", 3, "Fair", FixedNow.AddHours(-2), FixedNow.AddHours(-2), "1")],
                TotalCount: 3, PageNumber: 2, PageSize: 10));

        _reviewGateway.ListReviewsAsync("room-1", 1, 10, Arg.Any<CancellationToken>()).Returns(page1);
        _reviewGateway.ListReviewsAsync("room-1", 2, 10, Arg.Any<CancellationToken>()).Returns(page2);

        await _sut.InitializeAsync();
        await _sut.LoadMoreReviewsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Reviews, Has.Count.EqualTo(3));
            Assert.That(_sut.Reviews.Select(r => r.Id), Is.EqualTo(new[] { "rev-3", "rev-2", "rev-1" }));
            Assert.That(_sut.HasMoreReviews, Is.False);
        });
    }

    [Test]
    public async Task ReviewPermissions_RespectsGuestLandlordAndStudentStates()
    {
        var emptyPage = new RoomReviewsPageDto(
            new RoomRatingSummaryDto(null, 0, new StarBreakdownDto(0, 0, 0, 0, 0), RatingTier.Unrated),
            new PagedResult<RoomReviewDto>([], 0, 1, 10));
        _reviewGateway.ListReviewsAsync("room-1", 1, 10, Arg.Any<CancellationToken>()).Returns(emptyPage);

        // 1. Guest
        await _sut.InitializeAsync();
        Assert.Multiple(() =>
        {
            Assert.That(_sut.ShowSignInToReview, Is.True);
            Assert.That(_sut.CanWriteReview, Is.False);
        });

        // 2. Landlord (including owner) cannot rate
        _sessionStore.HasValidTokenAsync().Returns(true);
        _sessionStore.GetCachedUserProfileAsync().Returns(CreateProfile("landlord-1", "Landlord"));
        await _sut.InitializeAsync();
        Assert.Multiple(() =>
        {
            Assert.That(_sut.ShowSignInToReview, Is.False);
            Assert.That(_sut.CanWriteReview, Is.False);
        });

        // 3. Student without review can write
        _sessionStore.GetCachedUserProfileAsync().Returns(CreateProfile("stu-1", "Student"));
        await _sut.InitializeAsync();
        Assert.That(_sut.CanWriteReview, Is.True);

        // 4. Student who already has a review sees IsOwnReview=true and CanWriteReview=false
        var withOwnReview = new RoomReviewsPageDto(
            new RoomRatingSummaryDto(5.0, 1, new StarBreakdownDto(1, 0, 0, 0, 0), RatingTier.High),
            new PagedResult<RoomReviewDto>(
                [new RoomReviewDto("rev-own", "room-1", "stu-1", "Student", 5, "Mine", FixedNow, FixedNow, "1")],
                1, 1, 10));
        _reviewGateway.ListReviewsAsync("room-1", 1, 10, Arg.Any<CancellationToken>()).Returns(withOwnReview);

        await _sut.InitializeAsync();
        Assert.Multiple(() =>
        {
            Assert.That(_sut.CanWriteReview, Is.False);
            Assert.That(_sut.Reviews.Single().IsOwnReview, Is.True);
        });
    }

    [Test]
    public async Task SubmitReviewAsync_WhenRatingMissingOrCommentTooLong_ShowsValidationAndSkipsApi()
    {
        _sessionStore.HasValidTokenAsync().Returns(true);
        _sessionStore.GetCachedUserProfileAsync().Returns(CreateProfile("stu-1", "Student"));
        _reviewGateway.ListReviewsAsync("room-1", 1, 10, Arg.Any<CancellationToken>())
            .Returns(new RoomReviewsPageDto(
                new RoomRatingSummaryDto(null, 0, new StarBreakdownDto(0, 0, 0, 0, 0), RatingTier.Unrated),
                new PagedResult<RoomReviewDto>([], 0, 1, 10)));

        await _sut.InitializeAsync();
        _sut.OpenCreateReviewSheet();

        // Missing rating (0)
        await _sut.SubmitReviewAsync();
        Assert.That(_sut.HasReviewFormError, Is.True);

        // Comment > 500 chars
        _sut.SelectReviewStar("5");
        _sut.ReviewCommentInput = new string('a', 501);
        await _sut.SubmitReviewAsync();

        Assert.That(_sut.HasReviewFormError, Is.True);
        await _reviewGateway.DidNotReceive().CreateReviewAsync(Arg.Any<string>(), Arg.Any<CreateRoomReviewRequest>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task CreateEditAndDeleteReview_ValidFlows_UpdateStateAndSendIfMatch()
    {
        _sessionStore.HasValidTokenAsync().Returns(true);
        _sessionStore.GetCachedUserProfileAsync().Returns(CreateProfile("stu-1", "Student"));

        var emptyPage = new RoomReviewsPageDto(
            new RoomRatingSummaryDto(null, 0, new StarBreakdownDto(0, 0, 0, 0, 0), RatingTier.Unrated),
            new PagedResult<RoomReviewDto>([], 0, 1, 10));
        var afterCreatePage = new RoomReviewsPageDto(
            new RoomRatingSummaryDto(5.0, 1, new StarBreakdownDto(1, 0, 0, 0, 0), RatingTier.High),
            new PagedResult<RoomReviewDto>(
                [new RoomReviewDto("rev-1", "room-1", "stu-1", "Student", 5, "Awesome", FixedNow, FixedNow, "1")],
                1, 1, 10));

        _reviewGateway.ListReviewsAsync("room-1", 1, 10, Arg.Any<CancellationToken>())
            .Returns(emptyPage, afterCreatePage, afterCreatePage, emptyPage);
        _reviewGateway.CreateReviewAsync("room-1", Arg.Any<CreateRoomReviewRequest>(), Arg.Any<CancellationToken>())
            .Returns(new RoomReviewDto("rev-1", "room-1", "stu-1", "Student", 5, "Awesome", FixedNow, FixedNow, "1"));
        _reviewGateway.UpdateReviewAsync("room-1", "rev-1", "1", Arg.Any<UpdateRoomReviewRequest>(), Arg.Any<CancellationToken>())
            .Returns(new RoomReviewDto("rev-1", "room-1", "stu-1", "Student", 4, "Updated", FixedNow, FixedNow.AddMinutes(2), "2"));
        _deviceActions.DisplayAlertAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>())
            .Returns(true);

        await _sut.InitializeAsync();

        // Create
        _sut.OpenCreateReviewSheet();
        _sut.SelectReviewStar("5");
        _sut.ReviewCommentInput = "  Awesome  ";
        await _sut.SubmitReviewAsync();

        await _reviewGateway.Received(1).CreateReviewAsync(
            "room-1",
            Arg.Is<CreateRoomReviewRequest>(r => r.Rating == 5 && r.Comment == "Awesome"),
            Arg.Any<CancellationToken>());
        Assert.That(_sut.IsReviewSheetOpen, Is.False);
        Assert.That(_sut.Reviews, Has.Count.EqualTo(1));

        // Edit
        _sut.OpenEditReviewSheet(_sut.Reviews.Single());
        _sut.SelectReviewStar("4");
        _sut.ReviewCommentInput = "Updated";
        await _sut.SubmitReviewAsync();

        await _reviewGateway.Received(1).UpdateReviewAsync(
            "room-1",
            "rev-1",
            "1",
            Arg.Is<UpdateRoomReviewRequest>(r => r.Rating == 4 && r.Comment == "Updated"),
            Arg.Any<CancellationToken>());

        // Delete
        await _sut.DeleteReviewAsync(_sut.Reviews.Single());
        await _reviewGateway.Received(1).DeleteReviewAsync("room-1", "rev-1", Arg.Any<CancellationToken>());
        Assert.That(_sut.HasNoReviews, Is.True);
    }

    [Test]
    public async Task SubmitReviewAsync_On409Conflict_ShowsLocalizedErrorAndRefreshesReviews()
    {
        _sessionStore.HasValidTokenAsync().Returns(true);
        _sessionStore.GetCachedUserProfileAsync().Returns(CreateProfile("stu-1", "Student"));
        _reviewGateway.ListReviewsAsync("room-1", 1, 10, Arg.Any<CancellationToken>())
            .Returns(new RoomReviewsPageDto(
                new RoomRatingSummaryDto(null, 0, new StarBreakdownDto(0, 0, 0, 0, 0), RatingTier.Unrated),
                new PagedResult<RoomReviewDto>([], 0, 1, 10)));
        _reviewGateway.CreateReviewAsync("room-1", Arg.Any<CreateRoomReviewRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("Duplicate", HttpStatusCode.Conflict, "CONCURRENCY_CONFLICT"));

        await _sut.InitializeAsync();
        _sut.OpenCreateReviewSheet();
        _sut.SelectReviewStar("4");

        await _sut.SubmitReviewAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasReviewFormError, Is.True);
            Assert.That(_sut.ReviewFormErrorMessage, Is.EqualTo(AppResources.GetString("RoomDetail_Reviews_ErrorDuplicate")));
            Assert.That(_sut.IsReviewSheetOpen, Is.True);
        });
        await _reviewGateway.Received(2).ListReviewsAsync("room-1", 1, 10, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task CultureSwitch_UpdatesLocalizedReviewSummaryText()
    {
        var page = new RoomReviewsPageDto(
            new RoomRatingSummaryDto(4.5, 2, new StarBreakdownDto(1, 1, 0, 0, 0), RatingTier.High),
            new PagedResult<RoomReviewDto>([], 2, 1, 10));
        _reviewGateway.ListReviewsAsync("room-1", 1, 10, Arg.Any<CancellationToken>()).Returns(page);

        await _sut.InitializeAsync();
        Assert.That(_sut.RatingSummary!.TotalReviewsText, Does.Contain("reviews"));

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        Assert.That(_sut.RatingSummary!.TotalReviewsText, Does.Contain("đánh giá"));
    }

    [TestCase(HttpStatusCode.Conflict, "CONCURRENCY_CONFLICT")]
    [TestCase(HttpStatusCode.PreconditionFailed, "ETAG_MISMATCH")]
    public async Task EditReview_On409Or412Conflict_RefreshesConcurrencyTokenAndAllowsRetrySuccess(
        HttpStatusCode statusCode,
        string errorCode)
    {
        _sessionStore.HasValidTokenAsync().Returns(true);
        _sessionStore.GetCachedUserProfileAsync().Returns(CreateProfile("stu-1", "Student"));

        var initialPage = new RoomReviewsPageDto(
            new RoomRatingSummaryDto(5.0, 1, new StarBreakdownDto(1, 0, 0, 0, 0), RatingTier.High),
            new PagedResult<RoomReviewDto>(
                [new RoomReviewDto("rev-1", "room-1", "stu-1", "Student", 5, "Initial", FixedNow, FixedNow, "1")],
                1, 1, 10));
        var refreshedPage = new RoomReviewsPageDto(
            new RoomRatingSummaryDto(4.0, 1, new StarBreakdownDto(0, 1, 0, 0, 0), RatingTier.High),
            new PagedResult<RoomReviewDto>(
                [new RoomReviewDto("rev-1", "room-1", "stu-1", "Student", 4, "Concurrent", FixedNow, FixedNow.AddMinutes(1), "2")],
                1, 1, 10));
        var finalPage = new RoomReviewsPageDto(
            new RoomRatingSummaryDto(5.0, 1, new StarBreakdownDto(1, 0, 0, 0, 0), RatingTier.High),
            new PagedResult<RoomReviewDto>(
                [new RoomReviewDto("rev-1", "room-1", "stu-1", "Student", 5, "Retried", FixedNow, FixedNow.AddMinutes(2), "3")],
                1, 1, 10));

        _reviewGateway.ListReviewsAsync("room-1", 1, 10, Arg.Any<CancellationToken>())
            .Returns(initialPage, refreshedPage, finalPage);
        _reviewGateway.UpdateReviewAsync("room-1", "rev-1", "1", Arg.Any<UpdateRoomReviewRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("Conflict", statusCode, errorCode));
        _reviewGateway.UpdateReviewAsync("room-1", "rev-1", "2", Arg.Any<UpdateRoomReviewRequest>(), Arg.Any<CancellationToken>())
            .Returns(new RoomReviewDto("rev-1", "room-1", "stu-1", "Student", 5, "Retried", FixedNow, FixedNow.AddMinutes(2), "3"));

        await _sut.InitializeAsync();
        _sut.OpenEditReviewSheet(_sut.Reviews.Single());
        _sut.SelectReviewStar("5");
        _sut.ReviewCommentInput = "Retried";

        // First submit hits 409/412: shows conflict error, keeps sheet open, and refreshes token to "2".
        await _sut.SubmitReviewAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasReviewFormError, Is.True);
            Assert.That(_sut.ReviewFormErrorMessage, Is.EqualTo(AppResources.GetString("RoomDetail_Reviews_ErrorConflict")));
            Assert.That(_sut.IsReviewSheetOpen, Is.True);
        });

        // Second submit retries with refreshed If-Match "2" and succeeds.
        await _sut.SubmitReviewAsync();

        await _reviewGateway.Received(1).UpdateReviewAsync(
            "room-1", "rev-1", "2",
            Arg.Is<UpdateRoomReviewRequest>(r => r.Rating == 5 && r.Comment == "Retried"),
            Arg.Any<CancellationToken>());
        Assert.That(_sut.IsReviewSheetOpen, Is.False);
    }

    [Test]
    public async Task LoadReviews_WhenListFails_ShowsErrorWithoutEmptyStateAndResetsOnRoomChange()
    {
        // 1. Initial load fails -> Error banner without Empty state
        _reviewGateway.ListReviewsAsync("room-1", 1, 10, Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("Network", HttpStatusCode.ServiceUnavailable));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasReviewsLoadError, Is.True);
            Assert.That(_sut.HasNoReviews, Is.False);
            Assert.That(_sut.HasReviews, Is.False);
        });

        // 2. Room 1 succeeds with 1 review
        var room1Page = new RoomReviewsPageDto(
            new RoomRatingSummaryDto(5.0, 1, new StarBreakdownDto(1, 0, 0, 0, 0), RatingTier.High),
            new PagedResult<RoomReviewDto>(
                [new RoomReviewDto("rev-1", "room-1", "stu-1", "Alice", 5, "Great", FixedNow, FixedNow, "1")],
                1, 1, 10));
        _reviewGateway.ListReviewsAsync("room-1", 1, 10, Arg.Any<CancellationToken>()).Returns(room1Page);
        await _sut.InitializeAsync();
        Assert.That(_sut.Reviews, Has.Count.EqualTo(1));

        // 3. Switch to Room 2 where reviews fail -> Room 1 state must be cleared
        _roomDetailGateway.GetRoomDetailAsync("room-2", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(CreateSampleRoom("room-2", "landlord-1"));
        _roomTravelTimesGateway.GetRoomTravelTimesAsync("room-2", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new TravelTimesDto("ictu", 1.0, false, []));
        _reviewGateway.ListReviewsAsync("room-2", 1, 10, Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("Offline", HttpStatusCode.ServiceUnavailable));

        _sut.RoomId = "room-2";
        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasReviewsLoadError, Is.True);
            Assert.That(_sut.HasNoReviews, Is.False);
            Assert.That(_sut.HasReviews, Is.False);
            Assert.That(_sut.Reviews, Is.Empty);
            Assert.That(_sut.RatingSummary, Is.Null);
        });
    }

    private static UserProfileDto CreateProfile(string id, string role) =>
        new(id, "test@ictu.edu.vn", "Test User", role, "Local", null, null, true, FixedNow);

    private static RoomDetailDto CreateSampleRoom(string id, string landlordId) =>
        new(
            Id: id,
            Title: "Sunny Room",
            Description: "Near ICTU",
            RoomType: RoomType.BoardingRoom,
            Status: ListingStatus.Available,
            IsVerified: true,
            MonthlyRentVnd: 2500000,
            DepositVnd: 2500000,
            AreaM2: 24,
            MaxOccupants: 2,
            Furnishing: Furnishing.Basic,
            AvailableFrom: null,
            Address: new AddressDto("123 Z115", "Tan Thinh", "Thai Nguyen"),
            Location: new GeoPointDto(21.5851, 105.8066),
            DistanceKm: 0.8,
            Utilities: new UtilitiesView(3500, 15000, WaterPriceUnit.PerCubicMeter, 0, 0, null, 2800000),
            Amenities: [Amenity.Wifi],
            Safety: new SafetyDto(3, true, [SafetyFeature.Cctv]),
            HouseRules: null,
            Photos: [],
            Landlord: new LandlordContactDto(landlordId, "Landlord A", true, FixedNow.AddMonths(-6), "0900000000", null),
            IsFavourite: false,
            PublishedAtUtc: FixedNow,
            LastUpdatedAtUtc: FixedNow);
}
