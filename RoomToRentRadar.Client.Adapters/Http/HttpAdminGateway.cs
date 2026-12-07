using System.Globalization;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Utilities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;

namespace RoomToRentRadar.Client.Adapters.Http;

/// <summary>
/// Admin gateway: landlord approval (UC-40), moderation (T08.4) and reports (T12.3).
/// Moderation mutations send a strong <c>If-Match: "&lt;expectedVersion&gt;"</c> header (ADR-012).
/// </summary>
public sealed class HttpAdminGateway : IAdminGateway
{
    private const string IfMatchHeaderName = "If-Match";
    private readonly HttpClient _httpClient;
    private readonly ILogger<HttpAdminGateway>? _logger;

    public HttpAdminGateway(HttpClient httpClient, ILogger<HttpAdminGateway>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _httpClient = httpClient;
        _logger = logger;
    }

    // ---------------------------------------------------------------- UC-40 landlord approval

    public async Task<PagedResult<PendingLandlordDto>> ListPendingLandlordsAsync(
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        var url = $"/api/admin/landlords?pageNumber={pageNumber.ToString(CultureInfo.InvariantCulture)}" +
                  $"&pageSize={pageSize.ToString(CultureInfo.InvariantCulture)}";

        using var response = await _httpClient.GetAsync(url, ct);
        return await ApiResponseReader.ReadAsync<PagedResult<PendingLandlordDto>>(response, _logger, ct);
    }

    public async Task<UserProfileDto> ApproveLandlordAsync(string userId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        using var httpRequest = new HttpRequestMessage(
            HttpMethod.Patch,
            $"/api/auth/admin/landlords/{Uri.EscapeDataString(userId.Trim())}/approve");
        using var response = await _httpClient.SendAsync(httpRequest, ct);
        return await ApiResponseReader.ReadAsync<UserProfileDto>(response, _logger, ct);
    }

    // ---------------------------------------------------------------- T08.4 moderation

    public async Task<PagedResult<ModerationRoomSummaryDto>> ListModerationRoomsAsync(
        ModerationQueue queue,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        var queueValue = queue.ToString().ToLowerInvariant();
        var url = $"/api/admin/rooms?queue={queueValue}" +
                  $"&pageNumber={pageNumber.ToString(CultureInfo.InvariantCulture)}" +
                  $"&pageSize={pageSize.ToString(CultureInfo.InvariantCulture)}";

        using var response = await _httpClient.GetAsync(url, ct);
        var page = await ApiResponseReader.ReadAsync<PagedResult<ModerationRoomSummaryDto>>(response, _logger, ct);

        return page with
        {
            Items = page.Items
                .Select(item => item with { CoverThumbUrl = Rewrite(item.CoverThumbUrl) })
                .ToList()
        };
    }

    public async Task<ModerationRoomDto> GetModerationRoomAsync(string roomId, CancellationToken ct = default)
    {
        using var response = await _httpClient.GetAsync(BuildRoomUrl(roomId), ct);
        var detail = await ApiResponseReader.ReadAsync<ModerationRoomDto>(response, _logger, ct);
        return detail with { Photos = RewritePhotos(detail.Photos) };
    }

    public async Task<MyListingDetailDto> ApproveListingAsync(
        string roomId,
        ApproveListingRequest request,
        long expectedVersion,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var httpRequest = CreateMutationRequest(roomId, "approve", expectedVersion);
        httpRequest.Content = JsonContent.Create(request, options: ApiResponseReader.JsonOptions);
        return await SendMutationAsync(httpRequest, ct);
    }

    public async Task<MyListingDetailDto> RejectListingAsync(
        string roomId,
        ReasonRequest request,
        long expectedVersion,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var httpRequest = CreateMutationRequest(roomId, "reject", expectedVersion);
        httpRequest.Content = JsonContent.Create(request, options: ApiResponseReader.JsonOptions);
        return await SendMutationAsync(httpRequest, ct);
    }

    public async Task<MyListingDetailDto> SuspendListingAsync(
        string roomId,
        ReasonRequest request,
        long expectedVersion,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var httpRequest = CreateMutationRequest(roomId, "suspend", expectedVersion);
        httpRequest.Content = JsonContent.Create(request, options: ApiResponseReader.JsonOptions);
        return await SendMutationAsync(httpRequest, ct);
    }

    public async Task<MyListingDetailDto> AcknowledgeListingChangesAsync(
        string roomId,
        long expectedVersion,
        CancellationToken ct = default)
    {
        using var httpRequest = CreateMutationRequest(roomId, "acknowledge-changes", expectedVersion);
        return await SendMutationAsync(httpRequest, ct);
    }

    // ---------------------------------------------------------------- T12.3 stubs

    public async Task<PagedResult<ReportDto>> ListReportsAsync(ReportStatus? status = null, int pageNumber = 1, int pageSize = 20, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

        var url = status.HasValue
            ? $"/api/admin/reports?status={Uri.EscapeDataString(status.Value.ToString())}&pageNumber={pageNumber}&pageSize={pageSize}"
            : $"/api/admin/reports?pageNumber={pageNumber}&pageSize={pageSize}";

        using var response = await _httpClient.GetAsync(url, ct);
        return await ApiResponseReader.ReadAsync<PagedResult<ReportDto>>(response, _logger, ct);
    }

    public async Task<ReportDto> ResolveReportAsync(string reportId, ResolveReportRequest request, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reportId);
        ArgumentNullException.ThrowIfNull(request);

        var url = $"/api/admin/reports/{Uri.EscapeDataString(reportId.Trim())}/resolve";
        using var response = await _httpClient.PostAsJsonAsync(url, request, ApiResponseReader.JsonOptions, ct);
        return await ApiResponseReader.ReadAsync<ReportDto>(response, _logger, ct);
    }

    // ---------------------------------------------------------------- helpers

    private async Task<MyListingDetailDto> SendMutationAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var response = await _httpClient.SendAsync(request, ct);
        var detail = await ApiResponseReader.ReadAsync<MyListingDetailDto>(response, _logger, ct);
        return detail with { Photos = RewritePhotos(detail.Photos) };
    }

    private static HttpRequestMessage CreateMutationRequest(string roomId, string action, long expectedVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        if (expectedVersion < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(expectedVersion),
                expectedVersion,
                "Expected version must be a positive concurrency version.");
        }

        var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"{BuildRoomUrl(roomId)}/{action}");
        request.Headers.TryAddWithoutValidation(
            IfMatchHeaderName,
            $"\"{expectedVersion.ToString(CultureInfo.InvariantCulture)}\"");
        return request;
    }

    private static string BuildRoomUrl(string roomId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        return $"/api/admin/rooms/{Uri.EscapeDataString(roomId)}";
    }

    private IReadOnlyList<PhotoDto> RewritePhotos(IReadOnlyList<PhotoDto> photos) =>
        photos.Select(photo => photo with
        {
            ThumbUrl = Rewrite(photo.ThumbUrl)!,
            MediumUrl = Rewrite(photo.MediumUrl)!,
            OriginalUrl = Rewrite(photo.OriginalUrl)!
        }).ToList();

    private string? Rewrite(string? url) => MediaUrlRewriter.Rewrite(url, _httpClient.BaseAddress);
}
