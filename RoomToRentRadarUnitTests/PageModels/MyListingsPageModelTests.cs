using System.Globalization;
using System.Net;
using System.Threading.Tasks;
using NSubstitute;
using NUnit.Framework;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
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
        Assert.That(_sut.StatusChips, Has.Count.EqualTo(5));
        Assert.That(
            _sut.StatusChips.Select(c => c.Status),
            Is.EqualTo(new ListingStatus?[]
            {
                null,
                ListingStatus.Available,
                ListingStatus.Rented,
                ListingStatus.Unpublished,
                ListingStatus.Suspended
            }));
        Assert.That(_sut.StatusChips.Select(c => c.Status), Does.Not.Contain(ListingStatus.PendingReview));
        Assert.That(_sut.StatusChips.Select(c => c.Status), Does.Not.Contain(ListingStatus.Rejected));
        Assert.That(Chip(ListingStatus.Available).Count, Is.EqualTo(2));
        Assert.That(Chip(ListingStatus.Rented).Count, Is.Zero);
        Assert.That(Chip(ListingStatus.Unpublished).Count, Is.Zero);
        Assert.That(Chip(ListingStatus.Suspended).Count, Is.Zero);
        Assert.That(Chip(null).Count, Is.EqualTo(3));
        Assert.That(Chip(null).IsSelected, Is.True);

        var legacy = _sut.Items.Single(item => item.Status == ListingStatus.PendingReview);
        Assert.That(legacy.CanMarkRented, Is.False);
        Assert.That(legacy.CanMarkAvailable, Is.False);
        Assert.That(legacy.CanUnpublish, Is.False);
        Assert.That(legacy.CanRepublish, Is.False);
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
            (ListingStatus.Rented, 1),
            (ListingStatus.Unpublished, 1),
            (ListingStatus.Rejected, 1),
            (ListingStatus.Suspended, 1));
        _listingGateway.ListMyListingsAsync(
                null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(new PagedMyListings(
            [
                Listing("room-a", ListingStatus.Available),
                Listing("room-t", ListingStatus.Rented),
                Listing("room-u", ListingStatus.Unpublished),
                Listing("room-r", ListingStatus.Rejected),
                Listing("room-s", ListingStatus.Suspended)
            ], 5, 1, MyListingsPageModel.PageSize, counts));

        await _sut.AppearAsync();

        Assert.That(_sut.ShowVerificationBanner, Is.True);
        Assert.That(_sut.CanPostListing, Is.False);
        Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
        Assert.That(_sut.Items, Has.Count.EqualTo(5));

        var available = _sut.Items.Single(item => item.Status == ListingStatus.Available);
        Assert.That(available.CanMarkRented, Is.True);
        Assert.That(available.IsMarkRentedEnabled, Is.True);
        Assert.That(available.CanUnpublish, Is.True);
        Assert.That(available.IsUnpublishEnabled, Is.True);

        var rented = _sut.Items.Single(item => item.Status == ListingStatus.Rented);
        Assert.That(rented.CanMarkAvailable, Is.True);
        Assert.That(rented.IsMarkAvailableEnabled, Is.False);
        Assert.That(rented.ShowRequiresVerifiedHint, Is.True);
        Assert.That(rented.CanUnpublish, Is.True);
        Assert.That(rented.IsUnpublishEnabled, Is.True);

        var unpublished = _sut.Items.Single(item => item.Status == ListingStatus.Unpublished);
        Assert.That(unpublished.CanRepublish, Is.True);
        Assert.That(unpublished.IsRepublishEnabled, Is.False);

        var rejected = _sut.Items.Single(item => item.Status == ListingStatus.Rejected);
        Assert.That(rejected.CanMarkRented, Is.False);
        Assert.That(rejected.CanMarkAvailable, Is.False);
        Assert.That(rejected.CanUnpublish, Is.False);
        Assert.That(rejected.CanRepublish, Is.False);
        Assert.That(rejected.IsRepublishEnabled, Is.False);

        var suspended = _sut.Items.Single(item => item.Status == ListingStatus.Suspended);
        Assert.That(suspended.CanMarkRented, Is.False);
        Assert.That(suspended.CanMarkAvailable, Is.False);
        Assert.That(suspended.CanUnpublish, Is.False);
        Assert.That(suspended.CanRepublish, Is.False);
        Assert.That(suspended.IsRepublishEnabled, Is.False);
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
        await _navigation.Received(1).RequireSignInAsync("//" + AppRoutes.MyListings);
        await _listingGateway.DidNotReceiveWithAnyArgs().ListMyListingsAsync();

        await _sut.AppearAsync();

        await _navigation.Received(1).RequireSignInAsync("//" + AppRoutes.MyListings);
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
    public async Task ML06_FilterAvailableThenSuspended_ReplacesItemsAndKeepsAllCount()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);

        var allPage = Page([Listing("room-all", ListingStatus.Available)], 7,
            Counts(
                (ListingStatus.Available, 3),
                (ListingStatus.PendingReview, 1),
                (ListingStatus.Rented, 1),
                (ListingStatus.Rejected, 1),
                (ListingStatus.Suspended, 1)));
        var availablePage = Page(
            [Listing("room-a", ListingStatus.Available)], 3, allPage.CountsByStatus);
        var suspendedPage = Page(
            [Listing("room-s", ListingStatus.Suspended)], 1, allPage.CountsByStatus);

        _listingGateway.ListMyListingsAsync(null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(allPage);
        _listingGateway.ListMyListingsAsync(ListingStatus.Available, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(availablePage);
        _listingGateway.ListMyListingsAsync(ListingStatus.Suspended, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(suspendedPage);

        await _sut.AppearAsync();

        await _sut.SelectStatusCommand.ExecuteAsync(Chip(ListingStatus.Available));

        Assert.That(_sut.SelectedStatus, Is.EqualTo(ListingStatus.Available));
        Assert.That(_sut.Items.Select(item => item.Status), Is.All.EqualTo(ListingStatus.Available));

        await _sut.SelectStatusCommand.ExecuteAsync(Chip(ListingStatus.Suspended));

        Assert.That(_sut.SelectedStatus, Is.EqualTo(ListingStatus.Suspended));
        Assert.That(_sut.Items, Has.Count.EqualTo(1));
        Assert.That(_sut.Items[0].Status, Is.EqualTo(ListingStatus.Suspended));
        Assert.That(_sut.AllCount, Is.EqualTo(7));
        Assert.That(Chip(ListingStatus.Suspended).IsSelected, Is.True);
        Assert.That(Chip(ListingStatus.Available).IsSelected, Is.False);
        Assert.That(Chip(null).IsSelected, Is.False);
        await _listingGateway.Received(1).ListMyListingsAsync(
            ListingStatus.Suspended, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ML07_FilteredEmpty_ShowsFilteredEmptyAndShowAllResetsFilter()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);

        var allPage = Page([Listing("room-all", ListingStatus.Available)], 3,
            Counts((ListingStatus.Available, 3)));
        var suspendedPage = Page([], 0, Counts((ListingStatus.Available, 3)));

        _listingGateway.ListMyListingsAsync(null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(allPage);
        _listingGateway.ListMyListingsAsync(ListingStatus.Suspended, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(suspendedPage);

        await _sut.AppearAsync();
        await _sut.SelectStatusCommand.ExecuteAsync(Chip(ListingStatus.Suspended));

        Assert.That(_sut.State, Is.EqualTo(ViewState.Empty));
        Assert.That(_sut.EmptyTitle, Is.EqualTo(AppResources.GetString("MyListings_EmptyFiltered_Title")));
        Assert.That(_sut.EmptyActionText, Is.EqualTo(AppResources.GetString("MyListings_ShowAll")));
        Assert.That(_sut.EmptyActionCommand, Is.SameAs(_sut.ShowAllCommand));

        await _sut.ShowAllCommand.ExecuteAsync(null);

        Assert.That(_sut.SelectedStatus, Is.Null);
        Assert.That(_sut.Items, Has.Count.EqualTo(1));
        Assert.That(Chip(null).IsSelected, Is.True);
        Assert.That(Chip(ListingStatus.Suspended).IsSelected, Is.False);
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
        var suspendedStarted = new TaskCompletionSource<PagedMyListings>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        _listingGateway.ListMyListingsAsync(
                ListingStatus.Available, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(availableStarted.Task);
        _listingGateway.ListMyListingsAsync(
                ListingStatus.Suspended, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(suspendedStarted.Task);

        await _sut.AppearAsync();

        var availableTask = _sut.SelectStatusCommand.ExecuteAsync(Chip(ListingStatus.Available));
        await _sut.SelectStatusCommand.ExecuteAsync(Chip(ListingStatus.Suspended));

        availableStarted.SetResult(Page([Listing("room-a", ListingStatus.Available)], 5,
            Counts((ListingStatus.Available, 5))));
        suspendedStarted.SetResult(Page([Listing("room-s", ListingStatus.Suspended)], 6,
            Counts((ListingStatus.Suspended, 1), (ListingStatus.Available, 5))));

        await availableTask;

        Assert.That(_sut.SelectedStatus, Is.EqualTo(ListingStatus.Suspended));
        Assert.That(_sut.Items, Has.Count.EqualTo(1));
        Assert.That(_sut.Items[0].Status, Is.EqualTo(ListingStatus.Suspended));
        Assert.That(_sut.AllCount, Is.EqualTo(6));
        Assert.That(Chip(ListingStatus.Suspended).Count, Is.EqualTo(1));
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

        var rejected = _sut.Items.Single(item => item.Status == ListingStatus.Rejected);
        Assert.That(rejected.CanMarkRented, Is.False);
        Assert.That(rejected.CanMarkAvailable, Is.False);
        Assert.That(rejected.CanUnpublish, Is.False);
        Assert.That(rejected.CanRepublish, Is.False);
        Assert.That(rejected.IsRepublishEnabled, Is.False);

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
    public async Task OpenHouseRules_UsesEscapedRoomId_AndSkipsSuspendedListings()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);

        const string activeId = "room/2 b";
        const string suspendedId = "room-suspended";
        _listingGateway.ListMyListingsAsync(null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page(
                [
                    Listing(activeId, ListingStatus.Available),
                    Listing(suspendedId, ListingStatus.Suspended)
                ],
                2,
                Counts((ListingStatus.Available, 1), (ListingStatus.Suspended, 1))));

        await _sut.AppearAsync();
        await _sut.OpenHouseRulesCommand.ExecuteAsync(_sut.Items[0]);
        await _sut.OpenHouseRulesCommand.ExecuteAsync(_sut.Items[1]);
        await _sut.OpenHouseRulesCommand.ExecuteAsync(null);

        await _navigation.Received(1).GoToAsync(
            $"{AppRoutes.HouseRulesEditor}?id={Uri.EscapeDataString(activeId)}");
        await _navigation.DidNotReceive().GoToAsync(
            Arg.Is<string>(route => route.Contains(suspendedId, StringComparison.Ordinal)));
    }

    [Test]
    public async Task OpenHouseRules_WhenCardIsActionBusy_DoesNotNavigate()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);

        _listingGateway.ListMyListingsAsync(null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page([Listing("busy-room", ListingStatus.Available)], 1,
                Counts((ListingStatus.Available, 1))));

        await _sut.AppearAsync();
        _sut.Items[0].IsActionBusy = true;

        await _sut.OpenHouseRulesCommand.ExecuteAsync(_sut.Items[0]);

        await _navigation.DidNotReceive().GoToAsync(Arg.Any<string>());
    }

    [Test]
    public async Task ML26_SignInCommand_WhenGuest_RequiresSignIn()
    {
        _sessionStore.HasValidTokenAsync().Returns(false);

        await _sut.SignInCommand.ExecuteAsync(null);

        await _navigation.Received(1).RequireSignInAsync("//" + AppRoutes.MyListings);
    }

    [Test]
    public async Task ML26_SignInAndRepeatedAppear_UseAbsoluteMyListingsReturnRoute()
    {
        _sessionStore.HasValidTokenAsync().Returns(false);

        await _sut.AppearAsync();
        await _sut.SignInCommand.ExecuteAsync(null);
        await _sut.AppearAsync();

        await _navigation.Received(2).RequireSignInAsync("//" + AppRoutes.MyListings);
        await _navigation.DidNotReceive().RequireSignInAsync(AppRoutes.MyListings);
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

        await _navigation.Received(1).RequireSignInAsync("//" + AppRoutes.MyListings);
    }

    // ----------------------------------------------------------------- 4 self-service transitions (UC-33)

    [TestCase(MyListingTransitionAction.MarkRented, ListingStatus.Available, ListingStatus.Rented)]
    [TestCase(MyListingTransitionAction.MarkAvailable, ListingStatus.Rented, ListingStatus.Available)]
    [TestCase(MyListingTransitionAction.Unpublish, ListingStatus.Available, ListingStatus.Unpublished)]
    [TestCase(MyListingTransitionAction.Republish, ListingStatus.Unpublished, ListingStatus.Available)]
    public async Task ML11_ML15_AllowedTransition_GetsLatestVersionConfirmsSendsOnceAndReloads(
        MyListingTransitionAction action,
        ListingStatus fromStatus,
        ListingStatus toStatus)
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);
        _listingGateway.ListMyListingsAsync(
                null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page([Listing("room-1", fromStatus)], 1, Counts((fromStatus, 1))));

        await _sut.AppearAsync();
        var card = _sut.Items.Single();
        _listingGateway.ClearReceivedCalls();

        MyListingTransitionAction? confirmedAction = null;
        string? confirmationMessage = null;
        _sut.ConfirmTransitionOverride = (value, message) =>
        {
            confirmedAction = value;
            confirmationMessage = message;
            return Task.FromResult(true);
        };
        var alerts = new List<string>();
        _sut.ShowAlertOverride = message =>
        {
            alerts.Add(message);
            return Task.CompletedTask;
        };

        _listingGateway.GetMyListingAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(Detail("room-1", fromStatus, version: 7));
        ConfigureTransition(action, toStatus);

        await ExecuteTransitionAsync(action, card);

        Assert.That(card.IsActionBusy, Is.False);
        Assert.That(confirmedAction, Is.EqualTo(action));
        Assert.That(confirmationMessage,
            Is.EqualTo(AppResources.GetString($"MyListings_Confirm_{action}_Message")));
        Assert.That(alerts, Is.Empty);
        await _listingGateway.Received(1).GetMyListingAsync("room-1", Arg.Any<CancellationToken>());
        await AssertTransitionReceivedAsync(action, "room-1", expectedVersion: 7);
        await _listingGateway.Received(1).ListMyListingsAsync(
            null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ML11_ConfirmationCancelled_ClearsBusyAndNeverTransitions()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);
        _listingGateway.ListMyListingsAsync(
                null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page([Listing("room-1", ListingStatus.Available)], 1,
                Counts((ListingStatus.Available, 1))));

        await _sut.AppearAsync();
        var card = _sut.Items.Single();
        _listingGateway.ClearReceivedCalls();

        _sut.ConfirmTransitionOverride = (_, _) => Task.FromResult(false);
        _sut.ShowAlertOverride = _ => Task.CompletedTask;
        _listingGateway.GetMyListingAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(Detail("room-1", ListingStatus.Available, version: 7));

        await _sut.MarkRentedCommand.ExecuteAsync(card);

        Assert.That(card.IsActionBusy, Is.False);
        await _listingGateway.Received(1).GetMyListingAsync("room-1", Arg.Any<CancellationToken>());
        await _listingGateway.DidNotReceive().MarkListingRentedAsync(
            Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>());
        await _listingGateway.DidNotReceiveWithAnyArgs().ListMyListingsAsync();
    }

    [Test]
    public async Task ML16_SuspendedAndLegacyStatuses_HaveNoTransitionsAndMakeZeroServerCalls()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);
        _listingGateway.ListMyListingsAsync(
                null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page(
            [
                Listing("room-s", ListingStatus.Suspended),
                Listing("room-p", ListingStatus.PendingReview),
                Listing("room-r", ListingStatus.Rejected)
            ], 3, Counts(
                (ListingStatus.Suspended, 1),
                (ListingStatus.PendingReview, 1),
                (ListingStatus.Rejected, 1))));

        await _sut.AppearAsync();
        var cards = _sut.Items.ToArray();
        _listingGateway.ClearReceivedCalls();
        _sut.ConfirmTransitionOverride = (_, _) => Task.FromResult(true);
        _sut.ShowAlertOverride = _ => Task.CompletedTask;

        foreach (var card in cards)
        {
            await _sut.MarkRentedCommand.ExecuteAsync(card);
            await _sut.MarkAvailableCommand.ExecuteAsync(card);
            await _sut.UnpublishCommand.ExecuteAsync(card);
            await _sut.RepublishCommand.ExecuteAsync(card);
            Assert.That(card.IsActionBusy, Is.False);
        }

        await _listingGateway.DidNotReceive().GetMyListingAsync(
            Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _listingGateway.DidNotReceive().MarkListingRentedAsync(
            Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>());
        await _listingGateway.DidNotReceive().MarkListingAvailableAsync(
            Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>());
        await _listingGateway.DidNotReceive().UnpublishListingAsync(
            Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>());
        await _listingGateway.DidNotReceive().RepublishListingAsync(
            Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>());
        await _listingGateway.DidNotReceive().ResubmitListingAsync(
            Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>());
        await _listingGateway.DidNotReceiveWithAnyArgs().ListMyListingsAsync();
    }

    [Test]
    public async Task ML17_UnverifiedLandlord_VerifiedActionsBlockedBeforeAnyServerCallAndLegacyHaveNoActions()
    {
        SetupLandlord(cachedVerified: false, latestVerified: false);
        _listingGateway.ListMyListingsAsync(
                null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page(
            [
                Listing("room-u", ListingStatus.Unpublished),
                Listing("room-t", ListingStatus.Rented),
                Listing("room-r", ListingStatus.Rejected),
                Listing("room-s", ListingStatus.Suspended)
            ], 4, Counts(
                (ListingStatus.Unpublished, 1),
                (ListingStatus.Rented, 1),
                (ListingStatus.Rejected, 1),
                (ListingStatus.Suspended, 1))));

        await _sut.AppearAsync();
        var unpublished = _sut.Items.Single(item => item.Status == ListingStatus.Unpublished);
        var rented = _sut.Items.Single(item => item.Status == ListingStatus.Rented);
        var rejected = _sut.Items.Single(item => item.Status == ListingStatus.Rejected);
        var suspended = _sut.Items.Single(item => item.Status == ListingStatus.Suspended);
        _listingGateway.ClearReceivedCalls();
        _sut.ConfirmTransitionOverride = (_, _) => Task.FromResult(true);
        _sut.ShowAlertOverride = _ => Task.CompletedTask;

        await _sut.RepublishCommand.ExecuteAsync(unpublished);
        await _sut.MarkAvailableCommand.ExecuteAsync(rented);
        foreach (var card in new[] { rejected, suspended })
        {
            await _sut.MarkRentedCommand.ExecuteAsync(card);
            await _sut.MarkAvailableCommand.ExecuteAsync(card);
            await _sut.UnpublishCommand.ExecuteAsync(card);
            await _sut.RepublishCommand.ExecuteAsync(card);
        }

        Assert.That(unpublished.CanRepublish, Is.True);
        Assert.That(unpublished.IsRepublishEnabled, Is.False);
        Assert.That(unpublished.ShowRequiresVerifiedHint, Is.True);
        Assert.That(rented.CanMarkAvailable, Is.True);
        Assert.That(rented.IsMarkAvailableEnabled, Is.False);
        Assert.That(rented.ShowRequiresVerifiedHint, Is.True);
        Assert.That(rejected.CanRepublish, Is.False);
        Assert.That(suspended.CanRepublish, Is.False);
        Assert.That(unpublished.IsActionBusy, Is.False);
        Assert.That(rented.IsActionBusy, Is.False);
        Assert.That(rejected.IsActionBusy, Is.False);
        Assert.That(suspended.IsActionBusy, Is.False);
        await _listingGateway.DidNotReceive().GetMyListingAsync(
            Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _listingGateway.DidNotReceive().MarkListingRentedAsync(
            Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>());
        await _listingGateway.DidNotReceive().MarkListingAvailableAsync(
            Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>());
        await _listingGateway.DidNotReceive().UnpublishListingAsync(
            Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>());
        await _listingGateway.DidNotReceive().RepublishListingAsync(
            Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>());
        await _listingGateway.DidNotReceive().ResubmitListingAsync(
            Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ML19_StaleDetailStatus_ShowsDataChangedAndReloadsWithoutTransition()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);
        _listingGateway.ListMyListingsAsync(
                null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page([Listing("room-1", ListingStatus.Available)], 1,
                Counts((ListingStatus.Available, 1))));

        await _sut.AppearAsync();
        var card = _sut.Items.Single();
        _listingGateway.ClearReceivedCalls();

        var alerts = new List<string>();
        _sut.ShowAlertOverride = message =>
        {
            alerts.Add(message);
            return Task.CompletedTask;
        };
        var confirmed = false;
        _sut.ConfirmTransitionOverride = (_, _) =>
        {
            confirmed = true;
            return Task.FromResult(true);
        };

        // The card was Available when loaded, but the server already reports Rented (version 9).
        _listingGateway.GetMyListingAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(Detail("room-1", ListingStatus.Rented, version: 9));

        await _sut.MarkRentedCommand.ExecuteAsync(card);

        Assert.That(alerts, Is.EqualTo(new[] { AppResources.GetString("Error_ETAG_MISMATCH") }));
        Assert.That(confirmed, Is.False);
        Assert.That(card.IsActionBusy, Is.False);
        await _listingGateway.DidNotReceive().MarkListingRentedAsync(
            Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>());
        await _listingGateway.Received(1).ListMyListingsAsync(
            null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ML19_PreconditionFailed_ShowsMappedAlertReloadsAndNeverRetries()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);
        _listingGateway.ListMyListingsAsync(
                null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page([Listing("room-1", ListingStatus.Available)], 1,
                Counts((ListingStatus.Available, 1))));

        await _sut.AppearAsync();
        var card = _sut.Items.Single();
        _listingGateway.ClearReceivedCalls();

        var alerts = new List<string>();
        _sut.ShowAlertOverride = message =>
        {
            alerts.Add(message);
            return Task.CompletedTask;
        };
        _sut.ConfirmTransitionOverride = (_, _) => Task.FromResult(true);
        _listingGateway.GetMyListingAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(Detail("room-1", ListingStatus.Available, version: 4));
        _listingGateway.MarkListingRentedAsync(
                Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MyListingDetailDto>(
                new ApiException("mismatch", HttpStatusCode.PreconditionFailed, ProblemCodes.EtagMismatch)));

        await _sut.MarkRentedCommand.ExecuteAsync(card);

        Assert.That(alerts, Is.EqualTo(new[] { AppResources.GetString("Error_ETAG_MISMATCH") }));
        Assert.That(card.IsActionBusy, Is.False);
        await _listingGateway.Received(1).MarkListingRentedAsync(
            "room-1", 4, Arg.Any<CancellationToken>());
        await _listingGateway.Received(1).ListMyListingsAsync(
            null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ML20_NetworkErrorDuringTransition_ShowsOfflineKeepsCardsAndDoesNotReload()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);
        _listingGateway.ListMyListingsAsync(
                null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page([Listing("room-1", ListingStatus.Available)], 1,
                Counts((ListingStatus.Available, 1))));

        await _sut.AppearAsync();
        var card = _sut.Items.Single();
        _listingGateway.ClearReceivedCalls();

        var alerts = new List<string>();
        _sut.ShowAlertOverride = message =>
        {
            alerts.Add(message);
            return Task.CompletedTask;
        };
        _sut.ConfirmTransitionOverride = (_, _) => Task.FromResult(true);
        _listingGateway.GetMyListingAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(Detail("room-1", ListingStatus.Available, version: 4));
        _listingGateway.MarkListingRentedAsync(
                Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MyListingDetailDto>(
                new ApiException("offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError)));

        await _sut.MarkRentedCommand.ExecuteAsync(card);

        Assert.That(alerts, Is.EqualTo(new[] { AppResources.GetString("Error_NETWORK_ERROR") }));
        Assert.That(card.IsActionBusy, Is.False);
        Assert.That(_sut.Items, Has.Count.EqualTo(1));
        await _listingGateway.Received(1).MarkListingRentedAsync(
            "room-1", 4, Arg.Any<CancellationToken>());
        await _listingGateway.DidNotReceiveWithAnyArgs().ListMyListingsAsync();
    }

    [Test]
    public async Task ML21_DoubleTapWhileFirstTransitionInFlight_SendsSingleRequest()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);
        _listingGateway.ListMyListingsAsync(
                null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page([Listing("room-1", ListingStatus.Available)], 1,
                Counts((ListingStatus.Available, 1))));

        await _sut.AppearAsync();
        var card = _sut.Items.Single();
        _listingGateway.ClearReceivedCalls();

        var detailSource = new TaskCompletionSource<MyListingDetailDto>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _listingGateway.GetMyListingAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(detailSource.Task);
        _listingGateway.MarkListingRentedAsync(
                Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Detail("room-1", ListingStatus.Rented, version: 5));
        _sut.ConfirmTransitionOverride = (_, _) => Task.FromResult(true);
        _sut.ShowAlertOverride = _ => Task.CompletedTask;

        var first = _sut.MarkRentedCommand.ExecuteAsync(card);
        var second = _sut.MarkRentedCommand.ExecuteAsync(card);

        detailSource.SetResult(Detail("room-1", ListingStatus.Available, version: 4));
        await Task.WhenAll(first, second);

        Assert.That(card.IsActionBusy, Is.False);
        await _listingGateway.Received(1).GetMyListingAsync("room-1", Arg.Any<CancellationToken>());
        await _listingGateway.Received(1).MarkListingRentedAsync(
            "room-1", 4, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ML27_NotFoundDuringTransition_ShowsRoomNotFoundAndReloads()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);
        _listingGateway.ListMyListingsAsync(
                null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page([Listing("room-1", ListingStatus.Available)], 1,
                Counts((ListingStatus.Available, 1))));

        await _sut.AppearAsync();
        var card = _sut.Items.Single();
        _listingGateway.ClearReceivedCalls();

        var alerts = new List<string>();
        _sut.ShowAlertOverride = message =>
        {
            alerts.Add(message);
            return Task.CompletedTask;
        };
        _sut.ConfirmTransitionOverride = (_, _) => Task.FromResult(true);
        _listingGateway.GetMyListingAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(Detail("room-1", ListingStatus.Available, version: 4));
        _listingGateway.MarkListingRentedAsync(
                Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MyListingDetailDto>(
                new ApiException("missing", HttpStatusCode.NotFound, ProblemCodes.RoomNotFound)));

        await _sut.MarkRentedCommand.ExecuteAsync(card);

        Assert.That(alerts, Is.EqualTo(new[] { AppResources.GetString("Error_ROOM_NOT_FOUND") }));
        Assert.That(card.IsActionBusy, Is.False);
        await _listingGateway.Received(1).ListMyListingsAsync(
            null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task LandlordNotApproved_RefreshesOnceFallsBackToUnverifiedBannerAndAlerts()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);
        _listingGateway.ListMyListingsAsync(
                null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page([Listing("room-1", ListingStatus.Available)], 1,
                Counts((ListingStatus.Available, 1))));

        await _sut.AppearAsync();
        var card = _sut.Items.Single();
        _listingGateway.ClearReceivedCalls();

        var unverified = Profile("Landlord", isVerified: false);
        var tokens = new AuthTokensDto(
            "new-access", "new-refresh",
            DateTime.UtcNow.AddHours(1), DateTime.UtcNow.AddDays(7), unverified);
        _sessionStore.GetRefreshTokenAsync().Returns("refresh-token");
        _authGateway.RefreshTokenAsync(
                Arg.Any<RefreshTokenRequest>(), Arg.Any<CancellationToken>())
            .Returns(tokens);
        _sessionStore.SaveSessionAsync(tokens, Arg.Any<CancellationToken>()).Returns(true);

        var alerts = new List<string>();
        _sut.ShowAlertOverride = message =>
        {
            alerts.Add(message);
            return Task.CompletedTask;
        };
        _sut.ConfirmTransitionOverride = (_, _) => Task.FromResult(true);
        _listingGateway.GetMyListingAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(Detail("room-1", ListingStatus.Available, version: 4));
        _listingGateway.MarkListingRentedAsync(
                Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MyListingDetailDto>(
                new ApiException("pending", HttpStatusCode.Forbidden, ProblemCodes.LandlordNotApproved)));

        await _sut.MarkRentedCommand.ExecuteAsync(card);

        Assert.That(alerts, Is.EqualTo(new[] { AppResources.GetString("Error_LANDLORD_NOT_APPROVED") }));
        Assert.That(_sut.IsLandlordVerified, Is.False);
        Assert.That(_sut.ShowVerificationBanner, Is.True);
        Assert.That(card.IsActionBusy, Is.False);
        await _authGateway.Received(1).RefreshTokenAsync(
            Arg.Any<RefreshTokenRequest>(), Arg.Any<CancellationToken>());
        await _sessionStore.Received(1).SaveSessionAsync(tokens, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task MarkAvailable_LandlordNotApproved_RefreshesOnceLocksActionAndAlerts()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);
        _listingGateway.ListMyListingsAsync(
                null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page([Listing("room-r", ListingStatus.Rented)], 1,
                Counts((ListingStatus.Rented, 1))));

        await _sut.AppearAsync();
        var card = _sut.Items.Single();
        Assert.That(card.IsMarkAvailableEnabled, Is.True);
        _listingGateway.ClearReceivedCalls();

        var unverified = Profile("Landlord", isVerified: false);
        var tokens = new AuthTokensDto(
            "new-access", "new-refresh",
            DateTime.UtcNow.AddHours(1), DateTime.UtcNow.AddDays(7), unverified);
        _sessionStore.GetRefreshTokenAsync().Returns("refresh-token");
        _authGateway.RefreshTokenAsync(
                Arg.Any<RefreshTokenRequest>(), Arg.Any<CancellationToken>())
            .Returns(tokens);
        _sessionStore.SaveSessionAsync(tokens, Arg.Any<CancellationToken>()).Returns(true);

        var alerts = new List<string>();
        _sut.ShowAlertOverride = message =>
        {
            alerts.Add(message);
            return Task.CompletedTask;
        };
        _sut.ConfirmTransitionOverride = (_, _) => Task.FromResult(true);
        _listingGateway.GetMyListingAsync("room-r", Arg.Any<CancellationToken>())
            .Returns(Detail("room-r", ListingStatus.Rented, version: 3));
        _listingGateway.MarkListingAvailableAsync(
                Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MyListingDetailDto>(
                new ApiException("pending", HttpStatusCode.Forbidden, ProblemCodes.LandlordNotApproved)));

        await _sut.MarkAvailableCommand.ExecuteAsync(card);

        Assert.That(alerts, Is.EqualTo(new[] { AppResources.GetString("Error_LANDLORD_NOT_APPROVED") }));
        Assert.That(_sut.IsLandlordVerified, Is.False);
        Assert.That(card.IsLandlordVerified, Is.False);
        Assert.That(card.IsMarkAvailableEnabled, Is.False);
        Assert.That(card.ShowRequiresVerifiedHint, Is.True);
        Assert.That(card.IsActionBusy, Is.False);
        await _authGateway.Received(1).RefreshTokenAsync(
            Arg.Any<RefreshTokenRequest>(), Arg.Any<CancellationToken>());
        await _listingGateway.DidNotReceiveWithAnyArgs().ListMyListingsAsync();
    }

    [Test]
    public async Task ML28_TransitionUnderRentedFilter_ReloadsTheSameFilter()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);
        _listingGateway.ListMyListingsAsync(
                null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page([Listing("room-a", ListingStatus.Available)], 1,
                Counts((ListingStatus.Available, 1))));
        _listingGateway.ListMyListingsAsync(
                ListingStatus.Rented, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page([Listing("room-r", ListingStatus.Rented)], 1,
                Counts((ListingStatus.Rented, 1))));

        await _sut.AppearAsync();
        await _sut.SelectStatusCommand.ExecuteAsync(Chip(ListingStatus.Rented));
        var card = _sut.Items.Single();
        _listingGateway.ClearReceivedCalls();

        _sut.ConfirmTransitionOverride = (_, _) => Task.FromResult(true);
        _sut.ShowAlertOverride = _ => Task.CompletedTask;
        _listingGateway.GetMyListingAsync("room-r", Arg.Any<CancellationToken>())
            .Returns(Detail("room-r", ListingStatus.Rented, version: 3));
        _listingGateway.MarkListingAvailableAsync(
                Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Detail("room-r", ListingStatus.Available, version: 4));

        await _sut.MarkAvailableCommand.ExecuteAsync(card);

        Assert.That(_sut.SelectedStatus, Is.EqualTo(ListingStatus.Rented));
        Assert.That(card.IsActionBusy, Is.False);
        await _listingGateway.Received(1).ListMyListingsAsync(
            ListingStatus.Rented, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ML29_ConflictInvalidStateTransition_ShowsMappedAlertReloadsOnceAndNeverRetries()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);
        _listingGateway.ListMyListingsAsync(
                null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page([Listing("room-1", ListingStatus.Available)], 1,
                Counts((ListingStatus.Available, 1))));

        await _sut.AppearAsync();
        var card = _sut.Items.Single();
        _listingGateway.ClearReceivedCalls();

        var alerts = new List<string>();
        _sut.ShowAlertOverride = message =>
        {
            alerts.Add(message);
            return Task.CompletedTask;
        };
        _sut.ConfirmTransitionOverride = (_, _) => Task.FromResult(true);
        _listingGateway.GetMyListingAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(Detail("room-1", ListingStatus.Available, version: 4));
        _listingGateway.MarkListingRentedAsync(
                Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MyListingDetailDto>(
                new ApiException("conflict", HttpStatusCode.Conflict, ProblemCodes.InvalidStateTransition)));

        await _sut.MarkRentedCommand.ExecuteAsync(card);

        Assert.That(alerts, Is.EqualTo(new[] { AppResources.GetString("Error_INVALID_STATE_TRANSITION") }));
        Assert.That(card.IsActionBusy, Is.False);
        await _listingGateway.Received(1).MarkListingRentedAsync(
            "room-1", 4, Arg.Any<CancellationToken>());
        await _listingGateway.Received(1).ListMyListingsAsync(
            null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ML30_PreconditionRequired_ShowsEtagMismatchAndReloadsOnceWithoutRetry()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);
        _listingGateway.ListMyListingsAsync(
                null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page([Listing("room-1", ListingStatus.Available)], 1,
                Counts((ListingStatus.Available, 1))));

        await _sut.AppearAsync();
        var card = _sut.Items.Single();
        _listingGateway.ClearReceivedCalls();

        var alerts = new List<string>();
        _sut.ShowAlertOverride = message =>
        {
            alerts.Add(message);
            return Task.CompletedTask;
        };
        _sut.ConfirmTransitionOverride = (_, _) => Task.FromResult(true);
        _listingGateway.GetMyListingAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(Detail("room-1", ListingStatus.Available, version: 4));
        _listingGateway.MarkListingRentedAsync(
                Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MyListingDetailDto>(
                new ApiException("missing precondition", HttpStatusCode.PreconditionRequired, ProblemCodes.IfMatchRequired)));

        await _sut.MarkRentedCommand.ExecuteAsync(card);

        Assert.That(alerts, Is.EqualTo(new[] { AppResources.GetString("Error_ETAG_MISMATCH") }));
        Assert.That(card.IsActionBusy, Is.False);
        await _listingGateway.Received(1).MarkListingRentedAsync(
            "room-1", 4, Arg.Any<CancellationToken>());
        await _listingGateway.Received(1).ListMyListingsAsync(
            null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ML31_RefreshNetworkFailureAfterContent_ShowsOfflineAndKeepsItems()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);
        _listingGateway.ListMyListingsAsync(
                null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(
                Task.FromResult(Page([Listing("room-1", ListingStatus.Available)], 1, Counts((ListingStatus.Available, 1)))),
                Task.FromException<PagedMyListings>(
                    new ApiException("offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError)));

        await _sut.AppearAsync();
        var existing = _sut.Items.Single();

        Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
        Assert.That(_sut.HasContent, Is.True);

        await _sut.RefreshCommand.ExecuteAsync(null);

        Assert.That(_sut.State, Is.EqualTo(ViewState.Offline));
        Assert.That(_sut.HasContent, Is.True);
        Assert.That(_sut.Items, Has.Count.EqualTo(1));
        Assert.That(_sut.Items[0], Is.SameAs(existing));
    }

    [Test]
    public async Task ML32_TransitionUnderRentedFilter_ReloadedEmptyPageClearsItemsAndCounts()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);
        _listingGateway.ListMyListingsAsync(
                null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page([Listing("room-a", ListingStatus.Available)], 1,
                Counts((ListingStatus.Available, 1))));
        _listingGateway.ListMyListingsAsync(
                ListingStatus.Rented, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(
                Task.FromResult(Page([Listing("room-r", ListingStatus.Rented)], 1, Counts((ListingStatus.Rented, 1)))),
                Task.FromResult(Page([], 0, Counts())));

        await _sut.AppearAsync();
        await _sut.SelectStatusCommand.ExecuteAsync(Chip(ListingStatus.Rented));
        var card = _sut.Items.Single();
        _listingGateway.ClearReceivedCalls();

        _sut.ConfirmTransitionOverride = (_, _) => Task.FromResult(true);
        _sut.ShowAlertOverride = _ => Task.CompletedTask;
        _listingGateway.GetMyListingAsync("room-r", Arg.Any<CancellationToken>())
            .Returns(Detail("room-r", ListingStatus.Rented, version: 3));
        _listingGateway.MarkListingAvailableAsync(
                Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Detail("room-r", ListingStatus.Available, version: 4));

        await _sut.MarkAvailableCommand.ExecuteAsync(card);

        Assert.That(_sut.SelectedStatus, Is.EqualTo(ListingStatus.Rented));
        Assert.That(_sut.Items, Is.Empty);
        Assert.That(_sut.State, Is.EqualTo(ViewState.Empty));
        Assert.That(Chip(ListingStatus.Rented).Count, Is.Zero);
        Assert.That(_sut.AllCount, Is.Zero);
        await _listingGateway.Received(1).ListMyListingsAsync(
            ListingStatus.Rented, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Transition401_RequiresSignInAbsoluteOnceAndDoesNotSendMutation()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);
        _listingGateway.ListMyListingsAsync(
                null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page([Listing("room-1", ListingStatus.Available)], 1,
                Counts((ListingStatus.Available, 1))));

        await _sut.AppearAsync();
        var card = _sut.Items.Single();
        _listingGateway.ClearReceivedCalls();

        var confirmed = false;
        _sut.ConfirmTransitionOverride = (_, _) =>
        {
            confirmed = true;
            return Task.FromResult(true);
        };
        _sut.ShowAlertOverride = _ => Task.CompletedTask;
        _listingGateway.GetMyListingAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MyListingDetailDto>(
                new ApiException("unauthorized", HttpStatusCode.Unauthorized, "UNAUTHORIZED")));

        await _sut.MarkRentedCommand.ExecuteAsync(card);

        Assert.That(confirmed, Is.False);
        Assert.That(card.IsActionBusy, Is.False);
        await _navigation.Received(1).RequireSignInAsync("//" + AppRoutes.MyListings);
        await _listingGateway.DidNotReceive().MarkListingRentedAsync(
            Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>());
        await _listingGateway.DidNotReceiveWithAnyArgs().ListMyListingsAsync();
    }

    [Test]
    public async Task Transition403ForbiddenRole_EntersForbiddenStateAndSendsNoMutation()
    {
        SetupLandlord(cachedVerified: true, latestVerified: true);
        _listingGateway.ListMyListingsAsync(
                null, 1, MyListingsPageModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Page([Listing("room-1", ListingStatus.Available)], 1,
                Counts((ListingStatus.Available, 1))));

        await _sut.AppearAsync();
        var card = _sut.Items.Single();
        _listingGateway.ClearReceivedCalls();

        _sut.ConfirmTransitionOverride = (_, _) => Task.FromResult(true);
        _sut.ShowAlertOverride = _ => Task.CompletedTask;
        _listingGateway.GetMyListingAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(Detail("room-1", ListingStatus.Available, version: 4));
        _listingGateway.MarkListingRentedAsync(
                Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MyListingDetailDto>(
                new ApiException("forbidden", HttpStatusCode.Forbidden, ProblemCodes.ForbiddenRole)));

        await _sut.MarkRentedCommand.ExecuteAsync(card);

        Assert.That(_sut.ProfileState, Is.EqualTo(LandlordProfileState.ForbiddenRole));
        Assert.That(_sut.IsForbiddenRole, Is.True);
        Assert.That(_sut.Items, Is.Empty);
        Assert.That(card.IsActionBusy, Is.False);
        await _listingGateway.Received(1).MarkListingRentedAsync(
            "room-1", 4, Arg.Any<CancellationToken>());
        await _listingGateway.DidNotReceiveWithAnyArgs().ListMyListingsAsync();
    }

    private Task ExecuteTransitionAsync(MyListingTransitionAction action, MyListingCardItem card) => action switch
    {
        MyListingTransitionAction.MarkRented => _sut.MarkRentedCommand.ExecuteAsync(card),
        MyListingTransitionAction.MarkAvailable => _sut.MarkAvailableCommand.ExecuteAsync(card),
        MyListingTransitionAction.Unpublish => _sut.UnpublishCommand.ExecuteAsync(card),
        MyListingTransitionAction.Republish => _sut.RepublishCommand.ExecuteAsync(card),
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, null)
    };

    private void ConfigureTransition(MyListingTransitionAction action, ListingStatus toStatus)
    {
        var detail = Detail("room-1", toStatus, version: 8);
        switch (action)
        {
            case MyListingTransitionAction.MarkRented:
                _listingGateway.MarkListingRentedAsync(
                    Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(detail);
                break;
            case MyListingTransitionAction.MarkAvailable:
                _listingGateway.MarkListingAvailableAsync(
                    Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(detail);
                break;
            case MyListingTransitionAction.Unpublish:
                _listingGateway.UnpublishListingAsync(
                    Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(detail);
                break;
            case MyListingTransitionAction.Republish:
                _listingGateway.RepublishListingAsync(
                    Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(detail);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action), action, null);
        }
    }

    private async Task AssertTransitionReceivedAsync(
        MyListingTransitionAction action,
        string roomId,
        long expectedVersion)
    {
        switch (action)
        {
            case MyListingTransitionAction.MarkRented:
                await _listingGateway.Received(1).MarkListingRentedAsync(
                    roomId, expectedVersion, Arg.Any<CancellationToken>());
                break;
            case MyListingTransitionAction.MarkAvailable:
                await _listingGateway.Received(1).MarkListingAvailableAsync(
                    roomId, expectedVersion, Arg.Any<CancellationToken>());
                break;
            case MyListingTransitionAction.Unpublish:
                await _listingGateway.Received(1).UnpublishListingAsync(
                    roomId, expectedVersion, Arg.Any<CancellationToken>());
                break;
            case MyListingTransitionAction.Republish:
                await _listingGateway.Received(1).RepublishListingAsync(
                    roomId, expectedVersion, Arg.Any<CancellationToken>());
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action), action, null);
        }
    }

    private static MyListingDetailDto Detail(
        string id,
        ListingStatus status,
        long version,
        string? statusReason = null) =>
        new(
            Id: id,
            Status: status,
            StatusReason: statusReason,
            NeedsReReview: false,
            IsVerified: true,
            IsSafetyVerified: false,
            Version: version,
            Listing: SampleListing(id),
            Photos: [],
            HouseRules: null,
            PublishedAtUtc: null,
            LastUpdatedAtUtc: new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc),
            CreatedAtUtc: new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc));

    private static UpsertListingRequest SampleListing(string id) =>
        new(
            Title: $"Room {id}",
            Description: null,
            RoomType: RoomType.BoardingRoom,
            MonthlyRentVnd: 2_500_000,
            DepositVnd: 2_500_000,
            AreaM2: 20,
            MaxOccupants: 2,
            Furnishing: Furnishing.Basic,
            AvailableFrom: null,
            Address: new AddressDto("Line", "Ward"),
            Location: new GeoPointDto(21.5851, 105.8066),
            Utilities: null,
            Amenities: null,
            SafetyFeatures: null,
            PhotoIds: [],
            HouseRules: null);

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
