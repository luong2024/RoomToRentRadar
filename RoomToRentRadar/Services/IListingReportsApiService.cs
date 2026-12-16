using Refit;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Services;

public interface IListingReportsApiService
{
    [Post("/api/v1/listings/{listingId}/reports")]
    Task<ListingReportCreatedResponse> CreateReportAsync(
        string listingId,
        [Body] CreateListingReportRequest request,
        CancellationToken cancellationToken = default);
}
