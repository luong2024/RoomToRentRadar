using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Models.Contracts;
using RoomToRentRadar.Utilities;

namespace RoomToRentRadar.Models;

public sealed record SearchSortOptionModel(string Key, string DisplayName)
{
    public override string ToString() => DisplayName;
}

public class ActiveFilterChipModel : ObservableObject
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string DisplayText => $"{Label}  ✕";
}

public class RoomTypeOptionModel : ObservableObject
{
    private bool _isSelected;

    public string Value { get; set; } = string.Empty;
    public string Icon { get; set; } = string.Empty;
    public string DisplayName => $"{Icon} {Value}";

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
            {
                OnPropertyChanged(nameof(ChipBackgroundHex));
                OnPropertyChanged(nameof(ChipTextColorHex));
            }
        }
    }

    public string ChipBackgroundHex => IsSelected ? "#512BD4" : "#F3F4F6";
    public string ChipTextColorHex => IsSelected ? "#FFFFFF" : "#374151";
}

public class FilteredRoomCardModel : ObservableObject
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public decimal Rent { get; set; }
    public double Area { get; set; }
    public string RoomType { get; set; } = string.Empty;
    public int DistanceMeters { get; set; }
    public string Address { get; set; } = string.Empty;
    public bool IsVerified { get; set; } = true;
    public double SecurityScore { get; set; } = 4.7;
    public string ImageUrl { get; set; } = string.Empty;
    public string PhotoBadgeText { get; set; } = "📷 5 ảnh • 360°";
    public string FallbackColorHex { get; set; } = "#4F46E5";

    public string FormattedRent => string.Format(CultureInfo.GetCultureInfo("vi-VN"), "{0:N0} đ/tháng", Rent);
    public string FormattedSpecs => $"📐 {Area:0.#} m²  •  🛵 Cách ICTU {DistanceMeters}m";
    public string FormattedSecurity => $"★ {SecurityScore:0.0}";
}

/// <summary>
/// LINQ helper tạo chip bộ lọc đang bật &amp; ánh xạ danh sách kết quả tìm kiếm (US04 / T04.2).
/// </summary>
public static class SearchFilterLinqHelper
{
    private static readonly CultureInfo ViCulture = CultureInfo.GetCultureInfo("vi-VN");
    private static readonly string[] CardAccentColors = ["#4F46E5", "#7C3AED", "#0D9488", "#2563EB", "#4338CA"];

    public static IReadOnlyList<RoomTypeOptionModel> CreateRoomTypeOptions(string allRoomTypesValue) =>
    [
        new() { Value = allRoomTypesValue, Icon = "🏘️", IsSelected = true },
        new() { Value = "Studio", Icon = "✨" },
        new() { Value = "Phòng khép kín", Icon = "🚪" },
        new() { Value = "Gác xép", Icon = "🪜" },
        new() { Value = "Chung cư mini", Icon = "🏢" }
    ];

    public static IReadOnlyList<ActiveFilterChipModel> BuildActiveFilterChips(
        decimal? parsedMinRent,
        decimal? parsedMaxRent,
        double minArea,
        double maxArea,
        double defaultMinArea,
        double defaultMaxArea,
        string selectedRoomType,
        string allRoomTypesValue,
        double maxDistanceMeters,
        int defaultMaxDistanceMeters)
    {
        ActiveFilterChipModel?[] candidates =
        [
            parsedMinRent is { } minVal
                ? new ActiveFilterChipModel { Key = "minRent", Label = $"Giá từ {string.Format(ViCulture, "{0:N0} đ", minVal)}" }
                : null,
            parsedMaxRent is { } maxVal
                ? new ActiveFilterChipModel { Key = "maxRent", Label = $"Giá ≤ {string.Format(ViCulture, "{0:N0} đ", maxVal)}" }
                : null,
            minArea > defaultMinArea || maxArea < defaultMaxArea
                ? new ActiveFilterChipModel { Key = "area", Label = $"Diện tích {minArea:0.#}–{maxArea:0.#} m²" }
                : null,
            !string.Equals(selectedRoomType, allRoomTypesValue, StringComparison.OrdinalIgnoreCase)
                ? new ActiveFilterChipModel { Key = "roomType", Label = $"Loại: {selectedRoomType}" }
                : null,
            maxDistanceMeters < defaultMaxDistanceMeters
                ? new ActiveFilterChipModel { Key = "distance", Label = $"Cách ICTU ≤ {maxDistanceMeters:0}m" }
                : null
        ];

        return candidates.Where(c => c is not null).Select(c => c!).ToList();
    }

    public static IReadOnlyList<FilteredRoomCardModel> MapFilteredRooms(
        IEnumerable<ListingCardDto> items,
        bool onlyVerified) =>
        items
            .Where(item => !onlyVerified || item.IsVerified)
            .Select((item, i) => new FilteredRoomCardModel
            {
                Id = item.Id,
                Title = item.Title,
                Rent = item.Rent,
                Area = item.Area,
                RoomType = item.RoomType,
                DistanceMeters = (int)Math.Round(item.DistanceMeters),
                Address = item.Address,
                IsVerified = item.IsVerified,
                SecurityScore = 4.8,
                ImageUrl = RoomPhotoFallbackProvider.ResolveRoomPhotoUrl(item.Id, item.ThumbnailUrl, 700, 460),
                PhotoBadgeText = RoomPhotoFallbackProvider.ResolvePhotoBadge(item.Id),
                FallbackColorHex = CardAccentColors[i % CardAccentColors.Length]
            })
            .ToList();

    public static decimal? ParseOptionalDecimal(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var digits = new string(input.Where(char.IsDigit).ToArray());
        return decimal.TryParse(digits, out var val) && val > 0 ? val : null;
    }
}
