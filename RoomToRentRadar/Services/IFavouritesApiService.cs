using System.Threading;
using System.Threading.Tasks;
using Refit;
using RoomToRentRadar.Models.Contracts;

namespace RoomToRentRadar.Services;

public interface IFavouritesApiService
{
    [Get("/api/v1/favourites")]
    Task<FavouritesListResponse> GetFavouritesAsync(
        [Header("X-User-Id")] string userId,
        [Query] bool includeUnavailable = true,
        CancellationToken cancellationToken = default);

    [Post("/api/v1/favourites/toggle")]
    Task<FavouriteToggleResponse> ToggleFavouriteAsync(
        [Header("X-User-Id")] string userId,
        [Body] ToggleFavouriteRequest request,
        CancellationToken cancellationToken = default);

    [Delete("/api/v1/favourites/{listingId}")]
    Task<FavouriteToggleResponse> RemoveFavouriteAsync(
        [Header("X-User-Id")] string userId,
        string listingId,
        CancellationToken cancellationToken = default);
}
