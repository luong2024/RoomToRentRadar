namespace RoomToRentRadar.Ports.Contracts.Requests.Reports;

/// <summary>Authenticated command to file a report against a user account (US18 AC1–AC2, UC-19, BR-RPT-01..03, BR-RPT-06).</summary>
public sealed record ReportUserCommand(
    string ReporterUserId,
    string TargetUserId,
    CreateReportRequest Request);
