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
}
