using System;
using System.Globalization;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.Utilities;

public sealed record RoomScoreBreakdown(
    double CostScore,
    double DistanceScore,
    double SpaceScore,
    double OverallScore);

public sealed record RoomComparisonAiVerdict(
    RoomScoreBreakdown ScoreA,
    RoomScoreBreakdown ScoreB,
    string WinnerTitle,
    double WinnerOverallScore,
    string OverallSuggestion,
    string CostBullet,
    string DistanceBullet,
    string SpaceBullet,
    string SourceNote,
    bool IsFromLiveApi);

/// <summary>
/// Bộ tính điểm 3 trục (/10) và sinh nhận xét so sánh A vs B thuần C# (US14 / T14.2 - SRP).
/// </summary>
public static class RoomComparisonScoreHelper
{
    private static readonly CultureInfo ViCulture = CultureInfo.GetCultureInfo("vi-VN");

    public static RoomScoreBreakdown ComputeScores(RoomComparisonItemModel room)
    {
        ArgumentNullException.ThrowIfNull(room);

        var cost = Math.Round(Math.Clamp(10.5 - ((double)room.Rent / 1_000_000.0) * 1.8, 5.0, 9.8), 1);
        var distance = Math.Round(Math.Clamp(10.2 - (room.DistanceMeters / 1000.0) * 4.5, 5.0, 9.9), 1);
        var space = Math.Round(Math.Clamp(4.5 + room.Area * 0.14 + (room.Has360 ? 1.0 : 0.0) + (room.IsVerified ? 0.6 : 0.0), 5.0, 9.8), 1);
        var overall = Math.Round((cost + distance + space) / 3.0, 1);

        return new RoomScoreBreakdown(cost, distance, space, overall);
    }

    public static RoomComparisonAiVerdict BuildDeterministicVerdict(
        RoomComparisonItemModel roomA,
        RoomComparisonItemModel roomB,
        bool isFromLiveApi = false)
    {
        ArgumentNullException.ThrowIfNull(roomA);
        ArgumentNullException.ThrowIfNull(roomB);

        var scoreA = ComputeScores(roomA);
        var scoreB = ComputeScores(roomB);

        var winner = scoreA.OverallScore >= scoreB.OverallScore ? roomA : roomB;
        var winnerOverall = Math.Max(scoreA.OverallScore, scoreB.OverallScore);

        var cheaper = roomA.Rent <= roomB.Rent ? roomA : roomB;
        var priceDiff = Math.Abs(roomA.Rent - roomB.Rent);
        var closer = roomA.DistanceMeters <= roomB.DistanceMeters ? roomA : roomB;
        var distDiff = Math.Abs(roomA.DistanceMeters - roomB.DistanceMeters);
        var bigger = roomA.Area >= roomB.Area ? roomA : roomB;

        var suggestion = $"Gợi ý tổng thể: {winner.Title} đạt điểm cân bằng cao hơn ({winnerOverall:0.0}/10).";
        var costBullet = priceDiff > 0
            ? $"Chi phí: {cheaper.ShortTitle} tiết kiệm hơn {string.Format(ViCulture, "{0:N0}đ/tháng", priceDiff)}."
            : $"Chi phí: Cả hai phòng có cùng mức giá {cheaper.FormattedRent}/tháng.";
        var distanceBullet = distDiff >= 1
            ? $"Di chuyển: {closer.ShortTitle} gần trường hơn {distDiff:0}m."
            : $"Di chuyển: Khoảng cách tới trường tương đương ({closer.FormattedDistance}).";
        var spaceBullet = $"Không gian: {bigger.ShortTitle} rộng {bigger.FormattedArea}{(bigger.Has360 ? " (hỗ trợ xem ảnh 360°)" : string.Empty)}.";
        var sourceNote = isFromLiveApi
            ? "Phân tích từ API so sánh AI (T14.1)"
            : "[AI Deterministic] Đánh giá 3 trục theo giá thuê, khoảng cách tới trường và tiện nghi thực tế";

        return new RoomComparisonAiVerdict(
            scoreA,
            scoreB,
            winner.Title,
            winnerOverall,
            suggestion,
            costBullet,
            distanceBullet,
            spaceBullet,
            sourceNote,
            isFromLiveApi);
    }
}
