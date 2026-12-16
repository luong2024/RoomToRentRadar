using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Services.Compare;

/// <summary>
/// US14 / T14.1 — chấm điểm tuyệt đối thang /10 (không phụ thuộc phòng còn lại, nên cùng một phòng luôn cùng điểm).
/// </summary>
public static class RoomComparisonScorer
{
    /// <summary>Chênh dưới mức này coi như ngang nhau.</summary>
    public const double TieThreshold = 0.3;

    /// <summary>1.000.000 đ = 10 điểm; mỗi 300.000 đ đắt hơn trừ 1 điểm; tối thiểu 1.</summary>
    public static double CostScore(decimal rent) =>
        Clamp(10 - ((double)(rent - 1_000_000m) / 300_000));

    /// <summary>≤ 300 m tới ICTU = 10 điểm; mỗi 300 m xa hơn trừ 1 điểm; tối thiểu 1.</summary>
    public static double DistanceScore(double distanceMeters) =>
        Clamp(10 - ((distanceMeters - 300) / 300));

    /// <summary>Diện tích tối đa 6 điểm (đủ 30 m²) + tiện ích 0,8 điểm/mục, tối đa 4 điểm.</summary>
    public static double SpaceScore(double area, int amenitiesCount) =>
        Clamp((Math.Min(Math.Max(area, 0) / 30, 1) * 6) + Math.Min(amenitiesCount * 0.8, 4));

    public static double Overall(double cost, double distance, double space) =>
        Math.Round((cost + distance + space) / 3, 1);

    public static string WinnerOf(double scoreA, double scoreB) =>
        Math.Abs(scoreA - scoreB) < TieThreshold
            ? CompareWinner.Tie
            : scoreA > scoreB ? CompareWinner.A : CompareWinner.B;

    private static double Clamp(double value) => Math.Round(Math.Clamp(value, 1, 10), 1);
}
