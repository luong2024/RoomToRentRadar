using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.RentalCostEstimates;

public sealed class GetRentalCostEstimateByIdUseCase : IGetRentalCostEstimateByIdUseCase
{
    private readonly IRentalCostEstimateRepository _repository;

    public GetRentalCostEstimateByIdUseCase(IRentalCostEstimateRepository repository)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    }

    public async Task<RentalCostEstimateDto> ExecuteAsync(
        Guid tenantId,
        string estimateId,
        CancellationToken cancellationToken = default)
    {
        if (tenantId == Guid.Empty)
        {
            throw new RequestValidationException("tenantId", "Tenant identifier cannot be empty.");
        }

        if (string.IsNullOrWhiteSpace(estimateId))
        {
            throw new RequestValidationException("id", "Estimate identifier is required.");
        }

        var trimmedId = estimateId.Trim();
        if (!Guid.TryParse(trimmedId, out var parsedId) || parsedId == Guid.Empty)
        {
            throw new RentalCostEstimateNotFoundException(trimmedId);
        }

        var existing = await _repository.GetByIdAsync(tenantId, parsedId, cancellationToken);
        if (existing is null)
        {
            throw new RentalCostEstimateNotFoundException(parsedId);
        }

        return RentalCostEstimateMapper.ToDto(existing);
    }
}
