using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Abstractions.Alerts;
using RoomToRentRadar.Abstractions.Auth;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;

namespace RoomToRentRadar.Features.Alerts
{
    /// <summary>
    /// US08 / T08.2: PageModel quản lý cài đặt thông báo trong ứng dụng (tông #993300)
    /// cùng danh sách cảnh báo tìm kiếm đã lưu và tin mới phù hợp.
    /// </summary>
    public partial class SearchAlertsPageModel : ObservableObject
    {
        private static readonly CultureInfo ViCulture = CultureInfo.GetCultureInfo("vi-VN");

        private const string PrefEnableAllKey = "alerts_pref_enable_all";
        private const string PrefFavKey = "alerts_pref_favorite_rooms";
        private const string PrefPriceKey = "alerts_pref_price_changes";
        private const string PrefMatchKey = "alerts_pref_matching_rooms";
        private const string PrefImportantKey = "alerts_pref_important";
        private const string PrefMessageKey = "alerts_pref_landlord_messages";
        private const string PrefStartTimeKey = "alerts_pref_start_time";
        private const string PrefEndTimeKey = "alerts_pref_end_time";
        private const string PrefFrequencyKey = "alerts_pref_frequency";

        private readonly ISavedSearchAlertRepository _alertRepository;
        private readonly ApiSavedSearchAlertRepository _alertApiClient;
        private readonly IAuthService _authService;
        private readonly ILogger<SearchAlertsPageModel> _logger;

        public IReadOnlyList<string> RoomTypeOptions { get; } =
        [
            "Tất cả loại phòng",
            "Phòng trọ",
            "Chung cư mini",
            "Ở ghép",
            "Nguyên căn"
        ];

        public IReadOnlyList<string> FrequencyOptions { get; } =
        [
            "Ngay lập tức",
            "Tối đa 3 tin/ngày",
            "Tổng hợp cuối ngày"
        ];

        public ObservableCollection<SavedSearchAlertItem> Alerts { get; } = [];
        public ObservableCollection<InAppAlertNotificationItem> Notifications { get; } = [];

        // Trạng thái chung & phản hồi lưu cài đặt (Mục C, E, F)
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanEdit), nameof(SaveButtonText))]
        public partial bool IsBusy { get; set; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanEdit), nameof(SaveButtonText))]
        public partial bool IsSaving { get; set; }

        [ObservableProperty]
        public partial bool RequiresSignIn { get; set; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasError))]
        public partial string? ErrorMessage { get; set; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
        public partial string? StatusMessage { get; set; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasSaveSuccess))]
        public partial string? SaveSuccessMessage { get; set; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasSaveError))]
        public partial string? SaveErrorMessage { get; set; }

        [ObservableProperty]
        public partial bool HasUnsavedChanges { get; set; }

        // Công tắc tổng & 5 nhóm thông báo (Mục C & D)
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CategoriesOpacity), nameof(GeneralStatusText), nameof(IsMasterEnabled))]
        public partial bool EnableAllNotifications { get; set; } = true;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(GeneralStatusText))]
        public partial bool NotifyFavoriteRooms { get; set; } = true;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(GeneralStatusText))]
        public partial bool NotifyPriceChanges { get; set; } = true;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(GeneralStatusText))]
        public partial bool NotifyNewMatchingRooms { get; set; } = true;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(GeneralStatusText))]
        public partial bool NotifyImportantAlerts { get; set; } = true;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(GeneralStatusText))]
        public partial bool NotifyLandlordMessages { get; set; } = true;

        // Tùy chọn khung giờ & tần suất (Mục E)
        [ObservableProperty]
        public partial TimeSpan QuietHoursStart { get; set; } = new(7, 0, 0);

        [ObservableProperty]
        public partial TimeSpan QuietHoursEnd { get; set; } = new(22, 0, 0);

        [ObservableProperty]
        public partial string SelectedFrequency { get; set; } = "Tối đa 3 tin/ngày";

        // Huy hiệu & danh sách cảnh báo US08
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasUnreadBadge), nameof(UnreadBadgeText))]
        public partial int UnreadCount { get; set; }

        [ObservableProperty]
        public partial bool IsCreateFormVisible { get; set; }

        [ObservableProperty]
        public partial string NewAlertName { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string MinPriceText { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string MaxPriceText { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string MinAreaText { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string MaxDistanceKmText { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string SelectedRoomType { get; set; } = "Tất cả loại phòng";

        public bool CanEdit => !IsBusy && !IsSaving;
        public bool IsMasterEnabled => EnableAllNotifications;
        public double CategoriesOpacity => EnableAllNotifications ? 1.0 : 0.55;
        public string SaveButtonText => IsSaving ? "Đang lưu cài đặt..." : "Lưu cài đặt";
        public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
        public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);
        public bool HasSaveSuccess => !string.IsNullOrWhiteSpace(SaveSuccessMessage);
        public bool HasSaveError => !string.IsNullOrWhiteSpace(SaveErrorMessage);
        public bool HasUnreadBadge => UnreadCount > 0;
        public string UnreadBadgeText => UnreadCount > 99 ? "99+" : UnreadCount.ToString(CultureInfo.InvariantCulture);
        public bool HasNoAlerts => !RequiresSignIn && Alerts.Count == 0;
        public bool HasNoNotifications => !RequiresSignIn && Notifications.Count == 0;
        public bool HasNotifications => !RequiresSignIn && Notifications.Count > 0;

        public string GeneralStatusText
        {
            get
            {
                if (!EnableAllNotifications)
                    return "Thông báo đang tạm tắt hoàn toàn";

                int activeCount = (NotifyFavoriteRooms ? 1 : 0)
                    + (NotifyPriceChanges ? 1 : 0)
                    + (NotifyNewMatchingRooms ? 1 : 0)
                    + (NotifyImportantAlerts ? 1 : 0)
                    + (NotifyLandlordMessages ? 1 : 0);
                return $"Đang bật · {activeCount}/5 nhóm thông báo";
            }
        }

        public SearchAlertsPageModel(
            ISavedSearchAlertRepository alertRepository,
            ApiSavedSearchAlertRepository alertApiClient,
            IAuthService authService,
            ILogger<SearchAlertsPageModel> logger)
        {
            _alertRepository = alertRepository;
            _alertApiClient = alertApiClient;
            _authService = authService;
            _logger = logger;

            LoadSavedPreferences();
        }

        private void LoadSavedPreferences()
        {
            EnableAllNotifications = Preferences.Default.Get(PrefEnableAllKey, true);
            NotifyFavoriteRooms = Preferences.Default.Get(PrefFavKey, true);
            NotifyPriceChanges = Preferences.Default.Get(PrefPriceKey, true);
            NotifyNewMatchingRooms = Preferences.Default.Get(PrefMatchKey, true);
            NotifyImportantAlerts = Preferences.Default.Get(PrefImportantKey, true);
            NotifyLandlordMessages = Preferences.Default.Get(PrefMessageKey, true);

            if (TimeSpan.TryParse(Preferences.Default.Get(PrefStartTimeKey, "07:00:00"), CultureInfo.InvariantCulture, out var start))
                QuietHoursStart = start;
            if (TimeSpan.TryParse(Preferences.Default.Get(PrefEndTimeKey, "22:00:00"), CultureInfo.InvariantCulture, out var end))
                QuietHoursEnd = end;

            var savedFrequency = Preferences.Default.Get(PrefFrequencyKey, FrequencyOptions[1]);
            SelectedFrequency = FrequencyOptions.Contains(savedFrequency) ? savedFrequency : FrequencyOptions[1];
            HasUnsavedChanges = false;
        }

        partial void OnEnableAllNotificationsChanged(bool value) => MarkPreferencesDirty();
        partial void OnNotifyFavoriteRoomsChanged(bool value) => MarkPreferencesDirty();
        partial void OnNotifyPriceChangesChanged(bool value) => MarkPreferencesDirty();
        partial void OnNotifyNewMatchingRoomsChanged(bool value) => MarkPreferencesDirty();
        partial void OnNotifyImportantAlertsChanged(bool value) => MarkPreferencesDirty();
        partial void OnNotifyLandlordMessagesChanged(bool value) => MarkPreferencesDirty();
        partial void OnQuietHoursStartChanged(TimeSpan value) => MarkPreferencesDirty();
        partial void OnQuietHoursEndChanged(TimeSpan value) => MarkPreferencesDirty();
        partial void OnSelectedFrequencyChanged(string value) => MarkPreferencesDirty();

        private void MarkPreferencesDirty()
        {
            HasUnsavedChanges = true;
            SaveSuccessMessage = null;
            SaveErrorMessage = null;
        }

        [RelayCommand]
        private async Task GoBackAsync()
        {
            try
            {
                if (Shell.Current.Navigation.NavigationStack.Count > 1)
                    await Shell.Current.GoToAsync("..");
                else
                    await Shell.Current.GoToAsync($"//{Constants.Routes.Home}");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không quay lại từ màn hình cài đặt thông báo.");
            }
        }

        [RelayCommand]
        private async Task SavePreferencesAsync()
        {
            if (IsSaving || IsBusy)
                return;

            IsSaving = true;
            SaveSuccessMessage = null;
            SaveErrorMessage = null;

            try
            {
                if (QuietHoursStart >= QuietHoursEnd)
                {
                    SaveErrorMessage = "Giờ bắt đầu phải sớm hơn giờ kết thúc khung giờ nhận thông báo.";
                    return;
                }

                Preferences.Default.Set(PrefEnableAllKey, EnableAllNotifications);
                Preferences.Default.Set(PrefFavKey, NotifyFavoriteRooms);
                Preferences.Default.Set(PrefPriceKey, NotifyPriceChanges);
                Preferences.Default.Set(PrefMatchKey, NotifyNewMatchingRooms);
                Preferences.Default.Set(PrefImportantKey, NotifyImportantAlerts);
                Preferences.Default.Set(PrefMessageKey, NotifyLandlordMessages);
                Preferences.Default.Set(PrefStartTimeKey, QuietHoursStart.ToString("c", CultureInfo.InvariantCulture));
                Preferences.Default.Set(PrefEndTimeKey, QuietHoursEnd.ToString("c", CultureInfo.InvariantCulture));
                Preferences.Default.Set(PrefFrequencyKey, SelectedFrequency);

                if (_authService.IsSignedIn && Alerts.Count > 0)
                {
                    bool shouldEnableMatchingAlerts = EnableAllNotifications && NotifyNewMatchingRooms;
                    foreach (var alert in Alerts.Where(a => a.IsEnabled != shouldEnableMatchingAlerts))
                    {
                        if (await _alertRepository.ToggleAlertAsync(alert.Id, shouldEnableMatchingAlerts))
                            alert.IsEnabled = shouldEnableMatchingAlerts;
                    }
                }

                HasUnsavedChanges = false;
                SaveSuccessMessage = "Đã lưu cài đặt thông báo thành công.";
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không lưu được cài đặt thông báo.");
                SaveErrorMessage = ex is HttpRequestException httpEx && !string.IsNullOrWhiteSpace(httpEx.Message)
                    ? httpEx.Message
                    : "Chưa lưu được cài đặt. Vui lòng kiểm tra kết nối và thử lại.";
            }
            finally
            {
                IsSaving = false;
            }
        }

        [RelayCommand]
        public async Task LoadAsync()
        {
            if (IsBusy)
                return;

            IsBusy = true;
            ErrorMessage = null;

            try
            {
                if (!_authService.IsSignedIn || _authService.CurrentUser is null)
                {
                    RequiresSignIn = true;
                    Alerts.Clear();
                    Notifications.Clear();
                    UnreadCount = 0;
                    NotifyCollectionFlags();
                    return;
                }

                RequiresSignIn = false;
                var userId = _authService.CurrentUser.Id;

                var alertsTask = _alertRepository.ListByUserAsync(userId);
                var matchesTask = _alertApiClient.GetMatchesAsync();
                var inboxTask = _alertApiClient.GetNotificationsAsync();

                await Task.WhenAll(alertsTask, matchesTask, inboxTask);

                var matchByAlertId = (await matchesTask).ToDictionary(m => m.AlertId);
                Alerts.Clear();
                foreach (var alert in await alertsTask)
                {
                    matchByAlertId.TryGetValue(alert.Id, out var summary);
                    Alerts.Add(SavedSearchAlertItem.FromModel(alert, summary, ViCulture));
                }

                var inbox = await inboxTask;
                Notifications.Clear();
                foreach (var item in inbox.Items)
                {
                    Notifications.Add(InAppAlertNotificationItem.FromRecord(item, ViCulture));
                }
                UnreadCount = inbox.UnreadCount;
                NotifyCollectionFlags();
            }
            catch (UnauthorizedAccessException)
            {
                RequiresSignIn = true;
                Alerts.Clear();
                Notifications.Clear();
                UnreadCount = 0;
                NotifyCollectionFlags();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không tải được cài đặt cảnh báo tin mới.");
                ErrorMessage = ex is HttpRequestException httpEx && !string.IsNullOrWhiteSpace(httpEx.Message)
                    ? httpEx.Message
                    : "Không tải được danh sách cảnh báo. Vui lòng thử lại.";
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private void ToggleCreateForm()
        {
            ErrorMessage = null;
            StatusMessage = null;
            IsCreateFormVisible = !IsCreateFormVisible;
        }

        [RelayCommand]
        private async Task CreateAlertAsync()
        {
            if (IsBusy)
                return;

            ErrorMessage = null;
            StatusMessage = null;

            var trimmedName = NewAlertName.Trim();
            if (trimmedName.Length < 2 || trimmedName.Length > 120)
            {
                ErrorMessage = "Tên cảnh báo cần từ 2 đến 120 ký tự.";
                return;
            }

            if (!TryParseOptionalDecimal(MinPriceText, "Giá tối thiểu", out var minPrice) ||
                !TryParseOptionalDecimal(MaxPriceText, "Giá tối đa", out var maxPrice) ||
                !TryParseOptionalDouble(MinAreaText, "Diện tích tối thiểu", out var minArea) ||
                !TryParseOptionalDouble(MaxDistanceKmText, "Khoảng cách tối đa", out var maxDistanceKm))
            {
                return;
            }

            if (minPrice.HasValue && maxPrice.HasValue && minPrice > maxPrice)
            {
                ErrorMessage = "Giá tối thiểu không được lớn hơn giá tối đa.";
                return;
            }

            if (!_authService.IsSignedIn || _authService.CurrentUser is null)
            {
                RequiresSignIn = true;
                return;
            }

            IsBusy = true;
            try
            {
                var roomType = SelectedRoomType == RoomTypeOptions[0] ? null : SelectedRoomType;
                var alert = new SavedSearchAlert
                {
                    UserId = _authService.CurrentUser.Id,
                    Name = trimmedName,
                    MinPrice = minPrice,
                    MaxPrice = maxPrice,
                    MinArea = minArea,
                    MaxDistanceKm = maxDistanceKm,
                    RoomType = roomType,
                    IsEnabled = true,
                    MaxDailyAlerts = 3
                };

                await _alertRepository.SaveAlertAsync(alert);

                NewAlertName = string.Empty;
                MinPriceText = string.Empty;
                MaxPriceText = string.Empty;
                MinAreaText = string.Empty;
                MaxDistanceKmText = string.Empty;
                SelectedRoomType = RoomTypeOptions[0];
                IsCreateFormVisible = false;
                StatusMessage = "Đã bật cảnh báo tìm kiếm mới.";
            }
            catch (UnauthorizedAccessException)
            {
                RequiresSignIn = true;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không lưu được cảnh báo mới.");
                ErrorMessage = ex is HttpRequestException httpEx && !string.IsNullOrWhiteSpace(httpEx.Message)
                    ? httpEx.Message
                    : "Không lưu được cảnh báo. Vui lòng thử lại.";
            }
            finally
            {
                IsBusy = false;
            }

            if (!HasError && !RequiresSignIn)
            {
                await LoadAsync();
            }
        }

        [RelayCommand]
        private async Task ToggleAlertAsync(SavedSearchAlertItem? item)
        {
            if (item is null || IsBusy)
                return;

            var targetState = !item.IsEnabled;
            IsBusy = true;
            ErrorMessage = null;
            StatusMessage = null;

            try
            {
                var updated = await _alertRepository.ToggleAlertAsync(item.Id, targetState);
                if (updated)
                {
                    item.IsEnabled = targetState;
                    StatusMessage = targetState
                        ? $"Đã bật lại cảnh báo \"{item.Name}\"."
                        : $"Đã tạm dừng cảnh báo \"{item.Name}\".";
                }
            }
            catch (UnauthorizedAccessException)
            {
                RequiresSignIn = true;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không đổi được trạng thái cảnh báo {AlertId}.", item.Id);
                ErrorMessage = ex is HttpRequestException httpEx && !string.IsNullOrWhiteSpace(httpEx.Message)
                    ? httpEx.Message
                    : "Không cập nhật được trạng thái cảnh báo.";
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private async Task DeleteAlertAsync(SavedSearchAlertItem? item)
        {
            if (item is null || IsBusy)
                return;

            IsBusy = true;
            ErrorMessage = null;
            StatusMessage = null;

            try
            {
                var deleted = await _alertRepository.DeleteAlertAsync(item.Id);
                if (deleted)
                {
                    Alerts.Remove(item);
                    NotifyCollectionFlags();
                    StatusMessage = $"Đã xóa cảnh báo \"{item.Name}\".";
                }
            }
            catch (UnauthorizedAccessException)
            {
                RequiresSignIn = true;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không xóa được cảnh báo {AlertId}.", item.Id);
                ErrorMessage = ex is HttpRequestException httpEx && !string.IsNullOrWhiteSpace(httpEx.Message)
                    ? httpEx.Message
                    : "Không xóa được cảnh báo.";
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private async Task MarkAllReadAsync()
        {
            if (IsBusy || UnreadCount == 0)
                return;

            IsBusy = true;
            ErrorMessage = null;
            try
            {
                await _alertApiClient.MarkNotificationsReadAsync();
                foreach (var notification in Notifications)
                {
                    notification.IsRead = true;
                }
                UnreadCount = 0;
                StatusMessage = "Đã đánh dấu tất cả thông báo là đã đọc.";
            }
            catch (UnauthorizedAccessException)
            {
                RequiresSignIn = true;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không đánh dấu đã đọc được thông báo.");
                ErrorMessage = "Không thể đánh dấu đã đọc lúc này.";
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private async Task OpenNotificationRoomAsync(InAppAlertNotificationItem? item)
        {
            if (item is null || IsBusy)
                return;

            try
            {
                await Shell.Current.GoToAsync(string.Create(CultureInfo.InvariantCulture,
                    $"{Constants.Routes.RoomDetail}?roomId={item.RoomId}"));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Không mở được chi tiết phòng {RoomId} từ thông báo.", item.RoomId);
                ErrorMessage = "Không mở được chi tiết phòng lúc này.";
            }
        }

        [RelayCommand]
        private async Task GoToLoginAsync()
        {
            try
            {
                await Shell.Current.GoToAsync(Constants.Routes.Login,
                    new ShellNavigationQueryParameters { ["returnToCaller"] = true });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Không mở được màn hình đăng nhập từ trang cảnh báo.");
            }
        }

        private void NotifyCollectionFlags()
        {
            OnPropertyChanged(nameof(HasNoAlerts));
            OnPropertyChanged(nameof(HasNoNotifications));
            OnPropertyChanged(nameof(HasNotifications));
        }

        private bool TryParseOptionalDecimal(string raw, string fieldName, out decimal? value)
        {
            value = null;
            var trimmed = raw?.Trim();
            if (string.IsNullOrEmpty(trimmed))
                return true;

            if (!decimal.TryParse(trimmed.Replace(",", "", StringComparison.Ordinal), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) || parsed < 0)
            {
                ErrorMessage = $"{fieldName} phải là số không âm hợp lệ.";
                return false;
            }

            value = parsed;
            return true;
        }

        private bool TryParseOptionalDouble(string raw, string fieldName, out double? value)
        {
            value = null;
            var trimmed = raw?.Trim();
            if (string.IsNullOrEmpty(trimmed))
                return true;

            if (!double.TryParse(trimmed.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed) || parsed < 0)
            {
                ErrorMessage = $"{fieldName} phải là số không âm hợp lệ.";
                return false;
            }

            value = parsed;
            return true;
        }
    }

    public partial class SavedSearchAlertItem : ObservableObject
    {
        public int Id { get; init; }
        public string Name { get; init; } = string.Empty;
        public string CriteriaSummary { get; init; } = string.Empty;
        public string QuotaSummary { get; init; } = string.Empty;
        public int MatchingRoomCount { get; init; }
        public string MatchingRoomLabel => MatchingRoomCount > 0
            ? $"{MatchingRoomCount} phòng phù hợp"
            : "Chưa có phòng phù hợp";
        public bool HasMatchingRooms => MatchingRoomCount > 0;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(StatusLabel), nameof(ToggleActionText))]
        public partial bool IsEnabled { get; set; }

        public string StatusLabel => IsEnabled ? "Đang bật" : "Đang tạm dừng";
        public string ToggleActionText => IsEnabled ? "Tạm dừng" : "Bật lại";

        public static SavedSearchAlertItem FromModel(SavedSearchAlert model, AlertMatchSummary? summary, CultureInfo culture)
        {
            var parts = new List<string>();
            if (model.MinPrice.HasValue || model.MaxPrice.HasValue)
            {
                var minText = model.MinPrice.HasValue ? $"{model.MinPrice.Value.ToString("N0", culture)} đ" : "0 đ";
                var maxText = model.MaxPrice.HasValue ? $"{model.MaxPrice.Value.ToString("N0", culture)} đ" : "Không giới hạn";
                parts.Add($"Giá: {minText} - {maxText}");
            }
            if (model.MinArea.HasValue)
                parts.Add($"Từ {model.MinArea.Value:0.#} m²");
            if (model.MaxDistanceKm.HasValue)
                parts.Add($"Cách ICTU ≤ {model.MaxDistanceKm.Value:0.#} km");
            if (!string.IsNullOrWhiteSpace(model.RoomType))
                parts.Add(model.RoomType);

            int maxDaily = model.MaxDailyAlerts > 0 ? Math.Min(model.MaxDailyAlerts, 3) : 3;
            int remaining = summary?.RemainingQuotaToday ?? Math.Max(0, maxDaily - model.AlertsSentToday);

            return new SavedSearchAlertItem
            {
                Id = model.Id,
                Name = model.Name,
                CriteriaSummary = parts.Count > 0 ? string.Join(" · ", parts) : "Tất cả phòng đã xác minh quanh ICTU",
                QuotaSummary = $"Hôm nay: {model.AlertsSentToday}/{maxDaily} tin · Còn {remaining} lượt",
                MatchingRoomCount = summary?.MatchingRoomCount ?? 0,
                IsEnabled = model.IsEnabled
            };
        }
    }

    public partial class InAppAlertNotificationItem : ObservableObject
    {
        public int Id { get; init; }
        public int AlertId { get; init; }
        public int RoomId { get; init; }
        public string AlertName { get; init; } = string.Empty;
        public string RoomTitle { get; init; } = string.Empty;
        public string RentLabel { get; init; } = string.Empty;
        public string TimeLabel { get; init; } = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsUnread))]
        public partial bool IsRead { get; set; }

        public bool IsUnread => !IsRead;

        public static InAppAlertNotificationItem FromRecord(InAppAlertNotification record, CultureInfo culture)
        {
            var timeText = DateTimeOffset.TryParse(record.CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto)
                ? dto.ToLocalTime().ToString("dd/MM HH:mm", culture)
                : record.CreatedAt;

            return new InAppAlertNotificationItem
            {
                Id = record.Id,
                AlertId = record.AlertId,
                RoomId = record.RoomId,
                AlertName = record.AlertName,
                RoomTitle = record.RoomTitle,
                RentLabel = $"{record.MonthlyRent.ToString("N0", culture)} đ/tháng",
                TimeLabel = timeText,
                IsRead = record.IsRead
            };
        }
    }
}
