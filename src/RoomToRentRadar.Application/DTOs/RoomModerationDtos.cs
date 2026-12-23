using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.DTOs;

public sealed record GetPendingRoomModerationQuery(
    string? CampusId = null,
    int Page = 1,
    int PageSize = 20,
    string? SortOrder = "asc");

public sealed record ApproveRoomModerationCommand(
    string RoomId,
    Guid ModeratorId);

public sealed record RejectRoomModerationCommand(
    string RoomId,
    Guid ModeratorId,
    string? Reason);

public sealed record RemoveReportedListingCommand(
    string RoomId,
    Guid AdminId,
    string? RemovalReason,
    string? ReportId = null,
    string? ExpectedReportETag = null);

public sealed record PendingRoomModerationDto(
    string Id,
    string CampusId,
    string Title,
    string Description,
    decimal Price,
    decimal? Deposit,
    string Currency,
    double Area,
    string RoomType,
    string Address,
    string? ThumbnailUrl,
    IReadOnlyList<string> ImageUrls,
    IReadOnlyList<string> Amenities,
    IReadOnlyList<string> HouseRules,
    double? Latitude,
    double? Longitude,
    Guid? LandlordId,
    string? LandlordName,
    string? LandlordEmail,
    string LandlordPhone,
    string Status,
    ModerationStatus ModerationStatus,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastUpdatedAt);

public sealed record RoomModerationDecisionDto(
    string RoomId,
    string CampusId,
    string Title,
    string Status,
    ModerationStatus ModerationStatus,
    bool IsVerified,
    Guid ModeratedBy,
    DateTimeOffset ModeratedAt,
    string? RejectionReason);

public sealed record RemoveReportedListingResultDto(
    string RoomId,
    string CampusId,
    string Title,
    string Status,
    ModerationStatus ModerationStatus,
    bool IsVerified,
    bool IsPublished,
    string RemovalReason,
    Guid RemovedByAdminId,
    DateTimeOffset RemovedAtUtc,
    int ResolvedReportsCount);

public sealed record AdminRoomDetailDto(
    string Id,
    string CampusId,
    string Title,
    string Description,
    decimal Price,
    decimal? Deposit,
    string Currency,
    double Area,
    string RoomType,
    string Address,
    string? ThumbnailUrl,
    IReadOnlyList<string> ImageUrls,
    IReadOnlyList<string> Amenities,
    IReadOnlyList<string> HouseRules,
    double? Latitude,
    double? Longitude,
    Guid? LandlordId,
    string? LandlordName,
    string? LandlordEmail,
    string LandlordPhone,
    string Status,
    ModerationStatus ModerationStatus,
    bool IsVerified,
    bool IsPublished,
    bool RequiresAdminApproval,
    string? RejectionReason,
    string? RemovalReason,
    DateTimeOffset? RemovedAtUtc,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastUpdatedAt);
