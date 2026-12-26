using RoomToRentRadar.Api.Data;
using RoomToRentRadar.Api.Services;
using RoomToRentRadar.Api.Services.Landlord;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Services.Places;

public interface IMapPlacesService
{
    /// <summary>
    /// 9 trường + 11 POI tại Thái Nguyên. <paramref name="category"/> lọc theo loại
    /// (<see cref="MapPlaceCategories"/>); <paramref name="campusId"/> bật khoảng cách tới campus và sắp POI gần nhất trước.
    /// </summary>
    MapPlacesResponse GetPlaces(string? category = null, string? campusId = null);
}

/// <summary>US18 / T18.1 — danh mục địa điểm cố định cho bản đồ OpenStreetMap (MAUI T18.2 / T18.3).</summary>
public sealed class MapPlacesService : IMapPlacesService
{
    public MapPlacesResponse GetPlaces(string? category = null, string? campusId = null)
    {
        var normalizedCategory = NormalizeCategory(category);
        var reference = ResolveReferenceCampus(campusId);

        var campuses = ThaiNguyenPlaces.Campuses
            .Where(p => normalizedCategory is null || p.Category == normalizedCategory)
            .Select(p => ToDto(p, reference))
            .ToList();

        var pois = ThaiNguyenPlaces.Pois
            .Where(p => normalizedCategory is null || p.Category == normalizedCategory)
            .Select(p => ToDto(p, reference))
            .ToList();

        if (reference is not null)
        {
            // Giữ thứ tự gốc khi bằng khoảng cách (OrderBy ổn định).
            pois = pois.OrderBy(p => p.DistanceMeters).ToList();
        }

        return new MapPlacesResponse
        {
            Campuses = campuses,
            Pois = pois,
            TotalCount = campuses.Count + pois.Count,
            ReferenceCampusId = reference?.Id
        };
    }

    private static string? NormalizeCategory(string? category)
    {
        if (string.IsNullOrWhiteSpace(category))
        {
            return null;
        }

        var normalized = category.Trim().ToLowerInvariant();
        if (normalized == "university")
        {
            return MapPlaceCategories.Campus;
        }

        return MapPlaceCategories.All.Contains(normalized)
            ? normalized
            : throw RequestValidationException.For(
                "category",
                $"Loại địa điểm '{category}' không hợp lệ. Chọn một trong: {string.Join(", ", MapPlaceCategories.All)}.");
    }

    private static CampusLocation? ResolveReferenceCampus(string? campusId)
    {
        if (string.IsNullOrWhiteSpace(campusId))
        {
            return null;
        }

        return CampusLocations.TryFind(campusId, out var campus)
            ? campus
            : throw RequestValidationException.For(
                "campusId",
                $"Không hỗ trợ cơ sở '{campusId}'. Chọn một trong: {string.Join(", ", CampusIds.Universities)}.");
    }

    private static MapPlaceDto ToDto(ThaiNguyenPlace place, CampusLocation? reference) => new()
    {
        Id = place.Id,
        Name = place.Name,
        ShortName = place.ShortName,
        Category = place.Category,
        Address = place.Address,
        Latitude = place.Latitude,
        Longitude = place.Longitude,
        DistanceMeters = reference is null
            ? null
            : Math.Round(CampusLocations.HaversineMeters(reference.Point, [place.Longitude, place.Latitude]))
    };
}
