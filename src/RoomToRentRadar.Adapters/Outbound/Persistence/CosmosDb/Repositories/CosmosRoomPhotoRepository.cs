using System.Net;
using Microsoft.Azure.Cosmos;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;

public sealed class CosmosRoomPhotoRepository : IRoomPhotoRepository
{
    private const int MaxConcurrencyRetries = 12;

    private readonly ICosmosDbContext _dbContext;

    public CosmosRoomPhotoRepository(ICosmosDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<IReadOnlyList<RoomPhoto>> GetByRoomIdAsync(
        string roomId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return Array.Empty<RoomPhoto>();
        }

        await _dbContext.EnsureRoomPhotosContainerAsync(cancellationToken);
        var docs = await GetActivePhotoDocumentsAsync(roomId.Trim(), cancellationToken);
        return docs.Select(d => d.ToDomain()).ToList();
    }

    public async Task<RoomPhoto?> GetByIdAsync(
        string roomId,
        string photoId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId) || string.IsNullOrWhiteSpace(photoId))
        {
            return null;
        }

        await _dbContext.EnsureRoomPhotosContainerAsync(cancellationToken);

        var doc = await _dbContext.RoomPhotos.ReadItemAsync(
            photoId.Trim(),
            roomId.Trim(),
            cancellationToken);

        if (doc is null ||
            doc.IsDeleted ||
            string.Equals(doc.DocumentType, RoomPhotoDocument.GalleryStateDocumentType, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return doc.ToDomain();
    }

    public async Task<int> CountByRoomIdAsync(
        string roomId,
        CancellationToken cancellationToken = default)
    {
        var items = await GetByRoomIdAsync(roomId, cancellationToken);
        return items.Count;
    }

    public async Task AddAsync(RoomPhoto photo, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(photo);
        await _dbContext.EnsureRoomPhotosContainerAsync(cancellationToken);

        var doc = RoomPhotoDocument.FromDomain(photo);
        await _dbContext.RoomPhotos.CreateItemAsync(doc, doc.RoomId, cancellationToken);
    }

    public Task<RoomPhoto> AddWithinQuotaAsync(
        string roomId,
        int maxPhotosPerRoom,
        bool requestCover,
        Func<int, bool, RoomPhoto> photoFactory,
        CancellationToken cancellationToken = default) =>
        AddWithinQuotaAsync(
            roomId,
            new RoomPhotoUploadPolicy(MaxTotalPhotos: maxPhotosPerRoom),
            requestCover,
            photoFactory,
            cancellationToken);

    public async Task<RoomPhoto> AddWithinQuotaAsync(
        string roomId,
        RoomPhotoUploadPolicy policy,
        bool requestCover,
        Func<int, bool, RoomPhoto> photoFactory,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(photoFactory);

        await _dbContext.EnsureRoomPhotosContainerAsync(cancellationToken);

        var normalizedRoomId = roomId.Trim();
        var stateId = BuildGalleryStateDocumentId(normalizedRoomId);
        var normalizedClientUploadId = string.IsNullOrWhiteSpace(policy.ClientUploadId)
            ? null
            : policy.ClientUploadId.Trim();

        for (var attempt = 1; attempt <= MaxConcurrencyRetries; attempt++)
        {
            var stateDoc = await _dbContext.RoomPhotos.ReadItemAsync(stateId, normalizedRoomId, cancellationToken);
            var existingDocs = await GetActivePhotoDocumentsAsync(normalizedRoomId, cancellationToken);
            var (workingDocs, needsLegacySeed) = PrepareWorkingSet(stateDoc, existingDocs, policy.LegacySeedPhotos);

            if (normalizedClientUploadId is not null)
            {
                var duplicate = workingDocs.FirstOrDefault(d =>
                    string.Equals(d.ClientUploadId, normalizedClientUploadId, StringComparison.Ordinal));
                if (duplicate is not null)
                {
                    return duplicate.ToDomain();
                }
            }

            if (workingDocs.Count >= policy.MaxTotalPhotos)
            {
                throw new RoomPhotoQuotaExceededException(
                    $"Room '{normalizedRoomId}' has reached the maximum limit of {policy.MaxTotalPhotos} photos.");
            }

            var maxExistingOrder = workingDocs.Count == 0 ? -1 : workingDocs.Max(d => d.DisplayOrder);
            var nextDisplayOrder = Math.Max(maxExistingOrder + 1, stateDoc?.NextDisplayOrder ?? 0);

            var probePhoto = photoFactory(nextDisplayOrder, false);
            bool isCover;
            if (probePhoto.Is360)
            {
                if (requestCover)
                {
                    throw new InvalidRoomPhotoException("A 360-degree panorama photo cannot be selected as the cover image.");
                }

                if (workingDocs.Count(d => d.Is360) >= policy.Max360Photos)
                {
                    throw new RoomPhotoQuotaExceededException(
                        $"Room '{normalizedRoomId}' has reached the maximum limit of {policy.Max360Photos} 360-degree photos.");
                }

                isCover = false;
            }
            else
            {
                var hasValidStandardCover = workingDocs.Any(d => d.IsCover && !d.Is360);
                isCover = requestCover || !hasValidStandardCover;
            }

            var newPhoto = isCover ? photoFactory(nextDisplayOrder, true) : probePhoto;
            var newPhotoDoc = RoomPhotoDocument.FromDomain(newPhoto);
            newPhotoDoc.ClientUploadId = normalizedClientUploadId;

            var coverPhotoId = isCover
                ? newPhoto.Id
                : workingDocs.FirstOrDefault(d => d.IsCover && !d.Is360)?.Id;

            var updatedState = new RoomPhotoDocument
            {
                Id = stateId,
                RoomId = normalizedRoomId,
                DocumentType = RoomPhotoDocument.GalleryStateDocumentType,
                PhotoCount = workingDocs.Count + 1,
                NextDisplayOrder = nextDisplayOrder + 1,
                CoverPhotoId = coverPhotoId,
                StateVersion = (stateDoc?.StateVersion ?? 0) + 1,
                MinStandardPhotosRequired = stateDoc?.MinStandardPhotosRequired ?? 0
            };

            var batch = new List<CosmosBatchOperation<RoomPhotoDocument>>
            {
                stateDoc is null
                    ? CosmosBatchOperation<RoomPhotoDocument>.Create(stateId, updatedState)
                    : CosmosBatchOperation<RoomPhotoDocument>.Replace(stateId, updatedState, stateDoc.ETag)
            };

            if (needsLegacySeed)
            {
                foreach (var seedDoc in workingDocs)
                {
                    if (isCover)
                    {
                        seedDoc.IsCover = false;
                    }

                    batch.Add(CosmosBatchOperation<RoomPhotoDocument>.Create(seedDoc.Id, seedDoc));
                }
            }
            else if (isCover)
            {
                foreach (var previousCover in workingDocs.Where(d => d.IsCover))
                {
                    var originalEtag = previousCover.ETag;
                    previousCover.IsCover = false;
                    batch.Add(CosmosBatchOperation<RoomPhotoDocument>.Replace(previousCover.Id, previousCover, originalEtag));
                }
            }

            batch.Add(CosmosBatchOperation<RoomPhotoDocument>.Create(newPhotoDoc.Id, newPhotoDoc));

            try
            {
                await _dbContext.RoomPhotos.ExecuteTransactionalBatchAsync(normalizedRoomId, batch, cancellationToken);
                return newPhoto;
            }
            catch (CosmosException ex) when (IsRetryableConcurrencyStatus(ex.StatusCode))
            {
                if (attempt < MaxConcurrencyRetries)
                {
                    continue;
                }

                throw new ConcurrencyConflictException(
                    $"Room '{normalizedRoomId}' could not complete the upload due to concurrent gallery updates. Please retry.");
            }
        }

        throw new ConcurrencyConflictException(
            $"Room '{normalizedRoomId}' could not complete the upload due to concurrent gallery updates. Please retry.");
    }

    public Task<IReadOnlyList<RoomPhoto>> ReorderAsync(
        string roomId,
        IReadOnlyList<string> orderedPhotoIds,
        string? coverPhotoId,
        CancellationToken cancellationToken = default) =>
        ReorderAsync(roomId, orderedPhotoIds, coverPhotoId, legacySeedPhotos: null, cancellationToken);

    public async Task<IReadOnlyList<RoomPhoto>> ReorderAsync(
        string roomId,
        IReadOnlyList<string> orderedPhotoIds,
        string? coverPhotoId,
        IReadOnlyList<RoomPhoto>? legacySeedPhotos,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        await _dbContext.EnsureRoomPhotosContainerAsync(cancellationToken);

        var normalizedRoomId = roomId.Trim();
        var stateId = BuildGalleryStateDocumentId(normalizedRoomId);
        var normalizedOrderedIds = (orderedPhotoIds ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .ToList();

        if (normalizedOrderedIds.Distinct(StringComparer.Ordinal).Count() != normalizedOrderedIds.Count)
        {
            throw new InvalidRoomPhotoException("Ordered photo IDs cannot contain duplicates.");
        }

        var normalizedCoverId = string.IsNullOrWhiteSpace(coverPhotoId) ? null : coverPhotoId.Trim();

        for (var attempt = 1; attempt <= MaxConcurrencyRetries; attempt++)
        {
            var stateDoc = await _dbContext.RoomPhotos.ReadItemAsync(stateId, normalizedRoomId, cancellationToken);
            var existingDocs = await GetActivePhotoDocumentsAsync(normalizedRoomId, cancellationToken);
            var (workingDocs, needsLegacySeed) = PrepareWorkingSet(stateDoc, existingDocs, legacySeedPhotos);
            var docsById = workingDocs.ToDictionary(d => d.Id, StringComparer.Ordinal);

            foreach (var photoId in normalizedOrderedIds)
            {
                if (!docsById.ContainsKey(photoId))
                {
                    throw new RoomPhotoNotFoundException($"Photo '{photoId}' was not found in room '{normalizedRoomId}'.");
                }
            }

            if (normalizedCoverId is not null)
            {
                if (!docsById.TryGetValue(normalizedCoverId, out var requestedCover))
                {
                    throw new RoomPhotoNotFoundException($"Cover photo '{normalizedCoverId}' was not found in room '{normalizedRoomId}'.");
                }

                if (requestedCover.Is360)
                {
                    throw new InvalidRoomPhotoException("A 360-degree panorama photo cannot be selected as the cover image.");
                }
            }

            if (workingDocs.Count == 0)
            {
                return Array.Empty<RoomPhoto>();
            }

            if (normalizedOrderedIds.Count > 0)
            {
                var nextOrder = 0;
                foreach (var photoId in normalizedOrderedIds)
                {
                    docsById[photoId].DisplayOrder = nextOrder++;
                }

                foreach (var remaining in workingDocs
                             .Where(d => !normalizedOrderedIds.Contains(d.Id, StringComparer.Ordinal))
                             .OrderBy(d => d.DisplayOrder)
                             .ThenBy(d => d.UploadedAtUtc))
                {
                    remaining.DisplayOrder = nextOrder++;
                }
            }

            if (normalizedCoverId is not null)
            {
                foreach (var doc in workingDocs)
                {
                    doc.IsCover = string.Equals(doc.Id, normalizedCoverId, StringComparison.Ordinal);
                }
            }
            else if (!workingDocs.Any(d => d.IsCover && !d.Is360))
            {
                var fallbackCover = workingDocs
                    .Where(d => !d.Is360)
                    .OrderBy(d => d.DisplayOrder)
                    .ThenBy(d => d.UploadedAtUtc)
                    .FirstOrDefault();
                foreach (var doc in workingDocs)
                {
                    doc.IsCover = fallbackCover is not null && string.Equals(doc.Id, fallbackCover.Id, StringComparison.Ordinal);
                }
            }

            var updatedState = new RoomPhotoDocument
            {
                Id = stateId,
                RoomId = normalizedRoomId,
                DocumentType = RoomPhotoDocument.GalleryStateDocumentType,
                PhotoCount = workingDocs.Count,
                NextDisplayOrder = Math.Max(workingDocs.Max(d => d.DisplayOrder) + 1, stateDoc?.NextDisplayOrder ?? 0),
                CoverPhotoId = workingDocs.FirstOrDefault(d => d.IsCover && !d.Is360)?.Id,
                StateVersion = (stateDoc?.StateVersion ?? 0) + 1,
                MinStandardPhotosRequired = stateDoc?.MinStandardPhotosRequired ?? 0
            };

            var batch = new List<CosmosBatchOperation<RoomPhotoDocument>>
            {
                stateDoc is null
                    ? CosmosBatchOperation<RoomPhotoDocument>.Create(stateId, updatedState)
                    : CosmosBatchOperation<RoomPhotoDocument>.Replace(stateId, updatedState, stateDoc.ETag)
            };

            // Use conditional Replace (never Upsert) with ETag so concurrently deleted photos cannot be resurrected.
            foreach (var doc in workingDocs)
            {
                batch.Add(needsLegacySeed
                    ? CosmosBatchOperation<RoomPhotoDocument>.Create(doc.Id, doc)
                    : CosmosBatchOperation<RoomPhotoDocument>.Replace(doc.Id, doc, doc.ETag));
            }

            try
            {
                await _dbContext.RoomPhotos.ExecuteTransactionalBatchAsync(normalizedRoomId, batch, cancellationToken);
                return workingDocs
                    .OrderBy(d => d.DisplayOrder)
                    .ThenBy(d => d.UploadedAtUtc)
                    .Select(d => d.ToDomain())
                    .ToList();
            }
            catch (CosmosException ex) when (IsRetryableConcurrencyStatus(ex.StatusCode))
            {
                if (attempt < MaxConcurrencyRetries)
                {
                    continue;
                }

                throw new ConcurrencyConflictException(
                    $"Room '{normalizedRoomId}' gallery could not be reordered due to concurrent updates. Please retry.");
            }
        }

        throw new ConcurrencyConflictException(
            $"Room '{normalizedRoomId}' gallery could not be reordered due to concurrent updates. Please retry.");
    }

    public Task<RoomPhoto?> MarkPendingDeletionAsync(
        string roomId,
        string photoId,
        CancellationToken cancellationToken = default) =>
        MarkPendingDeletionAsync(roomId, photoId, minStandardPhotosRequired: 0, legacySeedPhotos: null, cancellationToken);

    public async Task<RoomPhoto?> MarkPendingDeletionAsync(
        string roomId,
        string photoId,
        int minStandardPhotosRequired,
        IReadOnlyList<RoomPhoto>? legacySeedPhotos = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId) || string.IsNullOrWhiteSpace(photoId))
        {
            return null;
        }

        await _dbContext.EnsureRoomPhotosContainerAsync(cancellationToken);

        var normalizedRoomId = roomId.Trim();
        var normalizedPhotoId = photoId.Trim();
        var stateId = BuildGalleryStateDocumentId(normalizedRoomId);

        for (var attempt = 1; attempt <= MaxConcurrencyRetries; attempt++)
        {
            var stateDoc = await _dbContext.RoomPhotos.ReadItemAsync(stateId, normalizedRoomId, cancellationToken);
            var existingDocs = await GetActivePhotoDocumentsAsync(normalizedRoomId, cancellationToken);
            var (workingDocs, needsLegacySeed) = PrepareWorkingSet(stateDoc, existingDocs, legacySeedPhotos);
            var targetDoc = workingDocs.FirstOrDefault(d => string.Equals(d.Id, normalizedPhotoId, StringComparison.Ordinal));
            if (targetDoc is null)
            {
                // If the photo is already marked pending deletion (IsDeleted == true), return it so
                // retrying DELETE can complete storage cleanup and hard-delete the tombstone.
                var rawDoc = await _dbContext.RoomPhotos.ReadItemAsync(normalizedPhotoId, normalizedRoomId, cancellationToken);
                if (rawDoc is not null &&
                    rawDoc.IsDeleted &&
                    !string.Equals(rawDoc.DocumentType, RoomPhotoDocument.GalleryStateDocumentType, StringComparison.OrdinalIgnoreCase))
                {
                    return rawDoc.ToDomain();
                }

                return null;
            }

            var remainingDocs = workingDocs
                .Where(d => !string.Equals(d.Id, normalizedPhotoId, StringComparison.Ordinal))
                .OrderBy(d => d.DisplayOrder)
                .ThenBy(d => d.UploadedAtUtc)
                .ToList();

            var effectiveMinStandard = Math.Max(stateDoc?.MinStandardPhotosRequired ?? 0, minStandardPhotosRequired);
            var remainingStandardCount = remainingDocs.Count(d => !d.Is360);
            if (!targetDoc.Is360 && effectiveMinStandard > 0 && remainingStandardCount < effectiveMinStandard)
            {
                throw new InvalidRoomPhotoException(
                    $"A published listing must keep at least {effectiveMinStandard} standard photos.");
            }

            var wasCover = targetDoc.IsCover;
            var targetSnapshot = targetDoc.ToDomain();
            var targetEtag = targetDoc.ETag;

            targetDoc.IsDeleted = true;
            targetDoc.IsCover = false;

            RoomPhotoDocument? promotedCover = null;
            string? promotedCoverEtag = null;
            if ((wasCover || !remainingDocs.Any(d => d.IsCover && !d.Is360)) && remainingDocs.Count > 0)
            {
                var nextStandardCover = remainingDocs.FirstOrDefault(d => !d.Is360);
                if (nextStandardCover is not null && !nextStandardCover.IsCover)
                {
                    promotedCoverEtag = nextStandardCover.ETag;
                    nextStandardCover.IsCover = true;
                    promotedCover = nextStandardCover;
                }
            }

            var updatedState = new RoomPhotoDocument
            {
                Id = stateId,
                RoomId = normalizedRoomId,
                DocumentType = RoomPhotoDocument.GalleryStateDocumentType,
                PhotoCount = remainingDocs.Count,
                NextDisplayOrder = remainingDocs.Count == 0
                    ? stateDoc?.NextDisplayOrder ?? 0
                    : Math.Max(remainingDocs.Max(d => d.DisplayOrder) + 1, stateDoc?.NextDisplayOrder ?? 0),
                CoverPhotoId = remainingDocs.FirstOrDefault(d => d.IsCover && !d.Is360)?.Id,
                StateVersion = (stateDoc?.StateVersion ?? 0) + 1,
                MinStandardPhotosRequired = effectiveMinStandard
            };

            var batch = new List<CosmosBatchOperation<RoomPhotoDocument>>
            {
                stateDoc is null
                    ? CosmosBatchOperation<RoomPhotoDocument>.Create(stateId, updatedState)
                    : CosmosBatchOperation<RoomPhotoDocument>.Replace(stateId, updatedState, stateDoc.ETag)
            };

            if (needsLegacySeed)
            {
                foreach (var seedDoc in workingDocs)
                {
                    batch.Add(CosmosBatchOperation<RoomPhotoDocument>.Create(seedDoc.Id, seedDoc));
                }
            }
            else
            {
                batch.Add(CosmosBatchOperation<RoomPhotoDocument>.Replace(targetDoc.Id, targetDoc, targetEtag));
                if (promotedCover is not null)
                {
                    batch.Add(CosmosBatchOperation<RoomPhotoDocument>.Replace(promotedCover.Id, promotedCover, promotedCoverEtag));
                }
            }

            try
            {
                await _dbContext.RoomPhotos.ExecuteTransactionalBatchAsync(normalizedRoomId, batch, cancellationToken);
                return targetSnapshot;
            }
            catch (CosmosException ex) when (IsRetryableConcurrencyStatus(ex.StatusCode))
            {
                if (attempt < MaxConcurrencyRetries)
                {
                    continue;
                }

                throw new ConcurrencyConflictException(
                    $"Photo '{normalizedPhotoId}' in room '{normalizedRoomId}' could not be deleted due to concurrent updates. Please retry.");
            }
        }

        throw new ConcurrencyConflictException(
            $"Photo '{normalizedPhotoId}' in room '{normalizedRoomId}' could not be deleted due to concurrent updates. Please retry.");
    }

    public async Task<GallerySnapshot> GetGallerySnapshotAsync(
        string roomId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return new GallerySnapshot(Array.Empty<RoomPhoto>(), 0, 0);
        }

        await _dbContext.EnsureRoomPhotosContainerAsync(cancellationToken);
        var normalizedRoomId = roomId.Trim();
        var stateDoc = await _dbContext.RoomPhotos.ReadItemAsync(
            BuildGalleryStateDocumentId(normalizedRoomId),
            normalizedRoomId,
            cancellationToken);
        var docs = await GetActivePhotoDocumentsAsync(normalizedRoomId, cancellationToken);
        return new GallerySnapshot(
            Photos: docs.Select(d => d.ToDomain()).ToList(),
            StateVersion: stateDoc?.StateVersion ?? (docs.Count > 0 ? 1 : 0),
            MinStandardPhotosRequired: stateDoc?.MinStandardPhotosRequired ?? 0);
    }

    public async Task<RoomPhoto?> FindByClientUploadIdAsync(
        string roomId,
        string clientUploadId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId) || string.IsNullOrWhiteSpace(clientUploadId))
        {
            return null;
        }

        await _dbContext.EnsureRoomPhotosContainerAsync(cancellationToken);
        var normalizedRoomId = roomId.Trim();
        var normalizedUploadId = clientUploadId.Trim();
        var docs = await GetActivePhotoDocumentsAsync(normalizedRoomId, cancellationToken);
        return docs
            .FirstOrDefault(d => string.Equals(d.ClientUploadId, normalizedUploadId, StringComparison.Ordinal))
            ?.ToDomain();
    }

    public async Task<GallerySnapshot> ApplyPublicationGuardAsync(
        string roomId,
        int minStandardPhotosRequired,
        IReadOnlyList<RoomPhoto>? legacySeedPhotos = null,
        string? requestedCoverPhotoId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        await _dbContext.EnsureRoomPhotosContainerAsync(cancellationToken);

        var normalizedRoomId = roomId.Trim();
        var stateId = BuildGalleryStateDocumentId(normalizedRoomId);
        var normalizedCoverId = string.IsNullOrWhiteSpace(requestedCoverPhotoId) ? null : requestedCoverPhotoId.Trim();

        for (var attempt = 1; attempt <= MaxConcurrencyRetries; attempt++)
        {
            var stateDoc = await _dbContext.RoomPhotos.ReadItemAsync(stateId, normalizedRoomId, cancellationToken);
            var existingDocs = await GetActivePhotoDocumentsAsync(normalizedRoomId, cancellationToken);
            var (workingDocs, needsLegacySeed) = PrepareWorkingSet(stateDoc, existingDocs, legacySeedPhotos);

            if (minStandardPhotosRequired <= 0 && stateDoc is null && workingDocs.Count == 0)
            {
                return new GallerySnapshot(Array.Empty<RoomPhoto>(), 0, 0);
            }

            if (minStandardPhotosRequired > 0)
            {
                if (workingDocs.Count > RoomPhoto.MaxPhotosPerRoom)
                {
                    throw new RoomPhotoQuotaExceededException(
                        $"Room '{normalizedRoomId}' exceeds the maximum limit of {RoomPhoto.MaxPhotosPerRoom} photos.");
                }

                if (workingDocs.Count(d => d.Is360) > RoomPhoto.Max360PhotosPerRoom)
                {
                    throw new RoomPhotoQuotaExceededException(
                        $"Room '{normalizedRoomId}' exceeds the maximum limit of {RoomPhoto.Max360PhotosPerRoom} 360-degree photos.");
                }

                var standardCount = workingDocs.Count(d => !d.Is360);
                if (standardCount < minStandardPhotosRequired)
                {
                    throw new InvalidRoomPhotoException(
                        $"At least {minStandardPhotosRequired} standard photos are required to publish a listing.");
                }
            }

            var modifiedExistingDocs = new List<(RoomPhotoDocument Doc, string? OriginalEtag)>();
            if (workingDocs.Count > 0)
            {
                string? targetCoverId = null;
                if (normalizedCoverId is not null)
                {
                    var requestedCover = workingDocs.FirstOrDefault(d => string.Equals(d.Id, normalizedCoverId, StringComparison.Ordinal));
                    if (requestedCover is null)
                    {
                        throw new RoomPhotoNotFoundException($"Cover photo '{normalizedCoverId}' was not found in room '{normalizedRoomId}'.");
                    }

                    if (requestedCover.Is360)
                    {
                        throw new InvalidRoomPhotoException("A 360-degree panorama photo cannot be selected as the cover image.");
                    }

                    targetCoverId = requestedCover.Id;
                }
                else
                {
                    var validCovers = workingDocs.Where(d => d.IsCover && !d.Is360).ToList();
                    var anyInvalidCover = workingDocs.Any(d => d.IsCover && d.Is360);
                    if (validCovers.Count == 1 && !anyInvalidCover)
                    {
                        targetCoverId = validCovers[0].Id;
                    }
                    else
                    {
                        targetCoverId = workingDocs
                            .Where(d => !d.Is360)
                            .OrderBy(d => d.DisplayOrder)
                            .ThenBy(d => d.UploadedAtUtc)
                            .FirstOrDefault()?.Id;
                    }
                }

                foreach (var doc in workingDocs)
                {
                    var shouldBeCover = targetCoverId is not null && string.Equals(doc.Id, targetCoverId, StringComparison.Ordinal);
                    if (doc.IsCover != shouldBeCover)
                    {
                        var originalEtag = doc.ETag;
                        doc.IsCover = shouldBeCover;
                        if (!needsLegacySeed)
                        {
                            modifiedExistingDocs.Add((doc, originalEtag));
                        }
                    }
                }
            }

            var updatedState = new RoomPhotoDocument
            {
                Id = stateId,
                RoomId = normalizedRoomId,
                DocumentType = RoomPhotoDocument.GalleryStateDocumentType,
                PhotoCount = workingDocs.Count,
                NextDisplayOrder = workingDocs.Count == 0
                    ? stateDoc?.NextDisplayOrder ?? 0
                    : Math.Max(workingDocs.Max(d => d.DisplayOrder) + 1, stateDoc?.NextDisplayOrder ?? 0),
                CoverPhotoId = workingDocs.FirstOrDefault(d => d.IsCover && !d.Is360)?.Id,
                StateVersion = (stateDoc?.StateVersion ?? 0) + 1,
                MinStandardPhotosRequired = Math.Max(0, minStandardPhotosRequired)
            };

            var batch = new List<CosmosBatchOperation<RoomPhotoDocument>>
            {
                stateDoc is null
                    ? CosmosBatchOperation<RoomPhotoDocument>.Create(stateId, updatedState)
                    : CosmosBatchOperation<RoomPhotoDocument>.Replace(stateId, updatedState, stateDoc.ETag)
            };

            if (needsLegacySeed)
            {
                foreach (var seedDoc in workingDocs)
                {
                    batch.Add(CosmosBatchOperation<RoomPhotoDocument>.Create(seedDoc.Id, seedDoc));
                }
            }
            else
            {
                foreach (var (doc, originalEtag) in modifiedExistingDocs)
                {
                    batch.Add(CosmosBatchOperation<RoomPhotoDocument>.Replace(doc.Id, doc, originalEtag));
                }
            }

            try
            {
                await _dbContext.RoomPhotos.ExecuteTransactionalBatchAsync(normalizedRoomId, batch, cancellationToken);
                var ordered = workingDocs
                    .OrderBy(d => d.DisplayOrder)
                    .ThenBy(d => d.UploadedAtUtc)
                    .Select(d => d.ToDomain())
                    .ToList();
                return new GallerySnapshot(ordered, updatedState.StateVersion, updatedState.MinStandardPhotosRequired);
            }
            catch (CosmosException ex) when (IsRetryableConcurrencyStatus(ex.StatusCode))
            {
                if (attempt < MaxConcurrencyRetries)
                {
                    continue;
                }

                throw new ConcurrencyConflictException(
                    $"Room '{normalizedRoomId}' publication guard could not be updated due to concurrent gallery updates. Please retry.");
            }
        }

        throw new ConcurrencyConflictException(
            $"Room '{normalizedRoomId}' publication guard could not be updated due to concurrent gallery updates. Please retry.");
    }

    public async Task<GallerySnapshot> ReplaceGallerySnapshotAsync(
        string roomId,
        IReadOnlyList<RoomPhoto> photos,
        int minStandardPhotosRequired,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        ArgumentNullException.ThrowIfNull(photos);
        await _dbContext.EnsureRoomPhotosContainerAsync(cancellationToken);

        var normalizedRoomId = roomId.Trim();
        var stateId = BuildGalleryStateDocumentId(normalizedRoomId);

        if (photos.Count > RoomPhoto.MaxPhotosPerRoom)
        {
            throw new RoomPhotoQuotaExceededException(
                $"Room '{normalizedRoomId}' exceeds the maximum limit of {RoomPhoto.MaxPhotosPerRoom} photos.");
        }

        if (photos.Count(p => p.Is360) > RoomPhoto.Max360PhotosPerRoom)
        {
            throw new RoomPhotoQuotaExceededException(
                $"Room '{normalizedRoomId}' exceeds the maximum limit of {RoomPhoto.Max360PhotosPerRoom} 360-degree photos.");
        }

        if (minStandardPhotosRequired > 0 && photos.Count(p => !p.Is360) < minStandardPhotosRequired)
        {
            throw new InvalidRoomPhotoException(
                $"At least {minStandardPhotosRequired} standard photos are required for a published listing.");
        }

        if (photos.Any(p => p.IsCover && p.Is360))
        {
            throw new InvalidRoomPhotoException("A 360-degree panorama photo cannot be selected as the cover image.");
        }

        for (var attempt = 1; attempt <= MaxConcurrencyRetries; attempt++)
        {
            var stateDoc = await _dbContext.RoomPhotos.ReadItemAsync(stateId, normalizedRoomId, cancellationToken);
            var existingDocs = await GetActivePhotoDocumentsAsync(normalizedRoomId, cancellationToken);
            var existingById = existingDocs.ToDictionary(d => d.Id, StringComparer.Ordinal);
            var desiredDocs = photos.Select(RoomPhotoDocument.FromDomain).ToList();
            var desiredIds = desiredDocs.Select(d => d.Id).ToHashSet(StringComparer.Ordinal);

            var updatedState = new RoomPhotoDocument
            {
                Id = stateId,
                RoomId = normalizedRoomId,
                DocumentType = RoomPhotoDocument.GalleryStateDocumentType,
                PhotoCount = desiredDocs.Count,
                NextDisplayOrder = desiredDocs.Count == 0
                    ? stateDoc?.NextDisplayOrder ?? 0
                    : Math.Max(desiredDocs.Max(d => d.DisplayOrder) + 1, stateDoc?.NextDisplayOrder ?? 0),
                CoverPhotoId = desiredDocs.FirstOrDefault(d => d.IsCover && !d.Is360)?.Id,
                StateVersion = (stateDoc?.StateVersion ?? 0) + 1,
                MinStandardPhotosRequired = Math.Max(0, minStandardPhotosRequired)
            };

            var batch = new List<CosmosBatchOperation<RoomPhotoDocument>>
            {
                stateDoc is null
                    ? CosmosBatchOperation<RoomPhotoDocument>.Create(stateId, updatedState)
                    : CosmosBatchOperation<RoomPhotoDocument>.Replace(stateId, updatedState, stateDoc.ETag)
            };

            foreach (var obsolete in existingDocs.Where(d => !desiredIds.Contains(d.Id)))
            {
                batch.Add(CosmosBatchOperation<RoomPhotoDocument>.Delete(obsolete.Id, obsolete.ETag));
            }

            foreach (var doc in desiredDocs)
            {
                if (existingById.TryGetValue(doc.Id, out var current))
                {
                    doc.ClientUploadId = current.ClientUploadId;
                    batch.Add(CosmosBatchOperation<RoomPhotoDocument>.Replace(doc.Id, doc, current.ETag));
                }
                else
                {
                    batch.Add(CosmosBatchOperation<RoomPhotoDocument>.Create(doc.Id, doc));
                }
            }

            try
            {
                await _dbContext.RoomPhotos.ExecuteTransactionalBatchAsync(normalizedRoomId, batch, cancellationToken);
                var ordered = desiredDocs
                    .OrderBy(d => d.DisplayOrder)
                    .ThenBy(d => d.UploadedAtUtc)
                    .Select(d => d.ToDomain())
                    .ToList();
                return new GallerySnapshot(ordered, updatedState.StateVersion, updatedState.MinStandardPhotosRequired);
            }
            catch (CosmosException ex) when (IsRetryableConcurrencyStatus(ex.StatusCode))
            {
                if (attempt < MaxConcurrencyRetries)
                {
                    continue;
                }

                throw new ConcurrencyConflictException(
                    $"Room '{normalizedRoomId}' gallery could not be replaced due to concurrent updates. Please retry.");
            }
        }

        throw new ConcurrencyConflictException(
            $"Room '{normalizedRoomId}' gallery could not be replaced due to concurrent updates. Please retry.");
    }

    private static (List<RoomPhotoDocument> WorkingDocs, bool NeedsLegacySeed) PrepareWorkingSet(
        RoomPhotoDocument? stateDoc,
        List<RoomPhotoDocument> existingDocs,
        IReadOnlyList<RoomPhoto>? legacySeedPhotos)
    {
        if (stateDoc is null && existingDocs.Count == 0 && legacySeedPhotos is { Count: > 0 })
        {
            var seeded = legacySeedPhotos
                .OrderBy(p => p.DisplayOrder)
                .ThenBy(p => p.UploadedAtUtc)
                .Select(RoomPhotoDocument.FromDomain)
                .ToList();
            return (seeded, true);
        }

        return (existingDocs, false);
    }

    public async Task<IReadOnlyList<RoomPhoto>> GetPendingDeletionAsync(
        string roomId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return Array.Empty<RoomPhoto>();
        }

        await _dbContext.EnsureRoomPhotosContainerAsync(cancellationToken);
        var normalizedRoomId = roomId.Trim();
        var query = CreatePendingDeletionQuery(normalizedRoomId);
        var docs = await _dbContext.RoomPhotos.QueryAsync(query, cancellationToken);
        return docs.Select(p => p.ToDomain()).ToList();
    }

    public async Task UpdateAsync(RoomPhoto photo, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(photo);
        await _dbContext.EnsureRoomPhotosContainerAsync(cancellationToken);

        var doc = RoomPhotoDocument.FromDomain(photo);
        await _dbContext.RoomPhotos.UpsertItemAsync(doc, doc.RoomId, cancellationToken);
    }

    public async Task DeleteAsync(
        string roomId,
        string photoId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId) || string.IsNullOrWhiteSpace(photoId))
        {
            return;
        }

        await _dbContext.EnsureRoomPhotosContainerAsync(cancellationToken);
        await _dbContext.RoomPhotos.DeleteItemAsync(photoId.Trim(), roomId.Trim(), cancellationToken);
    }

    private async Task<List<RoomPhotoDocument>> GetActivePhotoDocumentsAsync(
        string normalizedRoomId,
        CancellationToken cancellationToken)
    {
        var query = CreateActivePhotosQuery(normalizedRoomId);
        var docs = await _dbContext.RoomPhotos.QueryAsync(query, cancellationToken);
        return docs
            .OrderBy(p => p.DisplayOrder)
            .ThenBy(p => p.UploadedAtUtc)
            .ToList();
    }

    private static CosmosReadQuery<RoomPhotoDocument> CreatePendingDeletionQuery(string normalizedRoomId)
    {
        var definition = new QueryDefinition(
            "SELECT * FROM c WHERE c.roomId = @roomId AND c.isDeleted = true AND (NOT IS_DEFINED(c.documentType) OR c.documentType = @docType)")
            .WithParameter("@roomId", normalizedRoomId)
            .WithParameter("@docType", RoomPhotoDocument.PhotoDocumentType);

        return new CosmosReadQuery<RoomPhotoDocument>(
            definition,
            docs => docs
                .Where(doc =>
                    CosmosRawJson.EqualsString(doc, "roomId", normalizedRoomId) &&
                    CosmosRawJson.EqualsBoolean(doc, "isDeleted", true) &&
                    CosmosRawJson.IsMissingOrString(doc, "documentType", RoomPhotoDocument.PhotoDocumentType))
                .ToList(),
            normalizedRoomId);
    }

    private static CosmosReadQuery<RoomPhotoDocument> CreateActivePhotosQuery(string normalizedRoomId)
    {
        var definition = new QueryDefinition(
            "SELECT * FROM c WHERE c.roomId = @roomId AND (NOT IS_DEFINED(c.isDeleted) OR c.isDeleted = false) AND (NOT IS_DEFINED(c.documentType) OR c.documentType = @docType) ORDER BY c.displayOrder ASC")
            .WithParameter("@roomId", normalizedRoomId)
            .WithParameter("@docType", RoomPhotoDocument.PhotoDocumentType);

        return new CosmosReadQuery<RoomPhotoDocument>(
            definition,
            docs => docs
                .Where(doc =>
                    CosmosRawJson.EqualsString(doc, "roomId", normalizedRoomId) &&
                    CosmosRawJson.IsMissingOrBoolean(doc, "isDeleted", false) &&
                    CosmosRawJson.IsMissingOrString(doc, "documentType", RoomPhotoDocument.PhotoDocumentType))
                .OrderBy(doc => CosmosRawJson.GetNumberSortKey(doc, "displayOrder").PresenceRank)
                .ThenBy(doc => CosmosRawJson.GetNumberSortKey(doc, "displayOrder").Value)
                .ToList(),
            normalizedRoomId);
    }

    private static bool IsRetryableConcurrencyStatus(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict or HttpStatusCode.NotFound;

    private static string BuildGalleryStateDocumentId(string normalizedRoomId) =>
        $"__gallery_state__:{normalizedRoomId}";
}
