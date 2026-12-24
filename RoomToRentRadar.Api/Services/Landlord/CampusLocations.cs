using System.Diagnostics.CodeAnalysis;
using RoomToRentRadar.Api.Data;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Services.Landlord;

/// <summary>Một cơ sở trường đích (tọa độ GeoJSON [lng, lat]).</summary>
public sealed record CampusLocation(string Id, string Name, double Longitude, double Latitude)
{
    public double[] Point => [Longitude, Latitude];
}

/// <summary>Danh mục campus và khoảng cách Haversine tới campus (dùng cho T08.2 và T09.1).</summary>
public static class CampusLocations
{
    private const double EarthRadiusMeters = 6_371_000;

    /// <summary>
    /// 4 điểm đầu giữ nguyên tên/tọa độ như MAUI T09.2 (<c>MockCommuteService</c>);
    /// US18 / T18.1 bổ sung các trường còn lại trong 9 trường Thái Nguyên từ <see cref="ThaiNguyenPlaces"/>.
    /// </summary>
    private static readonly Dictionary<string, CampusLocation> Campuses = BuildCampuses();

    private static Dictionary<string, CampusLocation> BuildCampuses()
    {
        var campuses = new CampusLocation[]
        {
            new(CampusIds.IctuMain, "Cổng chính ICTU (Z115)", 105.8066, 21.5850),
            new(CampusIds.IctuDorm, "Ký túc xá ĐH CNTT&TT", 105.8045, 21.5868),
            new(CampusIds.TnuCenter, "Đại học Thái Nguyên (Trung tâm)", 105.8144, 21.5889),
            new(CampusIds.TuafMain, "ĐH Nông Lâm Thái Nguyên", 105.8082, 21.5945)
        }.ToDictionary(c => c.Id, StringComparer.OrdinalIgnoreCase);

        foreach (var place in ThaiNguyenPlaces.Campuses)
        {
            campuses.TryAdd(place.Id, new CampusLocation(place.Id, place.Name, place.Longitude, place.Latitude));
        }

        return campuses;
    }

    public static IReadOnlyCollection<CampusLocation> All => Campuses.Values;

    public static bool TryFind(string? campusId, [NotNullWhen(true)] out CampusLocation? campus)
    {
        campus = null;
        return campusId is not null && Campuses.TryGetValue(campusId.Trim(), out campus);
    }

    /// <summary>Tọa độ campus; campus không biết =&gt; campus mặc định.</summary>
    public static double[] Get(string? campusId) =>
        (TryFind(campusId, out var campus) ? campus : Campuses[CampusIds.Default]).Point;

    /// <summary>Khoảng cách (mét) từ campus tới điểm [lng, lat].</summary>
    public static double DistanceFromCampusMeters(string? campusId, double[] point) =>
        HaversineMeters(Get(campusId), point);

    public static double HaversineMeters(double[] from, double[] to)
    {
        double lat1 = ToRadians(from[1]), lat2 = ToRadians(to[1]);
        double dLat = lat2 - lat1, dLng = ToRadians(to[0] - from[0]);
        double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                   + Math.Cos(lat1) * Math.Cos(lat2) * Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        return 2 * EarthRadiusMeters * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    private static double ToRadians(double degrees) => degrees * Math.PI / 180;
}
