using System.Collections.Concurrent;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using DetailRoomStatus = RoomToRentRadar.Domain.Entities.RoomStatus;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.InMemory;

public class InMemoryRoomRepository : IRoomRepository, ILandlordRoomReader
{
    private readonly ConcurrentDictionary<string, Room> _rooms = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _projectionVersions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _allocatedSequences = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _removedTombstones = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string RoomId, Guid SyncId), long> _syncSequences = new();
    private readonly object _mutationLock = new();
    private long _etagSequence;

    public InMemoryRoomRepository()
    {
    }

    public InMemoryRoomRepository(IEnumerable<Room> initialRooms)
    {
        foreach (var room in initialRooms)
        {
            Upsert(room);
        }
    }

    public void Upsert(Room room)
    {
        ArgumentNullException.ThrowIfNull(room);
        lock (_mutationLock)
        {
            var etag = NextEtag();
            var stored = Clone(room);
            stored.ConcurrencyToken = etag;
            _rooms[stored.Id] = stored;
            room.ConcurrencyToken = etag;
        }
    }

    internal IReadOnlyList<Room> GetAllSnapshot()
    {
        lock (_mutationLock)
        {
            return _rooms.Values.Select(Clone).ToList();
        }
    }

    internal Room? GetSnapshotById(string roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return null;
        }

        lock (_mutationLock)
        {
            return _rooms.TryGetValue(roomId.Trim(), out var existing) ? Clone(existing) : null;
        }
    }

    internal void CompareAndSwapModeration(Room room)
    {
        ArgumentNullException.ThrowIfNull(room);
        if (string.IsNullOrWhiteSpace(room.Id))
        {
            throw new ArgumentException("Room ID is required.", nameof(room));
        }

        lock (_mutationLock)
        {
            var key = room.Id.Trim();
            if (!_rooms.TryGetValue(key, out var existing))
            {
                throw new NotFoundException($"Room '{room.Id}' was not found.");
            }

            if (string.IsNullOrWhiteSpace(room.ConcurrencyToken) ||
                !string.Equals(existing.ConcurrencyToken, room.ConcurrencyToken, StringComparison.Ordinal))
            {
                throw new ConcurrencyConflictException(
                    $"Room '{room.Id}' was modified concurrently. Please refresh and retry.");
            }

            var newEtag = NextEtag();
            var syncId = room.ModerationStatus is ModerationStatus.Approved or ModerationStatus.Rejected or ModerationStatus.Removed
                ? Guid.NewGuid()
                : (Guid?)null;

            var updated = Clone(room);
            updated.Id = existing.Id;
            updated.Latitude = existing.Latitude;
            updated.Longitude = existing.Longitude;
            updated.ConcurrencyToken = newEtag;
            updated.PendingSyncId = syncId;

            _rooms[existing.Id] = updated;
            room.ConcurrencyToken = newEtag;
            room.PendingSyncId = syncId;
        }
    }

    internal bool TryCompleteModerationSync(string roomId, Guid syncId)
    {
        if (string.IsNullOrWhiteSpace(roomId) || syncId == Guid.Empty)
        {
            return false;
        }

        lock (_mutationLock)
        {
            if (!_rooms.TryGetValue(roomId.Trim(), out var existing) || existing.PendingSyncId != syncId)
            {
                return false;
            }

            existing.PendingSyncId = null;
            return true;
        }
    }

    internal long GetProjectionVersion(string roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return 0;
        }

        lock (_mutationLock)
        {
            return _projectionVersions.TryGetValue(roomId.Trim(), out var version) ? version : 0;
        }
    }

    internal bool IsRemovedTombstone(string roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return false;
        }

        lock (_mutationLock)
        {
            return _removedTombstones.Contains(roomId.Trim());
        }
    }

    internal long GetOrAllocateSyncSequence(string roomId, Guid? syncId)
    {
        var key = roomId.Trim();
        lock (_mutationLock)
        {
            if (syncId.HasValue && _syncSequences.TryGetValue((key.ToLowerInvariant(), syncId.Value), out var existingSeq))
            {
                return existingSeq;
            }

            var currentAllocated = _allocatedSequences.TryGetValue(key, out var alloc) ? alloc : 0;
            var currentVersion = _projectionVersions.TryGetValue(key, out var v) ? v : 0;
            var next = Math.Max(currentAllocated, currentVersion) + 1;
            _allocatedSequences[key] = next;
            if (syncId.HasValue)
            {
                _syncSequences[(key.ToLowerInvariant(), syncId.Value)] = next;
            }
            return next;
        }
    }

    internal bool TryStampProjectionVersion(string roomId, Guid? syncId, long sequence)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return false;
        }

        var key = roomId.Trim();
        lock (_mutationLock)
        {
            if (_removedTombstones.Contains(key) ||
                !_rooms.TryGetValue(key, out var existing) ||
                existing.IsRemoved ||
                !existing.IsDisplayable)
            {
                return false;
            }

            if (syncId.HasValue && existing.PendingSyncId != syncId.Value)
            {
                return false;
            }

            var current = _projectionVersions.TryGetValue(key, out var v) ? v : 0;
            if (sequence < current)
            {
                return false;
            }

            _projectionVersions[key] = sequence;
            _allocatedSequences[key] = Math.Max(_allocatedSequences.GetValueOrDefault(key), sequence);
            return true;
        }
    }

    internal bool TryStampHiddenProjectionVersion(string roomId, Guid? syncId, long sequence)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return false;
        }

        var key = roomId.Trim();
        lock (_mutationLock)
        {
            if (!_rooms.TryGetValue(key, out var existing) || existing.IsDisplayable)
            {
                return false;
            }

            if (syncId.HasValue && existing.PendingSyncId != syncId.Value)
            {
                return false;
            }

            var current = _projectionVersions.TryGetValue(key, out var v) ? v : 0;
            if (existing.ModerationStatus == ModerationStatus.Removed)
            {
                _removedTombstones.Add(key);
                var next = Math.Max(current, sequence);
                _projectionVersions[key] = next;
                _allocatedSequences[key] = Math.Max(_allocatedSequences.GetValueOrDefault(key), next);
                return true;
            }

            if (sequence < current)
            {
                return false;
            }

            _projectionVersions[key] = sequence;
            _allocatedSequences[key] = Math.Max(_allocatedSequences.GetValueOrDefault(key), sequence);
            return true;
        }
    }

    public bool Remove(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        lock (_mutationLock)
        {
            return _rooms.TryRemove(id.Trim(), out _);
        }
    }

    public Task<Room> CreateAsync(Room room, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(room);
        _ = GeoLocation.FromOptional(room.Latitude, room.Longitude);
        lock (_mutationLock)
        {
            if (_rooms.ContainsKey(room.Id))
            {
                throw new ConcurrencyConflictException($"A room with id '{room.Id}' already exists.");
            }

            var etag = NextEtag();
            var stored = Clone(room);
            stored.ConcurrencyToken = etag;
            stored.PendingSyncId = stored.IsDisplayable && stored.GetLocation() is not null
                ? Guid.NewGuid()
                : null;
            _rooms[stored.Id] = stored;
            room.ConcurrencyToken = etag;
            room.PendingSyncId = stored.PendingSyncId;
            return Task.FromResult(Clone(stored));
        }
    }

    public Task UpdateAsync(Room room, GeoLocation? locationUpdate = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(room);
        lock (_mutationLock)
        {
            if (!_rooms.TryGetValue(room.Id, out var existing))
            {
                throw new NotFoundException($"Room '{room.Id}' was not found.");
            }

            if (!string.IsNullOrWhiteSpace(room.ConcurrencyToken) &&
                !string.Equals(existing.ConcurrencyToken, room.ConcurrencyToken, StringComparison.Ordinal))
            {
                throw new ConcurrencyConflictException("The listing was changed by another request. Reload it and retry.");
            }

            var stored = Clone(room);
            if (locationUpdate is { } location)
            {
                stored.SetLocation(location);
                room.SetLocation(location);
            }
            else
            {
                stored.Latitude = existing.Latitude;
                stored.Longitude = existing.Longitude;
                room.Latitude = existing.Latitude;
                room.Longitude = existing.Longitude;
            }

            var newEtag = NextEtag();
            stored.ConcurrencyToken = newEtag;
            stored.GalleryStateVersion = Math.Max(existing.GalleryStateVersion, room.GalleryStateVersion);
            var shouldHide = (stored.Status == DetailRoomStatus.Pending && !stored.IsVerified && !stored.IsPublished) ||
                             stored.ModerationStatus is ModerationStatus.Rejected or ModerationStatus.Unpublished or ModerationStatus.Removed;
            // Landlord edit/unpublish/publish supersedes any prior projection sync intent.
            stored.PendingSyncId = shouldHide
                ? Guid.NewGuid()
                : stored.IsDisplayable && stored.GetLocation() is not null
                    ? Guid.NewGuid()
                    : null;

            _rooms[stored.Id] = stored;
            room.ConcurrencyToken = newEtag;
            room.GalleryStateVersion = stored.GalleryStateVersion;
            room.PendingSyncId = stored.PendingSyncId;
            return Task.CompletedTask;
        }
    }

    public Task<Room?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return Task.FromResult<Room?>(null);
        }

        lock (_mutationLock)
        {
            _rooms.TryGetValue(id.Trim(), out var room);
            return Task.FromResult(room);
        }
    }

    public Task<bool> AssignLandlordAsync(string roomId, Guid landlordId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId) || landlordId == Guid.Empty)
        {
            return Task.FromResult(false);
        }

        lock (_mutationLock)
        {
            if (!_rooms.TryGetValue(roomId.Trim(), out var room))
            {
                return Task.FromResult(false);
            }

            room.LandlordId = landlordId;
            room.ConcurrencyToken = NextEtag();
            return Task.FromResult(true);
        }
    }

    public Task<IReadOnlyList<Room>> GetByIdsAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default)
    {
        if (ids is null || ids.Count == 0)
        {
            return Task.FromResult<IReadOnlyList<Room>>(Array.Empty<Room>());
        }

        lock (_mutationLock)
        {
            var results = new List<Room>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var rawId in ids)
            {
                if (string.IsNullOrWhiteSpace(rawId))
                {
                    continue;
                }

                var trimmed = rawId.Trim();
                if (seen.Add(trimmed) && _rooms.TryGetValue(trimmed, out var room))
                {
                    results.Add(Clone(room));
                }
            }

            return Task.FromResult<IReadOnlyList<Room>>(results);
        }
    }

    private string NextEtag() => $"etag-{Interlocked.Increment(ref _etagSequence)}";

    internal static Room Clone(Room source)
    {
        var copy = new Room
        {
            Id = source.Id,
            CampusId = source.CampusId,
            Title = source.Title,
            Description = source.Description,
            Price = source.Price,
            Area = source.Area,
            Address = source.Address,
            ThumbnailUrl = source.ThumbnailUrl,
            CoverImageId = source.CoverImageId,
            ImageUrls = source.ImageUrls?.ToList() ?? [],
            IsVerified = source.IsVerified,
            IsPublished = source.IsPublished,
            RequiresAdminApproval = source.RequiresAdminApproval,
            GalleryStateVersion = source.GalleryStateVersion,
            Status = source.Status,
            ModerationStatus = source.ModerationStatus,
            ModeratedBy = source.ModeratedBy,
            ModeratedAt = source.ModeratedAt,
            RejectionReason = source.RejectionReason,
            RemovalReason = source.RemovalReason,
            RemovedByAdminId = source.RemovedByAdminId,
            RemovedAtUtc = source.RemovedAtUtc,
            Deposit = source.Deposit,
            RoomType = source.RoomType,
            Bedrooms = source.Bedrooms,
            Bathrooms = source.Bathrooms,
            Amenities = source.Amenities?.ToList() ?? [],
            HouseRules = source.HouseRules?.ToList() ?? [],
            LandlordId = source.LandlordId,
            LandlordPhone = source.LandlordPhone,
            ConcurrencyToken = source.ConcurrencyToken,
            PendingSyncId = source.PendingSyncId,
            PendingGallerySync = source.PendingGallerySync?.DeepCopy(),
            LastUpdateIdempotencyKey = source.LastUpdateIdempotencyKey,
            LastWriteOperationId = source.LastWriteOperationId,
            LastUpdatedDate = source.LastUpdatedDate,
            Latitude = source.Latitude,
            Longitude = source.Longitude,
            AvailableRoomCount = source.AvailableRoomCount,
            MaxOccupants = source.MaxOccupants,
            AvailableFrom = source.AvailableFrom,
            RentalFees = source.RentalFees,
            AdministrativeAddress = source.AdministrativeAddress,
            ContactInformation = source.ContactInformation,
            Facilities = source.Facilities,
            RentalRules = source.RentalRules,
            CreatedAt = source.CreatedAt
        };
        return copy;
    }

    public Task<IReadOnlyList<Room>> GetSimilarRoomsAsync(string roomId, decimal price, double area, CancellationToken cancellationToken = default)
    {
        var minPrice = price * 0.7m;
        var maxPrice = price * 1.3m;
        var minArea = area * 0.7;
        var maxArea = area * 1.3;

        var similar = GetAllSnapshot()
            .Where(r => !string.Equals(r.Id, roomId, StringComparison.OrdinalIgnoreCase) &&
                        r.IsDisplayable &&
                        r.Price >= minPrice && r.Price <= maxPrice &&
                        r.Area >= minArea && r.Area <= maxArea)
            .Take(5)
            .ToList();

        return Task.FromResult<IReadOnlyList<Room>>(similar);
    }

    public Task<(IReadOnlyList<Room> Items, int TotalCount)> SearchAsync(
        SearchRoomsQuery query,
        CancellationToken ct = default)
    {
        var filtered = ApplyFilters(query);
        var ordered = ApplySorting(filtered, query);

        var list = ordered.ToList();
        var totalCount = list.Count;

        // 7. Phân trang (Pagination)
        var pageNumber = Math.Max(1, query.PageNumber);
        var pageSize = Math.Clamp(query.PageSize <= 0 ? SearchRoomsQuery.DefaultPageSize : query.PageSize, 1, SearchRoomsQuery.MaxPageSize);
        long rawOffset = ((long)pageNumber - 1) * pageSize;

        var pagedItems = rawOffset >= totalCount || rawOffset > int.MaxValue
            ? new List<Room>()
            : list.Skip((int)rawOffset).Take(pageSize).ToList();

        return Task.FromResult<(IReadOnlyList<Room> Items, int TotalCount)>((pagedItems, totalCount));
    }
    private IEnumerable<Room> ApplyFilters(SearchRoomsQuery query)
    {
        // Filter publicly displayable listings (Available, not Rejected/Unpublished, and Verified or Published).
        var filtered = GetAllSnapshot().Where(r => r.IsDisplayable);

        // 1b. Lọc theo CampusId (nếu có)
        if (!string.IsNullOrWhiteSpace(query.CampusId))
        {
            var campusId = query.CampusId.Trim();
            filtered = filtered.Where(r => string.Equals(r.CampusId, campusId, StringComparison.Ordinal));
        }

        // 2. Lọc Giá (Price)
        if (query.MinPrice.HasValue)
        {
            filtered = filtered.Where(r => r.Price >= query.MinPrice.Value);
        }

        if (query.MaxPrice.HasValue)
        {
            filtered = filtered.Where(r => r.Price <= query.MaxPrice.Value);
        }

        // 3. Lọc Diện tích (Area)
        if (query.MinArea.HasValue)
        {
            filtered = filtered.Where(r => r.Area >= query.MinArea.Value);
        }

        if (query.MaxArea.HasValue)
        {
            filtered = filtered.Where(r => r.Area <= query.MaxArea.Value);
        }

        // 4. Lọc Loại phòng (RoomType)
        if (!string.IsNullOrWhiteSpace(query.RoomType))
        {
            filtered = filtered.Where(r => string.Equals(r.RoomType, query.RoomType, StringComparison.OrdinalIgnoreCase));
        }

        // 5. Lọc Từ khóa (Keyword trong Title, Description, Address)
        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var keyword = query.Keyword.Trim();
            filtered = filtered.Where(r =>
                (r.Title != null && r.Title.Contains(keyword, StringComparison.OrdinalIgnoreCase)) ||
                (r.Description != null && r.Description.Contains(keyword, StringComparison.OrdinalIgnoreCase)) ||
                (r.Address != null && r.Address.Contains(keyword, StringComparison.OrdinalIgnoreCase)));
        }

        // 6. Lọc Bán kính (RadiusInKm) theo công thức Haversine
        if (query.Latitude.HasValue && query.Longitude.HasValue && query.RadiusInKm.HasValue)
        {
            var userLat = query.Latitude.Value;
            var userLon = query.Longitude.Value;
            var radius = query.RadiusInKm.Value;

            filtered = filtered.Where(r =>
                r.Latitude.HasValue &&
                r.Longitude.HasValue &&
                GeoDistanceCalculator.ExactDistanceKm(userLat, userLon, r.Latitude.Value, r.Longitude.Value) <= radius);
        }

        // 7. Lọc Tiện ích (Amenities) - Phòng phải chứa TẤT CẢ tiện ích được yêu cầu
        if (query.Amenities is { Count: > 0 })
        {
            var requestedAmenities = query.Amenities
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .Select(a => a.Trim())
                .ToList();

            if (requestedAmenities.Count > 0)
            {
                filtered = filtered.Where(r =>
                    r.Amenities != null &&
                    requestedAmenities.All(req =>
                        r.Amenities.Any(amenity =>
                            string.Equals(amenity, req, StringComparison.OrdinalIgnoreCase) ||
                            amenity.Contains(req, StringComparison.OrdinalIgnoreCase))));
            }
        }

        return filtered;
    }

    private static IEnumerable<Room> ApplySorting(IEnumerable<Room> filtered, SearchRoomsQuery query)
    {
        // Sắp xếp (Sorting) trước khi phân trang (Pagination)
        var normalizedSort = query.SortBy?.Trim().ToLowerInvariant();
        IEnumerable<Room> ordered = normalizedSort switch
        {
            "priceasc" or "price_asc" => filtered.OrderBy(r => r.Price).ThenBy(r => r.Id, StringComparer.Ordinal),
            "pricedesc" or "price_desc" => filtered.OrderByDescending(r => r.Price).ThenBy(r => r.Id, StringComparer.Ordinal),
            "areaasc" or "area_asc" => filtered.OrderBy(r => r.Area).ThenBy(r => r.Id, StringComparer.Ordinal),
            "areadesc" or "area_desc" => filtered.OrderByDescending(r => r.Area).ThenBy(r => r.Id, StringComparer.Ordinal),
            "distanceasc" or "distance_asc" or "distancedesc" or "distance_desc" when query.Latitude.HasValue && query.Longitude.HasValue =>
                RoomDistanceOrdering.Apply(filtered, query),
            "newest" => filtered.OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id, StringComparer.Ordinal),
            _ => filtered.OrderBy(r => r.Id, StringComparer.Ordinal)
        };

        return ordered;
    }

    public Task<IReadOnlyList<Room>> GetByLandlordIdAsync(Guid landlordId, CancellationToken cancellationToken = default)
    {
        if (landlordId == Guid.Empty)
        {
            return Task.FromResult<IReadOnlyList<Room>>(Array.Empty<Room>());
        }

        var owned = _rooms.Values
            .Where(room => room.LandlordId == landlordId)
            .ToList();

        return Task.FromResult<IReadOnlyList<Room>>(owned);
    }
}
