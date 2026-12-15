using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadarUnitTests.Compare.Fixtures;

/// <summary>
/// US10 / T10.5 independent tests for the BR-CPR-04 value-metric oracle: golden cost-breakdown/value-metric
/// DTO fixtures plus the BV-01..BV-14 Best Value eligibility matrix. Expectations are hardcoded; the oracle
/// is never used to derive an asserted result.
/// </summary>
[TestFixture]
public class CompareValueMetricsOracleTests
{
    private static CompareRoomDto Room(
        string id,
        ListingStatus status = ListingStatus.Available,
        bool hasValueMetrics = true,
        long? rentPerM2Vnd = null,
        long? estimatedMonthlyCostPerM2Vnd = null,
        long? estimatedMoveInCostVnd = null,
        bool isUtilityPricingComplete = true)
    {
        var valueMetrics = hasValueMetrics
            ? new CompareRoomValueMetricsDto(
                rentPerM2Vnd,
                estimatedMonthlyCostPerM2Vnd,
                estimatedMoveInCostVnd,
                CreateBreakdown(isUtilityPricingComplete))
            : null;

        return new CompareRoomDto(
            Id: id,
            Title: $"Room {id}",
            CoverThumbUrl: null,
            Status: status,
            MonthlyRentVnd: 0,
            DepositVnd: 0,
            AreaM2: 25.0,
            RoomType: RoomType.BoardingRoom,
            DistanceKm: 1.0,
            Amenities: [],
            SafetyScore: 0,
            IsSafetyVerified: false,
            EstimatedMonthlyTotalVnd: 0,
            ValueMetrics: valueMetrics);
    }

    private static MonthlyCostBreakdownDto CreateBreakdown(bool isUtilityPricingComplete) =>
        new(
            MonthlyRentVnd: 0,
            ElectricityPriceVndPerKwh: isUtilityPricingComplete ? 3_000L : (long?)null,
            AssumedElectricityKwh: 100,
            EstimatedElectricityVnd: isUtilityPricingComplete ? 300_000L : (long?)null,
            WaterPriceVnd: isUtilityPricingComplete ? 20_000L : (long?)null,
            WaterPriceUnit: WaterPriceUnit.PerCubicMeter,
            AssumedWaterCubicMeters: 4,
            EstimatedWaterVnd: isUtilityPricingComplete ? 80_000L : (long?)null,
            InternetFeeVnd: isUtilityPricingComplete ? 100_000L : (long?)null,
            ParkingFeeVnd: isUtilityPricingComplete ? 50_000L : (long?)null,
            OtherFeesNote: null,
            HasOtherFeesNote: false,
            IsUtilityPricingComplete: isUtilityPricingComplete,
            EstimatedMonthlyTotalVnd: 0);

    [Test]
    public void CalculateValueMetrics_Fixture1_FullyPricedUtilities_MatchesGoldenDto()
    {
        // BR-LST-03 / BR-CPR-04: elec 100 x 3,000; water 4 x 20,000; round(move-in) and per-m² exact.
        var expectedBreakdown = new MonthlyCostBreakdownDto(
            MonthlyRentVnd: 2_500_000,
            ElectricityPriceVndPerKwh: 3_000,
            AssumedElectricityKwh: 100,
            EstimatedElectricityVnd: 300_000,
            WaterPriceVnd: 20_000,
            WaterPriceUnit: WaterPriceUnit.PerCubicMeter,
            AssumedWaterCubicMeters: 4,
            EstimatedWaterVnd: 80_000,
            InternetFeeVnd: 100_000,
            ParkingFeeVnd: 50_000,
            OtherFeesNote: null,
            HasOtherFeesNote: false,
            IsUtilityPricingComplete: true,
            EstimatedMonthlyTotalVnd: 3_030_000);

        var expectedMetrics = new CompareRoomValueMetricsDto(
            RentPerM2Vnd: 100_000,
            EstimatedMonthlyCostPerM2Vnd: 121_200,
            EstimatedMoveInCostVnd: 3_500_000,
            MonthlyCostBreakdown: expectedBreakdown);

        var actualBreakdown = CompareOracle.CalculateMonthlyCostBreakdown(
            monthlyRentVnd: 2_500_000,
            electricityPriceVndPerKwh: 3_000,
            waterPriceVnd: 20_000,
            waterPriceUnit: WaterPriceUnit.PerCubicMeter,
            internetFeeVnd: 100_000,
            parkingFeeVnd: 50_000,
            otherFeesNote: null);

        var actualMetrics = CompareOracle.CalculateValueMetrics(
            monthlyRentVnd: 2_500_000,
            depositVnd: 1_000_000,
            areaM2: 25.0,
            electricityPriceVndPerKwh: 3_000,
            waterPriceVnd: 20_000,
            waterPriceUnit: WaterPriceUnit.PerCubicMeter,
            internetFeeVnd: 100_000,
            parkingFeeVnd: 50_000,
            otherFeesNote: null);

        Assert.Multiple(() =>
        {
            Assert.That(actualBreakdown, Is.EqualTo(expectedBreakdown));
            Assert.That(actualMetrics, Is.EqualTo(expectedMetrics));
        });
    }

    [Test]
    public void CalculateValueMetrics_Fixture2_IncludedWaterAndUndeclaredFees_MatchesGoldenDto()
    {
        // BR-CPR-04: Included water is 0 even without a price; undeclared electricity/internet stay null;
        // a whitespace-padded note is trimmed and flips hasOtherFeesNote.
        var expectedBreakdown = new MonthlyCostBreakdownDto(
            MonthlyRentVnd: 2_000_000,
            ElectricityPriceVndPerKwh: null,
            AssumedElectricityKwh: 100,
            EstimatedElectricityVnd: null,
            WaterPriceVnd: null,
            WaterPriceUnit: WaterPriceUnit.Included,
            AssumedWaterCubicMeters: 4,
            EstimatedWaterVnd: 0,
            InternetFeeVnd: null,
            ParkingFeeVnd: 0,
            OtherFeesNote: "Phí rác theo hợp đồng",
            HasOtherFeesNote: true,
            IsUtilityPricingComplete: false,
            EstimatedMonthlyTotalVnd: 2_000_000);

        var expectedMetrics = new CompareRoomValueMetricsDto(
            RentPerM2Vnd: 100_000,
            EstimatedMonthlyCostPerM2Vnd: 100_000,
            EstimatedMoveInCostVnd: 2_000_000,
            MonthlyCostBreakdown: expectedBreakdown);

        var actualBreakdown = CompareOracle.CalculateMonthlyCostBreakdown(
            monthlyRentVnd: 2_000_000,
            electricityPriceVndPerKwh: null,
            waterPriceVnd: null,
            waterPriceUnit: WaterPriceUnit.Included,
            internetFeeVnd: null,
            parkingFeeVnd: 0,
            otherFeesNote: "  Phí rác theo hợp đồng  ");

        var actualMetrics = CompareOracle.CalculateValueMetrics(
            monthlyRentVnd: 2_000_000,
            depositVnd: 0,
            areaM2: 20.0,
            electricityPriceVndPerKwh: null,
            waterPriceVnd: null,
            waterPriceUnit: WaterPriceUnit.Included,
            internetFeeVnd: null,
            parkingFeeVnd: 0,
            otherFeesNote: "  Phí rác theo hợp đồng  ");

        Assert.Multiple(() =>
        {
            Assert.That(actualBreakdown, Is.EqualTo(expectedBreakdown));
            Assert.That(actualMetrics, Is.EqualTo(expectedMetrics));
        });
    }

    [Test]
    public void CalculateValueMetrics_Fixture3_PerPersonWaterAndHalfVnd_MatchesGoldenDto()
    {
        // BR-CPR-04: free electricity/internet/parking are 0 (still complete); PerPerson water is 1x;
        // 100,000.5 and 105,000.5 round away from zero on the per-m² rows.
        var expectedBreakdown = new MonthlyCostBreakdownDto(
            MonthlyRentVnd: 1_000_005,
            ElectricityPriceVndPerKwh: 0,
            AssumedElectricityKwh: 100,
            EstimatedElectricityVnd: 0,
            WaterPriceVnd: 50_000,
            WaterPriceUnit: WaterPriceUnit.PerPerson,
            AssumedWaterCubicMeters: 4,
            EstimatedWaterVnd: 50_000,
            InternetFeeVnd: 0,
            ParkingFeeVnd: 0,
            OtherFeesNote: null,
            HasOtherFeesNote: false,
            IsUtilityPricingComplete: true,
            EstimatedMonthlyTotalVnd: 1_050_005);

        var expectedMetrics = new CompareRoomValueMetricsDto(
            RentPerM2Vnd: 100_001,
            EstimatedMonthlyCostPerM2Vnd: 105_001,
            EstimatedMoveInCostVnd: 1_500_005,
            MonthlyCostBreakdown: expectedBreakdown);

        var actualBreakdown = CompareOracle.CalculateMonthlyCostBreakdown(
            monthlyRentVnd: 1_000_005,
            electricityPriceVndPerKwh: 0,
            waterPriceVnd: 50_000,
            waterPriceUnit: WaterPriceUnit.PerPerson,
            internetFeeVnd: 0,
            parkingFeeVnd: 0,
            otherFeesNote: null);

        var actualMetrics = CompareOracle.CalculateValueMetrics(
            monthlyRentVnd: 1_000_005,
            depositVnd: 500_000,
            areaM2: 10.0,
            electricityPriceVndPerKwh: 0,
            waterPriceVnd: 50_000,
            waterPriceUnit: WaterPriceUnit.PerPerson,
            internetFeeVnd: 0,
            parkingFeeVnd: 0,
            otherFeesNote: null);

        Assert.Multiple(() =>
        {
            Assert.That(actualBreakdown, Is.EqualTo(expectedBreakdown));
            Assert.That(actualMetrics, Is.EqualTo(expectedMetrics));
        });
    }

    [Test]
    public void EvaluateValueMetricsBestValue_Bv01_LowerRentPerM2Wins()
    {
        var rooms = new[]
        {
            Room("A", rentPerM2Vnd: 80_000),
            Room("B", rentPerM2Vnd: 100_000)
        };

        var result = CompareOracle.EvaluateValueMetricsBestValue(rooms);

        Assert.That(result.WinningRoomIds(CompareValueMetricRow.RentPerM2, rooms), Is.EqualTo(new[] { "A" }));
    }

    [Test]
    public void EvaluateValueMetricsBestValue_Bv02_LowestMoveInCostWins()
    {
        var rooms = new[]
        {
            Room("A", estimatedMoveInCostVnd: 4_500_000),
            Room("B", estimatedMoveInCostVnd: 3_500_000),
            Room("C", estimatedMoveInCostVnd: 2_400_000)
        };

        var result = CompareOracle.EvaluateValueMetricsBestValue(rooms);

        Assert.That(
            result.WinningRoomIds(CompareValueMetricRow.EstimatedMoveInCost, rooms),
            Is.EqualTo(new[] { "C" }));
    }

    [Test]
    public void EvaluateValueMetricsBestValue_Bv03_AllRentPerM2Equal_HighlightsNone()
    {
        var rooms = new[]
        {
            Room("A", rentPerM2Vnd: 100_000),
            Room("B", rentPerM2Vnd: 100_000),
            Room("C", rentPerM2Vnd: 100_000)
        };

        var result = CompareOracle.EvaluateValueMetricsBestValue(rooms);

        Assert.That(result.WinningColumns(CompareValueMetricRow.RentPerM2), Is.Empty);
    }

    [Test]
    public void EvaluateValueMetricsBestValue_Bv04_TwoWayTieHighlightsBoth()
    {
        var rooms = new[]
        {
            Room("A", rentPerM2Vnd: 80_000),
            Room("B", rentPerM2Vnd: 80_000),
            Room("C", rentPerM2Vnd: 100_000)
        };

        var result = CompareOracle.EvaluateValueMetricsBestValue(rooms);

        Assert.That(
            result.WinningRoomIds(CompareValueMetricRow.RentPerM2, rooms),
            Is.EqualTo(new[] { "A", "B" }));
    }

    [Test]
    public void EvaluateValueMetricsBestValue_Bv05_RentedRoomExcludedFromCompetition()
    {
        var rooms = new[]
        {
            Room("A", status: ListingStatus.Rented, rentPerM2Vnd: 50_000),
            Room("B", rentPerM2Vnd: 80_000),
            Room("C", rentPerM2Vnd: 100_000)
        };

        var result = CompareOracle.EvaluateValueMetricsBestValue(rooms);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsBestValue(CompareValueMetricRow.RentPerM2, 0), Is.False);
            Assert.That(result.WinningRoomIds(CompareValueMetricRow.RentPerM2, rooms), Is.EqualTo(new[] { "B" }));
        });
    }

    [Test]
    public void EvaluateValueMetricsBestValue_Bv06_FewerThanTwoAvailable_HighlightsNothing()
    {
        var rooms = new[]
        {
            Room("only", rentPerM2Vnd: 70_000, estimatedMonthlyCostPerM2Vnd: 100_000, estimatedMoveInCostVnd: 3_000_000),
            Room("rented", status: ListingStatus.Rented, rentPerM2Vnd: 10_000, estimatedMonthlyCostPerM2Vnd: 10_000, estimatedMoveInCostVnd: 100_000),
            Room("unpublished", status: ListingStatus.Unpublished, rentPerM2Vnd: 20_000, estimatedMonthlyCostPerM2Vnd: 20_000, estimatedMoveInCostVnd: 200_000)
        };

        var result = CompareOracle.EvaluateValueMetricsBestValue(rooms);

        Assert.Multiple(() =>
        {
            Assert.That(result.WinningColumns(CompareValueMetricRow.RentPerM2), Is.Empty);
            Assert.That(result.WinningColumns(CompareValueMetricRow.EstimatedMonthlyCostPerM2), Is.Empty);
            Assert.That(result.WinningColumns(CompareValueMetricRow.EstimatedMoveInCost), Is.Empty);
        });
    }

    [Test]
    public void EvaluateValueMetricsBestValue_Bv07_AllRentPerM2Missing_HighlightsNothingWithoutThrowing()
    {
        var rooms = new[]
        {
            Room("A", hasValueMetrics: false),
            Room("B", rentPerM2Vnd: null)
        };

        var result = CompareOracle.EvaluateValueMetricsBestValue(rooms);

        Assert.Multiple(() =>
        {
            Assert.That(result.WinningColumns(CompareValueMetricRow.RentPerM2), Is.Empty);
            Assert.That(result.WinningColumns(CompareValueMetricRow.EstimatedMonthlyCostPerM2), Is.Empty);
            Assert.That(result.WinningColumns(CompareValueMetricRow.EstimatedMoveInCost), Is.Empty);
        });
    }

    [Test]
    public void EvaluateValueMetricsBestValue_Bv08_IncompleteCheapestCostPerM2CannotWin()
    {
        var rooms = new[]
        {
            Room("A", rentPerM2Vnd: 70_000, estimatedMonthlyCostPerM2Vnd: 90_000, estimatedMoveInCostVnd: 2_000_000, isUtilityPricingComplete: false),
            Room("B", rentPerM2Vnd: 80_000, estimatedMonthlyCostPerM2Vnd: 110_000, estimatedMoveInCostVnd: 3_000_000),
            Room("C", rentPerM2Vnd: 90_000, estimatedMonthlyCostPerM2Vnd: 125_000, estimatedMoveInCostVnd: 4_000_000)
        };

        var result = CompareOracle.EvaluateValueMetricsBestValue(rooms);

        Assert.Multiple(() =>
        {
            Assert.That(result.WinningRoomIds(CompareValueMetricRow.RentPerM2, rooms), Is.EqualTo(new[] { "A" }));
            Assert.That(result.WinningRoomIds(CompareValueMetricRow.EstimatedMoveInCost, rooms), Is.EqualTo(new[] { "A" }));
            Assert.That(result.WinningRoomIds(CompareValueMetricRow.EstimatedMonthlyCostPerM2, rooms), Is.EqualTo(new[] { "B" }));
        });
    }

    [Test]
    public void EvaluateValueMetricsBestValue_Bv09_OnlyOneCompleteCostPerM2_HighlightsNone()
    {
        var rooms = new[]
        {
            Room("A", estimatedMonthlyCostPerM2Vnd: 100_000),
            Room("B", estimatedMonthlyCostPerM2Vnd: 90_000, isUtilityPricingComplete: false),
            Room("C", estimatedMonthlyCostPerM2Vnd: 80_000, isUtilityPricingComplete: false)
        };

        var result = CompareOracle.EvaluateValueMetricsBestValue(rooms);

        Assert.That(result.WinningColumns(CompareValueMetricRow.EstimatedMonthlyCostPerM2), Is.Empty);
    }

    [Test]
    public void EvaluateValueMetricsBestValue_Bv10_CompleteTieIgnoresIncompleteCheaperValue()
    {
        var rooms = new[]
        {
            Room("A", estimatedMonthlyCostPerM2Vnd: 112_000),
            Room("B", estimatedMonthlyCostPerM2Vnd: 112_000),
            Room("C", estimatedMonthlyCostPerM2Vnd: 90_000, isUtilityPricingComplete: false)
        };

        var result = CompareOracle.EvaluateValueMetricsBestValue(rooms);

        Assert.That(result.WinningColumns(CompareValueMetricRow.EstimatedMonthlyCostPerM2), Is.Empty);
    }

    [Test]
    public void EvaluateValueMetricsBestValue_Bv11_CompleteTwoWayTieHighlightsBoth()
    {
        var rooms = new[]
        {
            Room("A", estimatedMonthlyCostPerM2Vnd: 112_000),
            Room("B", estimatedMonthlyCostPerM2Vnd: 112_000),
            Room("C", estimatedMonthlyCostPerM2Vnd: 125_000)
        };

        var result = CompareOracle.EvaluateValueMetricsBestValue(rooms);

        Assert.That(
            result.WinningRoomIds(CompareValueMetricRow.EstimatedMonthlyCostPerM2, rooms),
            Is.EqualTo(new[] { "A", "B" }));
    }

    [Test]
    public void EvaluateValueMetricsBestValue_Bv12_OnlyAvailableRoomsCanWin()
    {
        var rooms = new[]
        {
            Room("avail-1", rentPerM2Vnd: 80_000, estimatedMonthlyCostPerM2Vnd: 100_000, estimatedMoveInCostVnd: 3_000_000),
            Room("avail-2", rentPerM2Vnd: 90_000, estimatedMonthlyCostPerM2Vnd: 110_000, estimatedMoveInCostVnd: 3_200_000),
            Room("rented", status: ListingStatus.Rented, rentPerM2Vnd: 10_000, estimatedMonthlyCostPerM2Vnd: 10_000, estimatedMoveInCostVnd: 100_000),
            Room("unpublished", status: ListingStatus.Unpublished, rentPerM2Vnd: 20_000, estimatedMonthlyCostPerM2Vnd: 20_000, estimatedMoveInCostVnd: 200_000),
            Room("suspended", status: ListingStatus.Suspended, rentPerM2Vnd: 30_000, estimatedMonthlyCostPerM2Vnd: 30_000, estimatedMoveInCostVnd: 300_000)
        };

        var result = CompareOracle.EvaluateValueMetricsBestValue(rooms);

        Assert.Multiple(() =>
        {
            Assert.That(result.WinningRoomIds(CompareValueMetricRow.RentPerM2, rooms), Is.EqualTo(new[] { "avail-1" }));
            Assert.That(result.WinningRoomIds(CompareValueMetricRow.EstimatedMonthlyCostPerM2, rooms), Is.EqualTo(new[] { "avail-1" }));
            Assert.That(result.WinningRoomIds(CompareValueMetricRow.EstimatedMoveInCost, rooms), Is.EqualTo(new[] { "avail-1" }));
        });
    }

    [Test]
    public void EvaluateValueMetricsBestValue_Bv13_PermutationsKeepSameWinningRoomIds()
    {
        var roomA = Room("A", rentPerM2Vnd: 80_000, estimatedMonthlyCostPerM2Vnd: 130_000, estimatedMoveInCostVnd: 3_000_000);
        var roomB = Room("B", rentPerM2Vnd: 90_000, estimatedMonthlyCostPerM2Vnd: 100_000, estimatedMoveInCostVnd: 2_800_000);
        var roomC = Room("C", rentPerM2Vnd: 100_000, estimatedMonthlyCostPerM2Vnd: 120_000, estimatedMoveInCostVnd: 2_400_000);

        var permutations = new[]
        {
            new[] { roomA, roomB, roomC },
            new[] { roomC, roomA, roomB },
            new[] { roomB, roomC, roomA }
        };

        foreach (var rooms in permutations)
        {
            var result = CompareOracle.EvaluateValueMetricsBestValue(rooms);

            Assert.Multiple(() =>
            {
                Assert.That(result.WinningRoomIds(CompareValueMetricRow.RentPerM2, rooms), Is.EqualTo(new[] { "A" }));
                Assert.That(result.WinningRoomIds(CompareValueMetricRow.EstimatedMonthlyCostPerM2, rooms), Is.EqualTo(new[] { "B" }));
                Assert.That(result.WinningRoomIds(CompareValueMetricRow.EstimatedMoveInCost, rooms), Is.EqualTo(new[] { "C" }));
            });
        }
    }

    [Test]
    public void EvaluateValueMetricsBestValue_Bv14_NullValuesDoNotCompete()
    {
        var twoNonNull = new[]
        {
            Room("A", rentPerM2Vnd: null),
            Room("B", rentPerM2Vnd: 80_000),
            Room("C", rentPerM2Vnd: 100_000)
        };
        var oneNonNull = new[]
        {
            Room("A", rentPerM2Vnd: null),
            Room("B", rentPerM2Vnd: 80_000),
            Room("C", rentPerM2Vnd: null)
        };

        var resultTwo = CompareOracle.EvaluateValueMetricsBestValue(twoNonNull);
        var resultOne = CompareOracle.EvaluateValueMetricsBestValue(oneNonNull);

        Assert.Multiple(() =>
        {
            Assert.That(
                resultTwo.WinningRoomIds(CompareValueMetricRow.RentPerM2, twoNonNull),
                Is.EqualTo(new[] { "B" }));
            Assert.That(resultOne.WinningColumns(CompareValueMetricRow.RentPerM2), Is.Empty);
        });
    }
}
