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
            "img_qt_1.jpg",
            "img_qt_2.jpg",
            "img_gate_1.jpg",
            "img_tl_1.jpg",
            "img_sl_1.jpg"
        };

        private readonly string[] _bioTones = new[]
        {
            "Thân thiện & gần gũi",
            "Minh bạch & chuẩn mực",
            "Hỗ trợ nhanh cho sinh viên"
        };

        private int _currentPhotoIndex;
        private int _bioToneIndex;
        private bool _reviewsExpanded;
        private bool _isSaved;
        private bool _isIctuApproved = true;

        private string _ownerName = "Chủ phòng";
        private string _ownerPhone = "0912345678";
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
            AttachReviewAndThumbGestures();
            UpdateGalleryPhoto(0);
            ComposeAiBio();
        }

        public RoomDetailPage(object roomItem)
            : this()
        {
            if (roomItem != null)
            {
                BindingContext = roomItem;
                ApplyRoomItem(roomItem);
                ComposeAiBio();
            }
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            if (BindingContext != null)
            {
                ApplyRoomItem(BindingContext);
                ComposeAiBio();
            }
            await RefreshContactAccessAsync();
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
            string? roomType = GetProp<string>(type, item, "RoomType");
            string? desc = GetProp<string>(type, item, "Description");
            string? ownerName = GetProp<string>(type, item, "OwnerName");
            string? ownerPhone = GetProp<string>(type, item, "OwnerPhone");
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

            if (!string.IsNullOrWhiteSpace(roomType))
            {
                _roomType = roomType;
            }

            RoomMetaChipLabel.Text = $"{_roomType} • {_areaSqm:0} m² • Cách ICTU {_distKm:0.0} km";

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
                _isIctuApproved = isIctuApproved.Value;
                IctuStatusLabel.Text = _isIctuApproved ? "Đã duyệt ICTU" : "Chưa duyệt ICTU";
                IctuStatusLabel.TextColor = _isIctuApproved ? Color.FromArgb("#047857") : Color.FromArgb("#B45309");
                IctuBadgeBorder.BackgroundColor = _isIctuApproved ? Color.FromArgb("#ECFDF5") : Color.FromArgb("#FFFBEB");
                IctuBadgeBorder.Stroke = _isIctuApproved ? Color.FromArgb("#A7F3D0") : Color.FromArgb("#FCD34D");
                OwnerVerifyBadgeLabel.Text = _isIctuApproved ? "Đã duyệt ICTU" : "Chờ duyệt ICTU";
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
                        Padding = new Thickness(10, 5),
                        Margin = new Thickness(0, 0, 6, 6),
                        StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 10 }
                    };
                    chip.Content = new Label
                    {
                        Text = a,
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

        private void ComposeAiBio()
        {
            string tone = _bioTones[_bioToneIndex % _bioTones.Length];
            string ictuPart = _isIctuApproved
                ? "thuộc diện đã duyệt ICTU"
                : "đang chờ xác duyệt ICTU";

            AiBioTextLabel.Text = (_bioToneIndex % _bioTones.Length) switch
            {
                1 => $"[{tone}] {_ownerName} quản lý {_roomType.ToLowerInvariant()} tại {_roomArea}, {ictuPart}. Giá thuê {_priceText}, thông tin rõ ràng và hỗ trợ hợp đồng minh bạch.",
                2 => $"[{tone}] {_ownerName} cách ICTU {_distKm:0.0} km, luôn sẵn sàng trao đổi lịch xem phòng thực tế và hỗ trợ sinh viên nhanh chóng.",
                _ => $"[{tone}] {_ownerName} chia sẻ không gian {_roomType.ToLowerInvariant()} ({_areaSqm:0} m²) tại {_roomArea}, {ictuPart}, mang lại cảm giác yên tâm và thoải mái khi ở."
            };
        }

        private void OnGenerateAiBioClicked(object? sender, EventArgs e)
        {
            _bioToneIndex = (_bioToneIndex + 1) % _bioTones.Length;
            ComposeAiBio();
        }

        private void OnCycleAiBioToneClicked(object? sender, EventArgs e)
        {
            _bioToneIndex = (_bioToneIndex + 1) % _bioTones.Length;
            ComposeAiBio();
        }

        private async void OnCopyAiBioClicked(object? sender, EventArgs e)
        {
            await Clipboard.Default.SetTextAsync(AiBioTextLabel.Text ?? string.Empty);
            await DisplayAlertAsync("Đã sao chép", "Đã sao chép bio do AI tạo.", "OK");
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

            Border[] borders = { ThumbBorder0, ThumbBorder1, ThumbBorder2, ThumbBorder3, ThumbBorder4 };
            for (int i = 0; i < borders.Length; i++)
            {
                bool active = i == _currentPhotoIndex;
                borders[i].Stroke = active ? Color.FromArgb("#2563EB") : Color.FromArgb("#E2E8F0");
                borders[i].StrokeThickness = active ? 2 : 1;
            }
        }

        private void OnPrevPhotoClicked(object? sender, EventArgs e) => UpdateGalleryPhoto(_currentPhotoIndex - 1);
        private void OnNextPhotoClicked(object? sender, EventArgs e) => UpdateGalleryPhoto(_currentPhotoIndex + 1);

        private void UpdateSaveButtons()
        {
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
            await DisplayAlertAsync("Đã sao chép", "Đã sao chép thông tin phòng.", "OK");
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