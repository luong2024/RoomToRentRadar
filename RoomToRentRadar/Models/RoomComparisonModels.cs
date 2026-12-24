using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Utilities;

namespace RoomToRentRadar.Models;

/// <summary>
/// Model phòng trọ dùng trong màn hình so sánh tối đa 3 phòng (US10 / T10.1).
/// Pure C# để chạy trực tiếp trong RoomToRentRadarUnitTests (net10.0).
/// </summary>
public class RoomComparisonItemModel : ObservableObject
{
    private static readonly CultureInfo ViCulture = CultureInfo.GetCultureInfo("vi-VN");

    private bool _isInComparison;
    private bool _isBestRent;
    private bool _isLargestArea;
    private bool _isClosestToIctu;
    private bool _isHighestSecurity;

    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string ShortTitle { get; set; } = string.Empty;
    public decimal Rent { get; set; }
    public decimal Deposit { get; set; }
    public double Area { get; set; }
    public double DistanceMeters { get; set; }
    public string RoomType { get; set; } = "Phòng trọ";
    public string Address { get; set; } = string.Empty;
    public string ThumbnailUrl { get; set; } = string.Empty;
    public bool IsVerified { get; set; } = true;
    public bool Has360 { get; set; }
    public double SecurityScore { get; set; } = 4.6;
    public string AmenitiesSummary { get; set; } = "Wifi, Nóng lạnh, WC khép kín";
    public string QuietHours { get; set; } = "23:00 - 05:30";

    public decimal PricePerSqm => Area > 0 ? Rent / (decimal)Area : 0m;

    public bool IsInComparison
    {
        get => _isInComparison;
        set
        {
            if (SetProperty(ref _isInComparison, value))
            {
                OnPropertyChanged(nameof(PickerActionText));
                OnPropertyChanged(nameof(PickerButtonBgHex));
            }
        }
    }

    public bool IsBestRent
    {
        get => _isBestRent;
        set => SetProperty(ref _isBestRent, value);
    }

    public bool IsLargestArea
    {
        get => _isLargestArea;
        set => SetProperty(ref _isLargestArea, value);
    }

    public bool IsClosestToIctu
    {
        get => _isClosestToIctu;
        set => SetProperty(ref _isClosestToIctu, value);
    }

    public bool IsHighestSecurity
    {
        get => _isHighestSecurity;
        set => SetProperty(ref _isHighestSecurity, value);
    }

    public string PickerActionText => IsInComparison ? "Đã chọn" : "+ Thêm";

    public string PickerButtonBgHex => IsInComparison ? "#047857" : "#0F172A";

    public string FormattedRent => string.Format(ViCulture, "{0:N0} đ", Rent);

    public string FormattedDeposit => string.Format(ViCulture, "{0:N0} đ", Deposit);

    public string FormattedArea => $"{Area:0.#} m²";

    public string FormattedPricePerSqm => string.Format(ViCulture, "{0:N0} đ/m²", Math.Round(PricePerSqm));

    public string FormattedDistance => DistanceMeters < 1000
        ? $"{DistanceMeters:0} m"
        : $"{DistanceMeters / 1000.0:0.1} km";

    public string FormattedSecurity => $"{SecurityScore:0.0}/5.0";

    public string VerifiedText => IsVerified ? "Đã xác minh" : "Chưa xác minh";

    public string ResolvedImageUrl => RoomPhotoFallbackProvider.ResolveRoomPhotoUrl(Id, ThumbnailUrl, 600, 400);

    public static RoomComparisonItemModel FromListingItem(RoomListingItemModel item, int index = 0)
    {
        var security = Math.Round(4.4 + ((index % 5) * 0.12), 1);
        var amenities = item.RoomType switch
        {
            var rt when rt.Contains("Studio", StringComparison.OrdinalIgnoreCase) => "Wifi, Điều hòa, Nóng lạnh, Ban công, Vân tay",
            var rt when rt.Contains("Chung cư", StringComparison.OrdinalIgnoreCase) => "Wifi, Thang máy, Điều hòa, Bếp từ, Bảo vệ",
            var rt when rt.Contains("Gác", StringComparison.OrdinalIgnoreCase) => "Wifi, Nóng lạnh, Gác lửng, Chỗ để xe",
            _ => "Wifi, Nóng lạnh, WC khép kín, Để xe"
        };

        var shortTitle = item.Title.Length > 26
            ? $"{item.Title[..24].TrimEnd()}…"
            : item.Title;

        return new RoomComparisonItemModel
        {
            Id = item.Id,
            Title = item.Title,
            ShortTitle = shortTitle,
            Rent = item.Rent,
            Deposit = item.Rent,
            Area = item.Area,
            DistanceMeters = item.DistanceMeters,
            RoomType = item.RoomType,
            Address = item.Address,
            ThumbnailUrl = item.ThumbnailUrl,
            IsVerified = item.IsVerified,
            Has360 = index % 2 == 0,
            SecurityScore = Math.Min(5.0, security),
            AmenitiesSummary = amenities,
            QuietHours = index % 2 == 0 ? "23:00 - 05:30" : "Tự do 24/7"
        };
    }
}

/// <summary>
/// Một dòng thuộc tính đối chiếu cạnh nhau trong bảng ComparisonGrid (T10.1).
/// </summary>
public sealed class ComparisonAttributeRowModel
{
    public string AttributeKey { get; set; } = string.Empty;
    public string Icon { get; set; } = string.Empty;
    public string AttributeLabel { get; set; } = string.Empty;

    public string DisplayLabel => string.IsNullOrEmpty(Icon) ? AttributeLabel : $"{Icon} {AttributeLabel}";

    public string Value1 { get; set; } = "-";
    public string Value2 { get; set; } = "-";
    public string Value3 { get; set; } = "-";

    public bool HasSlot2 { get; set; }
    public bool HasSlot3 { get; set; }

    public string Slot1BgHex { get; set; } = "#F8FAFC";
    public string Slot2BgHex { get; set; } = "#F8FAFC";
    public string Slot3BgHex { get; set; } = "#F8FAFC";

    public string Slot1TextHex { get; set; } = "#0F172A";
    public string Slot2TextHex { get; set; } = "#0F172A";
    public string Slot3TextHex { get; set; } = "#0F172A";
}

/// <summary>
/// LINQ builder tính điểm nổi bật và ma trận 10 dòng so sánh (US10 / T10.1 - SRP).
/// </summary>
public static class RoomComparisonMatrixBuilder
{
    private const string NormalBgHex = "#F8FAFC";
    private const string NormalTextHex = "#0F172A";
    private const string WinnerBgHex = "#DCFCE7";
    private const string WinnerTextHex = "#15803D";

    public static IReadOnlyList<ComparisonAttributeRowModel> ApplyHighlightsAndBuildRows(
        IReadOnlyList<RoomComparisonItemModel> comparedRooms,
        out string bestValueSummary)
    {
        if (comparedRooms.Count == 0)
        {
            bestValueSummary = string.Empty;
            return [];
        }

        var evaluate = comparedRooms.Count >= 2;
        var minRent = evaluate ? comparedRooms.Min(r => r.Rent) : -1m;
        var maxArea = evaluate ? comparedRooms.Max(r => r.Area) : -1d;
        var minDistance = evaluate ? comparedRooms.Min(r => r.DistanceMeters) : -1d;
        var maxSecurity = evaluate ? comparedRooms.Max(r => r.SecurityScore) : -1d;
        var minUnitPrice = evaluate ? comparedRooms.Min(r => r.PricePerSqm) : -1m;

        foreach (var room in comparedRooms)
        {
            room.IsBestRent = evaluate && room.Rent == minRent;
            room.IsLargestArea = evaluate && Math.Abs(room.Area - maxArea) < 0.01;
            room.IsClosestToIctu = evaluate && Math.Abs(room.DistanceMeters - minDistance) < 0.01;
            room.IsHighestSecurity = evaluate && Math.Abs(room.SecurityScore - maxSecurity) < 0.01;
        }

        var r1 = comparedRooms[0];
        var r2 = comparedRooms.Count >= 2 ? comparedRooms[1] : null;
        var r3 = comparedRooms.Count >= 3 ? comparedRooms[2] : null;
        var hasSlot2 = r2 is not null;
        var hasSlot3 = r3 is not null;

        ComparisonAttributeRowModel Row(string key, string icon, string label, string? v1, bool w1, string? v2, bool w2, string? v3, bool w3) => new()
        {
            AttributeKey = key,
            Icon = icon,
            AttributeLabel = label,
            Value1 = v1 ?? "-",
            Value2 = v2 ?? "-",
            Value3 = v3 ?? "-",
            HasSlot2 = hasSlot2,
            HasSlot3 = hasSlot3,
            Slot1BgHex = w1 ? WinnerBgHex : NormalBgHex,
            Slot2BgHex = w2 ? WinnerBgHex : NormalBgHex,
            Slot3BgHex = w3 ? WinnerBgHex : NormalBgHex,
            Slot1TextHex = w1 ? WinnerTextHex : NormalTextHex,
            Slot2TextHex = w2 ? WinnerTextHex : NormalTextHex,
            Slot3TextHex = w3 ? WinnerTextHex : NormalTextHex
        };

        var rows = new List<ComparisonAttributeRowModel>
        {
            Row("rent", string.Empty, "Giá thuê/tháng", r1.FormattedRent, r1.IsBestRent, r2?.FormattedRent, r2?.IsBestRent ?? false, r3?.FormattedRent, r3?.IsBestRent ?? false),
            Row("deposit", string.Empty, "Tiền cọc", r1.FormattedDeposit, false, r2?.FormattedDeposit, false, r3?.FormattedDeposit, false),
            Row("area", string.Empty, "Diện tích", r1.FormattedArea, r1.IsLargestArea, r2?.FormattedArea, r2?.IsLargestArea ?? false, r3?.FormattedArea, r3?.IsLargestArea ?? false),
            Row("unitPrice", string.Empty, "Đơn giá / m²", r1.FormattedPricePerSqm, evaluate && r1.PricePerSqm == minUnitPrice, r2?.FormattedPricePerSqm, r2 is not null && evaluate && r2.PricePerSqm == minUnitPrice, r3?.FormattedPricePerSqm, r3 is not null && evaluate && r3.PricePerSqm == minUnitPrice),
            Row("distance", string.Empty, "Cách trường", r1.FormattedDistance, r1.IsClosestToIctu, r2?.FormattedDistance, r2?.IsClosestToIctu ?? false, r3?.FormattedDistance, r3?.IsClosestToIctu ?? false),
            Row("roomType", string.Empty, "Loại phòng", r1.RoomType, false, r2?.RoomType, false, r3?.RoomType, false),
            Row("security", string.Empty, "Điểm an ninh", r1.FormattedSecurity, r1.IsHighestSecurity, r2?.FormattedSecurity, r2?.IsHighestSecurity ?? false, r3?.FormattedSecurity, r3?.IsHighestSecurity ?? false),
            Row("amenities", string.Empty, "Tiện ích chính", r1.AmenitiesSummary, false, r2?.AmenitiesSummary, false, r3?.AmenitiesSummary, false),
            Row("quietHours", string.Empty, "Giờ giấc", r1.QuietHours, false, r2?.QuietHours, false, r3?.QuietHours, false),
            Row("verified", string.Empty, "Kiểm duyệt", r1.VerifiedText, false, r2?.VerifiedText, false, r3?.VerifiedText, false)
        };

        if (evaluate)
        {
            var cheapest = comparedRooms.OrderBy(r => r.Rent).First();
            var closest = comparedRooms.OrderBy(r => r.DistanceMeters).First();
            bestValueSummary = $"Rẻ nhất: {cheapest.ShortTitle} ({cheapest.FormattedRent}) • Gần trường nhất: {closest.ShortTitle} ({closest.FormattedDistance})";
        }
        else
        {
            bestValueSummary = string.Empty;
        }

        return rows;
    }
}
