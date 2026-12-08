using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Abstractions.Auth;
using RoomToRentRadar.Abstractions.Rooms;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.Features.Auth
{
    public static class AuthRoutes
    {
        public const string StudentDashboard = "student-dashboard";
        public const string LandlordDashboard = "landlord-dashboard";
    }

    /// <summary>
    /// Post-login PageModel for Student (User) and Landlord (Host) dashboards inside Features/Auth.
    /// Supports direct navigation to RoomDetailPage and Landlord room publishing.
    /// </summary>
    public partial class RoleDashboardPageModel : ObservableObject
    {
        private readonly IAuthService _authService;
        private readonly IRoomListingRepository _roomRepository;
        private readonly IErrorHandler _errorHandler;
        private readonly List<RoomListing> _createdHostRooms = new();

        [ObservableProperty]
        public partial bool IsBusy { get; set; }

        [ObservableProperty]
        public partial string UserName { get; set; } = "Người dùng";

        [ObservableProperty]
        public partial string UserEmail { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string UserPhone { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string RoleBadgeText { get; set; } = "Sinh viên ICTU";

        [ObservableProperty]
        public partial int VerifiedRoomCount { get; set; }

        [ObservableProperty]
        public partial int LandlordListingCount { get; set; }

        [ObservableProperty]
        public partial string BiometricBadgeText { get; set; } = "Đã bảo mật bằng SecureStorage";

        [ObservableProperty]
        public partial string CccdBadgeText { get; set; } = string.Empty;

        // Host Quick Publish fields (used when T09.1 PublishListingPage is not yet merged)
        [ObservableProperty]
        public partial bool IsPublishPanelVisible { get; set; }

        [ObservableProperty]
        public partial string NewRoomTitle { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string NewRoomAddress { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string NewRoomWard { get; set; } = "Quyết Thắng";

        [ObservableProperty]
        public partial string NewRoomRentText { get; set; } = "1500000";

        [ObservableProperty]
        public partial string NewRoomDepositText { get; set; } = "1500000";

        [ObservableProperty]
        public partial string NewRoomAreaText { get; set; } = "22";

        [ObservableProperty]
        public partial string NewRoomType { get; set; } = "Phòng khép kín";

        [ObservableProperty]
        public partial string NewRoomDescription { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string PublishFeedbackMessage { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string PublishErrorMessage { get; set; } = string.Empty;

        public bool HasCccdBadge => !string.IsNullOrWhiteSpace(CccdBadgeText);
        public bool HasPublishFeedback => !string.IsNullOrWhiteSpace(PublishFeedbackMessage);
        public bool HasPublishError => !string.IsNullOrWhiteSpace(PublishErrorMessage);
        public bool IsNotBusy => !IsBusy;

        public IReadOnlyList<string> RoomTypes { get; } =
        [
            "Phòng khép kín",
            "Chung cư mini",
            "Ở ghép"
        ];

        public ObservableCollection<RoomListing> QuickRooms { get; } = new();

        public RoleDashboardPageModel(
            IAuthService authService,
            IRoomListingRepository roomRepository,
            IErrorHandler errorHandler)
        {
            _authService = authService;
            _roomRepository = roomRepository;
            _errorHandler = errorHandler;
        }

        partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(IsNotBusy));
        partial void OnCccdBadgeTextChanged(string value) => OnPropertyChanged(nameof(HasCccdBadge));
        partial void OnPublishFeedbackMessageChanged(string value) => OnPropertyChanged(nameof(HasPublishFeedback));
        partial void OnPublishErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasPublishError));

        [RelayCommand]
        public async Task AppearingAsync()
        {
            var user = _authService.CurrentUser;
            if (user is not null)
            {
                UserName = user.FullName;
                UserEmail = user.Email;
                UserPhone = string.IsNullOrWhiteSpace(user.Phone) ? "Chưa cập nhật" : user.Phone;
                RoleBadgeText = string.Equals(user.Role, Constants.UserRoles.Landlord, StringComparison.OrdinalIgnoreCase)
                    ? "Chủ trọ (Host)"
                    : "Sinh viên ICTU";
            }

            var (bioEmail, _) = await BiometricAuthHelper.TryGetSavedCredentialsAsync();
            BiometricBadgeText = string.IsNullOrWhiteSpace(bioEmail)
                ? "Face ID / Vân tay: Chưa liên kết"
                : $"Face ID / Vân tay: Đã liên kết ({bioEmail})";

            await LoadCccdBadgeAsync();
            await LoadRoomsAsync(user);
        }

        private async Task LoadCccdBadgeAsync()
        {
            try
            {
                var verified = await SecureStorage.Default.GetAsync("rtr_cccd_verified");
                var cccd = await SecureStorage.Default.GetAsync("rtr_cccd_number");
                if (verified == "true" && !string.IsNullOrWhiteSpace(cccd) && cccd.Length >= 4)
                {
                    CccdBadgeText = $"CCCD đã xác thực: **** **** {cccd[^4..]}";
                    return;
                }
            }
            catch
            {
                var cccd = Preferences.Default.Get("rtr_cccd_number", string.Empty);
                if (!string.IsNullOrWhiteSpace(cccd) && cccd.Length >= 4)
                {
                    CccdBadgeText = $"CCCD đã xác thực: **** **** {cccd[^4..]}";
                    return;
                }
            }

            CccdBadgeText = string.Empty;
        }

        private async Task LoadRoomsAsync(UserAccount? user)
        {
            if (IsBusy)
                return;

            try
            {
                IsBusy = true;
                var rooms = await _roomRepository.ListVerifiedRoomsAsync(pageIndex: 0, pageSize: 12, sortBy: "DistanceAsc");
                VerifiedRoomCount = rooms.Count;

                QuickRooms.Clear();
                if (user is not null && string.Equals(user.Role, Constants.UserRoles.Landlord, StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var created in _createdHostRooms)
                    {
                        QuickRooms.Add(created);
                    }

                    var owned = rooms.Where(r => r.LandlordId == user.Id).ToList();
                    var displayList = owned.Count > 0 ? owned : rooms.Take(3).ToList();
                    foreach (var room in displayList)
                    {
                        if (QuickRooms.All(existing => existing.Id != room.Id))
                            QuickRooms.Add(room);
                    }

                    LandlordListingCount = QuickRooms.Count;
                }
                else
                {
                    foreach (var room in rooms.Take(4))
                    {
                        QuickRooms.Add(room);
                    }
                }
            }
            catch (Exception ex)
            {
                _errorHandler.HandleError(ex);
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private Task OpenHomeAsync() => SafeNavigateAsync($"//{Constants.Routes.Home}", "Trang chủ danh sách phòng");

        [RelayCommand]
        private Task OpenRoomListAsync() => SafeNavigateAsync(Constants.Routes.RoomList, "Danh sách phòng trọ (T02.2)");

        [RelayCommand]
        private Task OpenRoomFilterAsync() => SafeNavigateAsync(Constants.Routes.RoomFilter, "Bộ lọc tìm phòng (T05.2)");

        [RelayCommand]
        private Task OpenRoomMapAsync() => SafeNavigateAsync(Constants.Routes.RoomMap, "Bản đồ quanh ICTU (T06.1)");

        [RelayCommand]
        private Task OpenFavoritesAsync() => SafeNavigateAsync(Constants.Routes.Favorites, "Phòng yêu thích (T07.2)");

        [RelayCommand]
        private Task OpenSearchAlertsAsync() => SafeNavigateAsync(Constants.Routes.SearchAlerts, "Cảnh báo tin mới (T08.2)");

        [RelayCommand]
        private Task OpenCompareAsync() => SafeNavigateAsync(Constants.Routes.RoomCompare, "So sánh phòng (T11.1)");

        [RelayCommand]
        private async Task OpenPublishListingAsync()
        {
            if (Shell.Current is null)
                return;

            try
            {
                await Shell.Current.GoToAsync(Constants.Routes.PublishListing);
            }
            catch (Exception)
            {
                // T09.1 PublishListingPage is not registered on this branch yet -> toggle built-in Host publish panel
                PublishFeedbackMessage = string.Empty;
                PublishErrorMessage = string.Empty;
                IsPublishPanelVisible = !IsPublishPanelVisible;
            }
        }

        [RelayCommand]
        private async Task SubmitHostListingAsync()
        {
            if (IsBusy)
                return;

            PublishFeedbackMessage = string.Empty;
            PublishErrorMessage = string.Empty;

            if (string.IsNullOrWhiteSpace(NewRoomTitle))
            {
                PublishErrorMessage = "Vui lòng nhập tiêu đề phòng trọ.";
                return;
            }

            if (string.IsNullOrWhiteSpace(NewRoomAddress))
            {
                PublishErrorMessage = "Vui lòng nhập địa chỉ phòng trọ.";
                return;
            }

            if (!decimal.TryParse(NewRoomRentText, out var rent) || rent <= 0)
            {
                PublishErrorMessage = "Giá thuê/tháng phải là số dương hợp lệ.";
                return;
            }

            if (!decimal.TryParse(NewRoomDepositText, out var deposit) || deposit < 0)
            {
                PublishErrorMessage = "Tiền cọc phải là số hợp lệ.";
                return;
            }

            if (!double.TryParse(NewRoomAreaText, out var area) || area <= 0)
            {
                PublishErrorMessage = "Diện tích (m²) phải lớn hơn 0.";
                return;
            }

            try
            {
                IsBusy = true;
                var user = _authService.CurrentUser;
                var listing = new RoomListing
                {
                    Title = NewRoomTitle.Trim(),
                    Address = NewRoomAddress.Trim(),
                    Ward = string.IsNullOrWhiteSpace(NewRoomWard) ? "Quyết Thắng" : NewRoomWard.Trim(),
                    MonthlyRent = rent,
                    Deposit = deposit,
                    Area = area,
                    RoomType = string.IsNullOrWhiteSpace(NewRoomType) ? "Phòng khép kín" : NewRoomType,
                    Description = string.IsNullOrWhiteSpace(NewRoomDescription)
                        ? "Phòng trọ mới đăng bởi Chủ trọ, đầy đủ tiện ích cơ bản gần ICTU."
                        : NewRoomDescription.Trim(),
                    LandlordId = user?.Id ?? 2,
                    LandlordName = user?.FullName ?? "Chủ trọ ICTU",
                    LandlordPhone = string.IsNullOrWhiteSpace(user?.Phone) ? "0912333444" : user.Phone,
                    DistanceToCampusKm = 0.8,
                    Latitude = Constants.IctuLatitude,
                    Longitude = Constants.IctuLongitude,
                    MotorbikeMinutes = 3,
                    BusMinutes = 8,
                    WalkMinutes = 10,
                    UpdatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm")
                };

                var newId = await _roomRepository.SaveListingAsync(listing);
                var saved = await _roomRepository.GetByIdAsync(newId) ?? listing;
                _createdHostRooms.Insert(0, saved);
                QuickRooms.Insert(0, saved);
                LandlordListingCount = QuickRooms.Count;

                NewRoomTitle = string.Empty;
                NewRoomAddress = string.Empty;
                NewRoomDescription = string.Empty;
                IsPublishPanelVisible = false;
                PublishFeedbackMessage = $"Đã đăng tin #{saved.Id} ({saved.Title}) ở trạng thái Chờ duyệt! Bạn có thể bấm 'Chi tiết phòng' bên dưới để xem ngay.";
            }
            catch (Exception ex)
            {
                PublishErrorMessage = "Không thể đăng tin lúc này. Vui lòng thử lại.";
                _errorHandler.HandleError(ex);
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private async Task OpenSampleRoomDetailAsync()
        {
            var targetId = QuickRooms.FirstOrDefault()?.Id ?? 1;
            await SafeNavigateAsync($"{Constants.Routes.RoomDetail}?roomId={targetId}", "Chi tiết phòng");
        }

        [RelayCommand]
        private async Task OpenRoomAsync(RoomListing? room)
        {
            if (room is null || room.Id <= 0)
                return;

            await SafeNavigateAsync($"{Constants.Routes.RoomDetail}?roomId={room.Id}", $"Chi tiết {room.Title}");
        }

        [RelayCommand]
        private async Task UnlinkBiometricAsync()
        {
            BiometricAuthHelper.ClearBiometricCredentials();
            BiometricBadgeText = "Face ID / Vân tay: Chưa liên kết";
            if (Shell.Current is not null)
            {
                await Shell.Current.DisplayAlertAsync("Sinh trắc học", "Đã xóa liên kết Face ID / Vân tay khỏi thiết bị này.", "OK");
            }
        }

        [RelayCommand]
        private async Task LogoutAsync()
        {
            _authService.Logout();
            try
            {
                SecureStorage.Default.Remove("rtr_auth_token");
                SecureStorage.Default.Remove("rtr_auth_user_id");
                SecureStorage.Default.Remove("rtr_auth_user_email");
                SecureStorage.Default.Remove("rtr_auth_user_role");
                SecureStorage.Default.Remove("rtr_auth_user_name");
            }
            catch
            {
                // Ignore on unpackaged Windows targets
            }

            if (Shell.Current is not null)
            {
                await Shell.Current.GoToAsync($"//{Constants.Routes.Home}");
            }
        }

        private static async Task SafeNavigateAsync(string route, string featureTitle)
        {
            if (Shell.Current is null)
                return;

            try
            {
                await Shell.Current.GoToAsync(route);
            }
            catch (Exception)
            {
                await Shell.Current.DisplayAlertAsync(
                    featureTitle,
                    "Giao diện chức năng này thuộc module của thành viên khác chưa được hợp nhất vào nhánh hiện tại. Bạn có thể bấm 'Trang chủ ICTU' để xem danh sách phòng mẫu.",
                    "Đóng");
            }
        }
    }
}
