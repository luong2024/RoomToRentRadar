using System.Net;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.Moderation;
using RoomToRentRadar.Models.RoomListings;

namespace RoomToRentRadar.Services.Moderation;

/// <summary>
/// Report review and reported-listing removal endpoints for <see cref="AdminModerationService"/> (T14.4 / US14):
/// <c>GET /api/v1/moderation/reports</c>,
/// <c>PATCH /api/v1/moderation/reports/{reportId}</c>,
/// and <c>POST /api/v1/admin/rooms/{id}/remove</c>.
/// </summary>
public sealed partial class AdminModerationService
{
    public const int MinRemovalReasonLength = 5;
    public const int MaxRemovalReasonLength = 500;
    public const int MaxResolutionNoteLength = 500;

    public async Task<AdminReportQueueResult> GetModerationReportsAsync(
        ModerationReportStatus? status = ModerationReportStatus.Pending,
        int page = 1,
        int pageSize = DefaultPageSize,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (page < 1)
        {
            return AdminReportQueueResult.Failure(
                "Số trang không hợp lệ.",
                AdminModerationErrorKind.Validation);
        }

        if (pageSize is < 1 or > MaxPageSize)
        {
            return AdminReportQueueResult.Failure(
                $"Kích thước trang phải nằm trong khoảng 1–{MaxPageSize}.",
                AdminModerationErrorKind.Validation);
        }

        var endpoint = BuildModerationReportsEndpoint(status, page, pageSize);

        try
        {
            var response = await _apiClient.GetAsync<PagedResponse<ModerationReportItem>>(endpoint, ct);
            if (response is null)
            {
                return AdminReportQueueResult.Failure(
                    "Không nhận được dữ liệu hàng đợi báo cáo từ máy chủ.",
                    AdminModerationErrorKind.Server);
            }

            return AdminReportQueueResult.Success(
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
            return AdminReportQueueResult.Failure(
                "Kết nối máy chủ quá thời gian chờ. Vui lòng thử lại.",
                AdminModerationErrorKind.Network);
        }
        catch (ApiValidationException)
        {
            return AdminReportQueueResult.Failure(
                "Tham số lọc danh sách báo cáo không hợp lệ.",
                AdminModerationErrorKind.Validation);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is { } statusCode)
        {
            var (kind, message) = MapReportQueueHttpFailure(statusCode);
            return AdminReportQueueResult.Failure(message, kind);
        }
        catch (HttpRequestException)
        {
            return AdminReportQueueResult.Failure(
                "Không thể kết nối đến máy chủ. Vui lòng kiểm tra kết nối mạng và thử lại.",
                AdminModerationErrorKind.Network);
        }
        catch (Exception)
        {
            return AdminReportQueueResult.Failure(
                "Không thể tải danh sách báo cáo vi phạm. Vui lòng thử lại.",
                AdminModerationErrorKind.Unknown);
        }
    }

    public async Task<AdminReportReviewActionResult> ReviewReportAsync(
        string reportId,
        string roomId,
        ModerationReportStatus targetStatus,
        string? resolutionNote = null,
        string? expectedETag = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(reportId))
        {
            return AdminReportReviewActionResult.Failure(
                "Mã báo cáo không hợp lệ.",
                AdminModerationErrorKind.Validation);
        }

        if (string.IsNullOrWhiteSpace(roomId))
        {
            return AdminReportReviewActionResult.Failure(
                "Mã phòng trọ không hợp lệ.",
                AdminModerationErrorKind.Validation);
        }

        if (targetStatus == ModerationReportStatus.Pending)
        {
            return AdminReportReviewActionResult.Failure(
                "Trạng thái xử lý báo cáo không hợp lệ.",
                AdminModerationErrorKind.Validation);
        }

        var validationError = ValidateResolutionNote(targetStatus, resolutionNote);
        if (validationError is not null)
        {
            return AdminReportReviewActionResult.Failure(validationError, AdminModerationErrorKind.Validation);
        }

        var normalizedReportId = reportId.Trim();
        var normalizedRoomId = roomId.Trim();
        var normalizedNote = string.IsNullOrWhiteSpace(resolutionNote) ? null : resolutionNote.Trim();
        var normalizedETag = string.IsNullOrWhiteSpace(expectedETag) ? null : expectedETag.Trim();

        var endpoint = $"api/v1/moderation/reports/{Uri.EscapeDataString(normalizedReportId)}";
        var payload = new ReviewListingReportPayload(
            RoomId: normalizedRoomId,
            Status: targetStatus,
            ResolutionNote: normalizedNote,
            ExpectedETag: normalizedETag);

        try
        {
            var updated = await _apiClient.PatchAsync<ReviewListingReportPayload, ModerationReportItem>(
                endpoint,
                payload,
                ct);

            if (updated is null || string.IsNullOrWhiteSpace(updated.ReportId))
            {
                return AdminReportReviewActionResult.Failure(
                    "Không thể xác nhận kết quả cập nhật báo cáo từ máy chủ. Vui lòng làm mới danh sách.",
                    AdminModerationErrorKind.Server);
            }

            return AdminReportReviewActionResult.Success(updated);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return AdminReportReviewActionResult.Failure(
                "Yêu cầu cập nhật báo cáo quá thời gian chờ. Hãy làm mới danh sách để kiểm tra trạng thái.",
                AdminModerationErrorKind.Network);
        }
        catch (ApiValidationException)
        {
            return AdminReportReviewActionResult.Failure(
                "Thông tin xử lý báo cáo không hợp lệ. Vui lòng kiểm tra lại ghi chú và trạng thái.",
                AdminModerationErrorKind.Validation);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is { } statusCode)
        {
            var (kind, message) = MapReportReviewHttpFailure(statusCode);
            return AdminReportReviewActionResult.Failure(message, kind);
        }
        catch (HttpRequestException)
        {
            return AdminReportReviewActionResult.Failure(
                "Mất kết nối mạng khi cập nhật báo cáo. Vui lòng kiểm tra kết nối và thử lại.",
                AdminModerationErrorKind.Network);
        }
        catch (Exception)
        {
            return AdminReportReviewActionResult.Failure(
                "Không thể cập nhật trạng thái báo cáo lúc này. Vui lòng thử lại.",
                AdminModerationErrorKind.Unknown);
        }
    }

    public async Task<AdminRemoveListingActionResult> RemoveReportedListingAsync(
        string roomId,
        string removalReason,
        string? reportId = null,
        string? expectedReportETag = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(roomId))
        {
            return AdminRemoveListingActionResult.Failure(
                "Mã phòng trọ không hợp lệ.",
                AdminModerationErrorKind.Validation);
        }

        var validationError = ValidateRemovalReason(removalReason);
        if (validationError is not null)
        {
            return AdminRemoveListingActionResult.Failure(validationError, AdminModerationErrorKind.Validation);
        }

        var normalizedRoomId = roomId.Trim();
        var trimmedReason = removalReason.Trim();
        var normalizedReportId = string.IsNullOrWhiteSpace(reportId) ? null : reportId.Trim();
        var normalizedReportETag = string.IsNullOrWhiteSpace(expectedReportETag) ? null : expectedReportETag.Trim();
        var endpoint = $"api/v1/admin/rooms/{Uri.EscapeDataString(normalizedRoomId)}/remove";
        var payload = new RemoveReportedListingPayload(trimmedReason, normalizedReportId, normalizedReportETag);

        try
        {
            var removed = await _apiClient.PostJsonWithValidationAsync<RemoveReportedListingPayload, RemoveReportedListingResult>(
                endpoint,
                payload,
                ct);

            if (removed is null || string.IsNullOrWhiteSpace(removed.RoomId))
            {
                return AdminRemoveListingActionResult.Failure(
                    "Không thể xác nhận kết quả gỡ tin đăng từ máy chủ. Vui lòng làm mới danh sách.",
                    AdminModerationErrorKind.Server);
            }

            return AdminRemoveListingActionResult.Success(removed);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return AdminRemoveListingActionResult.Failure(
                "Yêu cầu gỡ tin đăng quá thời gian chờ. Hãy làm mới danh sách để kiểm tra trạng thái.",
                AdminModerationErrorKind.Network);
        }
        catch (ApiValidationException)
        {
            return AdminRemoveListingActionResult.Failure(
                $"Lý do gỡ tin đăng không hợp lệ (yêu cầu {MinRemovalReasonLength}–{MaxRemovalReasonLength} ký tự).",
                AdminModerationErrorKind.Validation);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is { } statusCode)
        {
            var (kind, message) = MapRemoveListingHttpFailure(statusCode);
            return AdminRemoveListingActionResult.Failure(message, kind);
        }
        catch (HttpRequestException)
        {
            return AdminRemoveListingActionResult.Failure(
                "Mất kết nối mạng khi gửi yêu cầu gỡ tin đăng. Vui lòng kiểm tra kết nối và thử lại.",
                AdminModerationErrorKind.Network);
        }
        catch (Exception)
        {
            return AdminRemoveListingActionResult.Failure(
                "Không thể gỡ tin đăng lúc này. Vui lòng thử lại.",
                AdminModerationErrorKind.Unknown);
        }
    }

    public async Task<AdminRoomDetailResult> GetAdminRoomDetailAsync(
        string roomId,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(roomId))
        {
            return AdminRoomDetailResult.Failure(
                "Mã phòng trọ không hợp lệ.",
                AdminModerationErrorKind.Validation);
        }

        var normalizedRoomId = roomId.Trim();
        var endpoint = $"api/v1/admin/rooms/{Uri.EscapeDataString(normalizedRoomId)}";

        try
        {
            var detail = await _apiClient.GetAsync<AdminRoomDetailItem>(endpoint, ct);
            if (detail is null || string.IsNullOrWhiteSpace(detail.Id))
            {
                return AdminRoomDetailResult.Failure(
                    "Không nhận được thông tin chi tiết tin đăng từ máy chủ.",
                    AdminModerationErrorKind.Server);
            }

            return AdminRoomDetailResult.Success(detail);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return AdminRoomDetailResult.Failure(
                "Kết nối máy chủ quá thời gian chờ. Vui lòng thử lại.",
                AdminModerationErrorKind.Network);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is { } statusCode)
        {
            var (kind, message) = MapAdminRoomDetailHttpFailure(statusCode);
            return AdminRoomDetailResult.Failure(message, kind);
        }
        catch (HttpRequestException)
        {
            return AdminRoomDetailResult.Failure(
                "Không thể kết nối đến máy chủ. Vui lòng kiểm tra kết nối mạng và thử lại.",
                AdminModerationErrorKind.Network);
        }
        catch (Exception)
        {
            return AdminRoomDetailResult.Failure(
                "Không thể tải chi tiết tin đăng lúc này. Vui lòng thử lại.",
                AdminModerationErrorKind.Unknown);
        }
    }

    public static string? ValidateResolutionNote(ModerationReportStatus targetStatus, string? note)
    {
        var trimmed = note?.Trim() ?? string.Empty;
        if (targetStatus is ModerationReportStatus.Resolved or ModerationReportStatus.Dismissed &&
            string.IsNullOrWhiteSpace(trimmed))
        {
            return "Vui lòng nhập ghi chú xử lý báo cáo.";
        }

        if (trimmed.Length > MaxResolutionNoteLength)
        {
            return $"Ghi chú xử lý tối đa {MaxResolutionNoteLength} ký tự.";
        }

        return null;
    }

    public static string? ValidateRemovalReason(string? reason)
    {
        var trimmed = reason?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return "Vui lòng nhập lý do gỡ tin đăng.";
        }

        if (trimmed.Length < MinRemovalReasonLength || trimmed.Length > MaxRemovalReasonLength)
        {
            return $"Lý do gỡ tin đăng phải từ {MinRemovalReasonLength} đến {MaxRemovalReasonLength} ký tự.";
        }

        return null;
    }

    internal static string BuildModerationReportsEndpoint(ModerationReportStatus? status, int page, int pageSize)
    {
        var statusValue = status.HasValue
            ? Uri.EscapeDataString(status.Value.ToString())
            : "all";

        return $"api/v1/moderation/reports?status={statusValue}&page={page}&pageSize={pageSize}";
    }

    private static (AdminModerationErrorKind Kind, string Message) MapReportQueueHttpFailure(HttpStatusCode status) => status switch
    {
        HttpStatusCode.BadRequest => (AdminModerationErrorKind.Validation, "Bộ lọc hàng đợi báo cáo không hợp lệ."),
        HttpStatusCode.Unauthorized => (AdminModerationErrorKind.Unauthorized, "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại với tài khoản Admin."),
        HttpStatusCode.Forbidden => (AdminModerationErrorKind.Forbidden, "Tài khoản hiện tại không có quyền xem hàng đợi báo cáo Admin."),
        HttpStatusCode.NotFound => (AdminModerationErrorKind.NotFound, "Không tìm thấy dịch vụ hàng đợi báo cáo (404)."),
        _ when (int)status >= 500 => (AdminModerationErrorKind.Server, $"Lỗi máy chủ ({(int)status}). Vui lòng thử lại sau."),
        _ => (AdminModerationErrorKind.Unknown, $"Không thể tải danh sách báo cáo (HTTP {(int)status}).")
    };

    private static (AdminModerationErrorKind Kind, string Message) MapReportReviewHttpFailure(HttpStatusCode status) => status switch
    {
        HttpStatusCode.BadRequest => (
            AdminModerationErrorKind.Validation,
            "Trạng thái chuyển đổi hoặc ghi chú xử lý báo cáo không hợp lệ."),
        HttpStatusCode.Unauthorized => (
            AdminModerationErrorKind.Unauthorized,
            "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại để xử lý báo cáo."),
        HttpStatusCode.Forbidden => (
            AdminModerationErrorKind.Forbidden,
            "Bạn không có quyền xử lý báo cáo này (yêu cầu quyền Admin)."),
        HttpStatusCode.NotFound => (
            AdminModerationErrorKind.NotFound,
            "Báo cáo không còn tồn tại trong hệ thống."),
        HttpStatusCode.Conflict => (
            AdminModerationErrorKind.Conflict,
            "Báo cáo này vừa được quản trị viên khác cập nhật. Đang làm mới danh sách."),
        _ when (int)status >= 500 => (
            AdminModerationErrorKind.Server,
            $"Lỗi máy chủ ({(int)status}) khi cập nhật báo cáo. Vui lòng thử lại."),
        _ => (
            AdminModerationErrorKind.Unknown,
            $"Không thể cập nhật báo cáo (HTTP {(int)status}).")
    };

    private static (AdminModerationErrorKind Kind, string Message) MapRemoveListingHttpFailure(HttpStatusCode status) => status switch
    {
        HttpStatusCode.BadRequest => (
            AdminModerationErrorKind.Validation,
            $"Lý do gỡ tin đăng không hợp lệ (cần {MinRemovalReasonLength}–{MaxRemovalReasonLength} ký tự)."),
        HttpStatusCode.Unauthorized => (
            AdminModerationErrorKind.Unauthorized,
            "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại để gỡ tin đăng."),
        HttpStatusCode.Forbidden => (
            AdminModerationErrorKind.Forbidden,
            "Bạn không có quyền gỡ tin đăng (yêu cầu quyền Admin)."),
        HttpStatusCode.NotFound => (
            AdminModerationErrorKind.NotFound,
            "Tin đăng không còn tồn tại trong hệ thống."),
        HttpStatusCode.Conflict => (
            AdminModerationErrorKind.Conflict,
            "Báo cáo hoặc tin đăng này đã được quản trị viên khác xử lý trước đó. Đang làm mới danh sách."),
        _ when (int)status >= 500 => (
            AdminModerationErrorKind.Server,
            $"Lỗi máy chủ ({(int)status}) khi gỡ tin đăng. Vui lòng thử lại."),
        _ => (
            AdminModerationErrorKind.Unknown,
            $"Không thể gỡ tin đăng (HTTP {(int)status}).")
    };

    private static (AdminModerationErrorKind Kind, string Message) MapAdminRoomDetailHttpFailure(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => (
            AdminModerationErrorKind.Unauthorized,
            "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại với tài khoản Admin."),
        HttpStatusCode.Forbidden => (
            AdminModerationErrorKind.Forbidden,
            "Tài khoản hiện tại không có quyền xem chi tiết tin đăng Admin."),
        HttpStatusCode.NotFound => (
            AdminModerationErrorKind.NotFound,
            "Tin đăng không còn tồn tại trong hệ thống."),
        _ when (int)status >= 500 => (
            AdminModerationErrorKind.Server,
            $"Lỗi máy chủ ({(int)status}) khi tải chi tiết tin đăng. Vui lòng thử lại."),
        _ => (
            AdminModerationErrorKind.Unknown,
            $"Không thể tải chi tiết tin đăng (HTTP {(int)status}).")
    };
}
