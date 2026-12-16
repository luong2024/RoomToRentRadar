using RoomToRentRadar.Api.Data;
using RoomToRentRadar.Api.Models;

namespace RoomToRentRadar.Api.Repositories;

public sealed class InMemorySafetyZoneRepository : ISafetyZoneRepository
{
    private readonly IReadOnlyList<SafetyZoneDocument> _zones;
    private readonly Dictionary<string, SafetyZoneDocument> _byId;

    public InMemorySafetyZoneRepository()
        : this(SafetyZoneSeedData.Create())
    {
    }

    public InMemorySafetyZoneRepository(IEnumerable<SafetyZoneDocument> zones)
    {
        _zones = zones.ToList();
        _byId = _zones.ToDictionary(z => z.Id, StringComparer.OrdinalIgnoreCase);
    }

    public Task<IReadOnlyList<SafetyZoneDocument>> GetAllAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(_zones);

    public Task<SafetyZoneDocument?> GetByIdAsync(string zoneId, CancellationToken cancellationToken = default) =>
        Task.FromResult(_byId.GetValueOrDefault(zoneId.Trim()));
}
