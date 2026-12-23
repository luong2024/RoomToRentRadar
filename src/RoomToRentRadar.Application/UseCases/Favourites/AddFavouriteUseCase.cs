using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.UseCases.Favourites;

public sealed class AddFavouriteUseCase : IAddFavouriteUseCase
{
    public const int MaxFavouritesPerUser = 200;

    private readonly IFavouriteRepository _favouriteRepository;
    private readonly IRoomReader _roomReader;
    private readonly TimeProvider _timeProvider;

    public AddFavouriteUseCase(
        IFavouriteRepository favouriteRepository,
        IRoomReader roomReader,
        TimeProvider? timeProvider = null)
    {
        _favouriteRepository = favouriteRepository ?? throw new ArgumentNullException(nameof(favouriteRepository));
        _roomReader = roomReader ?? throw new ArgumentNullException(nameof(roomReader));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<FavouriteRoomItemDto> ExecuteAsync(
        Guid userId,
        string roomId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            throw new RequestValidationException("userId", "User identifier cannot be empty.");
        }

        if (!FavouriteRoom.TryValidateRoomId(roomId, out var trimmedRoomId, out var errorMessage))
        {
            throw new RequestValidationException("roomId", errorMessage!);
        }

        // 1. Check idempotency first: if the room is already in the user's favourites, return it directly
        var existing = await _favouriteRepository.GetByUserAndRoomIdAsync(userId, trimmedRoomId, cancellationToken);
        if (existing is not null)
        {
            var existingRoom = await _roomReader.GetByIdAsync(existing.RoomId, cancellationToken);
            return FavouriteRoomMapper.ToDto(existing, existingRoom);
        }

        // 2. Verify room existence and public/favourite eligibility (Published or Verified, not Rejected/Unpublished)
        var room = await _roomReader.GetByIdAsync(trimmedRoomId, cancellationToken);
        if (room is null)
        {
            throw new NotFoundException($"Room with ID '{trimmedRoomId}' was not found.");
        }

        if (!room.IsEligibleForFavourites)
        {
            throw new RequestValidationException(
                "roomId",
                $"Room '{room.Id}' is not published or verified and cannot be added to favourites.");
        }

        // 3. Atomically enforce per-account favourite quota and persist using canonical Room.Id
        var now = _timeProvider.GetUtcNow();
        var favourite = FavouriteRoom.Create(userId, room.Id, now);
        var (saved, status) = await _favouriteRepository.TryAddWithQuotaAsync(
            favourite,
            MaxFavouritesPerUser,
            cancellationToken);

        if (status == FavouriteAddStatus.QuotaExceeded || saved is null)
        {
            throw new RequestValidationException(
                "favourites",
                $"Favourites limit of {MaxFavouritesPerUser} rooms per account has been reached.");
        }

        return FavouriteRoomMapper.ToDto(saved, room);
    }
}
