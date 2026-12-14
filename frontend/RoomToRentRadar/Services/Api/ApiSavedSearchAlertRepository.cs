using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using RoomToRentRadar.Abstractions.Alerts;

namespace RoomToRentRadar.Services.Api
{
    /// <summary>
    /// US08 / T08.2: <see cref="ISavedSearchAlertRepository"/> backed by AlertsController (T08.1).
    /// The server takes the user from the JWT, so the userId arguments are never sent.
    /// Failures become <see cref="HttpRequestException"/> with a Vietnamese message.
    /// </summary>
    public sealed class ApiSavedSearchAlertRepository : ISavedSearchAlertRepository
    {
        private readonly HttpClient _http;

        public ApiSavedSearchAlertRepository(HttpClient http) => _http = http;

        public async Task<List<SavedSearchAlert>> ListByUserAsync(int userId)
        {
            using var response = await SendAsync(HttpMethod.Get, "api/alerts");
            return await response.Content.ReadFromJsonAsync(AlertJsonContext.Default.ListSavedSearchAlert) ?? [];
        }

        public async Task<int> SaveAlertAsync(SavedSearchAlert alert)
        {
            using var content = JsonContent.Create(alert, AlertJsonContext.Default.SavedSearchAlert);
            using var response = await SendAsync(HttpMethod.Post, "api/alerts", content);
            var saved = await response.Content.ReadFromJsonAsync(AlertJsonContext.Default.SavedSearchAlert);
            return saved?.Id ?? 0;
        }

        public async Task<bool> ToggleAlertAsync(int alertId, bool isEnabled)
        {
            using var content = JsonContent.Create(new ToggleAlertDto(isEnabled), AlertJsonContext.Default.ToggleAlertDto);
            using var response = await SendAsync(HttpMethod.Patch, $"api/alerts/{alertId}/toggle", content);
            return true;
        }

        public async Task<bool> DeleteAlertAsync(int alertId)
        {
            using var response = await SendAsync(HttpMethod.Delete, $"api/alerts/{alertId}");
            return true;
        }

        /// <summary>AC2: new-listing alerts and the unread count. Not part of the Core contract.</summary>
        public async Task<AlertInbox> GetInboxAsync()
        {
            using var response = await SendAsync(HttpMethod.Get, "api/alerts/notifications");
            return await response.Content.ReadFromJsonAsync(AlertJsonContext.Default.AlertInbox)
                   ?? new AlertInbox(0, []);
        }

        public async Task MarkAllReadAsync()
        {
            using var response = await SendAsync(HttpMethod.Post, "api/alerts/notifications/read");
        }

        private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, HttpContent? content = null)
        {
            using var request = new HttpRequestMessage(method, path) { Content = content };
            HttpResponseMessage response;
            try
            {
                response = await _http.SendAsync(request);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                throw new HttpRequestException("Không kết nối được máy chủ.", ex);
            }

            if (response.IsSuccessStatusCode)
            {
                return response;
            }

            var status = response.StatusCode;
            response.Dispose();
            throw new HttpRequestException(status switch
            {
                HttpStatusCode.Unauthorized => "Bạn cần đăng nhập để dùng cảnh báo tin mới.",
                HttpStatusCode.NotFound => "Cảnh báo không còn tồn tại.",
                HttpStatusCode.BadRequest => "Thông tin tìm kiếm không hợp lệ.",
                _ => "Máy chủ đang lỗi, hãy thử lại sau.",
            }, null, status);
        }
    }

    public sealed record ToggleAlertDto(bool IsEnabled);

    public sealed record AlertNotificationDto(
        int Id, int AlertId, string AlertName, int RoomId, string RoomTitle,
        decimal MonthlyRent, bool IsRead, string CreatedAt);

    public sealed record AlertInbox(int UnreadCount, List<AlertNotificationDto> Items);

    [JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
    [JsonSerializable(typeof(SavedSearchAlert))]
    [JsonSerializable(typeof(List<SavedSearchAlert>))]
    [JsonSerializable(typeof(ToggleAlertDto))]
    [JsonSerializable(typeof(AlertInbox))]
    internal sealed partial class AlertJsonContext : JsonSerializerContext
    {
    }
}
