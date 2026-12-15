using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadarUnitTests.Compare.Fixtures;

/// <summary>The numeric comparison rows that participate in Best Value highlighting (BR-CPR-02, BR-CPR-04).</summary>
public enum CompareBestValueRow
{
    MonthlyRent,
    Deposit,
    EstimatedMoveInCost,
    RentPerM2,
    Area,
    Distance,
    SafetyScore,
    EstimatedMonthlyTotal,
    EstimatedMonthlyCostPerM2
}

/// <summary>Expected winning column indices (0-based) for each numeric row in <see cref="CompareBestValueRow"/>.</summary>
public sealed record CompareBestValueExpectation(
    IReadOnlyDictionary<CompareBestValueRow, IReadOnlySet<int>> WinningColumnsByRow)
{
    public IReadOnlySet<int> WinningColumns(CompareBestValueRow row) => WinningColumnsByRow[row];

    public bool IsBestValue(CompareBestValueRow row, int columnIndex) =>
        WinningColumnsByRow[row].Contains(columnIndex);

    public IReadOnlyList<string> WinningRoomIds(CompareBestValueRow row, IReadOnlyList<CompareRoomDto> rooms) =>
        WinningColumnsByRow[row]
            .OrderBy(index => index)
            .Select(index => rooms[index].Id)
            .ToList();
}

/// <summary>The three value-based comparison rows that participate in Best Value highlighting (BR-CPR-04).</summary>
public enum CompareValueMetricRow
{
    RentPerM2,
    EstimatedMonthlyCostPerM2,
    EstimatedMoveInCost
}

/// <summary>Expected winning column indices (0-based) per value-metric row in <see cref="CompareValueMetricRow"/>.</summary>
public sealed record CompareValueMetricsBestValueExpectation(
    IReadOnlyDictionary<CompareValueMetricRow, IReadOnlySet<int>> WinningColumnsByRow)
{
    public IReadOnlySet<int> WinningColumns(CompareValueMetricRow row) => WinningColumnsByRow[row];

    public bool IsBestValue(CompareValueMetricRow row, int columnIndex) =>
        WinningColumnsByRow[row].Contains(columnIndex);

    public IReadOnlyList<string> WinningRoomIds(CompareValueMetricRow row, IReadOnlyList<CompareRoomDto> rooms) =>
        WinningColumnsByRow[row]
            .OrderBy(index => index)
            .Select(index => rooms[index].Id)
            .ToList();
}

/// <summary>
/// US10 / T10.2 independent reference oracle for comparison calculations (BR-CPR-02, BR-LST-03,
/// BR-LST-08, BR-SRCH-03). Computed without delegating to production use-case or mapper code so
/// API and client tests assert against an independent ground truth.
/// </summary>
public static class CompareOracle
{
    private const double EarthRadiusKm = 6371.0;

    /// <summary>
    /// Independent Haversine straight-line distance in km rounded to 0.1 km (BR-SRCH-03).
    /// </summary>
    public static double CalculateDistanceKm(double roomLatitude, double roomLongitude, Campus campus)
    {
        ArgumentNullException.ThrowIfNull(campus);
        return CalculateDistanceKm(roomLatitude, roomLongitude, campus.Latitude, campus.Longitude);
    }

    public static double CalculateDistanceKm(double lat1, double lon1, double lat2, double lon2)
    {
        var dLat = (lat2 - lat1) * Math.PI / 180.0;
        var dLon = (lon2 - lon1) * Math.PI / 180.0;
        var sinLat = Math.Sin(dLat / 2.0);
        var sinLon = Math.Sin(dLon / 2.0);
        var a = sinLat * sinLat
                + Math.Cos(lat1 * Math.PI / 180.0) * Math.Cos(lat2 * Math.PI / 180.0) * sinLon * sinLon;
        var c = 2.0 * Math.Atan2(Math.Sqrt(Math.Clamp(a, 0.0, 1.0)), Math.Sqrt(Math.Max(0.0, 1.0 - a)));
        return Math.Round(EarthRadiusKm * c, 1);
    }

    /// <summary>
    /// Independent monthly cost estimate (BR-LST-03):
    /// rent + 100 kWh * electricity + water (PerPerson: 1x, Included: 0, PerCubicMeter/default: 4x) + internet + parking.
    /// </summary>
    public static long CalculateEstimatedMonthlyTotalVnd(
        long monthlyRentVnd,
        long? electricityPriceVndPerKwh,
        long? waterPriceVnd,
        WaterPriceUnit? waterPriceUnit,
        long? internetFeeVnd,
        long? parkingFeeVnd)
    {
        var total = monthlyRentVnd;

        if (electricityPriceVndPerKwh.HasValue)
        {
            total += 100L * electricityPriceVndPerKwh.Value;
        }

        if (waterPriceVnd.HasValue)
        {
            total += waterPriceUnit switch
            {
                WaterPriceUnit.PerPerson => waterPriceVnd.Value,
                WaterPriceUnit.Included => 0L,
                _ => 4L * waterPriceVnd.Value
            };
        }

        if (internetFeeVnd.HasValue)
        {
            total += internetFeeVnd.Value;
        }

        if (parkingFeeVnd.HasValue)
        {
            total += parkingFeeVnd.Value;
        }

        return total;
    }

    /// <summary>
    /// Independent Safety Score calculation (BR-LST-08):
    /// when <paramref name="isSafetyVerified"/> is true, counts confirmed features only;
    /// otherwise counts all declared features (bounded to 0..5 by distinct SafetyFeature codes).
    /// </summary>
    public static int CalculateSafetyScore(
        bool isSafetyVerified,
        IReadOnlyCollection<(SafetyFeature Feature, bool IsConfirmed)> features)
    {
        ArgumentNullException.ThrowIfNull(features);

        return isSafetyVerified
            ? features.Where(f => f.IsConfirmed).Select(f => f.Feature).Distinct().Count()
            : features.Select(f => f.Feature).Distinct().Count();
    }

    /// <summary>
    /// Evaluates Best Value highlights for the 6 numeric comparison rows (BR-CPR-02, BR-LST-08,
    /// US10/T10.2 Plan §3.2):
    /// - Only <see cref="ListingStatus.Available"/> rooms compete; <c>Rented</c>/<c>Unpublished</c> never win (UC-13 A2).
    /// - Fewer than 2 competing <see cref="ListingStatus.Available"/> rooms -> no row is highlighted.
    /// - When all competing rooms have the exact same value on a row -> no cell is highlighted on that row.
    /// - When 2 of 3 competing rooms tie for the best value -> both tied columns are highlighted.
    /// - On <see cref="CompareBestValueRow.SafetyScore"/>, only rooms with <see cref="CompareRoomDto.IsSafetyVerified"/>
    ///   equal to <see langword="true"/> and <see cref="CompareRoomDto.SafetyScore"/> &gt; 0 can win Best Value
    ///   (unverified self-declared scores never win Best Value over verified listings).
    /// </summary>
    public static CompareBestValueExpectation EvaluateBestValue(IReadOnlyList<CompareRoomDto> rooms)
    {
        ArgumentNullException.ThrowIfNull(rooms);

        var competingIndices = new List<int>(rooms.Count);
        for (var i = 0; i < rooms.Count; i++)
        {
            if (rooms[i].Status == ListingStatus.Available)
            {
                competingIndices.Add(i);
            }
        }

        var winners = new Dictionary<CompareBestValueRow, IReadOnlySet<int>>(9)
        {
            [CompareBestValueRow.MonthlyRent] = SelectWinners(rooms, competingIndices, r => r.MonthlyRentVnd, pickLowest: true),
            [CompareBestValueRow.Deposit] = SelectWinners(rooms, competingIndices, r => r.DepositVnd, pickLowest: true),
            [CompareBestValueRow.EstimatedMoveInCost] = SelectNullableWinners(
                rooms,
                competingIndices,
                r => r.ValueMetrics?.EstimatedMoveInCostVnd ?? (r.MonthlyRentVnd + r.DepositVnd),
                pickLowest: true),
            [CompareBestValueRow.RentPerM2] = SelectNullableWinners(
                rooms,
                competingIndices,
                r => r.ValueMetrics?.RentPerM2Vnd ?? CalculatePerSquareMeterFallback(r.MonthlyRentVnd, r.AreaM2),
                pickLowest: true),
            [CompareBestValueRow.Area] = SelectWinners(rooms, competingIndices, r => r.AreaM2, pickLowest: false),
            [CompareBestValueRow.Distance] = SelectWinners(rooms, competingIndices, r => r.DistanceKm, pickLowest: true),
            [CompareBestValueRow.SafetyScore] = SelectSafetyScoreWinners(rooms, competingIndices),
            [CompareBestValueRow.EstimatedMonthlyTotal] = SelectWinners(rooms, competingIndices, r => r.EstimatedMonthlyTotalVnd, pickLowest: true),
            [CompareBestValueRow.EstimatedMonthlyCostPerM2] = SelectEstimatedMonthlyCostPerM2Winners(rooms, competingIndices)
        };

        return new CompareBestValueExpectation(winners);
    }

    private static long? CalculatePerSquareMeterFallback(long amountVnd, double areaM2)
    {
        if (amountVnd < 0 || !double.IsFinite(areaM2) || areaM2 <= 0)
        {
            return null;
        }

        return (long)Math.Round(amountVnd / (decimal)areaM2, 0, MidpointRounding.AwayFromZero);
    }

    // BR-CPR-04: on estimatedMonthlyCostPerM2Vnd only Available rooms with isUtilityPricingComplete = true may win.
    private static IReadOnlySet<int> SelectEstimatedMonthlyCostPerM2Winners(
        IReadOnlyList<CompareRoomDto> rooms,
        IReadOnlyList<int> competingIndices)
    {
        var eligible = competingIndices
            .Where(i => rooms[i].ValueMetrics?.MonthlyCostBreakdown.IsUtilityPricingComplete != false)
            .ToList();

        return SelectNullableWinners(
            rooms,
            eligible,
            r => r.ValueMetrics?.EstimatedMonthlyCostPerM2Vnd ?? CalculatePerSquareMeterFallback(r.EstimatedMonthlyTotalVnd, r.AreaM2),
            pickLowest: true);
    }

    private static IReadOnlySet<int> SelectNullableWinners(
        IReadOnlyList<CompareRoomDto> rooms,
        IReadOnlyList<int> competingIndices,
        Func<CompareRoomDto, long?> selector,
        bool pickLowest)
    {
        var validIndices = competingIndices.Where(i => selector(rooms[i]).HasValue).ToList();
        if (validIndices.Count < 2)
        {
            return new HashSet<int>();
        }

        return SelectWinners(rooms, validIndices, r => selector(r)!.Value, pickLowest);
    }

    private static IReadOnlySet<int> SelectSafetyScoreWinners(
        IReadOnlyList<CompareRoomDto> rooms,
        IReadOnlyList<int> competingIndices)
    {
        if (competingIndices.Count < 2)
        {
            return new HashSet<int>();
        }

        var firstRoom = rooms[competingIndices[0]];
        var allEqual = competingIndices.All(index =>
            rooms[index].IsSafetyVerified == firstRoom.IsSafetyVerified
            && rooms[index].SafetyScore == firstRoom.SafetyScore);

        if (allEqual)
        {
            return new HashSet<int>();
        }

        var verifiedCandidates = competingIndices
            .Where(index => rooms[index].IsSafetyVerified && rooms[index].SafetyScore > 0)
            .ToList();

        if (verifiedCandidates.Count == 0)
        {
            return new HashSet<int>();
        }

        var bestVerifiedScore = verifiedCandidates.Max(index => rooms[index].SafetyScore);
        return verifiedCandidates
            .Where(index => rooms[index].SafetyScore == bestVerifiedScore)
            .ToHashSet();
    }

    private static IReadOnlySet<int> SelectWinners<TValue>(
        IReadOnlyList<CompareRoomDto> rooms,
        IReadOnlyList<int> competingIndices,
        Func<CompareRoomDto, TValue> selector,
        bool pickLowest)
        where TValue : struct, IComparable<TValue>
    {
        if (competingIndices.Count < 2)
        {
            return new HashSet<int>();
        }

        var min = selector(rooms[competingIndices[0]]);
        var max = min;

        for (var i = 1; i < competingIndices.Count; i++)
        {
            var value = selector(rooms[competingIndices[i]]);
            if (value.CompareTo(min) < 0)
            {
                min = value;
            }

            if (value.CompareTo(max) > 0)
            {
                max = value;
            }
        }

        if (min.CompareTo(max) == 0)
        {
            return new HashSet<int>();
        }

        var target = pickLowest ? min : max;
        var winningColumns = new HashSet<int>();
        foreach (var index in competingIndices)
        {
            if (selector(rooms[index]).CompareTo(target) == 0)
            {
                winningColumns.Add(index);
            }
        }

        return winningColumns;
    }

    /// <summary>
    /// Independent BR-LST-03 monthly cost breakdown (BR-CPR-04): <c>null</c> marks an undeclared fee,
    /// <c>0</c> marks a free or <c>Included</c> one. Utilities are priced with 100 kWh electricity and
    /// 4 m³ water (unless <see cref="WaterPriceUnit.PerPerson"/> or <see cref="WaterPriceUnit.Included"/>).
    /// </summary>
    public static MonthlyCostBreakdownDto CalculateMonthlyCostBreakdown(
        long monthlyRentVnd,
        long? electricityPriceVndPerKwh,
        long? waterPriceVnd,
        WaterPriceUnit? waterPriceUnit,
        long? internetFeeVnd,
        long? parkingFeeVnd,
        string? otherFeesNote)
    {
        long? estimatedElectricity = electricityPriceVndPerKwh.HasValue
            ? 100L * electricityPriceVndPerKwh.Value
            : null;

        long? estimatedWater;
        if (waterPriceUnit == WaterPriceUnit.Included)
        {
            // Included water is declared but free: 0 even when no price is given (BR-CPR-04).
            estimatedWater = 0L;
        }
        else if (waterPriceVnd.HasValue)
        {
            estimatedWater = waterPriceUnit == WaterPriceUnit.PerPerson
                ? waterPriceVnd.Value
                : 4L * waterPriceVnd.Value;
        }
        else
        {
            estimatedWater = null;
        }

        var note = string.IsNullOrWhiteSpace(otherFeesNote) ? null : otherFeesNote.Trim();
        var isUtilityPricingComplete =
            estimatedElectricity.HasValue &&
            estimatedWater.HasValue &&
            internetFeeVnd.HasValue &&
            parkingFeeVnd.HasValue;

        var total = checked(
            monthlyRentVnd +
            (estimatedElectricity ?? 0L) +
            (estimatedWater ?? 0L) +
            (internetFeeVnd ?? 0L) +
            (parkingFeeVnd ?? 0L));

        return new MonthlyCostBreakdownDto(
            monthlyRentVnd,
            electricityPriceVndPerKwh,
            AssumedElectricityKwh: 100L,
            estimatedElectricity,
            waterPriceVnd,
            waterPriceUnit ?? WaterPriceUnit.PerCubicMeter,
            AssumedWaterCubicMeters: 4L,
            estimatedWater,
            internetFeeVnd,
            parkingFeeVnd,
            note,
            HasOtherFeesNote: note is not null,
            isUtilityPricingComplete,
            total);
    }

    /// <summary>
    /// Independent BR-CPR-04 value metrics: rent and estimated monthly total per m² (rounded away from
    /// zero, <c>null</c> for an unusable area) plus the rent + deposit move-in estimate. Computed only
    /// from <see cref="CalculateMonthlyCostBreakdown"/> so it never delegates to production calculators.
    /// </summary>
    public static CompareRoomValueMetricsDto CalculateValueMetrics(
        long monthlyRentVnd,
        long depositVnd,
        double areaM2,
        long? electricityPriceVndPerKwh,
        long? waterPriceVnd,
        WaterPriceUnit? waterPriceUnit,
        long? internetFeeVnd,
        long? parkingFeeVnd,
        string? otherFeesNote)
    {
        var breakdown = CalculateMonthlyCostBreakdown(
            monthlyRentVnd,
            electricityPriceVndPerKwh,
            waterPriceVnd,
            waterPriceUnit,
            internetFeeVnd,
            parkingFeeVnd,
            otherFeesNote);

        return new CompareRoomValueMetricsDto(
            CalculatePerSquareMeterVnd(monthlyRentVnd, areaM2),
            CalculatePerSquareMeterVnd(breakdown.EstimatedMonthlyTotalVnd, areaM2),
            CalculateEstimatedMoveInCostVnd(monthlyRentVnd, depositVnd),
            breakdown);
    }

    /// <summary>
    /// Evaluates BR-CPR-04 Best Value highlights for the three value-metric rows. Only
    /// <see cref="ListingStatus.Available"/> rooms compete; fewer than 2 eligible candidates or an
    /// all-equal row highlights nothing; otherwise every eligible room tied for the lowest value wins.
    /// On <see cref="CompareValueMetricRow.EstimatedMonthlyCostPerM2"/> only rooms with a complete
    /// utility breakdown are eligible (BR-CPR-04).
    /// </summary>
    public static CompareValueMetricsBestValueExpectation EvaluateValueMetricsBestValue(
        IReadOnlyList<CompareRoomDto> rooms)
    {
        ArgumentNullException.ThrowIfNull(rooms);

        var competingIndices = new List<int>(rooms.Count);
        for (var i = 0; i < rooms.Count; i++)
        {
            if (rooms[i].Status == ListingStatus.Available)
            {
                competingIndices.Add(i);
            }
        }

        var rentPerM2Eligible = competingIndices
            .Where(index => rooms[index].ValueMetrics?.RentPerM2Vnd is not null)
            .ToList();
        var moveInEligible = competingIndices
            .Where(index => rooms[index].ValueMetrics?.EstimatedMoveInCostVnd is not null)
            .ToList();
        var costPerM2Eligible = competingIndices
            .Where(index => rooms[index].ValueMetrics?.EstimatedMonthlyCostPerM2Vnd is not null
                && rooms[index].ValueMetrics!.MonthlyCostBreakdown.IsUtilityPricingComplete)
            .ToList();

        var winners = new Dictionary<CompareValueMetricRow, IReadOnlySet<int>>(3)
        {
            [CompareValueMetricRow.RentPerM2] = SelectLowestValueMetricWinners(
                rooms, rentPerM2Eligible, r => r.ValueMetrics!.RentPerM2Vnd!.Value),
            [CompareValueMetricRow.EstimatedMonthlyCostPerM2] = SelectLowestValueMetricWinners(
                rooms, costPerM2Eligible, r => r.ValueMetrics!.EstimatedMonthlyCostPerM2Vnd!.Value),
            [CompareValueMetricRow.EstimatedMoveInCost] = SelectLowestValueMetricWinners(
                rooms, moveInEligible, r => r.ValueMetrics!.EstimatedMoveInCostVnd!.Value)
        };

        return new CompareValueMetricsBestValueExpectation(winners);
    }

    private static IReadOnlySet<int> SelectLowestValueMetricWinners(
        IReadOnlyList<CompareRoomDto> rooms,
        IReadOnlyList<int> eligibleIndices,
        Func<CompareRoomDto, long> selector)
    {
        if (eligibleIndices.Count < 2)
        {
            return new HashSet<int>();
        }

        var minimum = eligibleIndices.Min(index => selector(rooms[index]));
        if (eligibleIndices.All(index => selector(rooms[index]) == minimum))
        {
            return new HashSet<int>();
        }

        return eligibleIndices
            .Where(index => selector(rooms[index]) == minimum)
            .ToHashSet();
    }

    private static long? CalculatePerSquareMeterVnd(long amountVnd, double areaM2)
    {
        if (amountVnd < 0 || !double.IsFinite(areaM2) || areaM2 <= 0)
        {
            return null;
        }

        try
        {
            var area = (decimal)areaM2;

            // A positive double may underflow to decimal zero; dividing by it would throw DivideByZeroException.
            if (area <= 0m)
            {
                return null;
            }

            var result = Math.Round(amountVnd / area, 0, MidpointRounding.AwayFromZero);

            if (result < long.MinValue || result > long.MaxValue)
            {
                return null;
            }

            return (long)result;
        }
        catch (OverflowException)
        {
            // Reserved for amounts/areas beyond decimal range (e.g. double.MaxValue); never let it escape.
            return null;
        }
    }

    private static long? CalculateEstimatedMoveInCostVnd(long monthlyRentVnd, long depositVnd)
    {
        if (monthlyRentVnd < 0 || depositVnd < 0)
        {
            return null;
        }

        try
        {
            return checked(monthlyRentVnd + depositVnd);
        }
        catch (OverflowException)
        {
            return null;
        }
    }
}
