using System;
using System.Collections.Generic;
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

        private readonly List<string> _photos = new()
        {
            "room_real_1.jpg",
            "room_real_2.jpg",
            "room_real_3.jpg",
            "room_real_4.jpg",
            "room_real_5.jpg"
        };

        private int _currentPhotoIndex;
        private string _ownerName = "Chủ phòng";
        private string _ownerPhone = "0912345678";
        private string _roomTitle = "Phòng trọ gần cổng ICTU";
        private string _roomAddress = "Ngõ 12 Đường Z115, Quyết Thắng, Thái Nguyên";
        private string _priceText = "1.800.000 đ/tháng";
        private double _lat = 21.586120;
        private double _lng = 105.805410;
        private bool _isSaved;

        public RoomDetailPage()
        {
            InitializeComponent();
            UpdateGalleryPhoto(0);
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
            string? address = GetProp<string>(type, item, "AddressDetail") ?? GetProp<string>(type, item, "Area");
            string? priceText = GetProp<string>(type, item, "PriceText");
            double? areaSqm = GetProp<double?>(type, item, "AreaSquareMeters");
            double? distKm = GetProp<double?>(type, item, "DistanceToIctuKm");
            string? desc = GetProp<string>(type, item, "Description");
            string? ownerName = GetProp<string>(type, item, "OwnerName");
            string? ownerPhone = GetProp<string>(type, item, "OwnerPhone");
            bool? isIctuApproved = GetProp<bool?>(type, item, "IsIctuApproved");
            bool? saved = GetProp<bool?>(type, item, "IsSaved");

            var photoList = GetProp<List<string>>(type, item, "PhotoSources");
            if (photoList != null && photoList.Count > 0)
            {
                _photos.Clear();
                _photos.AddRange(photoList);
                UpdateGalleryPhoto(0);
            }

            if (!string.IsNullOrWhiteSpace(title))
            {
                _roomTitle = title;
                RoomTitleLabel.Text = title;
            }

            if (!string.IsNullOrWhiteSpace(address))
            {
                _roomAddress = address;
                AddressDetailLabel.Text = address;
            }

            if (!string.IsNullOrWhiteSpace(priceText))
            {
                _priceText = priceText;
                PriceMainLabel.Text = priceText;
            }

            if (distKm.HasValue)
            {
                string areaPart = areaSqm.HasValue && areaSqm.Value > 0 ? $" • {areaSqm.Value:0} m²" : string.Empty;
                DistanceSubLabel.Text = $"📍 Cách cổng trường ICTU chỉ {distKm.Value:0.0} km{areaPart}";
                DistanceDetailLabel.Text = $"Khoảng cách tới ICTU: {distKm.Value:0.0} km (~ 5 phút di chuyển)";
            }

            if (!string.IsNullOrWhiteSpace(desc))
            {
                DescriptionLabel.Text = desc;
            }

            if (!string.IsNullOrWhiteSpace(ownerName))
            {
                _ownerName = ownerName;
                OwnerNameLabel.Text = ownerName;
            }

            if (!string.IsNullOrWhiteSpace(ownerPhone))
            {
                _ownerPhone = ownerPhone;
            }

            if (isIctuApproved.HasValue)
            {
                IctuStatusLabel.Text = isIctuApproved.Value ? "Đã duyệt ICTU" : "Chưa duyệt ICTU";
                IctuStatusLabel.TextColor = isIctuApproved.Value ? Color.FromArgb("#0D9488") : Color.FromArgb("#D97706");
                VerifierStatusTitleLabel.Text = isIctuApproved.Value
                    ? "✓ Người đăng tin & khu trọ đã duyệt ICTU"
                    : "⚠ Khu trọ đang chờ xác duyệt ICTU";
            }

            if (saved.HasValue)
            {
                _isSaved = saved.Value;
                UpdateSaveButtons();
            }
        }

        private void UpdateGalleryPhoto(int index)
        {
            if (_photos.Count == 0)
            {
                return;
            }

            _currentPhotoIndex = ((index % _photos.Count) + _photos.Count) % _photos.Count;
            MainGalleryImage.Source = _photos[_currentPhotoIndex];
            PhotoCounterLabel.Text = $"{_currentPhotoIndex + 1}/{_photos.Count}";
        }

        private void OnPrevPhotoClicked(object? sender, EventArgs e)
        {
            UpdateGalleryPhoto(_currentPhotoIndex - 1);
        }

        private void OnNextPhotoClicked(object? sender, EventArgs e)
        {
            UpdateGalleryPhoto(_currentPhotoIndex + 1);
        }

        private void UpdateSaveButtons()
        {
            TopSaveBtn.Text = _isSaved ? "♥" : "♡";
            BottomSaveBtn.Text = _isSaved ? "♥ Đã lưu" : "♡ Lưu";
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
            OwnerPhoneLabel.Text = authenticated
                ? $"SĐT chủ trọ ({_ownerName}): {MaskPhoneNumber(_ownerPhone, true)}"
                : $"Số điện thoại ({MaskPhoneNumber(_ownerPhone, false)}) đã được ẩn để bảo vệ quyền riêng tư.";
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
            UpdateSaveButtons();
            await DisplayAlertAsync("Thông báo", _isSaved ? "Đã lưu phòng vào danh sách yêu thích." : "Đã bỏ lưu phòng.", "OK");
        }

        private async void OnShareRoomClicked(object? sender, EventArgs e)
        {
            await Clipboard.Default.SetTextAsync($"{_roomTitle} - {_roomAddress} ({_priceText})");
            await DisplayAlertAsync("Chia sẻ", "Đã sao chép thông tin phòng để chia sẻ.", "OK");
        }

        private async void OnSendMessageClicked(object? sender, EventArgs e)
        {
            string? msg = await DisplayPromptAsync(
                $"Nhắn tin với {_ownerName}",
                $"Tin nhắn của bạn về \"{_roomTitle}\" sẽ được bảo mật:",
                "Gửi",
                "Hủy",
                "Cho mình hỏi phòng còn trống không ạ?");

            if (!string.IsNullOrWhiteSpace(msg))
            {
                await DisplayAlertAsync("Đã gửi tin nhắn", $"Đã gửi tới {_ownerName}: \"{msg.Trim()}\"", "OK");
            }
        }

        private async void OnReportRoomClicked(object? sender, EventArgs e)
        {
            string? reason = await DisplayActionSheetAsync(
                "Báo cáo tin đăng",
                "Hủy",
                null,
                "Thông tin không chính xác",
                "Có dấu hiệu lừa đảo",
                "Hình ảnh không phù hợp",
                "Khác");

            if (!string.IsNullOrWhiteSpace(reason) && reason != "Hủy")
            {
                await DisplayAlertAsync("Đã gửi báo cáo", $"Cảm ơn bạn đã báo cáo lý do: {reason}. Thông tin được bảo mật.", "OK");
            }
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
                await DisplayAlertAsync("Bản đồ", $"Địa chỉ: {_roomAddress}", "OK");
            }
        }

        private async void OnBackClicked(object? sender, EventArgs e)
        {
            if (Navigation?.ModalStack?.Count > 0)
            {
                await Navigation.PopModalAsync();
            }
            else if (Navigation?.NavigationStack?.Count > 1)
            {
                await Navigation.PopAsync();
            }
            else if (Shell.Current != null)
            {
                await Shell.Current.GoToAsync("..");
            }
        }
    }
}