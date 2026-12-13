using RoomToRentRadar.Api.Models;

namespace RoomToRentRadar.Api.Repositories;

/// <summary>US13 / T13.1 — dữ liệu vùng an ninh (container SafetyZones).</summary>
public interface ISafetyZoneRepository
{
    Task<IReadOnlyList<SafetyZoneDocument>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<SafetyZoneDocument?> GetByIdAsync(string zoneId, CancellationToken cancellationToken = default);
}
