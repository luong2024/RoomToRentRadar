using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Application.UseCases.RentalCostEstimates;

public sealed class GetMyRentalCostEstimatesUseCase : IGetMyRentalCostEstimatesUseCase
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 50;

    private readonly IRentalCostEstimateRepository _repository;

    public GetMyRentalCostEstimatesUseCase(IRentalCostEstimateRepository repository)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    }

    public async Task<RentalCostEstimateListResultDto> ExecuteAsync(
        Guid tenantId,
        int? pageSize = null,
        string? continuationToken = null,
        CancellationToken cancellationToken = default)
    {
        if (tenantId == Guid.Empty)
        {
            throw new RequestValidationException("tenantId", "Tenant identifier cannot be empty.");
        }

        var resolvedPageSize = pageSize ?? DefaultPageSize;
        if (resolvedPageSize < 1 || resolvedPageSize > MaxPageSize)
        {
            throw new RequestValidationException(
                "pageSize",
                $"pageSize must be between 1 and {MaxPageSize}.");
        }

        var normalizedToken = string.IsNullOrWhiteSpace(continuationToken)
            ? null
            : continuationToken.Trim();

        var page = await _repository.GetPageByTenantIdAsync(
            tenantId,
            resolvedPageSize,
            normalizedToken,
            cancellationToken);

        var items = page.Items
            .Select(RentalCostEstimateMapper.ToDto)
            .ToList();

        return new RentalCostEstimateListResultDto(
            Items: items,
            TotalCount: page.TotalCount,
            ContinuationToken: page.ContinuationToken,
            HasMore: page.HasMore);
    }
}
