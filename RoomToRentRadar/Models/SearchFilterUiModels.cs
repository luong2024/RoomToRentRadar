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
    public string DisplayText => $"{Label}  ×";
}

public class RoomTypeOptionModel : ObservableObject
{
    private bool _isSelected;

    public string Value { get; set; } = string.Empty;
    public string Icon { get; set; } = string.Empty;
    public string DisplayName => string.IsNullOrEmpty(Icon) ? Value : $"{Icon} {Value}";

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

    public string ChipBackgroundHex => IsSelected ? "#0F172A" : "#F8FAFC";
    public string ChipTextColorHex => IsSelected ? "#FFFFFF" : "#334155";
}

public class FilteredRoomCardModel : ObservableObject
{
    private bool _isSaved;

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
    public string PhotoBadgeText { get; set; } = "5 ảnh • 360°";
    public string FallbackColorHex { get; set; } = "#0F172A";

    public bool IsSaved
    {
        get => _isSaved;
        set
        {
            if (SetProperty(ref _isSaved, value))
            {
                OnPropertyChanged(nameof(SavedButtonBgHex));
                OnPropertyChanged(nameof(SavedButtonTextHex));
                OnPropertyChanged(nameof(SavedActionLabel));
            }
        }
    }

    public string SavedButtonBgHex => IsSaved ? "#0F172A" : "#F2FFFFFF";
    public string SavedButtonTextHex => IsSaved ? "#FFFFFF" : "#0F172A";
    public string SavedActionLabel => IsSaved ? "Đã lưu" : "Lưu";

    public string FormattedRent => string.Format(CultureInfo.GetCultureInfo("vi-VN"), "{0:N0} đ/tháng", Rent);
    public string FormattedAreaBadge => $"{Area:0.#} m²";
    public string FormattedDistanceBadge => $"{DistanceMeters} m tới trường";
    public string FormattedSpecs => $"{Area:0.#} m²  •  Cách trường {DistanceMeters} m";
    public string FormattedSecurity => $"{SecurityScore:0.0}";
    public string CommuteEstimateText => DistanceMeters <= 500 ? "Đi bộ ~5 phút tới trường" : "Đi xe ~3 phút tới trường";
    public string PrimaryAmenityTag => RoomType.Contains("Studio", StringComparison.OrdinalIgnoreCase)
        ? "Điều hòa • Vân tay"
        : "Wifi • Khép kín";
    public string ExtraAmenityCountBadge => "+3";
}

/// <summary>
/// LINQ helper tạo chip bộ lọc đang bật &amp; ánh xạ danh sách kết quả tìm kiếm (US04 / T04.2).
/// </summary>
public static class SearchFilterLinqHelper
{
    private static readonly CultureInfo ViCulture = CultureInfo.GetCultureInfo("vi-VN");
    private static readonly string[] CardAccentColors = ["#0F172A", "#1E3A8A", "#1E293B", "#1D4ED8", "#334155"];

    public static IReadOnlyList<RoomTypeOptionModel> CreateRoomTypeOptions(string allRoomTypesValue) =>
    [
        new() { Value = allRoomTypesValue, Icon = string.Empty, IsSelected = true },
        new() { Value = "Studio", Icon = string.Empty },
        new() { Value = "Phòng khép kín", Icon = string.Empty },
        new() { Value = "Gác xép", Icon = string.Empty },
        new() { Value = "Chung cư mini", Icon = string.Empty },
        new() { Value = "Chung chủ", Icon = string.Empty }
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
                ? new ActiveFilterChipModel { Key = "distance", Label = $"Cách trường ≤ {maxDistanceMeters:0}m" }
                : null
        ];

        return candidates.Where(c => c is not null).Select(c => c!).ToList();
    }

    public static IReadOnlyList<FilteredRoomCardModel> MapFilteredRooms(
        IEnumerable<ListingCardDto> items,
        bool onlyVerified,
        string? searchText = null,
        bool onlySaved = false,
        IReadOnlySet<string>? savedRoomIds = null)
    {
        var query = searchText?.Trim();
        return items
            .Where(item => !onlyVerified || item.IsVerified)
            .Where(item => string.IsNullOrEmpty(query)
                || item.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.Address.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.RoomType.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Where(item => !onlySaved || (savedRoomIds is not null && savedRoomIds.Contains(item.Id)))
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
                FallbackColorHex = CardAccentColors[i % CardAccentColors.Length],
                IsSaved = savedRoomIds is not null && savedRoomIds.Contains(item.Id)
            })
            .ToList();
    }

    public static decimal? ParseOptionalDecimal(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var digits = new string(input.Where(char.IsDigit).ToArray());
        return decimal.TryParse(digits, out var val) && val > 0 ? val : null;
    }
}
