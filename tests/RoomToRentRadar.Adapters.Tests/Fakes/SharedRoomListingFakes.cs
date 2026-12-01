namespace RoomToRentRadar.Adapters.Tests.Fakes;

using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using ListingRoomStatus = RoomToRentRadar.Domain.Enums.RoomStatus;

/// <summary>
/// Shared in-memory fake implementations for <see cref="ICampusRepository"/>,
/// <see cref="ICacheService"/>, and <see cref="IRoomListingRepository"/> used across
/// <c>RoomToRentRadar.Adapters.Tests</c> fixtures.
/// </summary>
internal sealed class FakeCampusRepository : ICampusRepository
{
    private readonly Dictionary<string, Campus> _campuses = [];

    public Task<Campus?> GetByIdAsync(string campusId, CancellationToken cancellationToken = default)
    {
        _campuses.TryGetValue(campusId, out var campus);
        return Task.FromResult(campus);
    }

    public Task AddAsync(Campus campus, CancellationToken cancellationToken = default)
    {
        _campuses[campus.Id] = campus;
        return Task.CompletedTask;
    }
}

internal sealed class FakeCacheService : ICacheService
{
    private readonly Dictionary<string, object> _cache = [];

    public int Count => _cache.Count;

    public void Clear() => _cache.Clear();

    public Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default)
    {
        if (_cache.TryGetValue(key, out var val) && val is T typed)
        {
            return Task.FromResult<T?>(typed);
        }

        return Task.FromResult<T?>(default);
    }

    public Task SetAsync<T>(string key, T value, TimeSpan? expiration = null, CancellationToken cancellationToken = default)
    {
        if (value is not null)
        {
            _cache[key] = value;
        }

        return Task.CompletedTask;
    }

    public Task RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        _cache.Remove(key);
        return Task.CompletedTask;
    }
}

internal sealed class FakeRoomListingRepository : IRoomListingRepository
{
    private readonly List<RoomListing> _items = [];

    public int QueryCallCount { get; private set; }

    public Task<PagedResult<RoomListing>> GetAvailableVerifiedRoomsByCampusAsync(
        string campusId,
        GeoLocation campusLocation,
        int page,
        int pageSize,
        string sortBy,
        bool descending,
        CancellationToken cancellationToken = default)
    {
        QueryCallCount++;

        var results = _items.Where(r =>
            r.CampusId == campusId &&
            r.Status == ListingRoomStatus.Available &&
            r.VerificationStatus == VerificationStatus.Verified);

        results = sortBy switch
        {
            "price" => descending
                ? results.OrderByDescending(r => r.MonthlyRent.Amount).ThenBy(r => r.Id)
                : results.OrderBy(r => r.MonthlyRent.Amount).ThenBy(r => r.Id),
            "area" => descending
                ? results.OrderByDescending(r => r.AreaSquareMeters).ThenBy(r => r.Id)
                : results.OrderBy(r => r.AreaSquareMeters).ThenBy(r => r.Id),
            _ => descending
                ? results.OrderByDescending(r => r.Location.ExactDistanceToKm(campusLocation)).ThenBy(r => r.Id)
                : results.OrderBy(r => r.Location.ExactDistanceToKm(campusLocation)).ThenBy(r => r.Id)
        };

        var list = results.ToList();
        return Task.FromResult(new PagedResult<RoomListing>(
            list.Skip((page - 1) * pageSize).Take(pageSize).ToList(),
            page,
            pageSize,
            list.Count));
    }

    public Task AddAsync(RoomListing roomListing, CancellationToken cancellationToken = default)
    {
        _items.Add(roomListing);
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string roomId, string campusId, CancellationToken cancellationToken = default)
    {
        _items.RemoveAll(item => item.Id == roomId && item.CampusId == campusId);
        return Task.CompletedTask;
    }
}
