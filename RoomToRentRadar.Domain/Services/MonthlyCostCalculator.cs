using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Domain.Services;

/// <summary>
/// Single pure-domain source of the BR-LST-03 estimated monthly room cost
/// (monthly rent + 100 kWh electricity + water (4 m³, 1 × per person, or 0 if included) + internet + parking).
/// It also returns the component breakdown consumed by the BR-CPR-04 value-based comparison metrics.
/// </summary>
public static class MonthlyCostCalculator
{
    public const long AssumedMonthlyElectricityKwh = 100L;
    public const long AssumedMonthlyWaterCubicMeters = 4L;

    public static long EstimateMonthlyTotalVnd(
        long monthlyRentVnd,
        long? electricityPriceVndPerKwh,
        long? waterPriceVnd,
        WaterPriceUnit waterPriceUnit,
        long? internetFeeVnd,
        long? parkingFeeVnd)
        => CalculateBreakdown(
                monthlyRentVnd,
                electricityPriceVndPerKwh,
                waterPriceVnd,
                waterPriceUnit,
                internetFeeVnd,
                parkingFeeVnd,
                otherFeesNote: null)
            .EstimatedMonthlyTotalVnd;

    /// <summary>
    /// Decomposes the BR-LST-03 estimate per component for the BR-CPR-04 value metrics:
    /// <c>null</c> means the fee is undeclared, <c>0</c> means it is free or <c>Included</c>.
    /// </summary>
    public static MonthlyCostBreakdown CalculateBreakdown(
        long monthlyRentVnd,
        long? electricityPriceVndPerKwh,
        long? waterPriceVnd,
        WaterPriceUnit waterPriceUnit,
        long? internetFeeVnd,
        long? parkingFeeVnd,
        string? otherFeesNote)
    {
        var note = string.IsNullOrWhiteSpace(otherFeesNote) ? null : otherFeesNote.Trim();

        long? estimatedElectricity = electricityPriceVndPerKwh.HasValue
            ? AssumedMonthlyElectricityKwh * electricityPriceVndPerKwh.Value
            : null;

        long? estimatedWater;
        if (waterPriceUnit == WaterPriceUnit.Included)
        {
            // Included water is declared but free: 0 even when no price is given (BR-CPR-04).
            estimatedWater = 0L;
        }
        else if (waterPriceVnd.HasValue)
        {
            // PerCubicMeter and any undefined unit keep the historical per-m³ branch (BR-LST-03).
            estimatedWater = waterPriceUnit == WaterPriceUnit.PerPerson
                ? waterPriceVnd.Value
                : AssumedMonthlyWaterCubicMeters * waterPriceVnd.Value;
        }
        else
        {
            estimatedWater = null;
        }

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

        return new MonthlyCostBreakdown(
            monthlyRentVnd,
            electricityPriceVndPerKwh,
            AssumedMonthlyElectricityKwh,
            estimatedElectricity,
            waterPriceVnd,
            waterPriceUnit,
            AssumedMonthlyWaterCubicMeters,
            estimatedWater,
            internetFeeVnd,
            parkingFeeVnd,
            note,
            note is not null,
            isUtilityPricingComplete,
            total);
    }
}
