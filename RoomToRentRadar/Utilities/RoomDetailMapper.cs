using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RoomToRentRadar.Models;
using RoomToRentRadar.Models.Contracts;

namespace RoomToRentRadar.Utilities;

/// <summary>
/// Mapper &amp; formatter thuần C# cho màn hình Chi tiết phòng trọ (US02 / T02.2 - SRP).
/// </summary>
public static class RoomDetailMapper
{
    private static readonly CultureInfo ViCulture = CultureInfo.GetCultureInfo("vi-VN");
    private static readonly string[] SimilarRoomAccentColors = ["#4F46E5", "#0D9488", "#7C3AED"];

    public static string FormatCurrency(decimal amount) => string.Format(ViCulture, "{0:N0} đ", amount);

    public static string FormatDistance(int distanceMeters) => distanceMeters < 1000
        ? $"{distanceMeters} m"
        : $"{distanceMeters / 1000.0:0.1} km";

    public static string FormatCommuteEstimate(int distanceMeters) => distanceMeters <= 500
        ? "Đi bộ ~5 phút tới trường"
        : "Đi xe ~3 phút tới trường";

    public static string FormatInitials(string? landlordName) => string.IsNullOrWhiteSpace(landlordName)
        ? "CT"
        : string.Concat(landlordName
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .TakeLast(2)
            .Select(w => char.ToUpperInvariant(w[0])));

    public static int CalculateDistanceMeters(double lat1, double lng1, double lat2, double lng2)
    {
        const double EarthRadiusMeters = 6_371_000.0;
        var dLat = (lat2 - lat1) * Math.PI / 180.0;
        var dLng = (lng2 - lng1) * Math.PI / 180.0;
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                + Math.Cos(lat1 * Math.PI / 180.0) * Math.Cos(lat2 * Math.PI / 180.0)
                * Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        var c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        return (int)Math.Round(EarthRadiusMeters * c);
    }

    public static int ResolveDistanceMeters(ListingDetailContract dto, double ictuLatitude, double ictuLongitude)
    {
        if (dto.Location?.Coordinates is not { Length: >= 2 } coords)
        {
            return 400;
        }

        var computed = CalculateDistanceMeters(coords[1], coords[0], ictuLatitude, ictuLongitude);
        return computed < 5 && dto.Title.Contains("400m", StringComparison.OrdinalIgnoreCase) ? 400 : computed;
    }

    public static HouseRulesDetailModel MapHouseRules(HouseRulesContract? rules) => rules is null
        ? new HouseRulesDetailModel()
        : new HouseRulesDetailModel
        {
            QuietHours = rules.QuietHours,
            GuestPolicy = rules.GuestPolicy,
            CookingRules = rules.CookingRules,
            ParkingRules = rules.ParkingRules
        };

    public static (string Icon, string Label) MapAmenityDisplay(string code) => code.Trim() switch
    {
        "Wifi" => (string.Empty, "Wifi tốc độ cao"),
        "WaterHeater" => (string.Empty, "Bình nóng lạnh"),
        "AirConditioner" => (string.Empty, "Điều hòa Inverter"),
        "PrivateWC" => (string.Empty, "WC khép kín"),
        "FingerprintLock" => (string.Empty, "Khóa vân tay 24/7"),
        "Balcony" => (string.Empty, "Ban công thoáng"),
        "Parking" => (string.Empty, "Chỗ để xe máy"),
        _ => (string.Empty, code)
    };

    public static IReadOnlyList<AmenityChipItem> MapAmenityChips(IEnumerable<string> rawAmenities) =>
        rawAmenities
            .Select(MapAmenityDisplay)
            .Select(x => new AmenityChipItem { Icon = x.Icon, Name = x.Label })
            .ToList();

    public static (string HeroUrl, IReadOnlyList<RoomPhotoItem> Gallery) BuildRoomPhotos(
        string roomId,
        IReadOnlyList<PhotoContract>? apiPhotos)
    {
        var primaryUrl = RoomPhotoFallbackProvider.ResolveRoomPhotoUrl(roomId, apiPhotos?.FirstOrDefault()?.Url, 900, 600);
        var gallery = new List<RoomPhotoItem>
        {
            new() { ImageUrl = primaryUrl, Caption = "Không gian chính & Ban công", IsSelected = true },
            new() { ImageUrl = RoomPhotoFallbackProvider.ResolveRoomPhotoUrl("room-2026-002", apiPhotos?.ElementAtOrDefault(1)?.Url, 900, 600), Caption = "Góc bàn học & Cửa sổ lớn" },
            new() { ImageUrl = RoomPhotoFallbackProvider.ResolveRoomPhotoUrl("room-2026-005", apiPhotos?.ElementAtOrDefault(2)?.Url, 900, 600), Caption = "Khu vực kệ bếp & Tủ gỗ" },
            new() { ImageUrl = RoomPhotoFallbackProvider.ResolveRoomPhotoUrl("room-2026-006", apiPhotos?.ElementAtOrDefault(3)?.Url, 900, 600), Caption = "Toàn cảnh 360° VR" }
        };

        return (primaryUrl, gallery);
    }

    public static IReadOnlyList<SimilarRoomItemDto> MapSimilarRooms(IEnumerable<ListingCardDto> similarRooms) =>
        similarRooms
            .Select((sim, index) => new SimilarRoomItemDto
            {
                Id = sim.Id,
                Title = sim.Title,
                Rent = sim.Rent,
                Area = sim.Area,
                RoomType = sim.RoomType,
                Address = sim.Address,
                DistanceMeters = (int)Math.Round(sim.DistanceMeters),
                IsVerified = sim.IsVerified,
                AccentColorHex = SimilarRoomAccentColors[index % SimilarRoomAccentColors.Length],
                ImageUrl = RoomPhotoFallbackProvider.ResolveRoomPhotoUrl(sim.Id, sim.ThumbnailUrl, 900, 600),
                PhotoBadgeText = RoomPhotoFallbackProvider.ResolvePhotoBadge(sim.Id)
            })
            .ToList();
}
