namespace RoomToRentRadar.Ports.Contracts.Responses.Admin;

/// <summary>Real-time user counts grouped by role (US21 AC1, BR-ADM-05).</summary>
public sealed record AdminUsersByRoleCountDto(
    int TotalStudents,
    int TotalLandlords,
    int TotalAdmins,
    int TotalUsers);

/// <summary>Real-time listing health counters (US21 AC1, BR-ADM-05).</summary>
public sealed record AdminListingsSummaryCountDto(
    int ActiveCount,
    int SuspendedCount,
    int LowRatedFlaggedCount);

/// <summary>Operational KPI overview for the Admin Dashboard (US21 AC1, BR-ADM-05).</summary>
public sealed record AdminDashboardSummaryDto(
    AdminUsersByRoleCountDto UsersByRole,
    int PendingLandlordsCount,
    AdminListingsSummaryCountDto Listings,
    int OpenReportsCount,
    DateTime GeneratedAtUtc);
