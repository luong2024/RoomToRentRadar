using RoomToRentRadar.Models;
using RoomToRentRadar.Models.Contracts;

namespace RoomToRentRadar.Services;

public sealed class FavouritesService(IFavouritesApiService api, IAuthSessionService session) : IFavouritesService
{
    public event EventHandler? FavouritesChanged;

    public async Task<IReadOnlyList<RoomListingItemModel>> GetFavouritesAsync(CancellationToken cancellationToken = default)
    {
        if (session.UserRole != "Student" || session.UserId is not { } userId) return [];
        try
        {
            var response = await api.GetFavouritesAsync(userId, includeUnavailable: true, cancellationToken);
            if (session.UserId != userId) return [];
            return response.Items.Select(RoomListingItemModel.FromFavouriteDto).ToList();
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested) { return []; }
    }

    public async Task<bool> IsFavouriteAsync(string listingId, CancellationToken cancellationToken = default) =>
        (await GetFavouritesAsync(cancellationToken)).Any(room => string.Equals(room.Id, listingId, StringComparison.OrdinalIgnoreCase));

    public async Task<bool> ToggleFavouriteAsync(RoomListingItemModel room, CancellationToken cancellationToken = default)
    {
        if (session.UserRole != "Student") return false;
        if (await IsFavouriteAsync(room.Id, cancellationToken))
        {
            await RemoveFavouriteAsync(room.Id, cancellationToken);
            room.IsFavourite = false;
        }
        else
        {
            await AddFavouriteAsync(room, cancellationToken);
        }
        return room.IsFavourite;
    }

    public async Task AddFavouriteAsync(RoomListingItemModel room, CancellationToken cancellationToken = default)
    {
        if (session.UserRole != "Student" || session.UserId is not { } userId) return;
        await api.ToggleFavouriteAsync(userId, new ToggleFavouriteRequest { ListingId = room.Id, Action = "Add" }, cancellationToken);
        if (session.UserId != userId) return;
        room.IsFavourite = true;
        FavouritesChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task RemoveFavouriteAsync(string listingId, CancellationToken cancellationToken = default)
    {
        if (session.UserRole != "Student" || session.UserId is not { } userId) return;
        await api.RemoveFavouriteAsync(userId, listingId, cancellationToken);
        if (session.UserId == userId) FavouritesChanged?.Invoke(this, EventArgs.Empty);
    }
}
