using RoomToRentRadar.Shared.Listings;
using RoomToRentRadar.Shared.Moderation;

namespace RoomToRentRadar.Services.Api;

internal sealed class ModerationListingClient(HttpClient httpClient)
    : ModerationClientBase(httpClient), IModerationListingClient
{
    public Task<ModerationListingQueueDto> GetPendingListingsAsync(
        int limit = 20,
        string? cursor = null,
        CancellationToken cancellationToken = default)
        => GetListingsAsync(ListingStatus.PendingReview, limit, cursor, cancellationToken);

    public async Task<ModerationListingQueueDto> GetListingsAsync(
        ListingStatus status,
        int limit = 20,
        string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        var wireStatus = ListingStatusWire.ToWireValue(status);
        var url = $"api/v1/moderation/listings?status={Uri.EscapeDataString(wireStatus)}&limit={limit}";
        if (!string.IsNullOrEmpty(cursor))
        {
            url += $"&cursor={Uri.EscapeDataString(cursor)}";
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        return await SendAsync<ModerationListingQueueDto>(request, cancellationToken);
    }

    public async Task ApproveAsync(Guid listingId, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"api/v1/moderation/listings/{listingId}/approve");
        await SendAsync(request, cancellationToken);
    }
}
