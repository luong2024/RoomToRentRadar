using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.RoomListings;

namespace RoomToRentRadar.Services.RoomListings;

/// <summary>
/// Fetches paginated, sorted, and searched room listings from the backend API via <see cref="IApiClient"/>.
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
        var endpoint = $"api/v1/rooms?campusId={DefaultCampusId}&page={page}&pageSize={pageSize}&sortBy={sortByParam}&sortOrder={sortOrderParam}";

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
        var endpoint = string.IsNullOrEmpty(queryString) ? "api/rooms" : $"api/rooms?{queryString}";

        var response = await _apiClient.GetAsync<SearchRoomsResult>(endpoint, cancellationToken);
        return response ?? new SearchRoomsResult([], 0, 0, criteria.PageNumber, []);
    }
}
