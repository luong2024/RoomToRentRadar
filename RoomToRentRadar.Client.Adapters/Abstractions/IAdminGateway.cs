using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Requests.Audit;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Audit;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;

namespace RoomToRentRadar.Client.Adapters.Abstractions;

/// <summary>Admin moderation and account management (Admin tag of <c>docs/api/openapi.yaml</c>, UC-40..42, UC-45, BR-ADM-01..04, BR-LST-06, BR-RPT-04..05).</summary>
public interface IAdminGateway
{
    [ApiOperation("listPendingLandlords")]
    Task<PagedResult<PendingLandlordDto>> ListPendingLandlordsAsync(int pageNumber = 1, int pageSize = 20, CancellationToken ct = default);

    [ApiOperation("approveLandlord")]
    Task<UserProfileDto> ApproveLandlordAsync(string userId, CancellationToken ct = default);

    [ApiOperation("approveLandlordAdmin")]
    Task<AdminUserDetailDto> ApproveLandlordAdminAsync(string userId, long expectedVersion, CancellationToken ct = default);

    [ApiOperation("rejectLandlord")]
    Task<AdminUserDetailDto> RejectLandlordAsync(string userId, ReasonRequest request, long expectedVersion, CancellationToken ct = default);

    [ApiOperation("listAdminUsers")]
    Task<PagedResult<AdminUserSummaryDto>> ListAdminUsersAsync(
        string? search = null,
        string? role = null,
        string? status = null,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken ct = default);

    [ApiOperation("getAdminUser")]
    Task<AdminUserDetailDto> GetAdminUserAsync(string userId, CancellationToken ct = default);

    [ApiOperation("lockUser")]
    Task<AdminUserDetailDto> LockUserAsync(string userId, ReasonRequest request, long expectedVersion, CancellationToken ct = default);

    [ApiOperation("unlockUser")]
    Task<AdminUserDetailDto> UnlockUserAsync(string userId, long expectedVersion, CancellationToken ct = default);

    [ApiOperation("listModerationRooms")]
    Task<PagedResult<ModerationRoomSummaryDto>> ListModerationRoomsAsync(ModerationQueue queue, int pageNumber = 1, int pageSize = 20, CancellationToken ct = default);

    [ApiOperation("getModerationRoom")]
    Task<ModerationRoomDto> GetModerationRoomAsync(string roomId, CancellationToken ct = default);

    [ApiOperation("approveListing")]
    Task<MyListingDetailDto> ApproveListingAsync(string roomId, ApproveListingRequest request, long expectedVersion, CancellationToken ct = default);

    [ApiOperation("rejectListing")]
    Task<MyListingDetailDto> RejectListingAsync(string roomId, ReasonRequest request, long expectedVersion, CancellationToken ct = default);

    [ApiOperation("suspendListing")]
    Task<MyListingDetailDto> SuspendListingAsync(string roomId, ReasonRequest request, long expectedVersion, CancellationToken ct = default);

    [ApiOperation("acknowledgeListingChanges")]
    Task<MyListingDetailDto> AcknowledgeListingChangesAsync(string roomId, long expectedVersion, CancellationToken ct = default);

    [ApiOperation("listReports")]
    Task<PagedResult<ReportDto>> ListReportsAsync(
        ReportStatus? status = null,
        int pageNumber = 1,
        int pageSize = 20,
        ReportTargetType? targetType = null,
        ReportReason? reason = null,
        CancellationToken ct = default);

    [ApiOperation("getReportDetail")]
    Task<ReportDetailDto> GetReportDetailAsync(string reportId, CancellationToken ct = default);

    [ApiOperation("resolveReport")]
    Task<ReportDto> ResolveReportAsync(
        string reportId,
        ResolveReportRequest request,
        long expectedVersion,
        CancellationToken ct = default);

    [ApiOperation("getAdminDashboardSummary")]
    Task<AdminDashboardSummaryDto> GetAdminDashboardSummaryAsync(CancellationToken ct = default);

    [ApiOperation("listAdminCampuses")]
    Task<IReadOnlyList<AdminCampusDto>> ListAdminCampusesAsync(CancellationToken ct = default);

    [ApiOperation("getAdminCampus")]
    Task<AdminCampusDto> GetAdminCampusAsync(string campusId, CancellationToken ct = default);

    [ApiOperation("updateAdminCampus")]
    Task<AdminCampusDto> UpdateAdminCampusAsync(
        string campusId,
        UpdateAdminCampusRequest request,
        long expectedVersion,
        CancellationToken ct = default);

    [ApiOperation("getAuditLogs")]
    Task<PagedResult<AuditLogDto>> GetAuditLogsAsync(
        AuditLogQueryRequest request,
        CancellationToken ct = default);
}