using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Abstractions.Alerts;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.Services.Api
{
    /// <summary>
    /// US08 / T08.2: client HTTP cho <see cref="ISavedSearchAlertRepository"/> và luồng thông báo tin mới trong ứng dụng.
    /// Giao tiếp với <c>AlertsController</c> (/api/alerts) và gửi kèm JWT qua <see cref="AuthTokenHandler"/>.
    /// </summary>
    public sealed class ApiSavedSearchAlertRepository : ISavedSearchAlertRepository
    {
        private readonly HttpClient _http;
        private readonly ILogger<ApiSavedSearchAlertRepository> _logger;

        public ApiSavedSearchAlertRepository(HttpClient http, ILogger<ApiSavedSearchAlertRepository> logger)
        {
            _http = http;
            _logger = logger;
        }

        public async Task<List<SavedSearchAlert>> ListByUserAsync(int userId)
        {
            try
            {
                using var response = await _http.GetAsync("api/alerts");
                await EnsureSuccessAsync(response, "Không tải được danh sách cảnh báo.");

                var items = await response.Content.ReadFromJsonAsync(AlertApiJsonContext.Default.ListAlertResponseDto) ?? [];
                return items.Select(dto => ToDomain(dto, userId)).ToList();
            }
            catch (Exception ex) when (IsNetworkFailure(ex))
            {
                _logger.LogWarning(ex, "Không kết nối được máy chủ khi tải danh sách cảnh báo.");
                throw new HttpRequestException("Không kết nối được máy chủ. Vui lòng thử lại sau.", ex);
            }
        }

        public async Task<int> SaveAlertAsync(SavedSearchAlert alert)
        {
            var payload = new SaveAlertRequestDto(
                alert.Id > 0 ? alert.Id : null,
                alert.Name,
                alert.MinPrice,
                alert.MaxPrice,
                alert.MinArea,
                alert.MaxDistanceKm,
                alert.RoomType,
                alert.CenterLatitude,
                alert.CenterLongitude,
                alert.RadiusKm,
                alert.PolygonJson,
                alert.IsEnabled);

            try
            {
                using var response = await _http.PostAsJsonAsync("api/alerts", payload, AlertApiJsonContext.Default.SaveAlertRequestDto);
                await EnsureSuccessAsync(response, "Không lưu được cảnh báo tìm kiếm.");

                var saved = await response.Content.ReadFromJsonAsync(AlertApiJsonContext.Default.AlertResponseDto);
                return saved?.Id ?? alert.Id;
            }
            catch (Exception ex) when (IsNetworkFailure(ex))
            {
                _logger.LogWarning(ex, "Không kết nối được máy chủ khi lưu cảnh báo.");
                throw new HttpRequestException("Không kết nối được máy chủ. Vui lòng thử lại sau.", ex);
            }
        }

        public async Task<bool> ToggleAlertAsync(int alertId, bool isEnabled)
        {
            try
            {
                using var response = await _http.PatchAsJsonAsync(
                    $"api/alerts/{alertId}/toggle",
                    new ToggleAlertRequestDto(isEnabled),
                    AlertApiJsonContext.Default.ToggleAlertRequestDto);

                if (response.StatusCode == HttpStatusCode.NotFound)
                    return false;

                await EnsureSuccessAsync(response, "Không cập nhật được trạng thái cảnh báo.");
                return true;
            }
            catch (Exception ex) when (IsNetworkFailure(ex))
            {
                _logger.LogWarning(ex, "Không kết nối được máy chủ khi bật/tắt cảnh báo {AlertId}.", alertId);
                throw new HttpRequestException("Không kết nối được máy chủ. Vui lòng thử lại sau.", ex);
            }
        }

        public async Task<bool> DeleteAlertAsync(int alertId)
        {
            try
            {
                using var response = await _http.DeleteAsync($"api/alerts/{alertId}");
                if (response.StatusCode == HttpStatusCode.NotFound)
                    return false;

                await EnsureSuccessAsync(response, "Không xóa được cảnh báo.");
                return true;
            }
            catch (Exception ex) when (IsNetworkFailure(ex))
            {
                _logger.LogWarning(ex, "Không kết nối được máy chủ khi xóa cảnh báo {AlertId}.", alertId);
                throw new HttpRequestException("Không kết nối được máy chủ. Vui lòng thử lại sau.", ex);
            }
        }

        public async Task<List<AlertMatchSummary>> GetMatchesAsync()
        {
            try
            {
                using var response = await _http.GetAsync("api/alerts/matches");
                await EnsureSuccessAsync(response, "Không kiểm tra được phòng phù hợp.");

                var items = await response.Content.ReadFromJsonAsync(AlertApiJsonContext.Default.ListAlertMatchBadgeDto) ?? [];
                return items.Select(item => new AlertMatchSummary(
                    item.AlertId,
                    item.AlertName,
                    item.MatchingRoomCount,
                    item.CanSendAlertToday,
                    item.RemainingQuotaToday)).ToList();
            }
            catch (Exception ex) when (IsNetworkFailure(ex))
            {
                _logger.LogWarning(ex, "Không kết nối được máy chủ khi tải huy hiệu cảnh báo.");
                throw new HttpRequestException("Không kết nối được máy chủ. Vui lòng thử lại sau.", ex);
            }
        }

        public async Task<AlertNotificationsInbox> GetNotificationsAsync()
        {
            try
            {
                using var response = await _http.GetAsync("api/alerts/notifications");
                await EnsureSuccessAsync(response, "Không tải được danh sách thông báo tin mới.");

                var dto = await response.Content.ReadFromJsonAsync(AlertApiJsonContext.Default.AlertNotificationsDto);
                if (dto is null)
                    return new AlertNotificationsInbox(0, []);

                var notifications = dto.Items
                    .Select(item => new InAppAlertNotification(
                        item.Id,
                        item.AlertId,
                        item.AlertName,
                        item.RoomId,
                        item.RoomTitle,
                        item.MonthlyRent,
                        item.IsRead,
                        item.CreatedAt))
                    .ToList();

                return new AlertNotificationsInbox(dto.UnreadCount, notifications);
            }
            catch (Exception ex) when (IsNetworkFailure(ex))
            {
                _logger.LogWarning(ex, "Không kết nối được máy chủ khi tải thông báo tin mới.");
                throw new HttpRequestException("Không kết nối được máy chủ. Vui lòng thử lại sau.", ex);
            }
        }

        public async Task MarkNotificationsReadAsync()
        {
            try
            {
                using var response = await _http.PostAsync("api/alerts/notifications/read", content: null);
                await EnsureSuccessAsync(response, "Không đánh dấu đã đọc được.");
            }
            catch (Exception ex) when (IsNetworkFailure(ex))
            {
                _logger.LogWarning(ex, "Không kết nối được máy chủ khi đánh dấu đã đọc thông báo.");
                throw new HttpRequestException("Không kết nối được máy chủ. Vui lòng thử lại sau.", ex);
            }
        }

        private async Task EnsureSuccessAsync(HttpResponseMessage response, string fallbackMessage)
        {
            if (response.IsSuccessStatusCode)
                return;

            if (response.StatusCode == HttpStatusCode.Unauthorized)
                throw new UnauthorizedAccessException("Vui lòng đăng nhập để quản lý cảnh báo tin mới.");

            var message = await ReadErrorMessageAsync(response);
            throw new HttpRequestException(message ?? fallbackMessage, null, response.StatusCode);
        }

        private async Task<string?> ReadErrorMessageAsync(HttpResponseMessage response)
        {
            try
            {
                var body = await response.Content.ReadAsStringAsync();
                if (string.IsNullOrWhiteSpace(body))
                    return null;

                var error = JsonSerializer.Deserialize(body, AlertApiJsonContext.Default.AlertErrorDto);
                if (!string.IsNullOrWhiteSpace(error?.Message))
                    return error.Message;
            }
            catch (JsonException ex)
            {
                _logger.LogDebug(ex, "Không đọc được thông báo lỗi JSON từ API cảnh báo.");
            }

            return null;
        }

        private static bool IsNetworkFailure(Exception ex) =>
            ex is HttpRequestException { StatusCode: null } or TaskCanceledException or WebException or IOException;

        private static SavedSearchAlert ToDomain(AlertResponseDto dto, int userId) => new()
        {
            Id = dto.Id,
            UserId = userId,
            Name = dto.Name,
            MinPrice = dto.MinPrice,
            MaxPrice = dto.MaxPrice,
            MinArea = dto.MinArea,
            MaxDistanceKm = dto.MaxDistanceKm,
            RoomType = dto.RoomType,
            CenterLatitude = dto.CenterLatitude,
            CenterLongitude = dto.CenterLongitude,
            RadiusKm = dto.RadiusKm,
            PolygonJson = string.IsNullOrWhiteSpace(dto.PolygonJson) ? "[]" : dto.PolygonJson,
            IsEnabled = dto.IsEnabled,
            AlertsSentToday = dto.AlertsSentToday,
            MaxDailyAlerts = dto.MaxDailyAlerts,
            CreatedAt = dto.CreatedAt,
        };
    }

    public sealed record AlertMatchSummary(
        int AlertId,
        string AlertName,
        int MatchingRoomCount,
        bool CanSendAlertToday,
        int RemainingQuotaToday);

    public sealed record InAppAlertNotification(
        int Id,
        int AlertId,
        string AlertName,
        int RoomId,
        string RoomTitle,
        decimal MonthlyRent,
        bool IsRead,
        string CreatedAt);

    public sealed record AlertNotificationsInbox(
        int UnreadCount,
        IReadOnlyList<InAppAlertNotification> Items);

    internal sealed record SaveAlertRequestDto(
        int? Id,
        string Name,
        decimal? MinPrice,
        decimal? MaxPrice,
        double? MinArea,
        double? MaxDistanceKm,
        string? RoomType,
        double? CenterLatitude,
        double? CenterLongitude,
        double? RadiusKm,
        string? PolygonJson,
        bool IsEnabled);

    internal sealed record ToggleAlertRequestDto(bool IsEnabled);

    internal sealed record AlertResponseDto(
        int Id,
        string Name,
        decimal? MinPrice,
        decimal? MaxPrice,
        double? MinArea,
        double? MaxDistanceKm,
        string? RoomType,
        double? CenterLatitude,
        double? CenterLongitude,
        double? RadiusKm,
        string PolygonJson,
        bool IsEnabled,
        int AlertsSentToday,
        int MaxDailyAlerts,
        int RemainingAlertsToday,
        string CreatedAt);

    internal sealed record AlertMatchBadgeDto(
        int AlertId,
        string AlertName,
        int MatchingRoomCount,
        bool CanSendAlertToday,
        int RemainingQuotaToday);

    internal sealed record AlertNotificationDto(
        int Id,
        int AlertId,
        string AlertName,
        int RoomId,
        string RoomTitle,
        decimal MonthlyRent,
        bool IsRead,
        string CreatedAt);

    internal sealed record AlertNotificationsDto(
        int UnreadCount,
        List<AlertNotificationDto> Items);

    internal sealed record AlertErrorDto(string? Message);

    [JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
    [JsonSerializable(typeof(SaveAlertRequestDto))]
    [JsonSerializable(typeof(ToggleAlertRequestDto))]
    [JsonSerializable(typeof(AlertResponseDto))]
    [JsonSerializable(typeof(List<AlertResponseDto>))]
    [JsonSerializable(typeof(List<AlertMatchBadgeDto>))]
    [JsonSerializable(typeof(AlertNotificationsDto))]
    [JsonSerializable(typeof(AlertErrorDto))]
    internal partial class AlertApiJsonContext : JsonSerializerContext;
}
