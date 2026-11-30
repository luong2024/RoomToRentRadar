using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Infrastructure.Adapters.Routing;

/// <summary>
/// OpenRouteService Directions API v2 GeoJSON adapter (ADR-007, BR-DIR-01..03, BR-LOC-02).
/// Sends coordinates via POST JSON body (<c>[lng, lat]</c>) and returns <c>null</c> on errors or timeout.
/// </summary>
public sealed class OpenRouteServiceDirectionsAdapter : IDirectionsPort
{
    private const string DrivingProfile = "driving-car";
    private const string WalkingProfile = "foot-walking";

    private readonly HttpClient _httpClient;
    private readonly RoutingSettings _settings;

    public OpenRouteServiceDirectionsAdapter(HttpClient httpClient, RoutingSettings settings)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(settings);
        _httpClient = httpClient;
        _settings = settings;
    }

    public async Task<DirectionsPortResult?> GetDirectionsAsync(
        double originLat,
        double originLng,
        double destinationLat,
        double destinationLng,
        TravelMode mode,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var profile = mode switch
        {
            TravelMode.Motorbike => DrivingProfile,
            TravelMode.Walking => WalkingProfile,
            _ => null
        };
        if (profile is null)
        {
            return null;
        }

        var apiKey = _settings.OpenRouteServiceApiKey?.Trim();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            Trace.TraceWarning("OpenRouteService directions skipped because Routing:OpenRouteServiceApiKey is not configured.");
            return null;
        }

        var timeoutSeconds = _settings.TimeoutSeconds > 0
            ? _settings.TimeoutSeconds
            : RoutingSettings.DefaultTimeoutSeconds;

        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

        try
        {
            var baseUrl = string.IsNullOrWhiteSpace(_settings.BaseUrl)
                ? RoutingSettings.DefaultBaseUrl
                : _settings.BaseUrl.TrimEnd('/');
            var url = $"{baseUrl}/v2/directions/{profile}/geojson";

            var payload = new
            {
                coordinates = new[]
                {
                    new[] { originLng, originLat },
                    new[] { destinationLng, destinationLat }
                }
            };

            using var request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Headers.TryAddWithoutValidation("Authorization", apiKey);
            request.Headers.TryAddWithoutValidation("Accept", "application/geo+json, application/json");
            request.Content = JsonContent.Create(payload);

            using var response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseContentRead, linkedCts.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                // BR-LOC-02: never log coordinates or response error messages that may echo them.
                Trace.TraceWarning(
                    "OpenRouteService directions profile '{0}' returned HTTP {1}; falling back to straight-line distance.",
                    profile,
                    (int)response.StatusCode);
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(linkedCts.Token).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: linkedCts.Token).ConfigureAwait(false);
            return ParseGeoJson(doc.RootElement);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            Trace.TraceWarning("OpenRouteService directions timed out after {0}s; falling back to straight-line distance.", timeoutSeconds);
            return null;
        }
        catch (HttpRequestException ex)
        {
            Trace.TraceWarning("OpenRouteService directions HTTP request failed ({0}); falling back to straight-line distance.", ex.Message);
            return null;
        }
        // InvalidOperationException: valid JSON whose values are of the wrong kind (UC-18 E1).
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            Trace.TraceWarning("OpenRouteService directions JSON parse failed ({0}); falling back to straight-line distance.", ex.Message);
            return null;
        }
    }

    private static DirectionsPortResult? ParseGeoJson(JsonElement root)
    {
        if (!root.TryGetProperty("features", out var features) ||
            features.ValueKind != JsonValueKind.Array ||
            features.GetArrayLength() == 0)
        {
            return null;
        }

        var first = features[0];
        if (!TryParsePath(first, out var path) ||
            !first.TryGetProperty("properties", out var properties) ||
            !properties.TryGetProperty("summary", out var summary) ||
            !summary.TryGetProperty("distance", out var distanceProp) ||
            !summary.TryGetProperty("duration", out var durationProp) ||
            !distanceProp.TryGetDouble(out var distanceMeters) ||
            !durationProp.TryGetDouble(out var durationSeconds) ||
            !double.IsFinite(distanceMeters) ||
            !double.IsFinite(durationSeconds))
        {
            return null;
        }

        if (!TryParseSteps(properties, path.Count, out var steps))
        {
            return null;
        }

        return new DirectionsPortResult(
            DistanceMeters: Math.Max(0, (int)Math.Round(distanceMeters, MidpointRounding.AwayFromZero)),
            DurationSeconds: Math.Max(0, (int)Math.Round(durationSeconds, MidpointRounding.AwayFromZero)),
            Path: path,
            Steps: steps);
    }

    private static bool TryParsePath(JsonElement feature, out List<GeoPoint> path)
    {
        path = [];
        if (!feature.TryGetProperty("geometry", out var geometry) ||
            !geometry.TryGetProperty("coordinates", out var coords) ||
            coords.ValueKind != JsonValueKind.Array ||
            coords.GetArrayLength() < 2)
        {
            return false;
        }

        foreach (var pair in coords.EnumerateArray())
        {
            if (pair.ValueKind != JsonValueKind.Array ||
                pair.GetArrayLength() < 2 ||
                !pair[0].TryGetDouble(out var lng) ||
                !pair[1].TryGetDouble(out var lat) ||
                !double.IsFinite(lat) ||
                !double.IsFinite(lng) ||
                lat is < -90.0 or > 90.0 ||
                lng is < -180.0 or > 180.0)
            {
                path.Clear();
                return false;
            }

            path.Add(new GeoPoint(lat, lng));
        }

        return path.Count >= 2;
    }

    private static bool TryParseSteps(JsonElement properties, int pathCount, out List<DirectionsPortStep> steps)
    {
        steps = [];
        if (!properties.TryGetProperty("segments", out var segments) ||
            segments.ValueKind != JsonValueKind.Array ||
            segments.GetArrayLength() == 0)
        {
            return false;
        }

        var firstSeg = segments[0];
        if (!firstSeg.TryGetProperty("steps", out var rawSteps) ||
            rawSteps.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (var raw in rawSteps.EnumerateArray())
        {
            if (!raw.TryGetProperty("type", out var typeProp) ||
                !typeProp.TryGetInt32(out var orsType) ||
                !raw.TryGetProperty("distance", out var distProp) ||
                !distProp.TryGetDouble(out var stepDist) ||
                !raw.TryGetProperty("duration", out var durProp) ||
                !durProp.TryGetDouble(out var stepDur) ||
                !double.IsFinite(stepDist) ||
                !double.IsFinite(stepDur) ||
                !raw.TryGetProperty("way_points", out var wayPoints) ||
                wayPoints.ValueKind != JsonValueKind.Array ||
                wayPoints.GetArrayLength() < 2 ||
                !wayPoints[0].TryGetInt32(out var rawStart) ||
                !wayPoints[1].TryGetInt32(out var rawEnd))
            {
                steps.Clear();
                return false;
            }

            var start = Math.Clamp(rawStart, 0, pathCount - 1);
            var end = Math.Clamp(rawEnd, start, pathCount - 1);

            string? streetName = null;
            if (raw.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
            {
                var trimmed = nameProp.GetString()?.Trim();
                if (!string.IsNullOrEmpty(trimmed) && !string.Equals(trimmed, "-", StringComparison.Ordinal))
                {
                    streetName = trimmed;
                }
            }

            int? roundaboutExit = null;
            if (raw.TryGetProperty("exit_number", out var exitProp) && exitProp.TryGetInt32(out var exitNum))
            {
                roundaboutExit = exitNum;
            }

            steps.Add(new DirectionsPortStep(
                Maneuver: MapManeuver(orsType),
                StreetName: streetName,
                DistanceMeters: Math.Max(0, (int)Math.Round(stepDist, MidpointRounding.AwayFromZero)),
                DurationSeconds: Math.Max(0, (int)Math.Round(stepDur, MidpointRounding.AwayFromZero)),
                PathStartIndex: start,
                PathEndIndex: end,
                RoundaboutExit: roundaboutExit));
        }

        return steps.Count > 0;
    }

    private static ManeuverType MapManeuver(int orsType) => orsType switch
    {
        0 => ManeuverType.TurnLeft,
        1 => ManeuverType.TurnRight,
        2 => ManeuverType.SharpLeft,
        3 => ManeuverType.SharpRight,
        4 => ManeuverType.SlightLeft,
        5 => ManeuverType.SlightRight,
        6 => ManeuverType.Continue,
        7 => ManeuverType.EnterRoundabout,
        8 => ManeuverType.ExitRoundabout,
        9 => ManeuverType.UTurn,
        10 => ManeuverType.Arrive,
        11 => ManeuverType.Depart,
        12 => ManeuverType.KeepLeft,
        13 => ManeuverType.KeepRight,
        _ => ManeuverType.Continue
    };
}
