namespace RoomToRentRadar.Api.Services.Commute;

/// <summary>Tọa độ địa lý (vĩ độ, kinh độ) — thứ tự như Google Maps, khác GeoJSON [lng, lat].</summary>
public readonly record struct GeoCoordinate(double Latitude, double Longitude)
{
    public static GeoCoordinate FromGeoJson(IReadOnlyList<double> point) => new(point[1], point[0]);

    public override string ToString() =>
        FormattableString.Invariant($"{Latitude:0.######},{Longitude:0.######}");
}

/// <summary>Kết quả định tuyến thật từ nhà cung cấp bản đồ.</summary>
public sealed record RouteEstimate(double RoadDistanceKm, int MotorbikeMinutes, int BusMinutes, int WalkMinutes);

/// <summary>
/// Adapter dịch vụ định tuyến (Google Maps...). Trả <c>null</c> khi dịch vụ không khả dụng
/// (chưa cấu hình key, hết quota, không tìm được tuyến) để caller fallback sang đường chim bay (US09 AC3).
/// </summary>
public interface IRoutingService
{
    Task<RouteEstimate?> GetRouteAsync(GeoCoordinate origin, GeoCoordinate destination, CancellationToken cancellationToken = default);
}

/// <summary>Cấu hình section <c>Routing</c> trong appsettings. Key thật đặt qua user-secrets / biến môi trường.</summary>
public sealed class RoutingOptions
{
    public const string SectionName = "Routing";

    public string GoogleMapsApiKey { get; set; } = string.Empty;

    public string BaseUrl { get; set; } = "https://maps.googleapis.com/maps/api/distancematrix/json";

    public int TimeoutSeconds { get; set; } = 5;

    public int CacheHours { get; set; } = 24;
}
