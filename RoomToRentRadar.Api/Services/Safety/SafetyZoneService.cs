using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Api.Repositories;
using RoomToRentRadar.Api.Services.Geo;
using RoomToRentRadar.Api.Services.Landlord;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Services.Safety;

public interface ISafetyZoneService
{
    /// <summary>Các vùng an ninh quanh campus (GeoJSON FeatureCollection + chú giải 5 màu), gần campus trước.</summary>
    /// <exception cref="RequestValidationException">campusId / tier / radiusKm không hợp lệ.</exception>
    Task<SafetyZoneCollectionDto> GetZonesAsync(
        string? campusId,
        string? tier,
        double? radiusKm,
        CancellationToken cancellationToken = default);

    /// <summary>Chi tiết một vùng (ghi chú đánh giá — US13 AC2); null nếu không tồn tại.</summary>
    Task<SafetyZoneFeatureDto?> GetByIdAsync(
        string zoneId,
        string? campusId,
        CancellationToken cancellationToken = default);

    /// <summary>Vùng chứa điểm [lng, lat] (vd. vị trí một phòng trọ); null nếu điểm không thuộc vùng nào.</summary>
    /// <exception cref="RequestValidationException">Tọa độ hoặc campusId không hợp lệ.</exception>
    Task<SafetyZoneFeatureDto?> FindAtAsync(
        double longitude,
        double latitude,
        string? campusId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// US13 / T13.1 — API vùng an ninh &amp; đánh giá khu vực dạng GeoJSON cho heatmap 5 mức trên MapSearchPage (MAUI T13.3).
/// AC1: 5 vùng màu + chú giải để bật/tắt; AC2: ghi chú đánh giá khi chạm vào vùng hoặc mục chú giải.
/// </summary>
public sealed class SafetyZoneService(ISafetyZoneRepository repository) : ISafetyZoneService
{
    public const double DefaultRadiusKm = 3;
    public const double MinRadiusKm = 0.5;
    public const double MaxRadiusKm = 10;

    public const string Disclaimer =
        "Đánh giá mang tính tham khảo, tổng hợp từ phản ánh của sinh viên và dữ liệu khu vực; cập nhật định kỳ.";

    public async Task<SafetyZoneCollectionDto> GetZonesAsync(
        string? campusId,
        string? tier,
        double? radiusKm,
        CancellationToken cancellationToken = default)
    {
        var campus = ResolveCampus(campusId);
        var tierFilter = ResolveTier(tier);
        var radiusMeters = ResolveRadiusKm(radiusKm) * 1000;

        var zones = await repository.GetAllAsync(cancellationToken);
        var features = zones
            .Where(z => tierFilter is null || string.Equals(z.Tier, tierFilter, StringComparison.OrdinalIgnoreCase))
            .Select(z => ToFeature(z, campus))
            .Where(f => f.Properties.DistanceToCampusMeters <= radiusMeters)
            .OrderBy(f => f.Properties.DistanceToCampusMeters)
            .ThenBy(f => f.Id, StringComparer.Ordinal)
            .ToList();

        return new SafetyZoneCollectionDto
        {
            CampusId = campus.Id,
            TierFilter = tierFilter,
            Features = features,
            Legend = SafetyZoneTiers.Legend,
            Disclaimer = Disclaimer
        };
    }

    public async Task<SafetyZoneFeatureDto?> GetByIdAsync(
        string zoneId,
        string? campusId,
        CancellationToken cancellationToken = default)
    {
        var campus = ResolveCampus(campusId);
        if (string.IsNullOrWhiteSpace(zoneId))
        {
            return null;
        }

        var zone = await repository.GetByIdAsync(zoneId, cancellationToken);
        return zone is null ? null : ToFeature(zone, campus);
    }

    public async Task<SafetyZoneFeatureDto?> FindAtAsync(
        double longitude,
        double latitude,
        string? campusId,
        CancellationToken cancellationToken = default)
    {
        if (double.IsNaN(longitude) || longitude is < -180 or > 180)
        {
            throw RequestValidationException.For("lng", "Kinh độ phải nằm trong khoảng -180..180.");
        }

        if (double.IsNaN(latitude) || latitude is < -90 or > 90)
        {
            throw RequestValidationException.For("lat", "Vĩ độ phải nằm trong khoảng -90..90.");
        }

        var campus = ResolveCampus(campusId);
        double[] point = [longitude, latitude];
        var zones = await repository.GetAllAsync(cancellationToken);

        // Nếu dữ liệu thật có vùng chồng lấn: ưu tiên mức rủi ro cao hơn (level nhỏ hơn) để cảnh báo an toàn.
        var match = zones
            .Where(z => GeoPolygon.Contains(z.Ring, point))
            .OrderBy(z => SafetyZoneTiers.Get(z.Tier).Level)
            .FirstOrDefault();
        return match is null ? null : ToFeature(match, campus);
    }

    private static CampusLocation ResolveCampus(string? campusId) =>
        CampusLocations.TryFind(CampusIds.OrDefault(campusId), out var campus)
            ? campus
            : throw RequestValidationException.For(
                "campusId",
                $"Không hỗ trợ cơ sở '{campusId}'. Chọn một trong: {string.Join(", ", CampusLocations.All.Select(c => c.Id))}.");

    private static string? ResolveTier(string? tier)
    {
        if (string.IsNullOrWhiteSpace(tier))
        {
            return null;
        }

        return SafetyZoneTiers.Normalize(tier)
            ?? throw RequestValidationException.For(
                "tier",
                $"Mức '{tier}' không hợp lệ. Chọn một trong: {string.Join(", ", SafetyZoneTiers.All)}.");
    }

    private static double ResolveRadiusKm(double? radiusKm)
    {
        var radius = radiusKm ?? DefaultRadiusKm;
        return double.IsNaN(radius) || radius is < MinRadiusKm or > MaxRadiusKm
            ? throw RequestValidationException.For(
                "radiusKm",
                $"Bán kính phải trong khoảng {MinRadiusKm}–{MaxRadiusKm} km.")
            : radius;
    }

    private static SafetyZoneFeatureDto ToFeature(SafetyZoneDocument zone, CampusLocation campus)
    {
        var tier = SafetyZoneTiers.Get(zone.Tier);
        return new SafetyZoneFeatureDto
        {
            Id = zone.Id,
            Geometry = new GeoJsonPolygonDto
            {
                Coordinates = [zone.Ring.Select(p => new[] { p[0], p[1] }).ToList()]
            },
            Properties = new SafetyZonePropertiesDto
            {
                ZoneId = zone.Id,
                Name = zone.Name,
                Tier = tier.Tier,
                Level = tier.Level,
                Label = tier.Label,
                ColorHex = tier.ColorHex,
                SafetyScore = zone.SafetyScore,
                Note = zone.Note,
                DistanceToCampusMeters = Math.Round(CampusLocations.HaversineMeters(campus.Point, Centroid(zone.Ring))),
                UpdatedAt = zone.UpdatedAt
            }
        };
    }

    /// <summary>Trọng tâm xấp xỉ (trung bình các đỉnh, bỏ điểm đóng ring) — đủ cho ô vài trăm mét.</summary>
    private static double[] Centroid(IReadOnlyList<double[]> ring)
    {
        var vertices = ring.Count > 1 && ring[0][0] == ring[^1][0] && ring[0][1] == ring[^1][1]
            ? ring.Take(ring.Count - 1).ToList()
            : ring.ToList();
        return vertices.Count == 0
            ? [0, 0]
            : [vertices.Average(p => p[0]), vertices.Average(p => p[1])];
    }
}
