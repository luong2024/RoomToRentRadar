using RoomToRentRadar.Application.DTOs;

namespace RoomToRentRadar.Application.Ports.Inbound;

public interface ICalculateRentalCostUseCase
{
    RentalCostCalculationDto Execute(RentalCostCalculationCommand command);
}

public interface ICreateRentalCostEstimateUseCase
{
    Task<RentalCostEstimateDto> ExecuteAsync(
        Guid tenantId,
        CreateRentalCostEstimateCommand command,
        CancellationToken cancellationToken = default);
}

public interface IGetMyRentalCostEstimatesUseCase
{
    Task<RentalCostEstimateListResultDto> ExecuteAsync(
        Guid tenantId,
        int? pageSize = null,
        string? continuationToken = null,
        CancellationToken cancellationToken = default);
}

public interface IGetRentalCostEstimateByIdUseCase
{
    Task<RentalCostEstimateDto> ExecuteAsync(
        Guid tenantId,
        string estimateId,
        CancellationToken cancellationToken = default);
}

public interface IDeleteRentalCostEstimateUseCase
{
    Task ExecuteAsync(
        Guid tenantId,
        string estimateId,
        CancellationToken cancellationToken = default);
}
