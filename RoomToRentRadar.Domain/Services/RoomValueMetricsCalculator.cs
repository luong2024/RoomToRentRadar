using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Domain.Services;

/// <summary>
/// Pure domain calculator for the BR-CPR-04 value-based comparison metrics: rent per m², estimated
/// monthly cost per m², estimated move-in cost and the monthly cost breakdown (single BR-LST-03 formula).
/// Deterministic: no culture, clock, random or IO dependencies.
/// </summary>
public static class RoomValueMetricsCalculator
{
    /// <summary>Rounds an amount to whole VND per m² (BR-CPR-04); returns <c>null</c> when the area is unusable.</summary>
    public static long? CalculatePerSquareMeterVnd(long amountVnd, double areaM2)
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

    /// <summary>First month's rent + deposit (BR-CPR-04); <c>null</c> when an input is negative or the sum overflows.</summary>
    public static long? CalculateEstimatedMoveInCostVnd(long monthlyRentVnd, long depositVnd)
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

    public static RoomValueMetrics Calculate(
        long monthlyRentVnd,
        long depositVnd,
        double areaM2,
        long? electricityPriceVndPerKwh,
        long? waterPriceVnd,
        WaterPriceUnit waterPriceUnit,
        long? internetFeeVnd,
        long? parkingFeeVnd,
        string? otherFeesNote)
    {
        var breakdown = MonthlyCostCalculator.CalculateBreakdown(
            monthlyRentVnd,
            electricityPriceVndPerKwh,
            waterPriceVnd,
            waterPriceUnit,
            internetFeeVnd,
            parkingFeeVnd,
            otherFeesNote);

        return new RoomValueMetrics(
            CalculatePerSquareMeterVnd(monthlyRentVnd, areaM2),
            CalculatePerSquareMeterVnd(breakdown.EstimatedMonthlyTotalVnd, areaM2),
            CalculateEstimatedMoveInCostVnd(monthlyRentVnd, depositVnd),
            breakdown);
    }
}
