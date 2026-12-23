using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.Ports.Outbound;

public sealed record RentalCostEstimatePage(
    IReadOnlyList<RentalCostEstimate> Items,
    int TotalCount,
    string? ContinuationToken,
    bool HasMore);

public interface IRentalCostEstimateRepository
{
    Task<RentalCostEstimate> CreateAsync(
        RentalCostEstimate estimate,
        CancellationToken cancellationToken = default);

    Task<RentalCostEstimate> CreateWithQuotaAsync(
        RentalCostEstimate estimate,
        int maxEstimatesPerTenant,
        CancellationToken cancellationToken = default);

    Task<int> CountByTenantIdAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RentalCostEstimate>> GetByTenantIdAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default);

    Task<RentalCostEstimatePage> GetPageByTenantIdAsync(
        Guid tenantId,
        int pageSize,
        string? continuationToken = null,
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
