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
        private static int _totalWebsiteVisits = 1248;

        private readonly List<string> _photos = new()
        {
            "real_qt_1.jpg", "real_qt_2.jpg", "detail_qt_room.jpg", "rev_qt_1.jpg", "room_real_1.jpg"
        };

        private int _currentPhotoIndex;
        private int _camAngle360;
        private bool _reviewsExpanded;
        private bool _isSaved;
        private int _roomPageViews = 342;

        private string _ownerName = "Cô Lan";
        private string _ownerPhone = "0912345678";
        private string _ownerSince = "Hoạt động từ năm 2019";
        private string _ownerTransparencyNote = "Chủ nhà trực tiếp quản lý tại Quyết Thắng; niêm yết rõ giá phòng, công tơ điện 3.500đ/kWh, nước 70.000đ/người/tháng, cọc 1 tháng.";
        private string _reviewHighlight = "Khách thuê review: Phòng có ban công thoáng mát, chủ nhà hỗ trợ nhanh khi có sự cố.";
        private string _roomTitle = "Khu trọ Quyết Thắng - Phòng ban công thoáng";
        private string _roomAddress = "Số 18, Ngõ 142 đường Quyết Thắng, TP. Thái Nguyên";
        private string _roomArea = "Quyết Thắng, TP. Thái Nguyên";
        private string _roomType = "Phòng trọ";
        private string _priceText = "2.400.000 đ/tháng";
        private double _areaSqm = 24;
        private double _distKm = 0.8;
        private double _lat = 21.586120;
        private double _lng = 105.805410;

        public RoomDetailPage()
        {
            InitializeComponent();
            _totalWebsiteVisits += 1;
            AttachReviewAndThumbGestures();
            UpdateGalleryPhoto(0);
            ApplyCam360Angle(0, syncPhotoIndex: false);
            UpdateWebsiteVisitsLabel();
        }

        public RoomDetailPage(object roomItem)
            : this()
        {
            if (roomItem != null)
            {
                BindingContext = roomItem;
                ApplyRoomItem(roomItem);
                UpdateWebsiteVisitsLabel();
            }
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            if (BindingContext != null)
            {
                ApplyRoomItem(BindingContext);
                UpdateWebsiteVisitsLabel();
            }
            await RefreshContactAccessAsync();
        }

        private void UpdateWebsiteVisitsLabel()
        {
            WebsiteVisitsBadgeLabel.Text = $"🌐 {_totalWebsiteVisits:N0} lượt ghé xem trang • Phòng: {_roomPageViews:N0} lượt";
        }

        private static string GetAmenityIcon(string amenity)
        {
            return amenity.Trim().ToLowerInvariant() switch
            {
                var s when s.Contains("điều hòa") => "❄️",
                var s when s.Contains("nóng lạnh") => "🚿",
                var s when s.Contains("máy giặt") => "🧺",
                var s when s.Contains("wifi") => "📶",
                var s when s.Contains("để xe") => "🛵",
                var s when s.Contains("gác") => "🪜",
                var s when s.Contains("giường") => "🛏️",
                var s when s.Contains("an ninh") => "🛡️",
                _ => "✨"
            };
        }

        private static string GetCam360DirectionName(int angle)
        {
            int norm = ((angle % 360) + 360) % 360;
            if (norm < 90) return "Toàn cảnh phòng";
            if (norm < 180) return "Góc giường & bàn học";
            if (norm < 270) return "Góc bếp & cửa sổ";
            return "Góc vệ sinh & lối ra vào";
        }

        private void ApplyCam360Angle(int angle, bool syncPhotoIndex = true)
        {
            _camAngle360 = ((angle % 360) + 360) % 360;
            string dirName = GetCam360DirectionName(_camAngle360);
            Cam360AngleLabel.Text = $"🎥 Cam 360° • {_camAngle360}° {dirName}";

            if (Math.Abs(Cam360Slider.Value - _camAngle360) > 0.5)
            {
                Cam360Slider.Value = _camAngle360;
            }

            if (syncPhotoIndex && _photos.Count > 0)
            {
                int sectorIndex = (_camAngle360 / 90) % _photos.Count;
                UpdateGalleryPhoto(sectorIndex);
            }
        }

        private void OnRotate360LeftClicked(object? sender, EventArgs e) => ApplyCam360Angle(_camAngle360 - 90);
        private void OnRotate360RightClicked(object? sender, EventArgs e) => ApplyCam360Angle(_camAngle360 + 90);

        private void OnCam360SliderChanged(object? sender, ValueChangedEventArgs e)
        {
            int rounded = (int)Math.Round(e.NewValue);
            ApplyCam360Angle(rounded);
        }

        private void AttachReviewAndThumbGestures()
        {
            var reviewTap = new TapGestureRecognizer();
            reviewTap.Tapped += (_, _) =>
            {
                _reviewsExpanded = !_reviewsExpanded;
                ReviewBreakdownPanel.IsVisible = _reviewsExpanded;
                RatingExpandArrowLabel.Text = _reviewsExpanded ? "▴" : "▾";
            };
            RatingHeaderCard.GestureRecognizers.Add(reviewTap);

            Image[] thumbs = { Thumb0, Thumb1, Thumb2, Thumb3, Thumb4 };
            for (int i = 0; i < thumbs.Length; i++)
            {
                int idx = i;
                var tap = new TapGestureRecognizer();
                tap.Tapped += (_, _) => UpdateGalleryPhoto(idx);
                thumbs[i].GestureRecognizers.Add(tap);
            }
        }

        private void ApplyRoomItem(object item)
        {
            var type = item.GetType();
            string? title = GetProp<string>(type, item, "Title");
            string? area = GetProp<string>(type, item, "Area");
            string? address = GetProp<string>(type, item, "AddressDetail") ?? area;
            string? priceText = GetProp<string>(type, item, "PriceText");
            double? areaSqm = GetProp<double?>(type, item, "AreaSquareMeters");
            double? distKm = GetProp<double?>(type, item, "DistanceToIctuKm");
            int? views = GetProp<int?>(type, item, "PageViews");
            string? roomType = GetProp<string>(type, item, "RoomType");
            string? desc = GetProp<string>(type, item, "Description");
            string? ownerName = GetProp<string>(type, item, "OwnerName");
            string? ownerPhone = GetProp<string>(type, item, "OwnerPhone");
            string? ownerSince = GetProp<string>(type, item, "OwnerSince");
            string? ownerNote = GetProp<string>(type, item, "OwnerTransparencyNote");
            string? reviewHighlight = GetProp<string>(type, item, "ReviewHighlight");
            bool? isIctuApproved = GetProp<bool?>(type, item, "IsIctuApproved");
            bool? saved = GetProp<bool?>(type, item, "IsSaved");
            var amenities = GetProp<List<string>>(type, item, "Amenities");
            var photos = GetProp<List<string>>(type, item, "PhotoSources");

            if (photos != null && photos.Count > 0)
            {
                _photos.Clear();
                foreach (var p in photos)
                {
                    _photos.Add(p);
                }
                while (_photos.Count < 5)
                {
                    _photos.Add(photos[_photos.Count % photos.Count]);
                }

                Thumb0.Source = _photos[0];
                Thumb1.Source = _photos[1];
                Thumb2.Source = _photos[2];
                Thumb3.Source = _photos[3];
                Thumb4.Source = _photos[4];
                UpdateGalleryPhoto(0);
            }

            if (!string.IsNullOrWhiteSpace(title))
            {
                _roomTitle = title;
                RoomTitleLabel.Text = title;
            }

            if (!string.IsNullOrWhiteSpace(area))
            {
                _roomArea = area;
            }

            if (!string.IsNullOrWhiteSpace(address))
            {
                _roomAddress = address;
                AddressDetailLabel.Text = $"📍 {address}";
            }

            if (!string.IsNullOrWhiteSpace(priceText))
            {
                _priceText = priceText;
                PriceMainLabel.Text = priceText;
            }

            if (areaSqm.HasValue && areaSqm.Value > 0)
            {
                _areaSqm = areaSqm.Value;
            }

            if (distKm.HasValue)
            {
                _distKm = distKm.Value;
            }

            if (views.HasValue && views.Value > 0)
            {
                _roomPageViews = views.Value;
            }

            if (!string.IsNullOrWhiteSpace(roomType))
            {
                _roomType = roomType;
            }

            RoomMetaChipLabel.Text = $"{_roomType} • {_areaSqm:0} m² • Cách ICTU {_distKm:0.0} km";

            if (!string.IsNullOrWhiteSpace(desc))
            {
                DescriptionLabel.Text = desc;
            }

            if (!string.IsNullOrWhiteSpace(reviewHighlight))
            {
                _reviewHighlight = reviewHighlight;
                PhotoReviewCaptionLabel.Text = reviewHighlight;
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

            if (!string.IsNullOrWhiteSpace(ownerSince))
            {
                _ownerSince = ownerSince;
                OwnerSinceLabel.Text = $"Chủ nhà • {ownerSince} • Khu vực {_roomArea}";
            }

            if (!string.IsNullOrWhiteSpace(ownerNote))
            {
                _ownerTransparencyNote = ownerNote;
                OwnerTransparencyLabel.Text = ownerNote;
            }

            if (isIctuApproved.HasValue)
            {
                bool approved = isIctuApproved.Value;
                IctuStatusLabel.Text = approved ? "Đã duyệt ICTU" : "Chưa duyệt ICTU";
                IctuStatusLabel.TextColor = approved ? Color.FromArgb("#047857") : Color.FromArgb("#B45309");
                IctuBadgeBorder.BackgroundColor = approved ? Color.FromArgb("#ECFDF5") : Color.FromArgb("#FFFBEB");
                IctuBadgeBorder.Stroke = approved ? Color.FromArgb("#A7F3D0") : Color.FromArgb("#FCD34D");
                OwnerVerifyBadgeLabel.Text = approved ? "Đã duyệt ICTU" : "Chưa duyệt ICTU";
            }

            if (amenities != null && amenities.Count > 0)
            {
                AmenitiesWrapLayout.Children.Clear();
                foreach (var a in amenities)
                {
                    var chip = new Border
                    {
                        BackgroundColor = Color.FromArgb("#EFF6FF"),
                        StrokeThickness = 0,
                        Padding = new Thickness(10, 6),
                        Margin = new Thickness(0, 0, 6, 6),
                        StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 10 }
                    };
                    chip.Content = new Label
                    {
                        Text = $"{GetAmenityIcon(a)} {a}",
                        FontSize = 11,
                        FontAttributes = FontAttributes.Bold,
                        TextColor = Color.FromArgb("#1D4ED8")
                    };
                    AmenitiesWrapLayout.Children.Add(chip);
                }
            }

            if (saved.HasValue)
            {
                _isSaved = saved.Value;
                UpdateSaveButtons();
            }
        }

        private async void OnCopyRulesDraftClicked(object? sender, EventArgs e)
        {
            await Clipboard.Default.SetTextAsync(RoomRulesDraftLabel.Text ?? string.Empty);
            await DisplayAlertAsync("Đã sao chép", "Đã sao chép bản thảo quy định phòng trọ.", "OK");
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
            PhotoReviewCaptionLabel.Text = _currentPhotoIndex == 0
                ? _reviewHighlight
                : $"{_reviewHighlight} (Ảnh thực tế {_currentPhotoIndex + 1}/{_photos.Count})";

            Border[] borders = { ThumbBorder0, ThumbBorder1, ThumbBorder2, ThumbBorder3, ThumbBorder4 };
            for (int i = 0; i < borders.Length; i++)
            {
                bool active = i == _currentPhotoIndex;
                borders[i].Stroke = active ? Color.FromArgb("#2563EB") : Color.FromArgb("#E2E8F0");
                borders[i].StrokeThickness = active ? 2 : 1;
            }
        }

        private void UpdateSaveButtons()
        {
            BottomSaveBtn.Text = _isSaved ? "♥ Đã lưu" : "♡ Đã lưu";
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
                return "Chưa cập nhật";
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
                ? $"SĐT: {MaskPhoneNumber(_ownerPhone, true)}"
                : $"SĐT: {MaskPhoneNumber(_ownerPhone, false)}";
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
            await DisplayAlertAsync("Đã sao chép", "Đã sao chép số điện thoại chủ trọ.", "OK");
        }

        private async void OnCallOwnerClicked(object? sender, EventArgs e) => await CallOwnerPhoneAsync(_ownerPhone);
        private async void OnCopyOwnerPhoneClicked(object? sender, EventArgs e) => await CopyOwnerPhoneAsync(_ownerPhone);

        private async void OnToggleSaveClicked(object? sender, EventArgs e)
        {
            _isSaved = !_isSaved;
            UpdateSaveButtons();
            await DisplayAlertAsync("Thông báo", _isSaved ? "Đã lưu phòng." : "Đã bỏ lưu.", "OK");
        }

        private async void OnShareRoomClicked(object? sender, EventArgs e)
        {
            await Clipboard.Default.SetTextAsync($"{_roomTitle} - {_roomAddress} ({_priceText})");
            await DisplayAlertAsync("Đã sao chép", "Đã sao chép thông tin phòng trọ để chia sẻ.", "OK");
        }

        private async void OnSendMessageClicked(object? sender, EventArgs e)
        {
            string? msg = await DisplayPromptAsync(
                $"Tin nhắn tới {_ownerName}",
                $"Phòng: {_roomTitle}",
                "Gửi",
                "Hủy",
                "Cho mình hỏi phòng còn trống không ạ?");

            if (!string.IsNullOrWhiteSpace(msg))
            {
                await DisplayAlertAsync("Đã gửi", $"Đã gửi tin nhắn tới {_ownerName}.", "OK");
            }
        }

        private async void OnReportRoomClicked(object? sender, EventArgs e)
        {
            string? reason = await DisplayActionSheetAsync(
                "Báo cáo tin đăng",
                "Hủy",
                null,
                "Thông tin chưa chính xác",
                "Hình ảnh chưa khớp",
                "Khác");

            if (!string.IsNullOrWhiteSpace(reason) && reason != "Hủy")
            {
                await DisplayAlertAsync("Đã ghi nhận", $"Đã gửi báo cáo: {reason}.", "OK");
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
                await DisplayAlertAsync("Bản đồ", _roomAddress, "OK");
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