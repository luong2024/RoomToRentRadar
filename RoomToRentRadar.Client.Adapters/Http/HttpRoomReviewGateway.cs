using System.Globalization;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Ports.Contracts.Requests.Reviews;
using RoomToRentRadar.Ports.Contracts.Responses.Reviews;

namespace RoomToRentRadar.Client.Adapters.Http;

/// <summary>
/// HTTP gateway for room rating summaries and student reviews (<c>/api/rooms/{roomId}/reviews</c>, US16).
/// Auth tokens and network error normalization are handled by the shared HTTP message pipeline.
/// </summary>
public sealed class HttpRoomReviewGateway : IRoomReviewGateway
{
    private const string IfMatchHeaderName = "If-Match";

    private readonly HttpClient _httpClient;
    private readonly ILogger<HttpRoomReviewGateway>? _logger;

    public HttpRoomReviewGateway(HttpClient httpClient, ILogger<HttpRoomReviewGateway>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<RoomReviewsPageDto> ListReviewsAsync(
        string roomId,
        int pageNumber = 1,
        int pageSize = 10,
        CancellationToken ct = default)
    {
        var baseRoute = BuildReviewsBaseUrl(roomId);
        var url = string.Create(
            CultureInfo.InvariantCulture,
            $"{baseRoute}?pageNumber={Math.Max(pageNumber, 1)}&pageSize={Math.Max(pageSize, 1)}");

        using var response = await _httpClient.GetAsync(url, ct);
        return await ApiResponseReader.ReadAsync<RoomReviewsPageDto>(response, _logger, ct);
    }

    public async Task<RoomReviewDto> CreateReviewAsync(
        string roomId,
        CreateRoomReviewRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var url = BuildReviewsBaseUrl(roomId);

        using var response = await _httpClient.PostAsJsonAsync(url, request, ApiResponseReader.JsonOptions, ct);
        return await ApiResponseReader.ReadAsync<RoomReviewDto>(response, _logger, ct);
    }

    public async Task<RoomReviewDto> UpdateReviewAsync(
        string roomId,
        string reviewId,
        string ifMatch,
        UpdateRoomReviewRequest request,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ifMatch);
        ArgumentNullException.ThrowIfNull(request);

        var url = BuildReviewItemUrl(roomId, reviewId);
        using var httpRequest = new HttpRequestMessage(HttpMethod.Put, url);
        httpRequest.Headers.TryAddWithoutValidation(IfMatchHeaderName, FormatIfMatchHeader(ifMatch));
        httpRequest.Content = JsonContent.Create(request, options: ApiResponseReader.JsonOptions);

        using var response = await _httpClient.SendAsync(httpRequest, ct);
        return await ApiResponseReader.ReadAsync<RoomReviewDto>(response, _logger, ct);
    }

    public async Task DeleteReviewAsync(
        string roomId,
        string reviewId,
        CancellationToken ct = default)
    {
        var url = BuildReviewItemUrl(roomId, reviewId);
        using var response = await _httpClient.DeleteAsync(url, ct);
        await ApiResponseReader.EnsureSuccessAsync(response, _logger, ct);
    }

    private static string BuildReviewsBaseUrl(string roomId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        return $"/api/rooms/{Uri.EscapeDataString(roomId.Trim())}/reviews";
    }

    private static string BuildReviewItemUrl(string roomId, string reviewId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reviewId);
        return $"{BuildReviewsBaseUrl(roomId)}/{Uri.EscapeDataString(reviewId.Trim())}";
    }

    private static string FormatIfMatchHeader(string ifMatch)
    {
        var trimmed = ifMatch.Trim();
        return trimmed.StartsWith('"') && trimmed.EndsWith('"') && trimmed.Length >= 2
            ? trimmed
            : $"\"{trimmed}\"";
    }
}
