namespace RoomToRentRadar.Application.UseCases.RoomListings;

using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.HouseRules;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

public sealed class UpdateListingUseCase : IUpdateListingUseCase
{
    private readonly IRoomRepository _roomRepository;
    private readonly IListingImageStorageService _imageStorage;
    private readonly IRoomListingVisibilityWriter _visibilityWriter;
    private readonly IRoomListingCacheInvalidator _cacheInvalidator;
    private readonly IAdministrativeDivisionCatalog _divisionCatalog;
    private readonly IRoomPhotoRepository? _photoRepository;
    private readonly IImageCompressionService? _compressionService;
    private readonly IRoomPhotoStorageService? _roomPhotoStorage;
    private readonly IListingGallerySyncService? _gallerySyncService;
    private readonly IHouseRulesRepository? _houseRulesRepository;
    private readonly TimeProvider _timeProvider;

    public UpdateListingUseCase(
        IRoomRepository roomRepository,
        IListingImageStorageService imageStorage,
        IRoomListingVisibilityWriter visibilityWriter,
        IRoomListingCacheInvalidator cacheInvalidator,
        IAdministrativeDivisionCatalog divisionCatalog,
        IRoomPhotoRepository? photoRepository = null,
        IImageCompressionService? compressionService = null,
        IRoomPhotoStorageService? roomPhotoStorage = null,
        IListingGallerySyncService? gallerySyncService = null,
        TimeProvider? timeProvider = null,
        IHouseRulesRepository? houseRulesRepository = null)
    {
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
        _imageStorage = imageStorage ?? throw new ArgumentNullException(nameof(imageStorage));
        _visibilityWriter = visibilityWriter ?? throw new ArgumentNullException(nameof(visibilityWriter));
        _cacheInvalidator = cacheInvalidator ?? throw new ArgumentNullException(nameof(cacheInvalidator));
        _divisionCatalog = divisionCatalog ?? throw new ArgumentNullException(nameof(divisionCatalog));
        _photoRepository = photoRepository;
        _compressionService = compressionService;
        _roomPhotoStorage = roomPhotoStorage;
        _gallerySyncService = gallerySyncService;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _houseRulesRepository = houseRulesRepository;
    }

    public async Task<ListingWriteResult> ExecuteAsync(Guid ownerId, string listingId, ListingWriteRequest request, CancellationToken cancellationToken = default)
    {
        if (ownerId == Guid.Empty) throw new RequestValidationException("ownerId", "A valid landlord identity is required.");
        if (string.IsNullOrWhiteSpace(listingId)) throw new NotFoundException("Listing was not found.");
        ArgumentNullException.ThrowIfNull(request);
        var existing = await _roomRepository.GetByIdAsync(listingId, cancellationToken);
        if (existing is null || existing.LandlordId != ownerId)
        {
            throw new NotFoundException("Listing was not found.");
        }

        existing.EnsureEditableByLandlord();

        var normalizedIdempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey)
            ? null
            : request.IdempotencyKey.Trim();

        // Idempotent replay of a prior PUT (for example, after a 503 gallery/projection sync failure
        // or a lost HTTP response after Room commit): finish pending sync and return the committed state
        // without re-uploading or duplicating photos.
        if (normalizedIdempotencyKey is not null &&
            string.Equals(existing.LastUpdateIdempotencyKey, normalizedIdempotencyKey, StringComparison.Ordinal))
        {
            var hadPendingGallery = existing.PendingGallerySync is not null;
            if (hadPendingGallery && _photoRepository is not null)
            {
                existing = await FlushPendingGallerySyncAsync(existing, cancellationToken);
            }

            await CompleteVisibilitySyncAsync(existing, existing.CampusId, existing.GetLocation(), forceSync: hadPendingGallery || existing.PendingSyncId.HasValue, cancellationToken);
            await SyncHouseRulesOrThrowAsync(existing, ownerId, _timeProvider.GetUtcNow(), cancellationToken);
            return await BuildWriteResultAsync(existing, cancellationToken);
        }

        if (existing.PendingGallerySync is not null && _photoRepository is not null)
        {
            existing = await FlushPendingGallerySyncAsync(existing, cancellationToken);
            if (existing.LandlordId != ownerId)
            {
                throw new NotFoundException("Listing was not found.");
            }

            existing.EnsureEditableByLandlord();
        }

        var locationUpdate = ListingRequestValidator.ValidateBaseAndPhotos(
            request!,
            requireNewPhotos: false,
            isCreate: false,
            options: null);

        GallerySnapshot? initialGallerySnapshot = null;
        IReadOnlyList<RoomPhoto> existingGallery;
        if (_gallerySyncService is not null)
        {
            initialGallerySnapshot = await _gallerySyncService.ResolveEffectiveGallerySnapshotAsync(existing, cancellationToken);
            existingGallery = initialGallerySnapshot.Photos;
        }
        else if (_photoRepository is not null)
        {
            initialGallerySnapshot = await _photoRepository.GetGallerySnapshotAsync(existing.Id, cancellationToken);
            existingGallery = initialGallerySnapshot.Photos.Count > 0
                ? initialGallerySnapshot.Photos
                : BuildFallbackGallery(existing);
        }
        else
        {
            existingGallery = BuildFallbackGallery(existing);
        }
        var existingStandard = existingGallery.Where(p => !p.Is360).ToList();
        var existing360 = existingGallery.Where(p => p.Is360).ToList();
        var existingByUrl = existingGallery
            .GroupBy(p => p.Url, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var existing360ByUrl = existing360
            .GroupBy(p => p.Url, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        List<RoomPhoto> retainedStandard;
        List<RoomPhoto> retained360;
        if (request.ImageUrlsToRetain is null)
        {
            retainedStandard = existingStandard.ToList();
            retained360 = existing360.ToList();
        }
        else
        {
            if (request.ImageUrlsToRetain.Any(url => string.IsNullOrWhiteSpace(url) || !existingByUrl.ContainsKey(url)))
            {
                throw new RequestValidationException("imageUrlsToRetain", "Only images already attached to this listing can be retained.");
            }

            var retainedDistinctUrls = request.ImageUrlsToRetain.Distinct(StringComparer.Ordinal).ToList();
            if (retainedDistinctUrls.Count == 0)
            {
                // Explicit replaceGallery = true clears both standard and 360° photos and replaces with new uploads.
                retainedStandard = [];
                retained360 = [];
            }
            else
            {
                retainedStandard = retainedDistinctUrls
                    .Select(url => existingByUrl[url])
                    .Where(p => !p.Is360)
                    .ToList();

                var explicitlyRetained360 = retainedDistinctUrls
                    .Select(url => existingByUrl[url])
                    .Where(p => p.Is360)
                    .ToList();

                // Legacy clients only know standard imageUrls; preserve existing 360° photos unless explicitly replaced.
                retained360 = explicitlyRetained360.Count > 0 || (request.PanoramaPhotos is { Count: > 0 })
                    ? explicitlyRetained360
                    : existing360.ToList();
            }
        }

        if (request.PanoramaUrlsToRetain is not null)
        {
            if (request.PanoramaUrlsToRetain.Any(url => string.IsNullOrWhiteSpace(url) || !existing360ByUrl.ContainsKey(url)))
            {
                throw new RequestValidationException("panoramaUrlsToRetain", "Only 360° images already attached to this listing can be retained.");
            }

            retained360 = request.PanoramaUrlsToRetain
                .Distinct(StringComparer.Ordinal)
                .Select(url => existing360ByUrl[url])
                .ToList();
        }

        var panoramaUploads = request.PanoramaPhotos ?? [];
        if (panoramaUploads.Count > 0 && (_compressionService is null || _roomPhotoStorage is null))
        {
            throw new RequestValidationException(
                "panoramaPhotos",
                "Panorama uploads require gallery photo compression and storage services.");
        }

        var finalStandardCount = retainedStandard.Count + request.Photos.Count;
        var final360Count = retained360.Count + panoramaUploads.Count;
        var finalTotalCount = finalStandardCount + final360Count;

        if (finalTotalCount > ListingPhotoLimits.MaxCount)
        {
            throw new RequestValidationException("photos", $"A listing cannot have more than {ListingPhotoLimits.MaxCount} photos.");
        }

        if (final360Count > ListingPhotoLimits.Max360Count)
        {
            throw new RequestValidationException("panoramaPhotos", $"A listing cannot have more than {ListingPhotoLimits.Max360Count} 360-degree photos.");
        }

        var isGalleryMutated = request.ImageUrlsToRetain is not null ||
            request.PanoramaUrlsToRetain is not null ||
            request.Photos.Count > 0 ||
            panoramaUploads.Count > 0 ||
            !string.IsNullOrWhiteSpace(request.CoverImageId) ||
            request.CoverPhotoIndex.HasValue;

        var requiresMinimumStandardPhotos = existing.IsDisplayable ||
            existingStandard.Count >= ListingPhotoLimits.MinStandardCountForPublish ||
            request.ImageUrlsToRetain is not null ||
            request.Photos.Count > 0;

        if (requiresMinimumStandardPhotos && finalStandardCount < ListingPhotoLimits.MinStandardCountForPublish)
        {
            throw new RequestValidationException("photos", "The listing must have at least three valid standard photos after the update.");
        }

        var normalizedCoverId = string.IsNullOrWhiteSpace(request.CoverImageId) ? null : request.CoverImageId.Trim();
        if (normalizedCoverId is not null)
        {
            var matchedRetained = retainedStandard.Concat(retained360)
                .FirstOrDefault(p => string.Equals(p.Id, normalizedCoverId, StringComparison.Ordinal));
            if (matchedRetained is null)
            {
                throw new RequestValidationException("coverImageId", "Selected cover image must belong to the retained photos of this listing.");
            }

            if (matchedRetained.Is360)
            {
                throw new RequestValidationException("coverImageId", "A 360-degree panorama photo cannot be selected as the cover image.");
            }
        }

        var updated = CopyRoom(existing);
        if (!string.IsNullOrWhiteSpace(request.CampusId))
        {
            updated.CampusId = request.CampusId.Trim();
        }
        else if (string.IsNullOrWhiteSpace(updated.CampusId))
        {
            updated.CampusId = ListingRequestValidator.DefaultCampusId;
        }

        updated.Title = request.Title!.Trim();
        updated.Price = request.MonthlyRentVnd;
        updated.Deposit = request.DepositVnd;
        updated.Area = request.AreaM2;
        updated.RoomType = request.RoomType!;
        updated.Description = request.Description?.Trim() ?? string.Empty;

        // Merge and validate all extended fields and address/coordinate rules before uploading photos.
        ListingFieldMerger.ApplyForUpdate(existing, updated, request, locationUpdate, _divisionCatalog);

        var nowOffset = _timeProvider.GetUtcNow();
        var storedStandardUrls = new List<string>();
        var storedPanoramaObjects = new List<(string ObjectKey, string ThumbnailObjectKey)>();
        var finalGallery = new List<RoomPhoto>();
        var photosAddedOrRemoved = false;
        Guid? galleryReplaceReservationId = null;
        var writeOperationId = Guid.NewGuid();
        var roomUpdateAttempted = false;
        var roomCommitted = false;

        try
        {
            var newStandardPhotos = new List<RoomPhoto>(request.Photos.Count);
            foreach (var photo in request.Photos)
            {
                await using var content = photo.OpenReadStream();
                var url = await _imageStorage.StoreAsync(ownerId, existing.Id, content, photo.FileName, photo.ContentType, photo.Length, cancellationToken);
                storedStandardUrls.Add(url);

                var isAzureManaged = _imageStorage.OwnsUrl(url);
                newStandardPhotos.Add(RoomPhoto.CreateLegacy(
                    roomId: existing.Id,
                    url: url,
                    displayOrder: 0,
                    isCover: false,
                    uploadedByUserId: ownerId,
                    uploadedAtUtc: nowOffset,
                    isAzureManaged: isAzureManaged));
            }

            var newPanoramaPhotos = new List<RoomPhoto>(panoramaUploads.Count);
            foreach (var pano in panoramaUploads)
            {
                var rawBytes = await ReadUploadBytesAsync(pano, cancellationToken);
                var processed = await _compressionService!.ProcessAsync(rawBytes, pano.ContentType, is360: true, cancellationToken);
                var photoId = $"photo-{Guid.NewGuid():N}";
                var stored = await _roomPhotoStorage!.UploadAsync(existing.Id, photoId, processed, cancellationToken);
                storedPanoramaObjects.Add((stored.ObjectKey, stored.ThumbnailObjectKey));

                newPanoramaPhotos.Add(RoomPhoto.Create(
                    id: photoId,
                    roomId: existing.Id,
                    url: stored.Url,
                    thumbnailUrl: stored.ThumbnailUrl,
                    objectKey: stored.ObjectKey,
                    thumbnailObjectKey: stored.ThumbnailObjectKey,
                    contentType: processed.ContentType,
                    sizeBytes: processed.CompressedBytes.LongLength,
                    width: processed.Width,
                    height: processed.Height,
                    is360: true,
                    isCover: false,
                    displayOrder: 0,
                    caption: null,
                    uploadedByUserId: ownerId,
                    uploadedAtUtc: nowOffset));
            }

            var combinedStandard = retainedStandard.Concat(newStandardPhotos).ToList();
            var combined360 = retained360.Concat(newPanoramaPhotos).ToList();
            var combinedAll = combinedStandard.Concat(combined360).ToList();

            string? targetCoverId = null;
            if (request.CoverPhotoIndex.HasValue)
            {
                targetCoverId = newStandardPhotos[request.CoverPhotoIndex.Value].Id;
            }
            else if (normalizedCoverId is not null)
            {
                targetCoverId = normalizedCoverId;
            }
            else
            {
                targetCoverId = combinedStandard.FirstOrDefault(p => p.IsCover)?.Id
                    ?? combinedStandard.FirstOrDefault()?.Id;
            }

            for (var i = 0; i < combinedAll.Count; i++)
            {
                var p = combinedAll[i];
                var isCover = !p.Is360 && targetCoverId is not null && string.Equals(p.Id, targetCoverId, StringComparison.Ordinal);
                finalGallery.Add(RoomPhoto.Reconstitute(
                    id: p.Id,
                    roomId: existing.Id,
                    url: p.Url,
                    thumbnailUrl: p.ThumbnailUrl,
                    objectKey: p.ObjectKey,
                    thumbnailObjectKey: p.ThumbnailObjectKey,
                    contentType: p.ContentType,
                    sizeBytes: p.SizeBytes,
                    width: p.Width,
                    height: p.Height,
                    is360: p.Is360,
                    isCover: isCover,
                    displayOrder: i,
                    caption: p.Caption,
                    uploadedByUserId: p.UploadedByUserId,
                    uploadedAtUtc: p.UploadedAtUtc));
            }

            var oldPhotoIds = existingGallery.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
            var newPhotoIds = finalGallery.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
            photosAddedOrRemoved = !oldPhotoIds.SetEquals(newPhotoIds);

            var finalStandard = finalGallery.Where(p => !p.Is360).ToList();
            var coverPhoto = finalStandard.FirstOrDefault(p => p.IsCover) ?? finalStandard.FirstOrDefault();
            var coverThumbnailUrl = coverPhoto is null
                ? null
                : !string.IsNullOrWhiteSpace(coverPhoto.ThumbnailUrl)
                    ? coverPhoto.ThumbnailUrl
                    : coverPhoto.Url;

            var verifiedContentChanged = HasVerifiedContentChanged(existing, updated, locationUpdate, photosAddedOrRemoved);
            if (existing.ModerationStatus == ModerationStatus.Rejected)
            {
                // Resubmitting an admin-rejected listing returns it to the hidden Pending
                // admin moderation queue while keeping direct publishing blocked until an admin approves it.
                updated.ResetModerationForResubmission(nowOffset);
            }
            else if (verifiedContentChanged)
            {
                updated.InvalidateVerificationForContentChange(nowOffset);
            }
            else
            {
                updated.LastUpdatedDate = nowOffset.UtcDateTime;
            }

            var expectedGalleryVersion = initialGallerySnapshot?.StateVersion ?? existing.GalleryStateVersion;
            updated.TryApplyGalleryProjection(
                coverPhoto?.Id,
                coverThumbnailUrl,
                finalStandard.Select(p => p.Url).ToList(),
                isGalleryMutated && _photoRepository is null ? existing.GalleryStateVersion + 1 : expectedGalleryVersion);
            updated.LastUpdateIdempotencyKey = normalizedIdempotencyKey;
            updated.LastWriteOperationId = writeOperationId;

            // Phase 1: Reserve gallery replace on gallery-state without modifying or deleting any photo
            // document. This blocks concurrent Gallery API uploads from interleaving and fails fast with 409
            // if a concurrent upload already committed, while preserving all existing photos and ClientUploadIds
            // intact if Room.UpdateAsync fails.
            if (isGalleryMutated && _photoRepository is not null)
            {
                await _photoRepository.ReserveGalleryReplaceAsync(
                    updated.Id,
                    expectedGalleryVersion,
                    writeOperationId,
                    cancellationToken);
                galleryReplaceReservationId = writeOperationId;
                updated.PendingGallerySync = PendingGallerySyncState.FromPhotos(
                    writeOperationId,
                    expectedStateVersion: expectedGalleryVersion,
                    minStandardPhotosRequired: updated.IsDisplayable ? RoomPhoto.MinStandardPhotosForPublish : 0,
                    finalGallery);
            }

            // Phase 2: Authoritative commit point in Room (including PendingGallerySync).
            roomUpdateAttempted = true;
            await _roomRepository.UpdateAsync(updated, locationUpdate, cancellationToken);
            roomCommitted = true;
        }
        catch
        {
            if (!roomCommitted)
            {
                var confirmedNotCommitted = await VerifyUpdateNotCommittedBeforeCleanupAsync(
                    existing.Id,
                    roomUpdateAttempted,
                    writeOperationId,
                    galleryReplaceReservationId,
                    storedStandardUrls,
                    storedPanoramaObjects);

                if (confirmedNotCommitted)
                {
                    if (galleryReplaceReservationId.HasValue && _photoRepository is not null)
                    {
                        await ReleaseGalleryReservationBestEffortAsync(existing.Id, galleryReplaceReservationId.Value);
                    }

                    await ListingImageCleanup.DeleteBestEffortAsync(_imageStorage, storedStandardUrls, cancellationToken);
                    await DeletePanoramaObjectsBestEffortAsync(storedPanoramaObjects);
                }
            }

            throw;
        }

        // Phase 3: Apply the committed PendingGallerySync to RoomPhotos outside the blob-cleanup catch
        // so uploaded files referenced by Room are NEVER deleted on transient gallery failures.
        if (updated.PendingGallerySync is not null && _photoRepository is not null)
        {
            updated = await FlushPendingGallerySyncAsync(updated, cancellationToken);
        }

        // Synchronize public projection and campus caches according to updated visibility state.
        var effectiveLocation = locationUpdate ?? updated.GetLocation() ?? existing.GetLocation();
        await CompleteVisibilitySyncAsync(updated, existing.CampusId, effectiveLocation, forceSync: true, cancellationToken);

        // Delete removed blobs only AFTER authoritative Room and Gallery commits have succeeded.
        var retainedIds = finalGallery.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var removedPhotos = existingGallery.Where(p => !retainedIds.Contains(p.Id)).ToList();
        await CleanupRemovedPhotosBestEffortAsync(removedPhotos);

        await SyncHouseRulesOrThrowAsync(updated, ownerId, nowOffset, cancellationToken);

        var finalCover = finalGallery.FirstOrDefault(p => p.IsCover && !p.Is360) ?? finalGallery.FirstOrDefault(p => !p.Is360);
        return new ListingWriteResult(
            ListingId: updated.Id,
            Status: updated.Status.ToString(),
            ImageUrls: updated.ImageUrls.ToList(),
            Location: effectiveLocation,
            IsPublished: updated.IsPublished,
            IsVerified: updated.IsVerified,
            IsPubliclyVisible: updated.IsDisplayable,
            CoverImageId: finalCover?.Id,
            CoverImageUrl: finalCover?.Url,
            Images: ListingDetailDtoMapper.ToImageDtos(finalGallery));
    }

    private async Task SyncHouseRulesOrThrowAsync(
        Room room,
        Guid ownerId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken)
    {
        try
        {
            await HouseRulesListingSyncHelper.SyncFromListingAsync(
                _houseRulesRepository,
                room,
                ownerId,
                "Updated via listing",
                utcNow,
                cancellationToken,
                _roomRepository);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ListingPublicationSyncException(
                room.Id,
                "Listing was updated, but house rules synchronization could not be confirmed. Retry safely.",
                ex);
        }
    }

    internal static bool HasVerifiedContentChanged(
        Room before,
        Room after,
        GeoLocation? locationUpdate,
        bool photosAddedOrRemoved)
    {
        if (photosAddedOrRemoved) return true;
        if (!string.Equals(before.Title, after.Title, StringComparison.Ordinal)) return true;
        if (!string.Equals(before.Description, after.Description, StringComparison.Ordinal)) return true;
        if (before.Price != after.Price) return true;
        if (before.Deposit != after.Deposit) return true;
        if (!before.Area.Equals(after.Area)) return true;
        if (!string.Equals(before.RoomType, after.RoomType, StringComparison.Ordinal)) return true;
        if (!string.Equals(before.CampusId, after.CampusId, StringComparison.Ordinal)) return true;
        if (!string.Equals(before.Address, after.Address, StringComparison.Ordinal)) return true;
        if (!Equals(before.AdministrativeAddress, after.AdministrativeAddress)) return true;
        if (locationUpdate is { } nextLocation && !Equals(before.GetLocation(), nextLocation)) return true;
        if (before.MaxOccupants != after.MaxOccupants) return true;
        if (!AreRentalFeesEqual(before.RentalFees, after.RentalFees)) return true;
        if (!Equals(before.ContactInformation, after.ContactInformation)) return true;
        if (!Equals(before.Facilities, after.Facilities)) return true;
        if (!Equals(before.RentalRules, after.RentalRules)) return true;

        var beforeAmenities = (before.Amenities ?? []).OrderBy(a => a, StringComparer.Ordinal);
        var afterAmenities = (after.Amenities ?? []).OrderBy(a => a, StringComparer.Ordinal);
        if (!beforeAmenities.SequenceEqual(afterAmenities, StringComparer.Ordinal)) return true;

        // Intentionally excludes AvailableRoomCount, AvailableFrom, cover-only changes,
        // photo reorder-only changes, and exact no-op edits from clearing verification.
        return false;
    }

    private static bool AreRentalFeesEqual(RentalFees? left, RentalFees? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left is null || right is null) return false;
        return Equals(left.ElectricityFee, right.ElectricityFee) &&
               Equals(left.WaterFee, right.WaterFee) &&
               Equals(left.GarbageFee, right.GarbageFee) &&
               Equals(left.InternetFee, right.InternetFee) &&
               Equals(left.ParkingFee, right.ParkingFee) &&
               left.OtherFees.SequenceEqual(right.OtherFees);
    }

    private IReadOnlyList<RoomPhoto> BuildFallbackGallery(Room room)
    {
        var urls = (room.ImageUrls ?? [])
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Select(u => u.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var ownerId = room.LandlordId ?? Guid.Empty;
        var uploadedAt = room.CreatedAt != default
            ? new DateTimeOffset(DateTime.SpecifyKind(room.CreatedAt, DateTimeKind.Utc))
            : _timeProvider.GetUtcNow();

        var coverIndex = !string.IsNullOrWhiteSpace(room.ThumbnailUrl)
            ? urls.FindIndex(u => string.Equals(u, room.ThumbnailUrl.Trim(), StringComparison.Ordinal))
            : 0;
        if (coverIndex < 0) coverIndex = 0;

        var photos = new List<RoomPhoto>(urls.Count);
        for (var i = 0; i < urls.Count; i++)
        {
            var url = urls[i];
            photos.Add(RoomPhoto.CreateLegacy(
                roomId: room.Id,
                url: url,
                displayOrder: i,
                isCover: i == coverIndex,
                uploadedByUserId: ownerId,
                uploadedAtUtc: uploadedAt,
                isAzureManaged: _imageStorage.OwnsUrl(url) || _gallerySyncService is null));
        }

        return photos;
    }

    private async Task CleanupRemovedPhotosBestEffortAsync(IReadOnlyList<RoomPhoto> removedPhotos)
    {
        foreach (var photo in removedPhotos)
        {
            if (photo.IsLegacyExternalPhoto)
            {
                continue;
            }

            if (photo.IsLegacyAzurePhoto)
            {
                try { await _imageStorage.DeleteAsync(photo.Url, CancellationToken.None); }
                catch { /* Best-effort cleanup only. */ }
            }
            else if (_roomPhotoStorage is not null)
            {
                try { await _roomPhotoStorage.DeleteAsync(photo.ObjectKey, photo.ThumbnailObjectKey, CancellationToken.None); }
                catch { /* Best-effort cleanup only. */ }
            }
        }
    }

    private static async Task<byte[]> ReadUploadBytesAsync(ListingImageUpload upload, CancellationToken cancellationToken)
    {
        if (upload.Length <= 0)
        {
            throw new RequestValidationException("panoramaPhotos", "Panorama image files must not be empty.");
        }

        if (upload.Length > ListingPhotoLimits.MaxBytesPerPhoto)
        {
            throw new RequestValidationException("panoramaPhotos", "Each panorama image must be at most 10 MiB.");
        }

        await using var stream = upload.OpenReadStream();
        await using var ms = new MemoryStream((int)upload.Length);
        await stream.CopyToAsync(ms, cancellationToken);
        return ms.ToArray();
    }

    private async Task<Room> FlushPendingGallerySyncAsync(Room room, CancellationToken cancellationToken)
    {
        if (room.PendingGallerySync is null || _photoRepository is null)
        {
            return room;
        }

        try
        {
            if (_gallerySyncService is not null)
            {
                var syncResult = await _gallerySyncService.CompletePendingGallerySyncAsync(room, cancellationToken);
                return syncResult?.LatestRoom ?? room;
            }

            var latest = await _roomRepository.GetByIdAsync(room.Id, cancellationToken) ?? room;
            var pending = latest.PendingGallerySync ?? room.PendingGallerySync;
            if (pending is null)
            {
                return latest;
            }

            var effectiveMinStandard = latest.IsDisplayable ? pending.MinStandardPhotosRequired : 0;
            var committed = await _photoRepository.ReplaceGallerySnapshotAsync(
                latest.Id,
                pending.ToDomainPhotos(),
                effectiveMinStandard,
                expectedStateVersion: pending.ExpectedStateVersion,
                reservationSyncId: pending.SyncId,
                cancellationToken);
            latest.PendingGallerySync = null;
            latest.GalleryStateVersion = Math.Max(latest.GalleryStateVersion, committed.StateVersion);
            await _roomRepository.UpdateAsync(latest, locationUpdate: null, cancellationToken);
            return latest;
        }
        catch (ConcurrencyConflictException)
        {
            throw;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ListingPublicationSyncException(
                room.Id,
                "Listing changes were saved, but gallery metadata synchronization could not be confirmed. Retry safely without re-uploading photos.",
                ex);
        }
    }

    private async Task CompleteVisibilitySyncAsync(
        Room updated,
        string? previousCampusId,
        GeoLocation? effectiveLocation,
        bool forceSync,
        CancellationToken cancellationToken)
    {
        if (!forceSync && !updated.PendingSyncId.HasValue)
        {
            return;
        }

        if (updated.IsDisplayable)
        {
            try
            {
                var campusesToInvalidate = new HashSet<string>(StringComparer.Ordinal);
                if (!string.IsNullOrWhiteSpace(previousCampusId))
                {
                    campusesToInvalidate.Add(previousCampusId.Trim());
                }

                if (!string.IsNullOrWhiteSpace(updated.CampusId))
                {
                    campusesToInvalidate.Add(updated.CampusId.Trim());
                }

                if (effectiveLocation is not null)
                {
                    var campuses = await _visibilityWriter.PublishAsync(updated, updated.PendingSyncId, cancellationToken);
                    campusesToInvalidate.UnionWith(campuses);
                }

                foreach (var campusId in campusesToInvalidate)
                {
                    await _cacheInvalidator.InvalidateCampusAsync(campusId, cancellationToken);
                }

                if (effectiveLocation is not null)
                {
                    await _visibilityWriter.CompletePublicationSyncAsync(updated.Id, updated.PendingSyncId, cancellationToken);
                }
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                throw new ListingPublicationSyncException(
                    updated.Id,
                    "Listing changes were saved, but Explore, Search, and Map synchronization could not be confirmed. Retry safely.",
                    ex);
            }
        }
        else
        {
            var campusIds = await _visibilityWriter.HideAsync(updated.Id, CancellationToken.None);
            var campusesToInvalidate = new HashSet<string>(campusIds, StringComparer.Ordinal);
            if (!string.IsNullOrWhiteSpace(previousCampusId))
            {
                campusesToInvalidate.Add(previousCampusId.Trim());
            }

            foreach (var campusId in campusesToInvalidate)
            {
                await _cacheInvalidator.InvalidateCampusAsync(campusId, CancellationToken.None);
            }

            await _visibilityWriter.CompleteVisibilitySyncAsync(updated.Id, updated.PendingSyncId, CancellationToken.None);
        }
    }

    private async Task<ListingWriteResult> BuildWriteResultAsync(Room room, CancellationToken cancellationToken)
    {
        IReadOnlyList<RoomPhoto> gallery;
        if (_gallerySyncService is not null)
        {
            gallery = await _gallerySyncService.ResolveEffectiveGalleryAsync(room, cancellationToken);
        }
        else if (_photoRepository is not null)
        {
            var snapshot = await _photoRepository.GetGallerySnapshotAsync(room.Id, cancellationToken);
            gallery = snapshot.Photos.Count > 0 ? snapshot.Photos : BuildFallbackGallery(room);
        }
        else
        {
            gallery = BuildFallbackGallery(room);
        }

        var cover = gallery.FirstOrDefault(p => p.IsCover && !p.Is360) ?? gallery.FirstOrDefault(p => !p.Is360);
        return new ListingWriteResult(
            ListingId: room.Id,
            Status: room.Status.ToString(),
            ImageUrls: room.ImageUrls.ToList(),
            Location: room.GetLocation(),
            IsPublished: room.IsPublished,
            IsVerified: room.IsVerified,
            IsPubliclyVisible: room.IsDisplayable,
            CoverImageId: cover?.Id,
            CoverImageUrl: cover?.Url,
            Images: ListingDetailDtoMapper.ToImageDtos(gallery));
    }

    private async Task<bool> VerifyUpdateNotCommittedBeforeCleanupAsync(
        string roomId,
        bool roomUpdateAttempted,
        Guid writeOperationId,
        Guid? reservationSyncId,
        IReadOnlyList<string> storedStandardUrls,
        IReadOnlyList<(string ObjectKey, string ThumbnailObjectKey)> storedPanoramaObjects)
    {
        if (!roomUpdateAttempted)
        {
            return true;
        }

        try
        {
            var current = await _roomRepository.GetByIdAsync(roomId, CancellationToken.None);
            if (current is null)
            {
                return true;
            }

            if (current.LastWriteOperationId == writeOperationId)
            {
                return false;
            }

            if (reservationSyncId.HasValue && current.PendingGallerySync?.SyncId == reservationSyncId.Value)
            {
                return false;
            }

            if (ReferencesAnyUploadedBlob(current, storedStandardUrls, storedPanoramaObjects))
            {
                return false;
            }

            if (_photoRepository is not null && (reservationSyncId.HasValue || storedPanoramaObjects.Count > 0))
            {
                var snapshot = await _photoRepository.GetGallerySnapshotAsync(roomId, CancellationToken.None);
                if (reservationSyncId.HasValue &&
                    string.Equals(snapshot.LastAppliedReplaceSyncId, reservationSyncId.Value.ToString("D"), StringComparison.Ordinal))
                {
                    return false;
                }

                if (storedPanoramaObjects.Count > 0)
                {
                    var objectKeys = storedPanoramaObjects.Select(o => o.ObjectKey).ToHashSet(StringComparer.Ordinal);
                    if (snapshot.Photos.Any(p => !string.IsNullOrWhiteSpace(p.ObjectKey) && objectKeys.Contains(p.ObjectKey)))
                    {
                        return false;
                    }
                }
            }

            return true;
        }
        catch
        {
            // Commit outcome is ambiguous (e.g., timeout on both write and verification read):
            // preserve uploaded blobs and reservation so a committed Room document is never left with broken URLs.
            return false;
        }
    }

    private static bool ReferencesAnyUploadedBlob(
        Room room,
        IReadOnlyList<string> storedStandardUrls,
        IReadOnlyList<(string ObjectKey, string ThumbnailObjectKey)> storedPanoramaObjects)
    {
        if (storedStandardUrls.Count > 0)
        {
            var roomUrls = new HashSet<string>(room.ImageUrls ?? [], StringComparer.Ordinal);
            if (!string.IsNullOrWhiteSpace(room.ThumbnailUrl))
            {
                roomUrls.Add(room.ThumbnailUrl);
            }

            if (storedStandardUrls.Any(roomUrls.Contains))
            {
                return true;
            }
        }

        if (room.PendingGallerySync is { Photos.Count: > 0 } pending)
        {
            var pendingUrls = pending.Photos.Select(p => p.Url).ToHashSet(StringComparer.Ordinal);
            var pendingKeys = pending.Photos.Select(p => p.ObjectKey).ToHashSet(StringComparer.Ordinal);
            if (storedStandardUrls.Any(pendingUrls.Contains) ||
                storedPanoramaObjects.Any(o => pendingKeys.Contains(o.ObjectKey)))
            {
                return true;
            }
        }

        return false;
    }

    private async Task ReleaseGalleryReservationBestEffortAsync(string roomId, Guid reservationSyncId)
    {
        if (_photoRepository is null)
        {
            return;
        }

        try
        {
            await _photoRepository.ReleaseGalleryReplaceReservationAsync(roomId, reservationSyncId, CancellationToken.None);
        }
        catch
        {
            // Reservation TTL guarantees eventual expiry even if release encounters a transient error.
        }
    }

    private async Task DeletePanoramaObjectsBestEffortAsync(IReadOnlyList<(string ObjectKey, string ThumbnailObjectKey)> objects)
    {
        if (_roomPhotoStorage is null)
        {
            return;
        }

        foreach (var (objectKey, thumbKey) in objects)
        {
            try { await _roomPhotoStorage.DeleteAsync(objectKey, thumbKey, CancellationToken.None); }
            catch { /* Best-effort cleanup only. */ }
        }
    }

    private static Room CopyRoom(Room room) => new()
    {
        Id = room.Id,
        CampusId = room.CampusId,
        LandlordId = room.LandlordId,
        Title = room.Title,
        Description = room.Description,
        Price = room.Price,
        Area = room.Area,
        Address = room.Address,
        ThumbnailUrl = room.ThumbnailUrl,
        CoverImageId = room.CoverImageId,
        ImageUrls = room.ImageUrls?.ToList() ?? [],
        IsVerified = room.IsVerified,
        IsPublished = room.IsPublished,
        RequiresAdminApproval = room.RequiresAdminApproval,
        GalleryStateVersion = room.GalleryStateVersion,
        Status = room.Status,
        ModerationStatus = room.ModerationStatus,
        ModeratedBy = room.ModeratedBy,
        ModeratedAt = room.ModeratedAt,
        RejectionReason = room.RejectionReason,
        RemovalReason = room.RemovalReason,
        RemovedByAdminId = room.RemovedByAdminId,
        RemovedAtUtc = room.RemovedAtUtc,
        Deposit = room.Deposit,
        RoomType = room.RoomType,
        ConcurrencyToken = room.ConcurrencyToken,
        PendingSyncId = room.PendingSyncId,
        PendingGallerySync = room.PendingGallerySync?.DeepCopy(),
        LastUpdateIdempotencyKey = room.LastUpdateIdempotencyKey,
        LastWriteOperationId = room.LastWriteOperationId,
        Bedrooms = room.Bedrooms,
        Bathrooms = room.Bathrooms,
        Amenities = room.Amenities?.ToList() ?? [],
        HouseRules = room.HouseRules?.ToList() ?? [],
        LandlordPhone = room.LandlordPhone,
        LastUpdatedDate = room.LastUpdatedDate,
        Latitude = room.Latitude,
        Longitude = room.Longitude,
        AvailableRoomCount = room.AvailableRoomCount,
        MaxOccupants = room.MaxOccupants,
        AvailableFrom = room.AvailableFrom,
        RentalFees = room.RentalFees,
        AdministrativeAddress = room.AdministrativeAddress,
        ContactInformation = room.ContactInformation,
        Facilities = room.Facilities,
        RentalRules = room.RentalRules,
        CreatedAt = room.CreatedAt
    };
}
