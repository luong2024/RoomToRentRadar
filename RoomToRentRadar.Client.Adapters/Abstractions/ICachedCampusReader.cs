using RoomToRentRadar.Ports.Contracts.Responses.Campuses;

namespace RoomToRentRadar.Client.Adapters.Abstractions;

/// <summary>
/// Read-only access to the cached campus list (up to 7 days old) for offline startup
/// and instant campus picker rendering (ADR-004).
/// </summary>
public interface ICachedCampusReader
{
    Task<IReadOnlyList<CampusDto>?> PeekCampusesAsync(CancellationToken ct = default);
}
