using System.Globalization;
using System.Net;
using System.Threading.Tasks;
using NSubstitute;
using NUnit.Framework;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Listings.Core;
using RoomToRentRadar.Services.Navigation.Core;
using ViewState = RoomToRentRadar.PageModels.Base.ViewState;

namespace RoomToRentRadarUnitTests.PageModels;

[TestFixture]
public class MyListingsPageModelTests
{
    private INavigationService _navigation = null!;
    private IMyListingGateway _listingGateway = null!;
    private IAuthGateway _authGateway = null!;
    private ISessionStore _sessionStore = null!;
    private MyListingsPageModel _sut = null!;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("en-US"));

        _navigation = Substitute.For<INavigationService>();
        _listingGateway = Substitute.For<IMyListingGateway>();
        _authGateway = Substitute.For<IAuthGateway>();
        _sessionStore = Substitute.For<ISessionStore>();

        _listingGateway.ListMyListingsAsync(
                Arg.Any<ListingStatus?>(),
                Arg.Any<int>(),
                Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns(new PagedMyListings([], 0, 1, MyListingsPageModel.PageSize, Counts()));

        _sut = new MyListingsPageModel(_navigation, _listingGateway, _authGateway, _sessionStore);
    }

    [TearDown]
    public void TearDown()
    {
        LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("en-US"));
    }

    [Test]
    public async Task ML01_VerifiedLandlord_ShowsItemsCountsAndPostPermission()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);

        var counts = Counts(
            (ListingStatus.Available, 2),
            (ListingStatus.PendingReview, 1));
        _listingGateway.ListMyListingsAsync(
                null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(new PagedMyListings(
            [
                Listing("room-1", ListingStatus.Available),
                Listing("room-2", ListingStatus.Available),
                Listing("room-3", ListingStatus.PendingReview)
            ], 3, 1, MyListingsPageModel.PageSize, counts));

        await _sut.AppearAsync();

        Assert.That(_sut.ProfileState, Is.EqualTo(LandlordProfileState.Confirmed));
        Assert.That(_sut.Items, Has.Count.EqualTo(3));
        Assert.That(_sut.HasContent, Is.True);
        Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
        Assert.That(_sut.CanPostListing, Is.True);
        Assert.That(_sut.ShowVerificationBanner, Is.False);
        Assert.That(_sut.AllCount, Is.EqualTo(3));
        Assert.That(_sut.StatusChips, Has.Count.EqualTo(7));
        Assert.That(
            _sut.StatusChips.Select(c => c.Status),
            Is.EqualTo(new ListingStatus?[]
            {
                null,
                ListingStatus.Available,
                ListingStatus.PendingReview,
                ListingStatus.Rented,
                ListingStatus.Rejected,
                ListingStatus.Unpublished,
                ListingStatus.Suspended
            }));
        Assert.That(Chip(ListingStatus.Available).Count, Is.EqualTo(2));
        Assert.That(Chip(ListingStatus.PendingReview).Count, Is.EqualTo(1));
        Assert.That(Chip(ListingStatus.Rented).Count, Is.Zero);
        Assert.That(Chip(null).Count, Is.EqualTo(3));
        Assert.That(Chip(null).IsSelected, Is.True);
    }

    [Test]
    public async Task ML02_UnverifiedLandlordWithNoListings_ShowsPendingBannerAndNoEmptyAction()
    {
        SetupLandlord(cachedVerified: false, latestVerified: false);

        await _sut.AppearAsync();

        Assert.That(_sut.ShowVerificationBanner, Is.True);
        Assert.That(_sut.CanPostListing, Is.False);
        Assert.That(_sut.State, Is.EqualTo(ViewState.Empty));
        Assert.That(_sut.EmptyTitle, Is.EqualTo(AppResources.GetString("MyListings_EmptyAll_Title")));
        Assert.That(_sut.EmptyMessage, Is.EqualTo(AppResources.GetString("MyListings_EmptyAll_MessageUnverified")));
        Assert.That(_sut.EmptyActionCommand, Is.Null);
    }

    [Test]
    public async Task ML03_UnverifiedLandlordWithListings_StillShowsCardsAndKeepsVerifiedActionsLocked()
    {
        SetupLandlord(cachedVerified: false, latestVerified: false);

        var counts = Counts(
            (ListingStatus.Available, 1),
            (ListingStatus.Unpublished, 1),
            (ListingStatus.Rejected, 1),
            (ListingStatus.Suspended, 1));
        _listingGateway.ListMyListingsAsync(
                null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(new PagedMyListings(
            [
                Listing("room-a", ListingStatus.Available),
                Listing("room-u", ListingStatus.Unpublished),
                Listing("room-r", ListingStatus.Rejected),
                Listing("room-s", ListingStatus.Suspended)
            ], 4, 1, MyListingsPageModel.PageSize, counts));

        await _sut.AppearAsync();

        Assert.That(_sut.ShowVerificationBanner, Is.True);
        Assert.That(_sut.CanPostListing, Is.False);
        Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
        Assert.That(_sut.Items, Has.Count.EqualTo(4));

        var available = _sut.Items.Single(item => item.Status == ListingStatus.Available);
        Assert.That(available.CanMarkRented, Is.True);
        Assert.That(available.IsMarkRentedEnabled, Is.True);
        Assert.That(available.CanUnpublish, Is.True);
        Assert.That(available.IsUnpublishEnabled, Is.True);

        var unpublished = _sut.Items.Single(item => item.Status == ListingStatus.Unpublished);
        Assert.That(unpublished.CanRepublish, Is.True);
        Assert.That(unpublished.IsRepublishEnabled, Is.False);

        var rejected = _sut.Items.Single(item => item.Status == ListingStatus.Rejected);
        Assert.That(rejected.CanResubmit, Is.True);
        Assert.That(rejected.IsResubmitEnabled, Is.False);
    }

    [Test]
    public async Task ML04_Guest_RequiresSignInOnceAndNeverCallsListingGateway()
    {
        _sessionStore.HasValidTokenAsync().Returns(false);

        await _sut.AppearAsync();

        Assert.That(_sut.ProfileState, Is.EqualTo(LandlordProfileState.Guest));
        Assert.That(_sut.IsGuest, Is.True);
        Assert.That(_sut.State, Is.EqualTo(ViewState.Empty));
        Assert.That(_sut.Items, Is.Empty);
        await _navigation.Received(1).RequireSignInAsync(AppRoutes.MyListings);
        await _listingGateway.DidNotReceiveWithAnyArgs().ListMyListingsAsync();

        await _sut.AppearAsync();

        await _navigation.Received(1).RequireSignInAsync(AppRoutes.MyListings);
    }

    [TestCase("Student")]
    [TestCase("Admin")]
    public async Task ML05_CachedRoleIsNotLandlord_ShowsForbiddenWithoutCallingApis(string role)
    {
        _sessionStore.HasValidTokenAsync().Returns(true);
        _sessionStore.GetCachedUserProfileAsync().Returns(Profile(role, isVerified: false));

        await _sut.AppearAsync();

        Assert.That(_sut.ProfileState, Is.EqualTo(LandlordProfileState.ForbiddenRole));
        Assert.That(_sut.IsForbiddenRole, Is.True);
        Assert.That(_sut.State, Is.EqualTo(ViewState.Empty));
        Assert.That(_sut.Items, Is.Empty);
        await _listingGateway.DidNotReceiveWithAnyArgs().ListMyListingsAsync();
        await _authGateway.DidNotReceiveWithAnyArgs().GetCurrentUserProfileAsync();
    }

    [Test]
    public async Task ML06_FilterAvailableThenRejected_ReplacesItemsAndKeepsAllCount()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);

        var allPage = Page([Listing("room-all", ListingStatus.Available)], 6,
            Counts(
                (ListingStatus.Available, 3),
                (ListingStatus.PendingReview, 1),
                (ListingStatus.Rented, 1),
                (ListingStatus.Rejected, 1)));
        var availablePage = Page(
            [Listing("room-a", ListingStatus.Available)], 3, allPage.CountsByStatus);
        var rejectedPage = Page(
            [Listing("room-r", ListingStatus.Rejected)], 1, allPage.CountsByStatus);

        _listingGateway.ListMyListingsAsync(null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(allPage);
        _listingGateway.ListMyListingsAsync(ListingStatus.Available, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(availablePage);
        _listingGateway.ListMyListingsAsync(ListingStatus.Rejected, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(rejectedPage);

        await _sut.AppearAsync();

        await _sut.SelectStatusCommand.ExecuteAsync(Chip(ListingStatus.Available));

        Assert.That(_sut.SelectedStatus, Is.EqualTo(ListingStatus.Available));
        Assert.That(_sut.Items.Select(item => item.Status), Is.All.EqualTo(ListingStatus.Available));

        await _sut.SelectStatusCommand.ExecuteAsync(Chip(ListingStatus.Rejected));

        Assert.That(_sut.SelectedStatus, Is.EqualTo(ListingStatus.Rejected));
        Assert.That(_sut.Items, Has.Count.EqualTo(1));
        Assert.That(_sut.Items[0].Status, Is.EqualTo(ListingStatus.Rejected));
        Assert.That(_sut.AllCount, Is.EqualTo(6));
        Assert.That(Chip(ListingStatus.Rejected).IsSelected, Is.True);
        Assert.That(Chip(ListingStatus.Available).IsSelected, Is.False);
        Assert.That(Chip(null).IsSelected, Is.False);
        await _listingGateway.Received(1).ListMyListingsAsync(
            ListingStatus.Rejected, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ML07_FilteredEmpty_ShowsFilteredEmptyAndShowAllResetsFilter()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);

        var allPage = Page([Listing("room-all", ListingStatus.Available)], 3,
            Counts((ListingStatus.Available, 3)));
        var rejectedPage = Page([], 0, Counts((ListingStatus.Available, 3)));

        _listingGateway.ListMyListingsAsync(null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(allPage);
        _listingGateway.ListMyListingsAsync(ListingStatus.Rejected, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(rejectedPage);

        await _sut.AppearAsync();
        await _sut.SelectStatusCommand.ExecuteAsync(Chip(ListingStatus.Rejected));

        Assert.That(_sut.State, Is.EqualTo(ViewState.Empty));
        Assert.That(_sut.EmptyTitle, Is.EqualTo(AppResources.GetString("MyListings_EmptyFiltered_Title")));
        Assert.That(_sut.EmptyActionText, Is.EqualTo(AppResources.GetString("MyListings_ShowAll")));
        Assert.That(_sut.EmptyActionCommand, Is.SameAs(_sut.ShowAllCommand));

        await _sut.ShowAllCommand.ExecuteAsync(null);

        Assert.That(_sut.SelectedStatus, Is.Null);
        Assert.That(_sut.Items, Has.Count.EqualTo(1));
        Assert.That(Chip(null).IsSelected, Is.True);
        Assert.That(Chip(ListingStatus.Rejected).IsSelected, Is.False);
    }

    [Test]
    public async Task ML08_PaginationAcrossThreePages_DedupesAndStopsAtTotalCount()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);

        var counts = Counts((ListingStatus.Available, 50));
        var first = Page(Enumerable.Range(1, 20).Select(i => Listing($"room-{i}", ListingStatus.Available)).ToArray(),
            50, counts, 1);
        var second = Page(
            new[] { Listing("room-20", ListingStatus.Available) }
                .Concat(Enumerable.Range(21, 19).Select(i => Listing($"room-{i}", ListingStatus.Available)))
                .ToArray(),
            50, counts, 2);
        var third = Page(Enumerable.Range(40, 11).Select(i => Listing($"room-{i}", ListingStatus.Available)).ToArray(),
            50, counts, 3);

        _listingGateway.ListMyListingsAsync(null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(first);
        _listingGateway.ListMyListingsAsync(null, 2, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(second);
        _listingGateway.ListMyListingsAsync(null, 3, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(third);

        await _sut.AppearAsync();
        Assert.That(_sut.Items, Has.Count.EqualTo(20));
        Assert.That(_sut.HasMoreItems, Is.True);

        await _sut.LoadMoreCommand.ExecuteAsync(null);
        Assert.That(_sut.Items, Has.Count.EqualTo(39));
        Assert.That(_sut.HasMoreItems, Is.True);

        await _sut.LoadMoreCommand.ExecuteAsync(null);
        Assert.That(_sut.Items, Has.Count.EqualTo(50));
        Assert.That(_sut.Items.Count, Is.EqualTo(_sut.Items.Select(item => item.Id).Distinct().Count()));
        Assert.That(_sut.Items.Count, Is.LessThanOrEqualTo(50));
        Assert.That(_sut.HasMoreItems, Is.False);
        Assert.That(_sut.AllCount, Is.EqualTo(50));
    }

    [Test]
    public async Task ML08_LoadMoreFailure_KeepsCardsAndRetryRecovers()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);

        var counts = Counts((ListingStatus.Available, 2));
        _listingGateway.ListMyListingsAsync(null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page([Listing("room-1", ListingStatus.Available)], 2, counts, 1));
        _listingGateway.ListMyListingsAsync(null, 2, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(
                Task.FromException<PagedMyListings>(
                    new ApiException("offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError)),
                Task.FromResult(Page([Listing("room-2", ListingStatus.Available)], 2, counts, 2)));

        await _sut.AppearAsync();
        await _sut.LoadMoreCommand.ExecuteAsync(null);

        Assert.That(_sut.IsLoadMoreFailed, Is.True);
        Assert.That(_sut.Items, Has.Count.EqualTo(1));
        Assert.That(_sut.HasMoreItems, Is.True);

        await _sut.RetryLoadMoreCommand.ExecuteAsync(null);

        Assert.That(_sut.IsLoadMoreFailed, Is.False);
        Assert.That(_sut.Items, Has.Count.EqualTo(2));
        Assert.That(_sut.HasMoreItems, Is.False);
    }

    [Test]
    public async Task ML09_FilterChangeWhileFirstPageInFlight_OldResponseCannotOverwriteNewFilter()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);

        _listingGateway.ListMyListingsAsync(null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page([Listing("room-all", ListingStatus.Available)], 5,
                Counts((ListingStatus.Available, 5))));

        var availableStarted = new TaskCompletionSource<PagedMyListings>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var rejectedStarted = new TaskCompletionSource<PagedMyListings>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        _listingGateway.ListMyListingsAsync(
                ListingStatus.Available, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(availableStarted.Task);
        _listingGateway.ListMyListingsAsync(
                ListingStatus.Rejected, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(rejectedStarted.Task);

        await _sut.AppearAsync();

        var availableTask = _sut.SelectStatusCommand.ExecuteAsync(Chip(ListingStatus.Available));
        await _sut.SelectStatusCommand.ExecuteAsync(Chip(ListingStatus.Rejected));

        availableStarted.SetResult(Page([Listing("room-a", ListingStatus.Available)], 5,
            Counts((ListingStatus.Available, 5))));
        rejectedStarted.SetResult(Page([Listing("room-r", ListingStatus.Rejected)], 6,
            Counts((ListingStatus.Rejected, 1), (ListingStatus.Available, 5))));

        await availableTask;

        Assert.That(_sut.SelectedStatus, Is.EqualTo(ListingStatus.Rejected));
        Assert.That(_sut.Items, Has.Count.EqualTo(1));
        Assert.That(_sut.Items[0].Status, Is.EqualTo(ListingStatus.Rejected));
        Assert.That(_sut.AllCount, Is.EqualTo(6));
        Assert.That(Chip(ListingStatus.Rejected).Count, Is.EqualTo(1));
        Assert.That(Chip(ListingStatus.Available).Count, Is.EqualTo(5));
    }

    [Test]
    public async Task ML10_NullOrBlankCoverThumbnail_HasCoverIsFalse()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);

        _listingGateway.ListMyListingsAsync(null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page(
            [
                Listing("room-null", ListingStatus.Available, cover: null),
                Listing("room-blank", ListingStatus.Available, cover: "   "),
                Listing("room-image", ListingStatus.Available, cover: "https://cdn.example/cover.jpg")
            ], 3, Counts((ListingStatus.Available, 3))));

        await _sut.AppearAsync();

        Assert.That(_sut.Items.Single(item => item.Id == "room-null").HasCover, Is.False);
        Assert.That(_sut.Items.Single(item => item.Id == "room-blank").HasCover, Is.False);
        Assert.That(_sut.Items.Single(item => item.Id == "room-image").HasCover, Is.True);
    }

    [Test]
    public async Task ML18_VerificationChanged_RefreshesSessionAndUpdatesExistingCards()
    {
        SetupLandlord(cachedVerified: false, latestVerified: true);

        _listingGateway.ListMyListingsAsync(null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page(
            [
                Listing("room-u", ListingStatus.Unpublished),
                Listing("room-r", ListingStatus.Rejected)
            ], 2, Counts((ListingStatus.Unpublished, 1), (ListingStatus.Rejected, 1))));

        var latest = Profile("Landlord", isVerified: true);
        var tokens = new AuthTokensDto(
            "new-access", "new-refresh",
            DateTime.UtcNow.AddHours(1), DateTime.UtcNow.AddDays(7), latest);

        _sessionStore.GetRefreshTokenAsync().Returns("refresh-token");
        _authGateway.RefreshTokenAsync(
                Arg.Is<RefreshTokenRequest>(request => request.RefreshToken == "refresh-token"),
                Arg.Any<CancellationToken>())
            .Returns(tokens);
        _sessionStore.SaveSessionAsync(tokens, Arg.Any<CancellationToken>()).Returns(true);

        await _sut.AppearAsync();

        Assert.That(_sut.ProfileState, Is.EqualTo(LandlordProfileState.Confirmed));
        Assert.That(_sut.IsLandlordVerified, Is.True);
        Assert.That(_sut.ShowVerificationBanner, Is.False);
        Assert.That(_sut.CanPostListing, Is.True);
        Assert.That(_sut.Items.Single(item => item.Status == ListingStatus.Unpublished).IsRepublishEnabled, Is.True);
        Assert.That(_sut.Items.Single(item => item.Status == ListingStatus.Rejected).IsResubmitEnabled, Is.True);

        await _authGateway.Received(1).RefreshTokenAsync(
            Arg.Any<RefreshTokenRequest>(), Arg.Any<CancellationToken>());
        await _sessionStore.Received(1).SaveSessionAsync(tokens, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ML18_TokenRefreshFailure_KeepsLatestProfile()
    {
        SetupLandlord(cachedVerified: false, latestVerified: true);

        _listingGateway.ListMyListingsAsync(null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page([Listing("room-u", ListingStatus.Unpublished)], 1,
                Counts((ListingStatus.Unpublished, 1))));

        _sessionStore.GetRefreshTokenAsync().Returns("refresh-token");
        _authGateway.RefreshTokenAsync(Arg.Any<RefreshTokenRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<AuthTokensDto>(
                new ApiException("offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError)));

        await _sut.AppearAsync();

        Assert.That(_sut.ProfileState, Is.EqualTo(LandlordProfileState.Confirmed));
        Assert.That(_sut.IsLandlordVerified, Is.True);
        Assert.That(_sut.ShowVerificationBanner, Is.False);
        Assert.That(_sut.Items[0].IsRepublishEnabled, Is.True);
        await _sessionStore.DidNotReceiveWithAnyArgs()
            .SaveSessionAsync(Arg.Any<AuthTokensDto>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ML24_ProfileNetworkFailureWithCache_ShowsCachedOfflineAndKeepsVerification()
    {
        var cached = Profile("Landlord", isVerified: true);
        _sessionStore.HasValidTokenAsync().Returns(true);
        _sessionStore.GetCachedUserProfileAsync().Returns(cached);
        _sessionStore.GetAccessTokenAsync().Returns("access-token");
        _authGateway.GetCurrentUserProfileAsync("access-token")
            .Returns(Task.FromException<UserProfileDto>(
                new ApiException("offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError)));

        _listingGateway.ListMyListingsAsync(null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page([Listing("room-1", ListingStatus.Available)], 1,
                Counts((ListingStatus.Available, 1))));

        await _sut.AppearAsync();

        Assert.That(_sut.ProfileState, Is.EqualTo(LandlordProfileState.CachedOffline));
        Assert.That(_sut.IsCachedProfileNoticeVisible, Is.True);
        Assert.That(_sut.IsLandlordVerified, Is.True);
        Assert.That(_sut.ShowVerificationBanner, Is.False);
        Assert.That(_sut.ProfileErrorMessage, Is.Empty);
        Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
        Assert.That(_sut.Items, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task ML25_LanguageSwitch_UpdatesTitleChipsPricesAndEmptyTexts()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);

        _listingGateway.ListMyListingsAsync(null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page([Listing("room-1", ListingStatus.Available, rent: 2_500_000)], 1,
                Counts((ListingStatus.Available, 1))));

        await _sut.AppearAsync();

        var englishTitle = _sut.PageTitle;
        var englishPrice = _sut.Items[0].PriceText;

        var vietnamese = CultureInfo.GetCultureInfo("vi-VN");
        LocalizedStrings.Instance.SetCulture(vietnamese);

        Assert.That(_sut.PageTitle, Is.EqualTo(AppResources.GetString("MyListings_Title", vietnamese)));
        Assert.That(_sut.PageTitle, Is.Not.EqualTo(englishTitle));
        Assert.That(Chip(ListingStatus.Available).Label,
            Is.EqualTo(AppResources.GetString("MyListings_Status_Available", vietnamese)));
        Assert.That(_sut.Items[0].PriceText, Is.EqualTo("2,5 tr/tháng"));
        Assert.That(_sut.Items[0].PriceText, Is.Not.EqualTo(englishPrice));
        Assert.That(_sut.Items[0].StatusLabel,
            Is.EqualTo(AppResources.GetString("MyListings_Status_Available", vietnamese)));
        Assert.That(_sut.EmptyTitle, Is.EqualTo(AppResources.GetString("MyListings_EmptyAll_Title", vietnamese)));
    }

    [Test]
    public async Task ML26_PostListing_WhenVerified_NavigatesToEditor()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);

        await _sut.AppearAsync();
        await _sut.PostListingCommand.ExecuteAsync(null);

        await _navigation.Received(1).GoToAsync(AppRoutes.ListingEditor);
    }

    [Test]
    public async Task ML26_PostListing_WhenUnverified_DoesNotNavigate()
    {
        SetupLandlord(cachedVerified: false, latestVerified: false);

        await _sut.AppearAsync();
        await _sut.PostListingCommand.ExecuteAsync(null);

        await _navigation.DidNotReceive().GoToAsync(AppRoutes.ListingEditor);
    }

    [Test]
    public async Task ML26_CheckContactDetails_NavigatesToAccountTab()
    {
        SetupLandlord(cachedVerified: false, latestVerified: false);

        await _sut.AppearAsync();
        await _sut.CheckContactDetailsCommand.ExecuteAsync(null);

        await _navigation.Received(1).GoToTabAsync(AppRoutes.Account);
    }

    [Test]
    public async Task ML26_OpenRoomDetail_UsesEscapedRoomId()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);

        const string roomId = "room/1 a";
        _listingGateway.ListMyListingsAsync(null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page([Listing(roomId, ListingStatus.Available)], 1,
                Counts((ListingStatus.Available, 1))));

        await _sut.AppearAsync();
        await _sut.OpenRoomDetailCommand.ExecuteAsync(_sut.Items[0]);

        await _navigation.Received(1).GoToAsync(
            $"{AppRoutes.RoomDetail}?roomId={Uri.EscapeDataString(roomId)}");
    }

    [Test]
    public async Task ML26_SignInCommand_WhenGuest_RequiresSignIn()
    {
        _sessionStore.HasValidTokenAsync().Returns(false);

        await _sut.SignInCommand.ExecuteAsync(null);

        await _navigation.Received(1).RequireSignInAsync(AppRoutes.MyListings);
    }

    [Test]
    public async Task ProfileErrorWithoutCache_SetsErrorAndReloadRetries()
    {
        _sessionStore.HasValidTokenAsync().Returns(true);
        _sessionStore.GetCachedUserProfileAsync().Returns((UserProfileDto?)null);
        _sessionStore.GetAccessTokenAsync().Returns("access-token");
        _authGateway.GetCurrentUserProfileAsync("access-token")
            .Returns(Task.FromException<UserProfileDto>(
                new ApiException("server", HttpStatusCode.InternalServerError, "INTERNAL_ERROR")));

        await _sut.AppearAsync();

        Assert.That(_sut.ProfileState, Is.EqualTo(LandlordProfileState.Error));
        Assert.That(_sut.HasProfileError, Is.True);
        Assert.That(_sut.IsWorkspaceVisible, Is.False);
        await _listingGateway.DidNotReceiveWithAnyArgs().ListMyListingsAsync();

        _authGateway.GetCurrentUserProfileAsync("access-token")
            .Returns(Profile("Landlord", isVerified: true));

        await _sut.ReloadCommand.ExecuteAsync(null);

        Assert.That(_sut.ProfileState, Is.EqualTo(LandlordProfileState.Confirmed));
        Assert.That(_sut.IsWorkspaceVisible, Is.True);
        await _listingGateway.Received(1).ListMyListingsAsync(
            null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task UnauthorizedResponse_RequiresSignInOnlyOnceAcrossRepeatedAppear()
    {
        _sessionStore.HasValidTokenAsync().Returns(true);
        _sessionStore.GetCachedUserProfileAsync().Returns(Profile("Landlord", isVerified: true));
        _sessionStore.GetAccessTokenAsync().Returns("access-token");

        var unauthorized = new ApiException("unauthorized", HttpStatusCode.Unauthorized, "UNAUTHORIZED");
        _listingGateway.ListMyListingsAsync(
                Arg.Any<ListingStatus?>(),
                Arg.Any<int>(),
                Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PagedMyListings>(unauthorized));
        _authGateway.GetCurrentUserProfileAsync("access-token")
            .Returns(Task.FromException<UserProfileDto>(unauthorized));

        await _sut.AppearAsync();
        await _sut.AppearAsync();

        await _navigation.Received(1).RequireSignInAsync(AppRoutes.MyListings);
    }

    private UserProfileDto SetupLandlord(bool cachedVerified, bool latestVerified)
    {
        var cached = Profile("Landlord", cachedVerified);
        var latest = Profile("Landlord", latestVerified);

        _sessionStore.HasValidTokenAsync().Returns(true);
        _sessionStore.GetCachedUserProfileAsync().Returns(cached);
        _sessionStore.GetAccessTokenAsync().Returns("access-token");
        _authGateway.GetCurrentUserProfileAsync("access-token").Returns(latest);

        return cached;
    }

    private MyListingStatusChipItem Chip(ListingStatus? status) =>
        _sut.StatusChips.Single(chip => chip.Status == status);

    private static UserProfileDto Profile(string role, bool isVerified, string id = "landlord-1") =>
        new(
            Id: id,
            Email: "landlord@example.com",
            FullName: "Landlord Example",
            Role: role,
            AuthProvider: "EmailPassword",
            PhoneNumber: "0912345678",
            StudentCode: null,
            IsVerified: isVerified,
            CreatedAtUtc: new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            SelectedCampusId: "ictu",
            PreferredLanguage: "en-US");

    private static MyListingSummaryDto Listing(
        string id,
        ListingStatus status,
        string? cover = "https://cdn.example/cover.jpg",
        long rent = 2_500_000,
        bool needsReReview = false,
        string? statusReason = null) =>
        new(
            Id: id,
            Title: $"Room {id}",
            Status: status,
            StatusReason: statusReason,
            NeedsReReview: needsReReview,
            IsVerified: true,
            CoverThumbUrl: cover,
            MonthlyRentVnd: rent,
            LastUpdatedAtUtc: new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc),
            CreatedAtUtc: new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc));

    private static PagedMyListings Page(
        IReadOnlyList<MyListingSummaryDto> items,
        int totalCount,
        IReadOnlyDictionary<ListingStatus, int>? counts = null,
        int pageNumber = 1) =>
        new(items, totalCount, pageNumber, MyListingsPageModel.PageSize, counts ?? Counts());

    private static IReadOnlyDictionary<ListingStatus, int> Counts(
        params (ListingStatus Status, int Count)[] values)
    {
        var counts = new Dictionary<ListingStatus, int>
        {
            [ListingStatus.PendingReview] = 0,
            [ListingStatus.Rejected] = 0,
            [ListingStatus.Available] = 0,
            [ListingStatus.Rented] = 0,
            [ListingStatus.Unpublished] = 0,
            [ListingStatus.Suspended] = 0
        };

        foreach (var (status, count) in values)
        {
            counts[status] = count;
        }

        return counts;
    }
}
