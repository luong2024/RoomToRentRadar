using System.Net;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.Moderation;
using RoomToRentRadar.Models.RoomListings;

namespace RoomToRentRadar.Services.Moderation;

/// <summary>
/// HTTP adapter for Admin room moderation endpoints:
/// <c>GET /api/v1/admin/rooms/pending</c>, <c>POST /api/v1/admin/rooms/{id}/approve</c>,
/// and <c>POST /api/v1/admin/rooms/{id}/reject</c>.
/// </summary>
public sealed partial class AdminModerationService : IAdminModerationService
{
    public const int MinRejectReasonLength = 5;
    public const int MaxRejectReasonLength = 500;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    private readonly IApiClient _apiClient;

    public AdminModerationService(IApiClient apiClient)
    {
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
    }

    public async Task<AdminModerationQueueResult> GetPendingRoomsAsync(
        string? campusId = null,
        int page = 1,
        int pageSize = DefaultPageSize,
        string sortOrder = "asc",
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (page < 1)
        {
            return AdminModerationQueueResult.Failure(
                "Số trang không hợp lệ.",
                AdminModerationErrorKind.Validation);
        }

        if (pageSize is < 1 or > MaxPageSize)
        {
            return AdminModerationQueueResult.Failure(
                $"Kích thước trang phải nằm trong khoảng 1–{MaxPageSize}.",
                AdminModerationErrorKind.Validation);
        }

        var normalizedSortOrder = string.IsNullOrWhiteSpace(sortOrder)
            ? "asc"
            : sortOrder.Trim().ToLowerInvariant();

        if (normalizedSortOrder is not ("asc" or "desc"))
        {
            return AdminModerationQueueResult.Failure(
                "Thứ tự sắp xếp chỉ hỗ trợ 'asc' hoặc 'desc'.",
                AdminModerationErrorKind.Validation);
        }

        var normalizedCampus = NormalizeCampusFilter(campusId);
        var endpoint = BuildPendingEndpoint(normalizedCampus, page, pageSize, normalizedSortOrder);

        try
        {
            var response = await _apiClient.GetAsync<PagedResponse<PendingRoomModerationItem>>(endpoint, ct);
            if (response is null)
            {
                return AdminModerationQueueResult.Failure(
                    "Không nhận được dữ liệu hàng đợi kiểm duyệt từ máy chủ.",
                    AdminModerationErrorKind.Server);
            }

            return AdminModerationQueueResult.Success(
                response.Items ?? [],
                response.Page > 0 ? response.Page : page,
                response.PageSize > 0 ? response.PageSize : pageSize,
                Math.Max(0, response.TotalCount));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return AdminModerationQueueResult.Failure(
                "Kết nối máy chủ quá thời gian chờ. Vui lòng thử lại.",
                AdminModerationErrorKind.Network);
        }
        catch (ApiValidationException)
        {
            return AdminModerationQueueResult.Failure(
                "Tham số lọc danh sách chờ duyệt không hợp lệ.",
                AdminModerationErrorKind.Validation);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is { } status)
        {
            var (kind, message) = MapQueueHttpFailure(status);
            return AdminModerationQueueResult.Failure(message, kind);
        }
        catch (HttpRequestException)
        {
            return AdminModerationQueueResult.Failure(
                "Không thể kết nối đến máy chủ. Vui lòng kiểm tra kết nối mạng và thử lại.",
                AdminModerationErrorKind.Network);
        }
        catch (Exception)
        {
            return AdminModerationQueueResult.Failure(
                "Không thể tải danh sách tin chờ duyệt. Vui lòng thử lại.",
                AdminModerationErrorKind.Unknown);
        }
    }

    public Task<AdminModerationActionResult> ApproveRoomAsync(Guid roomId, CancellationToken ct = default)
    {
        if (roomId == Guid.Empty)
        {
            return Task.FromResult(AdminModerationActionResult.Failure(
                "Mã phòng trọ không hợp lệ.",
                AdminModerationErrorKind.Validation));
        }

        return ApproveRoomAsync(roomId.ToString("D"), ct);
    }

    public async Task<AdminModerationActionResult> ApproveRoomAsync(string roomId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(roomId))
        {
            return AdminModerationActionResult.Failure(
                "Mã phòng trọ không hợp lệ.",
                AdminModerationErrorKind.Validation);
        }

        var normalizedId = roomId.Trim();
        var endpoint = $"api/v1/admin/rooms/{Uri.EscapeDataString(normalizedId)}/approve";

        try
        {
            var decision = await _apiClient.PostAsync<object, RoomModerationDecisionResult>(
                endpoint,
                new { },
                ct);

            if (decision is null || string.IsNullOrWhiteSpace(decision.RoomId))
            {
                return AdminModerationActionResult.Failure(
                    "Không thể xác nhận kết quả phê duyệt từ máy chủ. Vui lòng làm mới danh sách.",
                    AdminModerationErrorKind.Server);
            }

            return AdminModerationActionResult.Success(decision);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return AdminModerationActionResult.Failure(
                "Yêu cầu phê duyệt quá thời gian chờ. Hãy làm mới danh sách để kiểm tra trạng thái.",
                AdminModerationErrorKind.Network);
        }
        catch (ApiValidationException)
        {
            return AdminModerationActionResult.Failure(
                "Tin đăng chưa đủ điều kiện phê duyệt.",
                AdminModerationErrorKind.Validation);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is { } status)
        {
            var (kind, message) = MapDecisionHttpFailure(status, isApprove: true);
            return AdminModerationActionResult.Failure(message, kind);
        }
        catch (HttpRequestException)
        {
            return AdminModerationActionResult.Failure(
                "Mất kết nối mạng khi gửi phê duyệt. Vui lòng kiểm tra kết nối và thử lại.",
                AdminModerationErrorKind.Network);
        }
        catch (Exception)
        {
            return AdminModerationActionResult.Failure(
                "Không thể phê duyệt tin đăng lúc này. Vui lòng thử lại.",
                AdminModerationErrorKind.Unknown);
        }
    }

    public Task<AdminModerationActionResult> RejectRoomAsync(Guid roomId, string reason, CancellationToken ct = default)
    {
        if (roomId == Guid.Empty)
        {
            return Task.FromResult(AdminModerationActionResult.Failure(
                "Mã phòng trọ không hợp lệ.",
                AdminModerationErrorKind.Validation));
        }

        return RejectRoomAsync(roomId.ToString("D"), reason, ct);
    }

    public async Task<AdminModerationActionResult> RejectRoomAsync(string roomId, string reason, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(roomId))
        {
            return AdminModerationActionResult.Failure(
                "Mã phòng trọ không hợp lệ.",
                AdminModerationErrorKind.Validation);
        }

        var validationError = ValidateRejectionReason(reason);
        if (validationError is not null)
        {
            return AdminModerationActionResult.Failure(validationError, AdminModerationErrorKind.Validation);
        }

        var normalizedId = roomId.Trim();
        var trimmedReason = reason.Trim();
        var endpoint = $"api/v1/admin/rooms/{Uri.EscapeDataString(normalizedId)}/reject";
        var payload = new RejectRoomModerationPayload(trimmedReason);

        try
        {
            var decision = await _apiClient.PostAsync<RejectRoomModerationPayload, RoomModerationDecisionResult>(
                endpoint,
                payload,
                ct);

            if (decision is null || string.IsNullOrWhiteSpace(decision.RoomId))
            {
                return AdminModerationActionResult.Failure(
                    "Không thể xác nhận kết quả từ chối từ máy chủ. Vui lòng làm mới danh sách.",
                    AdminModerationErrorKind.Server);
            }

            return AdminModerationActionResult.Success(decision);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return AdminModerationActionResult.Failure(
                "Yêu cầu từ chối quá thời gian chờ. Hãy làm mới danh sách để kiểm tra trạng thái.",
                AdminModerationErrorKind.Network);
        }
        catch (ApiValidationException)
        {
            return AdminModerationActionResult.Failure(
                $"Lý do từ chối không hợp lệ (yêu cầu {MinRejectReasonLength}–{MaxRejectReasonLength} ký tự).",
                AdminModerationErrorKind.Validation);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is { } status)
        {
            var (kind, message) = MapDecisionHttpFailure(status, isApprove: false);
            return AdminModerationActionResult.Failure(message, kind);
        }
        catch (HttpRequestException)
        {
            return AdminModerationActionResult.Failure(
                "Mất kết nối mạng khi gửi quyết định từ chối. Vui lòng kiểm tra kết nối và thử lại.",
                AdminModerationErrorKind.Network);
        }
        catch (Exception)
        {
            return AdminModerationActionResult.Failure(
                "Không thể từ chối tin đăng lúc này. Vui lòng thử lại.",
                AdminModerationErrorKind.Unknown);
        }
    }

    public static string? ValidateRejectionReason(string? reason)
    {
        var trimmed = reason?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return "Vui lòng nhập lý do từ chối tin đăng.";
        }

        if (trimmed.Length < MinRejectReasonLength || trimmed.Length > MaxRejectReasonLength)
        {
            return $"Lý do từ chối phải từ {MinRejectReasonLength} đến {MaxRejectReasonLength} ký tự.";
        }

        return null;
    }

    internal static string? NormalizeCampusFilter(string? campusId)
    {
        if (string.IsNullOrWhiteSpace(campusId))
        {
            return null;
        }

        var trimmed = campusId.Trim();
        return string.Equals(trimmed, "all", StringComparison.OrdinalIgnoreCase)
            ? null
            : trimmed;
    }

    internal static string BuildPendingEndpoint(string? campusId, int page, int pageSize, string sortOrder)
    {
        var campusQuery = string.IsNullOrWhiteSpace(campusId)
            ? string.Empty
            : $"campusId={Uri.EscapeDataString(campusId)}&";

        return $"api/v1/admin/rooms/pending?{campusQuery}page={page}&pageSize={pageSize}&sortOrder={Uri.EscapeDataString(sortOrder)}";
    }

    private static (AdminModerationErrorKind Kind, string Message) MapQueueHttpFailure(HttpStatusCode status) => status switch
    {
        HttpStatusCode.BadRequest => (AdminModerationErrorKind.Validation, "Bộ lọc hàng đợi kiểm duyệt không hợp lệ."),
        HttpStatusCode.Unauthorized => (AdminModerationErrorKind.Unauthorized, "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại với tài khoản Admin."),
        HttpStatusCode.Forbidden => (AdminModerationErrorKind.Forbidden, "Tài khoản hiện tại không có quyền truy cập chức năng kiểm duyệt Admin."),
        HttpStatusCode.NotFound => (AdminModerationErrorKind.NotFound, "Không tìm thấy dịch vụ hàng đợi kiểm duyệt (404)."),
        _ when (int)status >= 500 => (AdminModerationErrorKind.Server, $"Lỗi máy chủ ({(int)status}). Vui lòng thử lại sau."),
        _ => (AdminModerationErrorKind.Unknown, $"Không thể tải danh sách chờ duyệt (HTTP {(int)status}).")
    };

    private static (AdminModerationErrorKind Kind, string Message) MapDecisionHttpFailure(HttpStatusCode status, bool isApprove) => status switch
    {
        HttpStatusCode.BadRequest => (
            AdminModerationErrorKind.Validation,
            isApprove
                ? "Tin đăng không đủ điều kiện phê duyệt hoặc dữ liệu không hợp lệ."
                : $"Lý do từ chối không hợp lệ (cần {MinRejectReasonLength}–{MaxRejectReasonLength} ký tự)."),
        HttpStatusCode.Unauthorized => (
            AdminModerationErrorKind.Unauthorized,
            "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại để tiếp tục kiểm duyệt."),
        HttpStatusCode.Forbidden => (
            AdminModerationErrorKind.Forbidden,
            "Bạn không có quyền thực hiện thao tác kiểm duyệt này (yêu cầu quyền Admin)."),
        HttpStatusCode.NotFound => (
            AdminModerationErrorKind.NotFound,
            "Tin đăng không còn tồn tại hoặc đã bị chủ trọ gỡ bỏ."),
        HttpStatusCode.Conflict => (
            AdminModerationErrorKind.Conflict,
            "Tin đăng này đã được quản trị viên khác xử lý hoặc vừa được cập nhật trạng thái."),
        _ when (int)status >= 500 => (
            AdminModerationErrorKind.Server,
            $"Lỗi máy chủ ({(int)status}) khi cập nhật trạng thái kiểm duyệt. Vui lòng thử lại."),
        _ => (
            AdminModerationErrorKind.Unknown,
            $"Không thể cập nhật trạng thái kiểm duyệt (HTTP {(int)status}).")
    };
}
