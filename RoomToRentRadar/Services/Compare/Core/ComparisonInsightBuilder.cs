using System.Globalization;
using RoomToRentRadar.Domain.Enums;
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
        var hasIncompleteUtilities = eligible.Any(ComparisonMetricHelper.IsUtilityIncomplete);
        var cautionText = ResolveCautionText(eligible, hasIncompleteUtilities, effectiveCulture);

        if (eligible.Count < 2)
        {
            return new ComparisonInsightsSummaryModel([], cautionText);
        }

        var ranges = ComputeRanges(eligible, allUtilitiesComplete: !hasIncompleteUtilities);
        var roomInsights = new List<ComparisonRoomInsightModel>(eligible.Count);
        for (var i = 0; i < eligible.Count; i++)
        {
            var highlights = BuildRoomHighlights(eligible[i], i, ranges, campusLabel, effectiveCulture);
            if (highlights.Count > 0)
            {
                roomInsights.Add(new ComparisonRoomInsightModel(eligible[i].Id, eligible[i].Title, highlights));
            }
        }

        return new ComparisonInsightsSummaryModel(roomInsights, cautionText);
    }

    private static string? ResolveCautionText(
        IReadOnlyList<CompareRoomDto> eligible,
        bool hasIncompleteUtilities,
        CultureInfo culture)
    {
        if (hasIncompleteUtilities)
        {
            return AppResources.GetString("Compare_Insights_CautionIncomplete", culture);
        }

        var hasOtherFeesNote = eligible.Any(r => r.ValueMetrics?.MonthlyCostBreakdown.HasOtherFeesNote == true);
        return hasOtherFeesNote
            ? AppResources.GetString("Compare_Insights_CautionOtherFees", culture)
            : null;
    }

    private static InsightRanges ComputeRanges(IReadOnlyList<CompareRoomDto> eligible, bool allUtilitiesComplete)
    {
        var monthlyCosts = eligible
            .Select(r => allUtilitiesComplete ? r.EstimatedMonthlyTotalVnd : r.MonthlyRentVnd)
            .ToArray();
        var perM2Values = eligible
            .Select(r => allUtilitiesComplete
                ? ComparisonMetricHelper.GetEstimatedMonthlyCostPerM2(r)
                : ComparisonMetricHelper.GetRentPerM2(r))
            .ToArray();
        var validPerM2 = perM2Values.Where(v => v.HasValue).Select(v => v!.Value).ToArray();
        var moveInCosts = eligible
            .Select(r => ComparisonMetricHelper.GetMoveInCost(r) ?? (r.MonthlyRentVnd + r.DepositVnd))
            .ToArray();
        var distances = eligible
            .Select(r => Math.Round(r.DistanceKm, 1, MidpointRounding.AwayFromZero))
            .ToArray();
        var areas = eligible
            .Select(r => Math.Round(r.AreaM2, 1, MidpointRounding.AwayFromZero))
            .ToArray();
        var eligibleIndices = Enumerable.Range(0, eligible.Count).ToArray();
        var safetyWinners = ComparisonMetricHelper.FindBestSafetyScoreIndices(eligible, eligibleIndices);
        var amenitySets = eligible
            .Select(r => r.Amenities is null ? new HashSet<Amenity>() : new HashSet<Amenity>(r.Amenities))
            .ToArray();

        return new InsightRanges(
            IsPair: eligible.Count == 2,
            AllUtilitiesComplete: allUtilitiesComplete,
            MonthlyCosts: monthlyCosts,
            MinMonthly: monthlyCosts.Min(),
            MaxMonthly: monthlyCosts.Max(),
            PerM2Values: perM2Values,
            HasPerM2Range: validPerM2.Length >= 2,
            MinPerM2: validPerM2.Length >= 2 ? validPerM2.Min() : 0L,
            MaxPerM2: validPerM2.Length >= 2 ? validPerM2.Max() : 0L,
            MoveInCosts: moveInCosts,
            MinMoveIn: moveInCosts.Min(),
            MaxMoveIn: moveInCosts.Max(),
            Distances: distances,
            MinDist: distances.Min(),
            DistSpread: Math.Round(distances.Max() - distances.Min(), 1, MidpointRounding.AwayFromZero),
            Areas: areas,
            MaxArea: areas.Max(),
            AreaSpread: Math.Round(areas.Max() - areas.Min(), 1, MidpointRounding.AwayFromZero),
            SafetyWinners: safetyWinners,
            AmenitySets: amenitySets,
            MinAmenityCount: amenitySets.Min(s => s.Count),
            MaxAmenityCount: amenitySets.Max(s => s.Count));
    }

    private static List<string> BuildRoomHighlights(
        CompareRoomDto room,
        int index,
        InsightRanges ranges,
        string campusLabel,
        CultureInfo culture)
    {
        var highlights = new List<string>(6);

        // BR-CPR-04: fall back to base rent when any available room is missing utility prices.
        if (ranges.MaxMonthly > ranges.MinMonthly && ranges.MonthlyCosts[index] == ranges.MinMonthly)
        {
            var diffText = ComparisonMetricHelper.FormatRoundedShortMoney(ranges.MaxMonthly - ranges.MinMonthly, culture);
            var key = ranges.AllUtilitiesComplete
                ? (ranges.IsPair ? "Compare_Insights_CheaperMonthlyPair" : "Compare_Insights_CheaperMonthlyMulti")
                : (ranges.IsPair ? "Compare_Insights_LowerRentPair" : "Compare_Insights_LowerRentMulti");
            highlights.Add(string.Format(culture, AppResources.GetString(key, culture), diffText));
        }

        if (ranges.HasPerM2Range
            && ranges.MaxPerM2 - ranges.MinPerM2 >= MinPerM2HighlightDiffVnd
            && ranges.PerM2Values[index] == ranges.MinPerM2)
        {
            var diffText = ComparisonMetricHelper.FormatRoundedShortMoney(ranges.MaxPerM2 - ranges.MinPerM2, culture);
            var key = ranges.IsPair ? "Compare_Insights_CheaperPerM2Pair" : "Compare_Insights_CheaperPerM2Multi";
            highlights.Add(string.Format(culture, AppResources.GetString(key, culture), diffText));
        }

        if (ranges.MaxMoveIn - ranges.MinMoveIn >= MinMoveInHighlightDiffVnd
            && ranges.MoveInCosts[index] == ranges.MinMoveIn)
        {
            var diffText = ComparisonMetricHelper.FormatRoundedShortMoney(ranges.MaxMoveIn - ranges.MinMoveIn, culture);
            var key = ranges.IsPair ? "Compare_Insights_LowerMoveInPair" : "Compare_Insights_LowerMoveInMulti";
            highlights.Add(string.Format(culture, AppResources.GetString(key, culture), diffText));
        }

        if (ranges.DistSpread >= MinDistanceHighlightDiffKm && ranges.Distances[index] == ranges.MinDist)
        {
            var diffText = ranges.DistSpread.ToString("0.0", culture);
            var key = ranges.IsPair ? "Compare_Insights_CloserPair" : "Compare_Insights_CloserMulti";
            highlights.Add(string.Format(culture, AppResources.GetString(key, culture), diffText, campusLabel));
        }

        if (ranges.AreaSpread >= MinAreaHighlightDiffM2 && ranges.Areas[index] == ranges.MaxArea)
        {
            var diffText = ranges.AreaSpread.ToString("0.#", culture);
            var key = ranges.IsPair ? "Compare_Insights_LargerPair" : "Compare_Insights_LargerMulti";
            highlights.Add(string.Format(culture, AppResources.GetString(key, culture), diffText));
        }

        var amenityHighlight = BuildAmenityHighlight(index, ranges, culture);
        if (amenityHighlight is not null)
        {
            highlights.Add(amenityHighlight);
        }

        if (ranges.SafetyWinners.Contains(index))
        {
            highlights.Add(string.Format(
                culture,
                AppResources.GetString("Compare_Insights_SaferVerified", culture),
                room.SafetyScore));
        }

        return highlights;
    }

    private static string? BuildAmenityHighlight(int roomIndex, InsightRanges ranges, CultureInfo culture)
    {
        var current = ranges.AmenitySets[roomIndex];
        if (current.Count == 0)
        {
            return null;
        }

        var exclusive = current
            .Where(amenity => !HasAmenityInAnyOther(ranges.AmenitySets, roomIndex, amenity))
            .OrderBy(GetAmenityRank)
            .ToList();

        if (exclusive.Count > 0)
        {
            var key = ranges.IsPair ? "Compare_Insights_ExtraAmenities" : "Compare_Insights_ExclusiveAmenities";
            return string.Format(culture, AppResources.GetString(key, culture), FormatAmenityList(exclusive, culture));
        }

        if (ranges.IsPair || current.Count != ranges.MaxAmenityCount || ranges.MaxAmenityCount <= ranges.MinAmenityCount)
        {
            return null;
        }

        var differing = current
            .Where(amenity => IsMissingFromAnyOther(ranges.AmenitySets, roomIndex, amenity))
            .OrderBy(GetAmenityRank)
            .ToList();

        return differing.Count > 0
            ? string.Format(culture, AppResources.GetString("Compare_Insights_MoreAmenities", culture), FormatAmenityList(differing, culture))
            : null;
    }

    private static bool HasAmenityInAnyOther(HashSet<Amenity>[] sets, int roomIndex, Amenity amenity)
    {
        for (var i = 0; i < sets.Length; i++)
        {
            if (i != roomIndex && sets[i].Contains(amenity))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsMissingFromAnyOther(HashSet<Amenity>[] sets, int roomIndex, Amenity amenity)
    {
        for (var i = 0; i < sets.Length; i++)
        {
            if (i != roomIndex && !sets[i].Contains(amenity))
            {
                return true;
            }
        }

        return false;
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

    private sealed record InsightRanges(
        bool IsPair,
        bool AllUtilitiesComplete,
        long[] MonthlyCosts,
        long MinMonthly,
        long MaxMonthly,
        long?[] PerM2Values,
        bool HasPerM2Range,
        long MinPerM2,
        long MaxPerM2,
        long[] MoveInCosts,
        long MinMoveIn,
        long MaxMoveIn,
        double[] Distances,
        double MinDist,
        double DistSpread,
        double[] Areas,
        double MaxArea,
        double AreaSpread,
        HashSet<int> SafetyWinners,
        HashSet<Amenity>[] AmenitySets,
        int MinAmenityCount,
        int MaxAmenityCount);
}
