using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.RoomListings;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.RoomGallery;

public sealed class UploadRoomPhotoUseCase : IUploadRoomPhotoUseCase
{
    private readonly IRoomRepository _roomRepository;
    private readonly IRoomPhotoRepository _photoRepository;
    private readonly IImageCompressionService _compressionService;
    private readonly IRoomPhotoStorageService _storageService;
    private readonly TimeProvider _timeProvider;
    private readonly IListingGallerySyncService? _gallerySyncService;

    public UploadRoomPhotoUseCase(
        IRoomRepository roomRepository,
        IRoomPhotoRepository photoRepository,
        IImageCompressionService compressionService,
        IRoomPhotoStorageService storageService,
        TimeProvider? timeProvider = null,
        IListingGallerySyncService? gallerySyncService = null)
    {
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
        _photoRepository = photoRepository ?? throw new ArgumentNullException(nameof(photoRepository));
        _compressionService = compressionService ?? throw new ArgumentNullException(nameof(compressionService));
        _storageService = storageService ?? throw new ArgumentNullException(nameof(storageService));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _gallerySyncService = gallerySyncService;
    }

    public async Task<RoomPhotoDto> ExecuteAsync(
        UploadRoomPhotoCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.RoomId))
        {
            throw new InvalidRoomPhotoException("Room ID is required.");
        }

        if (command.UploadedByUserId == Guid.Empty)
        {
            throw new InvalidRoomPhotoException("Uploader user ID is required.");
        }

        if (command.FileBytes is null || command.FileBytes.Length == 0)
        {
            throw new InvalidRoomPhotoException("Photo file cannot be empty.");
        }

        if (command.FileBytes.Length > RoomPhoto.MaxFileSizeBytes)
        {
            throw new InvalidRoomPhotoException(
                $"Photo file exceeds the maximum allowed size of {RoomPhoto.MaxFileSizeBytes / (1024 * 1024)} MB.");
        }

        if (command.Is360 && command.IsCover)
        {
            throw new InvalidRoomPhotoException("A 360-degree panorama photo cannot be selected as the cover image.");
        }

        var normalizedRoomId = command.RoomId.Trim();
        var room = await _roomRepository.GetByIdAsync(normalizedRoomId, cancellationToken);
        if (room is null)
        {
            throw new NotFoundException($"Room '{normalizedRoomId}' was not found.");
        }

        RoomGalleryAuthorization.EnsureCanManageGallery(room, command.UploadedByUserId, command.IsAdmin);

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

            RoomGalleryAuthorization.EnsureCanManageGallery(room, command.UploadedByUserId, command.IsAdmin);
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
        var normalizedClientUploadId = string.IsNullOrWhiteSpace(command.ClientUploadId)
            ? null
            : command.ClientUploadId.Trim();

        if (normalizedClientUploadId is not null)
        {
            var existingDuplicate = await _photoRepository.FindByClientUploadIdAsync(
                canonicalRoomId,
                normalizedClientUploadId,
                cancellationToken);
            if (existingDuplicate is not null)
            {
                await EnsureRoomSyncedForDuplicateUploadAsync(room, command.IsAdmin, cancellationToken);
                return RoomGalleryMapper.ToDto(existingDuplicate);
            }
        }

        var legacySeedPhotos = _gallerySyncService?.BuildLegacySeedPhotos(room);
        var existingPhotos = _gallerySyncService is not null
            ? await _gallerySyncService.ResolveEffectiveGalleryAsync(room, cancellationToken)
            : await _photoRepository.GetByRoomIdAsync(canonicalRoomId, cancellationToken);

        if (existingPhotos.Count >= RoomPhoto.MaxPhotosPerRoom)
        {
            throw new RoomPhotoQuotaExceededException(
                $"Room '{canonicalRoomId}' has reached the maximum limit of {RoomPhoto.MaxPhotosPerRoom} photos.");
        }

        if (command.Is360 && existingPhotos.Count(p => p.Is360) >= RoomPhoto.Max360PhotosPerRoom)
        {
            throw new RoomPhotoQuotaExceededException(
                $"Room '{canonicalRoomId}' has reached the maximum limit of {RoomPhoto.Max360PhotosPerRoom} 360-degree photos.");
        }

        var processedImage = await _compressionService.ProcessAsync(
            command.FileBytes,
            command.ContentType,
            command.Is360,
            cancellationToken);

        var photoId = $"photo-{Guid.NewGuid():N}";
        var storedPhoto = await _storageService.UploadAsync(
            canonicalRoomId,
            photoId,
            processedImage,
            cancellationToken);

        var policy = new RoomPhotoUploadPolicy(
            MaxTotalPhotos: RoomPhoto.MaxPhotosPerRoom,
            Max360Photos: RoomPhoto.Max360PhotosPerRoom,
            LegacySeedPhotos: legacySeedPhotos,
            ClientUploadId: normalizedClientUploadId);

        RoomPhoto newPhoto;
        try
        {
            newPhoto = await _photoRepository.AddWithinQuotaAsync(
                canonicalRoomId,
                policy,
                command.IsCover,
                (displayOrder, isCover) => RoomPhoto.Create(
                    id: photoId,
                    roomId: canonicalRoomId,
                    url: storedPhoto.Url,
                    thumbnailUrl: storedPhoto.ThumbnailUrl,
                    objectKey: storedPhoto.ObjectKey,
                    thumbnailObjectKey: storedPhoto.ThumbnailObjectKey,
                    contentType: processedImage.ContentType,
                    sizeBytes: processedImage.CompressedBytes.LongLength,
                    width: processedImage.Width,
                    height: processedImage.Height,
                    is360: command.Is360,
                    isCover: isCover,
                    displayOrder: displayOrder,
                    caption: command.Caption,
                    uploadedByUserId: command.UploadedByUserId,
                    uploadedAtUtc: _timeProvider.GetUtcNow(),
                    clientUploadId: normalizedClientUploadId),
                cancellationToken);
        }
        catch
        {
            await DeleteStorageBestEffortAsync(storedPhoto.ObjectKey, storedPhoto.ThumbnailObjectKey);
            throw;
        }

        // If a concurrent duplicate request with the same Idempotency-Key committed first,
        // clean up our redundant storage objects, ensure Room caught up to the winning gallery state,
        // and return the winning photo idempotently.
        if (!string.Equals(newPhoto.Id, photoId, StringComparison.Ordinal))
        {
            await DeleteStorageBestEffortAsync(storedPhoto.ObjectKey, storedPhoto.ThumbnailObjectKey);
            await EnsureRoomSyncedForDuplicateUploadAsync(room, command.IsAdmin, cancellationToken);
            return RoomGalleryMapper.ToDto(newPhoto);
        }

        if (_gallerySyncService is not null)
        {
            var syncOutcome = await _gallerySyncService.SyncRoomFromGalleryAsync(
                canonicalRoomId,
                invalidatesVerification: true,
                blockIfRejectedForNonAdmin: !command.IsAdmin,
                throwOnProjectionSyncFailure: false,
                cancellationToken);

            if (syncOutcome.WasRejectedByModeration)
            {
                await RollbackRejectedUploadBestEffortAsync(canonicalRoomId, newPhoto);
                throw new InvalidRoomModerationTransitionException(
                    "Rejected listings cannot be modified by the landlord.");
            }
        }

        return RoomGalleryMapper.ToDto(newPhoto);
    }

    private async Task EnsureRoomSyncedForDuplicateUploadAsync(
        Room room,
        bool isAdmin,
        CancellationToken cancellationToken)
    {
        if (_gallerySyncService is null)
        {
            return;
        }

        var snapshot = await _photoRepository.GetGallerySnapshotAsync(room.Id, cancellationToken);
        if (snapshot.StateVersion > 0 && room.GalleryStateVersion >= snapshot.StateVersion)
        {
            return;
        }

        var syncOutcome = await _gallerySyncService.SyncRoomFromGalleryAsync(
            room.Id,
            invalidatesVerification: true,
            blockIfRejectedForNonAdmin: !isAdmin,
            throwOnProjectionSyncFailure: false,
            cancellationToken);

        if (syncOutcome.WasRejectedByModeration)
        {
            throw new InvalidRoomModerationTransitionException(
                "Rejected listings cannot be modified by the landlord.");
        }
    }

    private async Task RollbackRejectedUploadBestEffortAsync(string roomId, RoomPhoto photo)
    {
        try
        {
            await _photoRepository.MarkPendingDeletionAsync(roomId, photo.Id, minStandardPhotosRequired: 0, legacySeedPhotos: null, CancellationToken.None);
            await DeleteStorageBestEffortAsync(photo.ObjectKey, photo.ThumbnailObjectKey);
            await _photoRepository.DeleteAsync(roomId, photo.Id, CancellationToken.None);
        }
        catch
        {
            // Preserve moderation rejection error even if rollback cleanup encounters transient failure.
        }
    }

    private async Task DeleteStorageBestEffortAsync(string objectKey, string thumbnailObjectKey)
    {
        try
        {
            await _storageService.DeleteAsync(objectKey, thumbnailObjectKey, CancellationToken.None);
        }
        catch
        {
            // Preserve original exception when rollback cleanup fails.
        }
    }
}
