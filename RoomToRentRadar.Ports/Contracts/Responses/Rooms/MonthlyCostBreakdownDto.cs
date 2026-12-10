namespace RoomToRentRadar.Ports.Contracts.Responses.Rooms;

using RoomToRentRadar.Domain.Enums;

/// <summary>
/// Matches <c>MonthlyCostBreakdownDto</c> in <c>docs/api/openapi.yaml</c> 1:1: the single <c>BR-LST-03</c>
/// estimate formula decomposed per component, preserving <c>null</c> for undeclared utility fees versus
/// <c>0</c> for free or <c>Included</c> utilities, plus the utility-pricing completeness flag (BR-CPR-04).
/// </summary>
public sealed record MonthlyCostBreakdownDto(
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
