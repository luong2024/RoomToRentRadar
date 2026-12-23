using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.RentalCostEstimates;

public sealed class DeleteRentalCostEstimateUseCase : IDeleteRentalCostEstimateUseCase
{
    private readonly IRentalCostEstimateRepository _repository;

    public DeleteRentalCostEstimateUseCase(IRentalCostEstimateRepository repository)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    }

    public async Task ExecuteAsync(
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

        var deleted = await _repository.DeleteAsync(tenantId, parsedId, cancellationToken);
        if (!deleted)
        {
            throw new RentalCostEstimateNotFoundException(parsedId);
        }
    }
}
