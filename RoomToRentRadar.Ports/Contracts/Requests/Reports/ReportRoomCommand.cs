namespace RoomToRentRadar.Ports.Contracts.Requests.Reports;

/// <summary>Authenticated command to file a report against a room listing (UC-15, BR-RPT-01..03).</summary>
public sealed record ReportRoomCommand(
    string ReporterUserId,
    string RoomId,
    CreateReportRequest Request);
