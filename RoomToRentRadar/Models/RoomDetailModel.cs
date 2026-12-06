using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RoomToRentRadar.Models;

public record RoomDetailReview(
    string AuthorName,
    string AuthorRole,
    double Rating,
    bool IsPositive,
    string Comment,
    string CreatedAt,
    string ReviewPhotoUrl = "")
{
    public string BadgeIcon => IsPositive ? "🌟" : "⚠️";
    public bool HasPhoto => !string.IsNullOrWhiteSpace(ReviewPhotoUrl);
}

public record AttractionHighlightItem(
    string Icon,
    string Text);

public record StarBreakdownItem(
    int Stars,
    int Count,
    double Ratio)
{
    public string StarLabel => $"{Stars} ★";
    public string CountLabel => $"{Count} lượt";
    public double BarWidthRequest => Math.Max(14, Ratio * 160);
}

public record RoomDetailItem(
    string Id,
    string Title,
    string RoomType,
    string Address,
    double Latitude,
    double Longitude,
    decimal MonthlyPrice,
    decimal DepositAmount,
    string UtilitySummary,
    double AreaM2,
    bool IsAvailable,
    string AvailabilityWindow,
    string LeaseTermSummary,
    string LockType,
    int ViewCount,
    double StarRating,
    int TotalReviewCount,
    string HotlinePhone,
    string Tour360PhotoUrl,
    string Tour360VideoUrl,
    List<AttractionHighlightItem> AttractionHighlights,
    List<string> GalleryImages,
    List<string> HighlightedAmenities,
    List<string> ImportantNotes,
    List<RoomDetailReview> Reviews)
{
    public string OccupancyStatusText => IsAvailable ? "Chưa có người thuê" : "Đã có người thuê";

    public string DirectionsUrl =>
        $"https://www.google.com/maps/dir/?api=1&destination={Latitude.ToString("0.######", CultureInfo.InvariantCulture)},{Longitude.ToString("0.######", CultureInfo.InvariantCulture)}&travelmode=driving";

    public string ExportSummaryText =>
        $"[{RoomType}] {Title}\n" +
        $"Địa chỉ: {Address}\n" +
        $"Giá thuê: {MonthlyPrice:N0} đ/tháng | Cọc: {DepositAmount:N0} đ | Diện tích: {AreaM2:0.#} m²\n" +
        $"Trạng thái: {OccupancyStatusText} | {AvailabilityWindow} ({LeaseTermSummary})\n" +
        $"Khóa cửa: {LockType} | Hotline: {HotlinePhone} | Đánh giá: {StarRating:0.0}★ ({TotalReviewCount} lượt)";

    public List<StarBreakdownItem> StarBreakdown
    {
        get
        {
            var total = Math.Max(1, TotalReviewCount);
            var weights = new Dictionary<int, double>
            {
                [5] = StarRating >= 4.7 ? 0.68 : StarRating >= 4.4 ? 0.52 : 0.42,
                [4] = 0.22,
                [3] = StarRating < 4.5 ? 0.16 : 0.07,
                [2] = StarRating < 4.4 ? 0.07 : 0.02,
                [1] = StarRating < 4.3 ? 0.04 : 0.01
            };

            var rawCounts = new Dictionary<int, int>();
            int assigned = 0;
            foreach (var star in new[] { 5, 4, 3, 2, 1 })
            {
                var c = star == 1
                    ? Math.Max(0, TotalReviewCount - assigned)
                    : Math.Max(0, (int)Math.Round(TotalReviewCount * weights[star]));
                if (assigned + c > TotalReviewCount)
                    c = Math.Max(0, TotalReviewCount - assigned);
                rawCounts[star] = c;
                assigned += c;
            }

            return new[] { 5, 4, 3, 2, 1 }
                .Select(s => new StarBreakdownItem(s, rawCounts[s], (double)rawCounts[s] / total))
                .ToList();
        }
    }
}
