using System.Globalization;
using System.Net;
using Fonts;
using NSubstitute.ExceptionExtensions;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Favourites;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.SavedSearches;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Favourites.Core;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Search.Core;
using ViewState = RoomToRentRadar.PageModels.Base.ViewState;

namespace RoomToRentRadarUnitTests.PageModels;

[TestFixture]
public class SavedPageModelTests
{
    private IAppSession _appSession = null!;
    private INavigationService _navigation = null!;
    private IFavouriteGateway _gateway = null!;
    private IFavouriteFeedbackService _feedback = null!;
    private ICampusSelectionService _campusSelection = null!;
    private ImmediateOrManualDelayProvider _delayProvider = null!;
    private FavouriteCoordinator _coordinator = null!;
    private SavedPageModel _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _appSession = Substitute.For<IAppSession>();
        _appSession.CurrentRole.Returns("Student");
        _navigation = Substitute.For<INavigationService>();
        _gateway = Substitute.For<IFavouriteGateway>();
        _feedback = Substitute.For<IFavouriteFeedbackService>();
        _campusSelection = Substitute.For<ICampusSelectionService>();
        _campusSelection.SelectedCampusId.Returns("ICTU");
        _delayProvider = new ImmediateOrManualDelayProvider();
        _coordinator = new FavouriteCoordinator(_gateway, _appSession, _delayProvider, _feedback);
        _sut = new SavedPageModel(_appSession, _navigation, _gateway, _coordinator, _campusSelection);

        AppResources.Culture = CultureInfo.GetCultureInfo("en-US");
    }

    [TearDown]
    public void TearDown()
    {
        _coordinator.Dispose();
        AppResources.Culture = CultureInfo.GetCultureInfo("en-US");
    }

    [Test]
    public async Task Refresh_WhenGuest_ShowsPromptAndDoesNotCallGateway()
    {
        _appSession.CurrentRole.Returns((string?)null);

        _sut.Refresh();
        await Task.Yield();

        Assert.That(_sut.IsGuest, Is.True);
        Assert.That(_sut.IsPromptVisible, Is.True);
        await _gateway.DidNotReceiveWithAnyArgs().ListMyFavouritesAsync();
    }

    [Test]
    public async Task RefreshListCommand_LoadsFavouritesWithCurrentPriceAndAvailability()
    {
        _gateway.ListMyFavouritesAsync("ICTU", 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<FavouriteDto>(
            [
                CreateFavourite("room-1", 2_500_000, ListingStatus.Available),
                CreateFavourite("room-2", 1_800_000, ListingStatus.Rented)
            ], 2, 1, 20));

        await _sut.RefreshListCommand.ExecuteAsync(null);

        Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
        Assert.That(_sut.Favourites, Has.Count.EqualTo(2));
        Assert.That(_sut.Favourites[0].Card.PriceText, Is.EqualTo("2.5M/mo"));
        Assert.That(_sut.Favourites[0].IsAvailable, Is.True);
        Assert.That(_sut.Favourites[0].CardOpacity, Is.EqualTo(1.0));
        Assert.That(_sut.Favourites[1].IsUnavailable, Is.True);
        Assert.That(_sut.Favourites[1].AvailabilityBadgeText, Is.EqualTo("Rented"));
        Assert.That(_sut.Favourites[1].CardOpacity, Is.EqualTo(0.6));
    }

    [Test]
    public async Task RemoveFavouriteCommand_RemovesLastItemToEmpty_ThenUndoRestoresContent()
    {
        _gateway.ListMyFavouritesAsync("ICTU", 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<FavouriteDto>(
            [
                CreateFavourite("room-1", 2_500_000, ListingStatus.Available)
            ], 1, 1, 20));

        await _sut.RefreshListCommand.ExecuteAsync(null);
        await _sut.RemoveFavouriteCommand.ExecuteAsync("room-1");

        Assert.That(_sut.Favourites, Is.Empty);
        Assert.That(_sut.State, Is.EqualTo(ViewState.Empty));

        await _coordinator.UndoPendingRemovalAsync("room-1");

        Assert.That(_sut.Favourites, Has.Count.EqualTo(1));
        Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
        await _gateway.DidNotReceive().RemoveFavouriteAsync("room-1", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task LoadMoreCommand_AppendsSecondPage()
    {
        _gateway.ListMyFavouritesAsync("ICTU", 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<FavouriteDto>(
            [
                CreateFavourite("room-1", 2_500_000, ListingStatus.Available)
            ], 2, 1, 20));
        _gateway.ListMyFavouritesAsync("ICTU", 2, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<FavouriteDto>(
            [
                CreateFavourite("room-2", 3_000_000, ListingStatus.Available)
            ], 2, 2, 20));

        await _sut.RefreshListCommand.ExecuteAsync(null);
        await _sut.LoadMoreCommand.ExecuteAsync(null);

        Assert.That(_sut.Favourites, Has.Count.EqualTo(2));
        Assert.That(_sut.Favourites[1].Card.Id, Is.EqualTo("room-2"));
    }

    [Test]
    public async Task RefreshListCommand_WhenNetworkFailsAfterContent_SetsOfflineState()
    {
        _gateway.ListMyFavouritesAsync("ICTU", 1, 20, Arg.Any<CancellationToken>())
            .Returns(
                _ => Task.FromResult(new PagedResult<FavouriteDto>([CreateFavourite("room-1", 2_500_000, ListingStatus.Available)], 1, 1, 20)),
                _ => Task.FromException<PagedResult<FavouriteDto>>(new ApiException("Offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError)));

        await _sut.RefreshListCommand.ExecuteAsync(null);
        await _sut.RefreshListCommand.ExecuteAsync(null);

        Assert.That(_sut.State, Is.EqualTo(ViewState.Offline));
        Assert.That(_sut.HasContent, Is.True);
    }

    [Test]
    public async Task LanguageChange_UpdatesLocalizedTextsAndCards()
    {
        _gateway.ListMyFavouritesAsync("ICTU", 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<FavouriteDto>(
            [
                CreateFavourite("room-1", 2_500_000, ListingStatus.Unpublished)
            ], 1, 1, 20));

        await _sut.RefreshListCommand.ExecuteAsync(null);
        LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("vi-VN"));

        Assert.That(_sut.RoomsTabText, Is.EqualTo("Phòng đã lưu"));
        Assert.That(_sut.Favourites[0].AvailabilityBadgeText, Is.EqualTo("Đã ẩn tin"));
    }

    [Test]
    public async Task RefreshListCommand_WhenFirstLoadFails_SetsErrorState()
    {
        _gateway.ListMyFavouritesAsync("ICTU", 1, 20, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PagedResult<FavouriteDto>>(
                new ApiException("Server error", HttpStatusCode.InternalServerError)));

        await _sut.RefreshListCommand.ExecuteAsync(null);

        Assert.That(_sut.State, Is.EqualTo(ViewState.Error));
        Assert.That(_sut.HasContent, Is.False);
    }

    [Test]
    public async Task LoadMoreCommand_WhenNextPageFails_SetsIsLoadMoreFailedAndRetryRecovers()
    {
        _gateway.ListMyFavouritesAsync("ICTU", 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<FavouriteDto>(
            [
                CreateFavourite("room-1", 2_500_000, ListingStatus.Available)
            ], 2, 1, 20));
        _gateway.ListMyFavouritesAsync("ICTU", 2, 20, Arg.Any<CancellationToken>())
            .Returns(
                _ => Task.FromException<PagedResult<FavouriteDto>>(new ApiException("Offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError)),
                _ => Task.FromResult(new PagedResult<FavouriteDto>([CreateFavourite("room-2", 3_000_000, ListingStatus.Available)], 2, 2, 20)));

        await _sut.RefreshListCommand.ExecuteAsync(null);
        await _sut.LoadMoreCommand.ExecuteAsync(null);

        Assert.That(_sut.IsLoadMoreFailed, Is.True);
        Assert.That(_sut.Favourites, Has.Count.EqualTo(1));

        await _sut.RetryLoadMoreCommand.ExecuteAsync(null);

        Assert.That(_sut.IsLoadMoreFailed, Is.False);
        Assert.That(_sut.Favourites, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task FlushPendingRemovalsAsync_ForwardsFlushToCoordinator()
    {
        _gateway.ListMyFavouritesAsync("ICTU", 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<FavouriteDto>(
            [
                CreateFavourite("room-1", 2_500_000, ListingStatus.Available)
            ], 1, 1, 20));

        await _sut.RefreshListCommand.ExecuteAsync(null);
        await _sut.RemoveFavouriteCommand.ExecuteAsync("room-1");
        await _sut.FlushPendingRemovalsAsync();

        await _feedback.Received(1).DismissUndoAsync(Arg.Any<CancellationToken>());
        await _gateway.Received(1).RemoveFavouriteAsync("room-1", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task OnCoordinatorFavouriteChanged_WhenRemovedFromAnotherScreenAndUndone_RestoresItemAndContentState()
    {
        _gateway.ListMyFavouritesAsync("ICTU", 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<FavouriteDto>(
            [
                CreateFavourite("room-1", 2_500_000, ListingStatus.Available)
            ], 1, 1, 20));

        await _sut.RefreshListCommand.ExecuteAsync(null);
        await _coordinator.RemoveWithUndoAsync("room-1", "Room room-1");

        Assert.That(_sut.Favourites, Is.Empty);
        Assert.That(_sut.State, Is.EqualTo(ViewState.Empty));

        await _coordinator.UndoPendingRemovalAsync("room-1");

        Assert.That(_sut.Favourites, Has.Count.EqualTo(1));
        Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
    }

    [Test]
    public void RetryText_UsesValidStateRetryKeyInEnglishAndVietnamese()
    {
        Assert.That(_sut.RetryText, Is.EqualTo(AppResources.GetString("State_Retry")));
        Assert.That(_sut.RetryText, Does.Not.StartWith("["));

        LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("vi-VN"));

        Assert.That(_sut.RetryText, Is.EqualTo(AppResources.GetString("State_Retry")));
        Assert.That(_sut.RetryText, Does.Not.StartWith("["));
    }

    [Test]
    public async Task RemoveFavouriteCommand_WhenConsecutiveRemovalFlushFails_RestoresPreviousItemToList()
    {
        _gateway.ListMyFavouritesAsync("ICTU", 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<FavouriteDto>(
            [
                CreateFavourite("room-1", 2_500_000, ListingStatus.Available),
                CreateFavourite("room-2", 3_000_000, ListingStatus.Available)
            ], 2, 1, 20));
        _gateway.RemoveFavouriteAsync("room-1", Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("Network error"));

        await _sut.RefreshListCommand.ExecuteAsync(null);
        await _sut.RemoveFavouriteCommand.ExecuteAsync("room-1");
        await _sut.RemoveFavouriteCommand.ExecuteAsync("room-2");

        Assert.That(_sut.Favourites.Select(f => f.Card.Id), Is.EqualTo(new[] { "room-1" }));
        Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
    }

    [Test] // T23: cache + slow network
    public async Task InitializeAsync_WhenCacheExistsAndNetworkSlow_ShowsCacheImmediatelyThenReplacesFromNetwork()
    {
        var cacheReader = Substitute.For<ICachedFavouritesReader>();
        cacheReader.PeekFavouritesAsync("ICTU", Arg.Any<CancellationToken>())
            .Returns(new CacheEntry<IReadOnlyList<FavouriteDto>>(
                [CreateFavourite("room-cached", 2_000_000, ListingStatus.Available)],
                null,
                DateTimeOffset.UtcNow));

        var serverGate = new TaskCompletionSource<PagedResult<FavouriteDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _gateway.ListMyFavouritesAsync("ICTU", 1, 20, Arg.Any<CancellationToken>()).Returns(serverGate.Task);

        var sut = new SavedPageModel(
            _appSession,
            _navigation,
            _gateway,
            _coordinator,
            _campusSelection,
            cachedFavouritesReader: cacheReader);

        var initTask = sut.InitializeAsync();
        await Task.Yield();

        Assert.Multiple(() =>
        {
            Assert.That(sut.State, Is.EqualTo(ViewState.Content));
            Assert.That(sut.IsLoading, Is.False);
            Assert.That(sut.IsRefreshing, Is.False);
            Assert.That(sut.Favourites.Select(f => f.Card.Id), Is.EqualTo(new[] { "room-cached" }));
        });

        serverGate.SetResult(new PagedResult<FavouriteDto>(
            [CreateFavourite("room-server", 2_500_000, ListingStatus.Available)],
            1, 1, 20));
        await initTask;

        Assert.Multiple(() =>
        {
            Assert.That(sut.State, Is.EqualTo(ViewState.Content));
            Assert.That(sut.Favourites.Select(f => f.Card.Id), Is.EqualTo(new[] { "room-server" }));
        });
    }

    [Test] // T23: cache + offline & no load more
    public async Task InitializeAsync_WhenCacheExistsAndOffline_ShowsOfflineBannerAndSkipsLoadMore()
    {
        var cacheReader = Substitute.For<ICachedFavouritesReader>();
        cacheReader.PeekFavouritesAsync("ICTU", Arg.Any<CancellationToken>())
            .Returns(new CacheEntry<IReadOnlyList<FavouriteDto>>(
                [CreateFavourite("room-1", 2_500_000, ListingStatus.Available)],
                null,
                DateTimeOffset.UtcNow));
        _gateway.ListMyFavouritesAsync("ICTU", 1, 20, Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("Offline", 0, ApiErrorCodes.NetworkError));

        var sut = new SavedPageModel(
            _appSession,
            _navigation,
            _gateway,
            _coordinator,
            _campusSelection,
            cachedFavouritesReader: cacheReader);

        await sut.InitializeAsync();
        await sut.LoadMoreCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(sut.State, Is.EqualTo(ViewState.Offline));
            Assert.That(sut.HasContent, Is.True);
            Assert.That(sut.Favourites.Select(f => f.Card.Id), Is.EqualTo(new[] { "room-1" }));
            Assert.That(_coordinator.IsFavourite("room-1"), Is.True);
        });
        await _gateway.DidNotReceive().ListMyFavouritesAsync("ICTU", 2, 20, Arg.Any<CancellationToken>());
    }

    [Test] // Review R3-L1: unsave while showing the offline cache keeps the banner
    public async Task RemoveFavouriteCommand_WhileOfflineCacheShown_KeepsOfflineState()
    {
        var sut = await CreateOfflineSutAsync(["room-1", "room-2"]);

        await sut.RemoveFavouriteCommand.ExecuteAsync("room-1");

        Assert.Multiple(() =>
        {
            Assert.That(sut.State, Is.EqualTo(ViewState.Offline));
            Assert.That(sut.HasContent, Is.True);
            Assert.That(sut.Favourites.Select(f => f.Card.Id), Is.EqualTo(new[] { "room-2" }));
        });
    }

    [Test] // Review R3-L1: removing the last cached item offline must not drop the banner either
    public async Task RemoveFavouriteCommand_WhenLastCachedItemRemovedOffline_KeepsOfflineStateWithoutContent()
    {
        var sut = await CreateOfflineSutAsync(["room-1"]);

        await sut.RemoveFavouriteCommand.ExecuteAsync("room-1");

        Assert.Multiple(() =>
        {
            Assert.That(sut.State, Is.EqualTo(ViewState.Offline));
            Assert.That(sut.HasContent, Is.False);
        });
    }

    [Test] // Review R3-L1: pull-to-refresh offline with an empty cache stays Offline, not Error
    public async Task RefreshListCommand_WhenOfflineWithEmptyCache_StaysOffline()
    {
        var sut = await CreateOfflineSutAsync([]);
        Assert.That(sut.State, Is.EqualTo(ViewState.Offline));

        await sut.RefreshListCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(sut.State, Is.EqualTo(ViewState.Offline));
            Assert.That(sut.HasContent, Is.False);
        });
    }

    [Test] // Review R3-L1: first-ever load failing offline (no cache shown) is still an Error
    public async Task RefreshListCommand_WhenNeverShownCacheAndOffline_SetsErrorState()
    {
        _gateway.ListMyFavouritesAsync("ICTU", 1, 20, Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("Offline", 0, ApiErrorCodes.NetworkError));

        await _sut.RefreshListCommand.ExecuteAsync(null);

        Assert.That(_sut.State, Is.EqualTo(ViewState.Error));
    }

    [Test] // T23: no cache + offline -> Error + Retry
    public async Task InitializeAsync_WhenNoCacheAndOffline_SetsErrorStateWithNoItems()
    {
        var cacheReader = Substitute.For<ICachedFavouritesReader>();
        cacheReader.PeekFavouritesAsync("ICTU", Arg.Any<CancellationToken>())
            .Returns((CacheEntry<IReadOnlyList<FavouriteDto>>?)null);
        _gateway.ListMyFavouritesAsync("ICTU", 1, 20, Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("Offline", 0, ApiErrorCodes.NetworkError));

        var sut = new SavedPageModel(
            _appSession,
            _navigation,
            _gateway,
            _coordinator,
            _campusSelection,
            cachedFavouritesReader: cacheReader);

        await sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(sut.State, Is.EqualTo(ViewState.Error));
            Assert.That(sut.HasContent, Is.False);
            Assert.That(sut.Favourites, Is.Empty);
        });
    }

    [Test] // T23: pending queue RemoveFavourite hides room X
    public async Task InitializeAsync_WhenPendingQueueRemovesRoomX_HidesRoomXFromServerAndCacheLists()
    {
        var pendingOps = new List<PendingOperation>
        {
            new("op-x", PendingOperationKind.RemoveFavourite, "room-x", "k-x", DateTimeOffset.UtcNow, 0)
        };
        var queue = Substitute.For<IPendingOperationQueue>();
        queue.GetPendingAsync(Arg.Any<CancellationToken>()).Returns(pendingOps);
        queue.GetPendingStatesSnapshot().Returns(new Dictionary<string, PendingOperationKind>
        {
            ["room-x"] = PendingOperationKind.RemoveFavourite
        });

        using var coordinator = new FavouriteCoordinator(_gateway, _appSession, _delayProvider, _feedback, queue);
        var cacheReader = Substitute.For<ICachedFavouritesReader>();
        cacheReader.PeekFavouritesAsync("ICTU", Arg.Any<CancellationToken>())
            .Returns(new CacheEntry<IReadOnlyList<FavouriteDto>>(
                [
                    CreateFavourite("room-1", 2_000_000, ListingStatus.Available),
                    CreateFavourite("room-x", 2_500_000, ListingStatus.Available)
                ],
                null,
                DateTimeOffset.UtcNow));
        _gateway.ListMyFavouritesAsync("ICTU", 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<FavouriteDto>(
                [
                    CreateFavourite("room-1", 2_000_000, ListingStatus.Available),
                    CreateFavourite("room-x", 2_500_000, ListingStatus.Available)
                ],
                2, 1, 20));

        var sut = new SavedPageModel(
            _appSession,
            _navigation,
            _gateway,
            coordinator,
            _campusSelection,
            cachedFavouritesReader: cacheReader,
            pendingOperationQueue: queue);

        await sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(sut.Favourites.Select(f => f.Card.Id), Is.EqualTo(new[] { "room-1" }));
            Assert.That(coordinator.IsFavourite("room-x"), Is.False);
            Assert.That(coordinator.IsFavourite("room-1"), Is.True);
        });
    }

    [Test]
    public void SavedStrings_ShouldNotContainUs10Leak_InEnglishAndVietnamese()
    {
        try
        {
            LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("en-US"));
            Assert.Multiple(() =>
            {
                Assert.That(_sut.EmptyMessage, Does.Not.Contain("US10"));
                Assert.That(_sut.PromptMessage, Does.Not.Contain("US10"));
            });

            LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("vi-VN"));
            Assert.Multiple(() =>
            {
                Assert.That(_sut.EmptyMessage, Does.Not.Contain("US10"));
                Assert.That(_sut.PromptMessage, Does.Not.Contain("US10"));
            });
        }
        finally
        {
            LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("en-US"));
        }
    }

    [Test]
    public void EmptyActionText_ReturnsLocalizedLabel_AndUpdatesOnLanguageChange()
    {
        var changed = new List<string?>();
        _sut.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        try
        {
            LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("en-US"));
            Assert.That(_sut.EmptyActionText, Is.EqualTo("Explore rooms"));

            changed.Clear();
            LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("vi-VN"));

            Assert.That(_sut.EmptyActionText, Is.EqualTo("Khám phá phòng"));
            Assert.That(changed, Does.Contain(nameof(SavedPageModel.EmptyActionText)));
        }
        finally
        {
            LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("en-US"));
        }
    }

    [Test]
    public async Task ExploreCommand_NavigatesToExploreTab()
    {
        await _sut.ExploreCommand.ExecuteAsync(null);

        await _navigation.Received(1).GoToTabAsync(AppRoutes.Explore);
    }

    [Test]
    public async Task FavouriteRoomItemModel_AccessibilityText_IncludesAvailabilityWhenUnavailable()
    {
        _gateway.ListMyFavouritesAsync("ICTU", 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<FavouriteDto>(
            [
                CreateFavourite("room-avail", 2_500_000, ListingStatus.Available),
                CreateFavourite("room-rented", 1_800_000, ListingStatus.Rented)
            ], 2, 1, 20));

        await _sut.RefreshListCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Favourites[0].AccessibilityText, Is.EqualTo(_sut.Favourites[0].Card.AccessibilityText));
            Assert.That(_sut.Favourites[1].AccessibilityText, Does.StartWith("Rented."));
            Assert.That(_sut.Favourites[1].AccessibilityText, Does.Contain(_sut.Favourites[1].Card.AccessibilityText));
        });
    }

    [Test]
    public async Task SelectSearchesTabCommand_WhenSignedInAndInjected_SwitchesTabInPlaceWithoutNavigatingAway()
    {
        var (sut, savedSearches, searchGateway) = CreateSutWithSavedSearches();

        await sut.SelectSearchesTabCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(sut.IsSearchesTab, Is.True);
            Assert.That(sut.IsRoomsTab, Is.False);
            Assert.That(sut.HeaderActionIcon, Is.EqualTo(FluentUI.add_24_regular));
            Assert.That(savedSearches.Items, Has.Count.EqualTo(1));
        });
        await _navigation.DidNotReceive().GoToAsync(AppRoutes.SavedSearches, Arg.Any<IDictionary<string, object>?>());
        await searchGateway.Received(1).ListMySavedSearchesAsync(Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task SelectSearchesTabCommand_WhenPendingFavouriteRemovalExists_FlushesBeforeSwitchingTab()
    {
        _gateway.ListMyFavouritesAsync("ICTU", 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<FavouriteDto>(
            [
                CreateFavourite("room-1", 2_500_000, ListingStatus.Available)
            ], 1, 1, 20));
        var (sut, _, _) = CreateSutWithSavedSearches();
        await sut.RefreshListCommand.ExecuteAsync(null);
        await sut.RemoveFavouriteCommand.ExecuteAsync("room-1");

        await sut.SelectSearchesTabCommand.ExecuteAsync(null);

        await _gateway.Received(1).RemoveFavouriteAsync("room-1", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task SelectRoomsTabCommand_FromSearchesTab_ClosesOpenSheetAndSwitchesBackToRooms()
    {
        var (sut, savedSearches, _) = CreateSutWithSavedSearches();
        await sut.SelectSearchesTabCommand.ExecuteAsync(null);
        savedSearches.OpenSaveCurrentSheetCommand.Execute(null);
        Assert.That(savedSearches.IsSheetOpen, Is.True);

        await sut.SelectRoomsTabCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(sut.IsRoomsTab, Is.True);
            Assert.That(sut.IsSearchesTab, Is.False);
            Assert.That(savedSearches.IsSheetOpen, Is.False);
            Assert.That(sut.HeaderActionIcon, Is.Empty);
        });
    }

    [Test]
    public async Task IsCompareTrayVisible_WhenCompareCountPositive_VisibleOnRoomsTabAndHiddenOnSearchesTab()
    {
        var (sut, _, _) = CreateSutWithSavedSearches();
        sut.CompareCount = 2;

        Assert.That(sut.IsCompareTrayVisible, Is.True);

        await sut.SelectSearchesTabCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(sut.HasCompareSelection, Is.True);
            Assert.That(sut.IsCompareTrayVisible, Is.False);
        });
    }

    [Test]
    public async Task SelectSearchesTabCommand_WhenGuest_ShowsSignInPromptAndDoesNotCallGateway()
    {
        _appSession.CurrentRole.Returns((string?)null);
        var (sut, _, searchGateway) = CreateSutWithSavedSearches();
        sut.Refresh();
        sut.DismissPromptCommand.Execute(null);

        await sut.SelectSearchesTabCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(sut.IsPromptVisible, Is.True);
            Assert.That(sut.IsSearchesTab, Is.False);
        });
        await searchGateway.DidNotReceive().ListMySavedSearchesAsync(Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Refresh_WhenSearchesTabActiveAndSignedIn_RefreshesSavedSearches()
    {
        var (sut, _, searchGateway) = CreateSutWithSavedSearches();
        await sut.SelectSearchesTabCommand.ExecuteAsync(null);
        searchGateway.ClearReceivedCalls();

        sut.Refresh();
        await Task.Yield();

        await searchGateway.Received(1).ListMySavedSearchesAsync(Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task OnSessionRoleChanged_WhenSignedOut_ResetsSavedSearchesState()
    {
        var (sut, savedSearches, _) = CreateSutWithSavedSearches();
        await sut.SelectSearchesTabCommand.ExecuteAsync(null);
        savedSearches.OpenSaveCurrentSheetCommand.Execute(null);
        Assert.That(savedSearches.Items, Has.Count.EqualTo(1));

        _appSession.CurrentRole.Returns((string?)null);
        _appSession.RoleChanged += Raise.Event();

        Assert.Multiple(() =>
        {
            Assert.That(savedSearches.Items, Is.Empty);
            Assert.That(savedSearches.IsSheetOpen, Is.False);
        });
    }

    [Test]
    public async Task LanguageChange_WhenSearchesTabActive_UpdatesPageTitleAndSubtitle()
    {
        var (sut, _, _) = CreateSutWithSavedSearches();
        await sut.SelectSearchesTabCommand.ExecuteAsync(null);

        try
        {
            LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("vi-VN"));

            Assert.Multiple(() =>
            {
                Assert.That(sut.PageTitle, Is.EqualTo(AppResources.GetString("SavedSearches_Title")));
                Assert.That(sut.PageSubtitle, Is.EqualTo(AppResources.GetString("SavedSearches_Subtitle")));
            });
        }
        finally
        {
            LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("en-US"));
        }
    }

    private (SavedPageModel Sut, SavedSearchesPageModel SavedSearches, ISavedSearchGateway SearchGateway) CreateSutWithSavedSearches()
    {
        var searchGateway = Substitute.For<ISavedSearchGateway>();
        searchGateway.ListMySavedSearchesAsync(Arg.Any<CancellationToken>())
            .Returns([
                new SavedSearchDto(
                    "ss-1",
                    "Near ICTU",
                    new SearchCriteriaDto("ICTU", null, 2_500_000, null, null, null, null, "distance", null),
                    AlertState.Active,
                    DateTime.UtcNow,
                    DateTime.UtcNow)
            ]);
        var savedSearches = new SavedSearchesPageModel(
            searchGateway,
            new SearchCriteriaStore(),
            new SavedSearchDraftStore(),
            _campusSelection,
            _navigation);
        var sut = new SavedPageModel(
            _appSession,
            _navigation,
            _gateway,
            _coordinator,
            _campusSelection,
            savedSearches: savedSearches);

        return (sut, savedSearches, searchGateway);
    }

    private async Task<SavedPageModel> CreateOfflineSutAsync(string[] cachedRoomIds)
    {
        var cacheReader = Substitute.For<ICachedFavouritesReader>();
        cacheReader.PeekFavouritesAsync("ICTU", Arg.Any<CancellationToken>())
            .Returns(new CacheEntry<IReadOnlyList<FavouriteDto>>(
                cachedRoomIds.Select(id => CreateFavourite(id, 2_500_000, ListingStatus.Available)).ToList(),
                null,
                DateTimeOffset.UtcNow));
        _gateway.ListMyFavouritesAsync("ICTU", 1, 20, Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("Offline", 0, ApiErrorCodes.NetworkError));

        var sut = new SavedPageModel(
            _appSession,
            _navigation,
            _gateway,
            _coordinator,
            _campusSelection,
            cachedFavouritesReader: cacheReader);

        await sut.InitializeAsync();
        return sut;
    }

    private static FavouriteDto CreateFavourite(string id, long rent, ListingStatus status) =>
        new(
            new RoomCardDto(
                id,
                $"Room {id}",
                rent,
                20,
                RoomType.BoardingRoom,
                1.0,
                true,
                status,
                null,
                21.5851,
                105.8066,
                new DateTime(2026, 11, 20, 8, 0, 0, DateTimeKind.Utc),
                true),
            new DateTime(2026, 11, 25, 10, 0, 0, DateTimeKind.Utc));

    private sealed class ImmediateOrManualDelayProvider : IDelayProvider
    {
        public Task DelayAsync(TimeSpan delay, CancellationToken ct = default)
        {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            ct.Register(() => tcs.TrySetCanceled(ct));
            return tcs.Task;
        }
    }
}
