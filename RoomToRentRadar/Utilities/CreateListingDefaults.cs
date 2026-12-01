using System.Collections.Generic;
using RoomToRentRadar.Models;
using RoomToRentRadar.Models.Contracts;

namespace RoomToRentRadar.Utilities;

/// <summary>
/// Giá trị mặc định, danh mục lựa chọn và dữ liệu ảnh mẫu cho form đăng tin (US08 / T08.1).
/// </summary>
public static class CreateListingDefaults
{
    public const string DefaultCampusId = "ictu-main";
    public const string DefaultRoomType = "Phòng khép kín";
    public const string DefaultQuietHours = "23:00 - 05:30";
    public const string DefaultGuestPolicy = "Khách về trước 22:30, qua đêm báo trước chủ nhà";
    public const string DefaultCookingRules = "Được nấu ăn bằng bếp từ, giữ vệ sinh chung";
    public const string DefaultParkingRules = "Để xe đúng vạch tầng 1, khóa cổ xe";

    public static IReadOnlyList<ListingRoomTypeOptionModel> CreateRoomTypeOptions() =>
    [
        new() { Value = "Phòng khép kín", Icon = "🚪", IsSelected = true },
        new() { Value = "Studio", Icon = "✨", IsSelected = false },
        new() { Value = "Gác xép", Icon = "🪜", IsSelected = false },
        new() { Value = "Chung cư mini", Icon = "🏢", IsSelected = false }
    ];

    public static IReadOnlyList<SelectableAmenityModel> CreateAmenities() =>
    [
        new() { Code = "Wifi", Icon = "📶", Label = "Wifi tốc độ cao", IsSelected = true },
        new() { Code = "PrivateWC", Icon = "🚽", Label = "WC khép kín", IsSelected = true },
        new() { Code = "WaterHeater", Icon = "🚿", Label = "Bình nóng lạnh", IsSelected = false },
        new() { Code = "AirConditioner", Icon = "❄️", Label = "Điều hòa", IsSelected = false },
        new() { Code = "FingerprintLock", Icon = "🔐", Label = "Khóa vân tay", IsSelected = false },
        new() { Code = "Balcony", Icon = "🌤️", Label = "Ban công thoáng", IsSelected = false },
        new() { Code = "Parking", Icon = "🛵", Label = "Chỗ để xe máy", IsSelected = false }
    ];

    public static IReadOnlyList<(string FileName, string Mime, long Size, string Url, bool Is360)> GetSamplePhotos() =>
    [
        ("phong_chinh_ictu.jpg", "image/jpeg", 1_450_000, RoomPhotoFallbackProvider.ResolveRoomPhotoUrl("room-2026-001", null), false),
        ("ban_cong_z115.png", "image/png", 1_820_000, RoomPhotoFallbackProvider.ResolveRoomPhotoUrl("room-2026-002", null), false),
        ("toan_canh_360.jpg", "image/jpeg", 2_150_000, RoomPhotoFallbackProvider.ResolveRoomPhotoUrl("room-2026-006", null), true)
    ];

    public static CreateListingHouseRulesPayload CreateDefaultHouseRulesPayload(
        string? quietHours,
        string? guestPolicy,
        string? cookingRules,
        string? parkingRules) => new()
        {
            QuietHours = (quietHours ?? string.Empty).Trim(),
            GuestPolicy = (guestPolicy ?? string.Empty).Trim(),
            CookingRules = (cookingRules ?? string.Empty).Trim(),
            ParkingRules = (parkingRules ?? string.Empty).Trim()
        };
}
