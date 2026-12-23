using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Application.UseCases.RentalCostEstimates;

public sealed class CalculateRentalCostUseCase : ICalculateRentalCostUseCase
{
    public RentalCostCalculationDto Execute(RentalCostCalculationCommand command)
    {
        if (command is null)
        {
            throw new RequestValidationException("request", "Request body is required.");
        }

        var breakdown = RentalCostBreakdown.Calculate(
            monthlyRent: command.MonthlyRent,
            electricityCost: command.ElectricityCost,
            waterCost: command.WaterCost,
            internetCost: command.InternetCost,
            serviceFee: command.ServiceFee,
            otherMonthlyFee: command.OtherMonthlyFee,
            securityDeposit: command.SecurityDeposit,
            movingFee: command.MovingFee,
            otherUpfrontFee: command.OtherUpfrontFee);

        return RentalCostEstimateMapper.ToDto(breakdown);
    }
}
