using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Services.Api;

namespace RoomToRentRadar.Features.Alerts
{
    /// <summary>
    /// US08 / T08.2: saved searches and their in-app alerts (route "search-alerts").
    /// AC1: saving a search turns its alert on; every saved search has an on/off switch.
    /// AC2: <see cref="UnreadCount"/> drives the badge; new matching rooms are listed below it.
    /// AC3: each alert can be paused, resumed or deleted at any time.
    /// </summary>
    public partial class SearchAlertsPageModel : ObservableObject
    {
        public const string AllRoomTypes = "Tất cả";

        private readonly ApiSavedSearchAlertRepository _alerts;
        private readonly ILogger<SearchAlertsPageModel> _logger;

        public SearchAlertsPageModel(ApiSavedSearchAlertRepository alerts, ILogger<SearchAlertsPageModel> logger)
        {
            _alerts = alerts;
            _logger = logger;
        }

        public IReadOnlyList<string> RoomTypes { get; } = [AllRoomTypes, "Phòng khép kín", "Chung cư mini", "Ở ghép"];

        public ObservableCollection<SavedSearchItem> Searches { get; } = [];

        public ObservableCollection<AlertNotificationItem> Notifications { get; } = [];

        [ObservableProperty]
        public partial string Name { get; set; } = string.Empty;

        /// <summary>Million VND, "1.5" or "1,5".</summary>
        [ObservableProperty]
        public partial string MaxPriceText { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string MinAreaText { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string MaxDistanceText { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string SelectedRoomType { get; set; } = AllRoomTypes;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasUnread), nameof(BadgeText))]
        public partial int UnreadCount { get; set; }

        public bool HasUnread => UnreadCount > 0;

        public string BadgeText => $"{UnreadCount} tin mới";

        [ObservableProperty]
        public partial bool IsBusy { get; set; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasError))]
        public partial string ErrorMessage { get; set; } = string.Empty;

        public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

        [RelayCommand]
        private Task LoadAsync() => RunAsync(ReloadAsync);

        [RelayCommand]
        private Task SaveAsync()
        {
            if (Name.Trim().Length < 2)
            {
                ErrorMessage = "Hãy đặt tên tìm kiếm (ít nhất 2 ký tự).";
                return Task.CompletedTask;
            }

            if (!TryParse(MaxPriceText, out var maxPrice) || !TryParse(MinAreaText, out var minArea) ||
                !TryParse(MaxDistanceText, out var maxDistance))
            {
                ErrorMessage = "Giá, diện tích và khoảng cách phải là số, ví dụ 1.5.";
                return Task.CompletedTask;
            }

            return RunAsync(async () =>
            {
                await _alerts.SaveAlertAsync(new SavedSearchAlert
                {
                    Name = Name.Trim(),
                    MaxPrice = maxPrice * 1_000_000m,
                    MinArea = (double?)minArea,
                    MaxDistanceKm = (double?)maxDistance,
                    RoomType = SelectedRoomType == AllRoomTypes ? null : SelectedRoomType,
                    IsEnabled = true,
                });

                Name = MaxPriceText = MinAreaText = MaxDistanceText = string.Empty;
                SelectedRoomType = AllRoomTypes;
                await ReloadAsync();
            });
        }

        [RelayCommand]
        private Task ToggleAsync(SavedSearchItem? item) => item is null
            ? Task.CompletedTask
            : RunAsync(async () =>
            {
                await _alerts.ToggleAlertAsync(item.Id, !item.IsEnabled);
                await ReloadAsync();
            });

        [RelayCommand]
        private async Task DeleteAsync(SavedSearchItem? item)
        {
            if (item is null || !await Shell.Current.DisplayAlertAsync(
                    "Xoá cảnh báo", $"Xoá tìm kiếm \"{item.Name}\" và các thông báo của nó?", "Xoá", "Huỷ"))
            {
                return;
            }

            await RunAsync(async () =>
            {
                await _alerts.DeleteAlertAsync(item.Id);
                await ReloadAsync();
            });
        }

        [RelayCommand]
        private Task MarkAllReadAsync() => RunAsync(async () =>
        {
            await _alerts.MarkAllReadAsync();
            await ReloadAsync();
        });

        [RelayCommand]
        private async Task OpenRoomAsync(AlertNotificationItem? item)
        {
            if (item is null)
            {
                return;
            }

            try
            {
                await Shell.Current.GoToAsync(string.Create(CultureInfo.InvariantCulture,
                    $"{Constants.Routes.RoomDetail}?roomId={item.RoomId}"));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not open room {RoomId} from an alert.", item.RoomId);
                ErrorMessage = "Không mở được phòng này.";
            }
        }

        private async Task ReloadAsync()
        {
            var searches = await _alerts.ListByUserAsync(0);
            var inbox = await _alerts.GetInboxAsync();

            Searches.Clear();
            foreach (var search in searches)
            {
                Searches.Add(new SavedSearchItem(search.Id, search.Name, Describe(search), search.IsEnabled));
            }

            Notifications.Clear();
            foreach (var item in inbox.Items)
            {
                Notifications.Add(new AlertNotificationItem(
                    item.RoomId,
                    item.RoomTitle,
                    string.Create(CultureInfo.CurrentCulture, $"{item.MonthlyRent:N0} đ/tháng · {item.AlertName}"),
                    !item.IsRead));
            }

            UnreadCount = inbox.UnreadCount;
        }

        private async Task RunAsync(Func<Task> action)
        {
            if (IsBusy)
            {
                return;
            }

            try
            {
                IsBusy = true;
                ErrorMessage = string.Empty;
                await action();
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                _logger.LogWarning(ex, "Alert request failed.");
                ErrorMessage = ex is HttpRequestException ? ex.Message : "Không tải được dữ liệu, hãy thử lại.";
            }
            finally
            {
                IsBusy = false;
            }
        }

        private static string Describe(SavedSearchAlert search)
        {
            var parts = new List<string>();
            if (search.MaxPrice is { } price)
                parts.Add(string.Create(CultureInfo.CurrentCulture, $"đến {price / 1_000_000m:0.##} triệu"));
            if (search.MinArea is { } area)
                parts.Add(string.Create(CultureInfo.CurrentCulture, $"từ {area:0.#} m²"));
            if (search.MaxDistanceKm is { } km)
                parts.Add(string.Create(CultureInfo.CurrentCulture, $"trong {km:0.#} km"));
            if (!string.IsNullOrWhiteSpace(search.RoomType))
                parts.Add(search.RoomType);
            return parts.Count == 0 ? "Mọi phòng mới" : string.Join(" · ", parts);
        }

        private static bool TryParse(string text, out decimal? value)
        {
            value = null;
            if (string.IsNullOrWhiteSpace(text))
                return true;
            if (!decimal.TryParse(text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out var number))
                return false;
            value = number;
            return true;
        }
    }

    public sealed record SavedSearchItem(int Id, string Name, string Criteria, bool IsEnabled)
    {
        public string StatusText => IsEnabled ? "Đang bật cảnh báo" : "Đã tạm dừng";

        public string ToggleText => IsEnabled ? "Tạm dừng" : "Bật cảnh báo";
    }

    public sealed record AlertNotificationItem(int RoomId, string Title, string Detail, bool IsNew);
}
