using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Favourites;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Favourites;

/// <summary>
/// Lists the authenticated user's saved rooms with current price and availability
/// (US06 AC2–AC3, UC-11, BR-FAV-04, <c>operationId: listMyFavourites</c>).
/// </summary>
public interface IListMyFavouritesUseCase
{
    Task<PagedResult<FavouriteDto>> ExecuteAsync(
        string userId,
        string? campusId = null,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken ct = default);
}
