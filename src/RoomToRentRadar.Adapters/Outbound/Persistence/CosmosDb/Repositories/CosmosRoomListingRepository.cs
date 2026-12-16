namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;

using System.Net;
using Microsoft.Azure.Cosmos;
using Microsoft.Azure.Cosmos.Spatial;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Configurations;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Mappings;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.Moderation;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Application.DTOs;
using ListingRoomStatus = RoomToRentRadar.Domain.Enums.RoomStatus;

public sealed class CosmosRoomListingRepository : IRoomListingRepository, IRoomListingSpatialSearch, IRoomListingVisibilityWriter
{
    private const int MaxWriteAttempts = 3;
    private const string UpsertOperation = "upsert";
    private const string DeleteOperation = "delete";
    public const string ModerationPublishOperation = "ModerationPublish";
    public const string HideOperation = "hide";
    private readonly Container _listingsContainer;
    private readonly Container _roomsContainer;
    private readonly Container _syncOutboxContainer;
    private readonly ILogger<CosmosRoomListingRepository> _logger;

    /// <summary>
    /// Cumulative Request Charge (RU) consumed by the most recent query operation.
    /// Useful for telemetry, diagnostics, and performance integration testing.
    /// </summary>
    public double LastRequestCharge { get; private set; }

    [ActivatorUtilitiesConstructor]
    public CosmosRoomListingRepository(
        CosmosClient cosmosClient,
        IOptions<CosmosDbOptions> options,
        ILogger<CosmosRoomListingRepository>? logger = null)
        : this(
            cosmosClient.GetContainer(options.Value.DatabaseName, options.Value.ContainerName),
            cosmosClient.GetContainer(options.Value.DatabaseName, options.Value.RoomsContainerName),
            cosmosClient.GetContainer(options.Value.DatabaseName, options.Value.RoomProjectionSyncOutboxContainerName),
            logger)
    {
    }

    public CosmosRoomListingRepository(
        Container listingsContainer,
        Container roomsContainer,
        Container syncOutboxContainer,
        ILogger<CosmosRoomListingRepository>? logger = null)
    {
        _listingsContainer = listingsContainer ?? throw new ArgumentNullException(nameof(listingsContainer));
        _roomsContainer = roomsContainer ?? throw new ArgumentNullException(nameof(roomsContainer));
        _syncOutboxContainer = syncOutboxContainer ?? throw new ArgumentNullException(nameof(syncOutboxContainer));
        _logger = logger ?? NullLogger<CosmosRoomListingRepository>.Instance;
    }

    public async Task<PagedResult<RoomListing>> GetAvailableVerifiedRoomsByCampusAsync(
        string campusId,
        GeoLocation campusLocation,
        int page,
        int pageSize,
        string sortBy,
        bool descending,
        CancellationToken cancellationToken = default)
    {
        var totalRu = 0.0;
        var filter = "c.campusId = @campusId AND c.status = @status AND c.verificationStatus != @rejectedStatus AND (c.verificationStatus = @verificationStatus OR c.isPublished = true) AND (NOT IS_DEFINED(c.isDeleted) OR c.isDeleted = false) AND (NOT IS_DEFINED(c.isRemoved) OR c.isRemoved = false)";
        var countDefinition = new QueryDefinition($"SELECT VALUE COUNT(1) FROM c WHERE {filter}")
            .WithParameter("@campusId", campusId)
            .WithParameter("@status", (int)ListingRoomStatus.Available)
            .WithParameter("@rejectedStatus", (int)VerificationStatus.Rejected)
            .WithParameter("@verificationStatus", (int)VerificationStatus.Verified);
        using var countIterator = _listingsContainer.GetItemQueryIterator<int>(countDefinition, requestOptions: new QueryRequestOptions
        {
            PartitionKey = new PartitionKey(campusId)
        });
        var totalCount = 0;
        if (countIterator.HasMoreResults)
        {
            var countPage = await countIterator.ReadNextAsync(cancellationToken);
            totalRu += countPage.RequestCharge;
            totalCount = countPage.FirstOrDefault();
        }

        var direction = descending ? "DESC" : "ASC";
        // NOTE ON PAGINATION STABILITY & COSMOS DB SPATIAL LIMITATION:
        // 1. For "price" and "area", queries include "c.id" as an explicit secondary tie-breaker in SQL
        //    (backed by Composite Indexes), guaranteeing 100% strict deterministic pagination across all pages.
        // 2. For "distance", the Azure Cosmos DB SQL Engine explicitly disallows combining ST_DISTANCE with any
        //    other properties in the ORDER BY clause. Attempting 'ORDER BY ST_DISTANCE(...), c.id' throws
        //    runtime BadRequestException: "Queries that have an ST_DISTANCE expression in the ORDER BY clause
        //    cannot contain any other properties in the ORDER BY clause."
        //    Consequently, distance sorting relies natively on Cosmos DB spatial indexing order.
        //    For high-concurrency infinite scroll with large clusters of duplicate coordinates,
        //    a cursor-based Continuation Token endpoint is recommended as a future enhancement.
        var (orderByClause, requiresLocationParam) = sortBy switch
        {
            "price" => ($"ORDER BY c.monthlyRentAmount {direction}, c.id {direction}", false),
            "area" => ($"ORDER BY c.areaSquareMeters {direction}, c.id {direction}", false),
            _ => ($"ORDER BY ST_DISTANCE(c.location, @campusLocation) {direction}", true)
        };

        var offset = checked((long)(page - 1) * pageSize);
        var queryDefinition = new QueryDefinition(
            $"SELECT * FROM c WHERE {filter} {orderByClause} OFFSET @offset LIMIT @limit")
            .WithParameter("@campusId", campusId)
            .WithParameter("@status", (int)ListingRoomStatus.Available)
            .WithParameter("@rejectedStatus", (int)VerificationStatus.Rejected)
            .WithParameter("@verificationStatus", (int)VerificationStatus.Verified)
            .WithParameter("@offset", offset)
            .WithParameter("@limit", pageSize);
        if (requiresLocationParam)
        {
            queryDefinition = queryDefinition.WithParameter("@campusLocation", new Point(campusLocation.Longitude, campusLocation.Latitude));
        }

        var queryOptions = new QueryRequestOptions
        {
            PartitionKey = new PartitionKey(campusId)
        };

        using var iterator = _listingsContainer.GetItemQueryIterator<RoomListingDocument>(queryDefinition, requestOptions: queryOptions);
        var results = new List<RoomListing>(pageSize);

        while (iterator.HasMoreResults)
        {
            var response = await iterator.ReadNextAsync(cancellationToken);
            totalRu += response.RequestCharge;
            foreach (var doc in response)
            {
                results.Add(doc.ToDomain());
            }
        }

        LastRequestCharge = totalRu;
        return new PagedResult<RoomListing>(results, page, pageSize, totalCount);
    }

    public Task<IReadOnlyList<string>> HideAsync(string roomId, CancellationToken cancellationToken = default) =>
        HideAsync(roomId, maximumProjectionVersion: null, cancellationToken);

    private async Task<IReadOnlyList<string>> HideAsync(
        string roomId,
        long? maximumProjectionVersion,
        CancellationToken cancellationToken,
        long? stampProjectionVersion = null,
        string? ensureTombstoneCampusId = null,
        bool markAsRemoved = false,
        IReadOnlyList<string>? additionalTombstoneCampusIds = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        const string activeProjection = "(NOT IS_DEFINED(c.isDeleted) OR c.isDeleted = false)";
        var patchFilter = $"FROM c WHERE {activeProjection}";
        if (maximumProjectionVersion is long version)
        {
            patchFilter += FormattableString.Invariant(
                $" AND (NOT IS_DEFINED(c.projectionVersion) OR c.projectionVersion <= {version})");
        }
        var query = new QueryDefinition($"SELECT VALUE c.campusId FROM c WHERE c.id = @id AND {activeProjection}")
            .WithParameter("@id", roomId);
        var existingCampusIds = new HashSet<string>(StringComparer.Ordinal);
        using var iterator = _listingsContainer.GetItemQueryIterator<string>(query);

        while (iterator.HasMoreResults)
        {
            var page = await iterator.ReadNextAsync(cancellationToken);
            foreach (var cid in page)
            {
                if (!string.IsNullOrWhiteSpace(cid))
                {
                    existingCampusIds.Add(cid.Trim());
                }
            }
        }

        var patchOps = new List<PatchOperation>
        {
            PatchOperation.Set("/status", (int)ListingRoomStatus.Hidden),
            PatchOperation.Set("/verificationStatus", (int)VerificationStatus.Unverified),
            PatchOperation.Set("/isPublished", false)
        };
        if (stampProjectionVersion.HasValue)
        {
            patchOps.Add(PatchOperation.Set("/projectionVersion", stampProjectionVersion.Value));
        }
        if (markAsRemoved)
        {
            patchOps.Add(PatchOperation.Set("/isRemoved", true));
        }

        var campusesNeedingTombstone = new HashSet<string>(StringComparer.Ordinal);
        var affectedCampuses = new HashSet<string>(existingCampusIds, StringComparer.Ordinal);

        if (stampProjectionVersion.HasValue)
        {
            if (!string.IsNullOrWhiteSpace(ensureTombstoneCampusId))
            {
                var trimmedCampus = ensureTombstoneCampusId.Trim();
                if (!existingCampusIds.Contains(trimmedCampus))
                {
                    campusesNeedingTombstone.Add(trimmedCampus);
                }
            }

            if (additionalTombstoneCampusIds is not null)
            {
                foreach (var previousCampusId in additionalTombstoneCampusIds)
                {
                    if (!string.IsNullOrWhiteSpace(previousCampusId))
                    {
                        var trimmedPrev = previousCampusId.Trim();
                        if (!existingCampusIds.Contains(trimmedPrev))
                        {
                            campusesNeedingTombstone.Add(trimmedPrev);
                        }
                    }
                }
            }
        }

        foreach (var campusId in existingCampusIds)
        {
            try
            {
                await ExecuteWriteAsync(roomId, "hide-listing-projection", () =>
                    _listingsContainer.PatchItemAsync<RoomListingDocument>(
                        roomId, new PartitionKey(campusId), patchOps,
                        new PatchItemRequestOptions
                        {
                            FilterPredicate = patchFilter,
                            EnableContentResponseOnWrite = false
                        },
                        cancellationToken), cancellationToken);
            }
            catch (CosmosException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.PreconditionFailed)
            {
                if (markAsRemoved && stampProjectionVersion.HasValue)
                {
                    // For removed listings, fall back to CAS tombstone upsert so a concurrent writer
                    // cannot leave a visible projection or bypass the removed tombstone fence.
                    campusesNeedingTombstone.Add(campusId);
                }
                // Otherwise a missing, deleted or newer projection doesn't need to be hidden by this request.
            }
        }

        foreach (var campusId in campusesNeedingTombstone)
        {
            await UpsertHiddenTombstoneAsync(
                roomId,
                campusId,
                stampProjectionVersion!.Value,
                markAsRemoved,
                cancellationToken);
            affectedCampuses.Add(campusId);
        }

        return affectedCampuses.ToList();
    }

    private async Task UpsertHiddenTombstoneAsync(
        string roomId,
        string campusId,
        long projectionVersion,
        bool markAsRemoved,
        CancellationToken cancellationToken)
    {
        var partitionKey = new PartitionKey(campusId);
        for (var attempt = 1; attempt <= MaxWriteAttempts; attempt++)
        {
            var existing = await ReadOrNullAsync<RoomListingDocument>(_listingsContainer, roomId, partitionKey, cancellationToken);
            try
            {
                if (existing is null)
                {
                    var tombstone = new RoomListingDocument
                    {
                        Id = roomId,
                        CampusId = campusId,
                        Status = (int)ListingRoomStatus.Hidden,
                        VerificationStatus = (int)VerificationStatus.Unverified,
                        IsPublished = false,
                        IsDeleted = false,
                        IsRemoved = markAsRemoved,
                        ProjectionVersion = projectionVersion
                    };
                    await ExecuteWriteAsync(
                        roomId,
                        "create-hidden-projection-tombstone",
                        () => _listingsContainer.CreateItemAsync(tombstone, partitionKey, cancellationToken: cancellationToken),
                        cancellationToken);
                    return;
                }

                if (!markAsRemoved && existing.ProjectionVersion > projectionVersion)
                {
                    return;
                }

                if (existing.Status == (int)ListingRoomStatus.Hidden &&
                    existing.VerificationStatus == (int)VerificationStatus.Unverified &&
                    !existing.IsPublished &&
                    (!markAsRemoved || existing.IsRemoved) &&
                    existing.ProjectionVersion >= projectionVersion)
                {
                    return;
                }

                existing.Status = (int)ListingRoomStatus.Hidden;
                existing.VerificationStatus = (int)VerificationStatus.Unverified;
                existing.IsPublished = false;
                if (markAsRemoved)
                {
                    existing.IsRemoved = true;
                }
                existing.ProjectionVersion = Math.Max(existing.ProjectionVersion, projectionVersion);

                await ExecuteWriteAsync(
                    roomId,
                    "replace-hidden-projection-tombstone",
                    () => _listingsContainer.ReplaceItemAsync(
                        existing,
                        roomId,
                        partitionKey,
                        new ItemRequestOptions { IfMatchEtag = existing.ETag },
                        cancellationToken),
                    cancellationToken);
                return;
            }
            catch (CosmosException ex) when (
                (ex.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed or HttpStatusCode.NotFound) &&
                attempt < MaxWriteAttempts)
            {
                _logger.LogInformation(
                    "Projection changed concurrently while writing hidden tombstone for room {RoomId} in campus {CampusId}; retrying CAS attempt {Attempt}.",
                    roomId,
                    campusId,
                    attempt);
            }
        }

        throw new InvalidOperationException(
            $"Could not write hidden projection tombstone for room '{roomId}' in campus '{campusId}'.");
    }

    public async Task ReconcilePendingVisibilityAsync(
        IRoomListingCacheInvalidator cacheInvalidator, CancellationToken cancellationToken = default)
    {
        var query = new QueryDefinition(
                "SELECT c.id, c.campusId, c.projectionVersion, c.pendingVisibilitySyncId, c.moderationStatus FROM c " +
                "WHERE IS_STRING(c.pendingVisibilitySyncId) " +
                "AND ((c.status = @pending AND c.isVerified = false AND (NOT IS_DEFINED(c.isPublished) OR c.isPublished = false)) " +
                "OR c.moderationStatus = @rejected OR c.moderationStatus = @unpublished OR c.moderationStatus = @removed) " +
                "AND (NOT IS_DEFINED(c.isDeleted) OR c.isDeleted = false)")
            .WithParameter("@pending", (int)RoomToRentRadar.Domain.Entities.RoomStatus.Pending)
            .WithParameter("@rejected", (int)ModerationStatus.Rejected)
            .WithParameter("@unpublished", (int)ModerationStatus.Unpublished)
            .WithParameter("@removed", (int)ModerationStatus.Removed);
        using var iterator = _roomsContainer.GetItemQueryIterator<RoomDocument>(
            query, requestOptions: new QueryRequestOptions { MaxItemCount = 100 });

        while (iterator.HasMoreResults)
        {
            var page = await iterator.ReadNextAsync(cancellationToken);
            foreach (var room in page)
            {
                if (room.PendingVisibilitySyncId is not Guid syncId)
                {
                    continue;
                }

                try
                {
                    var campusIds = room.ModerationStatus == (int)ModerationStatus.Removed
                        ? await HideRemovedRoomAsync(room.ToDomain(), syncId, cancellationToken)
                        : await HideAsync(room.Id, room.ProjectionVersion, cancellationToken);
                    var campusesToInvalidate = new HashSet<string>(
                        campusIds.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()),
                        StringComparer.Ordinal);
                    if (!string.IsNullOrWhiteSpace(room.CampusId))
                    {
                        campusesToInvalidate.Add(room.CampusId.Trim());
                    }

                    foreach (var campusId in campusesToInvalidate)
                    {
                        await cacheInvalidator.InvalidateCampusAsync(campusId, cancellationToken);
                    }

                    await CompleteVisibilitySyncAsync(room.Id, syncId, cancellationToken);
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    _logger.LogWarning(ex, "Could not synchronize visibility for room {RoomId}; it will be retried.", room.Id);
                }
            }
        }
    }

    public async Task<IReadOnlyList<string>> HideRemovedRoomAsync(
        Room room,
        Guid? syncId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(room);

        var currentDetail = await ReadDetailOrNullAsync(room.Id, cancellationToken);
        if (currentDetail is null || currentDetail.IsDeleted)
        {
            return Array.Empty<string>();
        }

        if (currentDetail.ToDomain().IsDisplayable ||
            currentDetail.ModerationStatus != (int)ModerationStatus.Removed)
        {
            return Array.Empty<string>();
        }

        if (syncId.HasValue && currentDetail.PendingVisibilitySyncId != syncId.Value)
        {
            return Array.Empty<string>();
        }

        var campusId = !string.IsNullOrWhiteSpace(currentDetail.CampusId)
            ? currentDetail.CampusId.Trim()
            : room.CampusId?.Trim() ?? string.Empty;

        var intent = await CreateOrGetHideIntentAsync(
            room.Id,
            campusId,
            currentDetail.ProjectionVersion,
            syncId,
            cancellationToken);

        var hiddenCampuses = await HideAsync(
            intent.RoomId,
            intent.Sequence,
            cancellationToken,
            stampProjectionVersion: intent.Sequence,
            ensureTombstoneCampusId: campusId,
            markAsRemoved: true,
            additionalTombstoneCampusIds: intent.PreviousCampusIds);

        await StampRemovedProjectionVersionAsync(intent.RoomId, intent.Sequence, cancellationToken);

        await CompleteIntentAsync(intent, cancellationToken);

        var affectedCampuses = new HashSet<string>(
            hiddenCampuses.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()),
            StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(campusId))
        {
            affectedCampuses.Add(campusId);
        }

        return affectedCampuses.ToList();
    }

    private async Task StampRemovedProjectionVersionAsync(
        string roomId,
        long sequence,
        CancellationToken cancellationToken)
    {
        // Monotonically advance ProjectionVersion on the authoritative RoomDocument so older publish intents are fenced out.
        var versionGuard = FormattableString.Invariant(
            $"FROM c WHERE NOT IS_DEFINED(c.projectionVersion) OR c.projectionVersion <= {sequence}");
        try
        {
            await ExecuteWriteAsync(roomId, "stamp-removed-projection-version", () =>
                _roomsContainer.PatchItemAsync<RoomDocument>(
                    roomId,
                    new PartitionKey(roomId),
                    [PatchOperation.Set("/projectionVersion", sequence)],
                    new PatchItemRequestOptions
                    {
                        FilterPredicate = versionGuard,
                        EnableContentResponseOnWrite = false
                    },
                    cancellationToken), cancellationToken);
        }
        catch (CosmosException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.PreconditionFailed)
        {
            // A higher projectionVersion is already stamped or room was deleted.
        }
    }

    public async Task MarkReportsReconciledAsync(string roomId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return;
        }

        var trimmedId = roomId.Trim();
        try
        {
            await ExecuteWriteAsync(trimmedId, "mark-reports-reconciled", () =>
                _roomsContainer.PatchItemAsync<RoomDocument>(
                    trimmedId,
                    new PartitionKey(trimmedId),
                    [PatchOperation.Set("/reportsReconciled", true)],
                    new PatchItemRequestOptions
                    {
                        FilterPredicate = $"FROM c WHERE c.moderationStatus = {(int)ModerationStatus.Removed}",
                        EnableContentResponseOnWrite = false
                    },
                    cancellationToken), cancellationToken);
        }
        catch (CosmosException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.PreconditionFailed)
        {
            // Room was deleted or is no longer in Removed status.
        }
    }

    public async Task ReconcileRemovedRoomReportsAsync(
        IListingReportRepository reportRepository,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reportRepository);

        var processedRoomIds = new HashSet<string>(StringComparer.Ordinal);

        // Pass A: Reconcile removed rooms whose reportsReconciled flag is missing or false.
        var query = new QueryDefinition(
                "SELECT c.id, c.removedByAdminId, c.removedAtUtc, c.removalReason, c.moderatedBy, c.moderatedAt FROM c " +
                "WHERE c.moderationStatus = @removed " +
                "AND (NOT IS_DEFINED(c.reportsReconciled) OR c.reportsReconciled = false) " +
                "AND (NOT IS_DEFINED(c.isDeleted) OR c.isDeleted = false)")
            .WithParameter("@removed", (int)ModerationStatus.Removed);

        using var iterator = _roomsContainer.GetItemQueryIterator<RoomDocument>(
            query,
            requestOptions: new QueryRequestOptions { MaxItemCount = 100 });

        if (iterator is not null)
        {
            while (iterator.HasMoreResults)
            {
                var page = await iterator.ReadNextAsync(cancellationToken);
                foreach (var roomDoc in page)
                {
                    if (string.IsNullOrWhiteSpace(roomDoc.Id))
                    {
                        continue;
                    }

                    var trimmedRoomId = roomDoc.Id.Trim();
                    processedRoomIds.Add(trimmedRoomId);

                    try
                    {
                        var adminId = roomDoc.RemovedByAdminId ?? roomDoc.ModeratedBy ?? RemovedListingReportCloser.SystemReconcilerAdminId;
                        var reviewedAtUtc = roomDoc.RemovedAtUtc ?? roomDoc.ModeratedAt ?? DateTimeOffset.UtcNow;

                        await RemovedListingReportCloser.CloseOpenReportsAsync(
                            reportRepository,
                            trimmedRoomId,
                            adminId,
                            roomDoc.RemovalReason,
                            reviewedAtUtc,
                            cancellationToken: cancellationToken);

                        await MarkReportsReconciledAsync(trimmedRoomId, cancellationToken);
                    }
                    catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                    {
                        _logger.LogWarning(
                            ex,
                            "Could not reconcile open listing reports for removed room {RoomId}; it will be retried.",
                            trimmedRoomId);
                    }
                }
            }
        }

        // Pass B: Sweep any remaining rooms that still have open (Pending / InReview) reports.
        // Do NOT treat reportsReconciled = true as terminal so late/concurrent TOCTOU or post-crash
        // reports submitted against an already-removed room are always closed automatically.
        IReadOnlyList<string> openReportRoomIds;
        try
        {
            openReportRoomIds = await reportRepository.GetRoomIdsWithOpenReportsAsync(cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Could not query rooms with open listing reports for removed-room sweep; it will be retried.");
            return;
        }

        foreach (var rawRoomId in openReportRoomIds)
        {
            if (string.IsNullOrWhiteSpace(rawRoomId))
            {
                continue;
            }

            var trimmedRoomId = rawRoomId.Trim();
            if (!processedRoomIds.Add(trimmedRoomId))
            {
                continue;
            }

            try
            {
                var roomDoc = await ReadDetailOrNullAsync(trimmedRoomId, cancellationToken);
                if (roomDoc is null ||
                    (!roomDoc.IsDeleted && roomDoc.ModerationStatus != (int)ModerationStatus.Removed))
                {
                    continue;
                }

                var adminId = roomDoc.RemovedByAdminId ?? roomDoc.ModeratedBy ?? RemovedListingReportCloser.SystemReconcilerAdminId;
                var reviewedAtUtc = roomDoc.RemovedAtUtc ?? roomDoc.ModeratedAt ?? DateTimeOffset.UtcNow;

                await RemovedListingReportCloser.CloseOpenReportsAsync(
                    reportRepository,
                    trimmedRoomId,
                    adminId,
                    roomDoc.RemovalReason,
                    reviewedAtUtc,
                    cancellationToken: cancellationToken);

                if (!roomDoc.IsDeleted && roomDoc.ReportsReconciled != true)
                {
                    await MarkReportsReconciledAsync(trimmedRoomId, cancellationToken);
                }
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(
                    ex,
                    "Could not reconcile lingering open listing reports for removed room {RoomId}; it will be retried.",
                    trimmedRoomId);
            }
        }
    }

    public async Task<IReadOnlyList<string>> HideRejectedRoomAsync(
        Room room,
        Guid? syncId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(room);

        var currentDetail = await ReadDetailOrNullAsync(room.Id, cancellationToken);
        if (currentDetail is null || currentDetail.IsDeleted)
        {
            return Array.Empty<string>();
        }

        // Guard against delayed rejection hiding a room that is currently displayable (re-approved or published).
        if (currentDetail.ToDomain().IsDisplayable)
        {
            return Array.Empty<string>();
        }

        if (syncId.HasValue && currentDetail.PendingVisibilitySyncId != syncId.Value)
        {
            return Array.Empty<string>();
        }

        return await HideAsync(room.Id, currentDetail.ProjectionVersion, cancellationToken);
    }

    public Task<IReadOnlyList<string>> PublishAsync(
        Room room,
        Guid? syncId = null,
        CancellationToken cancellationToken = default) =>
        PublishApprovedRoomAsync(room, syncId, cancellationToken);

    public async Task<IReadOnlyList<string>> PublishApprovedRoomAsync(
        Room room,
        Guid? syncId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(room);

        // Version/intent guard: verify the authoritative Room document has not been
        // concurrently edited back to Pending, Unpublished, or Rejected before publishing.
        var currentDetail = await ReadDetailOrNullAsync(room.Id, cancellationToken);
        if (!IsEligibleForPublication(currentDetail, syncId))
        {
            return Array.Empty<string>();
        }

        var authoritativeRoom = currentDetail!.ToDomain();
        var listing = RoomListing.TryCreateFromRoom(authoritativeRoom);
        if (listing is null)
        {
            throw new InvalidOperationException(
                $"Published room '{authoritativeRoom.Id}' is missing required fields to build a public listing projection.");
        }

        var doc = listing.ToDocument();
        var intent = await CreateOrGetModerationPublishIntentAsync(
            listing.Id,
            doc.CampusId,
            doc,
            currentDetail.ProjectionVersion,
            syncId,
            cancellationToken);

        // If a concurrent worker already transitioned this same syncId into compensation HideOperation,
        // complete the hide compensation instead of publishing stale data.
        if (string.Equals(intent.Operation, HideOperation, StringComparison.Ordinal))
        {
            return await ExecuteCompensationHideIntentAsync(intent, cancellationToken);
        }

        return await ExecuteModerationPublishIntentAsync(intent, cancellationToken);
    }

    private static bool IsEligibleForPublication(RoomDocument? detail, Guid? syncId)
    {
        if (detail is null ||
            detail.IsDeleted ||
            detail.RequiresAdminApproval ||
            detail.Status != (int)RoomToRentRadar.Domain.Entities.RoomStatus.Available ||
            detail.ModerationStatus == (int)ModerationStatus.Rejected ||
            detail.ModerationStatus == (int)ModerationStatus.Unpublished ||
            detail.ModerationStatus == (int)ModerationStatus.Removed)
        {
            return false;
        }

        if (!detail.IsVerified && !detail.IsPublished)
        {
            return false;
        }

        if (syncId.HasValue && detail.PendingPublicationSyncId != syncId.Value)
        {
            return false;
        }

        return true;
    }

    private async Task<IReadOnlyList<string>> ExecuteModerationPublishIntentAsync(
        RoomProjectionSyncDocument intent,
        CancellationToken cancellationToken)
    {
        if (intent.Listing is null)
        {
            _logger.LogError(
                "Cannot execute moderation publish intent {IntentId} for room {RoomId} because its listing snapshot is missing.",
                intent.Id,
                intent.RoomId);
            return Array.Empty<string>();
        }

        var doc = intent.Listing;
        await WriteProjectionIfNewerAsync(_listingsContainer, doc, doc.Id, new PartitionKey(doc.CampusId), intent.Sequence, cancellationToken);

        var affectedCampuses = new HashSet<string>(StringComparer.Ordinal) { doc.CampusId };
        if (intent.PreviousCampusIds is not null)
        {
            foreach (var previousCampusId in intent.PreviousCampusIds)
            {
                if (!string.IsNullOrWhiteSpace(previousCampusId) &&
                    !string.Equals(previousCampusId, doc.CampusId, StringComparison.Ordinal))
                {
                    await DeleteProjectionIfNotNewerAsync(
                        _listingsContainer,
                        new RoomListingDocument { Id = doc.Id, CampusId = previousCampusId },
                        doc.Id,
                        new PartitionKey(previousCampusId),
                        intent.Sequence,
                        cancellationToken);
                    affectedCampuses.Add(previousCampusId);
                }
            }
        }

        // Conditionally stamp the outbox sequence onto the authoritative RoomDocument only if:
        // 1) the publication syncId & publicly displayable state are still active, AND
        // 2) ProjectionVersion is strictly monotonic (never regresses a higher sequence).
        var versionGuard = FormattableString.Invariant(
            $"(NOT IS_DEFINED(c.projectionVersion) OR c.projectionVersion <= {intent.Sequence})");
        var visibilityGuard =
            $"c.status = {(int)RoomToRentRadar.Domain.Entities.RoomStatus.Available} " +
            $"AND (NOT IS_DEFINED(c.moderationStatus) OR (c.moderationStatus != {(int)ModerationStatus.Rejected} AND c.moderationStatus != {(int)ModerationStatus.Unpublished} AND c.moderationStatus != {(int)ModerationStatus.Removed})) " +
            "AND (c.isVerified = true OR c.isPublished = true) " +
            "AND (NOT IS_DEFINED(c.isDeleted) OR c.isDeleted = false)";
        var filterPredicate = intent.SyncId.HasValue
            ? $"FROM c WHERE c.pendingPublicationSyncId = \"{intent.SyncId.Value:D}\" AND {visibilityGuard} AND {versionGuard}"
            : $"FROM c WHERE {visibilityGuard} AND {versionGuard}";

        try
        {
            await ExecuteWriteAsync(intent.RoomId, "stamp-approved-projection-version", () =>
                _roomsContainer.PatchItemAsync<RoomDocument>(
                    intent.RoomId,
                    new PartitionKey(intent.RoomId),
                    [PatchOperation.Set("/projectionVersion", intent.Sequence)],
                    new PatchItemRequestOptions
                    {
                        FilterPredicate = filterPredicate,
                        EnableContentResponseOnWrite = false
                    },
                    cancellationToken), cancellationToken);
        }
        catch (CosmosException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.PreconditionFailed)
        {
            // Distinguish between a monotonic version guard (a newer sequence already won for this still-displayable room)
            // vs an actual state supersede (landlord unpublished, admin rejected, or deleted).
            var latestDetail = await ReadDetailOrNullAsync(intent.RoomId, cancellationToken);
            if (IsEligibleForPublication(latestDetail, syncId: null) &&
                latestDetail!.ProjectionVersion > intent.Sequence)
            {
                _logger.LogInformation(
                    "Moderation publish intent sequence {Sequence} for room {RoomId} was already superseded by newer projectionVersion {CurrentVersion}; preserving newer approval.",
                    intent.Sequence,
                    intent.RoomId,
                    latestDetail.ProjectionVersion);
                await CompleteIntentAsync(intent, cancellationToken);
                return affectedCampuses.ToList();
            }

            _logger.LogInformation(
                "Approval publication intent {SyncId} for room {RoomId} was superseded concurrently; persisting durable compensation HideOperation.",
                intent.SyncId,
                intent.RoomId);

            // Persist durable compensation HideOperation BEFORE hiding, and only mark Completed AFTER HideAsync succeeds.
            var hideIntent = await TransitionIntentToHideAsync(intent, cancellationToken);
            var hiddenCampuses = await ExecuteCompensationHideIntentAsync(hideIntent, cancellationToken, latestDetail);
            affectedCampuses.UnionWith(hiddenCampuses);
            return affectedCampuses.ToList();
        }

        await CompleteIntentAsync(intent, cancellationToken);
        return affectedCampuses.ToList();
    }

    private async Task<IReadOnlyList<string>> ExecuteCompensationHideIntentAsync(
        RoomProjectionSyncDocument hideIntent,
        CancellationToken cancellationToken,
        RoomDocument? authoritativeDetail = null)
    {
        var currentDetail = authoritativeDetail ?? await ReadDetailOrNullAsync(hideIntent.RoomId, cancellationToken);
        if (currentDetail?.ModerationStatus == (int)ModerationStatus.Removed)
        {
            var campusId = !string.IsNullOrWhiteSpace(hideIntent.CampusId)
                ? hideIntent.CampusId.Trim()
                : currentDetail.CampusId?.Trim();

            var removedCampuses = await HideAsync(
                hideIntent.RoomId,
                hideIntent.Sequence,
                cancellationToken,
                stampProjectionVersion: hideIntent.Sequence,
                ensureTombstoneCampusId: campusId,
                markAsRemoved: true,
                additionalTombstoneCampusIds: hideIntent.PreviousCampusIds);

            await StampRemovedProjectionVersionAsync(hideIntent.RoomId, hideIntent.Sequence, cancellationToken);
            await CompleteIntentAsync(hideIntent, cancellationToken);

            var affected = new HashSet<string>(
                removedCampuses.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()),
                StringComparer.Ordinal);
            if (!string.IsNullOrWhiteSpace(campusId))
            {
                affected.Add(campusId);
            }

            return affected.ToList();
        }

        var hiddenCampuses = await HideAsync(hideIntent.RoomId, hideIntent.Sequence, cancellationToken);
        await CompleteIntentAsync(hideIntent, cancellationToken);
        return hiddenCampuses;
    }

    public async Task ReconcilePendingPublicationsAsync(
        IRoomListingCacheInvalidator cacheInvalidator,
        CancellationToken cancellationToken = default)
    {
        var query = new QueryDefinition(
                "SELECT * FROM c " +
                "WHERE IS_STRING(c.pendingPublicationSyncId) AND c.status = @available " +
                "AND (NOT IS_DEFINED(c.moderationStatus) OR (c.moderationStatus != @rejected AND c.moderationStatus != @unpublished AND c.moderationStatus != @removed)) " +
                "AND (c.isVerified = true OR c.isPublished = true) " +
                "AND (NOT IS_DEFINED(c.isDeleted) OR c.isDeleted = false)")
            .WithParameter("@available", (int)RoomToRentRadar.Domain.Entities.RoomStatus.Available)
            .WithParameter("@rejected", (int)ModerationStatus.Rejected)
            .WithParameter("@unpublished", (int)ModerationStatus.Unpublished)
            .WithParameter("@removed", (int)ModerationStatus.Removed);

        using var iterator = _roomsContainer.GetItemQueryIterator<RoomDocument>(
            query,
            requestOptions: new QueryRequestOptions { MaxItemCount = 100 });

        while (iterator.HasMoreResults)
        {
            var page = await iterator.ReadNextAsync(cancellationToken);
            foreach (var roomDoc in page)
            {
                if (roomDoc.PendingPublicationSyncId is not Guid syncId)
                {
                    continue;
                }

                try
                {
                    var campusIds = await PublishApprovedRoomAsync(roomDoc.ToDomain(), syncId, cancellationToken);
                    foreach (var campusId in campusIds)
                    {
                        await cacheInvalidator.InvalidateCampusAsync(campusId, cancellationToken);
                    }

                    await CompletePublicationSyncAsync(roomDoc.Id, syncId, cancellationToken);
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    _logger.LogWarning(ex, "Could not synchronize approved publication for room {RoomId}; it will be retried.", roomDoc.Id);
                }
            }
        }
    }

    Task IRoomListingVisibilityWriter.CompletePublicationSyncAsync(string roomId, Guid? syncId, CancellationToken cancellationToken) =>
        syncId.HasValue && !string.IsNullOrWhiteSpace(roomId)
            ? CompletePublicationSyncAsync(roomId, syncId.Value, cancellationToken)
            : Task.CompletedTask;

    Task IRoomListingVisibilityWriter.CompleteVisibilitySyncAsync(string roomId, Guid? syncId, CancellationToken cancellationToken) =>
        syncId.HasValue && !string.IsNullOrWhiteSpace(roomId)
            ? CompleteVisibilitySyncAsync(roomId, syncId.Value, cancellationToken)
            : Task.CompletedTask;

    public async Task CompletePublicationSyncAsync(string roomId, Guid syncId, CancellationToken cancellationToken = default)
    {
        try
        {
            await ExecuteWriteAsync(roomId, "complete-publication-sync", () =>
                _roomsContainer.PatchItemAsync<RoomDocument>(
                    roomId,
                    new PartitionKey(roomId),
                    [PatchOperation.Remove("/pendingPublicationSyncId")],
                    new PatchItemRequestOptions
                    {
                        FilterPredicate = $"FROM c WHERE c.pendingPublicationSyncId = \"{syncId:D}\"",
                        EnableContentResponseOnWrite = false
                    },
                    cancellationToken), cancellationToken);
        }
        catch (CosmosException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.PreconditionFailed)
        {
            // The detail was removed or this intent was superseded.
        }
    }

    public async Task CompleteVisibilitySyncAsync(string roomId, Guid syncId, CancellationToken cancellationToken = default)
    {
        try
        {
            await ExecuteWriteAsync(roomId, "complete-visibility-sync", () =>
                _roomsContainer.PatchItemAsync<RoomDocument>(
                    roomId, new PartitionKey(roomId), [PatchOperation.Remove("/pendingVisibilitySyncId")],
                    new PatchItemRequestOptions
                    {
                        // A concurrent save may have queued a different visibility change.
                        FilterPredicate = $"FROM c WHERE c.pendingVisibilitySyncId = \"{syncId:D}\"",
                        EnableContentResponseOnWrite = false
                    },
                    cancellationToken), cancellationToken);
        }
        catch (CosmosException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.PreconditionFailed)
        {
            // The detail was removed or this intent was superseded.
        }
    }

    public async Task<PagedResult<RoomListing>> SearchByPolygonAsync(
        GeoPolygon polygon,
        RoomSearchFilter filter,
        int pageIndex,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(polygon);
        ArgumentNullException.ThrowIfNull(filter);

        var totalRu = 0.0;
        var spatialPolygons = polygon.SearchRings.Select(ring =>
        {
            var positions = ring.Select(point => new Position(point.Longitude, point.Latitude)).ToList();
            return new Microsoft.Azure.Cosmos.Spatial.Polygon([new LinearRing(positions)]);
        }).ToList();
        var spatialFilter = (spatialPolygons.Count, polygon.HasHole) switch
        {
            (1, _) => "ST_WITHIN(c.location, @polygon)",
            (_, true) => "(ST_WITHIN(c.location, @polygon) AND NOT ST_WITHIN(c.location, @secondPolygon))",
            _ => "(ST_WITHIN(c.location, @polygon) OR ST_WITHIN(c.location, @secondPolygon))"
        };

        var whereClauses = new List<string>
        {
            spatialFilter,
            "c.status = @status",
            "c.verificationStatus != @rejectedStatus",
            "(c.verificationStatus = @verificationStatus OR c.isPublished = true)",
            "(NOT IS_DEFINED(c.isDeleted) OR c.isDeleted = false)",
            "(NOT IS_DEFINED(c.isRemoved) OR c.isRemoved = false)"
        };

        if (filter.MinPrice.HasValue)
        {
            whereClauses.Add("c.monthlyRentAmount >= @minPrice");
        }

        if (filter.MaxPrice.HasValue)
        {
            whereClauses.Add("c.monthlyRentAmount <= @maxPrice");
        }

        if (!string.IsNullOrWhiteSpace(filter.RoomType))
        {
            whereClauses.Add("STRINGEQUALS(c.roomType, @roomType, true)");
        }

        var distinctAmenities = filter.Amenities?
            .Where(a => !string.IsNullOrWhiteSpace(a))
            .Select(a => a.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (distinctAmenities is { Count: > 0 })
        {
            for (var i = 0; i < distinctAmenities.Count; i++)
            {
                whereClauses.Add($"ARRAY_CONTAINS(c.amenities, @amenity_{i})");
            }
        }

        var whereSql = string.Join(" AND ", whereClauses);

        // 1. Cross-partition count query
        var countDefinition = new QueryDefinition($"SELECT VALUE COUNT(1) FROM c WHERE {whereSql}")
            .WithParameter("@polygon", spatialPolygons[0])
            .WithParameter("@status", (int)ListingRoomStatus.Available)
            .WithParameter("@rejectedStatus", (int)VerificationStatus.Rejected)
            .WithParameter("@verificationStatus", (int)VerificationStatus.Verified);

        if (spatialPolygons.Count > 1)
            countDefinition.WithParameter("@secondPolygon", spatialPolygons[1]);

        if (filter.MinPrice.HasValue)
        {
            countDefinition = countDefinition.WithParameter("@minPrice", filter.MinPrice.Value);
        }

        if (filter.MaxPrice.HasValue)
        {
            countDefinition = countDefinition.WithParameter("@maxPrice", filter.MaxPrice.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.RoomType))
        {
            countDefinition = countDefinition.WithParameter("@roomType", filter.RoomType.Trim());
        }

        if (distinctAmenities is { Count: > 0 })
        {
            for (var i = 0; i < distinctAmenities.Count; i++)
            {
                countDefinition = countDefinition.WithParameter($"@amenity_{i}", distinctAmenities[i]);
            }
        }

        var totalCount = 0;
        using var countIterator = _listingsContainer.GetItemQueryIterator<int>(countDefinition);
        while (countIterator.HasMoreResults)
        {
            var countPage = await countIterator.ReadNextAsync(cancellationToken);
            totalRu += countPage.RequestCharge;
            totalCount += countPage.Sum();
        }

        if (totalCount == 0)
        {
            LastRequestCharge = totalRu;
            return new PagedResult<RoomListing>([], pageIndex, pageSize, 0);
        }

        // 2. Ordering and pagination
        var direction = filter.Descending ? "DESC" : "ASC";
        var orderByClause = (filter.SortBy?.ToLowerInvariant()) switch
        {
            "price" => $"ORDER BY c.monthlyRentAmount {direction}, c.id {direction}",
            "area" => $"ORDER BY c.areaSquareMeters {direction}, c.id {direction}",
            "created" => $"ORDER BY c.createdAtUtc {direction}, c.id {direction}",
            _ => $"ORDER BY c.id {direction}"
        };

        var offset = checked((long)(pageIndex - 1) * pageSize);
        var itemsDefinition = new QueryDefinition($"SELECT * FROM c WHERE {whereSql} {orderByClause} OFFSET @offset LIMIT @limit")
            .WithParameter("@polygon", spatialPolygons[0])
            .WithParameter("@status", (int)ListingRoomStatus.Available)
            .WithParameter("@rejectedStatus", (int)VerificationStatus.Rejected)
            .WithParameter("@verificationStatus", (int)VerificationStatus.Verified)
            .WithParameter("@offset", offset)
            .WithParameter("@limit", pageSize);

        if (spatialPolygons.Count > 1)
            itemsDefinition.WithParameter("@secondPolygon", spatialPolygons[1]);

        if (filter.MinPrice.HasValue)
        {
            itemsDefinition = itemsDefinition.WithParameter("@minPrice", filter.MinPrice.Value);
        }

        if (filter.MaxPrice.HasValue)
        {
            itemsDefinition = itemsDefinition.WithParameter("@maxPrice", filter.MaxPrice.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.RoomType))
        {
            itemsDefinition = itemsDefinition.WithParameter("@roomType", filter.RoomType.Trim());
        }

        if (distinctAmenities is { Count: > 0 })
        {
            for (var i = 0; i < distinctAmenities.Count; i++)
            {
                itemsDefinition = itemsDefinition.WithParameter($"@amenity_{i}", distinctAmenities[i]);
            }
        }

        var results = new List<RoomListing>(pageSize);
        using var itemsIterator = _listingsContainer.GetItemQueryIterator<RoomListingDocument>(itemsDefinition);
        while (itemsIterator.HasMoreResults)
        {
            var page = await itemsIterator.ReadNextAsync(cancellationToken);
            totalRu += page.RequestCharge;
            foreach (var doc in page)
            {
                results.Add(doc.ToDomain());
            }
        }

        LastRequestCharge = totalRu;
        return new PagedResult<RoomListing>(results, pageIndex, pageSize, totalCount);
    }

    public async Task AddAsync(RoomListing roomListing, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(roomListing);

        var doc = roomListing.ToDocument();
        var intent = await CreateIntentAsync(roomListing.Id, doc.CampusId, UpsertOperation, doc, cancellationToken);
        await SynchronizeUpsertAsync(doc, intent.Sequence, intent.PreviousCampusIds, cancellationToken);
        await CompleteIntentAsync(intent, cancellationToken);
    }

    public async Task DeleteAsync(string roomId, string campusId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        ArgumentException.ThrowIfNullOrWhiteSpace(campusId);

        var intent = await CreateIntentAsync(roomId, campusId, DeleteOperation, null, cancellationToken);
        await SynchronizeDeleteAsync(roomId, campusId, intent.PreviousCampusIds, intent.Sequence, cancellationToken);
        await CompleteIntentAsync(intent, cancellationToken);
    }

    public Task ReconcilePendingAsync(CancellationToken cancellationToken = default) =>
        ReconcilePendingAsync(cacheInvalidator: null, cancellationToken);

    public async Task ReconcilePendingAsync(
        IRoomListingCacheInvalidator? cacheInvalidator,
        CancellationToken cancellationToken = default)
    {
        var query = new QueryDefinition("SELECT * FROM c WHERE c.state = @state")
            .WithParameter("@state", RoomProjectionSyncDocument.PendingState);
        using var iterator = _syncOutboxContainer.GetItemQueryIterator<RoomProjectionSyncDocument>(query);

        while (iterator.HasMoreResults)
        {
            var page = await iterator.ReadNextAsync(cancellationToken);
            foreach (var intent in page)
            {
                try
                {
                    if (string.Equals(intent.Operation, UpsertOperation, StringComparison.Ordinal))
                    {
                        if (intent.Listing is null)
                        {
                            _logger.LogError("Cannot reconcile upsert intent {IntentId} for room {RoomId} because its listing snapshot is missing.", intent.Id, intent.RoomId);
                            continue;
                        }

                        await SynchronizeUpsertAsync(intent.Listing, intent.Sequence, intent.PreviousCampusIds, cancellationToken);
                        await CompleteIntentAsync(intent, cancellationToken);
                    }
                    else if (string.Equals(intent.Operation, DeleteOperation, StringComparison.Ordinal))
                    {
                        await SynchronizeDeleteAsync(intent.RoomId, intent.CampusId, intent.PreviousCampusIds, intent.Sequence, cancellationToken);
                        await CompleteIntentAsync(intent, cancellationToken);
                    }
                    else if (string.Equals(intent.Operation, ModerationPublishOperation, StringComparison.Ordinal))
                    {
                        var currentDetail = await ReadDetailOrNullAsync(intent.RoomId, cancellationToken);
                        IReadOnlyList<string> affectedCampuses;
                        if (!IsEligibleForPublication(currentDetail, intent.SyncId))
                        {
                            // Superseded (e.g., landlord edited back to Pending, or room was rejected/removed):
                            // NEVER overwrite Room with stale approval snapshot; ensure any partial projection is hidden durably.
                            var hideIntent = await TransitionIntentToHideAsync(intent, cancellationToken);
                            affectedCampuses = await ExecuteCompensationHideIntentAsync(hideIntent, cancellationToken, currentDetail);
                        }
                        else
                        {
                            affectedCampuses = await ExecuteModerationPublishIntentAsync(intent, cancellationToken);
                        }

                        if (cacheInvalidator is not null)
                        {
                            foreach (var campusId in affectedCampuses)
                            {
                                if (!string.IsNullOrWhiteSpace(campusId))
                                {
                                    await cacheInvalidator.InvalidateCampusAsync(campusId.Trim(), cancellationToken);
                                }
                            }
                        }
                    }
                    else if (string.Equals(intent.Operation, HideOperation, StringComparison.Ordinal))
                    {
                        var hiddenCampuses = await ExecuteCompensationHideIntentAsync(intent, cancellationToken);
                        if (cacheInvalidator is not null)
                        {
                            foreach (var campusId in hiddenCampuses)
                            {
                                if (!string.IsNullOrWhiteSpace(campusId))
                                {
                                    await cacheInvalidator.InvalidateCampusAsync(campusId.Trim(), cancellationToken);
                                }
                            }
                        }
                    }
                    else
                    {
                        _logger.LogError("Ignoring room projection sync intent {IntentId} with unknown operation {Operation}.", intent.Id, intent.Operation);
                        continue;
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to reconcile room projection for room {RoomId}; intent {IntentId} will be retried.", intent.RoomId, intent.Id);
                }
            }
        }
    }

    private async Task<RoomDocument?> ReadDetailOrNullAsync(string roomId, CancellationToken cancellationToken)
    {
        return await ReadOrNullAsync<RoomDocument>(_roomsContainer, roomId, new PartitionKey(roomId), cancellationToken);
    }

    private async Task<T?> ReadOrNullAsync<T>(Container container, string id, PartitionKey partitionKey, CancellationToken cancellationToken)
        where T : class
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var response = await container.ReadItemAsync<T>(id, partitionKey, cancellationToken: cancellationToken);
                return response?.Resource;
            }
            catch (CosmosException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                return null;
            }
            catch (CosmosException ex) when (IsTransient(ex) && attempt < MaxWriteAttempts)
            {
                _logger.LogWarning(ex, "Transient Cosmos read failure for room {RoomId}; retrying attempt {Attempt} of {MaxAttempts}.", id, attempt, MaxWriteAttempts);
                await Task.Delay(TimeSpan.FromMilliseconds(100 * attempt), cancellationToken);
            }
        }
    }

    private async Task SynchronizeUpsertAsync(
        RoomListingDocument listing,
        long sequence,
        IReadOnlyList<string>? previousCampusIds,
        CancellationToken cancellationToken)
    {
        await WriteProjectionIfNewerAsync(_listingsContainer, listing, listing.Id, new PartitionKey(listing.CampusId), sequence, cancellationToken);
        if (previousCampusIds is not null)
        {
            foreach (var previousCampusId in previousCampusIds)
            {
                if (!string.IsNullOrWhiteSpace(previousCampusId) &&
                    !string.Equals(previousCampusId, listing.CampusId, StringComparison.Ordinal))
                {
                    await DeleteProjectionIfNotNewerAsync(
                        _listingsContainer,
                        new RoomListingDocument { Id = listing.Id, CampusId = previousCampusId },
                        listing.Id,
                        new PartitionKey(previousCampusId),
                        sequence,
                        cancellationToken);
                }
            }
        }
        await SynchronizeDetailProjectionAsync(listing, sequence, cancellationToken);
    }

    private async Task SynchronizeDetailProjectionAsync(RoomListingDocument listing, long sequence, CancellationToken cancellationToken)
    {
        var existingDetail = await ReadDetailOrNullAsync(listing.Id, cancellationToken);
        var detail = RoomDocument.MergeListingFields(listing, existingDetail);
        await WriteProjectionIfNewerAsync(_roomsContainer, detail, detail.Id, new PartitionKey(detail.Id), sequence, cancellationToken);
    }

    private async Task SynchronizeDeleteAsync(
        string roomId,
        string campusId,
        IReadOnlyList<string>? previousCampusIds,
        long sequence,
        CancellationToken cancellationToken)
    {
        await DeleteProjectionIfNotNewerAsync(_roomsContainer, new RoomDocument { Id = roomId }, roomId, new PartitionKey(roomId), sequence, cancellationToken);
        await DeleteProjectionIfNotNewerAsync(_listingsContainer, new RoomListingDocument { Id = roomId, CampusId = campusId }, roomId, new PartitionKey(campusId), sequence, cancellationToken);

        if (previousCampusIds is not null)
        {
            foreach (var previousCampusId in previousCampusIds)
            {
                if (!string.IsNullOrWhiteSpace(previousCampusId) &&
                    !string.Equals(previousCampusId, campusId, StringComparison.Ordinal))
                {
                    await DeleteProjectionIfNotNewerAsync(
                        _listingsContainer,
                        new RoomListingDocument { Id = roomId, CampusId = previousCampusId },
                        roomId,
                        new PartitionKey(previousCampusId),
                        sequence,
                        cancellationToken);
                }
            }
        }
    }

    private static List<string> DeterminePreviousCampusIds(
        RoomProjectionSyncDocument? existing,
        string currentCampusId)
    {
        var cleanupCampusIds = new HashSet<string>(StringComparer.Ordinal);

        if (existing is not null)
        {
            // If the prior intent is still pending, inherit all cleanup campuses that haven't completed yet
            if (string.Equals(existing.State, RoomProjectionSyncDocument.PendingState, StringComparison.Ordinal))
            {
                if (existing.PreviousCampusIds is not null)
                {
                    foreach (var prev in existing.PreviousCampusIds)
                    {
                        if (!string.IsNullOrWhiteSpace(prev) && !string.Equals(prev, currentCampusId, StringComparison.Ordinal))
                        {
                            cleanupCampusIds.Add(prev);
                        }
                    }
                }

                if (!string.IsNullOrWhiteSpace(existing.PreviousCampusId) &&
                    !string.Equals(existing.PreviousCampusId, currentCampusId, StringComparison.Ordinal))
                {
                    cleanupCampusIds.Add(existing.PreviousCampusId);
                }
            }

            // If the room changed campus relative to the existing intent's primary campus, that campus needs cleanup
            if (!string.IsNullOrWhiteSpace(existing.CampusId) &&
                !string.Equals(existing.CampusId, currentCampusId, StringComparison.Ordinal))
            {
                cleanupCampusIds.Add(existing.CampusId);
            }
        }

        return cleanupCampusIds.ToList();
    }

    private async Task<RoomProjectionSyncDocument> CreateOrGetHideIntentAsync(
        string roomId,
        string campusId,
        long currentProjectionVersion,
        Guid? syncId,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxWriteAttempts; attempt++)
        {
            var existing = await ReadOrNullAsync<RoomProjectionSyncDocument>(
                _syncOutboxContainer,
                roomId,
                new PartitionKey(roomId),
                cancellationToken);

            if (existing is not null &&
                syncId.HasValue &&
                existing.SyncId == syncId.Value &&
                string.Equals(existing.Operation, HideOperation, StringComparison.Ordinal))
            {
                return existing;
            }

            var previousCampusIds = DeterminePreviousCampusIds(existing, campusId);
            var nextSequence = Math.Max(existing?.Sequence ?? 0, currentProjectionVersion) + 1;

            var intent = new RoomProjectionSyncDocument
            {
                Id = roomId,
                RoomId = roomId,
                CampusId = campusId,
                PreviousCampusIds = previousCampusIds,
                Operation = HideOperation,
                Listing = null,
                Sequence = nextSequence,
                SyncId = syncId,
                State = RoomProjectionSyncDocument.PendingState,
                CreatedAtUtc = DateTime.UtcNow
            };

            try
            {
                var response = existing is null
                    ? await ExecuteWriteAsync(roomId, "create-moderation-hide-intent", () => _syncOutboxContainer.CreateItemAsync(intent, new PartitionKey(intent.Id), cancellationToken: cancellationToken), cancellationToken)
                    : await ExecuteWriteAsync(roomId, "replace-moderation-hide-intent", () => _syncOutboxContainer.ReplaceItemAsync(intent, intent.Id, new PartitionKey(intent.Id), new ItemRequestOptions { IfMatchEtag = existing.ETag }, cancellationToken), cancellationToken);
                intent.ETag = response?.ETag;
                return intent;
            }
            catch (CosmosException ex) when ((ex.StatusCode == System.Net.HttpStatusCode.Conflict || ex.StatusCode == System.Net.HttpStatusCode.PreconditionFailed) && attempt < MaxWriteAttempts)
            {
                _logger.LogInformation("Moderation hide intent changed concurrently for room {RoomId}; retrying idempotent read-or-create.", roomId);
            }
        }

        throw new InvalidOperationException($"Could not create or retrieve a moderation hide intent for room '{roomId}'.");
    }

    private async Task<RoomProjectionSyncDocument> CreateOrGetModerationPublishIntentAsync(
        string roomId,
        string campusId,
        RoomListingDocument listing,
        long currentProjectionVersion,
        Guid? syncId,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxWriteAttempts; attempt++)
        {
            var existing = await ReadOrNullAsync<RoomProjectionSyncDocument>(
                _syncOutboxContainer,
                roomId,
                new PartitionKey(roomId),
                cancellationToken);

            // Idempotency: if an approval request and reconciliation worker race on the same (RoomId, SyncId),
            // reuse the exact same outbox intent and monotonic ProjectionVersion sequence.
            if (existing is not null &&
                syncId.HasValue &&
                existing.SyncId == syncId.Value &&
                (string.Equals(existing.Operation, ModerationPublishOperation, StringComparison.Ordinal) ||
                 string.Equals(existing.Operation, HideOperation, StringComparison.Ordinal)))
            {
                return existing;
            }

            var previousCampusIds = DeterminePreviousCampusIds(existing, campusId);

            var intent = new RoomProjectionSyncDocument
            {
                Id = roomId,
                RoomId = roomId,
                CampusId = campusId,
                PreviousCampusIds = previousCampusIds,
                Operation = ModerationPublishOperation,
                Listing = listing,
                Sequence = Math.Max(existing?.Sequence ?? 0, currentProjectionVersion) + 1,
                SyncId = syncId,
                State = RoomProjectionSyncDocument.PendingState,
                CreatedAtUtc = DateTime.UtcNow
            };

            try
            {
                var response = existing is null
                    ? await ExecuteWriteAsync(roomId, "create-moderation-publish-intent", () => _syncOutboxContainer.CreateItemAsync(intent, new PartitionKey(intent.Id), cancellationToken: cancellationToken), cancellationToken)
                    : await ExecuteWriteAsync(roomId, "replace-moderation-publish-intent", () => _syncOutboxContainer.ReplaceItemAsync(intent, intent.Id, new PartitionKey(intent.Id), new ItemRequestOptions { IfMatchEtag = existing.ETag }, cancellationToken), cancellationToken);
                intent.ETag = response?.ETag;
                return intent;
            }
            catch (CosmosException ex) when ((ex.StatusCode == System.Net.HttpStatusCode.Conflict || ex.StatusCode == System.Net.HttpStatusCode.PreconditionFailed) && attempt < MaxWriteAttempts)
            {
                _logger.LogInformation("Moderation publish intent changed concurrently for room {RoomId}; retrying idempotent read-or-create.", roomId);
            }
        }

        throw new InvalidOperationException($"Could not create or retrieve a moderation publish intent for room '{roomId}'.");
    }

    private async Task<RoomProjectionSyncDocument> TransitionIntentToHideAsync(
        RoomProjectionSyncDocument intent,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxWriteAttempts; attempt++)
        {
            var current = attempt == 1
                ? intent
                : await ReadOrNullAsync<RoomProjectionSyncDocument>(_syncOutboxContainer, intent.Id, new PartitionKey(intent.Id), cancellationToken);

            if (current is null)
            {
                return intent;
            }

            // Do not clobber a newer outbox sequence that already replaced this intent.
            if (current.Sequence > intent.Sequence)
            {
                return intent;
            }

            if (string.Equals(current.Operation, HideOperation, StringComparison.Ordinal) &&
                string.Equals(current.State, RoomProjectionSyncDocument.PendingState, StringComparison.Ordinal))
            {
                return current;
            }

            current.Operation = HideOperation;
            current.Listing = null;
            current.State = RoomProjectionSyncDocument.PendingState;

            try
            {
                var response = await ExecuteWriteAsync(
                    current.RoomId,
                    "transition-intent-to-hide",
                    () => _syncOutboxContainer.ReplaceItemAsync(
                        current,
                        current.Id,
                        new PartitionKey(current.Id),
                        new ItemRequestOptions { IfMatchEtag = current.ETag },
                        cancellationToken),
                    cancellationToken);
                current.ETag = response?.ETag;
                return current;
            }
            catch (CosmosException ex) when (ex.StatusCode == System.Net.HttpStatusCode.PreconditionFailed && attempt < MaxWriteAttempts)
            {
                _logger.LogInformation("Outbox intent for room {RoomId} changed while transitioning to HideOperation; retrying.", intent.RoomId);
            }
        }

        return intent;
    }

    private async Task<RoomProjectionSyncDocument> CreateIntentAsync(
        string roomId,
        string campusId,
        string operation,
        RoomListingDocument? listing,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxWriteAttempts; attempt++)
        {
            var existing = await ReadOrNullAsync<RoomProjectionSyncDocument>(
                _syncOutboxContainer,
                roomId,
                new PartitionKey(roomId),
                cancellationToken);

            var previousCampusIds = DeterminePreviousCampusIds(existing, campusId);

            var intent = new RoomProjectionSyncDocument
            {
                Id = roomId,
                RoomId = roomId,
                CampusId = campusId,
                PreviousCampusIds = previousCampusIds,
                Operation = operation,
                Listing = listing,
                Sequence = (existing?.Sequence ?? 0) + 1,
                State = RoomProjectionSyncDocument.PendingState,
                CreatedAtUtc = DateTime.UtcNow
            };

            try
            {
                var response = existing is null
                    ? await ExecuteWriteAsync(roomId, "create-projection-sync-intent", () => _syncOutboxContainer.CreateItemAsync(intent, new PartitionKey(intent.Id), cancellationToken: cancellationToken), cancellationToken)
                    : await ExecuteWriteAsync(roomId, "replace-projection-sync-intent", () => _syncOutboxContainer.ReplaceItemAsync(intent, intent.Id, new PartitionKey(intent.Id), new ItemRequestOptions { IfMatchEtag = existing.ETag }, cancellationToken), cancellationToken);
                intent.ETag = response.ETag;
                return intent;
            }
            catch (CosmosException ex) when ((ex.StatusCode == System.Net.HttpStatusCode.Conflict || ex.StatusCode == System.Net.HttpStatusCode.PreconditionFailed) && attempt < MaxWriteAttempts)
            {
                _logger.LogInformation("Projection sync intent changed for room {RoomId}; retrying intent creation.", roomId);
            }
        }

        throw new InvalidOperationException($"Could not create a projection sync intent for room '{roomId}'.");
    }

    private async Task CompleteIntentAsync(RoomProjectionSyncDocument intent, CancellationToken cancellationToken)
    {
        if (string.Equals(intent.State, RoomProjectionSyncDocument.CompletedState, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            intent.State = RoomProjectionSyncDocument.CompletedState;
            await ExecuteWriteAsync(intent.RoomId, "complete-projection-sync-intent", () => _syncOutboxContainer.ReplaceItemAsync(intent, intent.Id, new PartitionKey(intent.Id), new ItemRequestOptions { IfMatchEtag = intent.ETag }, cancellationToken), cancellationToken);
        }
        catch (CosmosException ex) when (ex.StatusCode == System.Net.HttpStatusCode.PreconditionFailed)
        {
            _logger.LogInformation("A newer projection sync intent exists for room {RoomId}; leaving it pending for reconciliation.", intent.RoomId);
        }
    }

    private static bool IsRemovedTombstone<T>(T document)
        where T : class, IProjectionVersionedDocument =>
        document switch
        {
            RoomListingDocument listing => listing.IsRemoved,
            RoomDocument room => room.ModerationStatus == (int)ModerationStatus.Removed,
            _ => false
        };

    private async Task WriteProjectionIfNewerAsync<T>(
        Container container,
        T candidate,
        string id,
        PartitionKey partitionKey,
        long sequence,
        CancellationToken cancellationToken)
        where T : class, IProjectionVersionedDocument
    {
        candidate.ProjectionVersion = sequence;
        candidate.IsDeleted = false;
        for (var attempt = 1; attempt <= MaxWriteAttempts; attempt++)
        {
            var existing = await ReadOrNullAsync<T>(container, id, partitionKey, cancellationToken);
            if (existing is not null && (IsRemovedTombstone(existing) || existing.ProjectionVersion >= sequence))
            {
                return;
            }

            try
            {
                if (existing is null)
                {
                    await ExecuteWriteAsync(id, "create-projection", () => container.CreateItemAsync(candidate, partitionKey, cancellationToken: cancellationToken), cancellationToken);
                }
                else
                {
                    await ExecuteWriteAsync(id, "replace-projection", () => container.ReplaceItemAsync(candidate, id, partitionKey, new ItemRequestOptions { IfMatchEtag = existing.ETag }, cancellationToken), cancellationToken);
                }

                return;
            }
            catch (CosmosException ex) when ((ex.StatusCode == System.Net.HttpStatusCode.Conflict || ex.StatusCode == System.Net.HttpStatusCode.PreconditionFailed) && attempt < MaxWriteAttempts)
            {
                _logger.LogInformation("Projection changed for room {RoomId}; retrying fenced write.", id);
            }
        }

        throw new InvalidOperationException($"Could not write the current projection for room '{id}'.");
    }

    private async Task DeleteProjectionIfNotNewerAsync<T>(
        Container container,
        T tombstone,
        string id,
        PartitionKey partitionKey,
        long sequence,
        CancellationToken cancellationToken)
        where T : class, IProjectionVersionedDocument
    {
        for (var attempt = 1; attempt <= MaxWriteAttempts; attempt++)
        {
            var existing = await ReadOrNullAsync<T>(container, id, partitionKey, cancellationToken);
            if (existing is not null && existing.ProjectionVersion >= sequence)
            {
                return;
            }

            try
            {
                var projection = existing ?? tombstone;
                projection.ProjectionVersion = sequence;
                projection.IsDeleted = true;
                if (existing is null)
                {
                    await ExecuteWriteAsync(id, "create-projection-tombstone", () => container.CreateItemAsync(projection, partitionKey, cancellationToken: cancellationToken), cancellationToken);
                }
                else
                {
                    await ExecuteWriteAsync(id, "replace-projection-tombstone", () => container.ReplaceItemAsync(projection, id, partitionKey, new ItemRequestOptions { IfMatchEtag = existing.ETag }, cancellationToken), cancellationToken);
                }
                return;
            }
            catch (CosmosException ex) when ((ex.StatusCode == System.Net.HttpStatusCode.Conflict || ex.StatusCode == System.Net.HttpStatusCode.NotFound || ex.StatusCode == System.Net.HttpStatusCode.PreconditionFailed) && attempt < MaxWriteAttempts)
            {
                _logger.LogInformation("Projection changed for room {RoomId}; retrying fenced delete.", id);
            }
        }

        throw new InvalidOperationException($"Could not delete the current projection for room '{id}'.");
    }

    private async Task ExecuteWriteAsync(
        string roomId,
        string operation,
        Func<Task> write,
        CancellationToken cancellationToken)
    {
        await ExecuteWriteAsync(
            roomId,
            operation,
            async () =>
            {
                await write();
                return true;
            },
            cancellationToken);
    }

    private async Task<T> ExecuteWriteAsync<T>(
        string roomId,
        string operation,
        Func<Task<T>> write,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await write();
            }
            catch (CosmosException ex) when (IsTransient(ex) && attempt < MaxWriteAttempts)
            {
                _logger.LogWarning(ex,
                    "Transient Cosmos failure while {Operation} for room {RoomId}; retrying attempt {Attempt} of {MaxAttempts}.",
                    operation, roomId, attempt, MaxWriteAttempts);
                await Task.Delay(TimeSpan.FromMilliseconds(100 * attempt), cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Failed to {Operation} for room {RoomId}; projections may require reconciliation.",
                    operation, roomId);
                throw;
            }
        }
    }

    private static bool IsTransient(CosmosException exception) =>
        exception.StatusCode == System.Net.HttpStatusCode.RequestTimeout ||
        exception.StatusCode == System.Net.HttpStatusCode.TooManyRequests ||
        (int)exception.StatusCode >= 500;
}
