using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using RoomToRentRadar.Shared.Nearby;
using RoomToRentRadar.Shared.Serialization;

namespace RoomToRentRadar.Services.Api;

public sealed class NearbyAmenitiesClient(HttpClient httpClient) : INearbyAmenitiesClient
{
    public async Task<NearbyAmenitiesFetchResult> GetForListingAsync(
        Guid listingId,
        CancellationToken cancellationToken = default)
    {
        var url = $"api/v1/listings/{listingId}/nearby-amenities";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadResultAsync(response, cancellationToken);
    }

    public async Task<NearbyAmenitiesFetchResult> GetForAreaAsync(
        double latitude,
        double longitude,
        double radiusKm,
        IReadOnlyList<AmenityCategory>? categories = null,
        CancellationToken cancellationToken = default)
    {
        var url = string.Create(CultureInfo.InvariantCulture,
            $"api/v1/amenities/nearby?lat={latitude:0.######}&lng={longitude:0.######}&radius_km={radiusKm:0.###}");

        if (categories is { Count: > 0 })
        {
            var wireCategories = string.Join(',', categories.Select(AmenityCategoryWire.ToWireValue));
            url = $"{url}&categories={wireCategories}";
        }

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadResultAsync(response, cancellationToken);
    }

    private static async Task<NearbyAmenitiesFetchResult> ReadResultAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        // A listing that is gone is a normal UI state, not a transport failure.
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return new NearbyAmenitiesFetchResult(NearbyAmenitiesFetchOutcome.NotFound, null);
        }

        // The area endpoint answers invalid or missing coordinates with 400.
        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            return new NearbyAmenitiesFetchResult(NearbyAmenitiesFetchOutcome.MissingCoordinates, null);
        }

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            return new NearbyAmenitiesFetchResult(
                NearbyAmenitiesFetchOutcome.RateLimited,
                null,
                ReadRetryAfter(response));
        }

        response.EnsureSuccessStatusCode();

        var amenities = await response.Content.ReadFromJsonAsync<NearbyAmenitiesDto>(
            ApiJson.Options,
            cancellationToken);

        return amenities is null
            ? throw new InvalidOperationException("The nearby amenities endpoint returned an empty response.")
            : new NearbyAmenitiesFetchResult(NearbyAmenitiesFetchOutcome.Found, amenities);
    }

    private static TimeSpan? ReadRetryAfter(HttpResponseMessage response)
    {
        var retryAfter = response.Headers.RetryAfter;

        if (retryAfter?.Delta is { } delta)
        {
            return delta;
        }

        if (retryAfter?.Date is { } date)
        {
            var remaining = date - DateTimeOffset.UtcNow;
            return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        }

        return null;
    }
}
