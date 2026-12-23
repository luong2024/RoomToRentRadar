using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Application.UseCases.RentalCostEstimates;

public sealed class GetMyRentalCostEstimatesUseCase : IGetMyRentalCostEstimatesUseCase
{
    private readonly IRentalCostEstimateRepository _repository;

    public GetMyRentalCostEstimatesUseCase(IRentalCostEstimateRepository repository)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    }

    public async Task<RentalCostEstimateListResultDto> ExecuteAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        if (tenantId == Guid.Empty)
        {
            throw new RequestValidationException("tenantId", "Tenant identifier cannot be empty.");
        }

        var estimates = await _repository.GetByTenantIdAsync(tenantId, cancellationToken);
        var items = estimates
            .OrderByDescending(e => e.CreatedAt)
            .ThenBy(e => e.Id)
            .Select(RentalCostEstimateMapper.ToDto)
            .ToList();

        return new RentalCostEstimateListResultDto(items, items.Count);
    }
}
