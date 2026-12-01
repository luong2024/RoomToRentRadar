using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services;

namespace RoomToRentRadar.PageModels
{
    public sealed record SortOptionItem(string Key, string DisplayName)
    {
        public override string ToString() => DisplayName;
    }

    public partial class RoomListViewModel : ObservableObject
    {
        public const int DefaultPageSize = 20;

        private readonly IListingsService _listingsService;
        private readonly IFavouritesService? _favouritesService;
        private readonly INavigationService? _navigationService;
        private readonly HashSet<string> _loadedIds = new(StringComparer.Ordinal);
        private int _currentPage = 1;
        private bool _hasInitialized;

        private SortOptionItem? _selectedSortOption;
        private string _selectedCampusId = "ictu-main";
        private bool _isLoading;
        private bool _isRefreshing;
        private bool _isLoadingMore;
        private bool _hasReachedEnd;
        private int _totalCount;
        private string _errorMessage = string.Empty;
        private bool _hasError;
        private RoomListingItemModel? _selectedRoom;

        public ObservableCollection<RoomListingItemModel> Listings { get; } = [];

        public IReadOnlyList<SortOptionItem> SortOptions { get; } =
        [
            new("distance", "Gần ICTU nhất"),
            new("price_asc", "Giá thấp đến cao"),
            new("price_desc", "Giá cao đến thấp"),
            new("area_desc", "Diện tích lớn nhất")
        ];

        public SortOptionItem? SelectedSortOption
        {
            get => _selectedSortOption;
            set
            {
                if (SetProperty(ref _selectedSortOption, value) && _hasInitialized && value is not null)
                {
                    _ = LoadInitialListingsAsync();
                }
            }
        }

        public string SelectedCampusId
        {
            get => _selectedCampusId;
            set => SetProperty(ref _selectedCampusId, value);
        }

        public bool IsLoading
        {
            get => _isLoading;
            set => SetProperty(ref _isLoading, value);
        }

        public bool IsRefreshing
        {
            get => _isRefreshing;
            set => SetProperty(ref _isRefreshing, value);
        }

        public bool IsLoadingMore
        {
            get => _isLoadingMore;
            set => SetProperty(ref _isLoadingMore, value);
        }

        public bool HasReachedEnd
        {
            get => _hasReachedEnd;
            set => SetProperty(ref _hasReachedEnd, value);
        }

        public int TotalCount
        {
            get => _totalCount;
            set => SetProperty(ref _totalCount, value);
        }

        public string ErrorMessage
        {
            get => _errorMessage;
            set => SetProperty(ref _errorMessage, value);
        }

        public bool HasError
        {
            get => _hasError;
            set => SetProperty(ref _hasError, value);
        }

        public RoomListingItemModel? SelectedRoom
        {
            get => _selectedRoom;
            set
            {
                if (SetProperty(ref _selectedRoom, value) && value is not null)
                {
                    var selected = value;
                    _selectedRoom = null;
                    OnPropertyChanged(nameof(SelectedRoom));
                    _ = OpenRoomDetailAsync(selected);
                }
            }
        }

        public RoomListViewModel(
            IListingsService listingsService,
            IFavouritesService? favouritesService = null,
            INavigationService? navigationService = null)
        {
            _listingsService = listingsService;
            _favouritesService = favouritesService;
            _navigationService = navigationService;
            _selectedSortOption = SortOptions[0]; // Mặc định sortBy = "distance" (US01 AC1)
        }

        public RoomListViewModel(IListingsService listingsService, INavigationService navigationService)
            : this(listingsService, null, navigationService)
        {
        }

        [RelayCommand]
        private async Task AppearingAsync()
        {
            if (!_hasInitialized && !IsLoading)
            {
                await LoadInitialListingsAsync();
            }
        }

        /// <summary>
        /// Nạp trang 1 (dùng khi mở màn hình lần đầu và khi kéo RefreshView làm mới).
        /// </summary>
        [RelayCommand]
        public async Task LoadInitialListingsAsync()
        {
            if (IsLoading)
                return;

            try
            {
                IsLoading = true;
                HasError = false;
                ErrorMessage = string.Empty;
                HasReachedEnd = false;
                _currentPage = 1;

                var sortKey = SelectedSortOption?.Key ?? "distance";
                var result = await _listingsService.GetListingsAsync(
                    SelectedCampusId,
                    pageIndex: 1,
                    pageSize: DefaultPageSize,
                    sortBy: sortKey,
                    CancellationToken.None);

                Listings.Clear();
                _loadedIds.Clear();

                AppendUniqueItems(result.Items);
                await SyncFavouriteStatesAsync();
                TotalCount = result.TotalCount > 0 ? result.TotalCount : Listings.Count;

                if (result.Items.Count < DefaultPageSize || !result.HasNextPage)
                {
                    HasReachedEnd = true;
                }

                _hasInitialized = true;
            }
            catch (OperationCanceledException)
            {
                // Bỏ qua nếu thao tác tải bị hủy hợp lệ
            }
            catch (Exception ex)
            {
                HasError = true;
                ErrorMessage = $"Không thể tải danh sách phòng trọ. Vui lòng kiểm tra kết nối và thử lại. ({ex.Message})";
            }
            finally
            {
                IsLoading = false;
                IsRefreshing = false;
            }
        }

        /// <summary>
        /// Nạp trang tiếp theo cho Infinite Scroll (chặn gọi trùng trang và tự dừng ở cuối danh sách).
        /// </summary>
        [RelayCommand]
        public async Task LoadMoreListingsAsync()
        {
            // Edge case 1: Khóa IsLoadingMore & chặn khi đang nạp đầu / đã hết trang
            if (IsLoading || IsRefreshing || IsLoadingMore || HasReachedEnd)
                return;

            try
            {
                IsLoadingMore = true;
                HasError = false;
                ErrorMessage = string.Empty;

                var nextPage = _currentPage + 1;
                var sortKey = SelectedSortOption?.Key ?? "distance";

                var result = await _listingsService.GetListingsAsync(
                    SelectedCampusId,
                    pageIndex: nextPage,
                    pageSize: DefaultPageSize,
                    sortBy: sortKey,
                    CancellationToken.None);

                AppendUniqueItems(result.Items);
                await SyncFavouriteStatesAsync();
                _currentPage = nextPage;

                if (result.TotalCount > 0)
                {
                    TotalCount = result.TotalCount;
                }

                // Edge case 2: Số phòng trả về < pageSize hoặc HasNextPage == false -> ngừng gọi API ở cuối
                if (result.Items.Count < DefaultPageSize || !result.HasNextPage)
                {
                    HasReachedEnd = true;
                }
            }
            catch (OperationCanceledException)
            {
                // Giữ nguyên _currentPage để có thể thử tải lại trang này sau
            }
            catch (Exception ex)
            {
                // Edge case 3: Mất mạng giữa chừng -> báo lỗi êm ái, giữ nguyên danh sách đã tải
                HasError = true;
                ErrorMessage = $"Không tải thêm được phòng trọ. Vui lòng kiểm tra kết nối. ({ex.Message})";
            }
            finally
            {
                IsLoadingMore = false;
            }
        }

        [RelayCommand]
        public async Task OpenRoomDetailAsync(RoomListingItemModel? room)
        {
            if (room is null || _navigationService is null)
                return;

            await _navigationService.GoToAsync("roomdetail", new Dictionary<string, object>
            {
                ["id"] = room.Id
            });
        }

        [RelayCommand]
        public async Task OpenFilterAsync()
        {
            if (_navigationService is null)
                return;

            await _navigationService.GoToAsync("//filter-search");
        }

        [RelayCommand]
        public async Task OpenMapSearchAsync()
        {
            if (_navigationService is null)
                return;

            await _navigationService.GoToAsync("//map");
        }

        [RelayCommand]
        public async Task OpenPhotoGalleryAsync(RoomListingItemModel? room = null)
        {
            if (_navigationService is null)
                return;

            var listingId = room?.Id ?? Listings.FirstOrDefault()?.Id ?? "room-2026-001";
            await _navigationService.GoToAsync("photo-gallery", new Dictionary<string, object>
            {
                ["listingId"] = listingId
            });
        }

        [RelayCommand]
        public async Task ToggleFavouriteAsync(RoomListingItemModel? room)
        {
            if (room is null || _favouritesService is null)
                return;

            await _favouritesService.ToggleFavouriteAsync(room);
        }

        public async Task SyncFavouriteStatesAsync()
        {
            if (_favouritesService is null || Listings.Count == 0)
                return;

            var favourites = await _favouritesService.GetFavouritesAsync();
            var favouriteIds = favourites
                .Select(item => item.Id)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var item in Listings)
            {
                item.IsFavourite = favouriteIds.Contains(item.Id);
            }
        }

        private void AppendUniqueItems(IEnumerable<RoomListingItemModel> items)
        {
            foreach (var item in items)
            {
                if (_loadedIds.Add(item.Id))
                {
                    Listings.Add(item);
                }
            }
        }
    }
}
