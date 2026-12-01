using System.Globalization;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.RoomListings;

namespace RoomToRentRadar.Services.RoomListings;

/// <summary>
/// Fetches paginated, sorted, and searched room listings from the unified backend API (GET api/v1/rooms)
/// via <see cref="IApiClient"/>.
/// </summary>
public sealed class RoomListingsService : IRoomListingsService
{
    public const string DefaultCampusId = "campus-ictu";
    public const double IctuCampusLatitude = 21.5852;
    public const double IctuCampusLongitude = 105.8073;

    private readonly IApiClient _apiClient;

    public RoomListingsService(IApiClient apiClient)
    {
        ArgumentNullException.ThrowIfNull(apiClient);
        _apiClient = apiClient;
    }

    public async Task<PagedResponse<RoomListItemModel>> GetRoomListingsAsync(
        int page,
        int pageSize,
        RoomSortOption sortBy = RoomSortOption.DistanceAsc,
        string? search = null,
        RoomFilterCriteria? filter = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

        var (sortByParam, sortOrderParam) = sortBy.ToApiSortParameters();
        var queryParams = new List<string>
        {
            $"campusId={DefaultCampusId}",
            $"page={page}",
            $"pageSize={pageSize}",
            $"sortBy={sortByParam}",
            $"sortOrder={sortOrderParam}"
        };

        if (!string.IsNullOrWhiteSpace(search))
        {
            queryParams.Add($"keyword={Uri.EscapeDataString(search.Trim())}");
        }

        if (filter is not null)
        {
            if (filter.MinPrice.HasValue)
            {
                queryParams.Add($"minPrice={filter.MinPrice.Value.ToString(CultureInfo.InvariantCulture)}");
            }

            if (filter.MaxPrice.HasValue)
            {
                queryParams.Add($"maxPrice={filter.MaxPrice.Value.ToString(CultureInfo.InvariantCulture)}");
            }

            if (!string.IsNullOrWhiteSpace(filter.RoomType) &&
                !string.Equals(filter.RoomType, "all", StringComparison.OrdinalIgnoreCase))
            {
                queryParams.Add($"roomType={Uri.EscapeDataString(filter.RoomType.Trim())}");
            }

            if (filter.Amenities is { Count: > 0 })
            {
                foreach (var amenity in filter.Amenities.Where(a => !string.IsNullOrWhiteSpace(a)))
                {
                    queryParams.Add($"amenities={Uri.EscapeDataString(amenity.Trim())}");
                }
            }
        }

        var endpoint = $"api/v1/rooms?{string.Join("&", queryParams)}";

        var response = await _apiClient.GetAsync<PagedResponse<RoomListingApiDto>>(
            endpoint,
            cancellationToken);

        if (response is null)
        {
            return new PagedResponse<RoomListItemModel>([], page, pageSize, 0);
        }

        var mappedItems = (response.Items ?? [])
            .Select(RoomListingApiMapper.ToModel)
            .ToList();

        return new PagedResponse<RoomListItemModel>(
            Items: mappedItems,
            Page: response.Page > 0 ? response.Page : page,
            PageSize: response.PageSize > 0 ? response.PageSize : pageSize,
            TotalCount: response.TotalCount);
    }

    public async Task<RoomListItemModel?> GetRoomByIdAsync(
        string roomId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);

        var trimmedId = roomId.Trim();
        var endpoint = $"api/rooms/{Uri.EscapeDataString(trimmedId)}";

        var dto = await _apiClient.GetAsync<RoomListingApiDto>(endpoint, cancellationToken);
        return dto is null ? null : RoomListingApiMapper.ToModel(dto);
    }

    public async Task<SearchRoomsResult> SearchRoomsAsync(
        RoomSearchCriteria criteria,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(criteria);

        var queryString = criteria.ToQueryString();
        var endpoint = string.IsNullOrEmpty(queryString) ? "api/v1/rooms" : $"api/v1/rooms?{queryString}";

        var response = await _apiClient.GetAsync<PagedResponse<RoomListingApiDto>>(endpoint, cancellationToken);
        if (response is null)
        {
            return new SearchRoomsResult([], 0, 0, criteria.PageNumber, []);
        }

        var items = (response.Items ?? [])
            .Select(RoomListingApiMapper.ToSummaryDto)
            .ToList();

        var effectivePageSize = response.PageSize > 0 ? response.PageSize : Math.Max(1, criteria.PageSize);
        var currentPage = response.Page > 0 ? response.Page : Math.Max(1, criteria.PageNumber);
        var totalPages = response.TotalCount == 0
            ? 0
            : (int)Math.Ceiling((double)response.TotalCount / effectivePageSize);

        return new SearchRoomsResult(
            Items: items,
            TotalCount: response.TotalCount,
            TotalPages: totalPages,
            CurrentPage: currentPage,
            ActiveFilters: BuildActiveFilters(criteria));
    }

    private static IReadOnlyList<string> BuildActiveFilters(RoomSearchCriteria criteria)
    {
        var filters = new List<string>();
        if (criteria.MinPrice.HasValue) filters.Add("MinPrice");
        if (criteria.MaxPrice.HasValue) filters.Add("MaxPrice");
        if (criteria.MinArea.HasValue) filters.Add("MinArea");
        if (criteria.MaxArea.HasValue) filters.Add("MaxArea");
        if (!string.IsNullOrWhiteSpace(criteria.RoomType)) filters.Add("RoomType");
        if (!string.IsNullOrWhiteSpace(criteria.Keyword)) filters.Add("Keyword");
        if (criteria.Latitude.HasValue) filters.Add("Latitude");
        if (criteria.Longitude.HasValue) filters.Add("Longitude");
        if (criteria.RadiusInKm.HasValue) filters.Add("RadiusInKm");
        if (criteria.Amenities is { Count: > 0 }) filters.Add("Amenities");
        return filters;
    }
}
