using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

/// <summary>
/// Read-model projection for a report row joined with listing or target-user metadata, reporter name,
/// and dynamic high-priority scam flag (UC-42, BR-RPT-05, US18).
/// </summary>
public sealed record ReportQueueRow(
    string Id,
    string? RoomId,
    string? RoomTitle,
    ListingStatus? RoomStatus,
    string ReporterId,
    string ReporterName,
    ReportReason Reason,
    string? Note,
    ReportStatus Status,
    bool IsHighPriority,
    DateTime CreatedAtUtc,
    DateTime? ResolvedAtUtc,
    string? ResolutionNote,
    ReportTargetType TargetType = ReportTargetType.Listing,
    string? TargetUserId = null,
    string? TargetUserName = null,
    UserRole? TargetUserRole = null,
    ReportEnforcementAction? EnforcementAction = null,
    string? ConversationId = null,
    int Version = 1);

public sealed record ReportReporterRow(
    string Id,
    string FullName,
    string Email,
    UserRole Role);

public sealed record ReportListingContextRow(
    string RoomId,
    string Title,
    ListingStatus Status,
    long MonthlyRentVnd,
    string AddressDisplay,
    string? CoverThumbStoragePath,
    string LandlordId,
    string LandlordName,
    string LandlordEmail,
    string? LandlordPhoneNumber,
    bool LandlordIsVerified,
    bool LandlordIsLockedByAdmin,
    DateTime? LandlordLockoutEndUtc);

public sealed record ReportUserContextRow(
    string UserId,
    string FullName,
    string Email,
    string? PhoneNumber,
    UserRole Role,
    bool IsVerified,
    bool IsLockedByAdmin,
    DateTime? LockoutEndUtc,
    string? AdminLockReason,
    DateTime CreatedAtUtc);

public sealed record ReportChatMessageRow(
    string Id,
    string SenderId,
    string SenderName,
    UserRole SenderRole,
    string Body,
    DateTime SentAtUtc);

public sealed record ReportChatSnippetRow(
    string ConversationId,
    string RoomId,
    string RoomTitle,
    IReadOnlyList<ReportChatMessageRow> Messages);

public sealed record ReportDetailRow(
    string Id,
    ReportTargetType TargetType,
    ReportReason Reason,
    string? Note,
    ReportStatus Status,
    bool IsHighPriority,
    int ViolationHistoryCount,
    int OpenReportsCount,
    ReportReporterRow Reporter,
    ReportListingContextRow? Listing,
    ReportUserContextRow? TargetUser,
    ReportChatSnippetRow? ChatSnippet,
    string? ResolvedByUserId,
    string? ResolvedByUserName,
    ReportEnforcementAction? EnforcementAction,
    string? ResolutionNote,
    DateTime CreatedAtUtc,
    DateTime? ResolvedAtUtc,
    int Version);

/// <summary>One page of <see cref="ReportQueueRow"/> items plus the unpaged total for the same filter.</summary>
public sealed record PagedReportRows(
    IReadOnlyList<ReportQueueRow> Items,
    int TotalCount,
    int PageNumber,
    int PageSize);

/// <summary>Read-model projection for a caller's own submitted report (US18 AC3, UC-26, BR-RPT-07).</summary>
public sealed record MyReportRow(
    string Id,
    ReportTargetType TargetType,
    string TargetId,
    string TargetSummary,
    ReportReason Reason,
    string? Note,
    ReportStatus Status,
    DateTime CreatedAtUtc,
    DateTime? ResolvedAtUtc,
    string? ResolutionNote);

/// <summary>One page of <see cref="MyReportRow"/> items plus the unpaged total for the same filter.</summary>
public sealed record PagedMyReportRows(
    IReadOnlyList<MyReportRow> Items,
    int TotalCount,
    int PageNumber,
    int PageSize);

/// <summary>Persistence &amp; read port for <see cref="ListingReport"/> (US12, US18, BR-RPT-01..08).</summary>
public interface IListingReportRepository
{
    Task<ListingReport?> GetByIdAsync(string reportId, CancellationToken ct = default);

    Task<bool> HasOpenReportAsync(string roomId, string reporterUserId, CancellationToken ct = default);

    Task<bool> HasOpenUserReportAsync(string targetUserId, string reporterUserId, CancellationToken ct = default);

    Task<int> CountByReporterInWindowAsync(
        string reporterUserId,
        DateTime startUtcInclusive,
        DateTime endUtcExclusive,
        CancellationToken ct = default);

    Task AddAsync(ListingReport report, CancellationToken ct = default);

    Task UpdateAsync(ListingReport report, CancellationToken ct = default);

    Task<PagedReportRows> ListQueueAsync(
        ReportStatus? status,
        ReportTargetType? targetType,
        ReportReason? reason,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default);

    Task<PagedMyReportRows> ListByReporterAsync(
        string reporterUserId,
        ReportStatus? status,
        ReportTargetType? targetType,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default);

    Task<ReportQueueRow?> GetDetailRowByIdAsync(string reportId, CancellationToken ct = default);

    Task<ReportDetailRow?> GetFullDetailByIdAsync(
        string reportId,
        int maxChatMessages = 10,
        CancellationToken ct = default);
}
