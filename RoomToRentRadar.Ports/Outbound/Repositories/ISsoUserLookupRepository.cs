using RoomToRentRadar.Domain.Aggregates;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

/// <summary>
/// Segregated read port for SSO/Google subject lookups (ISP/OCP, keeps frozen CosmosDb untouched per ADR-002).
/// </summary>
public interface ISsoUserLookupRepository
{
    Task<User?> GetBySsoSubjectIdAsync(string ssoSubjectId, CancellationToken ct = default);
}
