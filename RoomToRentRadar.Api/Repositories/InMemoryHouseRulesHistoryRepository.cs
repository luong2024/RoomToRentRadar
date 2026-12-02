using System.Collections.Concurrent;
using RoomToRentRadar.Api.Models;

namespace RoomToRentRadar.Api.Repositories;

public sealed class InMemoryHouseRulesHistoryRepository : IHouseRulesHistoryRepository
{
    private readonly ConcurrentDictionary<string, List<HouseRulesDocument>> _store = new(StringComparer.OrdinalIgnoreCase);

    public Task<IReadOnlyList<HouseRulesDocument>> GetByListingIdAsync(
        string listingId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!_store.TryGetValue(listingId, out var list))
        {
            return Task.FromResult<IReadOnlyList<HouseRulesDocument>>([]);
        }

        lock (list)
        {
            var copy = list
                .OrderByDescending(x => x.Version)
                .Select(Clone)
                .ToList();
            return Task.FromResult<IReadOnlyList<HouseRulesDocument>>(copy);
        }
    }

    public Task AppendSnapshotAsync(
        string listingId,
        HouseRulesDocument snapshot,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var list = _store.GetOrAdd(listingId, static _ => []);
        lock (list)
        {
            if (list.All(x => x.Version != snapshot.Version))
            {
                list.Add(Clone(snapshot));
            }
        }

        return Task.CompletedTask;
    }

    private static HouseRulesDocument Clone(HouseRulesDocument doc) => new()
    {
        Version = doc.Version,
        UpdatedAt = doc.UpdatedAt,
        QuietHours = doc.QuietHours,
        GuestPolicy = doc.GuestPolicy,
        CookingRules = doc.CookingRules,
        ParkingRules = doc.ParkingRules
    };
}
