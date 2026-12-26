using System;
using System.Collections.Generic;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Models.Contracts;
using RoomToRentRadar.Utilities;

namespace RoomToRentRadar.PageModels;

/// <summary>
/// Model ghim phòng trọ hiển thị trên bản đồ &amp; thẻ xem trước (US05 / T05.3).
/// Pure C# để chạy trực tiếp trong RoomToRentRadarUnitTests (net10.0).
/// </summary>
public class MapPinItemModel : ObservableObject
{
    private static readonly CultureInfo ViCulture = CultureInfo.GetCultureInfo("vi-VN");
    private bool _isSelected;

    public string Id { get; set; } = string.Empty;
    public string CampusId { get; set; } = "ictu-main";
    public string Title { get; set; } = string.Empty;
    public decimal Rent { get; set; }
    public double Area { get; set; }
    public double DistanceMeters { get; set; }
    public string RoomType { get; set; } = "Phòng trọ";
    public string Address { get; set; } = string.Empty;
    public string ThumbnailUrl { get; set; } = string.Empty;
    public bool IsVerified { get; set; } = true;
    public double Latitude { get; set; }
    public double Longitude { get; set; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
            {
                OnPropertyChanged(nameof(PinBackgroundHex));
                OnPropertyChanged(nameof(PinTextColorHex));
                OnPropertyChanged(nameof(PinStrokeHex));
            }
        }
    }

    public string PriceShortLabel => string.Format(ViCulture, "{0:0.#} tr", Rent / 1_000_000m);

    public string PinBadgeText => PriceShortLabel;

    public string FormattedRent => string.Format(ViCulture, "{0:N0} đ/tháng", Rent);

    public string FormattedSpecs => $"{Area:0.#} m² • {RoomType} • {DistanceMeters:0} m tới trường";

    public string FormattedCoordinates => $"{Latitude:0.0000}, {Longitude:0.0000}";

    public string VerifiedBadgeText => IsVerified ? "Đã xác minh" : "Chờ xác minh";

    public string VerifiedBadgeBgHex => IsVerified ? "#047857" : "#D97706";

    public string ResolvedImageUrl => RoomPhotoFallbackProvider.ResolveRoomPhotoUrl(Id, ThumbnailUrl, 700, 460);

    public string PinBackgroundHex => IsSelected ? "#0F172A" : "#FFFFFF";

    public string PinTextColorHex => IsSelected ? "#FFFFFF" : "#0F172A";

    public string PinStrokeHex => IsSelected ? "#1D4ED8" : "#CBD5E1";

    public static MapPinItemModel FromDto(SpatialSearchPinDto dto) => new()
    {
        Id = dto.Id,
        CampusId = dto.CampusId,
        Title = dto.Title,
        Rent = dto.Rent,
        Area = dto.Area,
        DistanceMeters = dto.DistanceMeters,
        RoomType = dto.RoomType,
        Address = dto.Address,
        ThumbnailUrl = dto.ThumbnailUrl,
        IsVerified = dto.IsVerified,
        Latitude = dto.Latitude,
        Longitude = dto.Longitude
    };
}

/// <summary>
/// Khu vực tìm kiếm đã lưu trên bản đồ (US05 / T05.3).
/// </summary>
public class SavedSearchAreaModel : ObservableObject
{
    private int _matchedRoomCount;
    private bool _isActive;

    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public IReadOnlyList<double[]> PolygonGeoJson { get; set; } = [];
    public DateTimeOffset SavedAt { get; set; } = DateTimeOffset.UtcNow;

    public int MatchedRoomCount
    {
        get => _matchedRoomCount;
        set
        {
            if (SetProperty(ref _matchedRoomCount, value))
            {
                OnPropertyChanged(nameof(DisplaySummary));
            }
        }
    }

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (SetProperty(ref _isActive, value))
            {
                OnPropertyChanged(nameof(ChipBackgroundHex));
                OnPropertyChanged(nameof(ChipTextColorHex));
                OnPropertyChanged(nameof(ChipStrokeHex));
            }
        }
    }

    public string DisplaySummary => MatchedRoomCount > 0 ? $"{Name} ({MatchedRoomCount})" : Name;

    public string ChipBackgroundHex => IsActive ? "#0F172A" : "#FFFFFF";

    public string ChipTextColorHex => IsActive ? "#FFFFFF" : "#334155";

    public string ChipStrokeHex => IsActive ? "#0F172A" : "#CBD5E1";
}
