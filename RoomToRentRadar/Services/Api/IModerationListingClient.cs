using RoomToRentRadar.Shared.Listings;
using RoomToRentRadar.Shared.Moderation;

namespace RoomToRentRadar.Services.Api;

public interface IModerationListingClient
{
    Task<ModerationListingQueueDto> GetPendingListingsAsync(
        int limit = 20,
        string? cursor = null,
        CancellationToken cancellationToken = default);

    Task<ModerationListingQueueDto> GetListingsAsync(
        ListingStatus status,
        int limit = 20,
        string? cursor = null,
        CancellationToken cancellationToken = default);

    Task ApproveAsync(Guid listingId, CancellationToken cancellationToken = default);
}
