using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Models.Contracts;

namespace RoomToRentRadar.Models;

/// <summary>
/// Item Model bind trực tiếp lên RoomListPage và FavouritesPage (Compiled Bindings).
/// </summary>
public sealed class RoomListingItemModel : ObservableObject
{
    private static readonly CultureInfo ViCulture = CultureInfo.GetCultureInfo("vi-VN");
    private bool _isFavourite;

    public required string Id { get; init; }
    public string CampusId { get; init; } = "ictu-main";
    public required string Title { get; init; }
    public decimal Rent { get; init; }
    public double Area { get; init; }
    public double DistanceMeters { get; init; }
    public string RoomType { get; init; } = "Phòng trọ";
    public string Address { get; init; } = string.Empty;
    public string ThumbnailUrl { get; init; } = string.Empty;
    public string Status { get; init; } = "Available";
    public bool IsVerified { get; init; }
    public bool Has360 { get; init; }

    public bool IsFavourite
    {
        get => _isFavourite;
        set
        {
            if (SetProperty(ref _isFavourite, value))
            {
                OnPropertyChanged(nameof(HeartIconText));
                OnPropertyChanged(nameof(HeartColorHex));
            }
        }
    }

    public string HeartIconText => IsFavourite ? "♥" : "♡";
    public string HeartColorHex => IsFavourite ? "#EF4444" : "#FFFFFF";
    public string FavHeartAutomationId => $"FavHeartButton_{Id}";

    // Thuộc tính định dạng sẵn cho UI Mobile & fallback ảnh (US01 AC2)
    public bool HasThumbnail => !string.IsNullOrWhiteSpace(ThumbnailUrl) && ThumbnailUrl != "placeholder_room.png";
    public string EffectiveThumbnail => string.IsNullOrWhiteSpace(ThumbnailUrl)
        ? "placeholder_room.png"
        : ThumbnailUrl;

    public string FormattedRentAmount => string.Format(ViCulture, "{0:N0}đ", Rent);

    public string FormattedShortDistance => DistanceMeters < 1000
        ? $"{DistanceMeters:0} m"
        : $"{DistanceMeters / 1000.0:0.1} km";

    public string FormattedRent => string.Format(ViCulture, "{0:N0} đ/tháng", Rent);
    public string FormattedArea => $"{Area:0.#} m²";
    public string FormattedDistance => DistanceMeters < 1000
        ? $"Cách trường {DistanceMeters:0} m"
        : $"Cách trường {DistanceMeters / 1000.0:0.1} km";

    public string CardAutomationId => $"RoomCard_{Id}";
    public string VerifiedBadgeAutomationId => $"VerifiedBadge_{Id}";

    public static RoomListingItemModel FromDto(ListingCardDto dto) => new()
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
        Status = dto.Status,
        Has360 = dto.Has360,
        IsVerified = dto.IsVerified
    };

    public static RoomListingItemModel FromFavouriteDto(FavouriteItemDto dto) => new()
    {
        Id = dto.ListingId,
        CampusId = dto.CampusId,
        Title = dto.Title,
        Rent = dto.Rent,
        Area = dto.Area,
        DistanceMeters = dto.DistanceMeters,
        RoomType = dto.RoomType,
        Address = dto.Address,
        ThumbnailUrl = dto.ThumbnailUrl,
        Status = dto.Status,
        Has360 = dto.Has360,
        IsVerified = dto.IsVerified,
        IsFavourite = true
    };
}
