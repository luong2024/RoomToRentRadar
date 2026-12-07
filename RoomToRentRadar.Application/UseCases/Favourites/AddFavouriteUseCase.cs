using RoomToRentRadar.Application.UseCases.Rooms;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Inbound.UseCases.Favourites;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Favourites;

/// <summary>
/// Saves a room to the authenticated user's favourites idempotently
/// (US06 AC1–AC2, UC-10, BR-FAV-01..02, <c>operationId: addFavourite</c>).
/// </summary>
public sealed class AddFavouriteUseCase : IAddFavouriteUseCase
{
    private readonly IRoomRepository _roomRepository;
    private readonly IFavouriteRepository _favouriteRepository;
    private readonly ICurrentUserContextPort _currentUserContext;
    private readonly IClock _clock;

    public AddFavouriteUseCase(
        IRoomRepository roomRepository,
        IFavouriteRepository favouriteRepository,
        ICurrentUserContextPort currentUserContext,
        IClock clock)
    {
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
        _favouriteRepository = favouriteRepository ?? throw new ArgumentNullException(nameof(favouriteRepository));
        _currentUserContext = currentUserContext ?? throw new ArgumentNullException(nameof(currentUserContext));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task ExecuteAsync(string userId, string roomId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        if (string.IsNullOrWhiteSpace(roomId))
        {
            throw new EntityNotFoundException(ProblemCodes.RoomNotFound, "Room ID is required.");
        }

        var normalizedRoomId = roomId.Trim();
        var room = await _roomRepository.GetByIdAsync(normalizedRoomId, ct).ConfigureAwait(false);
        if (room is null)
        {
            throw new EntityNotFoundException(ProblemCodes.RoomNotFound, $"Room with ID '{normalizedRoomId}' was not found.");
        }

        // BR-LST-04a (anti-IDOR): hidden rooms cannot be revealed or saved by non-owners/non-admins.
        RoomQueryHelper.EnsureViewable(room, normalizedRoomId, _currentUserContext);

        var favourite = new Favourite(userId.Trim(), room.Id, _clock.UtcNow);
        var outcome = await _favouriteRepository
            .AddIdempotentAsync(favourite, Favourite.MaxFavouritesPerUser, ct)
            .ConfigureAwait(false);

        if (outcome == FavouriteAddOutcome.LimitExceeded)
        {
            throw new LimitExceededException(
                $"You can save at most {Favourite.MaxFavouritesPerUser} favourite rooms.",
                ProblemCodes.LimitExceeded);
        }
    }
}
