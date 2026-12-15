using System.Globalization;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadar.Services.Compare.Core;

/// <summary>
/// Pure deterministic generator of factual real-value comparison insights grouped per available room
/// (US10 / T10.4, BR-CPR-02, BR-CPR-04, BR-LST-08, BR-SRCH-03).
/// </summary>
public static class ComparisonInsightBuilder
{
    private const int MaxDisplayedAmenities = 3;
    private const long MinPerM2HighlightDiffVnd = 1_000;
    private const long MinMoveInHighlightDiffVnd = 50_000;
    private const double MinDistanceHighlightDiffKm = 0.1;
    private const double MinAreaHighlightDiffM2 = 0.5;

    /// <summary>Student-impact priority order when surfacing differing amenities in concise insights.</summary>
    private static readonly Amenity[] AmenityPriority =
    [
        Amenity.WashingMachine,
        Amenity.AirConditioner,
        Amenity.PrivateBathroom,
        Amenity.Fridge,
        Amenity.Kitchen,
        Amenity.WaterHeater,
        Amenity.Elevator,
        Amenity.Balcony,
        Amenity.MotorbikeParking,
        Amenity.Wifi,
        Amenity.Bed,
        Amenity.Wardrobe,
        Amenity.Desk,
        Amenity.Window,
        Amenity.DryingArea
    ];

    private static readonly Dictionary<Amenity, int> AmenityRank = AmenityPriority
        .Select((amenity, index) => (amenity, index))
        .ToDictionary(pair => pair.amenity, pair => pair.index);

    public static ComparisonInsightsSummaryModel Build(
        IReadOnlyList<CompareRoomDto> rooms,
        string campusDisplayName,
        CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(rooms);

        var effectiveCulture = culture ?? AppResources.Culture ?? CultureInfo.CurrentCulture;
        var campusLabel = string.IsNullOrWhiteSpace(campusDisplayName) ? "ICTU" : campusDisplayName.Trim();

        // UC-13 A2: only Available rooms compete for factual advantages.
        var eligible = rooms.Where(r => r.Status == ListingStatus.Available).ToList();

        var hasIncompleteUtilities = eligible.Any(r => r.ValueMetrics?.MonthlyCostBreakdown.IsUtilityPricingComplete == false);
        var hasOtherFeesNote = eligible.Any(r => r.ValueMetrics?.MonthlyCostBreakdown.HasOtherFeesNote == true);
        string? cautionText = hasIncompleteUtilities
            ? AppResources.GetString("Compare_Insights_CautionIncomplete", effectiveCulture)
            : hasOtherFeesNote
                ? AppResources.GetString("Compare_Insights_CautionOtherFees", effectiveCulture)
                : null;

        if (eligible.Count < 2)
        {
            return new ComparisonInsightsSummaryModel([], cautionText);
        }

        var isPair = eligible.Count == 2;
        var allUtilitiesComplete = !hasIncompleteUtilities;

        // Precompute min/max ranges across available rooms
        var monthlyCosts = eligible.Select(r => allUtilitiesComplete ? r.EstimatedMonthlyTotalVnd : r.MonthlyRentVnd).ToArray();
        var minMonthly = monthlyCosts.Min();
        var maxMonthly = monthlyCosts.Max();

        var perM2Values = eligible
            .Select(r => allUtilitiesComplete
                ? GetEstimatedMonthlyCostPerM2(r)
                : GetRentPerM2(r))
            .ToArray();
        var validPerM2 = perM2Values.Where(v => v.HasValue).Select(v => v!.Value).ToArray();
        var hasPerM2Range = validPerM2.Length >= 2;
        var minPerM2 = hasPerM2Range ? validPerM2.Min() : 0L;
        var maxPerM2 = hasPerM2Range ? validPerM2.Max() : 0L;

        var moveInCosts = eligible.Select(GetMoveInCost).ToArray();
        var minMoveIn = moveInCosts.Min();
        var maxMoveIn = moveInCosts.Max();

        var distances = eligible
            .Select(r => Math.Round(r.DistanceKm, 1, MidpointRounding.AwayFromZero))
            .ToArray();
        var minDist = distances.Min();
        var maxDist = distances.Max();
        var distSpread = Math.Round(maxDist - minDist, 1, MidpointRounding.AwayFromZero);

        var areas = eligible
            .Select(r => Math.Round(r.AreaM2, 1, MidpointRounding.AwayFromZero))
            .ToArray();
        var minArea = areas.Min();
        var maxArea = areas.Max();
        var areaSpread = Math.Round(maxArea - minArea, 1, MidpointRounding.AwayFromZero);

        var safetyWinners = FindVerifiedSafetyWinnerIndices(eligible);

        var amenitySets = eligible
            .Select(r => r.Amenities is null ? new HashSet<Amenity>() : new HashSet<Amenity>(r.Amenities))
            .ToArray();
        var minAmenityCount = amenitySets.Min(s => s.Count);
        var maxAmenityCount = amenitySets.Max(s => s.Count);

        var roomInsights = new List<ComparisonRoomInsightModel>(eligible.Count);
        for (var i = 0; i < eligible.Count; i++)
        {
            var room = eligible[i];
            var highlights = new List<string>(6);

            // 1. Monthly cost (total when all utility prices complete; base rent otherwise to avoid misleading savings)
            if (maxMonthly > minMonthly && monthlyCosts[i] == minMonthly)
            {
                var diffText = CultureFormatting.FormatCompactMoney(maxMonthly - minMonthly, effectiveCulture);
                var key = allUtilitiesComplete
                    ? (isPair ? "Compare_Insights_CheaperMonthlyPair" : "Compare_Insights_CheaperMonthlyMulti")
                    : (isPair ? "Compare_Insights_LowerRentPair" : "Compare_Insights_LowerRentMulti");
                highlights.Add(string.Format(effectiveCulture, AppResources.GetString(key, effectiveCulture), diffText));
            }

            // 2. Price per m² (BR-CPR-04)
            if (hasPerM2Range
                && maxPerM2 - minPerM2 >= MinPerM2HighlightDiffVnd
                && perM2Values[i].HasValue
                && perM2Values[i]!.Value == minPerM2)
            {
                var diffText = CultureFormatting.FormatCompactMoney(maxPerM2 - minPerM2, effectiveCulture);
                var key = isPair ? "Compare_Insights_CheaperPerM2Pair" : "Compare_Insights_CheaperPerM2Multi";
                highlights.Add(string.Format(effectiveCulture, AppResources.GetString(key, effectiveCulture), diffText));
            }

            // 3. Upfront move-in cost (BR-CPR-04)
            if (maxMoveIn - minMoveIn >= MinMoveInHighlightDiffVnd && moveInCosts[i] == minMoveIn)
            {
                var diffText = CultureFormatting.FormatCompactMoney(maxMoveIn - minMoveIn, effectiveCulture);
                var key = isPair ? "Compare_Insights_LowerMoveInPair" : "Compare_Insights_LowerMoveInMulti";
                highlights.Add(string.Format(effectiveCulture, AppResources.GetString(key, effectiveCulture), diffText));
            }

            // 4. Distance to campus (BR-SRCH-03)
            if (distSpread >= MinDistanceHighlightDiffKm && distances[i] == minDist)
            {
                var diffText = distSpread.ToString("0.0", effectiveCulture);
                var key = isPair ? "Compare_Insights_CloserPair" : "Compare_Insights_CloserMulti";
                highlights.Add(string.Format(effectiveCulture, AppResources.GetString(key, effectiveCulture), diffText, campusLabel));
            }

            // 5. Area
            if (areaSpread >= MinAreaHighlightDiffM2 && areas[i] == maxArea)
            {
                var diffText = areaSpread.ToString("0.#", effectiveCulture);
                var key = isPair ? "Compare_Insights_LargerPair" : "Compare_Insights_LargerMulti";
                highlights.Add(string.Format(effectiveCulture, AppResources.GetString(key, effectiveCulture), diffText));
            }

            // 6. Amenity advantages (washing machine, AC, private bathroom, etc.)
            var amenityHighlight = BuildAmenityHighlight(i, amenitySets, minAmenityCount, maxAmenityCount, isPair, effectiveCulture);
            if (amenityHighlight is not null)
            {
                highlights.Add(amenityHighlight);
            }

            // 7. Verified safety edge (BR-LST-08)
            if (safetyWinners.Contains(i))
            {
                highlights.Add(string.Format(
                    effectiveCulture,
                    AppResources.GetString("Compare_Insights_SaferVerified", effectiveCulture),
                    room.SafetyScore));
            }

            if (highlights.Count > 0)
            {
                roomInsights.Add(new ComparisonRoomInsightModel(room.Id, room.Title, highlights));
            }
        }

        return new ComparisonInsightsSummaryModel(roomInsights, cautionText);
    }

    private static string? BuildAmenityHighlight(
        int roomIndex,
        HashSet<Amenity>[] amenitySets,
        int minCount,
        int maxCount,
        bool isPair,
        CultureInfo culture)
    {
        var current = amenitySets[roomIndex];
        if (current.Count == 0)
        {
            return null;
        }

        var exclusive = current
            .Where(amenity =>
            {
                for (var other = 0; other < amenitySets.Length; other++)
                {
                    if (other != roomIndex && amenitySets[other].Contains(amenity))
                    {
                        return false;
                    }
                }

                return true;
            })
            .OrderBy(GetAmenityRank)
            .ToList();

        if (exclusive.Count > 0)
        {
            var formatted = FormatAmenityList(exclusive, culture);
            var key = isPair ? "Compare_Insights_ExtraAmenities" : "Compare_Insights_ExclusiveAmenities";
            return string.Format(culture, AppResources.GetString(key, culture), formatted);
        }

        if (!isPair && current.Count == maxCount && maxCount > minCount)
        {
            var differing = current
                .Where(amenity =>
                {
                    for (var other = 0; other < amenitySets.Length; other++)
                    {
                        if (other != roomIndex && !amenitySets[other].Contains(amenity))
                        {
                            return true;
                        }
                    }

                    return false;
                })
                .OrderBy(GetAmenityRank)
                .ToList();

            if (differing.Count > 0)
            {
                var formatted = FormatAmenityList(differing, culture);
                return string.Format(
                    culture,
                    AppResources.GetString("Compare_Insights_MoreAmenities", culture),
                    formatted);
            }
        }

        return null;
    }

    private static string FormatAmenityList(IReadOnlyList<Amenity> amenities, CultureInfo culture)
    {
        var displayed = amenities
            .Take(MaxDisplayedAmenities)
            .Select(amenity => AppResources.GetString($"Amenity_{amenity}", culture));
        var joined = string.Join(", ", displayed);

        if (amenities.Count <= MaxDisplayedAmenities)
        {
            return joined;
        }

        return string.Format(
            culture,
            AppResources.GetString("Compare_Insights_AmenitiesOverflow", culture),
            joined,
            amenities.Count - MaxDisplayedAmenities);
    }

    private static int GetAmenityRank(Amenity amenity) =>
        AmenityRank.TryGetValue(amenity, out var rank) ? rank : int.MaxValue;

    private static long? GetRentPerM2(CompareRoomDto room) =>
        room.ValueMetrics?.RentPerM2Vnd
        ?? RoomValueMetricsCalculator.CalculatePerSquareMeterVnd(room.MonthlyRentVnd, room.AreaM2);

    private static long? GetEstimatedMonthlyCostPerM2(CompareRoomDto room) =>
        room.ValueMetrics?.EstimatedMonthlyCostPerM2Vnd
        ?? RoomValueMetricsCalculator.CalculatePerSquareMeterVnd(room.EstimatedMonthlyTotalVnd, room.AreaM2);

    private static long GetMoveInCost(CompareRoomDto room) =>
        room.ValueMetrics?.EstimatedMoveInCostVnd
        ?? RoomValueMetricsCalculator.CalculateEstimatedMoveInCostVnd(room.MonthlyRentVnd, room.DepositVnd)
        ?? (room.MonthlyRentVnd + room.DepositVnd);

    private static HashSet<int> FindVerifiedSafetyWinnerIndices(IReadOnlyList<CompareRoomDto> eligible)
    {
        var winners = new HashSet<int>();
        if (eligible.Count < 2)
        {
            return winners;
        }

        var first = eligible[0];
        var allEqual = eligible.All(r =>
            r.IsSafetyVerified == first.IsSafetyVerified
            && r.SafetyScore == first.SafetyScore);
        if (allEqual)
        {
            return winners;
        }

        var verified = eligible
            .Select((room, index) => (room, index))
            .Where(pair => pair.room.IsSafetyVerified && pair.room.SafetyScore > 0)
            .ToList();

        if (verified.Count == 0)
        {
            return winners;
        }

        var bestScore = verified.Max(pair => pair.room.SafetyScore);
        foreach (var (room, index) in verified)
        {
            if (room.SafetyScore == bestScore)
            {
                winners.Add(index);
            }
        }

        return winners;
    }
}
