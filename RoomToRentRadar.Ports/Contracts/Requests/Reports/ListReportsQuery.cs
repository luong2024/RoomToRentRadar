namespace RoomToRentRadar.Ports.Contracts.Requests.Reports;

/// <summary>Admin query for the report moderation queue (UC-42, BR-RPT-05, US18).</summary>
public sealed record ListReportsQuery(
    string? Status,
    int PageNumber = 1,
    int PageSize = 20,
    string? TargetType = null,
    string? Reason = null);
