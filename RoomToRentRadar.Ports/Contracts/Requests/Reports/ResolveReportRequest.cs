namespace RoomToRentRadar.Ports.Contracts.Requests.Reports;

using RoomToRentRadar.Domain.Enums;

public sealed record ResolveReportRequest(
    ReportResolution Resolution,
    ReportEnforcementAction? Action = null,
    string? Note = null
);
