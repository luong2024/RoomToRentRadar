using RoomToRentRadar.Ports.Contracts.Responses.Admin;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

/// <summary>
/// Read-only query port for real-time Admin Dashboard KPI counters (US21 AC1, BR-ADM-05; ISP — GUARDRAILS §1.6.4).
/// </summary>
public interface IAdminDashboardQueryRepository
{
    Task<AdminDashboardSummaryDto> GetSummaryAsync(CancellationToken ct = default);
}
