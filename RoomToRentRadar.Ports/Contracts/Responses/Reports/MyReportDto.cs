namespace RoomToRentRadar.Ports.Contracts.Responses.Reports;

using RoomToRentRadar.Domain.Enums;

/// <summary>Matches <c>MyReportDto</c> in <c>docs/api/openapi.yaml</c> 1:1 (US18 AC3, UC-26, BR-RPT-07).</summary>
public sealed record MyReportDto(
    string Id,
    ReportTargetType TargetType,
    string TargetId,
    string TargetSummary,
    ReportReason Reason,
    string? Note,
    ReportStatus Status,
    DateTime CreatedAtUtc,
    DateTime? ResolvedAtUtc,
    string? ResolutionNote
);
