using System.Globalization;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Utilities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Requests.Audit;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Audit;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;

namespace RoomToRentRadar.Client.Adapters.Http;

/// <summary>
/// Admin gateway: US19 landlord verification and user management (T19.2), listing moderation (T08.4),
/// report resolution (T12.3), plus the legacy T13.5 <c>approveLandlord</c> stub.
/// State-mutating endpoints send a strong <c>If-Match: "&lt;expectedVersion&gt;"</c> header (ADR-012).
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

    // ---------------------------------------------------------------- US19 landlord verification & user management (T19.2)

    public async Task<PagedResult<PendingLandlordDto>> ListPendingLandlordsAsync(
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

        var url = $"/api/admin/landlords?pageNumber={pageNumber.ToString(CultureInfo.InvariantCulture)}" +
                  $"&pageSize={pageSize.ToString(CultureInfo.InvariantCulture)}";

        using var response = await _httpClient.GetAsync(url, ct);
        return await ApiResponseReader.ReadAsync<PagedResult<PendingLandlordDto>>(response, _logger, ct);
    }

    public Task<UserProfileDto> ApproveLandlordAsync(string userId, CancellationToken ct = default) =>
        Pending.For<UserProfileDto>("T13.5", "approveLandlord");

    public async Task<AdminUserDetailDto> ApproveLandlordAdminAsync(
        string userId,
        long expectedVersion,
        CancellationToken ct = default)
    {
        using var httpRequest = CreateUserMutationRequest("/api/admin/landlords", userId, "approve", expectedVersion);
        return await SendAdminUserMutationAsync(httpRequest, ct);
    }

    public async Task<AdminUserDetailDto> RejectLandlordAsync(
        string userId,
        ReasonRequest request,
        long expectedVersion,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var httpRequest = CreateUserMutationRequest("/api/admin/landlords", userId, "reject", expectedVersion);
        httpRequest.Content = JsonContent.Create(request, options: ApiResponseReader.JsonOptions);
        return await SendAdminUserMutationAsync(httpRequest, ct);
    }

    public async Task<PagedResult<AdminUserSummaryDto>> ListAdminUsersAsync(
        string? search = null,
        string? role = null,
        string? status = null,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

        var queryParts = new List<string>(5);
        if (!string.IsNullOrWhiteSpace(search))
        {
            queryParts.Add($"search={Uri.EscapeDataString(search.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(role))
        {
            queryParts.Add($"role={Uri.EscapeDataString(role.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            queryParts.Add($"status={Uri.EscapeDataString(status.Trim())}");
        }

        queryParts.Add($"pageNumber={pageNumber.ToString(CultureInfo.InvariantCulture)}");
        queryParts.Add($"pageSize={pageSize.ToString(CultureInfo.InvariantCulture)}");

        var url = $"/api/admin/users?{string.Join("&", queryParts)}";
        using var response = await _httpClient.GetAsync(url, ct);
        return await ApiResponseReader.ReadAsync<PagedResult<AdminUserSummaryDto>>(response, _logger, ct);
    }

    public async Task<AdminUserDetailDto> GetAdminUserAsync(string userId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        var url = $"/api/admin/users/{Uri.EscapeDataString(userId.Trim())}";
        using var response = await _httpClient.GetAsync(url, ct);
        return await ApiResponseReader.ReadAsync<AdminUserDetailDto>(response, _logger, ct);
    }

    public async Task<AdminUserDetailDto> LockUserAsync(
        string userId,
        ReasonRequest request,
        long expectedVersion,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var httpRequest = CreateUserMutationRequest("/api/admin/users", userId, "lock", expectedVersion);
        httpRequest.Content = JsonContent.Create(request, options: ApiResponseReader.JsonOptions);
        return await SendAdminUserMutationAsync(httpRequest, ct);
    }

    public async Task<AdminUserDetailDto> UnlockUserAsync(
        string userId,
        long expectedVersion,
        CancellationToken ct = default)
    {
        using var httpRequest = CreateUserMutationRequest("/api/admin/users", userId, "unlock", expectedVersion);
        return await SendAdminUserMutationAsync(httpRequest, ct);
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

    public async Task<PagedResult<ReportDto>> ListReportsAsync(
        ReportStatus? status = null,
        int pageNumber = 1,
        int pageSize = 20,
        ReportTargetType? targetType = null,
        ReportReason? reason = null,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

        var queryParts = new List<string>(5);
        if (status.HasValue)
        {
            queryParts.Add($"status={Uri.EscapeDataString(status.Value.ToString())}");
        }

        if (targetType.HasValue)
        {
            queryParts.Add($"targetType={Uri.EscapeDataString(targetType.Value.ToString())}");
        }

        if (reason.HasValue)
        {
            queryParts.Add($"reason={Uri.EscapeDataString(reason.Value.ToString())}");
        }

        queryParts.Add($"pageNumber={pageNumber}");
        queryParts.Add($"pageSize={pageSize}");

        var url = $"/api/admin/reports?{string.Join("&", queryParts)}";
        using var response = await _httpClient.GetAsync(url, ct);
        return await ApiResponseReader.ReadAsync<PagedResult<ReportDto>>(response, _logger, ct);
    }

    public async Task<ReportDetailDto> GetReportDetailAsync(string reportId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reportId);

        var url = $"/api/admin/reports/{Uri.EscapeDataString(reportId.Trim())}";
        using var response = await _httpClient.GetAsync(url, ct);
        var detail = await ApiResponseReader.ReadAsync<ReportDetailDto>(response, _logger, ct);
        if (detail.Listing is null)
        {
            return detail;
        }

        return detail with
        {
            Listing = detail.Listing with
            {
                CoverThumbUrl = Rewrite(detail.Listing.CoverThumbUrl)
            }
        };
    }

    public async Task<ReportDto> ResolveReportAsync(
        string reportId,
        ResolveReportRequest request,
        long expectedVersion,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reportId);
        ArgumentNullException.ThrowIfNull(request);
        if (expectedVersion < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(expectedVersion),
                expectedVersion,
                "Expected version must be a positive concurrency version.");
        }

        var url = $"/api/admin/reports/{Uri.EscapeDataString(reportId.Trim())}/resolve";
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, url);
        httpRequest.Headers.TryAddWithoutValidation(
            IfMatchHeaderName,
            $"\"{expectedVersion.ToString(CultureInfo.InvariantCulture)}\"");
        httpRequest.Content = JsonContent.Create(request, options: ApiResponseReader.JsonOptions);

        using var response = await _httpClient.SendAsync(httpRequest, ct);
        return await ApiResponseReader.ReadAsync<ReportDto>(response, _logger, ct);
    }

    // ---------------------------------------------------------------- helpers

    private async Task<AdminUserDetailDto> SendAdminUserMutationAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var response = await _httpClient.SendAsync(request, ct);
        return await ApiResponseReader.ReadAsync<AdminUserDetailDto>(response, _logger, ct);
    }

    private static HttpRequestMessage CreateUserMutationRequest(string baseRoute, string userId, string action, long expectedVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        if (expectedVersion < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(expectedVersion),
                expectedVersion,
                "Expected version must be a positive concurrency version.");
        }

        var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"{baseRoute}/{Uri.EscapeDataString(userId.Trim())}/{action}");
        request.Headers.TryAddWithoutValidation(
            IfMatchHeaderName,
            $"\"{expectedVersion.ToString(CultureInfo.InvariantCulture)}\"");
        return request;
    }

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

    // ---------------------------------------------------------------- US21 dashboard, campuses & audit logs (T21.2)

    public async Task<AdminDashboardSummaryDto> GetAdminDashboardSummaryAsync(CancellationToken ct = default)
    {
        using var response = await _httpClient.GetAsync("/api/admin/dashboard/summary", ct);
        return await ApiResponseReader.ReadAsync<AdminDashboardSummaryDto>(response, _logger, ct);
    }

    public async Task<IReadOnlyList<AdminCampusDto>> ListAdminCampusesAsync(CancellationToken ct = default)
    {
        using var response = await _httpClient.GetAsync("/api/admin/campuses", ct);
        return await ApiResponseReader.ReadAsync<IReadOnlyList<AdminCampusDto>>(response, _logger, ct);
    }

    public async Task<AdminCampusDto> GetAdminCampusAsync(string campusId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(campusId);

        var url = $"/api/admin/campuses/{Uri.EscapeDataString(campusId.Trim())}";
        using var response = await _httpClient.GetAsync(url, ct);
        return await ApiResponseReader.ReadAsync<AdminCampusDto>(response, _logger, ct);
    }

    public async Task<AdminCampusDto> UpdateAdminCampusAsync(
        string campusId,
        UpdateAdminCampusRequest request,
        long expectedVersion,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(campusId);
        ArgumentNullException.ThrowIfNull(request);
        if (expectedVersion < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(expectedVersion),
                expectedVersion,
                "Expected version must be a positive concurrency version.");
        }

        using var httpRequest = new HttpRequestMessage(
            HttpMethod.Put,
            $"/api/admin/campuses/{Uri.EscapeDataString(campusId.Trim())}");
        httpRequest.Headers.TryAddWithoutValidation(
            IfMatchHeaderName,
            $"\"{expectedVersion.ToString(CultureInfo.InvariantCulture)}\"");
        httpRequest.Content = JsonContent.Create(request, options: ApiResponseReader.JsonOptions);

        using var response = await _httpClient.SendAsync(httpRequest, ct);
        return await ApiResponseReader.ReadAsync<AdminCampusDto>(response, _logger, ct);
    }

    public async Task<PagedResult<AuditLogDto>> GetAuditLogsAsync(
        AuditLogQueryRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfLessThan(request.PageNumber, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(request.PageSize, 1);

        var queryParts = new List<string>(8);
        AddOptionalQueryParam(queryParts, "userId", request.UserId);
        AddOptionalQueryParam(queryParts, "actor", request.Actor);
        AddOptionalQueryParam(queryParts, "action", request.Action);
        AddOptionalQueryParam(queryParts, "entityType", request.EntityType);

        if (request.FromUtc.HasValue)
        {
            queryParts.Add($"fromUtc={Uri.EscapeDataString(request.FromUtc.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture))}");
        }

        if (request.ToUtc.HasValue)
        {
            queryParts.Add($"toUtc={Uri.EscapeDataString(request.ToUtc.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture))}");
        }

        queryParts.Add($"pageNumber={request.PageNumber.ToString(CultureInfo.InvariantCulture)}");
        queryParts.Add($"pageSize={request.PageSize.ToString(CultureInfo.InvariantCulture)}");

        var url = $"/api/admin/audit-logs?{string.Join("&", queryParts)}";
        using var response = await _httpClient.GetAsync(url, ct);
        return await ApiResponseReader.ReadAsync<PagedResult<AuditLogDto>>(response, _logger, ct);
    }

    private static void AddOptionalQueryParam(List<string> queryParts, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            queryParts.Add($"{name}={Uri.EscapeDataString(value.Trim())}");
        }
    }
}
