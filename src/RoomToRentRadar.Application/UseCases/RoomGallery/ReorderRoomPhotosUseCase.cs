using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.RoomListings;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.RoomGallery;

public sealed class ReorderRoomPhotosUseCase : IReorderRoomPhotosUseCase
{
    private readonly IRoomRepository _roomRepository;
    private readonly IRoomPhotoRepository _photoRepository;
    private readonly IListingGallerySyncService? _gallerySyncService;

    public ReorderRoomPhotosUseCase(
        IRoomRepository roomRepository,
        IRoomPhotoRepository photoRepository,
        IListingGallerySyncService? gallerySyncService = null)
    {
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
        _photoRepository = photoRepository ?? throw new ArgumentNullException(nameof(photoRepository));
        _gallerySyncService = gallerySyncService;
    }

    public async Task<RoomGalleryResponse> ExecuteAsync(
        ReorderRoomPhotosCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.RoomId))
        {
            throw new InvalidRoomPhotoException("Room ID is required.");
        }

        var normalizedRoomId = command.RoomId.Trim();
        var room = await _roomRepository.GetByIdAsync(normalizedRoomId, cancellationToken);
        if (room is null)
        {
            throw new NotFoundException($"Room '{normalizedRoomId}' was not found.");
        }

        RoomGalleryAuthorization.EnsureCanManageGallery(room, command.ActorUserId, command.IsAdmin);

        if (!command.IsAdmin)
        {
            room.EnsureEditableByLandlord();
        }

        if (!command.IsAdmin && room.ModerationStatus == ModerationStatus.Rejected)
        {
            throw new InvalidRoomModerationTransitionException(
                "Rejected listings cannot be modified by the landlord.");
        }

        if (room.PendingGallerySync is not null && _gallerySyncService is not null)
        {
            var syncResult = await _gallerySyncService.CompletePendingGallerySyncAsync(room, cancellationToken);
            if (syncResult?.LatestRoom is not null)
            {
                room = syncResult.LatestRoom;
            }

            RoomGalleryAuthorization.EnsureCanManageGallery(room, command.ActorUserId, command.IsAdmin);
            if (!command.IsAdmin)
            {
                room.EnsureEditableByLandlord();
            }

            if (!command.IsAdmin && room.ModerationStatus == ModerationStatus.Rejected)
            {
                throw new InvalidRoomModerationTransitionException(
                    "Rejected listings cannot be modified by the landlord.");
            }
        }

        var canonicalRoomId = room.Id;

        var orderedIds = (command.OrderedPhotoIds ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .ToList();

        if (orderedIds.Distinct(StringComparer.Ordinal).Count() != orderedIds.Count)
        {
            throw new InvalidRoomPhotoException("Ordered photo IDs cannot contain duplicates.");
        }

        var legacySeedPhotos = _gallerySyncService?.BuildLegacySeedPhotos(room);
        var updatedPhotos = await _photoRepository.ReorderAsync(
            canonicalRoomId,
            orderedIds,
            command.CoverPhotoId,
            legacySeedPhotos,
            cancellationToken);

        if (_gallerySyncService is not null)
        {
            await _gallerySyncService.SyncRoomFromGalleryAsync(
                canonicalRoomId,
                invalidatesVerification: false,
                blockIfRejectedForNonAdmin: false,
                throwOnProjectionSyncFailure: false,
                cancellationToken);
        }

        return RoomGalleryMapper.ToGalleryResponse(canonicalRoomId, updatedPhotos);
    }
}
