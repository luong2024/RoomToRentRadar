using System.Globalization;
using System.Net;
using NSubstitute.ExceptionExtensions;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Favourites;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Favourites.Core;
using RoomToRentRadar.Services.Navigation.Core;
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
