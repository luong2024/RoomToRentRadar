using RoomToRentRadar.Application.DTOs;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;

public sealed record RentalCostCalculationRequest(
    decimal? MonthlyRent = null,
    decimal? ElectricityCost = null,
    decimal? WaterCost = null,
    decimal? InternetCost = null,
    decimal? ServiceFee = null,
    decimal? OtherMonthlyFee = null,
    decimal? SecurityDeposit = null,
    decimal? MovingFee = null,
    decimal? OtherUpfrontFee = null)
{
    public RentalCostCalculationCommand ToCommand() => new(
        MonthlyRent: MonthlyRent,
        ElectricityCost: ElectricityCost,
        WaterCost: WaterCost,
        InternetCost: InternetCost,
        ServiceFee: ServiceFee,
        OtherMonthlyFee: OtherMonthlyFee,
        SecurityDeposit: SecurityDeposit,
        MovingFee: MovingFee,
        OtherUpfrontFee: OtherUpfrontFee);
}

public sealed record CreateRentalCostEstimateRequest(
    decimal? MonthlyRent = null,
    decimal? ElectricityCost = null,
    decimal? WaterCost = null,
    decimal? InternetCost = null,
    decimal? ServiceFee = null,
    decimal? OtherMonthlyFee = null,
    decimal? SecurityDeposit = null,
    decimal? MovingFee = null,
    decimal? OtherUpfrontFee = null,
    string? Title = null,
    string? RoomId = null)
{
    public CreateRentalCostEstimateCommand ToCommand() => new(
        MonthlyRent: MonthlyRent,
        ElectricityCost: ElectricityCost,
        WaterCost: WaterCost,
        InternetCost: InternetCost,
        ServiceFee: ServiceFee,
        OtherMonthlyFee: OtherMonthlyFee,
        SecurityDeposit: SecurityDeposit,
        MovingFee: MovingFee,
        OtherUpfrontFee: OtherUpfrontFee,
        Title: Title,
        RoomId: RoomId);
}
