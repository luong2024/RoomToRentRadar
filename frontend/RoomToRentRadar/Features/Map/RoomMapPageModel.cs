using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Devices.Sensors;
using RoomToRentRadar.Abstractions.Auth;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;

namespace RoomToRentRadar.Features.Map
{
    /// <summary>
    /// T06.1 (Lâm Minh Hiếu — US06):
    /// ViewModel for the ICTU Campus Map screen.
    /// Loads map listings and rating summaries through the feature HTTP clients.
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

        private readonly ApiRoomMapClient _rooms;
        private readonly CampusMapService _mapService;
        private readonly IGeolocation _geolocation;
        private readonly IAuthService _auth;
        public bool IsSignedIn => _auth.IsSignedIn;
        private readonly ApiRoomReviewClient _reviews;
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
        private Location? _userLocation;

        [ObservableProperty]
        private string _locationStatus = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(SelectedRatingLabel))]
        [NotifyPropertyChangedFor(nameof(SelectedRentLabel))]
        [NotifyPropertyChangedFor(nameof(SelectedLabels))]
        [NotifyPropertyChangedFor(nameof(SelectedUtilities))]
        private RoomListing? _selectedRoom;

        public string SelectedRentLabel => SelectedRoom is { } room
            ? CampusMapService.FormatCompactRent(room.MonthlyRent) + "/tháng"
            : string.Empty;

        public string SelectedLabels => SelectedRoom is { } room && _labels.TryGetValue(room.Id, out var labels)
            ? string.Join(" · ", labels)
            : string.Empty;

        public string SelectedUtilities => SelectedRoom is { } room && _utilities.TryGetValue(room.Id, out var utilities)
            ? utilities
            : string.Empty;

        [ObservableProperty]
        private string _latestComment = string.Empty;

        public string SelectedRatingLabel =>
            SelectedRoom is { } room && _ratings.TryGetValue(room.Id, out var rating)
                ? CampusMapService.FormatRating(rating.Average, rating.Count)
                : "Chưa có đánh giá";

        [ObservableProperty]
        private bool _isPreviewCardVisible;

        [ObservableProperty]
        private RoomRating? _latestReview;

        private IReadOnlyList<RoomListing> _loadedRooms = [];
        private Dictionary<int, (double Average, int Count)> _ratings = [];
        private Dictionary<int, string[]> _labels = [];
        private Dictionary<int, string> _utilities = [];

        public RoomMapPageModel(
            ApiRoomMapClient rooms,
            CampusMapService campusMapService,
            IGeolocation geolocation,
            IAuthService auth,
            ApiRoomReviewClient reviews,
            ILogger<RoomMapPageModel> logger)
        {
            _rooms = rooms;
            _mapService = campusMapService;
            _geolocation = geolocation;
            _auth = auth;
            _reviews = reviews;
            _logger = logger;
        }

        [RelayCommand]
        private async Task ReviewRoomAsync(RoomListing? room)
        {
            if (room is null) return;

            var shell = Shell.Current;
            if (_auth.CurrentUser?.Role != Constants.UserRoles.Student)
            {
                if (!_auth.IsSignedIn &&
                    await shell.DisplayAlertAsync("Đánh giá phòng", "Đăng nhập bằng tài khoản sinh viên để viết nhận xét.", "Đăng nhập", "Hủy"))
                {
                    await shell.GoToAsync(Constants.Routes.Login, new ShellNavigationQueryParameters { ["returnToCaller"] = true });
                }
                else if (_auth.IsSignedIn)
                {
                    await shell.DisplayAlertAsync("Đánh giá phòng", "Đánh giá dành cho tài khoản sinh viên đã từng thuê phòng.", "Đóng");
                }
                return;
            }

            var stayed = await shell.DisplayAlertAsync("Đánh giá phòng",
                "Bạn xác nhận đã từng thuê và ở tại phòng này?", "Xác nhận", "Hủy");
            if (!stayed) return;

            string[] choices = ["★☆☆☆☆ · 1 sao", "★★☆☆☆ · 2 sao", "★★★☆☆ · 3 sao", "★★★★☆ · 4 sao", "★★★★★ · 5 sao"];
            var choice = await shell.DisplayActionSheetAsync(room.Title, "Hủy", null, choices);
            var stars = Array.IndexOf(choices, choice) + 1;
            if (stars == 0) return;

            var comment = await shell.DisplayPromptAsync("Viết nhận xét", "Chia sẻ trải nghiệm ở phòng này.",
                accept: "Gửi đánh giá", cancel: "Hủy", maxLength: 500);
            if (comment is null) return;
            if (string.IsNullOrWhiteSpace(comment))
            {
                await shell.DisplayAlertAsync("Đánh giá phòng", "Hãy viết nhận xét trước khi gửi.", "Đóng");
                return;
            }

            try
            {
                var rating = await _reviews.SaveAsync(room.Id, stars, comment.Trim());
                _ratings[room.Id] = (rating.Average, rating.Count);
                LatestReview = rating;
                OnPropertyChanged(nameof(SelectedRatingLabel));
                if (SelectedRoom?.Id == room.Id) LatestComment = $"★ {stars}/5 · {comment.Trim()}";
                await shell.DisplayAlertAsync("Đánh giá phòng", "Đã lưu đánh giá của bạn.", "Đóng");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not save the review for room {RoomId}.", room.Id);
                await shell.DisplayAlertAsync("Đánh giá phòng", "Chưa lưu được đánh giá. Hãy thử lại.", "Đóng");
            }
        }

        [RelayCommand]
        private async Task LocateAsync()
        {
            LocationStatus = "Đang xác định vị trí…";
            try
            {
                var request = new GeolocationRequest(GeolocationAccuracy.High, TimeSpan.FromSeconds(12));
                var location = await _geolocation.GetLocationAsync(request);
                if (location is null)
                {
                    LocationStatus = "Chưa xác định được vị trí. Hãy thử lại.";
                    return;
                }

                DismissPreviewCard();
                UserLocation = location;
                LocationStatus = string.Empty;
            }
            catch (PermissionException)
            {
                LocationStatus = "Hãy cấp quyền vị trí cho ứng dụng trong cài đặt thiết bị.";
            }
            catch (FeatureNotEnabledException)
            {
                LocationStatus = "Hãy bật dịch vụ vị trí trên thiết bị rồi thử lại.";
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not get the device location for the campus map.");
                LocationStatus = "Chưa xác định được vị trí. Hãy thử lại.";
            }
        }

        [RelayCommand]
        public async Task InitializeAsync()
        {
            if (IsBusy) return;
            await LoadMapAsync();
        }

        [RelayCommand]
        public async Task ReloadAsync() => await LoadMapAsync();

        public async Task OnPinTappedAsync(int roomId)
        {
            var room = _loadedRooms.FirstOrDefault(r => r.Id == roomId);
            if (room is null) return;

            SelectedRoom = room;
            LatestComment = string.Empty;
            IsPreviewCardVisible = true;
            try
            {
                var review = await _reviews.GetLatestAsync(roomId);
                if (SelectedRoom?.Id == roomId && review is not null)
                    LatestComment = $"★ {review.Stars}/5 · {review.Comment}";
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not load the latest review for room {RoomId}.", roomId);
            }
        }

        [RelayCommand]
        public void DismissPreviewCard()
        {
            IsPreviewCardVisible = false;
            SelectedRoom = null;
            LatestComment = string.Empty;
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
            IsBusy = true;
            HasError = false;
            StatusMessage = "Đang tải bản đồ…";

            try
            {
                var cards = (await LoadAllVerifiedRoomsAsync()).DistinctBy(card => card.Id).ToArray();
                _loadedRooms = cards.Select(card => card.ToRoom()).ToArray();
                _labels = cards.ToDictionary(card => card.Id, card => card.Labels);
                _utilities = cards.ToDictionary(card => card.Id, card => string.Join(" · ", new[]
                {
                    string.IsNullOrWhiteSpace(card.Electricity) ? "" : $"Điện: {card.Electricity}",
                    string.IsNullOrWhiteSpace(card.Water) ? "" : $"Nước: {card.Water}"
                }.Where(value => value.Length != 0)));

                _ratings = await LoadRatingsAsync();
                var directions = await ReadMapScriptAsync("map/directions.js");
                var nearbyPlaces = await ReadMapScriptAsync("map/search/places.js");
                var areaSearch = await ReadMapScriptAsync("map/search/area.js");
                var vietnamSearch = await ReadMapScriptAsync("map/search/vietnam.js");
                var html = _mapService.BuildMapHtml(
                    _loadedRooms, _ratings, directions, _labels, nearbyPlaces, areaSearch, vietnamSearch, showCampusMarker: false);
                MapHtmlSource = new HtmlWebViewSource { Html = html, BaseUrl = ApiEndpoint.BaseAddress.AbsoluteUri };

                var count = _loadedRooms.Count;
                StatusMessage = $"Đã tải {count} phòng trọ đã xác thực.";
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

        private static async Task<string> ReadMapScriptAsync(string path)
        {
            using var stream = await FileSystem.OpenAppPackageFileAsync(path);
            using var reader = new StreamReader(stream);
            return await reader.ReadToEndAsync();
        }

        private async Task<Dictionary<int, (double Average, int Count)>> LoadRatingsAsync()
        {
            try
            {
                var summaries = await _reviews.GetSummariesAsync(_loadedRooms.Select(room => room.Id));
                return summaries.ToDictionary(rating => rating.RoomId, rating => (rating.Average, rating.Count));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not load room ratings for the campus map.");
                return [];
            }
        }

        /// <summary>
        /// US06 AC1: pins for ALL verified rooms, so read every page (the API returns at most
        /// <see cref="PageSize"/> rooms per call) until a page comes back short.
        /// </summary>
        private async Task<IReadOnlyList<MapRoomCard>> LoadAllVerifiedRoomsAsync()
        {
            var all = new List<MapRoomCard>();
            for (int pageIndex = 0; pageIndex < MaxPages; pageIndex++)
            {
                var page = await _rooms.ListAsync(pageIndex, PageSize);
                all.AddRange(page);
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
