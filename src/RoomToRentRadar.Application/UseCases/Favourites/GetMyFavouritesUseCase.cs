using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Application.UseCases.Favourites;

public sealed class GetMyFavouritesUseCase : IGetMyFavouritesUseCase
{
    private readonly IFavouriteRepository _favouriteRepository;
    private readonly IRoomReader _roomReader;

    public GetMyFavouritesUseCase(
        IFavouriteRepository favouriteRepository,
        IRoomReader roomReader)
    {
        _favouriteRepository = favouriteRepository ?? throw new ArgumentNullException(nameof(favouriteRepository));
        _roomReader = roomReader ?? throw new ArgumentNullException(nameof(roomReader));
    }

    public async Task<FavouriteListResultDto> ExecuteAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            throw new RequestValidationException("userId", "User identifier cannot be empty.");
        }

        var favourites = await _favouriteRepository.GetByUserIdAsync(userId, cancellationToken);
        var items = await FavouriteRoomListProjection.ProjectAsync(favourites, _roomReader, cancellationToken);

        return new FavouriteListResultDto(items, items.Count);
    }
}
