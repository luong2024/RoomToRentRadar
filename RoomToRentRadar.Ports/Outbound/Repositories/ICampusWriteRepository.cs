using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

/// <summary>
/// Segregated write port for Admin campus master-data updates (US21 AC2, BR-ADM-06; ISP — GUARDRAILS §1.6.4).
/// </summary>
public interface ICampusWriteRepository
{
    /// <summary>
    /// Persists campus changes with optimistic concurrency.
    /// Throws <c>EntityNotFoundException</c> if the campus does not exist, or
    /// <c>ConcurrencyConflictException</c> if <paramref name="expectedVersion"/> does not match.
    /// </summary>
    Task UpdateAsync(Campus campus, long expectedVersion, CancellationToken ct = default);
}
