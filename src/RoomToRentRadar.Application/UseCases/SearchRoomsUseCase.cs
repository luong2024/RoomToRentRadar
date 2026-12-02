using System.Security.Cryptography;
using System.Text.Json;
using RoomToRentRadar.Application.UseCases.RoomListings;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.UseCases;

public class SearchRoomsUseCase : ISearchRoomsUseCase
{
    public const int MaxPageSize = SearchRoomsQuery.MaxPageSize;
    public const int DefaultPageSize = SearchRoomsQuery.DefaultPageSize;
    public const int MaxPageNumber = 100_000;

    private static readonly JsonSerializerOptions CacheKeyJsonOptions = new()
    {
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    private readonly IRoomRepository _roomRepository;
    private readonly ICampusRepository? _campusRepository;
    private readonly ICacheService? _cacheService;

    public SearchRoomsUseCase(
        IRoomRepository roomRepository,
        ICampusRepository? campusRepository = null,
        ICacheService? cacheService = null)
    {
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
        _campusRepository = campusRepository;
        _cacheService = cacheService;
    }

    public async Task<SearchRoomsResult> ExecuteAsync(
        SearchRoomsQuery query,
        CancellationToken cancellationToken = default)
    {
        var unified = await ExecuteUnifiedAsync(query, cancellationToken);

        return unified.ToLegacyResult();
    }

    public async Task<UnifiedRoomSearchResult> ExecuteUnifiedAsync(
        SearchRoomsQuery query,
        CancellationToken cancellationToken = default)
    {
        query ??= new SearchRoomsQuery();

        var normalizedKeyword = string.IsNullOrWhiteSpace(query.Keyword) ? null : query.Keyword.Trim();
        var normalizedCampusId = string.IsNullOrWhiteSpace(query.CampusId) ? null : query.CampusId.Trim();

        ValidateCoordinates(query.Latitude, query.Longitude);

        var normalizedSortBy = NormalizeSortBy(query.SortBy, query.SortOrder);
        query = query with
        {
            CampusId = normalizedCampusId,
            Keyword = normalizedKeyword,
            SortBy = normalizedSortBy,
            SortOrder = null
        };

        string? cacheKey = null;
        if (normalizedCampusId is not null && _cacheService is not null)
        {
            var version = await _cacheService.GetAsync<string>(RoomListingCacheInvalidator.VersionKey(normalizedCampusId), cancellationToken) ?? "1";
            var fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(query, CacheKeyJsonOptions)));
            cacheKey = $"rooms:search:v{version}:{fingerprint}";
            var cached = await _cacheService.GetAsync<UnifiedRoomSearchResult>(cacheKey, cancellationToken);
            if (cached is not null) return cached;
        }

        var effectiveLatitude = query.Latitude;
        var effectiveLongitude = query.Longitude;

        if (normalizedCampusId is not null && _campusRepository is not null)
        {
            var campus = await _campusRepository.GetByIdAsync(normalizedCampusId, cancellationToken);
            if (campus is null)
            {
                throw new CampusNotFoundException(normalizedCampusId);
            }

            if (!effectiveLatitude.HasValue && !effectiveLongitude.HasValue)
            {
                effectiveLatitude = campus.Location.Latitude;
                effectiveLongitude = campus.Location.Longitude;
            }
        }

        var resolvedQuery = query with
        {
            Latitude = effectiveLatitude,
            Longitude = effectiveLongitude
        };

        ValidateQuery(resolvedQuery);

        var (items, totalCount) = await _roomRepository.SearchAsync(resolvedQuery, cancellationToken);

        // AC4: Bắt buộc chỉ trả về các phòng có Status == Available và IsVerified == true
        var validRooms = items
            .Where(r => r.Status == RoomStatus.Available && r.IsVerified)
            .ToList();

        var dtos = validRooms.Select(r => new RoomListingDto(
            Id: r.Id,
            Title: r.Title,
            MonthlyRent: r.Price,
            Currency: "VND",
            AreaSquareMeters: r.Area,
            DistanceToCampusKm: CalculateHaversineDistanceKm(resolvedQuery.Latitude, resolvedQuery.Longitude, r.Latitude, r.Longitude),
            IsVerified: r.IsVerified,
            Address: r.Address,
            ThumbnailUrl: r.ThumbnailUrl,
            CampusId: r.CampusId,
            RoomType: r.RoomType,
            Amenities: r.Amenities,
            CreatedAt: r.CreatedAt != default ? new DateTimeOffset(r.CreatedAt, TimeSpan.Zero) : DateTimeOffset.UtcNow
        )).ToList();

        var pageSize = Math.Clamp(resolvedQuery.PageSize <= 0 ? DefaultPageSize : resolvedQuery.PageSize, 1, MaxPageSize);
        var currentPage = Math.Max(1, resolvedQuery.PageNumber);
        var activeFilters = DetermineActiveFilters(resolvedQuery);

        var result = new UnifiedRoomSearchResult(
            new PagedResult<RoomListingDto>(dtos, currentPage, pageSize, totalCount),
            activeFilters);

        if (cacheKey is not null)
        {
            await _cacheService!.SetAsync(cacheKey, result, RoomListingCachePolicy.CacheTtl, cancellationToken);
        }

        return result;
    }

    private static void ValidateCoordinates(double? latitude, double? longitude)
    {
        if (latitude.HasValue != longitude.HasValue)
        {
            throw new ArgumentException("Cần cung cấp đầy đủ cả Latitude và Longitude.");
        }

        if (latitude.HasValue && (!double.IsFinite(latitude.Value) || latitude.Value < -90 || latitude.Value > 90))
        {
            throw new ArgumentException("Latitude không hợp lệ (-90 đến 90).");
        }

        if (longitude.HasValue && (!double.IsFinite(longitude.Value) || longitude.Value < -180 || longitude.Value > 180))
        {
            throw new ArgumentException("Longitude không hợp lệ (-180 đến 180).");
        }
    }

    private static string? NormalizeSortBy(string? sortBy, string? sortOrder)
    {
        if (!string.IsNullOrWhiteSpace(sortOrder))
        {
            var normalizedOrder = sortOrder.Trim().ToLowerInvariant();
            if (normalizedOrder is not ("asc" or "desc"))
            {
                throw new ArgumentException("SortOrder phải là 'asc' hoặc 'desc'.");
            }
        }

        if (string.IsNullOrWhiteSpace(sortBy))
        {
            return null;
        }

        var desc = string.Equals(sortOrder?.Trim(), "desc", StringComparison.OrdinalIgnoreCase);
        var token = sortBy.Trim().ToLowerInvariant();

        return token switch
        {
            "distance" => desc ? "distance_desc" : "distance_asc",
            "price" => desc ? "price_desc" : "price_asc",
            "area" => desc ? "area_desc" : "area_asc",
            "priceasc" or "price_asc" => "price_asc",
            "pricedesc" or "price_desc" => "price_desc",
            "areaasc" or "area_asc" => "area_asc",
            "areadesc" or "area_desc" => "area_desc",
            "distanceasc" or "distance_asc" => "distance_asc",
            "distancedesc" or "distance_desc" => "distance_desc",
            "newest" => "newest",
            _ => throw new ArgumentException($"SortBy '{sortBy}' không hợp lệ.")
        };
    }

    private static void ValidateQuery(SearchRoomsQuery query)
    {
        if (query.PageNumber < 1)
        {
            throw new ArgumentException("PageNumber phải lớn hơn hoặc bằng 1.");
        }

        if (query.PageNumber > MaxPageNumber)
        {
            throw new ArgumentException($"PageNumber không được vượt quá {MaxPageNumber}.");
        }

        if (query.PageSize < 1)
        {
            throw new ArgumentException("PageSize phải lớn hơn hoặc bằng 1.");
        }

        if (query.PageSize > MaxPageSize)
        {
            throw new ArgumentException($"PageSize không được vượt quá {MaxPageSize}.");
        }

        if (query.MinPrice.HasValue && query.MaxPrice.HasValue && query.MinPrice.Value > query.MaxPrice.Value)
        {
            throw new ArgumentException("MinPrice không được lớn hơn MaxPrice.");
        }

        if (query.MinPrice.HasValue && query.MinPrice.Value < 0)
        {
            throw new ArgumentException("MinPrice không được âm.");
        }

        if (query.MaxPrice.HasValue && query.MaxPrice.Value < 0)
        {
            throw new ArgumentException("MaxPrice không được âm.");
        }

        if (query.MinArea.HasValue && query.MaxArea.HasValue && query.MinArea.Value > query.MaxArea.Value)
        {
            throw new ArgumentException("MinArea không được lớn hơn MaxArea.");
        }

        if (query.MinArea.HasValue && query.MinArea.Value < 0)
        {
            throw new ArgumentException("MinArea không được âm.");
        }

        if (query.MaxArea.HasValue && query.MaxArea.Value < 0)
        {
            throw new ArgumentException("MaxArea không được âm.");
        }

        if (query.RadiusInKm.HasValue && query.RadiusInKm.Value <= 0)
        {
            throw new ArgumentException("RadiusInKm phải lớn hơn 0.");
        }

        if (query.RadiusInKm.HasValue && (!query.Latitude.HasValue || !query.Longitude.HasValue))
        {
            throw new ArgumentException("Tọa độ Latitude và Longitude là bắt buộc khi sử dụng lọc theo bán kính RadiusInKm.");
        }

        var isDistanceSort = string.Equals(query.SortBy, "distance_asc", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(query.SortBy, "distance_desc", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(query.SortBy, "DistanceAsc", StringComparison.OrdinalIgnoreCase);

        if (isDistanceSort && (!query.Latitude.HasValue || !query.Longitude.HasValue))
        {
            throw new ArgumentException("Tọa độ Latitude và Longitude là bắt buộc khi sắp xếp theo khoảng cách.");
        }
    }

    private static IReadOnlyList<string> DetermineActiveFilters(SearchRoomsQuery query)
    {
        var filters = new List<string>();

        if (query.MinPrice.HasValue) filters.Add("MinPrice");
        if (query.MaxPrice.HasValue) filters.Add("MaxPrice");
        if (query.MinArea.HasValue) filters.Add("MinArea");
        if (query.MaxArea.HasValue) filters.Add("MaxArea");
        if (!string.IsNullOrWhiteSpace(query.RoomType)) filters.Add("RoomType");
        if (!string.IsNullOrWhiteSpace(query.Keyword)) filters.Add("Keyword");
        if (query.Latitude.HasValue) filters.Add("Latitude");
        if (query.Longitude.HasValue) filters.Add("Longitude");
        if (query.RadiusInKm.HasValue) filters.Add("RadiusInKm");
        if (query.Amenities is { Count: > 0 }) filters.Add("Amenities");

        return filters;
    }

    private static double? CalculateHaversineDistanceKm(
        double? userLat,
        double? userLon,
        double? roomLat,
        double? roomLon)
    {
        if (!userLat.HasValue || !userLon.HasValue || !roomLat.HasValue || !roomLon.HasValue)
        {
            return null;
        }

        const double EarthRadiusKm = 6371.0;

        var dLat = DegreesToRadians(roomLat.Value - userLat.Value);
        var dLon = DegreesToRadians(roomLon.Value - userLon.Value);

        var rUserLat = DegreesToRadians(userLat.Value);
        var rRoomLat = DegreesToRadians(roomLat.Value);

        var a = Math.Sin(dLat / 2.0) * Math.Sin(dLat / 2.0) +
                Math.Sin(dLon / 2.0) * Math.Sin(dLon / 2.0) * Math.Cos(rUserLat) * Math.Cos(rRoomLat);
        var c = 2.0 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1.0 - a));

        var distance = EarthRadiusKm * c;
        return Math.Round(distance, 2);
    }

    private static double DegreesToRadians(double degrees) => degrees * Math.PI / 180.0;
}
