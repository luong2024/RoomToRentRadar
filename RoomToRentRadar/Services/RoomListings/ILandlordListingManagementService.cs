using RoomToRentRadar.Models.RoomListings;

namespace RoomToRentRadar.Services.RoomListings;

/// <summary>
/// Service port for reading, updating, and unpublishing a landlord's own listings.
/// </summary>
public interface ILandlordListingManagementService
{
    Task<IReadOnlyList<LandlordListingSummaryModel>> GetMyListingsAsync(CancellationToken cancellationToken = default);

    Task<LandlordListingDetailModel?> GetListingDetailAsync(string listingId, CancellationToken cancellationToken = default);

    Task<ListingManagementOperationResult> UpdateListingAsync(UpdateListingRequest request, CancellationToken cancellationToken = default);

    Task<ListingManagementOperationResult> PublishListingAsync(string listingId, string? coverImageId = null, CancellationToken cancellationToken = default);

    Task<ListingManagementOperationResult> UnpublishListingAsync(string listingId, CancellationToken cancellationToken = default);
}
