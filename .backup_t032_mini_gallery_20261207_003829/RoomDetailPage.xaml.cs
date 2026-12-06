using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.ApplicationModel.Communication;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Storage;

namespace RoomToRentRadar.Pages
{
    public partial class RoomDetailPage : ContentPage
    {
        private const string AuthTokenKey = "auth_token";

        private string _ownerPhone = "0912345678";
        private string _roomTitle = "Phòng khép kín ban công thoáng sát cổng chính ICTU";
        private string _roomAddress = "Ngõ 12 Đường Z115, Quyết Thắng, Thái Nguyên";
        private string _priceText = "1.500.000 đ / tháng";
        private double _lat = 21.586120;
        private double _lng = 105.805410;
        private bool _isSaved;

        public RoomDetailPage()
        {
            InitializeComponent();
        }

        public RoomDetailPage(object roomItem)
            : this()
        {
            if (roomItem != null)
            {
                BindingContext = roomItem;
                ApplyRoomItem(roomItem);
            }
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            if (BindingContext != null)
            {
                ApplyRoomItem(BindingContext);
            }
            await RefreshContactAccessAsync();
        }

        private void ApplyRoomItem(object item)
        {
            var type = item.GetType();
            string? title = GetProp<string>(type, item, "Title");
            string? roomType = GetProp<string>(type, item, "RoomType");
            string? address = GetProp<string>(type, item, "AddressDetail") ?? GetProp<string>(type, item, "Area");
            string? priceText = GetProp<string>(type, item, "PriceText");
            double? areaSqm = GetProp<double?>(type, item, "AreaSquareMeters");
            double? distKm = GetProp<double?>(type, item, "DistanceToIctuKm");
            bool? isAvailable = GetProp<bool?>(type, item, "IsAvailable");
            bool? isIctuApproved = GetProp<bool?>(type, item, "IsIctuApproved");
            string? ictuNote = GetProp<string>(type, item, "IctuApprovalNote");
            string? ownerPhone = GetProp<string>(type, item, "OwnerPhone");
            bool? saved = GetProp<bool?>(type, item, "IsSaved");

            if (!string.IsNullOrWhiteSpace(title))
            {
                _roomTitle = title;
                RoomTitleLabel.Text = title;
            }

            if (!string.IsNullOrWhiteSpace(roomType))
            {
                RoomTypeBadgeLabel.Text = roomType;
            }

            if (!string.IsNullOrWhiteSpace(address))
            {
                _roomAddress = address;
                RoomAddressLabel.Text = address;
            }

            if (!string.IsNullOrWhiteSpace(priceText))
            {
                _priceText = priceText;
                PriceMainLabel.Text = $"Giá thuê: {priceText}";
            }

            if (areaSqm.HasValue && areaSqm.Value > 0)
            {
                AreaValueLabel.Text = $"{areaSqm.Value:0} m²";
            }

            if (distKm.HasValue)
            {
                Highlight1Label.Text = $"📍 Cách cổng ICTU khoảng {distKm.Value:0.0} km, thuận tiện di chuyển đi học mỗi ngày";
            }

            if (isAvailable.HasValue)
            {
                string statusText = isAvailable.Value ? "Còn phòng trống" : "Chưa có người thuê";
                VacancyPillLabel.Text = statusText;
                AreaStatusLabel.Text = statusText;
                VacancyPillBorder.BackgroundColor = isAvailable.Value ? Color.FromArgb("#10B981") : Color.FromArgb("#F59E0B");
            }

            if (isIctuApproved.HasValue)
            {
                IctuApprovalBadgeLabel.Text = isIctuApproved.Value
                    ? $"✓ Đã duyệt ICTU{(string.IsNullOrWhiteSpace(ictuNote) ? "" : $" — {ictuNote}")}"
                    : $"⚠ Chưa duyệt ICTU{(string.IsNullOrWhiteSpace(ictuNote) ? "" : $" — {ictuNote}")}";
                IctuApprovalBadgeLabel.TextColor = isIctuApproved.Value
                    ? Color.FromArgb("#A7F3D0")
                    : Color.FromArgb("#FDE68A");
            }

            if (!string.IsNullOrWhiteSpace(ownerPhone))
            {
                _ownerPhone = ownerPhone;
            }

            if (saved.HasValue)
            {
                _isSaved = saved.Value;
                FavoriteActionBtn.Text = _isSaved ? "♥" : "♡";
            }
        }

        private static T? GetProp<T>(Type type, object instance, string propName)
        {
            var prop = type.GetProperty(propName);
            if (prop == null)
            {
                return default;
            }

            object? val = prop.GetValue(instance);
            if (val == null)
            {
                return default;
            }

            if (val is T typed)
            {
                return typed;
            }

            try
            {
                return (T)Convert.ChangeType(val, Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T), CultureInfo.InvariantCulture);
            }
            catch
            {
                return default;
            }
        }

        private async Task<bool> IsAuthenticatedAsync()
        {
            try
            {
                string? token = await SecureStorage.Default.GetAsync(AuthTokenKey);
                return !string.IsNullOrWhiteSpace(token);
            }
            catch
            {
                return false;
            }
        }

        private string MaskPhoneNumber(string? rawPhone, bool isAuthenticated)
        {
            if (string.IsNullOrWhiteSpace(rawPhone))
            {
                return "Chưa cập nhật số điện thoại";
            }

            if (isAuthenticated)
            {
                return rawPhone.Trim();
            }

            string digits = new string(rawPhone.Where(char.IsDigit).ToArray());
            if (digits.Length <= 4)
            {
                return "****";
            }

            string prefix = digits.Substring(0, Math.Min(3, digits.Length - 2));
            string suffix = digits.Substring(digits.Length - 2);
            return $"{prefix}****{suffix} (Đăng nhập để xem đầy đủ)";
        }

        private async Task RefreshContactAccessAsync()
        {
            bool authenticated = await IsAuthenticatedAsync();
            OwnerPhoneLabel.Text = $"SĐT chủ trọ: {MaskPhoneNumber(_ownerPhone, authenticated)}";
        }

        private async Task CallOwnerPhoneAsync(string? rawPhone)
        {
            if (string.IsNullOrWhiteSpace(rawPhone))
            {
                await DisplayAlertAsync("Thông báo", "Không có số điện thoại chủ trọ.", "OK");
                return;
            }

            if (!await IsAuthenticatedAsync())
            {
                await DisplayAlertAsync("Yêu cầu đăng nhập", "Vui lòng đăng nhập để gọi cho chủ trọ.", "OK");
                return;
            }

            string cleanPhone = new string(rawPhone.Where(c => char.IsDigit(c) || c == '+').ToArray());
            if (!string.IsNullOrWhiteSpace(cleanPhone) && PhoneDialer.Default.IsSupported)
            {
                PhoneDialer.Default.Open(cleanPhone);
            }
            else
            {
                await DisplayAlertAsync("Liên hệ chủ trọ", $"Số điện thoại: {rawPhone}", "OK");
            }
        }

        private async Task CopyOwnerPhoneAsync(string? rawPhone)
        {
            if (string.IsNullOrWhiteSpace(rawPhone))
            {
                await DisplayAlertAsync("Thông báo", "Không có số điện thoại để sao chép.", "OK");
                return;
            }

            if (!await IsAuthenticatedAsync())
            {
                await DisplayAlertAsync("Yêu cầu đăng nhập", "Vui lòng đăng nhập để sao chép số điện thoại chủ trọ.", "OK");
                return;
            }

            await Clipboard.Default.SetTextAsync(rawPhone.Trim());
            await DisplayAlertAsync("Đã sao chép", "Đã sao chép số điện thoại chủ trọ vào bộ nhớ tạm.", "OK");
        }

        private async void OnCallOwnerClicked(object? sender, EventArgs e)
        {
            await CallOwnerPhoneAsync(_ownerPhone);
        }

        private async void OnCopyOwnerPhoneClicked(object? sender, EventArgs e)
        {
            await CopyOwnerPhoneAsync(_ownerPhone);
        }

        private async void OnToggleSaveClicked(object? sender, EventArgs e)
        {
            _isSaved = !_isSaved;
            FavoriteActionBtn.Text = _isSaved ? "♥" : "♡";
            await DisplayAlertAsync("Thông báo", _isSaved ? "Đã lưu phòng vào danh sách yêu thích." : "Đã bỏ lưu phòng.", "OK");
        }

        private async void OnShareRoomClicked(object? sender, EventArgs e)
        {
            await Clipboard.Default.SetTextAsync($"{_roomTitle} - {_roomAddress} ({_priceText})");
            await DisplayAlertAsync("Chia sẻ", "Đã sao chép liên kết/thông tin phòng để chia sẻ.", "OK");
        }

        private async void OnExportRoomClicked(object? sender, EventArgs e)
        {
            await DisplayAlertAsync("Xuất thông tin", $"Đã chuẩn bị bản tóm tắt cho: {_roomTitle}", "OK");
        }

        private async void OnOpen360VideoClicked(object? sender, EventArgs e)
        {
            await DisplayAlertAsync("Video review 360°", $"Đang mở chế độ xem 360° cho: {_roomTitle}", "OK");
        }

        private async void OnOpenMapClicked(object? sender, EventArgs e)
        {
            try
            {
                var uri = new Uri($"https://www.google.com/maps/search/?api=1&query={_lat.ToString(CultureInfo.InvariantCulture)},{_lng.ToString(CultureInfo.InvariantCulture)}");
                await Launcher.Default.OpenAsync(uri);
            }
            catch
            {
                await DisplayAlertAsync("Bản đồ", $"Tọa độ: {_lat:0.000000}, {_lng:0.000000}", "OK");
            }
        }
    }
}