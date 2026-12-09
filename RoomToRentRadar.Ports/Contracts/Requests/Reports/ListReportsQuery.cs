namespace RoomToRentRadar.Ports.Contracts.Requests.Reports;

/// <summary>Admin query for the listing-report moderation queue (UC-42, BR-RPT-05).</summary>
public sealed record ListReportsQuery(
    string? Status,
    int PageNumber = 1,
    int PageSize = 20);
