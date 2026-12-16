using System.Globalization;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadar.Services.Compare.Core;

/// <summary>
/// Shared pure-C# metric, safety-winner (BR-LST-08), utility-completeness (BR-CPR-04),
/// and compact-money formatting helpers used by both <see cref="ComparisonTableBuilder"/>
/// and <see cref="ComparisonInsightBuilder"/>.
/// </summary>
internal static class ComparisonMetricHelper
{
    public static bool IsUtilityIncomplete(CompareRoomDto room) =>
        room.ValueMetrics?.MonthlyCostBreakdown.IsUtilityPricingComplete == false;

    public static long? GetRentPerM2(CompareRoomDto room) =>
        room.ValueMetrics?.RentPerM2Vnd
        ?? RoomValueMetricsCalculator.CalculatePerSquareMeterVnd(room.MonthlyRentVnd, room.AreaM2);

    public static long? GetEstimatedMonthlyCostPerM2(CompareRoomDto room) =>
        room.ValueMetrics?.EstimatedMonthlyCostPerM2Vnd
        ?? RoomValueMetricsCalculator.CalculatePerSquareMeterVnd(room.EstimatedMonthlyTotalVnd, room.AreaM2);

    public static long? GetMoveInCost(CompareRoomDto room) =>
        room.ValueMetrics?.EstimatedMoveInCostVnd
        ?? RoomValueMetricsCalculator.CalculateEstimatedMoveInCostVnd(room.MonthlyRentVnd, room.DepositVnd);

    // BR-LST-08 + BR-CPR-02: only Available rooms with an Admin-verified positive SafetyScore
    // may win Best Value; unverified self-declared scores never beat verified rooms.
    public static HashSet<int> FindBestSafetyScoreIndices(
        IReadOnlyList<CompareRoomDto> rooms,
        IReadOnlyList<int> eligibleIndices)
    {
        var winners = new HashSet<int>();
        if (eligibleIndices.Count < 2)
        {
            return winners;
        }

        var first = rooms[eligibleIndices[0]];
        var allEqual = eligibleIndices.All(i =>
            rooms[i].IsSafetyVerified == first.IsSafetyVerified
            && rooms[i].SafetyScore == first.SafetyScore);

        if (allEqual)
        {
            return winners;
        }

        var verifiedCandidates = eligibleIndices
            .Where(i => rooms[i].IsSafetyVerified && rooms[i].SafetyScore > 0)
            .ToList();

        if (verifiedCandidates.Count == 0)
        {
            return winners;
        }

        var bestScore = verifiedCandidates.Max(i => rooms[i].SafetyScore);
        foreach (var index in verifiedCandidates)
        {
            if (rooms[index].SafetyScore == bestScore)
            {
                winners.Add(index);
            }
        }

        return winners;
    }

    /// <summary>
    /// Formats a VND amount compactly for deltas, per-m² metrics, and real-value insights
    /// (e.g. 125,432 -> "125k", 1,400,000 -> "1.4M" / "1,4 tr").
    /// </summary>
    public static string FormatRoundedShortMoney(long amountVnd, CultureInfo culture)
    {
        if (amountVnd >= 1_000 && amountVnd % 1_000 == 0)
        {
            return CultureFormatting.FormatCompactMoney(amountVnd, culture);
        }

        if (amountVnd >= 1_000)
        {
            var roundedThousands = (long)Math.Round(amountVnd / 1_000m, 0, MidpointRounding.AwayFromZero) * 1_000L;
            return CultureFormatting.FormatCompactMoney(roundedThousands, culture);
        }

        return CultureFormatting.FormatCurrency(amountVnd, culture);
    }
}
