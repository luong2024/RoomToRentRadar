namespace RoomToRentRadar.Ports.Contracts.Requests.Reports;

using RoomToRentRadar.Domain.Enums;

/// <summary>
/// Matches <c>ResolveReportRequest</c> in <c>docs/api/openapi.yaml</c> 1:1.
/// <c>SuspendListing</c> only with <c>ActionTaken</c> on Listing reports; <c>LockUser</c> only with <c>ActionTaken</c> on User reports (BR-RPT-04, BR-RPT-08).
/// </summary>
public sealed record ResolveReportRequest(
    ReportResolution Resolution,
    string Note,
    bool SuspendListing,
    bool LockUser = false
);
