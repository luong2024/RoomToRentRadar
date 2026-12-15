namespace RoomToRentRadar.Ports.Contracts.Responses.Reports;

using RoomToRentRadar.Domain.Enums;

/// <summary>Matches <c>ReportDto</c> in <c>docs/api/openapi.yaml</c> 1:1 (US12, US18).</summary>
public sealed record ReportDto(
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
    int Version = 1
);
