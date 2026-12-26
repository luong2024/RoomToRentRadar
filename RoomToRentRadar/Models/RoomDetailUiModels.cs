using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;

namespace RoomToRentRadar.Models;

public class AmenityChipItem
{
    public string Icon { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string DisplayText => string.IsNullOrEmpty(Icon) ? Name : $"{Icon}  {Name}";
}

public class RoomPhotoItem : ObservableObject
{
    private bool _isSelected;

    public string ImageUrl { get; set; } = string.Empty;
    public string Caption { get; set; } = string.Empty;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
            {
                OnPropertyChanged(nameof(BorderStrokeColorHex));
            }
        }
    }

    public string BorderStrokeColorHex => IsSelected ? "#0F172A" : "#CBD5E1";
}

public class SimilarRoomItemDto : ObservableObject
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public decimal Rent { get; set; }
    public double Area { get; set; }
    public string RoomType { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public int DistanceMeters { get; set; }
    public bool IsVerified { get; set; } = true;
    public string AccentColorHex { get; set; } = "#0F172A";
    public string ImageUrl { get; set; } = string.Empty;
    public string PhotoBadgeText { get; set; } = "6 ảnh • 360°";

    public string FormattedRent => string.Format(CultureInfo.GetCultureInfo("vi-VN"), "{0:N0} đ/tháng", Rent);
    public string FormattedSpecs => $"{Area:0.#} m² • {RoomType} • Cách trường {DistanceMeters}m";
}

public class HouseRulesDetailModel : ObservableObject
{
    public string QuietHours { get; set; } = string.Empty;
    public string GuestPolicy { get; set; } = string.Empty;
    public string CookingRules { get; set; } = string.Empty;
    public string ParkingRules { get; set; } = string.Empty;
}

/// <summary>
/// Hằng số &amp; định dạng hiển thị chung cho màn Chi tiết phòng (giảm coupling ViewModel vào MockService).
/// </summary>
public static class RoomDetailDisplayHelper
{
    public const string DefaultUnavailableMessage =
        "Phòng này hiện không còn trống. Dưới đây là một số phòng tương tự đang Available.";

    public static string MaskPhone(string? rawPhone)
    {
        if (string.IsNullOrWhiteSpace(rawPhone))
        {
            return "*** (Đăng nhập để xem)";
        }

        var digits = new string(rawPhone.Where(char.IsDigit).ToArray());
        if (digits.Length < 3)
        {
            return "*** (Đăng nhập để xem)";
        }

        return $"{digits[..3]}*** (Đăng nhập để xem)";
    }
}
