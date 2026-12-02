using RoomToRentRadar.Domain.Aggregates;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

/// <summary>Persistence port for <see cref="SavedSearch"/> (erd.md §4.10, anti-IDOR ownership scoped).</summary>
public interface ISavedSearchRepository
{
    Task<IReadOnlyList<SavedSearch>> ListByUserIdAsync(string userId, CancellationToken ct = default);

    Task<SavedSearch?> GetOwnedByIdAsync(string id, string userId, CancellationToken ct = default);

    Task<int> CountByUserIdAsync(string userId, CancellationToken ct = default);

    Task<bool> ExistsByNameAsync(string userId, string name, string? excludeSavedSearchId = null, CancellationToken ct = default);

    Task AddAsync(SavedSearch savedSearch, CancellationToken ct = default);

    Task UpdateAsync(SavedSearch savedSearch, int expectedVersion, CancellationToken ct = default);

    Task<bool> DeleteOwnedAsync(string id, string userId, CancellationToken ct = default);
}
