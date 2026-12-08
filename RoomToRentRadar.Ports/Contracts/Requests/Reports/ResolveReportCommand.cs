namespace RoomToRentRadar.Ports.Contracts.Requests.Reports;

/// <summary>Authenticated admin command to resolve one listing report (UC-42, BR-RPT-04).</summary>
public sealed record ResolveReportCommand(
    string AdminUserId,
    string ReportId,
    ResolveReportRequest Request);
