namespace RoomToRentRadar.Application.UseCases.RoomListings;

using System.Security.Cryptography;
using System.Text;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Options;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.HouseRules;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

public sealed class CreateListingUseCase : ICreateListingUseCase
{
    private readonly IRoomRepository _roomRepository;
    private readonly IListingImageStorageService _imageStorage;
    private readonly IAdministrativeDivisionCatalog _divisionCatalog;
    private readonly ListingValidationOptions _validationOptions;
    private readonly IRoomPhotoRepository? _photoRepository;
    private readonly IImageCompressionService? _compressionService;
    private readonly IRoomPhotoStorageService? _roomPhotoStorage;
    private readonly IRoomListingVisibilityWriter? _visibilityWriter;
    private readonly IRoomListingCacheInvalidator? _cacheInvalidator;
    private readonly IListingGallerySyncService? _gallerySyncService;
    private readonly IHouseRulesRepository? _houseRulesRepository;
    private readonly TimeProvider _timeProvider;

    public CreateListingUseCase(
        IRoomRepository roomRepository,
        IListingImageStorageService imageStorage,
        IAdministrativeDivisionCatalog divisionCatalog,
        ListingValidationOptions? validationOptions = null,
        IRoomPhotoRepository? photoRepository = null,
        IImageCompressionService? compressionService = null,
        IRoomPhotoStorageService? roomPhotoStorage = null,
        IRoomListingVisibilityWriter? visibilityWriter = null,
        IRoomListingCacheInvalidator? cacheInvalidator = null,
        IListingGallerySyncService? gallerySyncService = null,
        TimeProvider? timeProvider = null,
        IHouseRulesRepository? houseRulesRepository = null)
    {
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
        _imageStorage = imageStorage ?? throw new ArgumentNullException(nameof(imageStorage));
        _divisionCatalog = divisionCatalog ?? throw new ArgumentNullException(nameof(divisionCatalog));
        _validationOptions = validationOptions ?? new ListingValidationOptions();
        _photoRepository = photoRepository;
        _compressionService = compressionService;
        _roomPhotoStorage = roomPhotoStorage;
        _visibilityWriter = visibilityWriter;
        _cacheInvalidator = cacheInvalidator;
        _gallerySyncService = gallerySyncService;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _houseRulesRepository = houseRulesRepository;
    }

    public async Task<ListingWriteResult> ExecuteAsync(Guid ownerId, ListingWriteRequest request, CancellationToken cancellationToken = default)
    {
        if (ownerId == Guid.Empty) throw new RequestValidationException("ownerId", "A valid landlord identity is required.");

        var normalizedIdempotencyKey = string.IsNullOrWhiteSpace(request?.IdempotencyKey)
            ? null
            : request.IdempotencyKey.Trim();
        var id = normalizedIdempotencyKey is not null
            ? CreateDeterministicListingId(ownerId, normalizedIdempotencyKey)
            : Guid.NewGuid().ToString("N");

        if (normalizedIdempotencyKey is not null)
        {
            var existing = await _roomRepository.GetByIdAsync(id, cancellationToken);
            if (existing is not null)
            {
                if (existing.LandlordId != ownerId)
                {
                    throw new ConcurrencyConflictException("An idempotency key conflict occurred. Use a fresh key and retry.");
                }

                existing = await CompletePendingGalleryAndPublicationSyncAsync(existing, isInitialCreate: false, cancellationToken);
                await SyncHouseRulesOrThrowAsync(existing, ownerId, _timeProvider.GetUtcNow(), cancellationToken);
                return await BuildWriteResultAsync(existing, cancellationToken);
            }
        }

        // PublishImmediately == false creates an unpublished draft ready for per-photo Gallery API upload + Publish API.
        // PublishImmediately == true or omitted publishes immediately and requires valid coordinates and >= 3 standard photos.
        var shouldPublish = request!.PublishImmediately != false;
        var requireCoordinates = shouldPublish;

        var location = ListingRequestValidator.ValidateBaseAndPhotos(
            request,
            requireNewPhotos: shouldPublish,
            isCreate: true,
            _validationOptions,
            requireCoordinates: requireCoordinates);

        var nowOffset = _timeProvider.GetUtcNow();
        var now = nowOffset.UtcDateTime;
        var campusId = string.IsNullOrWhiteSpace(request.CampusId)
            ? ListingRequestValidator.DefaultCampusId
            : request.CampusId.Trim();

        var room = new Room
        {
            Id = id,
            CampusId = campusId,
            LandlordId = ownerId,
            Title = request.Title!.Trim(),
            Price = request.MonthlyRentVnd,
            Deposit = request.DepositVnd,
            Area = request.AreaM2,
            RoomType = request.RoomType!,
            Description = request.Description?.Trim() ?? string.Empty,
            IsVerified = false,
            IsPublished = false,
            Status = RoomToRentRadar.Domain.Entities.RoomStatus.Pending,
            ModerationStatus = ModerationStatus.Unpublished,
            CreatedAt = now,
            LastUpdatedDate = now
        };

        // Validate and apply all extended fields before uploading photos.
        ListingFieldMerger.ApplyForCreate(room, request, location, _divisionCatalog, _validationOptions);

        var panoramaUploads = request.PanoramaPhotos ?? [];
        if (panoramaUploads.Count > 0 && (_compressionService is null || _roomPhotoStorage is null))
        {
            throw new RequestValidationException(
                "panoramaPhotos",
                "Panorama uploads require gallery photo compression and storage services.");
        }

        var storedStandardUrls = new List<string>();
        var storedPanoramaObjects = new List<(string ObjectKey, string ThumbnailObjectKey)>();
        var galleryPhotos = new List<RoomPhoto>();
        var createOperationId = Guid.NewGuid();
        var roomCreateAttempted = false;

        try
        {
            var coverIndex = request.CoverPhotoIndex ?? 0;
            for (var i = 0; i < request.Photos.Count; i++)
            {
                var photo = request.Photos[i];
                await using var content = photo.OpenReadStream();
                var url = await _imageStorage.StoreAsync(ownerId, id, content, photo.FileName, photo.ContentType, photo.Length, cancellationToken);
                storedStandardUrls.Add(url);

                var isAzureManaged = _imageStorage.OwnsUrl(url);
                galleryPhotos.Add(RoomPhoto.CreateLegacy(
                    roomId: id,
                    url: url,
                    displayOrder: i,
                    isCover: i == coverIndex,
                    uploadedByUserId: ownerId,
                    uploadedAtUtc: nowOffset,
                    isAzureManaged: isAzureManaged));
            }

            for (var i = 0; i < panoramaUploads.Count; i++)
            {
                var pano = panoramaUploads[i];
                var rawBytes = await ReadUploadBytesAsync(pano, cancellationToken);
                var processed = await _compressionService!.ProcessAsync(rawBytes, pano.ContentType, is360: true, cancellationToken);
                var photoId = $"photo-{Guid.NewGuid():N}";
                var stored = await _roomPhotoStorage!.UploadAsync(id, photoId, processed, cancellationToken);
                storedPanoramaObjects.Add((stored.ObjectKey, stored.ThumbnailObjectKey));

                galleryPhotos.Add(RoomPhoto.Create(
                    id: photoId,
                    roomId: id,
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
                    displayOrder: request.Photos.Count + i,
                    caption: null,
                    uploadedByUserId: ownerId,
                    uploadedAtUtc: nowOffset));
            }

            var standardPhotos = galleryPhotos.Where(p => !p.Is360).ToList();
            var coverPhoto = standardPhotos.FirstOrDefault(p => p.IsCover) ?? standardPhotos.FirstOrDefault();
            var coverThumbnailUrl = coverPhoto is null
                ? null
                : !string.IsNullOrWhiteSpace(coverPhoto.ThumbnailUrl)
                    ? coverPhoto.ThumbnailUrl
                    : coverPhoto.Url;

            room.TryApplyGalleryProjection(
                coverPhoto?.Id,
                coverThumbnailUrl,
                standardPhotos.Select(p => p.Url).ToList(),
                0);
            room.LastWriteOperationId = createOperationId;

            if (_photoRepository is not null && galleryPhotos.Count > 0)
            {
                room.PendingGallerySync = PendingGallerySyncState.FromPhotos(
                    createOperationId,
                    expectedStateVersion: 0,
                    minStandardPhotosRequired: shouldPublish ? RoomPhoto.MinStandardPhotosForPublish : 0,
                    galleryPhotos);
            }

            if (shouldPublish)
            {
                room.PublishDirectly(nowOffset);
            }

            // Claim exclusive ownership of the deterministic listing ID via conditional Room creation
            // BEFORE writing to RoomPhotos so a concurrent request with the same Idempotency-Key can never
            // overwrite or delete the winning listing's gallery, and PendingGallerySync preserves all photos
            // (including 360° panoramas) for idempotent retry if gallery persistence fails transiently.
            roomCreateAttempted = true;
            await _roomRepository.CreateAsync(room, cancellationToken);
        }
        catch (Exception ex)
        {
            var (canDeleteUploadedBlobs, verifiedExisting) = await VerifyCreateNotCommittedBeforeCleanupAsync(
                id,
                roomCreateAttempted,
                createOperationId,
                storedStandardUrls,
                storedPanoramaObjects);

            if (canDeleteUploadedBlobs)
            {
                await ListingImageCleanup.DeleteBestEffortAsync(_imageStorage, storedStandardUrls, cancellationToken);
                await DeletePanoramaObjectsBestEffortAsync(storedPanoramaObjects);
            }

            if (normalizedIdempotencyKey is not null &&
                ex is ConcurrencyConflictException or InvalidOperationException &&
                verifiedExisting is not null &&
                verifiedExisting.LastWriteOperationId != createOperationId)
            {
                if (verifiedExisting.LandlordId != ownerId)
                {
                    throw new ConcurrencyConflictException("An idempotency key conflict occurred. Use a fresh key and retry.", ex);
                }

                if (verifiedExisting.PendingGallerySync is null)
                {
                    verifiedExisting = await CompletePendingGalleryAndPublicationSyncAsync(verifiedExisting, isInitialCreate: false, cancellationToken);
                    await SyncHouseRulesOrThrowAsync(verifiedExisting, ownerId, _timeProvider.GetUtcNow(), cancellationToken);
                    return await BuildWriteResultAsync(verifiedExisting, cancellationToken);
                }

                throw new ConcurrencyConflictException(
                    "A listing creation with this Idempotency-Key is already in progress. Please retry shortly.",
                    ex);
            }

            throw;
        }

        // Room now durably owns all uploaded image references (standard + 360° in PendingGallerySync);
        // never delete them if gallery or projection sync fails transiently.
        room = await CompletePendingGalleryAndPublicationSyncAsync(room, isInitialCreate: true, cancellationToken);

        await SyncHouseRulesOrThrowAsync(room, ownerId, nowOffset, cancellationToken);

        var cover = galleryPhotos.FirstOrDefault(p => p.IsCover && !p.Is360) ?? galleryPhotos.FirstOrDefault(p => !p.Is360);
        return new ListingWriteResult(
            ListingId: id,
            Status: room.Status.ToString(),
            ImageUrls: room.ImageUrls.ToList(),
            Location: location,
            IsPublished: room.IsPublished,
            IsVerified: room.IsVerified,
            IsPubliclyVisible: room.IsDisplayable,
            CoverImageId: cover?.Id,
            CoverImageUrl: cover?.Url,
            Images: ListingDetailDtoMapper.ToImageDtos(galleryPhotos));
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
                "Initial house rules",
                utcNow,
                cancellationToken,
                _roomRepository);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ListingPublicationSyncException(
                room.Id,
                "Listing was created, but house rules synchronization could not be confirmed. Retry safely without re-uploading photos.",
                ex);
        }
    }

    private async Task<(bool CanDeleteBlobs, Room? ExistingRoom)> VerifyCreateNotCommittedBeforeCleanupAsync(
        string roomId,
        bool roomCreateAttempted,
        Guid createOperationId,
        IReadOnlyList<string> storedStandardUrls,
        IReadOnlyList<(string ObjectKey, string ThumbnailObjectKey)> storedPanoramaObjects)
    {
        if (!roomCreateAttempted)
        {
            return (true, null);
        }

        try
        {
            var existing = await _roomRepository.GetByIdAsync(roomId, CancellationToken.None);
            if (existing is null)
            {
                return (true, null);
            }

            var committedByThisOperation = existing.LastWriteOperationId == createOperationId ||
                existing.PendingGallerySync?.SyncId == createOperationId ||
                ReferencesAnyUploadedBlob(existing, storedStandardUrls, storedPanoramaObjects);

            if (!committedByThisOperation && _photoRepository is not null && storedPanoramaObjects.Count > 0)
            {
                var snapshot = await _photoRepository.GetGallerySnapshotAsync(roomId, CancellationToken.None);
                var objectKeys = storedPanoramaObjects.Select(o => o.ObjectKey).ToHashSet(StringComparer.Ordinal);
                committedByThisOperation =
                    string.Equals(snapshot.LastAppliedReplaceSyncId, createOperationId.ToString("D"), StringComparison.Ordinal) ||
                    snapshot.Photos.Any(p => !string.IsNullOrWhiteSpace(p.ObjectKey) && objectKeys.Contains(p.ObjectKey));
            }

            return (!committedByThisOperation, existing);
        }
        catch
        {
            // Commit outcome is ambiguous (e.g., Cosmos timeout on both write and verification read):
            // preserve uploaded blobs so retry or reconciliation never encounters broken URLs.
            return (false, null);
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

    private async Task<Room> CompletePendingGalleryAndPublicationSyncAsync(
        Room room,
        bool isInitialCreate,
        CancellationToken cancellationToken)
    {
        var hadPendingGallerySync = room.PendingGallerySync is not null;
        if (hadPendingGallerySync && _photoRepository is not null)
        {
            try
            {
                if (_gallerySyncService is not null)
                {
                    var syncResult = await _gallerySyncService.CompletePendingGallerySyncAsync(room, cancellationToken);
                    if (syncResult?.LatestRoom is not null)
                    {
                        room = syncResult.LatestRoom;
                    }
                }
                else
                {
                    var pending = room.PendingGallerySync!;
                    var effectiveMinStandard = room.IsDisplayable ? pending.MinStandardPhotosRequired : 0;
                    var committed = await _photoRepository.ReplaceGallerySnapshotAsync(
                        room.Id,
                        pending.ToDomainPhotos(),
                        effectiveMinStandard,
                        expectedStateVersion: pending.ExpectedStateVersion,
                        reservationSyncId: pending.SyncId,
                        cancellationToken);
                    room.PendingGallerySync = null;
                    room.GalleryStateVersion = Math.Max(room.GalleryStateVersion, committed.StateVersion);
                    await _roomRepository.UpdateAsync(room, locationUpdate: null, cancellationToken);
                }
            }
            catch (ConcurrencyConflictException)
            {
                throw;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                throw new ListingPublicationSyncException(
                    room.Id,
                    "Listing was created, but gallery metadata synchronization could not be confirmed. Retry safely without re-uploading photos.",
                    ex);
            }
        }

        if (room.IsDisplayable && (isInitialCreate || hadPendingGallerySync || room.PendingSyncId.HasValue))
        {
            try
            {
                var campusesToInvalidate = new HashSet<string>(StringComparer.Ordinal);
                if (!string.IsNullOrWhiteSpace(room.CampusId))
                {
                    campusesToInvalidate.Add(room.CampusId.Trim());
                }

                if (room.GetLocation() is not null && _visibilityWriter is not null)
                {
                    var campuses = await _visibilityWriter.PublishAsync(room, room.PendingSyncId, cancellationToken);
                    campusesToInvalidate.UnionWith(campuses);
                }

                if (_cacheInvalidator is not null)
                {
                    foreach (var targetCampusId in campusesToInvalidate)
                    {
                        await _cacheInvalidator.InvalidateCampusAsync(targetCampusId, cancellationToken);
                    }
                }

                if (room.GetLocation() is not null && _visibilityWriter is not null)
                {
                    await _visibilityWriter.CompletePublicationSyncAsync(room.Id, room.PendingSyncId, cancellationToken);
                }
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                throw new ListingPublicationSyncException(
                    room.Id,
                    "Listing was created, but public Explore, Search, and Map synchronization could not be confirmed. Retry publishing safely without re-uploading photos.",
                    ex);
            }
        }

        return room;
    }

    private async Task<ListingWriteResult> BuildWriteResultAsync(Room room, CancellationToken cancellationToken)
    {
        var photos = _gallerySyncService is not null
            ? await _gallerySyncService.ResolveEffectiveGalleryAsync(room, cancellationToken)
            : Array.Empty<RoomPhoto>();
        var cover = photos.FirstOrDefault(p => p.IsCover && !p.Is360) ?? photos.FirstOrDefault(p => !p.Is360);
        return new ListingWriteResult(
            ListingId: room.Id,
            Status: room.Status.ToString(),
            ImageUrls: room.ImageUrls.ToList(),
            Location: room.GetLocation(),
            IsPublished: room.IsPublished,
            IsVerified: room.IsVerified,
            IsPubliclyVisible: room.IsDisplayable,
            CoverImageId: cover?.Id ?? room.CoverImageId,
            CoverImageUrl: cover?.Url ?? room.ThumbnailUrl,
            Images: ListingDetailDtoMapper.ToImageDtos(photos));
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

    private async Task DeletePanoramaObjectsBestEffortAsync(IReadOnlyList<(string ObjectKey, string ThumbnailObjectKey)> objects)
    {
        if (_roomPhotoStorage is null)
        {
            return;
        }

        foreach (var (objectKey, thumbKey) in objects)
        {
            try
            {
                await _roomPhotoStorage.DeleteAsync(objectKey, thumbKey, CancellationToken.None);
            }
            catch
            {
                // Best-effort compensation only.
            }
        }
    }

    internal static string CreateDeterministicListingId(Guid ownerId, string idempotencyKey)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{ownerId:D}:{idempotencyKey}"));
        return $"listing-{Convert.ToHexString(hash[..12]).ToLowerInvariant()}";
    }
}

internal static class ListingImageCleanup
{
    public static async Task DeleteBestEffortAsync(IListingImageStorageService storage, IEnumerable<string> urls, CancellationToken cancellationToken)
    {
        foreach (var url in urls)
        {
            try { await storage.DeleteAsync(url, CancellationToken.None); }
            catch { /* Best-effort compensation; storage reconciliation can remove an orphan later. */ }
        }
    }
}
