namespace RoomToRentRadar.Ports.Contracts.Responses.Reports;

using RoomToRentRadar.Domain.Enums;

public sealed record ReportReporterContextDto(
    string Id,
    string FullName,
    string Email,
    UserRole Role
);

public sealed record ReportListingContextDto(
    string RoomId,
    string Title,
    ListingStatus Status,
    long MonthlyRentVnd,
    string AddressDisplay,
    string? CoverThumbUrl,
    string LandlordId,
    string LandlordName,
    string LandlordEmail,
    string? LandlordPhoneNumber,
    bool LandlordIsVerified,
    bool LandlordIsLocked
);

public sealed record ReportUserContextDto(
    string UserId,
    string FullName,
    string Email,
    string? PhoneNumber,
    UserRole Role,
    bool IsVerified,
    bool IsLocked,
    bool IsLockedByAdmin,
    string? AdminLockReason,
    DateTime CreatedAtUtc
);

public sealed record ReportChatMessageDto(
    string Id,
    string SenderId,
    string SenderName,
    UserRole SenderRole,
    string Body,
    DateTime SentAtUtc
);

public sealed record ReportChatSnippetDto(
    string ConversationId,
    string RoomId,
    string RoomTitle,
    IReadOnlyList<ReportChatMessageDto> Messages
);

public sealed record ReportDetailDto(
    string Id,
    ReportTargetType TargetType,
    ReportReason Reason,
    string? Note,
    ReportStatus Status,
    bool IsHighPriority,
    int ViolationHistoryCount,
    int OpenReportsCount,
    ReportReporterContextDto Reporter,
    ReportListingContextDto? Listing,
    ReportUserContextDto? TargetUser,
    ReportChatSnippetDto? ChatSnippet,
    string? ResolvedByUserId,
    string? ResolvedByUserName,
    ReportEnforcementAction? EnforcementAction,
    string? ResolutionNote,
    DateTime CreatedAtUtc,
    DateTime? ResolvedAtUtc,
    int Version
);
