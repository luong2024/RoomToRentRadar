using RoomToRentRadar.Features.RoomListings.Models;

namespace RoomToRentRadar.Features.RoomListings.Services;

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
        RoomSortOption sortBy = RoomSortOption.Newest,
        string? search = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

        try
        {
            return await _primary.GetRoomListingsAsync(page, pageSize, sortBy, search, cancellationToken);
        }
        catch (Exception ex) when (IsRecoverableApiFailure(ex, cancellationToken))
        {
            return await _fallback.GetRoomListingsAsync(page, pageSize, sortBy, search, cancellationToken);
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

    private static bool IsRecoverableApiFailure(Exception ex, CancellationToken cancellationToken) =>
        !cancellationToken.IsCancellationRequested &&
        ex is HttpRequestException or InvalidOperationException or TaskCanceledException;
}
