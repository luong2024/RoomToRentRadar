
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.Controls;
using RoomToRentRadar.Abstractions.Rooms;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.Features.Rooms
{
    public partial class RoomDetailPageModel : ObservableObject, IQueryAttributable
    {
        private readonly IRoomListingRepository _roomRepository;

        [ObservableProperty]
        public partial RoomListing? Room { get; set; }

        [ObservableProperty]
        public partial bool IsBusy { get; set; }

        [ObservableProperty]
        public partial string ErrorMessage { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string StatusText { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string MonthlyRentText { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string DepositText { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string AreaText { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string AmenitiesText { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string DistanceText { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string VerifiedText { get; set; } = string.Empty;
        [ObservableProperty]
        public partial string QuietHoursText { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string GuestPolicyText { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string CookingRulesText { get; set; } = string.Empty;

         [ObservableProperty]
        public partial string ParkingRulesText { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string UpdatedAtText { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string StatusColor { get; set; } = "#808080";

        public RoomDetailPageModel(IRoomListingRepository roomRepository)
        {
            _roomRepository = roomRepository;
        }

        public void ApplyQueryAttributes(IDictionary<string, object> query)
        {
            if (query.TryGetValue("roomId", out var value) &&
                int.TryParse(Convert.ToString(value), out int roomId) &&
                roomId > 0)
            {
                _ = LoadRoomAsync(roomId);
            }
            else
            {
                ErrorMessage = "KhĂ´ng tĂ¬m tháº¥y mĂ£ phĂ²ng há»£p lá»‡.";
            }
        }

        [RelayCommand]
        public async Task LoadRoomAsync(int roomId)
        {
            if (IsBusy)
                return;

            try
            {
                IsBusy = true;
                ErrorMessage = string.Empty;

                Room = await _roomRepository.GetByIdAsync(roomId);

                if (Room == null)
                {
                    ErrorMessage = "KhĂ´ng tĂ¬m tháº¥y thĂ´ng tin phĂ²ng.";
                    return;
                }

                UpdateDisplayProperties();
            }
            catch (Exception ex)
            {
                ErrorMessage = $"KhĂ´ng thá»ƒ táº£i thĂ´ng tin phĂ²ng: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void UpdateDisplayProperties()
        {
            if (Room == null)
                return;

            var culture = new CultureInfo("vi-VN");

            MonthlyRentText = Room.MonthlyRent.ToString("N0", culture) + " Ä‘/thĂ¡ng";
            DepositText = Room.Deposit.ToString("N0", culture) + " Ä‘";
            AreaText = Room.Area.ToString("0.##", culture) + " mÂ²";

            AmenitiesText = string.IsNullOrWhiteSpace(Room.AmenitiesCsv)
                ? "ChÆ°a cáº­p nháº­t tiá»‡n Ă­ch"
                : Room.AmenitiesCsv.Replace(",", " â€¢ ");

            DistanceText = Room.DistanceToCampusKm.ToString("0.##", culture) + " km Ä‘áº¿n ICTU";

            VerifiedText = Room.IsVerified ? "ÄĂ£ xĂ¡c minh" : "ChÆ°a xĂ¡c minh";
            QuietHoursText = DisplayOrFallback(Room.QuietHours);
            GuestPolicyText = DisplayOrFallback(Room.GuestPolicy);
            CookingRulesText = DisplayOrFallback(Room.CookingRules);
            ParkingRulesText = DisplayOrFallback(Room.ParkingRules);
                UpdatedAtText = string.IsNullOrWhiteSpace(Room.UpdatedAt)
                    ? "ChÆ°a cáº­p nháº­t"
                    : $"Cáº­p nháº­t láº§n cuá»‘i: {Room.UpdatedAt}";

            switch (Room.Status)
            {
                case "Available":
                    StatusText = "Äang cho thuĂª";
                    StatusColor = "#2E9D62";
                    break;

                case "PendingReview":
                    StatusText = "Äang chá» duyá»‡t";
                    StatusColor = "#E5A000";
                    break;

                case "Unavailable":
                    StatusText = "ÄĂ£ háº¿t phĂ²ng";
                    StatusColor = "#D9534F";
                    break;

                default:
                    StatusText = "ChÆ°a xĂ¡c Ä‘á»‹nh";
                    StatusColor = "#808080";
                    break;
            }
        }
        private static string DisplayOrFallback(string? value)
        {
            return string.IsNullOrWhiteSpace(value) || value.Trim() == "..."
                ? "Chưa cập nhật"
                : value.Trim();
        }
    }
}
