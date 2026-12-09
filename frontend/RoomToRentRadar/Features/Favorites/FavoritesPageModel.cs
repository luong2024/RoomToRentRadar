using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Abstractions.Auth;
using RoomToRentRadar.Abstractions.Favorites;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.Features.Favorites
{
    /// <summary>
    /// Display wrapper exposing current availability badge + price for US07 AC3.
    /// </summary>
    public sealed class FavoriteRoomItem
    {
        public FavoriteRoomItem(RoomListing room)
        {
            Room = room;
            (StatusLabel, StatusBadgeColor) = room.Status switch
            {
                Constants.ListingStatuses.Available => ("Còn trống", Color.FromArgb("#2E7D32")),
                Constants.ListingStatuses.Unavailable => ("Đã cho thuê", Color.FromArgb("#C62828")),
                _ => ("Chờ duyệt", Color.FromArgb("#EF6C00"))
            };
        }

        public RoomListing Room { get; }
        public string StatusLabel { get; }
        public Color StatusBadgeColor { get; }
    }

    /// <summary>
    /// T07.2 (Lâm Minh Hiếu — US07): favorites screen of the signed-in user.
    /// AC1: removing is instant on screen; the server call runs behind it and the room comes back if it fails.
    /// AC2: the list comes from the server (ApiFavoriteRepository), so every device of the account sees the same one.
    /// AC3: each room shows the current rent and availability returned by the API.
    /// AC4: after a removal an Undo banner stays for 5 seconds; Undo adds the room again (PUT is safe to repeat).
    /// Guests see a "sign in" state instead of someone else's list.
    /// </summary>
    public sealed partial class FavoritesPageModel : ObservableObject
    {
        private static readonly TimeSpan UndoWindow = TimeSpan.FromSeconds(5);

        private const string SignInRequiredMessage = "Đăng nhập để xem và lưu phòng yêu thích.";
        private const string LoadErrorMessage = "Không tải được danh sách yêu thích. Kéo xuống để thử lại.";
        private const string RemoveErrorMessage = "Không bỏ được phòng khỏi yêu thích. Vui lòng thử lại.";
        private const string UndoErrorMessage = "Không hoàn tác được. Vui lòng thử lại.";

        private readonly IFavoriteRepository _favoriteRepo;
        private readonly IAuthService _authService;
        private readonly ILogger<FavoritesPageModel> _logger;

        private CancellationTokenSource? _undoCts;
        private (FavoriteRoomItem Item, int Index)? _pendingUndo;

        // The DELETE still running for the last removal; Undo waits for it so the server sees DELETE before PUT.
        private Task _pendingRemoval = Task.CompletedTask;

        public ObservableCollection<FavoriteRoomItem> FavoriteRooms { get; } = [];

        [ObservableProperty]
        private bool _isBusy;

        [ObservableProperty]
        private bool _isRefreshing;

        [ObservableProperty]
        private string _summaryText = "Đang tải phòng yêu thích…";

        /// <summary>True when nobody is signed in (or the session expired): the page shows a sign-in prompt.</summary>
        [ObservableProperty]
        private bool _isSignInRequired;

        [ObservableProperty]
        private bool _isUndoBannerVisible;

        [ObservableProperty]
        private string _undoMessage = string.Empty;

        public FavoritesPageModel(IFavoriteRepository favoriteRepo, IAuthService authService, ILogger<FavoritesPageModel> logger)
        {
            _favoriteRepo = favoriteRepo;
            _authService = authService;
            _logger = logger;
        }

        [RelayCommand]
        public async Task LoadFavoritesAsync()
        {
            if (IsBusy)
            {
                // A load is already running (e.g. OnAppearing); stop the pull-to-refresh spinner instead of leaving it on.
                IsRefreshing = false;
                return;
            }

            if (!_authService.IsSignedIn)
            {
                ShowSignInRequired();
                IsRefreshing = false;
                return;
            }

            IsBusy = true;
            try
            {
                // The server takes the user from the JWT, so no user id is needed here.
                var rooms = await _favoriteRepo.GetFavoriteRoomsAsync(userId: 0);
                IsSignInRequired = false;
                FavoriteRooms.Clear();
                foreach (var room in rooms)
                {
                    room.IsFavorite = true;
                    FavoriteRooms.Add(new FavoriteRoomItem(room));
                }

                UpdateSummary();
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
            {
                _logger.LogInformation("Favorites need a new sign-in (token missing or expired).");
                ShowSignInRequired();
            }
            catch (Exception ex)
            {
                // Keep whatever is already on screen; only the header explains the problem.
                _logger.LogWarning(ex, "Could not load favorites.");
                SummaryText = LoadErrorMessage;
            }
            finally
            {
                IsBusy = false;
                IsRefreshing = false;
            }
        }

        [RelayCommand]
        public async Task RefreshAsync()
        {
            IsRefreshing = true;
            await LoadFavoritesAsync();
        }

        /// <summary>
        /// AC1 + AC4: the room disappears and the Undo banner shows at once; the DELETE runs behind it.
        /// Concurrent, so removing a second room while the first DELETE is still running is not ignored.
        /// </summary>
        [RelayCommand(AllowConcurrentExecutions = true)]
        public async Task RemoveFavoriteAsync(FavoriteRoomItem? item)
        {
            if (item is null)
            {
                return;
            }

            var index = FavoriteRooms.IndexOf(item);
            if (index < 0)
            {
                return;
            }

            FavoriteRooms.RemoveAt(index);
            item.Room.IsFavorite = false;
            UpdateSummary();
            StartUndoWindow(item, index);

            var removal = _favoriteRepo.RemoveFavoriteAsync(userId: 0, item.Room.Id);
            _pendingRemoval = removal;
            try
            {
                await removal;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not remove room {RoomId} from favorites.", item.Room.Id);

                // Still a favorite on the server: put it back and drop the undo offer for it.
                if (_pendingUndo?.Item == item)
                {
                    HideUndoBanner();
                }

                if (!FavoriteRooms.Contains(item))
                {
                    item.Room.IsFavorite = true;
                    FavoriteRooms.Insert(Math.Clamp(index, 0, FavoriteRooms.Count), item);
                }

                UpdateSummary();
                SummaryText = ErrorText(ex, RemoveErrorMessage);
            }
        }

        /// <summary>AC4: puts the last removed room back (on screen at once, then PUT on the server).</summary>
        [RelayCommand]
        public async Task UndoRemoveAsync()
        {
            if (_pendingUndo is null)
            {
                return;
            }

            var (item, originalIndex) = _pendingUndo.Value;
            HideUndoBanner();

            item.Room.IsFavorite = true;
            FavoriteRooms.Insert(Math.Clamp(originalIndex, 0, FavoriteRooms.Count), item);
            UpdateSummary();

            try
            {
                // Let the DELETE finish first so the server does not apply it after this PUT.
                await _pendingRemoval.ContinueWith(_ => { }, TaskScheduler.Default);
                await _favoriteRepo.AddFavoriteAsync(userId: 0, item.Room.Id);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not undo the removal of room {RoomId}.", item.Room.Id);
                FavoriteRooms.Remove(item);
                item.Room.IsFavorite = false;
                UpdateSummary();
                SummaryText = ErrorText(ex, UndoErrorMessage);
            }
        }

        [RelayCommand]
        public Task OpenDetailAsync(FavoriteRoomItem? item) =>
            item is null
                ? Task.CompletedTask
                : NavigateAsync(string.Create(CultureInfo.InvariantCulture, $"{Constants.Routes.RoomDetail}?roomId={item.Room.Id}"));

        [RelayCommand]
        public Task BrowseRoomsAsync() => NavigateAsync(Constants.Routes.RoomList);

        /// <summary>Opens the login screen; after signing in the app comes back here and OnAppearing reloads.</summary>
        [RelayCommand]
        public Task SignInAsync() => NavigateAsync(Constants.Routes.Login);

        private async Task NavigateAsync(string route)
        {
            try
            {
                await Shell.Current.GoToAsync(route);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not navigate to {Route} from favorites.", route);
            }
        }

        private void ShowSignInRequired()
        {
            HideUndoBanner();
            FavoriteRooms.Clear();
            IsSignInRequired = true;
            SummaryText = SignInRequiredMessage;
        }

        private void StartUndoWindow(FavoriteRoomItem item, int index)
        {
            CancelUndoTimer();
            _pendingUndo = (item, index);
            UndoMessage = $"Đã bỏ \"{item.Room.Title}\" khỏi yêu thích.";
            IsUndoBannerVisible = true;

            var cts = new CancellationTokenSource();
            _undoCts = cts;
            _ = HideUndoAfterDelayAsync(cts.Token);
        }

        private async Task HideUndoAfterDelayAsync(CancellationToken token)
        {
            try
            {
                await Task.Delay(UndoWindow, token);
                _pendingUndo = null;
                IsUndoBannerVisible = false;
            }
            catch (OperationCanceledException)
            {
                // Cancelled when the user taps Undo or removes another room.
            }
        }

        private void HideUndoBanner()
        {
            CancelUndoTimer();
            _pendingUndo = null;
            IsUndoBannerVisible = false;
        }

        private void CancelUndoTimer()
        {
            _undoCts?.Cancel();
            _undoCts?.Dispose();
            _undoCts = null;
        }

        private void UpdateSummary()
        {
            SummaryText = FavoriteRooms.Count == 0
                ? "Chưa có phòng nào được lưu"
                : $"{FavoriteRooms.Count} phòng đang theo dõi giá & trạng thái";
        }

        /// <summary>Vietnamese text for the header: the client's own message (e.g. "no connection") or a fallback.</summary>
        private static string ErrorText(Exception ex, string fallback) =>
            ex is HttpRequestException { Message.Length: > 0 } http ? http.Message : fallback;
    }
}
