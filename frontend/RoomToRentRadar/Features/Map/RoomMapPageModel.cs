using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Abstractions.Rooms;
using RoomToRentRadar.Infrastructure.Services;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.Features.Map
{
    /// <summary>
    /// T06.1 (Lâm Minh Hiếu — US06):
    /// ViewModel for the ICTU Campus Map screen.
    /// Injects <see cref="IRoomListingRepository"/> and <see cref="CampusMapService"/> via constructor DI.
    /// </summary>
    public sealed partial class RoomMapPageModel : ObservableObject
    {
        private readonly IRoomListingRepository _roomRepo;
        private readonly CampusMapService _mapService;

        [ObservableProperty]
        private HtmlWebViewSource? _mapHtmlSource;

        [ObservableProperty]
        private bool _isBusy;

        [ObservableProperty]
        private bool _hasError;

        [ObservableProperty]
        private string _errorMessage = string.Empty;

        [ObservableProperty]
        private string _statusMessage = "Đang tải bản đồ…";

        [ObservableProperty]
        private string _roomCountLabel = string.Empty;

        [ObservableProperty]
        private RoomListing? _selectedRoom;

        [ObservableProperty]
        private bool _isPreviewCardVisible;

        private IReadOnlyList<RoomListing> _loadedRooms = [];

        public RoomMapPageModel(IRoomListingRepository roomRepo, CampusMapService campusMapService)
        {
            _roomRepo = roomRepo;
            _mapService = campusMapService;
        }

        [RelayCommand]
        public async Task InitializeAsync()
        {
            if (IsBusy) return;
            await LoadMapAsync();
        }

        [RelayCommand]
        public async Task ReloadAsync() => await LoadMapAsync();

        public void OnPinTapped(int roomId)
        {
            var room = _loadedRooms.FirstOrDefault(r => r.Id == roomId);
            if (room is null) return;

            SelectedRoom = room;
            IsPreviewCardVisible = true;
        }

        [RelayCommand]
        public void DismissPreviewCard()
        {
            IsPreviewCardVisible = false;
            SelectedRoom = null;
        }

        private async Task LoadMapAsync()
        {
            IsBusy = true;
            HasError = false;
            StatusMessage = "Đang tải bản đồ…";

            try
            {
                var rooms = await _roomRepo.ListVerifiedRoomsAsync(pageIndex: 0, pageSize: 50, sortBy: "DistanceAsc");
                _loadedRooms = rooms.AsReadOnly();

                var html = _mapService.BuildMapHtml(_loadedRooms);
                MapHtmlSource = new HtmlWebViewSource { Html = html };

                var count = _loadedRooms.Count;
                StatusMessage = $"Bản đồ ICTU — {count} phòng trọ đã xác thực";
                RoomCountLabel = $"{count} phòng";
            }
            catch (Exception ex)
            {
                HasError = true;
                ErrorMessage = $"Vui lòng kiểm tra kết nối mạng.\n({ex.Message})";
                StatusMessage = "Không tải được dữ liệu.";
            }
            finally
            {
                IsBusy = false;
            }
        }
    }
}
