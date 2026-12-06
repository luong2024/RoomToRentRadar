using System.Text.Json;
using Microsoft.Extensions.Options;

namespace RoomToRentRadar.Api.Services.Commute;

/// <summary>
/// Định tuyến bằng Google Distance Matrix API: xe máy ≈ <c>driving</c>, xe buýt = <c>transit</c>, đi bộ = <c>walking</c>.
/// Chưa cấu hình <see cref="RoutingOptions.GoogleMapsApiKey"/> =&gt; trả null (dùng fallback, không gọi mạng).
/// </summary>
public sealed class GoogleDistanceMatrixRoutingService(
    HttpClient httpClient,
    IOptions<RoutingOptions> options) : IRoutingService
{
    private const string Driving = "driving";
    private const string Transit = "transit";
    private const string Walking = "walking";

    private readonly RoutingOptions _options = options.Value;

    public async Task<RouteEstimate?> GetRouteAsync(
        GeoCoordinate origin,
        GeoCoordinate destination,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.GoogleMapsApiKey))
        {
            return null;
        }

        var driving = await GetLegAsync(origin, destination, Driving, cancellationToken);
        if (driving is null)
        {
            return null;
        }

        var walking = await GetLegAsync(origin, destination, Walking, cancellationToken);
        // Nhiều tuyến ở Thái Nguyên không có dữ liệu xe buýt => ước tính theo quãng đường lái xe.
        var transit = await GetLegAsync(origin, destination, Transit, cancellationToken);

        var roadKm = driving.Value.DistanceKm;
        return new RouteEstimate(
            Math.Round(roadKm, 2),
            driving.Value.Minutes,
            transit?.Minutes ?? TravelTimeEstimator.BusMinutes(roadKm),
            walking?.Minutes ?? TravelTimeEstimator.WalkMinutes(roadKm));
    }

    private async Task<(double DistanceKm, int Minutes)?> GetLegAsync(
        GeoCoordinate origin,
        GeoCoordinate destination,
        string mode,
        CancellationToken cancellationToken)
    {
        var url = $"{_options.BaseUrl}?origins={origin}&destinations={destination}&mode={mode}"
                  + (mode == Transit ? "&transit_mode=bus&departure_time=now" : string.Empty)
                  + $"&key={Uri.EscapeDataString(_options.GoogleMapsApiKey)}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var json = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken);
        return ParseFirstElement(json.RootElement);
    }

    /// <summary>Đọc <c>rows[0].elements[0]</c>; null nếu status khác OK.</summary>
    public static (double DistanceKm, int Minutes)? ParseFirstElement(JsonElement root)
    {
        if (!IsOk(root)
            || !root.TryGetProperty("rows", out var rows) || rows.GetArrayLength() == 0
            || !rows[0].TryGetProperty("elements", out var elements) || elements.GetArrayLength() == 0)
        {
            return null;
        }

        var element = elements[0];
        if (!IsOk(element)
            || !element.TryGetProperty("distance", out var distance)
            || !element.TryGetProperty("duration", out var duration))
        {
            return null;
        }

        var meters = distance.GetProperty("value").GetDouble();
        var seconds = duration.GetProperty("value").GetDouble();
        return (meters / 1000.0, Math.Max(1, (int)Math.Round(seconds / 60.0, MidpointRounding.AwayFromZero)));
    }

    private static bool IsOk(JsonElement element) =>
        element.TryGetProperty("status", out var status)
        && string.Equals(status.GetString(), "OK", StringComparison.Ordinal);
}
