using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;

namespace RoomToRentRadar.Client.Adapters.Http;

/// <summary>
/// HTTP gateway for <c>reportRoom</c> (<c>POST /api/rooms/{roomId}/reports</c>, US12 / T12.2, BR-RPT-01..03).
/// Auth tokens and network error normalization are handled by the shared HTTP message pipeline.
/// </summary>
public sealed class HttpReportGateway : IReportGateway
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<HttpReportGateway>? _logger;

    public HttpReportGateway(HttpClient httpClient, ILogger<HttpReportGateway>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<ReportCreatedDto> ReportRoomAsync(
        string roomId,
        CreateReportRequest request,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        ArgumentNullException.ThrowIfNull(request);

        var url = $"/api/rooms/{Uri.EscapeDataString(roomId.Trim())}/reports";
        using var response = await _httpClient.PostAsJsonAsync(url, request, ApiResponseReader.JsonOptions, ct);
        return await ApiResponseReader.ReadAsync<ReportCreatedDto>(response, _logger, ct);
    }
}
