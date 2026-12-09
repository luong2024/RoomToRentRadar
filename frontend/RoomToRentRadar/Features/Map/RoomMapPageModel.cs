using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Abstractions.Rooms;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.Features.Map
{
    /// <summary>
    /// T06.1 (Lâm Minh Hiếu — US06):
    /// ViewModel for the ICTU Campus Map screen.
    /// Injects <see cref="IRoomListingRepository"/> and <see cref="CampusMapService"/> via constructor DI.
    /// T06.1 creates the skeleton (load rooms, build the map, pin tap hook); T06.2 adds the preview card:
    /// a pin tap fills <see cref="SelectedRoom"/> and shows MapPinPreviewCard (AC2), and
    /// <see cref="OpenRoomDetailCommand"/> opens "room-detail?roomId={id}" from the card (AC3).
    /// </summary>
    public sealed partial class RoomMapPageModel : ObservableObject
    {
        /// <summary>Largest page GET /api/rooms accepts (RoomListingController.MaxPageSize).</summary>
        internal const int PageSize = 100;

        /// <summary>Safety stop so a misbehaving API can never keep the screen loading forever.</summary>
        internal const int MaxPages = 50;

        private readonly IRoomListingRepository _roomRepo;
        private readonly CampusMapService _mapService;
        private readonly ILogger<RoomMapPageModel> _logger;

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

        public RoomMapPageModel(IRoomListingRepository roomRepo, CampusMapService campusMapService, ILogger<RoomMapPageModel> logger)
        {
            _roomRepo = roomRepo;
            _mapService = campusMapService;
            _logger = logger;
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

        /// <summary>
        /// US06 AC3: tapping the preview card opens the full room detail. The card stays selected,
        /// so the same room is still highlighted when the user comes back to the map.
        /// </summary>
        [RelayCommand]
        public async Task OpenRoomDetailAsync(RoomListing? room)
        {
            room ??= SelectedRoom;
            if (room is null) return;

            try
            {
                await Shell.Current.GoToAsync(string.Create(CultureInfo.InvariantCulture,
                    $"{Constants.Routes.RoomDetail}?roomId={room.Id}"));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not open room {RoomId} from the campus map.", room.Id);
            }
        }

        private async Task LoadMapAsync()
        {
            if (IsBusy) return;

            IsBusy = true;
            HasError = false;
            StatusMessage = "Đang tải bản đồ…";

            try
            {
                _loadedRooms = await LoadAllVerifiedRoomsAsync();
                DismissPreviewCard();

                var html = _mapService.BuildMapHtml(_loadedRooms);
                MapHtmlSource = new HtmlWebViewSource { Html = html };

                var count = _loadedRooms.Count;
                StatusMessage = $"Bản đồ ICTU — {count} phòng trọ đã xác thực";
                RoomCountLabel = $"{count} phòng";
            }
            catch (Exception ex)
            {
                // Technical details go to the log; the user only sees a Vietnamese message (no ex.Message).
                _logger.LogWarning(ex, "Could not load rooms for the campus map.");
                HasError = true;
                ErrorMessage = "Vui lòng kiểm tra kết nối mạng rồi thử lại.";
                StatusMessage = "Không tải được dữ liệu.";
            }
            finally
            {
                IsBusy = false;
            }
        }

        /// <summary>
        /// US06 AC1: pins for ALL verified rooms, so read every page (the API returns at most
        /// <see cref="PageSize"/> rooms per call) until a page comes back short.
        /// </summary>
        private async Task<IReadOnlyList<RoomListing>> LoadAllVerifiedRoomsAsync()
        {
            var all = new List<RoomListing>();
            var roomIds = new HashSet<int>();
            for (int pageIndex = 0; pageIndex < MaxPages; pageIndex++)
            {
                var page = await _roomRepo.ListVerifiedRoomsAsync(pageIndex: pageIndex, pageSize: PageSize, sortBy: "DistanceAsc");
                all.AddRange(page.Where(room => roomIds.Add(room.Id)));
                if (page.Count < PageSize)
                {
                    return all.AsReadOnly();
                }
            }

            _logger.LogWarning("Campus map stopped after {Pages} pages ({Count} rooms).", MaxPages, all.Count);
            return all.AsReadOnly();
        }
    }
}
