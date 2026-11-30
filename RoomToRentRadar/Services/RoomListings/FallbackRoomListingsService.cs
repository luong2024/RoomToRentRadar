using RoomToRentRadar.Models.RoomListings;

namespace RoomToRentRadar.Services.RoomListings;

/// <summary>
/// Decorator that delegates to a primary <see cref="IRoomListingsService"/> and falls back
/// to a secondary <see cref="IRoomListingsService"/> when transient API errors occur.
/// </summary>
public sealed class FallbackRoomListingsService : IRoomListingsService
{
    private readonly IRoomListingsService _primary;
    private readonly IRoomListingsService _fallback;

    public FallbackRoomListingsService(
        IRoomListingsService primary,
        IRoomListingsService fallback)
    {
        ArgumentNullException.ThrowIfNull(primary);
        ArgumentNullException.ThrowIfNull(fallback);

        _primary = primary;
        _fallback = fallback;
    }

    public async Task<PagedResponse<RoomListItemModel>> GetRoomListingsAsync(
        int page,
        int pageSize,
        RoomSortOption sortBy = RoomSortOption.DistanceAsc,
        string? search = null,
        RoomFilterCriteria? filter = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

        try
        {
            return await _primary.GetRoomListingsAsync(page, pageSize, sortBy, search, filter, cancellationToken);
        }
        catch (Exception ex) when (IsRecoverableApiFailure(ex, cancellationToken))
        {
            return await _fallback.GetRoomListingsAsync(page, pageSize, sortBy, search, filter, cancellationToken);
        }
    }

    public async Task<RoomListItemModel?> GetRoomByIdAsync(
        string roomId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);

        try
        {
            return await _primary.GetRoomByIdAsync(roomId, cancellationToken);
        }
        catch (Exception ex) when (IsRecoverableApiFailure(ex, cancellationToken))
        {
            return await _fallback.GetRoomByIdAsync(roomId, cancellationToken);
        }
    }

    public async Task<SearchRoomsResult> SearchRoomsAsync(
        RoomSearchCriteria criteria,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(criteria);

        try
        {
            return await _primary.SearchRoomsAsync(criteria, cancellationToken);
        }
        catch (Exception ex) when (IsRecoverableApiFailure(ex, cancellationToken))
        {
            return await _fallback.SearchRoomsAsync(criteria, cancellationToken);
        }
    }

    private static bool IsRecoverableApiFailure(Exception ex, CancellationToken cancellationToken) =>
        !cancellationToken.IsCancellationRequested &&
        ex is HttpRequestException or InvalidOperationException or TaskCanceledException;
}
