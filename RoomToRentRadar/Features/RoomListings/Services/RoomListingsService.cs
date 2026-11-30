using RoomToRentRadar.Features.RoomListings.Models;
using RoomToRentRadar.Infrastructure.Api;

namespace RoomToRentRadar.Features.RoomListings.Services;

/// <summary>
/// Fetches paginated, sorted, and searched room listings from the backend API via <see cref="IApiClient"/>.
/// </summary>
public sealed class RoomListingsService : IRoomListingsService
{
    private readonly IApiClient _apiClient;

    public RoomListingsService(IApiClient apiClient)
    {
        ArgumentNullException.ThrowIfNull(apiClient);
        _apiClient = apiClient;
    }

    public async Task<PagedResponse<RoomListItemModel>> GetRoomListingsAsync(
        int page,
        int pageSize,
        RoomSortOption sortBy = RoomSortOption.Newest,
        string? search = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

        var sortQuery = sortBy.ToApiQueryValue();
        var searchTerm = search?.Trim();
        var endpoint = $"api/rooms?page={page}&pageSize={pageSize}&sortBy={sortQuery}";
        if (!string.IsNullOrEmpty(searchTerm))
        {
            endpoint += $"&search={Uri.EscapeDataString(searchTerm)}";
        }

        var response = await _apiClient.GetAsync<PagedResponse<RoomListItemModel>>(
            endpoint,
            cancellationToken);

        return response ?? new PagedResponse<RoomListItemModel>([], page, pageSize, 0);
    }

    public Task<RoomListItemModel?> GetRoomByIdAsync(
        string roomId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);

        var trimmedId = roomId.Trim();
        var endpoint = $"api/rooms/{Uri.EscapeDataString(trimmedId)}";

        return _apiClient.GetAsync<RoomListItemModel>(endpoint, cancellationToken);
    }
}
