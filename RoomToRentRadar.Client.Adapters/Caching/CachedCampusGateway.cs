using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Ports.Contracts.Responses.Campuses;

namespace RoomToRentRadar.Client.Adapters.Caching;

/// <summary>Caching decorator for campus listings (7-day offline TTL, ADR-004).</summary>
public sealed class CachedCampusGateway : ICampusGateway, ICachedCampusReader
{
    private readonly ICampusGateway _inner;
    private readonly ICacheStore _cacheStore;

    public CachedCampusGateway(ICampusGateway inner, ICacheStore cacheStore)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _cacheStore = cacheStore ?? throw new ArgumentNullException(nameof(cacheStore));
    }

    public async Task<IReadOnlyList<CampusDto>> ListCampusesAsync(CancellationToken ct = default)
    {
        var generation = _cacheStore.Generation;
        var campuses = await _inner.ListCampusesAsync(ct);

        if (campuses.Count > 0)
        {
            await _cacheStore.SetCampusesAsync(campuses, generation, ct);
        }

        return campuses;
    }

    public async Task<IReadOnlyList<CampusDto>?> PeekCampusesAsync(CancellationToken ct = default)
    {
        var entry = await _cacheStore.GetCampusesAsync(ct);
        return entry?.Value;
    }
}
