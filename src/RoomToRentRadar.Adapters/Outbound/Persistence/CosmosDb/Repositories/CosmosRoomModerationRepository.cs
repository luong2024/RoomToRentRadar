using System.Net;
using Microsoft.Azure.Cosmos;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using DetailRoomStatus = RoomToRentRadar.Domain.Entities.RoomStatus;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;

public sealed class CosmosRoomModerationRepository : IRoomModerationRepository
{
    private readonly Container _container;

    public CosmosRoomModerationRepository(Container container)
    {
        _container = container ?? throw new ArgumentNullException(nameof(container));
    }

    public async Task<(IReadOnlyList<Room> Items, int TotalCount)> GetPendingAsync(
        string? campusId,
        int page,
        int pageSize,
        bool descending,
        CancellationToken cancellationToken = default)
    {
        var whereClauses = new List<string>
        {
            "(NOT IS_DEFINED(c.isDeleted) OR c.isDeleted = false)",
            "c.isVerified = false",
            "(c.status = @pendingRoomStatus OR c.status = @availableRoomStatus)",
            "(c.moderationStatus = @pendingModerationStatus OR ((NOT IS_DEFINED(c.moderationStatus) OR IS_NULL(c.moderationStatus)) AND (NOT IS_DEFINED(c.rejectionReason) OR IS_NULL(c.rejectionReason) OR c.rejectionReason = '') AND (NOT IS_DEFINED(c.removalReason) OR IS_NULL(c.removalReason) OR c.removalReason = '')))"
        };

        if (!string.IsNullOrWhiteSpace(campusId))
        {
            whereClauses.Add("c.campusId = @campusId");
        }

        var whereSql = string.Join(" AND ", whereClauses);

        var countQuery = BindCommonParameters(
            new QueryDefinition($"SELECT VALUE COUNT(1) FROM c WHERE {whereSql}"),
            campusId);

        var totalCount = 0;
        using (var countIterator = _container.GetItemQueryIterator<int>(
                   countQuery,
                   requestOptions: new QueryRequestOptions { MaxItemCount = 1 }))
        {
            if (countIterator is not null)
            {
                while (countIterator.HasMoreResults)
                {
                    var countResponse = await countIterator.ReadNextAsync(cancellationToken);
                    totalCount += countResponse.Sum();
                }
            }
        }

        if (totalCount == 0)
        {
            return (Array.Empty<Room>(), 0);
        }

        var safePage = Math.Max(1, page);
        var safePageSize = Math.Clamp(pageSize, 1, 100);
        var rawOffset = ((long)safePage - 1) * safePageSize;

        if (rawOffset >= totalCount || rawOffset > int.MaxValue)
        {
            return (Array.Empty<Room>(), totalCount);
        }

        var orderBy = descending
            ? "ORDER BY c.createdAt DESC, c.id DESC"
            : "ORDER BY c.createdAt ASC, c.id ASC";

        var itemsQuery = BindCommonParameters(
                new QueryDefinition($"SELECT * FROM c WHERE {whereSql} {orderBy} OFFSET @offset LIMIT @limit"),
                campusId)
            .WithParameter("@offset", (int)rawOffset)
            .WithParameter("@limit", safePageSize);

        var items = new List<Room>(safePageSize);
        using (var itemsIterator = _container.GetItemQueryIterator<RoomDocument>(
                   itemsQuery,
                   requestOptions: new QueryRequestOptions { MaxItemCount = safePageSize }))
        {
            if (itemsIterator is not null)
            {
                while (itemsIterator.HasMoreResults)
                {
                    var response = await itemsIterator.ReadNextAsync(cancellationToken);
                    foreach (var doc in response)
                    {
                        if (!doc.IsDeleted)
                        {
                            items.Add(doc.ToDomain());
                        }
                    }
                }
            }
        }

        return (items, totalCount);
    }

    public async Task<Room?> GetByIdForModerationAsync(
        string roomId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return null;
        }

        var document = await ReadActiveDocumentAsync(roomId.Trim(), cancellationToken);
        return document?.ToDomain();
    }

    public async Task SaveModerationAsync(
        Room room,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(room);

        if (string.IsNullOrWhiteSpace(room.Id))
        {
            throw new ArgumentException("Room ID is required.", nameof(room));
        }

        var existing = await ReadActiveDocumentAsync(room.Id.Trim(), cancellationToken);
        if (existing is null)
        {
            throw new NotFoundException($"Room '{room.Id}' was not found.");
        }

        var document = RoomDocument.FromDomain(room);
        document.Id = existing.Id;
        document.Latitude = existing.Latitude;
        document.Longitude = existing.Longitude;
        document.Location = existing.Location;
        // ProjectionVersion is owned exclusively by the projection outbox sequence;
        // never increment it independently here so outbox reconciliation stays strictly monotonic.
        document.ProjectionVersion = existing.ProjectionVersion;

        var syncId = Guid.NewGuid();
        if (room.ModerationStatus == ModerationStatus.Approved)
        {
            document.PendingPublicationSyncId = syncId;
            document.PendingVisibilitySyncId = null;
        }
        else if (room.ModerationStatus is ModerationStatus.Rejected or ModerationStatus.Removed)
        {
            document.PendingVisibilitySyncId = syncId;
            document.PendingPublicationSyncId = null;
            if (room.ModerationStatus == ModerationStatus.Removed)
            {
                document.ReportsReconciled = false;
            }
        }
        else
        {
            document.PendingPublicationSyncId = null;
            document.PendingVisibilitySyncId = null;
        }

        var etagToMatch = !string.IsNullOrWhiteSpace(room.ConcurrencyToken)
            ? room.ConcurrencyToken
            : existing.ETag;

        var requestOptions = !string.IsNullOrWhiteSpace(etagToMatch)
            ? new ItemRequestOptions { IfMatchEtag = etagToMatch }
            : null;

        try
        {
            var response = await _container.ReplaceItemAsync(
                document,
                existing.Id,
                new PartitionKey(existing.Id),
                requestOptions,
                cancellationToken);
            room.ConcurrencyToken = response?.ETag ?? response?.Resource?.ETag;
            room.PendingSyncId = room.ModerationStatus is ModerationStatus.Approved or ModerationStatus.Rejected or ModerationStatus.Removed
                ? syncId
                : null;
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.PreconditionFailed)
        {
            throw new ConcurrencyConflictException(
                $"Room '{room.Id}' was modified concurrently. Please refresh and retry.",
                ex);
        }
    }

    private async Task<RoomDocument?> ReadActiveDocumentAsync(string trimmedId, CancellationToken cancellationToken)
    {
        try
        {
            var response = await _container.ReadItemAsync<RoomDocument>(
                id: trimmedId,
                partitionKey: new PartitionKey(trimmedId),
                cancellationToken: cancellationToken);

            if (response?.Resource is { IsDeleted: false } doc)
            {
                doc.ETag = response.ETag ?? doc.ETag;
                return doc;
            }

            if (response?.Resource is { IsDeleted: true })
            {
                return null;
            }
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            // Fall through to case-insensitive lookup
        }

        var fallbackQuery = new QueryDefinition(
                "SELECT TOP 1 * FROM c WHERE STRINGEQUALS(c.id, @id, true) AND (NOT IS_DEFINED(c.isDeleted) OR c.isDeleted = false)")
            .WithParameter("@id", trimmedId);

        using var iterator = _container.GetItemQueryIterator<RoomDocument>(
            fallbackQuery,
            requestOptions: new QueryRequestOptions { MaxItemCount = 1 });

        if (iterator is null)
        {
            return null;
        }

        while (iterator.HasMoreResults)
        {
            var page = await iterator.ReadNextAsync(cancellationToken);
            var match = page.FirstOrDefault(d => !d.IsDeleted);
            if (match is not null)
            {
                return match;
            }
        }

        return null;
    }

    private static QueryDefinition BindCommonParameters(QueryDefinition query, string? campusId)
    {
        query = query
            .WithParameter("@pendingRoomStatus", (int)DetailRoomStatus.Pending)
            .WithParameter("@availableRoomStatus", (int)DetailRoomStatus.Available)
            .WithParameter("@pendingModerationStatus", (int)ModerationStatus.Pending);

        if (!string.IsNullOrWhiteSpace(campusId))
        {
            query = query.WithParameter("@campusId", campusId.Trim());
        }

        return query;
    }
}
