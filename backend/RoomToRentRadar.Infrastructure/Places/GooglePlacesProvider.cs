using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Ports.Models.Places;
using RoomToRentRadar.Ports.Outbound.Services;

namespace RoomToRentRadar.Infrastructure.Places;

/// <summary>
/// Google Places API (New) Nearby Search adapter (AC7). The key is read from
/// configuration and sent only in the request header; it is never logged or
/// returned. Provider distances are not requested: distances are recomputed
/// server-side by the use case (AC3).
/// </summary>
public sealed class GooglePlacesProvider(
    HttpClient httpClient,
    IOptions<PlacesOptions> options,
    ILogger<GooglePlacesProvider> logger) : IPlacesProvider
{
    /// <summary>Only the fields the caching terms allow and the UI needs (AC4).</summary>
    private const string FieldMask =
        "places.id,places.displayName,places.types,places.location,places.formattedAddress,places.rating";

    public string Attribution => "Powered by Google";

    public string ProviderName => "google_places";

    public async Task<IReadOnlyList<PlaceResult>> SearchNearbyAsync(
        PlacesSearchRequest request,
        CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.GooglePlacesApiKey))
        {
            throw new PlacesProviderException(
                "places_provider_not_configured",
                "The places provider API key is not configured.");
        }

        var body = new SearchNearbyBody
        {
            IncludedTypes = request.IncludedTypes.ToList(),
            MaxResultCount = Math.Clamp(request.MaxResults, 1, 20),
            LocationRestriction = new LocationRestriction
            {
                Circle = new Circle
                {
                    Center = new LatLng
                    {
                        Latitude = request.CenterLat,
                        Longitude = request.CenterLng
                    },
                    Radius = Math.Clamp(request.RadiusMeters, 1, 50_000)
                }
            }
        };

        using var message = new HttpRequestMessage(HttpMethod.Post, "v1/places:searchNearby")
        {
            Content = JsonContent.Create(body)
        };
        message.Headers.TryAddWithoutValidation("X-Goog-Api-Key", settings.GooglePlacesApiKey);
        message.Headers.TryAddWithoutValidation("X-Goog-FieldMask", FieldMask);

        HttpResponseMessage response;
        try
        {
            response = await httpClient.SendAsync(message, cancellationToken);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new PlacesProviderException(
                "places_provider_timeout",
                "The places provider timed out.",
                ex);
        }
        catch (HttpRequestException ex)
        {
            throw new PlacesProviderException(
                "places_provider_unreachable",
                "The places provider is unreachable.",
                ex);
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                logger.LogWarning("Places provider rate-limited the request (HTTP 429).");
                throw new PlacesProviderException(
                    "places_provider_rate_limited",
                    "The places provider rate-limited the request.");
            }

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "Places provider returned HTTP {StatusCode}.",
                    (int)response.StatusCode);
                throw new PlacesProviderException(
                    "places_provider_error",
                    $"The places provider returned HTTP {(int)response.StatusCode}.");
            }

            SearchNearbyPayload? payload;
            try
            {
                payload = await response.Content.ReadFromJsonAsync<SearchNearbyPayload>(
                    cancellationToken);
            }
            catch (JsonException ex)
            {
                throw new PlacesProviderException(
                    "places_provider_invalid_payload",
                    "The places provider returned an invalid payload.",
                    ex);
            }

            return MapResults(payload);
        }
    }

    private static List<PlaceResult> MapResults(SearchNearbyPayload? payload)
    {
        var results = new List<PlaceResult>();
        if (payload?.Places is not { } places)
        {
            return results;
        }

        foreach (var place in places)
        {
            var id = place.Id?.Trim();
            var name = place.DisplayName?.Text?.Trim();
            var location = place.Location;
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name) || location is null)
            {
                continue;
            }

            if (!double.IsFinite(location.Latitude) || !double.IsFinite(location.Longitude)
                || location.Latitude is < -90d or > 90d
                || location.Longitude is < -180d or > 180d)
            {
                continue;
            }

            var rating = place.Rating is { } candidate && candidate is >= 0d and <= 5d
                ? candidate
                : (double?)null;

            results.Add(new PlaceResult(
                id,
                name,
                place.Types ?? [],
                location.Latitude,
                location.Longitude,
                string.IsNullOrWhiteSpace(place.FormattedAddress) ? null : place.FormattedAddress.Trim(),
                rating));
        }

        return results;
    }

    private sealed class SearchNearbyBody
    {
        [JsonPropertyName("includedTypes")]
        public List<string> IncludedTypes { get; init; } = [];

        [JsonPropertyName("maxResultCount")]
        public int MaxResultCount { get; init; }

        [JsonPropertyName("rankPreference")]
        public string RankPreference { get; init; } = "DISTANCE";

        [JsonPropertyName("locationRestriction")]
        public LocationRestriction LocationRestriction { get; init; } = new();
    }

    private sealed class LocationRestriction
    {
        [JsonPropertyName("circle")]
        public Circle Circle { get; init; } = new();
    }

    private sealed class Circle
    {
        [JsonPropertyName("center")]
        public LatLng Center { get; init; } = new();

        [JsonPropertyName("radius")]
        public double Radius { get; init; }
    }

    private sealed class LatLng
    {
        [JsonPropertyName("latitude")]
        public double Latitude { get; init; }

        [JsonPropertyName("longitude")]
        public double Longitude { get; init; }
    }

    private sealed class SearchNearbyPayload
    {
        [JsonPropertyName("places")]
        public List<PlacePayload>? Places { get; init; }
    }

    private sealed class PlacePayload
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }

        [JsonPropertyName("displayName")]
        public DisplayName? DisplayName { get; init; }

        [JsonPropertyName("types")]
        public List<string>? Types { get; init; }

        [JsonPropertyName("location")]
        public PlaceLocation? Location { get; init; }

        [JsonPropertyName("formattedAddress")]
        public string? FormattedAddress { get; init; }

        [JsonPropertyName("rating")]
        public double? Rating { get; init; }
    }

    private sealed class DisplayName
    {
        [JsonPropertyName("text")]
        public string? Text { get; init; }
    }

    private sealed class PlaceLocation
    {
        [JsonPropertyName("latitude")]
        public double Latitude { get; init; }

        [JsonPropertyName("longitude")]
        public double Longitude { get; init; }
    }
}
