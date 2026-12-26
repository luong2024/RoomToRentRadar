namespace RoomToRentRadar.Shared.Dtos;

/// <summary>Loại địa điểm trên bản đồ (US18 / T18.1).</summary>
public static class MapPlaceCategories
{
    public const string Campus = "campus";
    public const string Supermarket = "supermarket";
    public const string Market = "market";
    public const string Square = "square";

    public static IReadOnlyList<string> All { get; } = [Campus, Supermarket, Market, Square];
}

/// <summary>
/// Một địa điểm trên bản đồ OpenStreetMap (trường đại học hoặc POI).
/// Khớp record <c>MapPlace(Id, Name, Category, Latitude, Longitude)</c> bên MAUI T18.2 (JSON camelCase).
/// </summary>
public sealed class MapPlaceDto
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>Tên viết tắt (ICTU, TNUS...) cho trường; POI để trống.</summary>
    public string? ShortName { get; set; }

    /// <summary>Một giá trị của <see cref="MapPlaceCategories"/>.</summary>
    public string Category { get; set; } = MapPlaceCategories.Campus;

    public string Address { get; set; } = string.Empty;

    public double Latitude { get; set; }

    public double Longitude { get; set; }

    /// <summary>Khoảng cách đường chim bay (mét) tới campus trong query; null khi không gửi campusId.</summary>
    public double? DistanceMeters { get; set; }
}

/// <summary>Kết quả GET /api/v1/map/places?category=&amp;campusId= (US18 / T18.1).</summary>
public sealed class MapPlacesResponse
{
    public List<MapPlaceDto> Campuses { get; set; } = [];

    public List<MapPlaceDto> Pois { get; set; } = [];

    /// <summary>Tổng số địa điểm trả về (campuses + pois).</summary>
    public int TotalCount { get; set; }

    /// <summary>Campus dùng để tính <see cref="MapPlaceDto.DistanceMeters"/>; null khi không gửi.</summary>
    public string? ReferenceCampusId { get; set; }
}
