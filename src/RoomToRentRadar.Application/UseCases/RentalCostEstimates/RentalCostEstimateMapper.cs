using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Application.UseCases.RentalCostEstimates;

internal static class RentalCostEstimateMapper
{
    public static RentalCostCalculationDto ToDto(RentalCostBreakdown breakdown)
    {
        ArgumentNullException.ThrowIfNull(breakdown);

        return new RentalCostCalculationDto(
            MonthlyRent: breakdown.MonthlyRent,
            ElectricityCost: breakdown.ElectricityCost,
            WaterCost: breakdown.WaterCost,
            InternetCost: breakdown.InternetCost,
            ServiceFee: breakdown.ServiceFee,
            OtherMonthlyFee: breakdown.OtherMonthlyFee,
            SecurityDeposit: breakdown.SecurityDeposit,
            MovingFee: breakdown.MovingFee,
            OtherUpfrontFee: breakdown.OtherUpfrontFee,
            TotalMonthlyCost: breakdown.TotalMonthlyCost,
            TotalUpfrontCost: breakdown.TotalUpfrontCost);
    }

    public static RentalCostEstimateDto ToDto(RentalCostEstimate estimate)
    {
        ArgumentNullException.ThrowIfNull(estimate);

        return new RentalCostEstimateDto(
            Id: estimate.Id,
            TenantId: estimate.TenantId,
            Title: estimate.Title,
            RoomId: estimate.RoomId,
            MonthlyRent: estimate.MonthlyRent,
            ElectricityCost: estimate.ElectricityCost,
            WaterCost: estimate.WaterCost,
            InternetCost: estimate.InternetCost,
            ServiceFee: estimate.ServiceFee,
            OtherMonthlyFee: estimate.OtherMonthlyFee,
            SecurityDeposit: estimate.SecurityDeposit,
            MovingFee: estimate.MovingFee,
            OtherUpfrontFee: estimate.OtherUpfrontFee,
            TotalMonthlyCost: estimate.TotalMonthlyCost,
            TotalUpfrontCost: estimate.TotalUpfrontCost,
            CreatedAt: estimate.CreatedAt,
            UpdatedAt: estimate.UpdatedAt);
    }
}
