using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Campuses;
using RoomToRentRadar.Ports.Contracts.Responses.Favourites;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadar.Client.Adapters.Abstractions;

/// <summary>Cached payload paired with its HTTP cache metadata (ADR-004).</summary>
public sealed record CacheEntry<T>(T Value, string? ETag, DateTimeOffset FetchedAtUtc);

/// <summary>
/// Persistent SQLite offline cache store (ADR-004, erd.md §5).
/// Stores no secrets and tracks a monotonic <see cref="Generation"/> across clears
/// so in-flight requests started before sign-out cannot repopulate wiped entries.
/// </summary>
public interface ICacheStore
{
    long Generation { get; }

    event EventHandler? Cleared;

    Task<CacheEntry<PagedResult<RoomCardDto>>?> GetQueryAsync(
        string queryKey,
        CancellationToken cancellationToken = default);

    Task SetQueryAsync(
        string queryKey,
        PagedResult<RoomCardDto> value,
        string? eTag,
        long expectedGeneration,
        CancellationToken cancellationToken = default);

    Task<CacheEntry<RoomDetailDto>?> GetRoomDetailAsync(
        string roomId,
        string campusId,
        CancellationToken cancellationToken = default);

    Task SetRoomDetailAsync(
        string roomId,
        string campusId,
        RoomDetailDto value,
        string? eTag,
        long expectedGeneration,
        CancellationToken cancellationToken = default);

    Task TouchRoomDetailAsync(
        string roomId,
        string campusId,
        string? eTag,
        long expectedGeneration,
        CancellationToken cancellationToken = default);

    Task RemoveRoomDetailAsync(
        string roomId,
        CancellationToken cancellationToken = default);

    Task<CacheEntry<IReadOnlyList<CampusDto>>?> GetCampusesAsync(
        CancellationToken cancellationToken = default);

    Task SetCampusesAsync(
        IReadOnlyList<CampusDto> campuses,
        long expectedGeneration,
        CancellationToken cancellationToken = default);

    Task<CacheEntry<IReadOnlyList<FavouriteDto>>?> GetFavouritesAsync(
        string campusId,
        CancellationToken cancellationToken = default);

    Task SetFavouritesAsync(
        string campusId,
        IReadOnlyList<FavouriteDto> favourites,
        long expectedGeneration,
        CancellationToken cancellationToken = default);

    Task RemoveFavouriteAsync(
        string roomId,
        long expectedGeneration,
        CancellationToken cancellationToken = default);

    Task<bool> EnqueuePendingOperationAsync(
        PendingOperationKind kind,
        string roomId,
        long expectedGeneration,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PendingOperation>> GetPendingOperationsAsync(
        CancellationToken cancellationToken = default);

    Task RemovePendingOperationAsync(
        string operationId,
        long expectedGeneration,
        CancellationToken cancellationToken = default);

    Task RemovePendingOperationForRoomAsync(
        string roomId,
        long expectedGeneration,
        CancellationToken cancellationToken = default);

    Task IncrementPendingOperationAttemptAsync(
        string operationId,
        long expectedGeneration,
        CancellationToken cancellationToken = default);

    Task ClearAsync(CancellationToken cancellationToken = default);
}
