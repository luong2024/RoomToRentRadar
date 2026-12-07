using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.UseCases.RoomListings;

public sealed record GallerySyncOutcome(
    bool Synced,
    bool WasRejectedByModeration,
    Room? UpdatedRoom);

public interface IListingGallerySyncService
{
    IReadOnlyList<RoomPhoto> BuildLegacySeedPhotos(Room room);

    Task<IReadOnlyList<RoomPhoto>> ResolveEffectiveGalleryAsync(
        Room room,
        CancellationToken cancellationToken = default);

    Task<GallerySyncOutcome> SyncRoomFromGalleryAsync(
        string roomId,
        bool invalidatesVerification,
        bool blockIfRejectedForNonAdmin = false,
        bool throwOnProjectionSyncFailure = false,
        CancellationToken cancellationToken = default);
}

public sealed class ListingGallerySyncService : IListingGallerySyncService
{
    private const int MaxRoomUpdateRetries = 5;

    private readonly IRoomRepository _roomRepository;
    private readonly IRoomPhotoRepository _photoRepository;
    private readonly IRoomListingVisibilityWriter _visibilityWriter;
    private readonly IRoomListingCacheInvalidator _cacheInvalidator;
    private readonly IListingImageStorageService? _listingImageStorage;
    private readonly TimeProvider _timeProvider;

    public ListingGallerySyncService(
        IRoomRepository roomRepository,
        IRoomPhotoRepository photoRepository,
        IRoomListingVisibilityWriter visibilityWriter,
        IRoomListingCacheInvalidator cacheInvalidator,
        IListingImageStorageService? listingImageStorage = null,
        TimeProvider? timeProvider = null)
    {
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
        _photoRepository = photoRepository ?? throw new ArgumentNullException(nameof(photoRepository));
        _visibilityWriter = visibilityWriter ?? throw new ArgumentNullException(nameof(visibilityWriter));
        _cacheInvalidator = cacheInvalidator ?? throw new ArgumentNullException(nameof(cacheInvalidator));
        _listingImageStorage = listingImageStorage;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public IReadOnlyList<RoomPhoto> BuildLegacySeedPhotos(Room room)
    {
        ArgumentNullException.ThrowIfNull(room);

        var urls = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        if (room.ImageUrls is not null)
        {
            foreach (var rawUrl in room.ImageUrls)
            {
                if (string.IsNullOrWhiteSpace(rawUrl))
                {
                    continue;
                }

                var trimmed = rawUrl.Trim();
                if (seen.Add(trimmed))
                {
                    urls.Add(trimmed);
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(room.ThumbnailUrl))
        {
            var thumb = room.ThumbnailUrl.Trim();
            if (seen.Add(thumb))
            {
                urls.Insert(0, thumb);
            }
        }

        if (urls.Count == 0)
        {
            return Array.Empty<RoomPhoto>();
        }

        var coverIndex = -1;
        if (!string.IsNullOrWhiteSpace(room.CoverImageId))
        {
            var expectedCoverId = room.CoverImageId.Trim();
            coverIndex = urls.FindIndex(url =>
                string.Equals(RoomPhoto.CreateDeterministicLegacyId(url), expectedCoverId, StringComparison.Ordinal));
        }

        if (coverIndex < 0 && !string.IsNullOrWhiteSpace(room.ThumbnailUrl))
        {
            var expectedThumb = room.ThumbnailUrl.Trim();
            coverIndex = urls.FindIndex(url => string.Equals(url, expectedThumb, StringComparison.Ordinal));
        }

        if (coverIndex < 0)
        {
            coverIndex = 0;
        }

        var ownerId = room.LandlordId ?? Guid.Empty;
        var uploadedAt = room.CreatedAt != default
            ? new DateTimeOffset(DateTime.SpecifyKind(room.CreatedAt, DateTimeKind.Utc))
            : _timeProvider.GetUtcNow();

        var photos = new List<RoomPhoto>(urls.Count);
        for (var i = 0; i < urls.Count; i++)
        {
            var url = urls[i];
            var isAzureManaged = _listingImageStorage?.OwnsUrl(url) == true;
            photos.Add(RoomPhoto.CreateLegacy(
                roomId: room.Id,
                url: url,
                displayOrder: i,
                isCover: i == coverIndex,
                uploadedByUserId: ownerId,
                uploadedAtUtc: uploadedAt,
                isAzureManaged: isAzureManaged));
        }

        return photos;
    }

    public async Task<IReadOnlyList<RoomPhoto>> ResolveEffectiveGalleryAsync(
        Room room,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(room);

        var snapshot = await _photoRepository.GetGallerySnapshotAsync(room.Id, cancellationToken);
        if (snapshot.Photos.Count > 0)
        {
            return snapshot.Photos;
        }

        if (snapshot.StateVersion > 0)
        {
            return Array.Empty<RoomPhoto>();
        }

        return BuildLegacySeedPhotos(room);
    }

    public async Task<GallerySyncOutcome> SyncRoomFromGalleryAsync(
        string roomId,
        bool invalidatesVerification,
        bool blockIfRejectedForNonAdmin = false,
        bool throwOnProjectionSyncFailure = false,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return new GallerySyncOutcome(false, false, null);
        }

        var normalizedRoomId = roomId.Trim();
        Room? persistedRoom = null;

        for (var attempt = 1; attempt <= MaxRoomUpdateRetries; attempt++)
        {
            var room = await _roomRepository.GetByIdAsync(normalizedRoomId, cancellationToken);
            if (room is null)
            {
                return new GallerySyncOutcome(false, false, null);
            }

            if (room.ModerationStatus == ModerationStatus.Rejected)
            {
                return new GallerySyncOutcome(
                    Synced: false,
                    WasRejectedByModeration: blockIfRejectedForNonAdmin,
                    UpdatedRoom: room);
            }

            var snapshot = await _photoRepository.GetGallerySnapshotAsync(room.Id, cancellationToken);
            if (snapshot.StateVersion == 0 && snapshot.Photos.Count == 0)
            {
                return new GallerySyncOutcome(false, false, room);
            }

            var standardPhotos = snapshot.Photos
                .Where(p => !p.Is360)
                .OrderBy(p => p.DisplayOrder)
                .ThenBy(p => p.UploadedAtUtc)
                .ToList();

            var coverPhoto = standardPhotos.FirstOrDefault(p => p.IsCover)
                ?? standardPhotos.FirstOrDefault();

            var coverImageId = coverPhoto?.Id;
            var thumbnailUrl = coverPhoto is null
                ? null
                : !string.IsNullOrWhiteSpace(coverPhoto.ThumbnailUrl)
                    ? coverPhoto.ThumbnailUrl
                    : coverPhoto.Url;
            var standardUrls = standardPhotos.Select(p => p.Url).ToList();

            if (!room.TryApplyGalleryProjection(coverImageId, thumbnailUrl, standardUrls, snapshot.StateVersion))
            {
                // A newer gallery state has already been applied to Room; do not regress with stale metadata.
                return new GallerySyncOutcome(true, false, room);
            }

            var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
            if (invalidatesVerification)
            {
                room.InvalidateVerificationForContentChange(nowUtc);
            }
            else
            {
                room.LastUpdatedDate = nowUtc;
            }

            try
            {
                await _roomRepository.UpdateAsync(room, locationUpdate: null, cancellationToken);
                persistedRoom = room;
                break;
            }
            catch (ConcurrencyConflictException) when (attempt < MaxRoomUpdateRetries)
            {
                // Reload latest Room document and re-apply current gallery snapshot.
            }
        }

        if (persistedRoom is null)
        {
            throw new ConcurrencyConflictException(
                $"Could not synchronize gallery metadata for room '{normalizedRoomId}' due to concurrent updates.");
        }

        if (persistedRoom.IsDisplayable && persistedRoom.GetLocation() is not null)
        {
            try
            {
                var campuses = await _visibilityWriter.PublishAsync(
                    persistedRoom,
                    persistedRoom.PendingSyncId,
                    cancellationToken);

                var campusesToInvalidate = new HashSet<string>(campuses, StringComparer.Ordinal);
                if (!string.IsNullOrWhiteSpace(persistedRoom.CampusId))
                {
                    campusesToInvalidate.Add(persistedRoom.CampusId.Trim());
                }

                foreach (var campusId in campusesToInvalidate)
                {
                    await _cacheInvalidator.InvalidateCampusAsync(campusId, cancellationToken);
                }

                await _visibilityWriter.CompletePublicationSyncAsync(
                    persistedRoom.Id,
                    persistedRoom.PendingSyncId,
                    cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                if (throwOnProjectionSyncFailure)
                {
                    throw new ListingPublicationSyncException(
                        persistedRoom.Id,
                        "Listing gallery changes were saved, but public search and map synchronization is temporarily unavailable. Retry shortly.",
                        ex);
                }
            }
        }

        return new GallerySyncOutcome(true, false, persistedRoom);
    }
}
