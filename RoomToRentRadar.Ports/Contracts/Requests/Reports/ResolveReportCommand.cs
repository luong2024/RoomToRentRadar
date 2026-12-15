namespace RoomToRentRadar.Ports.Contracts.Requests.Reports;

public sealed record ResolveReportCommand(
    string AdminUserId,
    string ReportId,
    string? IfMatch,
    ResolveReportRequest Request);
