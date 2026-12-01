using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.Ports.Outbound;

/// <summary>
/// Outbound port for persisting and querying user saved searches (US07 / T07.1).
/// </summary>
public interface ISavedSearchRepository
{
    Task<SavedSearch?> GetByIdAsync(
        Guid userId,
        Guid savedSearchId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SavedSearch>> GetByUserIdAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<int> CountByUserIdAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SavedSearch>> GetActiveAlertSearchesAsync(
        CancellationToken cancellationToken = default);

    Task<SavedSearch> CreateAsync(
        SavedSearch savedSearch,
        CancellationToken cancellationToken = default);

    Task<SavedSearch> UpdateAsync(
        SavedSearch savedSearch,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(
        Guid userId,
        Guid savedSearchId,
        CancellationToken cancellationToken = default);
}
