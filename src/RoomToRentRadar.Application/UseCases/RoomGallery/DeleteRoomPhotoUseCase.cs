using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.RoomListings;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.RoomGallery;

public sealed class DeleteRoomPhotoUseCase : IDeleteRoomPhotoUseCase
{
    public const int DefaultMaxStorageDeleteAttempts = 3;
    private static readonly TimeSpan DefaultStorageDeleteRetryDelay = TimeSpan.FromMilliseconds(150);

    private readonly IRoomRepository _roomRepository;
    private readonly IRoomPhotoRepository _photoRepository;
    private readonly IRoomPhotoStorageService _storageService;
    private readonly IListingImageStorageService? _listingImageStorage;
    private readonly IListingGallerySyncService? _gallerySyncService;
    private readonly int _maxStorageDeleteAttempts;
    private readonly TimeSpan _storageDeleteRetryDelay;

    public DeleteRoomPhotoUseCase(
        IRoomRepository roomRepository,
        IRoomPhotoRepository photoRepository,
        IRoomPhotoStorageService storageService,
        IListingImageStorageService? listingImageStorage = null,
        IListingGallerySyncService? gallerySyncService = null)
        : this(
            roomRepository,
            photoRepository,
            storageService,
            DefaultMaxStorageDeleteAttempts,
            DefaultStorageDeleteRetryDelay,
            listingImageStorage,
            gallerySyncService)
    {
    }

    internal DeleteRoomPhotoUseCase(
        IRoomRepository roomRepository,
        IRoomPhotoRepository photoRepository,
        IRoomPhotoStorageService storageService,
        int maxStorageDeleteAttempts,
        TimeSpan storageDeleteRetryDelay,
        IListingImageStorageService? listingImageStorage = null,
        IListingGallerySyncService? gallerySyncService = null)
    {
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
        _photoRepository = photoRepository ?? throw new ArgumentNullException(nameof(photoRepository));
        _storageService = storageService ?? throw new ArgumentNullException(nameof(storageService));
        _listingImageStorage = listingImageStorage;
        _gallerySyncService = gallerySyncService;
        _maxStorageDeleteAttempts = Math.Max(1, maxStorageDeleteAttempts);
        _storageDeleteRetryDelay = storageDeleteRetryDelay < TimeSpan.Zero ? TimeSpan.Zero : storageDeleteRetryDelay;
    }

    public async Task ExecuteAsync(
        string roomId,
        string photoId,
        Guid actorUserId,
        bool isAdmin = false,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            throw new InvalidRoomPhotoException("Room ID is required.");
        }

        if (string.IsNullOrWhiteSpace(photoId))
        {
            throw new InvalidRoomPhotoException("Photo ID is required.");
        }

        var normalizedRoomId = roomId.Trim();
        var normalizedPhotoId = photoId.Trim();

        var room = await _roomRepository.GetByIdAsync(normalizedRoomId, cancellationToken);
        if (room is null)
        {
            throw new NotFoundException($"Room '{normalizedRoomId}' was not found.");
        }

        RoomGalleryAuthorization.EnsureCanManageGallery(room, actorUserId, isAdmin);

        if (!isAdmin)
        {
            room.EnsureEditableByLandlord();
        }

        if (!isAdmin && room.ModerationStatus == ModerationStatus.Rejected)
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

            RoomGalleryAuthorization.EnsureCanManageGallery(room, actorUserId, isAdmin);
            if (!isAdmin)
            {
                room.EnsureEditableByLandlord();
            }

            if (!isAdmin && room.ModerationStatus == ModerationStatus.Rejected)
            {
                throw new InvalidRoomModerationTransitionException(
                    "Rejected listings cannot be modified by the landlord.");
            }
        }

        var canonicalRoomId = room.Id;
        var legacySeedPhotos = _gallerySyncService?.BuildLegacySeedPhotos(room);
        var minStandardPhotosRequired = room.IsDisplayable &&
            (room.ImageUrls?.Count ?? 0) >= RoomPhoto.MinStandardPhotosForPublish
                ? RoomPhoto.MinStandardPhotosForPublish
                : 0;

        // Phase 1 (Atomic DB): Mark photo as pending deletion (IsDeleted = true), hide from gallery,
        // enforce published min-standard invariant, free quota slot, and promote the next Standard cover.
        var targetPhoto = await _photoRepository.MarkPendingDeletionAsync(
            canonicalRoomId,
            normalizedPhotoId,
            minStandardPhotosRequired,
            legacySeedPhotos,
            cancellationToken);
        if (targetPhoto is null)
        {
            var pending = await _photoRepository.GetPendingDeletionAsync(canonicalRoomId, cancellationToken);
            targetPhoto = pending.FirstOrDefault(p => string.Equals(p.Id, normalizedPhotoId, StringComparison.Ordinal));
        }

        if (targetPhoto is null)
        {
            throw new RoomPhotoNotFoundException($"Photo '{normalizedPhotoId}' was not found in room '{canonicalRoomId}'.");
        }

        if (_gallerySyncService is not null)
        {
            var syncOutcome = await _gallerySyncService.SyncRoomFromGalleryAsync(
                canonicalRoomId,
                invalidatesVerification: true,
                blockIfRejectedForNonAdmin: !isAdmin,
                throwOnProjectionSyncFailure: false,
                cancellationToken);

            if (!isAdmin &&
                (syncOutcome.WasRejectedByModeration ||
                 syncOutcome.UpdatedRoom?.ModerationStatus is ModerationStatus.Removed or ModerationStatus.Rejected))
            {
                await RollbackPendingDeletionBestEffortAsync(canonicalRoomId, targetPhoto);
                ThrowModerationBlockedException(syncOutcome.UpdatedRoom);
            }
        }
        else if (!isAdmin)
        {
            var latestRoom = await _roomRepository.GetByIdAsync(canonicalRoomId, cancellationToken);
            if (latestRoom is not null &&
                latestRoom.ModerationStatus is ModerationStatus.Removed or ModerationStatus.Rejected)
            {
                await RollbackPendingDeletionBestEffortAsync(canonicalRoomId, targetPhoto);
                ThrowModerationBlockedException(latestRoom);
            }
        }

        // Phase 2 (Storage + Hard-delete): Delete backing objects according to photo storage provider;
        // external legacy URLs are never deleted from third-party hosts.
        await DeletePhotoStorageWithRetryAsync(targetPhoto, cancellationToken);
        await _photoRepository.DeleteAsync(canonicalRoomId, normalizedPhotoId, CancellationToken.None);
    }

    private async Task RollbackPendingDeletionBestEffortAsync(string roomId, RoomPhoto targetPhoto)
    {
        try
        {
            await _photoRepository.RestorePendingDeletionAsync(
                roomId,
                targetPhoto.Id,
                targetPhoto.IsCover,
                CancellationToken.None);
        }
        catch
        {
            // Preserve the moderation/removal error even if rollback cleanup fails transiently.
        }
    }

    private static void ThrowModerationBlockedException(Room? latestRoom)
    {
        if (latestRoom?.ModerationStatus == ModerationStatus.Removed)
        {
            latestRoom.EnsureEditableByLandlord();
        }

        throw new InvalidRoomModerationTransitionException(
            "Rejected listings cannot be modified by the landlord.");
    }

    public async Task<int> CleanupPendingDeletionsAsync(
        string roomId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return 0;
        }

        var normalizedRoomId = roomId.Trim();
        var pending = await _photoRepository.GetPendingDeletionAsync(normalizedRoomId, cancellationToken);
        var cleanedCount = 0;

        foreach (var photo in pending)
        {
            await DeletePhotoStorageWithRetryAsync(photo, cancellationToken);
            await _photoRepository.DeleteAsync(normalizedRoomId, photo.Id, CancellationToken.None);
            cleanedCount++;
        }

        return cleanedCount;
    }

    private async Task DeletePhotoStorageWithRetryAsync(
        RoomPhoto photo,
        CancellationToken cancellationToken)
    {
        if (photo.IsLegacyExternalPhoto)
        {
            return;
        }

        if (photo.IsLegacyAzurePhoto)
        {
            if (_listingImageStorage is null)
            {
                return;
            }

            await ExecuteWithRetryAsync(
                () => _listingImageStorage.DeleteAsync(photo.Url, cancellationToken),
                cancellationToken);
            return;
        }

        await ExecuteWithRetryAsync(
            () => _storageService.DeleteAsync(photo.ObjectKey, photo.ThumbnailObjectKey, cancellationToken),
            cancellationToken);
    }

    private async Task ExecuteWithRetryAsync(
        Func<Task> action,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await action();
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch when (attempt < _maxStorageDeleteAttempts)
            {
                if (_storageDeleteRetryDelay > TimeSpan.Zero)
                {
                    await Task.Delay(_storageDeleteRetryDelay, cancellationToken);
                }
            }
        }
    }
}
