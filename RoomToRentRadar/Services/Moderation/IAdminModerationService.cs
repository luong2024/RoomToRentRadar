using RoomToRentRadar.Models.Moderation;

namespace RoomToRentRadar.Services.Moderation;

/// <summary>
/// Client service communicating with Admin Room Moderation API endpoints (T14.1).
/// </summary>
public interface IAdminModerationService
{
    Task<AdminModerationQueueResult> GetPendingRoomsAsync(
        string? campusId = null,
        int page = 1,
        int pageSize = 20,
        string sortOrder = "asc",
        CancellationToken ct = default);

    Task<AdminModerationActionResult> ApproveRoomAsync(
        Guid roomId,
        CancellationToken ct = default);

    Task<AdminModerationActionResult> ApproveRoomAsync(
        string roomId,
        CancellationToken ct = default);

    Task<AdminModerationActionResult> RejectRoomAsync(
        Guid roomId,
        string reason,
        CancellationToken ct = default);

    Task<AdminModerationActionResult> RejectRoomAsync(
        string roomId,
        string reason,
        CancellationToken ct = default);

    Task<AdminReportQueueResult> GetModerationReportsAsync(
        ModerationReportStatus? status = ModerationReportStatus.Pending,
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default);

    Task<AdminReportReviewActionResult> ReviewReportAsync(
        string reportId,
        string roomId,
        ModerationReportStatus targetStatus,
        string? resolutionNote = null,
        string? expectedETag = null,
        CancellationToken ct = default);

    Task<AdminRemoveListingActionResult> RemoveReportedListingAsync(
        string roomId,
        string removalReason,
        string? reportId = null,
        string? expectedReportETag = null,
        CancellationToken ct = default);

    Task<AdminRoomDetailResult> GetAdminRoomDetailAsync(
        string roomId,
        CancellationToken ct = default);
}
