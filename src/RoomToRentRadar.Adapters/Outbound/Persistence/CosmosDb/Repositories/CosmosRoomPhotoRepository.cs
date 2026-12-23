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
    private static readonly TimeSpan ReplaceReservationTtl = TimeSpan.FromSeconds(30);

    private readonly ICosmosDbContext _dbContext;
    private readonly TimeProvider _timeProvider;

    public CosmosRoomPhotoRepository(ICosmosDbContext dbContext, TimeProvider? timeProvider = null)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _timeProvider = timeProvider ?? TimeProvider.System;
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
            EnsureNoActiveReplaceReservation(stateDoc, normalizedRoomId);
            var existingDocs = await GetActivePhotoDocumentsAsync(normalizedRoomId, cancellationToken);
            var (workingDocs, newlySeededDocs) = PrepareWorkingSet(stateDoc, existingDocs, policy.LegacySeedPhotos);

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
                MinStandardPhotosRequired = stateDoc?.MinStandardPhotosRequired ?? 0,
                LegacyUrlsMerged = (stateDoc?.LegacyUrlsMerged ?? false) || policy.LegacySeedPhotos is not null,
                LastAppliedReplaceSyncId = stateDoc?.LastAppliedReplaceSyncId
            };

            var batch = new List<CosmosBatchOperation<RoomPhotoDocument>>
            {
                stateDoc is null
                    ? CosmosBatchOperation<RoomPhotoDocument>.Create(stateId, updatedState)
                    : CosmosBatchOperation<RoomPhotoDocument>.Replace(stateId, updatedState, stateDoc.ETag)
            };

            foreach (var seedDoc in newlySeededDocs)
            {
                if (isCover)
                {
                    seedDoc.IsCover = false;
                }

                batch.Add(CosmosBatchOperation<RoomPhotoDocument>.Create(seedDoc.Id, seedDoc));
            }

            var hasStandardCoverAfterAdd = isCover || workingDocs.Any(d => d.IsCover && !d.Is360);
            foreach (var existingDoc in existingDocs)
            {
                var shouldClearCover = existingDoc.IsCover && (isCover || (existingDoc.Is360 && hasStandardCoverAfterAdd));
                if (shouldClearCover)
                {
                    var originalEtag = existingDoc.ETag;
                    existingDoc.IsCover = false;
                    batch.Add(CosmosBatchOperation<RoomPhotoDocument>.Replace(existingDoc.Id, existingDoc, originalEtag));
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
            EnsureNoActiveReplaceReservation(stateDoc, normalizedRoomId);
            var existingDocs = await GetActivePhotoDocumentsAsync(normalizedRoomId, cancellationToken);
            var (workingDocs, newlySeededDocs) = PrepareWorkingSet(stateDoc, existingDocs, legacySeedPhotos);
            var newlySeededIds = newlySeededDocs.Select(d => d.Id).ToHashSet(StringComparer.Ordinal);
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
                MinStandardPhotosRequired = stateDoc?.MinStandardPhotosRequired ?? 0,
                LegacyUrlsMerged = (stateDoc?.LegacyUrlsMerged ?? false) || legacySeedPhotos is not null,
                LastAppliedReplaceSyncId = stateDoc?.LastAppliedReplaceSyncId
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
                batch.Add(newlySeededIds.Contains(doc.Id)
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
            EnsureNoActiveReplaceReservation(stateDoc, normalizedRoomId);
            var existingDocs = await GetActivePhotoDocumentsAsync(normalizedRoomId, cancellationToken);
            var (workingDocs, newlySeededDocs) = PrepareWorkingSet(stateDoc, existingDocs, legacySeedPhotos);
            var newlySeededIds = newlySeededDocs.Select(d => d.Id).ToHashSet(StringComparer.Ordinal);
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
                MinStandardPhotosRequired = effectiveMinStandard,
                LegacyUrlsMerged = (stateDoc?.LegacyUrlsMerged ?? false) || legacySeedPhotos is not null,
                LastAppliedReplaceSyncId = stateDoc?.LastAppliedReplaceSyncId
            };

            var batch = new List<CosmosBatchOperation<RoomPhotoDocument>>
            {
                stateDoc is null
                    ? CosmosBatchOperation<RoomPhotoDocument>.Create(stateId, updatedState)
                    : CosmosBatchOperation<RoomPhotoDocument>.Replace(stateId, updatedState, stateDoc.ETag)
            };

            foreach (var seedDoc in newlySeededDocs)
            {
                batch.Add(CosmosBatchOperation<RoomPhotoDocument>.Create(seedDoc.Id, seedDoc));
            }

            if (!newlySeededIds.Contains(targetDoc.Id))
            {
                batch.Add(CosmosBatchOperation<RoomPhotoDocument>.Replace(targetDoc.Id, targetDoc, targetEtag));
            }

            if (promotedCover is not null && !newlySeededIds.Contains(promotedCover.Id))
            {
                batch.Add(CosmosBatchOperation<RoomPhotoDocument>.Replace(promotedCover.Id, promotedCover, promotedCoverEtag));
            }

            foreach (var invalidCover in remainingDocs.Where(d => d.IsCover && d.Is360 && !newlySeededIds.Contains(d.Id)))
            {
                var originalEtag = invalidCover.ETag;
                invalidCover.IsCover = false;
                batch.Add(CosmosBatchOperation<RoomPhotoDocument>.Replace(invalidCover.Id, invalidCover, originalEtag));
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

    public async Task RestorePendingDeletionAsync(
        string roomId,
        string photoId,
        bool restoreAsCover,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId) || string.IsNullOrWhiteSpace(photoId))
        {
            return;
        }

        await _dbContext.EnsureRoomPhotosContainerAsync(cancellationToken);

        var normalizedRoomId = roomId.Trim();
        var normalizedPhotoId = photoId.Trim();
        var stateId = BuildGalleryStateDocumentId(normalizedRoomId);

        for (var attempt = 1; attempt <= MaxConcurrencyRetries; attempt++)
        {
            var stateDoc = await _dbContext.RoomPhotos.ReadItemAsync(stateId, normalizedRoomId, cancellationToken);
            var targetDoc = await _dbContext.RoomPhotos.ReadItemAsync(normalizedPhotoId, normalizedRoomId, cancellationToken);
            if (targetDoc is null ||
                !targetDoc.IsDeleted ||
                string.Equals(targetDoc.DocumentType, RoomPhotoDocument.GalleryStateDocumentType, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var activeDocs = await GetActivePhotoDocumentsAsync(normalizedRoomId, cancellationToken);
            var shouldBeCover = restoreAsCover && !targetDoc.Is360;
            var targetEtag = targetDoc.ETag;

            targetDoc.IsDeleted = false;
            targetDoc.IsCover = shouldBeCover;

            var demotedCovers = new List<(RoomPhotoDocument Doc, string? OriginalEtag)>();
            if (shouldBeCover)
            {
                foreach (var activeDoc in activeDocs.Where(d => d.IsCover))
                {
                    var originalEtag = activeDoc.ETag;
                    activeDoc.IsCover = false;
                    demotedCovers.Add((activeDoc, originalEtag));
                }
            }

            var coverPhotoId = shouldBeCover
                ? targetDoc.Id
                : activeDocs.FirstOrDefault(d => d.IsCover && !d.Is360)?.Id;

            var updatedState = new RoomPhotoDocument
            {
                Id = stateId,
                RoomId = normalizedRoomId,
                DocumentType = RoomPhotoDocument.GalleryStateDocumentType,
                PhotoCount = activeDocs.Count + 1,
                NextDisplayOrder = Math.Max(
                    Math.Max(targetDoc.DisplayOrder + 1, activeDocs.Count == 0 ? 0 : activeDocs.Max(d => d.DisplayOrder) + 1),
                    stateDoc?.NextDisplayOrder ?? 0),
                CoverPhotoId = coverPhotoId,
                StateVersion = (stateDoc?.StateVersion ?? 0) + 1,
                MinStandardPhotosRequired = stateDoc?.MinStandardPhotosRequired ?? 0,
                LegacyUrlsMerged = stateDoc?.LegacyUrlsMerged ?? false,
                LastAppliedReplaceSyncId = stateDoc?.LastAppliedReplaceSyncId
            };

            var batch = new List<CosmosBatchOperation<RoomPhotoDocument>>
            {
                stateDoc is null
                    ? CosmosBatchOperation<RoomPhotoDocument>.Create(stateId, updatedState)
                    : CosmosBatchOperation<RoomPhotoDocument>.Replace(stateId, updatedState, stateDoc.ETag),
                CosmosBatchOperation<RoomPhotoDocument>.Replace(targetDoc.Id, targetDoc, targetEtag)
            };

            foreach (var (doc, originalEtag) in demotedCovers)
            {
                batch.Add(CosmosBatchOperation<RoomPhotoDocument>.Replace(doc.Id, doc, originalEtag));
            }

            try
            {
                await _dbContext.RoomPhotos.ExecuteTransactionalBatchAsync(normalizedRoomId, batch, cancellationToken);
                return;
            }
            catch (CosmosException ex) when (IsRetryableConcurrencyStatus(ex.StatusCode) && attempt < MaxConcurrencyRetries)
            {
                // Retry restoration with fresh ETags.
            }
        }
    }

    public async Task<GallerySnapshot> GetGallerySnapshotAsync(
        string roomId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return new GallerySnapshot(Array.Empty<RoomPhoto>(), 0, 0, LegacyUrlsMerged: false);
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
            StateVersion: stateDoc?.StateVersion ?? 0,
            MinStandardPhotosRequired: stateDoc?.MinStandardPhotosRequired ?? 0,
            LegacyUrlsMerged: stateDoc?.LegacyUrlsMerged ?? false,
            PendingReplaceSyncId: stateDoc?.PendingReplaceSyncId,
            LastAppliedReplaceSyncId: stateDoc?.LastAppliedReplaceSyncId);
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
            if (minStandardPhotosRequired <= 0 &&
                legacySeedPhotos is null &&
                normalizedCoverId is null &&
                HasActiveReplaceReservation(stateDoc))
            {
                if (stateDoc!.MinStandardPhotosRequired <= 0)
                {
                    var existingWhileReserved = await GetActivePhotoDocumentsAsync(normalizedRoomId, cancellationToken);
                    return new GallerySnapshot(
                        existingWhileReserved.Select(d => d.ToDomain()).ToList(),
                        stateDoc.StateVersion,
                        0,
                        stateDoc.LegacyUrlsMerged,
                        stateDoc.PendingReplaceSyncId,
                        stateDoc.LastAppliedReplaceSyncId);
                }

                // Clear the min-standard guard without disturbing the in-flight replace reservation
                // or StateVersion so an unpublished listing is never left locked to 3 standard photos
                // if the concurrent PUT fails and releases its reservation.
                var originalEtag = stateDoc.ETag;
                stateDoc.MinStandardPhotosRequired = 0;
                var clearGuardBatch = new List<CosmosBatchOperation<RoomPhotoDocument>>
                {
                    CosmosBatchOperation<RoomPhotoDocument>.Replace(stateId, stateDoc, originalEtag)
                };

                try
                {
                    await _dbContext.RoomPhotos.ExecuteTransactionalBatchAsync(normalizedRoomId, clearGuardBatch, cancellationToken);
                    var existingWhileReserved = await GetActivePhotoDocumentsAsync(normalizedRoomId, cancellationToken);
                    return new GallerySnapshot(
                        existingWhileReserved.Select(d => d.ToDomain()).ToList(),
                        stateDoc.StateVersion,
                        0,
                        stateDoc.LegacyUrlsMerged,
                        stateDoc.PendingReplaceSyncId,
                        stateDoc.LastAppliedReplaceSyncId);
                }
                catch (CosmosException ex) when (IsRetryableConcurrencyStatus(ex.StatusCode))
                {
                    if (attempt < MaxConcurrencyRetries)
                    {
                        continue;
                    }

                    throw new ConcurrencyConflictException(
                        $"Publication guard for room '{normalizedRoomId}' could not be updated due to concurrent updates.");
                }
            }

            EnsureNoActiveReplaceReservation(stateDoc, normalizedRoomId);
            var existingDocs = await GetActivePhotoDocumentsAsync(normalizedRoomId, cancellationToken);
            var (workingDocs, newlySeededDocs) = PrepareWorkingSet(stateDoc, existingDocs, legacySeedPhotos);
            var newlySeededIds = newlySeededDocs.Select(d => d.Id).ToHashSet(StringComparer.Ordinal);

            if (minStandardPhotosRequired <= 0 && stateDoc is null && workingDocs.Count == 0)
            {
                return new GallerySnapshot(Array.Empty<RoomPhoto>(), 0, 0, LegacyUrlsMerged: false);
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
                        if (!newlySeededIds.Contains(doc.Id))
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
                MinStandardPhotosRequired = Math.Max(0, minStandardPhotosRequired),
                LegacyUrlsMerged = (stateDoc?.LegacyUrlsMerged ?? false) || legacySeedPhotos is not null,
                LastAppliedReplaceSyncId = stateDoc?.LastAppliedReplaceSyncId
            };

            var batch = new List<CosmosBatchOperation<RoomPhotoDocument>>
            {
                stateDoc is null
                    ? CosmosBatchOperation<RoomPhotoDocument>.Create(stateId, updatedState)
                    : CosmosBatchOperation<RoomPhotoDocument>.Replace(stateId, updatedState, stateDoc.ETag)
            };

            foreach (var seedDoc in newlySeededDocs)
            {
                batch.Add(CosmosBatchOperation<RoomPhotoDocument>.Create(seedDoc.Id, seedDoc));
            }

            foreach (var (doc, originalEtag) in modifiedExistingDocs)
            {
                batch.Add(CosmosBatchOperation<RoomPhotoDocument>.Replace(doc.Id, doc, originalEtag));
            }

            try
            {
                await _dbContext.RoomPhotos.ExecuteTransactionalBatchAsync(normalizedRoomId, batch, cancellationToken);
                var ordered = workingDocs
                    .OrderBy(d => d.DisplayOrder)
                    .ThenBy(d => d.UploadedAtUtc)
                    .Select(d => d.ToDomain())
                    .ToList();
                return new GallerySnapshot(ordered, updatedState.StateVersion, updatedState.MinStandardPhotosRequired, updatedState.LegacyUrlsMerged, LastAppliedReplaceSyncId: updatedState.LastAppliedReplaceSyncId);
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

    public Task<GallerySnapshot> ReplaceGallerySnapshotAsync(
        string roomId,
        IReadOnlyList<RoomPhoto> photos,
        int minStandardPhotosRequired,
        CancellationToken cancellationToken = default) =>
        ReplaceGallerySnapshotAsync(roomId, photos, minStandardPhotosRequired, expectedStateVersion: null, reservationSyncId: null, cancellationToken);

    public Task<GallerySnapshot> ReplaceGallerySnapshotAsync(
        string roomId,
        IReadOnlyList<RoomPhoto> photos,
        int minStandardPhotosRequired,
        long? expectedStateVersion,
        CancellationToken cancellationToken = default) =>
        ReplaceGallerySnapshotAsync(roomId, photos, minStandardPhotosRequired, expectedStateVersion, reservationSyncId: null, cancellationToken);

    public async Task<GallerySnapshot> ReplaceGallerySnapshotAsync(
        string roomId,
        IReadOnlyList<RoomPhoto> photos,
        int minStandardPhotosRequired,
        long? expectedStateVersion,
        Guid? reservationSyncId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        ArgumentNullException.ThrowIfNull(photos);
        await _dbContext.EnsureRoomPhotosContainerAsync(cancellationToken);

        var normalizedRoomId = roomId.Trim();
        var stateId = BuildGalleryStateDocumentId(normalizedRoomId);
        var allowedSyncKey = reservationSyncId.HasValue ? reservationSyncId.Value.ToString("D") : null;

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
            EnsureNoActiveReplaceReservation(stateDoc, normalizedRoomId, allowedSyncKey);
            var currentStateVersion = stateDoc?.StateVersion ?? 0;
            if (expectedStateVersion.HasValue && currentStateVersion != expectedStateVersion.Value)
            {
                throw new ConcurrencyConflictException(
                    $"Room '{normalizedRoomId}' gallery was modified concurrently (expected version {expectedStateVersion.Value}, actual {currentStateVersion}). Reload and retry.");
            }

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
                StateVersion = currentStateVersion + 1,
                MinStandardPhotosRequired = Math.Max(0, minStandardPhotosRequired),
                LegacyUrlsMerged = true,
                PendingReplaceSyncId = null,
                PendingReplaceStartedAtUtc = null,
                LastAppliedReplaceSyncId = allowedSyncKey ?? stateDoc?.LastAppliedReplaceSyncId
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
                return new GallerySnapshot(
                    ordered,
                    updatedState.StateVersion,
                    updatedState.MinStandardPhotosRequired,
                    LegacyUrlsMerged: true,
                    PendingReplaceSyncId: null,
                    LastAppliedReplaceSyncId: updatedState.LastAppliedReplaceSyncId);
            }
            catch (CosmosException ex) when (IsRetryableConcurrencyStatus(ex.StatusCode))
            {
                if (expectedStateVersion.HasValue)
                {
                    throw new ConcurrencyConflictException(
                        $"Room '{normalizedRoomId}' gallery was modified concurrently while replacing the snapshot. Reload and retry.",
                        ex);
                }

                if (attempt < MaxConcurrencyRetries)
                {
                    continue;
                }

                throw new ConcurrencyConflictException(
                    $"Room '{normalizedRoomId}' gallery could not be replaced due to concurrent updates. Please retry.",
                    ex);
            }
        }

        throw new ConcurrencyConflictException(
            $"Room '{normalizedRoomId}' gallery could not be replaced due to concurrent updates. Please retry.");
    }

    public async Task ReserveGalleryReplaceAsync(
        string roomId,
        long expectedStateVersion,
        Guid reservationSyncId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        await _dbContext.EnsureRoomPhotosContainerAsync(cancellationToken);

        var normalizedRoomId = roomId.Trim();
        var stateId = BuildGalleryStateDocumentId(normalizedRoomId);
        var syncKey = reservationSyncId.ToString("D");

        var stateDoc = await _dbContext.RoomPhotos.ReadItemAsync(stateId, normalizedRoomId, cancellationToken);
        var currentStateVersion = stateDoc?.StateVersion ?? 0;
        if (currentStateVersion != expectedStateVersion)
        {
            throw new ConcurrencyConflictException(
                $"Room '{normalizedRoomId}' gallery was modified concurrently (expected version {expectedStateVersion}, actual {currentStateVersion}). Reload and retry.");
        }

        EnsureNoActiveReplaceReservation(stateDoc, normalizedRoomId, syncKey);

        // Preserve StateVersion, LegacyUrlsMerged, LastAppliedReplaceSyncId, and every photo document untouched until Room commits.
        var reservedState = new RoomPhotoDocument
        {
            Id = stateId,
            RoomId = normalizedRoomId,
            DocumentType = RoomPhotoDocument.GalleryStateDocumentType,
            PhotoCount = stateDoc?.PhotoCount ?? 0,
            NextDisplayOrder = stateDoc?.NextDisplayOrder ?? 0,
            CoverPhotoId = stateDoc?.CoverPhotoId,
            StateVersion = currentStateVersion,
            MinStandardPhotosRequired = stateDoc?.MinStandardPhotosRequired ?? 0,
            LegacyUrlsMerged = stateDoc?.LegacyUrlsMerged ?? false,
            PendingReplaceSyncId = syncKey,
            PendingReplaceStartedAtUtc = _timeProvider.GetUtcNow(),
            LastAppliedReplaceSyncId = stateDoc?.LastAppliedReplaceSyncId
        };

        var batch = new List<CosmosBatchOperation<RoomPhotoDocument>>
        {
            stateDoc is null
                ? CosmosBatchOperation<RoomPhotoDocument>.Create(stateId, reservedState)
                : CosmosBatchOperation<RoomPhotoDocument>.Replace(stateId, reservedState, stateDoc.ETag)
        };

        try
        {
            await _dbContext.RoomPhotos.ExecuteTransactionalBatchAsync(normalizedRoomId, batch, cancellationToken);
        }
        catch (CosmosException ex) when (IsRetryableConcurrencyStatus(ex.StatusCode))
        {
            throw new ConcurrencyConflictException(
                $"Room '{normalizedRoomId}' gallery was modified concurrently while preparing the update. Reload and retry.",
                ex);
        }
    }

    public async Task ReleaseGalleryReplaceReservationAsync(
        string roomId,
        Guid reservationSyncId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return;
        }

        await _dbContext.EnsureRoomPhotosContainerAsync(cancellationToken);
        var normalizedRoomId = roomId.Trim();
        var stateId = BuildGalleryStateDocumentId(normalizedRoomId);
        var syncKey = reservationSyncId.ToString("D");

        for (var attempt = 1; attempt <= MaxConcurrencyRetries; attempt++)
        {
            var stateDoc = await _dbContext.RoomPhotos.ReadItemAsync(stateId, normalizedRoomId, cancellationToken);
            if (stateDoc is null || !string.Equals(stateDoc.PendingReplaceSyncId, syncKey, StringComparison.Ordinal))
            {
                return;
            }

            var originalEtag = stateDoc.ETag;
            stateDoc.PendingReplaceSyncId = null;
            stateDoc.PendingReplaceStartedAtUtc = null;

            var batch = new List<CosmosBatchOperation<RoomPhotoDocument>>
            {
                CosmosBatchOperation<RoomPhotoDocument>.Replace(stateId, stateDoc, originalEtag)
            };

            try
            {
                await _dbContext.RoomPhotos.ExecuteTransactionalBatchAsync(normalizedRoomId, batch, cancellationToken);
                return;
            }
            catch (CosmosException ex) when (ex.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict)
            {
                if (attempt < MaxConcurrencyRetries)
                {
                    continue;
                }

                // Reservation already released or superseded.
                return;
            }
            catch (CosmosException ex) when (ex.StatusCode is HttpStatusCode.NotFound)
            {
                return;
            }
        }
    }

    private bool HasActiveReplaceReservation(RoomPhotoDocument? stateDoc, string? allowedSyncId = null)
    {
        if (stateDoc is null || string.IsNullOrWhiteSpace(stateDoc.PendingReplaceSyncId))
        {
            return false;
        }

        if (allowedSyncId is not null &&
            string.Equals(stateDoc.PendingReplaceSyncId, allowedSyncId, StringComparison.Ordinal))
        {
            return false;
        }

        return !stateDoc.PendingReplaceStartedAtUtc.HasValue ||
               (_timeProvider.GetUtcNow() - stateDoc.PendingReplaceStartedAtUtc.Value) < ReplaceReservationTtl;
    }

    private void EnsureNoActiveReplaceReservation(
        RoomPhotoDocument? stateDoc,
        string normalizedRoomId,
        string? allowedSyncId = null)
    {
        if (HasActiveReplaceReservation(stateDoc, allowedSyncId))
        {
            throw new ConcurrencyConflictException(
                $"Room '{normalizedRoomId}' gallery is currently being updated by another listing operation. Please retry.");
        }
    }

    private static (List<RoomPhotoDocument> WorkingDocs, List<RoomPhotoDocument> NewlySeededDocs) PrepareWorkingSet(
        RoomPhotoDocument? stateDoc,
        List<RoomPhotoDocument> existingDocs,
        IReadOnlyList<RoomPhoto>? legacySeedPhotos)
    {
        if (stateDoc?.LegacyUrlsMerged == true || legacySeedPhotos is null || legacySeedPhotos.Count == 0)
        {
            return (existingDocs, []);
        }

        var existingUrls = existingDocs
            .Where(d => !string.IsNullOrWhiteSpace(d.Url))
            .Select(d => d.Url.Trim())
            .ToHashSet(StringComparer.Ordinal);
        var existingIds = existingDocs
            .Select(d => d.Id)
            .ToHashSet(StringComparer.Ordinal);

        var missingLegacy = legacySeedPhotos
            .OrderBy(p => p.DisplayOrder)
            .ThenBy(p => p.UploadedAtUtc)
            .Where(p => !string.IsNullOrWhiteSpace(p.Url) &&
                        !existingUrls.Contains(p.Url.Trim()) &&
                        !existingIds.Contains(p.Id))
            .ToList();

        if (missingLegacy.Count == 0)
        {
            return (existingDocs, []);
        }

        var existingHasValidStandardCover = existingDocs.Any(d => d.IsCover && !d.Is360);
        var nextOrder = existingDocs.Count == 0
            ? 0
            : Math.Max(existingDocs.Max(d => d.DisplayOrder) + 1, stateDoc?.NextDisplayOrder ?? 0);

        var newlySeeded = new List<RoomPhotoDocument>(missingLegacy.Count);
        var assignedCover = existingHasValidStandardCover;
        foreach (var legacy in missingLegacy)
        {
            var doc = RoomPhotoDocument.FromDomain(legacy);
            doc.DisplayOrder = existingDocs.Count == 0 ? legacy.DisplayOrder : nextOrder++;
            if (existingHasValidStandardCover)
            {
                doc.IsCover = false;
            }
            else if (!doc.Is360 && doc.IsCover && !assignedCover)
            {
                assignedCover = true;
            }
            else
            {
                doc.IsCover = false;
            }

            newlySeeded.Add(doc);
        }

        if (!assignedCover)
        {
            var firstStandard = newlySeeded.FirstOrDefault(d => !d.Is360);
            if (firstStandard is not null)
            {
                firstStandard.IsCover = true;
            }
        }

        var workingDocs = existingDocs.Concat(newlySeeded).ToList();
        return (workingDocs, newlySeeded);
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
