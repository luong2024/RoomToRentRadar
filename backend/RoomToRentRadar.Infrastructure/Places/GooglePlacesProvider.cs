using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly.Timeout;
using RoomToRentRadar.Ports.Models.Nearby;
using RoomToRentRadar.Ports.Outbound.Services;

namespace RoomToRentRadar.Infrastructure.Places;

public sealed class GooglePlacesProvider(
    HttpClient httpClient,
    IOptions<GooglePlacesOptions> placesOptions,
    IOptions<NearbyOptions> options,
    PlacesQuotaGuard quotaGuard,
    ILogger<GooglePlacesProvider> logger) : IPlacesProvider
{
    private const string FieldMask =
        "places.displayName,places.location,places.primaryType,places.types,places.formattedAddress,places.rating";

    private const int MaxResultCount = 20;

    public string ProviderKey => PlacesProviderSelector.GoogleProviderKey;

    public string Attribution => options.Value.Attribution;

    public async Task<PlacesSearchResult?> SearchAsync(
        PlacesSearchRequest request,
        CancellationToken cancellationToken)
    {
        var apiKey = placesOptions.Value.PlacesApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return null;
        }

        if (!quotaGuard.TryAcquire(DateTime.UtcNow))
        {
            logger.LogWarning("Places quota guard rejected the request; serving cached data.");
            return null;
        }

        var body = new
        {
            includedTypes = PlacesTypeCodes.Distinct(request.Categories),
            maxResultCount = MaxResultCount,
            rankPreference = "DISTANCE",
            locationRestriction = new
            {
                circle = new
                {
                    center = new { latitude = request.Latitude, longitude = request.Longitude },
                    radius = request.RadiusKm * 1000d
                }
            },
            languageCode = "vi",
            regionCode = "VN"
        };

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "v1/places:searchNearby")
        {
            Content = JsonContent.Create(body)
        };
        httpRequest.Headers.Add("X-Goog-Api-Key", apiKey);
        httpRequest.Headers.Add("X-Goog-FieldMask", FieldMask);

        try
        {
            using var response = await httpClient.SendAsync(httpRequest, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "Places provider returned status {StatusCode}.",
                    (int)response.StatusCode);
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            return ParsePlaces(document.RootElement);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException exception)
        {
            logger.LogWarning(exception, "Places provider call timed out.");
            return null;
        }
        catch (TimeoutRejectedException exception)
        {
            logger.LogWarning(exception, "Places provider call timed out.");
            return null;
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning(exception, "Places provider request failed.");
            return null;
        }
        catch (JsonException exception)
        {
            logger.LogWarning(exception, "Places provider returned invalid JSON.");
            return null;
        }
    }

    private static PlacesSearchResult ParsePlaces(JsonElement root)
    {
        if (!root.TryGetProperty("places", out var places)
            || places.ValueKind != JsonValueKind.Array)
        {
            return new PlacesSearchResult([]);
        }

        var parsed = new List<PlacesPlace>();
        foreach (var place in places.EnumerateArray())
        {
            var name = ReadDisplayName(place);
            if (name is null || !TryReadLocation(place, out var latitude, out var longitude))
            {
                continue;
            }

            parsed.Add(new PlacesPlace(
                name,
                ReadOptionalString(place, "primaryType"),
                ReadTypes(place),
                latitude,
                longitude,
                ReadOptionalString(place, "formattedAddress"),
                ReadRating(place)));
        }

        return new PlacesSearchResult(parsed);
    }

    private static string? ReadDisplayName(JsonElement place)
        => place.TryGetProperty("displayName", out var displayName)
           && displayName.ValueKind == JsonValueKind.Object
           && displayName.TryGetProperty("text", out var text)
           && text.ValueKind == JsonValueKind.String
            ? text.GetString()
            : null;

    private static bool TryReadLocation(JsonElement place, out double latitude, out double longitude)
    {
        latitude = 0d;
        longitude = 0d;

        if (!place.TryGetProperty("location", out var location)
            || location.ValueKind != JsonValueKind.Object
            || !location.TryGetProperty("latitude", out var latitudeElement)
            || !latitudeElement.TryGetDouble(out latitude)
            || !location.TryGetProperty("longitude", out var longitudeElement)
            || !longitudeElement.TryGetDouble(out longitude))
        {
            return false;
        }

        return NearbyLimits.IsValidCoordinate(latitude, longitude);
    }

    private static IReadOnlyList<string> ReadTypes(JsonElement place)
    {
        if (!place.TryGetProperty("types", out var types) || types.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return types
            .EnumerateArray()
            .Where(type => type.ValueKind == JsonValueKind.String)
            .Select(type => type.GetString()!)
            .ToList();
    }

    private static string? ReadOptionalString(JsonElement element, string propertyName)
        => element.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private static double? ReadRating(JsonElement place)
        => place.TryGetProperty("rating", out var rating) && rating.TryGetDouble(out var value)
            ? value
            : null;
}
