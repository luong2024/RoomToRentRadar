using Refit;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Services;

public interface IFavouriteRecommendationsApiService
{
    [Get("/api/v1/favourites/recommendations")]
    Task<FavouriteRecommendationsResponse> GetAsync(
        [Header("X-User-Id")] string userId,
        CancellationToken cancellationToken = default);
}
