using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.UseCases.RoomListings;

public sealed record GallerySyncOutcome(
    bool Synced,
    bool WasRejectedByModeration,
    Room? UpdatedRoom);

public sealed record PendingGallerySyncResult(
    GallerySnapshot Snapshot,
    Room? LatestRoom);

public interface IListingGallerySyncService
{
    IReadOnlyList<RoomPhoto> BuildLegacySeedPhotos(Room room);

    Task<IReadOnlyList<RoomPhoto>> ResolveEffectiveGalleryAsync(
        Room room,
        CancellationToken cancellationToken = default);

    async Task<GallerySnapshot> ResolveEffectiveGallerySnapshotAsync(
        Room room,
        CancellationToken cancellationToken = default)
    {
        var photos = await ResolveEffectiveGalleryAsync(room, cancellationToken);
        return new GallerySnapshot(photos, room.GalleryStateVersion, 0, LegacyUrlsMerged: true);
    }

    Task<GallerySyncOutcome> SyncRoomFromGalleryAsync(
        string roomId,
        bool invalidatesVerification,
        bool blockIfRejectedForNonAdmin = false,
        bool throwOnProjectionSyncFailure = false,
        CancellationToken cancellationToken = default);

    Task<PendingGallerySyncResult?> CompletePendingGallerySyncAsync(
        Room room,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<PendingGallerySyncResult?>(null);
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
        var snapshot = await ResolveEffectiveGallerySnapshotAsync(room, cancellationToken);
        return snapshot.Photos;
    }

    public async Task<GallerySnapshot> ResolveEffectiveGallerySnapshotAsync(
        Room room,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(room);

        if (room.PendingGallerySync is { } pending)
        {
            return new GallerySnapshot(
                Photos: pending.ToDomainPhotos(),
                StateVersion: Math.Max(room.GalleryStateVersion, (pending.ExpectedStateVersion ?? 0) + 1),
                MinStandardPhotosRequired: pending.MinStandardPhotosRequired,
                LegacyUrlsMerged: true,
                PendingReplaceSyncId: pending.SyncId.ToString("D"));
        }

        var snapshot = await _photoRepository.GetGallerySnapshotAsync(room.Id, cancellationToken);
        if (snapshot.LegacyUrlsMerged)
        {
            return snapshot;
        }

        var legacyPhotos = BuildLegacySeedPhotos(room);
        if (legacyPhotos.Count == 0)
        {
            return snapshot;
        }

        if (snapshot.Photos.Count == 0)
        {
            return snapshot with { Photos = legacyPhotos };
        }

        // Pre-T08.7 rooms may have standard URLs in Room.ImageUrls and US03 photos (e.g. 360° panoramas)
        // in RoomPhotos simultaneously. Merge missing legacy URLs without overwriting US03 photo IDs.
        var existingUrls = snapshot.Photos
            .Where(p => !string.IsNullOrWhiteSpace(p.Url))
            .Select(p => p.Url.Trim())
            .ToHashSet(StringComparer.Ordinal);
        var existingIds = snapshot.Photos
            .Select(p => p.Id)
            .ToHashSet(StringComparer.Ordinal);

        var missingLegacy = legacyPhotos
            .Where(p => !string.IsNullOrWhiteSpace(p.Url) &&
                        !existingUrls.Contains(p.Url.Trim()) &&
                        !existingIds.Contains(p.Id))
            .ToList();

        if (missingLegacy.Count == 0)
        {
            return snapshot;
        }

        var existingHasValidStandardCover = snapshot.Photos.Any(p => p.IsCover && !p.Is360);
        var nextOrder = snapshot.Photos.Max(p => p.DisplayOrder) + 1;
        var merged = new List<RoomPhoto>(snapshot.Photos.Count + missingLegacy.Count);

        foreach (var existing in snapshot.Photos)
        {
            // Legacy US03 rooms could have a 360° photo marked as cover; once standard legacy photos are merged,
            // only a Standard photo may serve as the effective cover.
            if (!existingHasValidStandardCover && existing.IsCover && existing.Is360)
            {
                merged.Add(RoomPhoto.Reconstitute(
                    existing.Id, existing.RoomId, existing.Url, existing.ThumbnailUrl,
                    existing.ObjectKey, existing.ThumbnailObjectKey, existing.ContentType,
                    existing.SizeBytes, existing.Width, existing.Height, existing.Is360,
                    isCover: false, existing.DisplayOrder, existing.Caption,
                    existing.UploadedByUserId, existing.UploadedAtUtc));
            }
            else
            {
                merged.Add(existing);
            }
        }

        var assignedCover = existingHasValidStandardCover;
        var mergedLegacyStart = merged.Count;
        foreach (var legacy in missingLegacy)
        {
            var isCover = !existingHasValidStandardCover && !legacy.Is360 && legacy.IsCover && !assignedCover;
            if (isCover)
            {
                assignedCover = true;
            }

            merged.Add(RoomPhoto.Reconstitute(
                legacy.Id, legacy.RoomId, legacy.Url, legacy.ThumbnailUrl,
                legacy.ObjectKey, legacy.ThumbnailObjectKey, legacy.ContentType,
                legacy.SizeBytes, legacy.Width, legacy.Height, legacy.Is360,
                isCover: isCover, displayOrder: nextOrder++, legacy.Caption,
                legacy.UploadedByUserId, legacy.UploadedAtUtc));
        }

        if (!assignedCover)
        {
            for (var i = mergedLegacyStart; i < merged.Count; i++)
            {
                if (!merged[i].Is360)
                {
                    var p = merged[i];
                    merged[i] = RoomPhoto.Reconstitute(
                        p.Id, p.RoomId, p.Url, p.ThumbnailUrl, p.ObjectKey, p.ThumbnailObjectKey,
                        p.ContentType, p.SizeBytes, p.Width, p.Height, p.Is360,
                        isCover: true, p.DisplayOrder, p.Caption, p.UploadedByUserId, p.UploadedAtUtc);
                    break;
                }
            }
        }

        return snapshot with { Photos = merged };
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

            if (room.ModerationStatus is ModerationStatus.Rejected or ModerationStatus.Removed)
            {
                return new GallerySyncOutcome(
                    Synced: false,
                    WasRejectedByModeration: blockIfRejectedForNonAdmin,
                    UpdatedRoom: room);
            }

            var snapshot = await ResolveEffectiveGallerySnapshotAsync(room, cancellationToken);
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

    public async Task<PendingGallerySyncResult?> CompletePendingGallerySyncAsync(
        Room room,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(room);

        var currentRoom = await _roomRepository.GetByIdAsync(room.Id, cancellationToken) ?? room;
        var pending = currentRoom.PendingGallerySync ?? room.PendingGallerySync;
        if (pending is null)
        {
            var latestSnapshot = await _photoRepository.GetGallerySnapshotAsync(room.Id, cancellationToken);
            return new PendingGallerySyncResult(latestSnapshot, currentRoom);
        }

        var syncKey = pending.SyncId.ToString("D");
        var currentSnapshot = await _photoRepository.GetGallerySnapshotAsync(room.Id, cancellationToken);
        var alreadyApplied = string.Equals(currentSnapshot.LastAppliedReplaceSyncId, syncKey, StringComparison.Ordinal);

        // Recompute minimum-standard guard from the live Room visibility state so a listing that was
        // unpublished or rejected while pending never gets locked to the published minimum of 3 standard photos.
        var effectiveMinStandard = currentRoom.IsDisplayable ? pending.MinStandardPhotosRequired : 0;

        GallerySnapshot committedSnapshot;
        if (alreadyApplied)
        {
            committedSnapshot = currentSnapshot;
            if (!currentRoom.IsDisplayable && pending.MinStandardPhotosRequired > 0)
            {
                await _photoRepository.ApplyPublicationGuardAsync(
                    room.Id,
                    minStandardPhotosRequired: 0,
                    legacySeedPhotos: null,
                    requestedCoverPhotoId: null,
                    cancellationToken: cancellationToken);
            }
        }
        else
        {
            try
            {
                committedSnapshot = await _photoRepository.ReplaceGallerySnapshotAsync(
                    room.Id,
                    pending.ToDomainPhotos(),
                    effectiveMinStandard,
                    expectedStateVersion: pending.ExpectedStateVersion,
                    reservationSyncId: pending.SyncId,
                    cancellationToken);
            }
            catch (ConcurrencyConflictException)
            {
                var afterConflict = await _photoRepository.GetGallerySnapshotAsync(room.Id, cancellationToken);
                if (string.Equals(afterConflict.LastAppliedReplaceSyncId, syncKey, StringComparison.Ordinal))
                {
                    committedSnapshot = afterConflict;
                    if (!currentRoom.IsDisplayable && pending.MinStandardPhotosRequired > 0)
                    {
                        await _photoRepository.ApplyPublicationGuardAsync(
                            room.Id,
                            minStandardPhotosRequired: 0,
                            legacySeedPhotos: null,
                            requestedCoverPhotoId: null,
                            cancellationToken: cancellationToken);
                    }
                }
                else
                {
                    // Another gallery operation (for example, an upload after an expired reservation TTL)
                    // advanced RoomPhotos before this snapshot applied. Reconcile Room back to the
                    // authoritative RoomPhotos state so they never diverge, then fail with 409 Conflict.
                    await ReconcileRoomAfterSupersededPendingSyncAsync(room.Id, pending.SyncId, afterConflict, cancellationToken);
                    throw;
                }
            }
        }

        Room? refreshedRoom = null;
        for (var attempt = 1; attempt <= MaxRoomUpdateRetries; attempt++)
        {
            var latest = await _roomRepository.GetByIdAsync(room.Id, cancellationToken);
            if (latest is null)
            {
                break;
            }

            if (latest.PendingGallerySync?.SyncId != pending.SyncId)
            {
                refreshedRoom = latest;
                break;
            }

            if (!latest.IsDisplayable && effectiveMinStandard > 0)
            {
                await _photoRepository.ApplyPublicationGuardAsync(
                    room.Id,
                    minStandardPhotosRequired: 0,
                    legacySeedPhotos: null,
                    requestedCoverPhotoId: null,
                    cancellationToken: cancellationToken);
                effectiveMinStandard = 0;
            }

            latest.PendingGallerySync = null;
            latest.GalleryStateVersion = Math.Max(latest.GalleryStateVersion, committedSnapshot.StateVersion);
            try
            {
                await _roomRepository.UpdateAsync(latest, locationUpdate: null, cancellationToken);
                refreshedRoom = latest;
                break;
            }
            catch (ConcurrencyConflictException) when (attempt < MaxRoomUpdateRetries)
            {
                // Reload latest Room document and retry clearing PendingGallerySync.
            }
        }

        return new PendingGallerySyncResult(committedSnapshot, refreshedRoom ?? currentRoom);
    }

    private async Task ReconcileRoomAfterSupersededPendingSyncAsync(
        string roomId,
        Guid supersededSyncId,
        GallerySnapshot authoritativeSnapshot,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxRoomUpdateRetries; attempt++)
        {
            var latest = await _roomRepository.GetByIdAsync(roomId, cancellationToken);
            if (latest is null || latest.PendingGallerySync?.SyncId != supersededSyncId)
            {
                return;
            }

            var snapshot = attempt == 1
                ? authoritativeSnapshot
                : await _photoRepository.GetGallerySnapshotAsync(roomId, cancellationToken);

            var standardPhotos = snapshot.Photos
                .Where(p => !p.Is360)
                .OrderBy(p => p.DisplayOrder)
                .ThenBy(p => p.UploadedAtUtc)
                .ToList();
            var coverPhoto = standardPhotos.FirstOrDefault(p => p.IsCover) ?? standardPhotos.FirstOrDefault();
            var thumbnailUrl = coverPhoto is null
                ? null
                : !string.IsNullOrWhiteSpace(coverPhoto.ThumbnailUrl)
                    ? coverPhoto.ThumbnailUrl
                    : coverPhoto.Url;

            latest.PendingGallerySync = null;
            if (latest.LastWriteOperationId == supersededSyncId)
            {
                latest.LastUpdateIdempotencyKey = null;
            }

            latest.TryApplyGalleryProjection(
                coverPhoto?.Id,
                thumbnailUrl,
                standardPhotos.Select(p => p.Url).ToList(),
                snapshot.StateVersion);

            try
            {
                await _roomRepository.UpdateAsync(latest, locationUpdate: null, cancellationToken);
                return;
            }
            catch (ConcurrencyConflictException) when (attempt < MaxRoomUpdateRetries)
            {
                // Reload latest Room and retry reconciliation.
            }
        }
    }
}
