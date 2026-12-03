using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

/// <summary>
/// Outcome of an atomic idempotent favourite insert (<c>BR-FAV-01..02</c>).
/// </summary>
public enum FavouriteAddOutcome
{
    Added = 0,
    AlreadyExists = 1,
    LimitExceeded = 2
}

/// <summary>
/// Read-model projection of a saved favourite joined with current room state and cover thumbnail
/// (<c>US06 AC3</c>, <c>BR-FAV-04</c>).
/// </summary>
public sealed record FavouriteRoomRow(
    string RoomId,
    string Title,
    long MonthlyRentVnd,
    double AreaM2,
    RoomType RoomType,
    ListingStatus Status,
    bool IsVerified,
    string? CoverThumbPath,
    double Latitude,
    double Longitude,
    DateTime? PublishedAtUtc,
    DateTime SavedAtUtc,
    Furnishing? Furnishing = null
);

/// <summary>
/// Persistence port for user-scoped favourites (<c>docs/erd.md</c> §4.9, US06, BR-FAV-01..04).
/// </summary>
public interface IFavouriteRepository
{
    /// <summary>
    /// Idempotently saves a favourite for the user while enforcing <paramref name="maxLimit"/>
    /// atomically so concurrent requests cannot exceed the per-user cap.
    /// </summary>
    Task<FavouriteAddOutcome> AddIdempotentAsync(Favourite favourite, int maxLimit, CancellationToken ct = default);

    /// <summary>
    /// Idempotently removes a favourite scoped to <paramref name="userId"/> (anti-IDOR).
    /// </summary>
    Task RemoveAsync(string userId, string roomId, CancellationToken ct = default);

    /// <summary>
    /// Lists a user's saved rooms newest-first (<c>CreatedAtUtc DESC</c>) with current room pricing and availability.
    /// </summary>
    Task<PagedResult<FavouriteRoomRow>> ListByUserAsync(
        string userId,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default);
}
