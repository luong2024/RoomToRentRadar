using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Domain.ValueObjects;

/// <summary>
/// Decomposition of the BR-LST-03 estimated monthly cost (BR-CPR-04): <c>null</c> means the fee is
/// undeclared, <c>0</c> means it is free or <c>Included</c>. Used by the value-based comparison metrics.
/// </summary>
public sealed record MonthlyCostBreakdown(
    long MonthlyRentVnd,
    long? ElectricityPriceVndPerKwh,
    long AssumedElectricityKwh,
    long? EstimatedElectricityVnd,
    long? WaterPriceVnd,
    WaterPriceUnit WaterPriceUnit,
    long AssumedWaterCubicMeters,
    long? EstimatedWaterVnd,
    long? InternetFeeVnd,
    long? ParkingFeeVnd,
    string? OtherFeesNote,
    bool HasOtherFeesNote,
    bool IsUtilityPricingComplete,
    long EstimatedMonthlyTotalVnd
);
