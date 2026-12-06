using System.Collections.ObjectModel;
using System.Globalization;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Abstractions.Rooms;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.Features.Rooms
{
    /// <summary>
    /// US03 / T03.2: read-only room detail screen (route "room-detail?roomId={id}").
    /// AC1: description, rent, deposit, area, room type, amenities, address, landlord contact and house rules.
    /// AC2: listing status and last-updated date.
    /// AC3: an unavailable room shows a message and up to <see cref="SimilarRoomLimit"/> similar rooms.
    /// AC4: the landlord phone is masked by the API for guests; the screen offers sign-in instead of calling.
    /// </summary>
    public partial class RoomDetailPageModel : ObservableObject, IQueryAttributable
    {
        public const int SimilarRoomLimit = 3;

        private const string LoadErrorMessage =
            "Không tải được chi tiết phòng. Hãy kiểm tra kết nối mạng rồi thử lại.";
        private const string NotFoundMessage = "Không tìm thấy phòng trọ.";
        private const string UnavailableMessage =
            "Phòng này hiện không còn trống. Bạn có thể tham khảo các phòng tương tự bên dưới.";

        private readonly IRoomListingRepository _listingRepository;
        private readonly ILogger<RoomDetailPageModel> _logger;
        private int _roomId;

        public RoomDetailPageModel(IRoomListingRepository listingRepository, ILogger<RoomDetailPageModel> logger)
        {
            _listingRepository = listingRepository;
            _logger = logger;
        }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasRoom), nameof(IsAvailable), nameof(IsUnavailable), nameof(StatusText),
            nameof(UpdatedAtText), nameof(IsPhoneMasked), nameof(CanCallLandlord), nameof(RulesVersionText))]
        public partial RoomListing? Room { get; set; }

        /// <summary>AC1: amenities split from the API list (stored as CSV in RoomListing).</summary>
        public ObservableCollection<string> Amenities { get; } = new();

        /// <summary>AC3: suggestions shown only when the room is no longer available.</summary>
        public ObservableCollection<RoomListing> SimilarRooms { get; } = new();

        [ObservableProperty]
        public partial bool IsBusy { get; set; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasError))]
        public partial string? ErrorMessage { get; set; }

        public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

        public bool HasRoom => Room is not null;

        // ---- AC2: status + last updated ----

        public bool IsAvailable => Room?.Status == Constants.ListingStatuses.Available;

        public bool IsUnavailable => Room is not null && !IsAvailable;

        public string StatusText => Room?.Status switch
        {
            null => string.Empty,
            Constants.ListingStatuses.Available => "Còn trống",
            Constants.ListingStatuses.PendingReview => "Đang chờ duyệt",
            _ => "Không còn trống",
        };

        public string UpdatedAtText => Room is null ? string.Empty : $"Cập nhật: {FormatDate(Room.UpdatedAt)}";

        // ---- AC3 ----

        public string UnavailableText => UnavailableMessage;

        public bool HasSimilarRooms => SimilarRooms.Count > 0;

        // ---- AC4: masked phone (the API returns e.g. "0912 *** 444" to guests) ----

        public bool IsPhoneMasked => Room is not null && Room.LandlordPhone.Contains('*');

        public bool CanCallLandlord => Room is not null && !IsPhoneMasked && !string.IsNullOrWhiteSpace(Room.LandlordPhone);

        public string RulesVersionText => Room is null ? string.Empty : $"Phiên bản nội quy: {Room.RulesVersion}";

        public void ApplyQueryAttributes(IDictionary<string, object> query)
        {
            if (query.TryGetValue("roomId", out var value)
                && int.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var id))
            {
                _roomId = id;
            }
        }

        /// <summary>Called by the page on appearing (also after signing in, to get the unmasked phone).</summary>
        [RelayCommand]
        public async Task LoadRoomAsync()
        {
            if (IsBusy)
            {
                return;
            }

            try
            {
                IsBusy = true;
                ErrorMessage = null;

                var room = await _listingRepository.GetByIdAsync(_roomId);
                if (room is null)
                {
                    Room = null;
                    ErrorMessage = NotFoundMessage;
                    return;
                }

                Room = room;
                Amenities.Clear();
                foreach (var amenity in room.AmenitiesCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    Amenities.Add(amenity);
                }

                SimilarRooms.Clear();
                if (IsUnavailable)
                {
                    await LoadSimilarRoomsAsync(room);
                }
                OnPropertyChanged(nameof(HasSimilarRooms));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                _logger.LogError(ex, "Could not load room {RoomId}.", _roomId);
                ErrorMessage = ex is HttpRequestException { StatusCode: not null } http && !string.IsNullOrWhiteSpace(http.Message)
                    ? http.Message
                    : LoadErrorMessage;
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task LoadSimilarRoomsAsync(RoomListing room)
        {
            try
            {
                var similar = await _listingRepository.GetSimilarRoomsAsync(room.Id, room.Ward, room.MonthlyRent, SimilarRoomLimit);
                foreach (var item in similar)
                {
                    SimilarRooms.Add(item);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                // The detail itself loaded; missing suggestions should not hide it.
                _logger.LogWarning(ex, "Could not load similar rooms for {RoomId}.", room.Id);
            }
        }

        /// <summary>AC3: opens a suggested room on a new detail page.</summary>
        [RelayCommand]
        public Task OpenSimilarRoomAsync(RoomListing? room) =>
            room is null ? Task.CompletedTask : NavigateAsync($"{Constants.Routes.RoomDetail}?roomId={room.Id}");

        /// <summary>
        /// US04 / T04.2: opens the photo gallery ("Photos") or the 360° viewer ("360") of this room.
        /// The gallery page loads the photos itself and shows a placeholder when there are none.
        /// </summary>
        [RelayCommand]
        public Task OpenGalleryAsync(string? tab)
        {
            if (Room is null)
            {
                return Task.CompletedTask;
            }

            var route = string.Create(CultureInfo.InvariantCulture, $"{Constants.Routes.RoomGallery360}?roomId={Room.Id}");
            return NavigateAsync(tab == PhotoGallery360PageModel.PanoramaTab ? $"{route}&tab={tab}" : route);
        }

        /// <summary>AC4: guests sign in to see the full number.</summary>
        [RelayCommand]
        public Task SignInToSeePhoneAsync() => NavigateAsync(Constants.Routes.Login);

        /// <summary>AC4: only for signed-in users (unmasked number).</summary>
        [RelayCommand]
        public void CallLandlord()
        {
            if (!CanCallLandlord || Room is null)
            {
                return;
            }

            try
            {
                if (PhoneDialer.Default.IsSupported)
                {
                    PhoneDialer.Default.Open(Room.LandlordPhone);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not open the phone dialer.");
                ErrorMessage = "Không mở được ứng dụng gọi điện.";
            }
        }

        private async Task NavigateAsync(string route)
        {
            try
            {
                await Shell.Current.GoToAsync(route);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Navigation to {Route} failed.", route);
                ErrorMessage = "Màn hình này đang được phát triển.";
            }
        }

        private static string FormatDate(string value) =>
            DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date)
                ? date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
                : value;
    }
}
