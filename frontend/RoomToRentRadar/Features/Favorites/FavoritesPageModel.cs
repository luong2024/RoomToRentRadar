using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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
                Constants.ListingStatuses.Available => ("Còn phòng", Color.FromArgb("#2E7D32")),
                Constants.ListingStatuses.Unavailable => ("Đã cho thuê", Color.FromArgb("#C62828")),
                _ => ("Chờ duyệt", Color.FromArgb("#EF6C00"))
            };
        }

        public RoomListing Room { get; }
        public string StatusLabel { get; }
        public Color StatusBadgeColor { get; }
    }

    /// <summary>
    /// T07.2 (Lâm Minh Hiếu — US07):
    /// Favorites list screen with instant removal and a 5-second Undo toast (AC1, AC3, AC4).
    /// </summary>
    public sealed partial class FavoritesPageModel : ObservableObject
    {
        private const int DefaultDemoUserId = 1;
        private static readonly TimeSpan UndoWindow = TimeSpan.FromSeconds(5);

        private readonly IFavoriteRepository _favoriteRepo;
        private readonly IAuthService _authService;

        private CancellationTokenSource? _undoCts;
        private (FavoriteRoomItem Item, int Index)? _pendingUndo;

        public ObservableCollection<FavoriteRoomItem> FavoriteRooms { get; } = [];

        [ObservableProperty]
        private bool _isBusy;

        [ObservableProperty]
        private bool _isRefreshing;

        [ObservableProperty]
        private string _summaryText = "Đang tải phòng yêu thích…";

        [ObservableProperty]
        private bool _isUndoBannerVisible;

        [ObservableProperty]
        private string _undoMessage = string.Empty;

        public FavoritesPageModel(IFavoriteRepository favoriteRepo, IAuthService authService)
        {
            _favoriteRepo = favoriteRepo;
            _authService = authService;
        }

        private int ActiveUserId => _authService.CurrentUser?.Id ?? DefaultDemoUserId;

        [RelayCommand]
        public async Task LoadFavoritesAsync()
        {
            if (IsBusy) return;
            IsBusy = true;

            try
            {
                var rooms = await _favoriteRepo.GetFavoriteRoomsAsync(ActiveUserId);
                FavoriteRooms.Clear();
                foreach (var room in rooms)
                {
                    room.IsFavorite = true;
                    FavoriteRooms.Add(new FavoriteRoomItem(room));
                }

                UpdateSummary();
            }
            catch (Exception ex)
            {
                SummaryText = $"Không tải được danh sách: {ex.Message}";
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

        [RelayCommand]
        public async Task RemoveFavoriteAsync(FavoriteRoomItem? item)
        {
            if (item is null) return;

            var index = FavoriteRooms.IndexOf(item);
            if (index < 0) return;

            FavoriteRooms.RemoveAt(index);
            item.Room.IsFavorite = false;
            UpdateSummary();

            await _favoriteRepo.RemoveFavoriteAsync(ActiveUserId, item.Room.Id);
            StartUndoWindow(item, index);
        }

        [RelayCommand]
        public async Task UndoRemoveAsync()
        {
            if (_pendingUndo is null) return;

            var (item, originalIndex) = _pendingUndo.Value;
            CancelUndoTimer();
            _pendingUndo = null;
            IsUndoBannerVisible = false;

            await _favoriteRepo.AddFavoriteAsync(ActiveUserId, item.Room.Id);
            item.Room.IsFavorite = true;

            var insertAt = Math.Clamp(originalIndex, 0, FavoriteRooms.Count);
            FavoriteRooms.Insert(insertAt, item);
            UpdateSummary();
        }

        [RelayCommand]
        public async Task OpenDetailAsync(FavoriteRoomItem? item)
        {
            if (item is null) return;
            await Shell.Current.GoToAsync($"{Constants.Routes.RoomDetail}?roomId={item.Room.Id}");
        }

        [RelayCommand]
        public async Task BrowseRoomsAsync()
        {
            await Shell.Current.GoToAsync(Constants.Routes.RoomList);
        }

        private void StartUndoWindow(FavoriteRoomItem item, int index)
        {
            CancelUndoTimer();
            _pendingUndo = (item, index);
            UndoMessage = $"Đã bỏ \"{item.Room.Title}\" khỏi yêu thích.";
            IsUndoBannerVisible = true;

            var cts = new CancellationTokenSource();
            _undoCts = cts;
            _ = HideUndoAfterDelayAsync(cts);
        }

        private async Task HideUndoAfterDelayAsync(CancellationTokenSource cts)
        {
            try
            {
                await Task.Delay(UndoWindow, cts.Token);
                if (!cts.IsCancellationRequested)
                {
                    _pendingUndo = null;
                    IsUndoBannerVisible = false;
                }
            }
            catch (TaskCanceledException)
            {
                // Cancelled when user taps Undo or removes another item.
            }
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
    }
}
