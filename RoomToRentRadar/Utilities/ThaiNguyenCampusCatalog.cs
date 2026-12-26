using System;
using System.Collections.Generic;
using System.Linq;
using RoomToRentRadar.Models;
using RoomToRentRadar.Models.Contracts;

namespace RoomToRentRadar.Utilities;

public sealed record CampusOptionItem(
    string CampusId,
    string ShortName,
    string DisplayName,
    double Latitude,
    double Longitude)
{
    public override string ToString() => DisplayName;
}

public static class ThaiNguyenCampusCatalog
{
    public const string DefaultCampusId = "ictu-main";

    public static IReadOnlyList<CampusOptionItem> AllCampuses { get; } =
    [
        new("ictu-main", "ICTU", "ĐH CNTT & Truyền thông (ICTU)", 21.5850, 105.8066),
        new("tnus-main", "TNUS", "ĐH Khoa học (TNUS)", 21.5889, 105.8068),
        new("tueba-main", "TUEBA", "ĐH Kinh tế & QTKD (TUEBA)", 21.5877, 105.8141),
        new("tuaf-main", "TUAF", "ĐH Nông Lâm (TUAF)", 21.5945, 105.8082),
        new("tnut-main", "TNUT", "ĐH Kỹ thuật Công nghiệp (TNUT)", 21.5536, 105.8473),
        new("tnue-main", "TNUE", "ĐH Sư phạm (TNUE)", 21.5924, 105.8442),
        new("tump-main", "TUMP", "ĐH Y - Dược (TUMP)", 21.5946, 105.8403),
        new("sfl-main", "SFL", "Trường Ngoại ngữ - ĐHTN (SFL)", 21.5914, 105.8086),
        new("is-tnu-main", "IS-TNU", "Khoa Quốc tế - ĐHTN (IS-TNU)", 21.5895, 105.8135)
    ];

    public static CampusOptionItem FindByIdOrDefault(string? campusId)
    {
        if (string.IsNullOrWhiteSpace(campusId))
        {
            return AllCampuses[0];
        }

        return AllCampuses.FirstOrDefault(
                   c => string.Equals(c.CampusId, campusId.Trim(), StringComparison.OrdinalIgnoreCase))
               ?? AllCampuses[0];
    }

    public static bool IsKnownCampus(string? campusId) =>
        !string.IsNullOrWhiteSpace(campusId)
        && AllCampuses.Any(c => string.Equals(c.CampusId, campusId.Trim(), StringComparison.OrdinalIgnoreCase));

    public static bool ShouldFallbackEmptyCampus(string? campusId, int pageIndex, int totalCount, int itemCount) =>
        pageIndex == 1
        && totalCount == 0
        && itemCount == 0
        && !string.IsNullOrWhiteSpace(campusId)
        && !string.Equals(campusId.Trim(), DefaultCampusId, StringComparison.OrdinalIgnoreCase)
        && IsKnownCampus(campusId);

    public static IReadOnlyList<CampusOptionItem> MapFromLiveCampuses(
        IEnumerable<(string Id, string Name, double Latitude, double Longitude)> places)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var mapped = new List<CampusOptionItem>();

        foreach (var place in places)
        {
            if (string.IsNullOrWhiteSpace(place.Id) || string.IsNullOrWhiteSpace(place.Name))
                continue;

            var id = place.Id.Trim();
            if (!seen.Add(id))
                continue;

            var displayName = place.Name.Trim();
            var known = AllCampuses.FirstOrDefault(
                c => string.Equals(c.CampusId, id, StringComparison.OrdinalIgnoreCase));
            var shortName = known?.ShortName ?? ExtractShortName(displayName);
            mapped.Add(new CampusOptionItem(id, shortName, displayName, place.Latitude, place.Longitude));
        }

        return mapped.Count > 0 ? mapped : AllCampuses;
    }

    private static string ExtractShortName(string displayName)
    {
        var open = displayName.LastIndexOf('(');
        var close = displayName.LastIndexOf(')');
        if (open >= 0 && close > open + 1)
        {
            var inner = displayName[(open + 1)..close].Trim();
            if (inner.Length > 0)
                return inner;
        }

        return displayName;
    }

    public static bool IsPoiCategory(string? category) =>
        category is "near-supermarket" or "near-market" or "near-square";

    public static int? GetMaxDistanceMeters(string? category) => category switch
    {
        "near-ictu" or "near-campus" => 500,
        "near-supermarket" => 1200,
        "near-market" => 1000,
        "near-square" => 2000,
        _ => null
    };

    public static IReadOnlyList<RoomListingItemModel> FilterByPoiCategory(
        IReadOnlyList<RoomListingItemModel> items,
        string? category)
    {
        if (items.Count == 0 || !IsPoiCategory(category))
        {
            return items;
        }

        string[] keywords = category switch
        {
            "near-supermarket" => ["siêu thị", "winmart", "go!", "coop", "mini mart", "circle k", "bách hóa", "supermarket"],
            "near-market" => ["chợ", "z115", "tân thịnh", "quang trung", "market"],
            "near-square" => ["quảng trường", "hồ điều hòa", "lương ngọc quyến", "trung tâm", "bắc nam", "square"],
            _ => []
        };

        var matched = items
            .Where(item => keywords.Any(k =>
                item.Title.Contains(k, StringComparison.OrdinalIgnoreCase)
                || item.Address.Contains(k, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        return matched.Count > 0 ? matched : items;
    }

    public static IReadOnlyList<ListingCardDto> ProjectForCampus(
        IReadOnlyList<ListingCardDto> baseRooms,
        string? campusId)
    {
        if (string.IsNullOrWhiteSpace(campusId)
            || string.Equals(campusId.Trim(), DefaultCampusId, StringComparison.OrdinalIgnoreCase))
        {
            return baseRooms;
        }

        var normalizedId = campusId.Trim();
        var campusIndex = -1;
        for (var i = 0; i < AllCampuses.Count; i++)
        {
            if (string.Equals(AllCampuses[i].CampusId, normalizedId, StringComparison.OrdinalIgnoreCase))
            {
                campusIndex = i;
                break;
            }
        }

        if (campusIndex < 0)
        {
            return [];
        }

        var campus = AllCampuses[campusIndex];
        string[] poiHints = ["gần siêu thị", "gần chợ", "gần quảng trường", "trung tâm"];

        var projected = new List<ListingCardDto>(baseRooms.Count);
        for (var i = 0; i < baseRooms.Count; i++)
        {
            var room = baseRooms[i];
            var shiftedDistance = 150 + (((room.DistanceMeters + (campusIndex * 190) + (i * 45)) % 2200));
            var title = room.Title.Replace("ICTU", campus.ShortName, StringComparison.OrdinalIgnoreCase);
            if (!title.Contains(campus.ShortName, StringComparison.OrdinalIgnoreCase))
            {
                title = $"{title} ({campus.ShortName})";
            }

            var poiHint = poiHints[(i + campusIndex) % poiHints.Length];
            var address = room.Address.Contains(campus.ShortName, StringComparison.OrdinalIgnoreCase)
                ? room.Address
                : $"Khu {campus.ShortName} ({poiHint}), {room.Address}";

            projected.Add(new ListingCardDto
            {
                Id = room.Id,
                CampusId = campus.CampusId,
                Title = title,
                Rent = room.Rent,
                Area = room.Area,
                DistanceMeters = shiftedDistance,
                RoomType = room.RoomType,
                Address = address,
                ThumbnailUrl = room.ThumbnailUrl,
                Status = room.Status,
                IsVerified = room.IsVerified,
                Has360 = room.Has360
            });
        }

        return projected;
    }
}
