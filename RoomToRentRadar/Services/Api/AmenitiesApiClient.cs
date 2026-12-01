using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using RoomToRentRadar.Shared.Nearby;
using RoomToRentRadar.Shared.Serialization;

namespace RoomToRentRadar.Services.Api;

public sealed class AmenitiesApiClient(HttpClient httpClient) : IAmenitiesApiClient
{
    public Task<AmenitiesFetchResult> GetForAreaAsync(
        double lat,
        double lng,
        IReadOnlyList<AmenityCategory>? categories = null,
        CancellationToken cancellationToken = default)
    {
        var url = string.Create(
            CultureInfo.InvariantCulture,
            $"api/v1/amenities/nearby?lat={lat}&lng={lng}");

        if (categories is { Count: > 0 })
        {
            url += "&categories=" + string.Join(
                ',',
                categories.Select(AmenityCategoryWire.ToWireValue));
        }

        return SendAsync(url, cancellationToken);
    }

    private async Task<AmenitiesFetchResult> SendAsync(
        string url,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(url, cancellationToken);

        switch (response.StatusCode)
        {
            // An area off the map or without usable coordinates hides the layer.
            case HttpStatusCode.NotFound:
                return new AmenitiesFetchResult(AmenitiesFetchOutcome.NotFound, null);

            case HttpStatusCode.UnprocessableEntity:
                return new AmenitiesFetchResult(AmenitiesFetchOutcome.MissingCoordinates, null);

            case HttpStatusCode.TooManyRequests:
                return new AmenitiesFetchResult(
                    AmenitiesFetchOutcome.RateLimited,
                    null,
                    ReadRetryAfter(response));
        }

        response.EnsureSuccessStatusCode();

        var amenities = await response.Content.ReadFromJsonAsync<NearbyAmenitiesDto>(
            ApiJson.Options,
            cancellationToken);

        return amenities is null
            ? throw new InvalidOperationException("The amenities endpoint returned an empty response.")
            : new AmenitiesFetchResult(AmenitiesFetchOutcome.Found, amenities);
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
