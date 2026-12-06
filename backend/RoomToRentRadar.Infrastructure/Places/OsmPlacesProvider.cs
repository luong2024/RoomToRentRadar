using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly.Timeout;
using RoomToRentRadar.Ports.Models.Nearby;
using RoomToRentRadar.Ports.Outbound.Services;
using RoomToRentRadar.Shared.Nearby;

namespace RoomToRentRadar.Infrastructure.Places;

/// <summary>
/// Keyless OpenStreetMap Overpass adapter. Google Places type strings are synthesised from the
/// OSM tags (see <see cref="TagMappings"/>) so <c>PlacesTypeMapper</c> can map them to amenity
/// categories without knowing which provider answered.
/// </summary>
public sealed class OsmPlacesProvider(
    HttpClient httpClient,
    IOptions<NearbyOptions> options,
    ILogger<OsmPlacesProvider> logger) : IPlacesProvider
{
    public const string UserAgent = "RoomToRentRadar/1.0 (nearby-amenities)";

    // Overpass answers runtime failures (query timeout, out of memory) with HTTP 200 plus a
    // "remark" describing the error; treat those as provider failures, not as empty results.
    private const string OverpassRemarkProperty = "remark";

    private const string OverpassHeader = "[out:json][timeout:25];";

    // The quadtile sort spreads the per-request cap evenly across the query area instead of
    // letting the first emitted clauses (and therefore categories) crowd the others out.
    private const string OverpassFooter = ";out center tags qt 300;";

    public string ProviderKey => PlacesProviderSelector.OsmProviderKey;

    public string Attribution => options.Value.OsmAttribution;

    // Fixed order: it decides both the emitted clauses and which type wins for an element that
    // carries several matching tags.
    public static IReadOnlyList<OsmTagMapping> TagMappings { get; } =
    [
        // Education
        new(AmenityCategory.Education, "amenity", "school", "school"),
        new(AmenityCategory.Education, "amenity", "kindergarten", "kindergarten"),
        new(AmenityCategory.Education, "amenity", "college", "university"),
        new(AmenityCategory.Education, "amenity", "university", "university"),
        new(AmenityCategory.Education, "amenity", "library", "library"),
        // Shopping
        new(AmenityCategory.Shopping, "shop", "supermarket", "supermarket"),
        new(AmenityCategory.Shopping, "shop", "convenience", "convenience_store"),
        new(AmenityCategory.Shopping, "shop", "grocery", "grocery_store"),
        new(AmenityCategory.Shopping, "shop", "mall", "shopping_mall"),
        new(AmenityCategory.Shopping, "shop", "department_store", "shopping_mall"),
        new(AmenityCategory.Shopping, "amenity", "marketplace", "market"),
        // Transport
        new(AmenityCategory.Transport, "highway", "bus_stop", "bus_stop"),
        new(AmenityCategory.Transport, "amenity", "bus_station", "bus_station"),
        new(AmenityCategory.Transport, "railway", "station", "train_station"),
        new(AmenityCategory.Transport, "public_transport", "station", "transit_station"),
        new(AmenityCategory.Transport, "amenity", "parking", "parking"),
        // Health
        new(AmenityCategory.Health, "amenity", "hospital", "hospital"),
        new(AmenityCategory.Health, "amenity", "clinic", "clinic"),
        new(AmenityCategory.Health, "amenity", "doctors", "doctor"),
        new(AmenityCategory.Health, "amenity", "dentist", "dentist"),
        new(AmenityCategory.Health, "amenity", "pharmacy", "pharmacy"),
        // Administration
        new(AmenityCategory.Administration, "amenity", "police", "police"),
        new(AmenityCategory.Administration, "amenity", "townhall", "city_hall"),
        new(AmenityCategory.Administration, "office", "government", "local_government_office"),
        new(AmenityCategory.Administration, "amenity", "post_office", "post_office"),
        new(AmenityCategory.Administration, "amenity", "bank", "bank"),
        new(AmenityCategory.Administration, "amenity", "atm", "atm"),
        // Food and leisure
        new(AmenityCategory.FoodLeisure, "amenity", "restaurant", "restaurant"),
        new(AmenityCategory.FoodLeisure, "amenity", "cafe", "cafe"),
        new(AmenityCategory.FoodLeisure, "amenity", "fast_food", "restaurant"),
        new(AmenityCategory.FoodLeisure, "amenity", "cinema", "movie_theater"),
        new(AmenityCategory.FoodLeisure, "leisure", "park", "park")
    ];

    public async Task<PlacesSearchResult?> SearchAsync(
        PlacesSearchRequest request,
        CancellationToken cancellationToken)
    {
        // No request URI: HttpClient applies the BaseAddress, which already carries /api/interpreter.
        using var httpRequest = new HttpRequestMessage
        {
            Method = HttpMethod.Post,
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["data"] = BuildQuery(request)
            })
        };

        try
        {
            using var response = await httpClient.SendAsync(httpRequest, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "OSM Overpass provider returned status {StatusCode}.",
                    (int)response.StatusCode);
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            return ParseResponse(document.RootElement);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException exception)
        {
            logger.LogWarning(exception, "OSM Overpass provider call timed out.");
            return null;
        }
        catch (TimeoutRejectedException exception)
        {
            logger.LogWarning(exception, "OSM Overpass provider call timed out.");
            return null;
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning(exception, "OSM Overpass provider request failed.");
            return null;
        }
        catch (JsonException exception)
        {
            logger.LogWarning(exception, "OSM Overpass provider returned invalid JSON.");
            return null;
        }
    }

    private static string BuildQuery(PlacesSearchRequest request)
    {
        var radius = Math.Round(request.RadiusKm * 1000d)
            .ToString("0.###", CultureInfo.InvariantCulture);
        var latitude = request.Latitude.ToString("0.######", CultureInfo.InvariantCulture);
        var longitude = request.Longitude.ToString("0.######", CultureInfo.InvariantCulture);

        var clauses = new List<string>();
        var emitted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var mapping in TagMappings)
        {
            if (!request.Categories.Contains(mapping.Category)
                || !emitted.Add($"{mapping.Key}={mapping.Value}"))
            {
                continue;
            }

            clauses.Add(
                $"nwr(around:{radius},{latitude},{longitude})[\"{mapping.Key}\"=\"{mapping.Value}\"];");
        }

        return string.Concat(OverpassHeader, "(", string.Concat(clauses), ")", OverpassFooter);
    }

    private static PlacesSearchResult? ParseResponse(JsonElement root)
    {
        // Overpass reports runtime failures (timeout, out of memory, rate limit) as HTTP 200
        // with a "remark" describing the error. Treating them as empty results would cache
        // "no amenities" for the whole cache TTL.
        if (root.TryGetProperty(OverpassRemarkProperty, out var remark)
            && remark.ValueKind != JsonValueKind.Null)
        {
            return null;
        }

        if (!root.TryGetProperty("elements", out var elements)
            || elements.ValueKind != JsonValueKind.Array)
        {
            // A payload without an elements array is malformed, not an empty result.
            return null;
        }

        var parsed = new List<PlacesPlace>();
        foreach (var element in elements.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object
                || !TryReadCoordinates(element, out var latitude, out var longitude))
            {
                continue;
            }

            var tags = ReadTags(element);
            var name = ReadName(tags);
            var googleType = ResolveGoogleType(tags);
            if (name is null || googleType is null)
            {
                continue;
            }

            parsed.Add(new PlacesPlace(
                name,
                googleType,
                [googleType],
                latitude,
                longitude,
                ComposeAddress(tags),
                null));
        }

        return new PlacesSearchResult(parsed);
    }

    private static bool TryReadCoordinates(JsonElement element, out double latitude, out double longitude)
    {
        if (TryReadNumber(element, "lat", out latitude)
            && TryReadNumber(element, "lon", out longitude)
            && NearbyLimits.IsValidCoordinate(latitude, longitude))
        {
            return true;
        }

        if (element.TryGetProperty("center", out var center)
            && center.ValueKind == JsonValueKind.Object
            && TryReadNumber(center, "lat", out latitude)
            && TryReadNumber(center, "lon", out longitude)
            && NearbyLimits.IsValidCoordinate(latitude, longitude))
        {
            return true;
        }

        latitude = 0d;
        longitude = 0d;
        return false;
    }

    private static bool TryReadNumber(JsonElement element, string propertyName, out double value)
    {
        value = 0d;
        return element.TryGetProperty(propertyName, out var property)
               && property.ValueKind == JsonValueKind.Number
               && property.TryGetDouble(out value);
    }

    private static Dictionary<string, string> ReadTags(JsonElement element)
    {
        var tags = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!element.TryGetProperty("tags", out var tagsElement)
            || tagsElement.ValueKind != JsonValueKind.Object)
        {
            return tags;
        }

        foreach (var tag in tagsElement.EnumerateObject())
        {
            if (tag.Value.ValueKind == JsonValueKind.String)
            {
                tags[tag.Name] = tag.Value.GetString() ?? string.Empty;
            }
        }

        return tags;
    }

    private static string? ReadName(IReadOnlyDictionary<string, string> tags)
    {
        if (tags.TryGetValue("name:vi", out var vietnameseName)
            && !string.IsNullOrWhiteSpace(vietnameseName))
        {
            return vietnameseName;
        }

        return tags.TryGetValue("name", out var name) && !string.IsNullOrWhiteSpace(name)
            ? name
            : null;
    }

    private static string? ResolveGoogleType(IReadOnlyDictionary<string, string> tags)
    {
        foreach (var mapping in TagMappings)
        {
            if (tags.TryGetValue(mapping.Key, out var value)
                && string.Equals(value, mapping.Value, StringComparison.Ordinal))
            {
                return mapping.GoogleType;
            }
        }

        return null;
    }

    private static string? ComposeAddress(IReadOnlyDictionary<string, string> tags)
    {
        var parts = new List<string>(2);
        AddPart(parts, tags, "addr:housenumber");
        AddPart(parts, tags, "addr:street");
        if (parts.Count > 0)
        {
            return string.Join(' ', parts);
        }

        return tags.TryGetValue("addr:full", out var fullAddress)
               && !string.IsNullOrWhiteSpace(fullAddress)
            ? fullAddress
            : null;
    }

    private static void AddPart(List<string> parts, IReadOnlyDictionary<string, string> tags, string key)
    {
        if (tags.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
        {
            parts.Add(value.Trim());
        }
    }

    public sealed record OsmTagMapping(
        AmenityCategory Category,
        string Key,
        string Value,
        string GoogleType);
}
