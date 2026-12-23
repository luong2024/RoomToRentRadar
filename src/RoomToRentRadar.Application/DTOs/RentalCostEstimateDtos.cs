namespace RoomToRentRadar.Application.DTOs;

public sealed record RentalCostCalculationCommand(
    decimal? MonthlyRent = null,
    decimal? ElectricityCost = null,
    decimal? WaterCost = null,
    decimal? InternetCost = null,
    decimal? ServiceFee = null,
    decimal? OtherMonthlyFee = null,
    decimal? SecurityDeposit = null,
    decimal? MovingFee = null,
    decimal? OtherUpfrontFee = null);

public sealed record CreateRentalCostEstimateCommand(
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
    string? RoomId = null);

public sealed record RentalCostCalculationDto(
    decimal MonthlyRent,
    decimal ElectricityCost,
    decimal WaterCost,
    decimal InternetCost,
    decimal ServiceFee,
    decimal OtherMonthlyFee,
    decimal SecurityDeposit,
    decimal MovingFee,
    decimal OtherUpfrontFee,
    decimal TotalMonthlyCost,
    decimal TotalUpfrontCost);

public sealed record RentalCostEstimateDto(
    Guid Id,
    Guid TenantId,
    string? Title,
    string? RoomId,
    decimal MonthlyRent,
    decimal ElectricityCost,
    decimal WaterCost,
    decimal InternetCost,
    decimal ServiceFee,
    decimal OtherMonthlyFee,
    decimal SecurityDeposit,
    decimal MovingFee,
    decimal OtherUpfrontFee,
    decimal TotalMonthlyCost,
    decimal TotalUpfrontCost,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record RentalCostEstimateListResultDto(
    IReadOnlyList<RentalCostEstimateDto> Items,
    int TotalCount,
    string? ContinuationToken = null,
    bool HasMore = false);
