using RoomToRentRadar.Shared.Listings;

namespace RoomToRentRadar.Services.Api;

public interface IListingsApiClient
{
    Task<ListingSearchResultDto> GetListingsAsync(
        int limit,
        string? cursor = null,
        ActiveListingFiltersDto? filters = null,
        CancellationToken cancellationToken = default);

    Task<ListingDetailFetchResult> GetListingDetailAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ListingPhotoDto>> GetListingPhotosAsync(
        Guid id,
        CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<ListingPhotoDto>>([]);

    Task<IReadOnlyList<ListingSummaryDto>> GetSimilarListingsAsync(
        Guid id,
        int limit = 4,
        CancellationToken cancellationToken = default);

    Task<ListingContactFetchResult> GetListingContactAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<SearchResultDto<ListingSummaryDto>> SearchByAreaAsync(
        AreaSearchRequest request,
        CancellationToken cancellationToken = default);
}
