using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;

/// <summary>
/// Isolated Cosmos DB container accessor for US21 deposit transactions so shared
/// ICosmosDbContext implementations and test doubles across other features remain untouched.
/// </summary>
public interface IDepositTransactionsContainerProvider
{
    ICosmosContainer<DepositTransactionDocument> DepositTransactions { get; }

    Task EnsureContainerAsync(CancellationToken cancellationToken = default);
}
