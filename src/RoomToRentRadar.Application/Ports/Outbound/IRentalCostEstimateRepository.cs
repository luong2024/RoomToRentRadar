using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.Ports.Outbound;

public interface IRentalCostEstimateRepository
{
    Task<RentalCostEstimate> CreateAsync(
        RentalCostEstimate estimate,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RentalCostEstimate>> GetByTenantIdAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default);

    Task<RentalCostEstimate?> GetByIdAsync(
        Guid tenantId,
        Guid estimateId,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(
        Guid tenantId,
        Guid estimateId,
        CancellationToken cancellationToken = default);
}
