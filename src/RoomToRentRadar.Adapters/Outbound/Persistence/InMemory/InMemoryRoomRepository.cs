using System.Collections.Concurrent;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.InMemory;

public class InMemoryRoomRepository : IRoomRepository, ILandlordRoomReader
{
    private readonly ConcurrentDictionary<string, Room> _rooms = new(StringComparer.OrdinalIgnoreCase);

    public InMemoryRoomRepository()
    {
    }

    public InMemoryRoomRepository(IEnumerable<Room> initialRooms)
    {
        foreach (var room in initialRooms)
        {
            _rooms[room.Id] = room;
        }
    }

    public void Upsert(Room room)
    {
        ArgumentNullException.ThrowIfNull(room);
        _rooms[room.Id] = room;
    }

    public bool Remove(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        return _rooms.TryRemove(id.Trim(), out _);
    }

    public Task<Room> CreateAsync(Room room, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(room);
        _ = GeoLocation.FromOptional(room.Latitude, room.Longitude);
        if (!_rooms.TryAdd(room.Id, room))
        {
            throw new InvalidOperationException($"A room with id '{room.Id}' already exists.");
        }
        return Task.FromResult(room);
    }

    public Task UpdateAsync(Room room, GeoLocation? locationUpdate = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(room);
        if (!_rooms.TryGetValue(room.Id, out var existing))
        {
            throw new NotFoundException($"Room '{room.Id}' was not found.");
        }
        if (locationUpdate is { } location)
        {
            room.SetLocation(location);
        }
        else
        {
            room.Latitude = existing.Latitude;
            room.Longitude = existing.Longitude;
        }

        _rooms[room.Id] = room;
        return Task.CompletedTask;
    }

    public Task<Room?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return Task.FromResult<Room?>(null);
        }

        _rooms.TryGetValue(id.Trim(), out var room);
        return Task.FromResult(room);
    }

    public Task<bool> AssignLandlordAsync(string roomId, Guid landlordId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId) || landlordId == Guid.Empty)
        {
            return Task.FromResult(false);
        }

        if (!_rooms.TryGetValue(roomId.Trim(), out var room))
        {
            return Task.FromResult(false);
        }

        room.LandlordId = landlordId;
        return Task.FromResult(true);
    }

    public Task<IReadOnlyList<Room>> GetByIdsAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default)
    {
        if (ids is null || ids.Count == 0)
        {
            return Task.FromResult<IReadOnlyList<Room>>(Array.Empty<Room>());
        }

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
                results.Add(room);
            }
        }

        return Task.FromResult<IReadOnlyList<Room>>(results);
    }

    public Task<IReadOnlyList<Room>> GetSimilarRoomsAsync(string roomId, decimal price, double area, CancellationToken cancellationToken = default)
    {
        var minPrice = price * 0.7m;
        var maxPrice = price * 1.3m;
        var minArea = area * 0.7;
        var maxArea = area * 1.3;

        var similar = _rooms.Values
            .Where(r => !string.Equals(r.Id, roomId, StringComparison.OrdinalIgnoreCase) &&
                        r.Status == RoomStatus.Available &&
                        r.IsVerified &&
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
        // 1. Lọc Available và Verified (AC4)
        var filtered = _rooms.Values.Where(r => r.Status == RoomStatus.Available && r.IsVerified);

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
                CalculateHaversineDistanceKm(userLat, userLon, r.Latitude.Value, r.Longitude.Value) <= radius);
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

    private static double CalculateHaversineDistanceKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double EarthRadiusKm = 6371.0;

        var dLat = DegreesToRadians(lat2 - lat1);
        var dLon = DegreesToRadians(lon2 - lon1);

        var rLat1 = DegreesToRadians(lat1);
        var rLat2 = DegreesToRadians(lat2);

        var a = Math.Sin(dLat / 2.0) * Math.Sin(dLat / 2.0) +
                Math.Sin(dLon / 2.0) * Math.Sin(dLon / 2.0) * Math.Cos(rLat1) * Math.Cos(rLat2);
        var c = 2.0 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1.0 - a));

        return EarthRadiusKm * c;
    }

    private static double DegreesToRadians(double degrees) => degrees * Math.PI / 180.0;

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
