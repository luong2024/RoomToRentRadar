using System.Security.Cryptography;
using System.Text.Json;
using RoomToRentRadar.Application.UseCases.RoomListings;
using RoomToRentRadar.Application.DTOs;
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
    private readonly SearchQueryNormalizer _queryNormalizer;
    private readonly CampusLocationResolver _locationResolver;
    private readonly RoomListingMapper _mapper;
    private readonly ICacheService? _cacheService;

    public SearchRoomsUseCase(
        IRoomRepository roomRepository,
        ICampusRepository? campusRepository = null,
        ICacheService? cacheService = null)
        : this(roomRepository, new SearchQueryNormalizer(),
            new CampusLocationResolver(campusRepository), new RoomListingMapper(), cacheService)
    {
    }

    public SearchRoomsUseCase(
        IRoomRepository roomRepository,
        SearchQueryNormalizer queryNormalizer,
        CampusLocationResolver locationResolver,
        RoomListingMapper mapper,
        ICacheService? cacheService = null)
    {
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
        _cacheService = cacheService;
        _queryNormalizer = queryNormalizer ?? throw new ArgumentNullException(nameof(queryNormalizer));
        _locationResolver = locationResolver ?? throw new ArgumentNullException(nameof(locationResolver));
        _mapper = mapper ?? throw new ArgumentNullException(nameof(mapper));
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
        query = _queryNormalizer.Normalize(query);

        string? cacheKey = null;
        if (query.CampusId is not null && _cacheService is not null)
        {
            var version = await _cacheService.GetAsync<string>(RoomListingCacheInvalidator.VersionKey(query.CampusId), cancellationToken) ?? "1";
            var fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(query, CacheKeyJsonOptions)));
            cacheKey = $"rooms:search:v{version}:{fingerprint}";
            var cached = await _cacheService.GetAsync<UnifiedRoomSearchResult>(cacheKey, cancellationToken);
            if (cached is not null) return cached;
        }

        var resolvedQuery = await _locationResolver.ResolveAsync(query, cancellationToken);
        _queryNormalizer.ValidateResolvedQuery(resolvedQuery);

        var (items, totalCount) = await _roomRepository.SearchAsync(resolvedQuery, cancellationToken);

        // AC4: Bắt buộc chỉ trả về các phòng có Status == Available và IsVerified == true
        var validRooms = items
            .Where(r => r.Status == RoomStatus.Available && r.IsVerified)
            .ToList();

        var dtos = validRooms.Select(room => _mapper.ToListing(room, resolvedQuery.Latitude, resolvedQuery.Longitude)).ToList();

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

}
