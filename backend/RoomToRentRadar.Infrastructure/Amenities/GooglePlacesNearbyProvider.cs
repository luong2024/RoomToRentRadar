using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly.Timeout;
using RoomToRentRadar.Ports.Models.Amenities;
using RoomToRentRadar.Ports.Outbound.Services;

namespace RoomToRentRadar.Infrastructure.Amenities;

/// <summary>
/// Google Places API (New) Nearby Search adapter. Only the fields the provider
/// terms allow us to cache are requested, and provider failures return
/// <c>null</c> so the use case can fall back to the SQLite cache.
/// </summary>
public sealed class GooglePlacesNearbyProvider(
    HttpClient httpClient,
    IOptions<NearbyAmenitiesOptions> options,
    ILogger<GooglePlacesNearbyProvider> logger) : INearbyAmenitiesProvider
{
    internal const string FieldMask =
        "places.id,places.displayName,places.location,places.types,places.primaryType,"
        + "places.formattedAddress,places.rating";

    private readonly object budgetGate = new();
    private readonly Queue<DateTime> callsInMinute = new();
    private DateOnly budgetDay;
    private int callsToday;

    public async Task<IReadOnlyList<AmenityPlanResult>?> SearchAsync(
        double latitude,
        double longitude,
        IReadOnlyList<AmenitySearchPlan> plans,
        CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var apiKey = settings.GooglePlacesApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return null;
        }

        var results = new List<AmenityPlanResult>(plans.Count);

        foreach (var plan in plans)
        {
            if (!TryReserveProviderCall(settings, DateTime.UtcNow))
            {
                logger.LogWarning(
                    "Nearby amenities provider call skipped: the configured rate limit or daily budget is exhausted.");
                return null;
            }

            var places = await SearchPlanAsync(latitude, longitude, plan, apiKey, cancellationToken)
                .ConfigureAwait(false);

            if (places is null)
            {
                return null;
            }

            results.Add(new AmenityPlanResult(plan, places));
        }

        return results;
    }

    private async Task<IReadOnlyList<ProviderPlace>?> SearchPlanAsync(
        double latitude,
        double longitude,
        AmenitySearchPlan plan,
        string apiKey,
        CancellationToken cancellationToken)
    {
        var body = new
        {
            includedTypes = plan.IncludedTypes,
            maxResultCount = plan.MaxResults,
            locationRestriction = new
            {
                circle = new
                {
                    center = new { latitude, longitude },
                    radius = plan.RadiusKm * 1000d
                }
            }
        };

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "v1/places:searchNearby")
        {
            Content = JsonContent.Create(body)
        };
        request.Headers.Add("X-Goog-Api-Key", apiKey);
        request.Headers.Add("X-Goog-FieldMask", FieldMask);

        try
        {
            using var response = await httpClient.SendAsync(request, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "Places provider returned status {StatusCode}.",
                    (int)response.StatusCode);
                return null;
            }

            await using var stream = await response.Content
                .ReadAsStreamAsync(cancellationToken)
                .ConfigureAwait(false);
            using var document = await JsonDocument
                .ParseAsync(stream, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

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

    internal static IReadOnlyList<ProviderPlace> ParsePlaces(JsonElement root)
    {
        if (!root.TryGetProperty("places", out var places)
            || places.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var result = new List<ProviderPlace>();

        foreach (var element in places.EnumerateArray())
        {
            var place = ParsePlace(element);
            if (place is not null)
            {
                result.Add(place);
            }
        }

        return result;
    }

    internal static ProviderPlace? ParsePlace(JsonElement element)
    {
        if (!element.TryGetProperty("id", out var idElement)
            || idElement.ValueKind != JsonValueKind.String
            || idElement.GetString() is not { Length: > 0 } providerId)
        {
            return null;
        }

        if (!element.TryGetProperty("location", out var location)
            || location.ValueKind != JsonValueKind.Object
            || !location.TryGetProperty("latitude", out var latitudeElement)
            || !latitudeElement.TryGetDouble(out var latitude)
            || !location.TryGetProperty("longitude", out var longitudeElement)
            || !longitudeElement.TryGetDouble(out var longitude))
        {
            return null;
        }

        var name = string.Empty;
        if (element.TryGetProperty("displayName", out var displayName)
            && displayName.ValueKind == JsonValueKind.Object
            && displayName.TryGetProperty("text", out var textElement))
        {
            name = textElement.GetString() ?? string.Empty;
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var types = new List<string>();
        if (element.TryGetProperty("types", out var typesElement)
            && typesElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var typeElement in typesElement.EnumerateArray())
            {
                var type = typeElement.GetString();
                if (!string.IsNullOrWhiteSpace(type) && !types.Contains(type))
                {
                    types.Add(type);
                }
            }
        }

        if (element.TryGetProperty("primaryType", out var primaryTypeElement)
            && primaryTypeElement.ValueKind == JsonValueKind.String
            && primaryTypeElement.GetString() is { Length: > 0 } primaryType
            && !types.Contains(primaryType))
        {
            types.Add(primaryType);
        }

        string? address = null;
        if (element.TryGetProperty("formattedAddress", out var addressElement)
            && addressElement.ValueKind == JsonValueKind.String)
        {
            address = addressElement.GetString();
        }

        double? rating = null;
        if (element.TryGetProperty("rating", out var ratingElement)
            && ratingElement.ValueKind == JsonValueKind.Number
            && ratingElement.TryGetDouble(out var ratingValue))
        {
            rating = ratingValue;
        }

        return new ProviderPlace(providerId, name, latitude, longitude, types, address, rating);
    }

    private bool TryReserveProviderCall(NearbyAmenitiesOptions settings, DateTime nowUtc)
    {
        lock (budgetGate)
        {
            var day = DateOnly.FromDateTime(nowUtc);
            if (day != budgetDay)
            {
                budgetDay = day;
                callsToday = 0;
            }

            if (callsToday >= Math.Max(0, settings.ProviderCallsPerDay))
            {
                return false;
            }

            while (callsInMinute.Count > 0
                && nowUtc - callsInMinute.Peek() >= TimeSpan.FromMinutes(1))
            {
                callsInMinute.Dequeue();
            }

            if (callsInMinute.Count >= Math.Max(0, settings.ProviderCallsPerMinute))
            {
                return false;
            }

            callsInMinute.Enqueue(nowUtc);
            callsToday++;
            return true;
        }
    }
}
