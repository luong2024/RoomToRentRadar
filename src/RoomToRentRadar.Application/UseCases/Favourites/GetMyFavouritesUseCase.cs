using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Application.UseCases.Favourites;

public sealed class GetMyFavouritesUseCase : IGetMyFavouritesUseCase
{
    private readonly IFavouriteRepository _favouriteRepository;
    private readonly IRoomRepository _roomRepository;

    public GetMyFavouritesUseCase(
        IFavouriteRepository favouriteRepository,
        IRoomRepository roomRepository)
    {
        _favouriteRepository = favouriteRepository ?? throw new ArgumentNullException(nameof(favouriteRepository));
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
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
        var items = await FavouriteRoomListProjection.ProjectAsync(favourites, _roomRepository, cancellationToken);

        return new FavouriteListResultDto(items, items.Count);
    }
}
