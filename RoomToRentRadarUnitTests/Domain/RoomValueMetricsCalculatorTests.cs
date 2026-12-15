using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Services;

namespace RoomToRentRadarUnitTests.Domain;

[TestFixture]
public class RoomValueMetricsCalculatorTests
{
    // ---------- CalculatePerSquareMeterVnd ----------

    [TestCase(2_500_000L, 25d, 100_000L)]
    [TestCase(2_800_000L, 35d, 80_000L)]
    [TestCase(3_000_000L, 25d, 120_000L)]
    public void CalculatePerSquareMeterVnd_ExactDivision_ReturnsWholeVndPerM2(long amountVnd, double areaM2, long expected)
    {
        var result = RoomValueMetricsCalculator.CalculatePerSquareMeterVnd(amountVnd, areaM2);

        Assert.That(result, Is.EqualTo(expected));
    }

    [TestCase(1_500_000L, 18d, 83_333L)]   // 83,333.33 -> below halfway
    [TestCase(4_000_000L, 35d, 114_286L)]  // 114,285.71 -> AwayFromZero rounds up
    [TestCase(100_005L, 10d, 10_001L)]     // exact .5 midpoint -> AwayFromZero rounds up
    public void CalculatePerSquareMeterVnd_FractionalDivision_RoundsAwayFromZeroToWholeVnd(long amountVnd, double areaM2, long expected)
    {
        var result = RoomValueMetricsCalculator.CalculatePerSquareMeterVnd(amountVnd, areaM2);

        Assert.That(result, Is.EqualTo(expected));
    }

    [TestCase(2_500_000L, 0d)]
    [TestCase(2_500_000L, -10d)]
    [TestCase(2_500_000L, double.NaN)]
    [TestCase(2_500_000L, double.PositiveInfinity)]
    [TestCase(2_500_000L, double.NegativeInfinity)]
    [TestCase(-1L, 25d)]
    [TestCase(2_500_000L, double.MaxValue)] // beyond decimal range -> conversion overflow
    [TestCase(2_500_000L, 1e-300)]          // underflows to decimal zero
    public void CalculatePerSquareMeterVnd_InvalidAreaOrNegativeAmount_ReturnsNullWithoutThrowing(long amountVnd, double areaM2)
    {
        long? result = null;

        Assert.DoesNotThrow(() => result = RoomValueMetricsCalculator.CalculatePerSquareMeterVnd(amountVnd, areaM2));
        Assert.That(result, Is.Null);
    }

    [TestCase(long.MaxValue, 0.5d)]
    [TestCase(long.MaxValue, 0.01d)]
    public void CalculatePerSquareMeterVnd_QuotientExceedsLongMaxValue_ReturnsNull(long amountVnd, double areaM2)
    {
        var result = RoomValueMetricsCalculator.CalculatePerSquareMeterVnd(amountVnd, areaM2);

        Assert.That(result, Is.Null);
    }

    [TestCase(0L, 20d, 0L)]
    [TestCase(2_500_000L, 17.5d, 142_857L)]
    public void CalculatePerSquareMeterVnd_ZeroAmountAndFractionalArea_ReturnsExpectedWholeVnd(long amountVnd, double areaM2, long expected)
    {
        var result = RoomValueMetricsCalculator.CalculatePerSquareMeterVnd(amountVnd, areaM2);

        Assert.That(result, Is.EqualTo(expected));
    }

    [TestCase(100_005L, 10d, 10_001L)]
    [TestCase(100_015L, 10d, 10_002L)]
    [TestCase(1_000_004L, 10d, 100_000L)]
    [TestCase(1_999_999L, 20d, 100_000L)]
    [TestCase(1_999_989L, 20d, 99_999L)]
    public void CalculatePerSquareMeterVnd_MidpointParityAndNearMidpoint_UsesAwayFromZeroNotToEven(long amountVnd, double areaM2, long expected)
    {
        var result = RoomValueMetricsCalculator.CalculatePerSquareMeterVnd(amountVnd, areaM2);

        Assert.That(result, Is.EqualTo(expected));
    }

    // ---------- CalculateEstimatedMoveInCostVnd ----------

    [TestCase(1_200_000L, 0L, 1_200_000L)]
    [TestCase(1_500_000L, 4_500_000L, 6_000_000L)] // deposit = 3x rent (BR-LST-01 max)
    [TestCase(0L, 0L, 0L)]
    public void CalculateEstimatedMoveInCostVnd_NonNegativeInputs_ReturnsRentPlusDeposit(long monthlyRentVnd, long depositVnd, long expected)
    {
        var result = RoomValueMetricsCalculator.CalculateEstimatedMoveInCostVnd(monthlyRentVnd, depositVnd);

        Assert.That(result, Is.EqualTo(expected));
    }

    [TestCase(-1L, 0L)]
    [TestCase(1_200_000L, -1L)]
    [TestCase(-1L, -1L)]
    public void CalculateEstimatedMoveInCostVnd_NegativeInput_ReturnsNull(long monthlyRentVnd, long depositVnd)
    {
        var result = RoomValueMetricsCalculator.CalculateEstimatedMoveInCostVnd(monthlyRentVnd, depositVnd);

        Assert.That(result, Is.Null);
    }

    [Test]
    public void CalculateEstimatedMoveInCostVnd_Overflow_ReturnsNull()
    {
        var result = RoomValueMetricsCalculator.CalculateEstimatedMoveInCostVnd(long.MaxValue, 1L);

        Assert.That(result, Is.Null);
    }

    // ---------- Breakdown: null vs 0 vs Included ----------

    [Test]
    public void Calculate_AllUtilitiesUndeclared_PreservesNullsAndCompletenessFalse()
    {
        var metrics = RoomValueMetricsCalculator.Calculate(
            monthlyRentVnd: 2_000_000L,
            depositVnd: 1_000_000L,
            areaM2: 20d,
            electricityPriceVndPerKwh: null,
            waterPriceVnd: null,
            waterPriceUnit: WaterPriceUnit.PerCubicMeter,
            internetFeeVnd: null,
            parkingFeeVnd: null,
            otherFeesNote: null);

        Assert.Multiple(() =>
        {
            Assert.That(metrics.MonthlyCostBreakdown.ElectricityPriceVndPerKwh, Is.Null);
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedElectricityVnd, Is.Null);
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedWaterVnd, Is.Null);
            Assert.That(metrics.MonthlyCostBreakdown.InternetFeeVnd, Is.Null);
            Assert.That(metrics.MonthlyCostBreakdown.ParkingFeeVnd, Is.Null);
            Assert.That(metrics.MonthlyCostBreakdown.IsUtilityPricingComplete, Is.False);
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedMonthlyTotalVnd, Is.EqualTo(2_000_000L));
            Assert.That(metrics.EstimatedMonthlyCostPerM2Vnd, Is.EqualTo(100_000L));
        });
    }

    [Test]
    public void Calculate_AllUtilitiesDeclaredAsZero_ReturnsZerosAndCompletenessTrue()
    {
        var metrics = RoomValueMetricsCalculator.Calculate(
            monthlyRentVnd: 2_000_000L,
            depositVnd: 2_000_000L,
            areaM2: 20d,
            electricityPriceVndPerKwh: 0L,
            waterPriceVnd: 0L,
            waterPriceUnit: WaterPriceUnit.PerCubicMeter,
            internetFeeVnd: 0L,
            parkingFeeVnd: 0L,
            otherFeesNote: null);

        Assert.Multiple(() =>
        {
            Assert.That(metrics.MonthlyCostBreakdown.ElectricityPriceVndPerKwh, Is.EqualTo(0L));
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedElectricityVnd, Is.EqualTo(0L));
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedWaterVnd, Is.EqualTo(0L));
            Assert.That(metrics.MonthlyCostBreakdown.IsUtilityPricingComplete, Is.True);
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedMonthlyTotalVnd, Is.EqualTo(2_000_000L));
        });
    }

    [Test]
    public void Calculate_OnlyElectricityPriceMissing_IncompleteAndElectricityEstimateNull()
    {
        var metrics = RoomValueMetricsCalculator.Calculate(
            monthlyRentVnd: 2_000_000L,
            depositVnd: 1_000_000L,
            areaM2: 20d,
            electricityPriceVndPerKwh: null,
            waterPriceVnd: 25_000L,
            waterPriceUnit: WaterPriceUnit.PerCubicMeter,
            internetFeeVnd: 100_000L,
            parkingFeeVnd: 50_000L,
            otherFeesNote: null);

        Assert.Multiple(() =>
        {
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedElectricityVnd, Is.Null);
            Assert.That(metrics.MonthlyCostBreakdown.IsUtilityPricingComplete, Is.False);
        });
    }

    [TestCase(WaterPriceUnit.PerCubicMeter)]
    [TestCase(WaterPriceUnit.PerPerson)]
    public void Calculate_OnlyWaterPriceMissing_IncompleteAndWaterEstimateNull(WaterPriceUnit waterPriceUnit)
    {
        var metrics = RoomValueMetricsCalculator.Calculate(
            monthlyRentVnd: 2_000_000L,
            depositVnd: 1_000_000L,
            areaM2: 20d,
            electricityPriceVndPerKwh: 3_500L,
            waterPriceVnd: null,
            waterPriceUnit: waterPriceUnit,
            internetFeeVnd: 100_000L,
            parkingFeeVnd: 50_000L,
            otherFeesNote: null);

        Assert.Multiple(() =>
        {
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedWaterVnd, Is.Null);
            Assert.That(metrics.MonthlyCostBreakdown.IsUtilityPricingComplete, Is.False);
        });
    }

    [Test]
    public void Calculate_OnlyInternetFeeMissing_IncompleteAndInternetFeeNull()
    {
        var metrics = RoomValueMetricsCalculator.Calculate(
            monthlyRentVnd: 2_000_000L,
            depositVnd: 1_000_000L,
            areaM2: 20d,
            electricityPriceVndPerKwh: 3_500L,
            waterPriceVnd: 25_000L,
            waterPriceUnit: WaterPriceUnit.PerCubicMeter,
            internetFeeVnd: null,
            parkingFeeVnd: 50_000L,
            otherFeesNote: null);

        Assert.Multiple(() =>
        {
            Assert.That(metrics.MonthlyCostBreakdown.InternetFeeVnd, Is.Null);
            Assert.That(metrics.MonthlyCostBreakdown.IsUtilityPricingComplete, Is.False);
        });
    }

    [Test]
    public void Calculate_OnlyParkingFeeMissing_IncompleteAndParkingFeeNull()
    {
        var metrics = RoomValueMetricsCalculator.Calculate(
            monthlyRentVnd: 2_000_000L,
            depositVnd: 1_000_000L,
            areaM2: 20d,
            electricityPriceVndPerKwh: 3_500L,
            waterPriceVnd: 25_000L,
            waterPriceUnit: WaterPriceUnit.PerCubicMeter,
            internetFeeVnd: 100_000L,
            parkingFeeVnd: null,
            otherFeesNote: null);

        Assert.Multiple(() =>
        {
            Assert.That(metrics.MonthlyCostBreakdown.ParkingFeeVnd, Is.Null);
            Assert.That(metrics.MonthlyCostBreakdown.IsUtilityPricingComplete, Is.False);
        });
    }

    [Test]
    public void Calculate_WaterIncludedWithNullPrice_AddsZeroWaterAndCompletenessTrue()
    {
        var metrics = RoomValueMetricsCalculator.Calculate(
            monthlyRentVnd: 2_000_000L,
            depositVnd: 2_000_000L,
            areaM2: 20d,
            electricityPriceVndPerKwh: 3_500L,
            waterPriceVnd: null,
            waterPriceUnit: WaterPriceUnit.Included,
            internetFeeVnd: 100_000L,
            parkingFeeVnd: 0L,
            otherFeesNote: null);

        Assert.Multiple(() =>
        {
            Assert.That(metrics.MonthlyCostBreakdown.WaterPriceVnd, Is.Null);
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedWaterVnd, Is.EqualTo(0L));
            Assert.That(metrics.MonthlyCostBreakdown.IsUtilityPricingComplete, Is.True);
            // 2,000,000 + 350,000 + 0 + 100,000 + 0
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedMonthlyTotalVnd, Is.EqualTo(2_450_000L));
        });
    }

    [Test]
    public void Calculate_WaterIncludedWithPositivePrice_ExcludesWaterFromTotal()
    {
        var metrics = RoomValueMetricsCalculator.Calculate(
            monthlyRentVnd: 2_000_000L,
            depositVnd: 2_000_000L,
            areaM2: 20d,
            electricityPriceVndPerKwh: 3_500L,
            waterPriceVnd: 100_000L,
            waterPriceUnit: WaterPriceUnit.Included,
            internetFeeVnd: 100_000L,
            parkingFeeVnd: 0L,
            otherFeesNote: null);

        Assert.Multiple(() =>
        {
            Assert.That(metrics.MonthlyCostBreakdown.WaterPriceVnd, Is.EqualTo(100_000L));
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedWaterVnd, Is.EqualTo(0L));
            Assert.That(metrics.MonthlyCostBreakdown.IsUtilityPricingComplete, Is.True);
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedMonthlyTotalVnd, Is.EqualTo(2_450_000L));
        });
    }

    [Test]
    public void Calculate_WaterPerPerson_ChargesSinglePersonFee()
    {
        var metrics = RoomValueMetricsCalculator.Calculate(
            monthlyRentVnd: 1_200_000L,
            depositVnd: 0L,
            areaM2: 15d,
            electricityPriceVndPerKwh: null,
            waterPriceVnd: 50_000L,
            waterPriceUnit: WaterPriceUnit.PerPerson,
            internetFeeVnd: null,
            parkingFeeVnd: null,
            otherFeesNote: null);

        Assert.Multiple(() =>
        {
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedWaterVnd, Is.EqualTo(50_000L));
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedMonthlyTotalVnd, Is.EqualTo(1_250_000L));
        });
    }

    [Test]
    public void Calculate_WaterPerCubicMeter_ChargesFourCubicMeters()
    {
        var metrics = RoomValueMetricsCalculator.Calculate(
            monthlyRentVnd: 2_000_000L,
            depositVnd: 0L,
            areaM2: 20d,
            electricityPriceVndPerKwh: null,
            waterPriceVnd: 25_000L,
            waterPriceUnit: WaterPriceUnit.PerCubicMeter,
            internetFeeVnd: null,
            parkingFeeVnd: null,
            otherFeesNote: null);

        Assert.Multiple(() =>
        {
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedWaterVnd, Is.EqualTo(100_000L));
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedMonthlyTotalVnd, Is.EqualTo(2_100_000L));
        });
    }

    [Test]
    public void Calculate_UndefinedWaterUnit_FallsBackToPerCubicMeterBranch()
    {
        var metrics = RoomValueMetricsCalculator.Calculate(
            monthlyRentVnd: 2_000_000L,
            depositVnd: 0L,
            areaM2: 20d,
            electricityPriceVndPerKwh: null,
            waterPriceVnd: 25_000L,
            waterPriceUnit: (WaterPriceUnit)99,
            internetFeeVnd: null,
            parkingFeeVnd: null,
            otherFeesNote: null);

        Assert.Multiple(() =>
        {
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedWaterVnd, Is.EqualTo(100_000L));
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedMonthlyTotalVnd, Is.EqualTo(2_100_000L));
        });
    }

    // ---------- otherFeesNote ----------

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void Calculate_NullOrWhitespaceOtherFeesNote_ReturnsNullAndHasOtherFeesNoteFalse(string? otherFeesNote)
    {
        var metrics = RoomValueMetricsCalculator.Calculate(
            monthlyRentVnd: 1_200_000L,
            depositVnd: 1_200_000L,
            areaM2: 15d,
            electricityPriceVndPerKwh: 3_500L,
            waterPriceVnd: 50_000L,
            waterPriceUnit: WaterPriceUnit.PerPerson,
            internetFeeVnd: 80_000L,
            parkingFeeVnd: 0L,
            otherFeesNote: otherFeesNote);

        Assert.Multiple(() =>
        {
            Assert.That(metrics.MonthlyCostBreakdown.OtherFeesNote, Is.Null);
            Assert.That(metrics.MonthlyCostBreakdown.HasOtherFeesNote, Is.False);
        });
    }

    [Test]
    public void Calculate_PaddedOtherFeesNote_TrimsValueKeepsFlagAndExcludesNoteFromTotal()
    {
        var withoutNote = RoomValueMetricsCalculator.Calculate(
            monthlyRentVnd: 1_200_000L,
            depositVnd: 1_200_000L,
            areaM2: 15d,
            electricityPriceVndPerKwh: 3_500L,
            waterPriceVnd: 50_000L,
            waterPriceUnit: WaterPriceUnit.PerPerson,
            internetFeeVnd: 80_000L,
            parkingFeeVnd: 0L,
            otherFeesNote: null);

        var withNote = RoomValueMetricsCalculator.Calculate(
            monthlyRentVnd: 1_200_000L,
            depositVnd: 1_200_000L,
            areaM2: 15d,
            electricityPriceVndPerKwh: 3_500L,
            waterPriceVnd: 50_000L,
            waterPriceUnit: WaterPriceUnit.PerPerson,
            internetFeeVnd: 80_000L,
            parkingFeeVnd: 0L,
            otherFeesNote: "  Rác 20.000 đ/tháng  ");

        Assert.Multiple(() =>
        {
            Assert.That(withNote.MonthlyCostBreakdown.OtherFeesNote, Is.EqualTo("Rác 20.000 đ/tháng"));
            Assert.That(withNote.MonthlyCostBreakdown.HasOtherFeesNote, Is.True);
            // The note is informational only: it must never change the BR-LST-03 total.
            Assert.That(
                withNote.MonthlyCostBreakdown.EstimatedMonthlyTotalVnd,
                Is.EqualTo(withoutNote.MonthlyCostBreakdown.EstimatedMonthlyTotalVnd));
            Assert.That(withNote.EstimatedMonthlyCostPerM2Vnd, Is.EqualTo(withoutNote.EstimatedMonthlyCostPerM2Vnd));
        });
    }

    // ---------- Golden seed fixtures (BR-CPR-04) ----------

    [Test]
    public void Calculate_ThaoNguyenFixture_ReturnsGoldenValueMetrics()
    {
        var metrics = RoomValueMetricsCalculator.Calculate(
            monthlyRentVnd: 1_200_000L,
            depositVnd: 1_200_000L,
            areaM2: 15d,
            electricityPriceVndPerKwh: 3_500L,
            waterPriceVnd: 50_000L,
            waterPriceUnit: WaterPriceUnit.PerPerson,
            internetFeeVnd: 80_000L,
            parkingFeeVnd: 0L,
            otherFeesNote: "Điện nước tính theo đồng hồ riêng");

        Assert.Multiple(() =>
        {
            Assert.That(metrics.RentPerM2Vnd, Is.EqualTo(80_000L));
            Assert.That(metrics.EstimatedMonthlyCostPerM2Vnd, Is.EqualTo(112_000L));
            Assert.That(metrics.EstimatedMoveInCostVnd, Is.EqualTo(2_400_000L));
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedMonthlyTotalVnd, Is.EqualTo(1_680_000L));
            Assert.That(metrics.MonthlyCostBreakdown.IsUtilityPricingComplete, Is.True);
            Assert.That(metrics.MonthlyCostBreakdown.HasOtherFeesNote, Is.True);
        });
    }

    [Test]
    public void Calculate_Z115Fixture_ReturnsGoldenValueMetrics()
    {
        var metrics = RoomValueMetricsCalculator.Calculate(
            monthlyRentVnd: 1_500_000L,
            depositVnd: 1_500_000L,
            areaM2: 18d,
            electricityPriceVndPerKwh: 3_500L,
            waterPriceVnd: 60_000L,
            waterPriceUnit: WaterPriceUnit.PerPerson,
            internetFeeVnd: 100_000L,
            parkingFeeVnd: 50_000L,
            otherFeesNote: "Rác 20.000 đ/tháng");

        Assert.Multiple(() =>
        {
            Assert.That(metrics.RentPerM2Vnd, Is.EqualTo(83_333L));
            Assert.That(metrics.EstimatedMonthlyCostPerM2Vnd, Is.EqualTo(114_444L));
            Assert.That(metrics.EstimatedMoveInCostVnd, Is.EqualTo(3_000_000L));
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedMonthlyTotalVnd, Is.EqualTo(2_060_000L));
            Assert.That(metrics.MonthlyCostBreakdown.IsUtilityPricingComplete, Is.True);
            Assert.That(metrics.MonthlyCostBreakdown.HasOtherFeesNote, Is.True);
        });
    }

    [Test]
    public void Calculate_ThinhDanFixture_ReturnsGoldenValueMetrics()
    {
        var metrics = RoomValueMetricsCalculator.Calculate(
            monthlyRentVnd: 3_500_000L,
            depositVnd: 3_500_000L,
            areaM2: 35d,
            electricityPriceVndPerKwh: 4_000L,
            waterPriceVnd: 100_000L,
            waterPriceUnit: WaterPriceUnit.Included,
            internetFeeVnd: 0L,
            parkingFeeVnd: 100_000L,
            otherFeesNote: null);

        Assert.Multiple(() =>
        {
            Assert.That(metrics.RentPerM2Vnd, Is.EqualTo(100_000L));
            Assert.That(metrics.EstimatedMonthlyCostPerM2Vnd, Is.EqualTo(114_286L));
            Assert.That(metrics.EstimatedMoveInCostVnd, Is.EqualTo(7_000_000L));
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedWaterVnd, Is.EqualTo(0L));
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedMonthlyTotalVnd, Is.EqualTo(4_000_000L));
            Assert.That(metrics.MonthlyCostBreakdown.IsUtilityPricingComplete, Is.True);
            Assert.That(metrics.MonthlyCostBreakdown.HasOtherFeesNote, Is.False);
        });
    }

    [Test]
    public void Calculate_FullFeesGoldenFixture_ReturnsAllBreakdownFieldsAndMetrics()
    {
        var metrics = RoomValueMetricsCalculator.Calculate(
            monthlyRentVnd: 2_500_000L,
            depositVnd: 1_000_000L,
            areaM2: 25d,
            electricityPriceVndPerKwh: 3_000L,
            waterPriceVnd: 20_000L,
            waterPriceUnit: WaterPriceUnit.PerCubicMeter,
            internetFeeVnd: 100_000L,
            parkingFeeVnd: 50_000L,
            otherFeesNote: null);

        Assert.Multiple(() =>
        {
            Assert.That(metrics.RentPerM2Vnd, Is.EqualTo(100_000L));
            Assert.That(metrics.EstimatedMonthlyCostPerM2Vnd, Is.EqualTo(121_200L));
            Assert.That(metrics.EstimatedMoveInCostVnd, Is.EqualTo(3_500_000L));

            Assert.That(metrics.MonthlyCostBreakdown.MonthlyRentVnd, Is.EqualTo(2_500_000L));
            Assert.That(metrics.MonthlyCostBreakdown.ElectricityPriceVndPerKwh, Is.EqualTo(3_000L));
            Assert.That(metrics.MonthlyCostBreakdown.AssumedElectricityKwh, Is.EqualTo(100L));
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedElectricityVnd, Is.EqualTo(300_000L));
            Assert.That(metrics.MonthlyCostBreakdown.WaterPriceVnd, Is.EqualTo(20_000L));
            Assert.That(metrics.MonthlyCostBreakdown.WaterPriceUnit, Is.EqualTo(WaterPriceUnit.PerCubicMeter));
            Assert.That(metrics.MonthlyCostBreakdown.AssumedWaterCubicMeters, Is.EqualTo(4L));
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedWaterVnd, Is.EqualTo(80_000L));
            Assert.That(metrics.MonthlyCostBreakdown.InternetFeeVnd, Is.EqualTo(100_000L));
            Assert.That(metrics.MonthlyCostBreakdown.ParkingFeeVnd, Is.EqualTo(50_000L));
            Assert.That(metrics.MonthlyCostBreakdown.OtherFeesNote, Is.Null);
            Assert.That(metrics.MonthlyCostBreakdown.HasOtherFeesNote, Is.False);
            Assert.That(metrics.MonthlyCostBreakdown.IsUtilityPricingComplete, Is.True);
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedMonthlyTotalVnd, Is.EqualTo(3_030_000L));
        });
    }

    [Test]
    public void Calculate_UndeclaredVersusFreeGoldenFixture_PreservesNullsZerosAndNote()
    {
        var metrics = RoomValueMetricsCalculator.Calculate(
            monthlyRentVnd: 2_000_000L,
            depositVnd: 0L,
            areaM2: 20d,
            electricityPriceVndPerKwh: null,
            waterPriceVnd: null,
            waterPriceUnit: WaterPriceUnit.Included,
            internetFeeVnd: null,
            parkingFeeVnd: 0L,
            otherFeesNote: "Phí rác theo hợp đồng");

        Assert.Multiple(() =>
        {
            Assert.That(metrics.RentPerM2Vnd, Is.EqualTo(100_000L));
            Assert.That(metrics.EstimatedMonthlyCostPerM2Vnd, Is.EqualTo(100_000L));
            Assert.That(metrics.EstimatedMoveInCostVnd, Is.EqualTo(2_000_000L));

            Assert.That(metrics.MonthlyCostBreakdown.MonthlyRentVnd, Is.EqualTo(2_000_000L));
            Assert.That(metrics.MonthlyCostBreakdown.ElectricityPriceVndPerKwh, Is.Null);
            Assert.That(metrics.MonthlyCostBreakdown.AssumedElectricityKwh, Is.EqualTo(100L));
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedElectricityVnd, Is.Null);
            Assert.That(metrics.MonthlyCostBreakdown.WaterPriceVnd, Is.Null);
            Assert.That(metrics.MonthlyCostBreakdown.WaterPriceUnit, Is.EqualTo(WaterPriceUnit.Included));
            Assert.That(metrics.MonthlyCostBreakdown.AssumedWaterCubicMeters, Is.EqualTo(4L));
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedWaterVnd, Is.EqualTo(0L));
            Assert.That(metrics.MonthlyCostBreakdown.InternetFeeVnd, Is.Null);
            Assert.That(metrics.MonthlyCostBreakdown.ParkingFeeVnd, Is.EqualTo(0L));
            Assert.That(metrics.MonthlyCostBreakdown.OtherFeesNote, Is.EqualTo("Phí rác theo hợp đồng"));
            Assert.That(metrics.MonthlyCostBreakdown.HasOtherFeesNote, Is.True);
            Assert.That(metrics.MonthlyCostBreakdown.IsUtilityPricingComplete, Is.False);
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedMonthlyTotalVnd, Is.EqualTo(2_000_000L));
        });
    }

    [Test]
    public void Calculate_PerPersonWaterAndMidpointGoldenFixture_RoundsMetricsAndTotals()
    {
        var metrics = RoomValueMetricsCalculator.Calculate(
            monthlyRentVnd: 1_000_005L,
            depositVnd: 500_000L,
            areaM2: 10d,
            electricityPriceVndPerKwh: 0L,
            waterPriceVnd: 50_000L,
            waterPriceUnit: WaterPriceUnit.PerPerson,
            internetFeeVnd: 0L,
            parkingFeeVnd: 0L,
            otherFeesNote: null);

        Assert.Multiple(() =>
        {
            Assert.That(metrics.RentPerM2Vnd, Is.EqualTo(100_001L));
            Assert.That(metrics.EstimatedMonthlyCostPerM2Vnd, Is.EqualTo(105_001L));
            Assert.That(metrics.EstimatedMoveInCostVnd, Is.EqualTo(1_500_005L));

            Assert.That(metrics.MonthlyCostBreakdown.MonthlyRentVnd, Is.EqualTo(1_000_005L));
            Assert.That(metrics.MonthlyCostBreakdown.ElectricityPriceVndPerKwh, Is.EqualTo(0L));
            Assert.That(metrics.MonthlyCostBreakdown.AssumedElectricityKwh, Is.EqualTo(100L));
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedElectricityVnd, Is.EqualTo(0L));
            Assert.That(metrics.MonthlyCostBreakdown.WaterPriceVnd, Is.EqualTo(50_000L));
            Assert.That(metrics.MonthlyCostBreakdown.WaterPriceUnit, Is.EqualTo(WaterPriceUnit.PerPerson));
            Assert.That(metrics.MonthlyCostBreakdown.AssumedWaterCubicMeters, Is.EqualTo(4L));
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedWaterVnd, Is.EqualTo(50_000L));
            Assert.That(metrics.MonthlyCostBreakdown.InternetFeeVnd, Is.EqualTo(0L));
            Assert.That(metrics.MonthlyCostBreakdown.ParkingFeeVnd, Is.EqualTo(0L));
            Assert.That(metrics.MonthlyCostBreakdown.OtherFeesNote, Is.Null);
            Assert.That(metrics.MonthlyCostBreakdown.HasOtherFeesNote, Is.False);
            Assert.That(metrics.MonthlyCostBreakdown.IsUtilityPricingComplete, Is.True);
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedMonthlyTotalVnd, Is.EqualTo(1_050_005L));
        });
    }

    // ---------- Single BR-LST-03 formula ----------

    [Test]
    public void CalculateBreakdownTotal_MatchesEstimateMonthlyTotalVnd_SingleBrLst03Formula()
    {
        var fixtures = new[]
        {
            new
            {
                Rent = 1_200_000L,
                Electricity = (long?)3_500L,
                Water = (long?)50_000L,
                Unit = WaterPriceUnit.PerPerson,
                Internet = (long?)80_000L,
                Parking = (long?)0L
            },
            new
            {
                Rent = 1_500_000L,
                Electricity = (long?)3_500L,
                Water = (long?)60_000L,
                Unit = WaterPriceUnit.PerPerson,
                Internet = (long?)100_000L,
                Parking = (long?)50_000L
            },
            new
            {
                Rent = 3_500_000L,
                Electricity = (long?)4_000L,
                Water = (long?)100_000L,
                Unit = WaterPriceUnit.Included,
                Internet = (long?)0L,
                Parking = (long?)100_000L
            }
        };

        foreach (var fixture in fixtures)
        {
            var breakdown = MonthlyCostCalculator.CalculateBreakdown(
                fixture.Rent,
                fixture.Electricity,
                fixture.Water,
                fixture.Unit,
                fixture.Internet,
                fixture.Parking,
                otherFeesNote: null);

            var estimatedTotal = MonthlyCostCalculator.EstimateMonthlyTotalVnd(
                fixture.Rent,
                fixture.Electricity,
                fixture.Water,
                fixture.Unit,
                fixture.Internet,
                fixture.Parking);

            Assert.That(breakdown.EstimatedMonthlyTotalVnd, Is.EqualTo(estimatedTotal));
        }
    }
}
