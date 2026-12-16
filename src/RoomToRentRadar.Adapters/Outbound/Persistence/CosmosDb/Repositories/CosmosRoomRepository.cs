using System.Net;
using Microsoft.Azure.Cosmos;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.ValueObjects;
using ModerationStatus = RoomToRentRadar.Domain.Enums.ModerationStatus;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;

public class CosmosRoomRepository : IRoomRepository, ILandlordRoomReader
{
    private const string PublicVisibilitySqlClause =
        "c.status = 0 AND (NOT IS_DEFINED(c.requiresAdminApproval) OR c.requiresAdminApproval = false) AND (NOT IS_DEFINED(c.moderationStatus) OR (c.moderationStatus != 2 AND c.moderationStatus != 3 AND c.moderationStatus != 4)) AND (c.isVerified = true OR c.isPublished = true) AND (NOT IS_DEFINED(c.isDeleted) OR c.isDeleted = false)";

    private readonly Container _container;

    public CosmosRoomRepository(Container container)
    {
        _container = container ?? throw new ArgumentNullException(nameof(container));
    }

    public async Task<Room> CreateAsync(Room room, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(room);
        _ = GeoLocation.FromOptional(room.Latitude, room.Longitude);
        var document = RoomDocument.FromDomain(room);
        if (room.IsDisplayable && room.GetLocation() is not null)
        {
            document.PendingPublicationSyncId = Guid.NewGuid();
        }

        ItemResponse<RoomDocument> response;
        try
        {
            response = await _container.CreateItemAsync(document, new PartitionKey(document.Id), cancellationToken: cancellationToken);
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
        {
            throw new ConcurrencyConflictException($"A room with id '{room.Id}' already exists.", ex);
        }
        var created = response.Resource.ToDomain();
        created.ConcurrencyToken = response.ETag ?? response.Resource.ETag;
        created.PendingSyncId = response.Resource.PendingPublicationSyncId ?? document.PendingPublicationSyncId;
        room.ConcurrencyToken = created.ConcurrencyToken;
        room.PendingSyncId = created.PendingSyncId;
        return created;
    }

    public async Task UpdateAsync(Room room, GeoLocation? locationUpdate = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(room);
        if (string.IsNullOrWhiteSpace(room.ConcurrencyToken))
        {
            throw new ConcurrencyConflictException("The listing version is missing. Reload it and retry.");
        }

        var existing = await ReadDocumentOrNullAsync(room.Id, cancellationToken);
        if (existing is null || existing.IsDeleted)
        {
            throw new NotFoundException($"Room '{room.Id}' was not found.");
        }

        var document = RoomDocument.FromDomain(room);
        document.PreserveUnmappedPropertiesFrom(existing, room.ModifiedRentalFeeFields, room.ModifiedRentalRuleFields);
        if (locationUpdate is { } location)
        {
            document.SetLocation(location);
        }
        else
        {
            // A no-op must retain the stored values, including legacy disagreement with GeoJSON.
            document.Latitude = existing.Latitude;
            document.Longitude = existing.Longitude;
            document.Location = existing.Location;
        }

        document.ProjectionVersion = existing.ProjectionVersion;
        document.GalleryStateVersion = Math.Max(existing.GalleryStateVersion, room.GalleryStateVersion);

        var hasCoordinates = (document.Latitude.HasValue && document.Longitude.HasValue) ||
                             document.Location is { Coordinates.Length: >= 2 };
        var shouldHideProjection =
            ((room.Status == RoomStatus.Pending && !room.IsVerified && !room.IsPublished) ||
             room.ModerationStatus is ModerationStatus.Rejected or ModerationStatus.Unpublished or ModerationStatus.Removed) &&
            room.LandlordId is Guid landlordId && landlordId != Guid.Empty;

        if (shouldHideProjection)
        {
            // Store the visibility-hide intent atomically with the landlord's edit or unpublish.
            document.PendingVisibilitySyncId = Guid.NewGuid();
            document.PendingPublicationSyncId = null;
        }
        else if (room.IsDisplayable && hasCoordinates)
        {
            // Store the publication sync intent atomically so Explore, Search, and Map can be reconciled on failure.
            document.PendingPublicationSyncId = Guid.NewGuid();
            document.PendingVisibilitySyncId = null;
        }

        try
        {
            var response = await _container.ReplaceItemAsync(
                document,
                document.Id,
                new PartitionKey(document.Id),
                new ItemRequestOptions { IfMatchEtag = room.ConcurrencyToken },
                cancellationToken);
            if (!string.IsNullOrWhiteSpace(response?.ETag))
            {
                room.ConcurrencyToken = response.ETag;
            }
            else if (!string.IsNullOrWhiteSpace(response?.Resource?.ETag))
            {
                room.ConcurrencyToken = response.Resource.ETag;
            }

            room.GalleryStateVersion = document.GalleryStateVersion;
            room.PendingSyncId = document.PendingPublicationSyncId ?? document.PendingVisibilitySyncId;
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.PreconditionFailed)
        {
            throw new ConcurrencyConflictException("The listing was changed by another request. Reload it and retry.", ex);
        }
    }

    private async Task<RoomDocument?> ReadDocumentOrNullAsync(string id, CancellationToken cancellationToken)
    {
        try
        {
            var response = await _container.ReadItemAsync<RoomDocument>(id, new PartitionKey(id), cancellationToken: cancellationToken);
            return response.Resource;
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<bool> AssignLandlordAsync(string roomId, Guid landlordId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId) || landlordId == Guid.Empty)
        {
            return false;
        }

        var trimmedId = roomId.Trim();
        try
        {
            var response = await _container.ReadItemAsync<RoomDocument>(
                id: trimmedId,
                partitionKey: new PartitionKey(trimmedId),
                cancellationToken: cancellationToken);

            var document = response.Resource;
            if (document is null || document.IsDeleted)
            {
                return false;
            }

            document.LandlordId = landlordId;
            var requestOptions = !string.IsNullOrWhiteSpace(document.ETag)
                ? new ItemRequestOptions { IfMatchEtag = document.ETag }
                : null;

            await _container.ReplaceItemAsync(
                document,
                trimmedId,
                new PartitionKey(trimmedId),
                requestOptions,
                cancellationToken);
            return true;
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    public async Task<Room?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        var trimmedId = id.Trim();

        try
        {
            ItemResponse<RoomDocument> response = await _container.ReadItemAsync<RoomDocument>(
                id: trimmedId,
                partitionKey: new PartitionKey(trimmedId),
                cancellationToken: cancellationToken);

            if (response?.Resource is { IsDeleted: false } document)
            {
                var room = document.ToDomain();
                room.ConcurrencyToken = response.ETag ?? document.ETag;
                return room;
            }

            if (response?.Resource is { IsDeleted: true })
            {
                return null;
            }
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            // Fall through to case-insensitive lookup when exact-case point read misses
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
                return match.ToDomain();
            }
        }

        return null;
    }

    public async Task<IReadOnlyList<Room>> GetByIdsAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default)
    {
        if (ids is null || ids.Count == 0)
        {
            return Array.Empty<Room>();
        }

        var distinctIds = ids
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (distinctIds.Length == 0)
        {
            return Array.Empty<Room>();
        }

        var query = new QueryDefinition(
            "SELECT * FROM c WHERE ARRAY_CONTAINS(@ids, c.id) AND (NOT IS_DEFINED(c.isDeleted) OR c.isDeleted = false)")
            .WithParameter("@ids", distinctIds);

        var requestOptions = new QueryRequestOptions
        {
            MaxItemCount = distinctIds.Length
        };

        var results = new List<Room>(distinctIds.Length);
        var foundIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        using (var iterator = _container.GetItemQueryIterator<RoomDocument>(query, requestOptions: requestOptions))
        {
            if (iterator is not null)
            {
                while (iterator.HasMoreResults)
                {
                    var response = await iterator.ReadNextAsync(cancellationToken);
                    foreach (var doc in response)
                    {
                        if (!doc.IsDeleted && foundIds.Add(doc.Id))
                        {
                            results.Add(doc.ToDomain());
                        }
                    }
                }
            }
        }

        var unmatchedIds = distinctIds
            .Where(id => !foundIds.Contains(id))
            .ToArray();

        if (unmatchedIds.Length > 0)
        {
            var clauses = new List<string>(unmatchedIds.Length);
            for (var i = 0; i < unmatchedIds.Length; i++)
            {
                clauses.Add($"STRINGEQUALS(c.id, @id{i}, true)");
            }

            var fallbackSql = $"SELECT * FROM c WHERE ({string.Join(" OR ", clauses)}) AND (NOT IS_DEFINED(c.isDeleted) OR c.isDeleted = false)";
            var fallbackQuery = new QueryDefinition(fallbackSql);
            for (var i = 0; i < unmatchedIds.Length; i++)
            {
                fallbackQuery = fallbackQuery.WithParameter($"@id{i}", unmatchedIds[i]);
            }

            using var fallbackIterator = _container.GetItemQueryIterator<RoomDocument>(
                fallbackQuery,
                requestOptions: new QueryRequestOptions { MaxItemCount = unmatchedIds.Length });

            if (fallbackIterator is not null)
            {
                while (fallbackIterator.HasMoreResults)
                {
                    var response = await fallbackIterator.ReadNextAsync(cancellationToken);
                    foreach (var doc in response)
                    {
                        if (!doc.IsDeleted && foundIds.Add(doc.Id))
                        {
                            results.Add(doc.ToDomain());
                        }
                    }
                }
            }
        }

        return results;
    }

    public async Task<IReadOnlyList<Room>> GetByLandlordIdAsync(Guid landlordId, CancellationToken cancellationToken = default)
    {
        if (landlordId == Guid.Empty)
        {
            return Array.Empty<Room>();
        }

        var query = new QueryDefinition(
            "SELECT * FROM c WHERE c.landlordId = @landlordId AND (NOT IS_DEFINED(c.isDeleted) OR c.isDeleted = false)")
            .WithParameter("@landlordId", landlordId);

        var results = new List<Room>();
        using var iterator = _container.GetItemQueryIterator<RoomDocument>(query);
        if (iterator is null)
        {
            return results;
        }

        while (iterator.HasMoreResults)
        {
            var page = await iterator.ReadNextAsync(cancellationToken);
            foreach (var doc in page)
            {
                if (!doc.IsDeleted)
                {
                    results.Add(doc.ToDomain());
                }
            }
        }

        return results;
    }

    public async Task<IReadOnlyList<Room>> GetSimilarRoomsAsync(string roomId, decimal price, double area, CancellationToken cancellationToken = default)
    {
        var minPrice = price * 0.7m;
        var maxPrice = price * 1.3m;
        var minArea = area * 0.7;
        var maxArea = area * 1.3;

        var query = new QueryDefinition(
            $"SELECT TOP 5 * FROM c WHERE c.id != @roomId AND {PublicVisibilitySqlClause} AND c.price >= @minPrice AND c.price <= @maxPrice AND c.area >= @minArea AND c.area <= @maxArea")
            .WithParameter("@roomId", roomId)
            .WithParameter("@minPrice", minPrice)
            .WithParameter("@maxPrice", maxPrice)
            .WithParameter("@minArea", minArea)
            .WithParameter("@maxArea", maxArea);

        var requestOptions = new QueryRequestOptions
        {
            MaxItemCount = 5
        };

        using var iterator = _container.GetItemQueryIterator<RoomDocument>(query, requestOptions: requestOptions);
        var results = new List<Room>();

        while (iterator.HasMoreResults && results.Count < 5)
        {
            var response = await iterator.ReadNextAsync(cancellationToken);
            foreach (var doc in response)
            {
                results.Add(doc.ToDomain());
            }
        }

        return results;
    }

    public async Task<(IReadOnlyList<Room> Items, int TotalCount)> SearchAsync(
        SearchRoomsQuery query,
        CancellationToken ct = default)
    {
        var whereSql = BuildWhereClause(query);

        // Cross-partition count query with explicit QueryRequestOptions
        var countQueryDef = new QueryDefinition($"SELECT VALUE COUNT(1) FROM c WHERE {whereSql}");
        countQueryDef = BindParameters(countQueryDef, query);

        var countRequestOptions = new QueryRequestOptions
        {
            MaxItemCount = 1
        };

        var totalCount = 0;
        using var countIterator = _container.GetItemQueryIterator<int>(countQueryDef, requestOptions: countRequestOptions);
        while (countIterator.HasMoreResults)
        {
            var countResponse = await countIterator.ReadNextAsync(ct);
            totalCount = countResponse.FirstOrDefault();
        }

        if (totalCount == 0)
        {
            return (Array.Empty<Room>(), 0);
        }

        // Paged items query across partitions
        var pageNumber = Math.Max(1, query.PageNumber);
        var pageSize = Math.Clamp(query.PageSize <= 0 ? SearchRoomsQuery.DefaultPageSize : query.PageSize, 1, SearchRoomsQuery.MaxPageSize);
        long rawOffset = ((long)pageNumber - 1) * pageSize;

        if (rawOffset >= totalCount || rawOffset > int.MaxValue)
        {
            return (Array.Empty<Room>(), totalCount);
        }

        var offset = (int)rawOffset;

        if (RoomDistanceOrdering.IsRequested(query))
        {
            var page = await ReadDistancePageAsync(query, whereSql, offset, pageSize, ct);
            return (page, totalCount);
        }

        var itemsSql = $"SELECT * FROM c WHERE {whereSql} {BuildOrderByClause(query)} OFFSET @offset LIMIT @limit";
        var itemsQueryDef = BindParameters(new QueryDefinition(itemsSql), query)
            .WithParameter("@offset", offset).WithParameter("@limit", pageSize);
        var itemsRequestOptions = new QueryRequestOptions { MaxItemCount = pageSize };
        var items = new List<Room>();
        using var itemsIterator = _container.GetItemQueryIterator<RoomDocument>(itemsQueryDef, requestOptions: itemsRequestOptions);
        while (itemsIterator.HasMoreResults)
        {
            var page = await itemsIterator.ReadNextAsync(ct);
            foreach (var doc in page)
            {
                items.Add(doc.ToDomain());
            }
        }

        return (items, totalCount);
    }

    private static string BuildWhereClause(SearchRoomsQuery query)
    {
        var whereClauses = new List<string>
        {
            PublicVisibilitySqlClause
        };

        if (!string.IsNullOrWhiteSpace(query.CampusId))
        {
            whereClauses.Add("c.campusId = @campusId");
        }

        if (query.MinPrice.HasValue)
        {
            whereClauses.Add("c.price >= @minPrice");
        }

        if (query.MaxPrice.HasValue)
        {
            whereClauses.Add("c.price <= @maxPrice");
        }

        if (query.MinArea.HasValue)
        {
            whereClauses.Add("c.area >= @minArea");
        }

        if (query.MaxArea.HasValue)
        {
            whereClauses.Add("c.area <= @maxArea");
        }

        if (!string.IsNullOrWhiteSpace(query.RoomType))
        {
            whereClauses.Add("STRINGEQUALS(c.roomType, @roomType, true)");
        }

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            whereClauses.Add("(CONTAINS(c.title, @keyword, true) OR CONTAINS(c.description, @keyword, true) OR CONTAINS(c.address, @keyword, true))");
        }

        if (query.Latitude.HasValue && query.Longitude.HasValue && query.RadiusInKm.HasValue)
        {
            whereClauses.Add("(ST_DISTANCE(c.location, @location) <= (@radius * 1000) OR ST_DISTANCE(c.Location, @location) <= (@radius * 1000))");
        }

        if (query.Amenities is { Count: > 0 })
        {
            var requestedAmenities = query.Amenities
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .Select(a => a.Trim())
                .ToList();

            for (var i = 0; i < requestedAmenities.Count; i++)
            {
                whereClauses.Add($"ARRAY_CONTAINS(c.amenities, @amenity{i})");
            }
        }

        return string.Join(" AND ", whereClauses);

    }

    private async Task<IReadOnlyList<Room>> ReadDistancePageAsync(
        SearchRoomsQuery query, string whereSql, int offset, int pageSize, CancellationToken ct)
    {
        var origin = new GeoLocation(query.Latitude!.Value, query.Longitude!.Value);
        var descending = query.SortBy!.Trim().EndsWith("desc", StringComparison.OrdinalIgnoreCase);
        var comparer = Comparer<(double Distance, string Id)>.Create((a, b) =>
        {
            var distance = a.Distance.CompareTo(b.Distance);
            return distance != 0 ? distance : StringComparer.Ordinal.Compare(a.Id, b.Id);
        });
        var best = new SortedSet<(double Distance, string Id)>(comparer);
        // Older documents can store coordinates only in a GeoJSON point.
        var projection = BindParameters(new QueryDefinition(
            $"SELECT c.id, c.latitude, c.longitude, IIF(IS_DEFINED(c.location), c.location, c.Location) AS location FROM c WHERE {whereSql}"), query);
        using var coordinates = _container.GetItemQueryIterator<RoomDocument>(projection);
        while (coordinates.HasMoreResults)
        {
            foreach (var row in await coordinates.ReadNextAsync(ct))
            {
                var location = row.ToDomain().GetLocation();
                best.Add((RoomDistanceOrdering.SortKey(origin, location, descending), row.Id));
                if (best.Count > (long)offset + pageSize) best.Remove(best.Max);
            }
        }

        var ids = best.Skip(offset).Select(entry => entry.Id).ToArray();
        if (ids.Length == 0) return [];

        var details = BindParameters(new QueryDefinition(
            $"SELECT * FROM c WHERE ARRAY_CONTAINS(@ids, c.id) AND {whereSql}"), query)
            .WithParameter("@ids", ids);
        using var iterator = _container.GetItemQueryIterator<RoomDocument>(details,
            requestOptions: new QueryRequestOptions { MaxItemCount = ids.Length });
        var rooms = new Dictionary<string, Room>(StringComparer.Ordinal);
        while (iterator.HasMoreResults)
        {
            foreach (var doc in await iterator.ReadNextAsync(ct)) rooms.Add(doc.Id, doc.ToDomain());
        }

        return ids.Where(rooms.ContainsKey).Select(id => rooms[id]).ToList();
    }

    internal static string BuildOrderByClause(SearchRoomsQuery query)
    {
        var normalizedSort = query.SortBy?.Trim().ToLowerInvariant();
        return normalizedSort switch
        {
            "priceasc" or "price_asc" => "ORDER BY c.price ASC, c.id ASC",
            "pricedesc" or "price_desc" => "ORDER BY c.price DESC, c.id ASC",
            "areaasc" or "area_asc" => "ORDER BY c.area ASC, c.id ASC",
            "areadesc" or "area_desc" => "ORDER BY c.area DESC, c.id ASC",
            "newest" => "ORDER BY c.createdAt DESC, c.id DESC",
            _ => "ORDER BY c.id ASC"
        };
    }

    private static QueryDefinition BindParameters(QueryDefinition queryDef, SearchRoomsQuery query)
    {
        if (!string.IsNullOrWhiteSpace(query.CampusId))
        {
            queryDef = queryDef.WithParameter("@campusId", query.CampusId.Trim());
        }

        if (query.MinPrice.HasValue)
        {
            queryDef = queryDef.WithParameter("@minPrice", query.MinPrice.Value);
        }

        if (query.MaxPrice.HasValue)
        {
            queryDef = queryDef.WithParameter("@maxPrice", query.MaxPrice.Value);
        }

        if (query.MinArea.HasValue)
        {
            queryDef = queryDef.WithParameter("@minArea", query.MinArea.Value);
        }

        if (query.MaxArea.HasValue)
        {
            queryDef = queryDef.WithParameter("@maxArea", query.MaxArea.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.RoomType))
        {
            queryDef = queryDef.WithParameter("@roomType", query.RoomType);
        }

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            queryDef = queryDef.WithParameter("@keyword", query.Keyword.Trim());
        }

        if (query.Latitude.HasValue && query.Longitude.HasValue)
        {
            var locationPoint = new
            {
                type = "Point",
                coordinates = new[] { query.Longitude.Value, query.Latitude.Value }
            };
            queryDef = queryDef.WithParameter("@location", locationPoint);

            if (query.RadiusInKm.HasValue)
            {
                queryDef = queryDef.WithParameter("@radius", query.RadiusInKm.Value);
            }
        }

        if (query.Amenities is { Count: > 0 })
        {
            var requestedAmenities = query.Amenities
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .Select(a => a.Trim())
                .ToList();

            for (var i = 0; i < requestedAmenities.Count; i++)
            {
                queryDef = queryDef.WithParameter($"@amenity{i}", requestedAmenities[i]);
            }
        }

        return queryDef;
    }
}
