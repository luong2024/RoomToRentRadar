using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;

namespace RoomToRentRadar.Client.Adapters.Http;

/// <summary>
/// HTTP gateway for <c>reportRoom</c>, <c>reportUser</c>, and <c>listMyReports</c>
/// (US12 / T12.2, US18 / T18.1, BR-RPT-01..07).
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

    public async Task<ReportCreatedDto> ReportUserAsync(
        string userId,
        CreateReportRequest request,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentNullException.ThrowIfNull(request);

        var url = $"/api/users/{Uri.EscapeDataString(userId.Trim())}/reports";
        using var response = await _httpClient.PostAsJsonAsync(url, request, ApiResponseReader.JsonOptions, ct);
        return await ApiResponseReader.ReadAsync<ReportCreatedDto>(response, _logger, ct);
    }

    public async Task<PagedResult<MyReportDto>> ListMyReportsAsync(
        ReportStatus? status = null,
        ReportTargetType? targetType = null,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

        var queryParts = new List<string>(4);
        if (status.HasValue)
        {
            queryParts.Add($"status={Uri.EscapeDataString(status.Value.ToString())}");
        }

        if (targetType.HasValue)
        {
            queryParts.Add($"targetType={Uri.EscapeDataString(targetType.Value.ToString())}");
        }

        queryParts.Add($"pageNumber={pageNumber}");
        queryParts.Add($"pageSize={pageSize}");

        var url = $"/api/me/reports?{string.Join("&", queryParts)}";
        using var response = await _httpClient.GetAsync(url, ct);
        return await ApiResponseReader.ReadAsync<PagedResult<MyReportDto>>(response, _logger, ct);
    }
}
