using System;
using System.Collections.Generic;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Models.Contracts;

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

    public string PinBadgeText => $"📍 {PriceShortLabel}";

    public string FormattedRent => string.Format(ViCulture, "{0:N0} đ/tháng", Rent);

    public string FormattedSpecs => $"📐 {Area:0.#} m² • {RoomType} • 🛵 Cách ICTU {DistanceMeters:0}m";

    public string FormattedCoordinates => $"📍 {Latitude:0.0000}, {Longitude:0.0000}";

    public string VerifiedBadgeText => IsVerified ? "✓ Đã xác minh" : "Chờ xác minh";

    public string ResolvedImageUrl =>
        !string.IsNullOrWhiteSpace(ThumbnailUrl)
        && !ThumbnailUrl.Contains("cdn.example", StringComparison.OrdinalIgnoreCase)
            ? ThumbnailUrl
            : Id.ToLowerInvariant() switch
            {
                "room-map-001" => "https://images.unsplash.com/photo-1522708323590-d24dbb6b0267?auto=format&fit=crop&w=700&q=80",
                "room-map-002" => "https://images.unsplash.com/photo-1502672260266-1c1ef2d93688?auto=format&fit=crop&w=700&q=80",
                "room-map-003" => "https://images.unsplash.com/photo-1598928506311-c55ded91a20c?auto=format&fit=crop&w=700&q=80",
                "room-map-004" => "https://images.unsplash.com/photo-1560448204-e02f11c3d0e2?auto=format&fit=crop&w=700&q=80",
                "room-map-005" => "https://images.unsplash.com/photo-1505693416388-ac5ce068fe85?auto=format&fit=crop&w=700&q=80",
                "room-map-006" => "https://images.unsplash.com/photo-1616594039964-ae9021a400a0?auto=format&fit=crop&w=700&q=80",
                "room-map-007" => "https://images.unsplash.com/photo-1595526114035-0d45ed16cfbf?auto=format&fit=crop&w=700&q=80",
                "room-map-008" => "https://images.unsplash.com/photo-1555854877-bab0e564b8d5?auto=format&fit=crop&w=700&q=80",
                _ => "https://images.unsplash.com/photo-1522708323590-d24dbb6b0267?auto=format&fit=crop&w=700&q=80"
            };

    public string PinBackgroundHex => IsSelected ? "#512BD4" : "#FFFFFF";

    public string PinTextColorHex => IsSelected ? "#FFFFFF" : "#0F172A";

    public string PinStrokeHex => IsSelected ? "#F59E0B" : "#CBD5E1";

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

    public string DisplaySummary => MatchedRoomCount > 0 ? $"📌 {Name} ({MatchedRoomCount})" : $"📌 {Name}";

    public string ChipBackgroundHex => IsActive ? "#512BD4" : "#F1F5F9";

    public string ChipTextColorHex => IsActive ? "#FFFFFF" : "#0F172A";

    public string ChipStrokeHex => IsActive ? "#512BD4" : "#CBD5E1";
}
