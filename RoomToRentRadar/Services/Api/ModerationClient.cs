using System.Net.Http.Json;
using RoomToRentRadar.Shared.Listings;
using RoomToRentRadar.Shared.Moderation;
using RoomToRentRadar.Shared.Serialization;

namespace RoomToRentRadar.Services.Api;

public sealed class ModerationClient(HttpClient httpClient) : IModerationClient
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

        using var response = await httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw await CreateApiExceptionAsync(response, cancellationToken);
        }
    }

    private async Task<T> SendAsync<T>(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var response = await httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw await CreateApiExceptionAsync(response, cancellationToken);
        }

        return await response.Content.ReadFromJsonAsync<T>(ApiJson.Options, cancellationToken)
            ?? throw new InvalidOperationException("The moderation endpoint returned an empty response.");
    }

    private static async Task<ApiException> CreateApiExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var problem = await ApiProblemReader.ReadAsync(response, cancellationToken);
        return new ApiException(problem.StatusCode, problem.Message, problem.Code);
    }
}
