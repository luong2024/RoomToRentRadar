using System.Collections.ObjectModel;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Abstractions.Auth;
using RoomToRentRadar.Abstractions.Favorites;
using RoomToRentRadar.Abstractions.Rooms;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.Features.Rooms
{
    /// <summary>
    /// US02 / T02.2: verified room listing screen with room cards and infinite scroll.
    /// AC1: default sort is distance to ICTU (DistanceAsc), done by the API.
    /// AC2: cards show title, monthly rent, area, distance to campus and the verification badge (RoomCardView).
    /// AC3: pages of <see cref="PageSize"/> rooms are loaded on demand while scrolling (cached with ETag by
    ///      ApiRoomListingRepository), so the first screen appears fast even with 500 listings.
    /// AC4: only Available + Verified rooms, filtered by the API.
    /// Search (US05) has its own screen. US07 / T07.2: each card has a heart (FavoriteHeartButton) that adds or
    /// removes the room from the signed-in user's favorites (<see cref="ToggleFavoriteCommand"/>).
    /// </summary>
    public partial class RoomListPageModel : ObservableObject
    {
        public const int PageSize = 10;

        /// <summary>Sort keys accepted by GET /api/rooms (RoomListingController, T02.1).</summary>
        public const string SortDistanceAsc = "DistanceAsc";
        public const string SortPriceAsc = "PriceAsc";
        public const string SortPriceDesc = "PriceDesc";

        private const string LoadErrorMessage =
            "Không tải được danh sách phòng. Hãy kiểm tra kết nối mạng rồi thử lại.";

        private readonly IRoomListingRepository _listingRepository;
        private readonly IFavoriteRepository _favoriteRepository;
        private readonly IAuthService _authService;
        private readonly ILogger<RoomListPageModel> _logger;

        // Serializes first-page loads and "load more" so two pages are never appended at the same time.
        private readonly SemaphoreSlim _loadLock = new(1, 1);
        private int _currentPage;

        // US07: ids of the signed-in user's favorite rooms, so the hearts are drawn filled when cards appear.
        private HashSet<int> _favoriteIds = [];

        public RoomListPageModel(
            IRoomListingRepository listingRepository,
            IFavoriteRepository favoriteRepository,
            IAuthService authService,
            ILogger<RoomListPageModel> logger)
        {
            _listingRepository = listingRepository;
            _favoriteRepository = favoriteRepository;
            _authService = authService;
            _logger = logger;
        }

        public ObservableCollection<RoomListing> Rooms { get; } = new();

        [ObservableProperty]
        public partial bool IsBusy { get; set; }

        [ObservableProperty]
        public partial bool IsRefreshing { get; set; }

        [ObservableProperty]
        public partial bool IsLoadingMore { get; set; }

        [ObservableProperty]
        public partial bool HasMoreItems { get; set; } = true;

        /// <summary>True only when the API answered and there is really no room (not on errors).</summary>
        [ObservableProperty]
        public partial bool IsEmpty { get; set; }

        [ObservableProperty]
        public partial string SelectedSortBy { get; set; } = SortDistanceAsc;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasError))]
        public partial string? ErrorMessage { get; set; }

        public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

        /// <summary>AC1, AC3, AC4: loads the first page with the selected sort (distance by default).</summary>
        [RelayCommand]
        public async Task LoadRoomsAsync()
        {
            if (IsBusy)
            {
                IsRefreshing = false;
                return;
            }

            await _loadLock.WaitAsync();
            try
            {
                IsBusy = true;
                ErrorMessage = null;

                // The favorites list is read in parallel; a failure there never blocks the room list.
                var favoritesTask = LoadFavoriteIdsAsync();
                var rooms = await _listingRepository.ListVerifiedRoomsAsync(0, PageSize, SelectedSortBy);
                _favoriteIds = await favoritesTask;

                _currentPage = 0;
                Rooms.Clear();
                foreach (var room in rooms)
                {
                    room.IsFavorite = _favoriteIds.Contains(room.Id);
                    Rooms.Add(room);
                }

                HasMoreItems = rooms.Count == PageSize;
                IsEmpty = Rooms.Count == 0;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                _logger.LogError(ex, "Could not load the room list.");
                ErrorMessage = UserMessage(ex);
                IsEmpty = false; // an error is not "no rooms": show the error with a retry button instead
                HasMoreItems = false;
            }
            finally
            {
                IsBusy = false;
                IsRefreshing = false;
                _loadLock.Release();
            }
        }

        /// <summary>Pull-to-refresh.</summary>
        [RelayCommand]
        public Task RefreshRoomsAsync() => LoadRoomsAsync();

        /// <summary>AC3: infinite scroll, called by CollectionView when the end of the list is near.</summary>
        [RelayCommand]
        public async Task LoadMoreRoomsAsync()
        {
            if (IsBusy || IsLoadingMore || !HasMoreItems || HasError)
            {
                return;
            }

            await _loadLock.WaitAsync();
            try
            {
                IsLoadingMore = true;
                var nextPage = _currentPage + 1;
                var rooms = await _listingRepository.ListVerifiedRoomsAsync(nextPage, PageSize, SelectedSortBy);

                _currentPage = nextPage;
                foreach (var room in rooms)
                {
                    // A room can move between pages if prices/statuses change while scrolling.
                    if (!Rooms.Any(existing => existing.Id == room.Id))
                    {
                        room.IsFavorite = _favoriteIds.Contains(room.Id);
                        Rooms.Add(room);
                    }
                }

                HasMoreItems = rooms.Count == PageSize;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                // Keep the rooms already shown; the user can pull to refresh.
                _logger.LogWarning(ex, "Could not load more rooms.");
                HasMoreItems = false;
            }
            finally
            {
                IsLoadingMore = false;
                _loadLock.Release();
            }
        }

        /// <summary>AC1: switches between distance (default) and price sorting, then reloads from the first page.</summary>
        [RelayCommand]
        public async Task ChangeSortByAsync(string sortBy)
        {
            if (sortBy is not (SortDistanceAsc or SortPriceAsc or SortPriceDesc) || SelectedSortBy == sortBy)
            {
                return;
            }

            SelectedSortBy = sortBy;
            await LoadRoomsAsync();
        }

        /// <summary>
        /// US07 AC1: heart on a room card. FavoriteHeartButton has already flipped <c>room.IsFavorite</c> (TwoWay),
        /// so it holds the wanted state: true → PUT (add), false → DELETE (remove). Both are safe to repeat.
        /// Guests are asked to sign in; on failure the heart goes back to its previous state.
        /// Concurrent: hearts on other cards stay tappable while one save is still running.
        /// </summary>
        [RelayCommand(AllowConcurrentExecutions = true)]
        public async Task ToggleFavoriteAsync(RoomListing? room)
        {
            if (room is null)
            {
                return;
            }

            var wanted = room.IsFavorite;

            if (!_authService.IsSignedIn)
            {
                RestoreHeart(room, !wanted);
                await AskToSignInAsync();
                return;
            }

            try
            {
                // The server takes the user from the JWT, so no user id is needed here.
                bool saved = wanted
                    ? await _favoriteRepository.AddFavoriteAsync(userId: 0, room.Id)
                    : await _favoriteRepository.RemoveFavoriteAsync(userId: 0, room.Id);

                if (!saved)
                {
                    // Add returns false only when the room no longer exists (404).
                    RestoreHeart(room, !wanted);
                    await ShowAlertAsync("Phòng này không còn trên hệ thống nên không lưu được.");
                    return;
                }

                if (wanted)
                {
                    _favoriteIds.Add(room.Id);
                }
                else
                {
                    _favoriteIds.Remove(room.Id);
                }
            }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                _logger.LogInformation("Saving a favorite needs a new sign-in (token missing or expired).");
                RestoreHeart(room, !wanted);
                await AskToSignInAsync();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not save favorite state {Wanted} for room {RoomId}.", wanted, room.Id);
                RestoreHeart(room, !wanted);
                await ShowAlertAsync(ex is HttpRequestException { Message.Length: > 0 } http
                    ? http.Message
                    : "Không lưu được phòng yêu thích. Vui lòng thử lại.");
            }
        }

        /// <summary>
        /// US07: called when the list page appears again (e.g. back from the favorites screen or after signing in).
        /// Re-reads the favorites and redraws only the cards whose heart changed; the room list itself is not reloaded.
        /// </summary>
        public async Task RefreshFavoriteMarksAsync()
        {
            if (Rooms.Count == 0 || IsBusy || IsLoadingMore)
            {
                return;
            }

            _favoriteIds = await LoadFavoriteIdsAsync();

            foreach (var room in Rooms.ToList())
            {
                var isFavorite = _favoriteIds.Contains(room.Id);
                if (room.IsFavorite != isFavorite)
                {
                    RestoreHeart(room, isFavorite);
                }
            }
        }

        [RelayCommand]
        public Task NavigateToDetailAsync(RoomListing? room) =>
            room is null ? Task.CompletedTask : NavigateAsync($"{Constants.Routes.RoomDetail}?roomId={room.Id}");

        [RelayCommand]
        public Task NavigateToFilterAsync() => NavigateAsync(Constants.Routes.RoomFilter);

        [RelayCommand]
        public Task NavigateToMapAsync() => NavigateAsync(Constants.Routes.RoomMap);

        private async Task NavigateAsync(string route)
        {
            try
            {
                await Shell.Current.GoToAsync(route);
            }
            catch (Exception ex)
            {
                // Detail/filter/map screens belong to other tasks; until they are registered the route is unknown.
                _logger.LogWarning(ex, "Navigation to {Route} failed.", route);
                ErrorMessage = "Màn hình này đang được phát triển.";
            }
        }

        /// <summary>US07: favorite room ids of the signed-in user; empty for guests or when the call fails.</summary>
        private async Task<HashSet<int>> LoadFavoriteIdsAsync()
        {
            if (!_authService.IsSignedIn)
            {
                return [];
            }

            try
            {
                var favorites = await _favoriteRepository.GetFavoriteRoomsAsync(userId: 0);
                return favorites.Select(room => room.Id).ToHashSet();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not load favorites for the room list; hearts start empty.");
                return [];
            }
        }

        /// <summary>
        /// Sets the heart of one card (after a failed save, or when favorites changed on another screen).
        /// RoomListing does not raise change events, so the card is re-added to make the template bind again.
        /// </summary>
        private void RestoreHeart(RoomListing room, bool isFavorite)
        {
            room.IsFavorite = isFavorite;
            var index = Rooms.IndexOf(room);
            if (index >= 0)
            {
                Rooms.RemoveAt(index);
                Rooms.Insert(index, room);
            }
        }

        private async Task AskToSignInAsync()
        {
            try
            {
                var signIn = await Shell.Current.DisplayAlertAsync(
                    "Cần đăng nhập",
                    "Đăng nhập để lưu phòng yêu thích và xem lại trên mọi thiết bị.",
                    "Đăng nhập",
                    "Để sau");
                if (signIn)
                {
                    await NavigateAsync(Constants.Routes.Login);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not show the sign-in prompt.");
            }
        }

        private async Task ShowAlertAsync(string message)
        {
            try
            {
                await Shell.Current.DisplayAlertAsync("Phòng yêu thích", message, "OK");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not show the favorite alert.");
            }
        }

        private static string UserMessage(Exception ex) =>
            ex is HttpRequestException { StatusCode: not null } http && !string.IsNullOrWhiteSpace(http.Message)
                ? http.Message // Vietnamese message from the API (ErrorResponse)
                : LoadErrorMessage;
    }
}
