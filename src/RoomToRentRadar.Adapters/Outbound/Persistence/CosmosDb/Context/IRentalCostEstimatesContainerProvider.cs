using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;

/// <summary>
/// Isolated container accessor for US17 rental cost estimates so existing ICosmosDbContext
/// test doubles in other features remain untouched.
/// </summary>
public interface IRentalCostEstimatesContainerProvider
{
    ICosmosContainer<RentalCostEstimateDocument> RentalCostEstimates { get; }

    Task EnsureRentalCostEstimatesContainerAsync(CancellationToken cancellationToken = default);
}
