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
        var preReorderPhotos = (_gallerySyncService is not null
            ? await _gallerySyncService.ResolveEffectiveGalleryAsync(room, cancellationToken)
            : await _photoRepository.GetByRoomIdAsync(canonicalRoomId, cancellationToken))
            .OrderBy(p => p.DisplayOrder)
            .ThenBy(p => p.UploadedAtUtc)
            .ToList();
        var preReorderOrderIds = preReorderPhotos.Select(p => p.Id).ToList();
        var preReorderCoverId = preReorderPhotos.FirstOrDefault(p => p.IsCover && !p.Is360)?.Id;

        var updatedPhotos = await _photoRepository.ReorderAsync(
            canonicalRoomId,
            orderedIds,
            command.CoverPhotoId,
            legacySeedPhotos,
            cancellationToken);

        if (_gallerySyncService is not null)
        {
            var syncOutcome = await _gallerySyncService.SyncRoomFromGalleryAsync(
                canonicalRoomId,
                invalidatesVerification: false,
                blockIfRejectedForNonAdmin: !command.IsAdmin,
                throwOnProjectionSyncFailure: false,
                cancellationToken);

            if (!command.IsAdmin &&
                (syncOutcome.WasRejectedByModeration ||
                 syncOutcome.UpdatedRoom?.ModerationStatus is ModerationStatus.Removed or ModerationStatus.Rejected))
            {
                await RollbackReorderBestEffortAsync(canonicalRoomId, preReorderOrderIds, preReorderCoverId);
                if (syncOutcome.UpdatedRoom?.ModerationStatus == ModerationStatus.Removed)
                {
                    syncOutcome.UpdatedRoom.EnsureEditableByLandlord();
                }

                throw new InvalidRoomModerationTransitionException(
                    "Rejected listings cannot be modified by the landlord.");
            }
        }
        else if (!command.IsAdmin)
        {
            var latestRoom = await _roomRepository.GetByIdAsync(canonicalRoomId, cancellationToken);
            if (latestRoom is not null &&
                latestRoom.ModerationStatus is ModerationStatus.Removed or ModerationStatus.Rejected)
            {
                await RollbackReorderBestEffortAsync(canonicalRoomId, preReorderOrderIds, preReorderCoverId);
                if (latestRoom.ModerationStatus == ModerationStatus.Removed)
                {
                    latestRoom.EnsureEditableByLandlord();
                }

                throw new InvalidRoomModerationTransitionException(
                    "Rejected listings cannot be modified by the landlord.");
            }
        }

        return RoomGalleryMapper.ToGalleryResponse(canonicalRoomId, updatedPhotos);
    }

    private async Task RollbackReorderBestEffortAsync(
        string roomId,
        IReadOnlyList<string> previousOrderIds,
        string? previousCoverId)
    {
        if (previousOrderIds.Count == 0)
        {
            return;
        }

        try
        {
            await _photoRepository.ReorderAsync(
                roomId,
                previousOrderIds,
                previousCoverId,
                CancellationToken.None);
        }
        catch
        {
            // Preserve the moderation/removal error even if rollback fails transiently.
        }
    }
}
