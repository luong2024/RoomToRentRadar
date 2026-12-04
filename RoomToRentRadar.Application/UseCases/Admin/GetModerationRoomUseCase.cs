using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Inbound.UseCases.Admin;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Admin;

/// <summary>
/// <c>operationId: getModerationRoom</c> (UC-41, SCR-ADM-02): full listing plus the landlord block.
/// A missing room is <c>404 ROOM_NOT_FOUND</c>; an orphan landlord is a deliberate <c>404 NOT_FOUND</c>.
/// </summary>
public sealed class GetModerationRoomUseCase : IGetModerationRoomUseCase
{
    private readonly IRoomRepository _roomRepository;
    private readonly IRoomPhotoRepository _photoRepository;
    private readonly IUserRepository _userRepository;
    private readonly IPhotoStoragePort _storage;

    public GetModerationRoomUseCase(
        IRoomRepository roomRepository,
        IRoomPhotoRepository photoRepository,
        IUserRepository userRepository,
        IPhotoStoragePort storage)
    {
        ArgumentNullException.ThrowIfNull(roomRepository);
        ArgumentNullException.ThrowIfNull(photoRepository);
        ArgumentNullException.ThrowIfNull(userRepository);
        ArgumentNullException.ThrowIfNull(storage);

        _roomRepository = roomRepository;
        _photoRepository = photoRepository;
        _userRepository = userRepository;
        _storage = storage;
    }

    public async Task<ModerationRoomDto> ExecuteAsync(string roomId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            throw new DomainValidationException("Room id is required.", ProblemCodes.ValidationFailed);
        }

        var room = await _roomRepository
            .GetByIdAsync(roomId, ct)
            .ConfigureAwait(false)
            ?? throw new EntityNotFoundException(
                ProblemCodes.RoomNotFound,
                $"Room '{roomId}' was not found.");

        var landlord = await _userRepository
            .GetByIdAsync(room.LandlordId, ct)
            .ConfigureAwait(false)
            ?? throw new EntityNotFoundException(
                ProblemCodes.NotFound,
                $"Landlord '{room.LandlordId}' was not found.");

        var photos = await _photoRepository
            .ListByRoomAsync(room.Id, ct)
            .ConfigureAwait(false);

        return ModerationRoomMapper.ToDetail(room, photos, landlord, _storage);
    }
}
