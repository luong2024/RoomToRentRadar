using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RoomToRentRadar.Services.Api
{
    /// <summary>
    /// US13 / T13.2: <see cref="IListingReportRepository"/> backed by ReportsController (T13.1).
    /// The reporter is taken from the JWT by the server, so only the room, reason and note are sent.
    /// Failures become <see cref="HttpRequestException"/> with a Vietnamese message.
    /// </summary>
    public sealed class ApiListingReportRepository : IListingReportRepository
    {
        private readonly HttpClient _http;

        public ApiListingReportRepository(HttpClient http) => _http = http;

        public async Task<int> SubmitReportAsync(ListingReport report)
        {
            ArgumentNullException.ThrowIfNull(report);

            using var content = JsonContent.Create(
                new SubmitReportDto(report.RoomId, report.Reason, report.Note), ReportJsonContext.Default.SubmitReportDto);
            using var response = await SendAsync(HttpMethod.Post, "api/reports", content);
            var saved = await response.Content.ReadFromJsonAsync(ReportJsonContext.Default.ReportDto);
            return saved?.Id ?? 0;
        }

        /// <summary>Moderation queue (Admin only; other callers get an error message).</summary>
        public async Task<List<ListingReport>> ListPendingReportsAsync()
        {
            using var response = await SendAsync(HttpMethod.Get, "api/reports/pending");
            var items = await response.Content.ReadFromJsonAsync(ReportJsonContext.Default.ListReportDto) ?? [];
            return items.Select(r => new ListingReport
            {
                Id = r.Id, RoomId = r.RoomId, ReporterUserId = r.ReporterUserId, Reason = r.Reason,
                Note = r.Note, Status = r.Status, CreatedAt = r.CreatedAt,
            }).ToList();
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
                throw new HttpRequestException("Không kết nối được máy chủ. Hãy kiểm tra mạng rồi thử lại.", ex);
            }

            if (response.IsSuccessStatusCode)
            {
                return response;
            }

            var status = response.StatusCode;
            response.Dispose();
            throw new HttpRequestException(status switch
            {
                HttpStatusCode.Unauthorized => "Bạn cần đăng nhập để báo cáo tin đăng.",
                HttpStatusCode.Forbidden => "Bạn không có quyền thực hiện thao tác này.",
                HttpStatusCode.BadRequest => "Nội dung báo cáo không hợp lệ.",
                _ => "Máy chủ đang lỗi, hãy thử lại sau.",
            }, null, status);
        }
    }

    internal sealed record SubmitReportDto(int RoomId, string Reason, string? Note);

    internal sealed record ReportDto(
        int Id, int RoomId, int ReporterUserId, string Reason, string Note, string Status, string CreatedAt);

    [JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
    [JsonSerializable(typeof(SubmitReportDto))]
    [JsonSerializable(typeof(ReportDto))]
    [JsonSerializable(typeof(List<ReportDto>))]
    internal sealed partial class ReportJsonContext : JsonSerializerContext
    {
    }
}
