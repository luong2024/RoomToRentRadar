namespace RoomToRentRadar.Ports.Contracts.Requests.Reports;

/// <summary>Ownership-scoped query for the caller's submitted reports history (US18 AC3, UC-26, BR-RPT-07).</summary>
public sealed record ListMyReportsQuery(
    string ReporterUserId,
    string? Status = null,
    string? TargetType = null,
    int PageNumber = 1,
    int PageSize = 20);
