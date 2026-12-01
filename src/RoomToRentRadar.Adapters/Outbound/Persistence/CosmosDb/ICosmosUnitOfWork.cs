using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb;

/// <summary>
/// Adapter-level Unit of Work contract coordinating Cosmos DB persistence participants
/// without coupling repositories to a concrete <see cref="CosmosUnitOfWork"/> class.
/// </summary>
public interface ICosmosUnitOfWork : IUnitOfWork
{
    void RegisterParticipant(ICosmosUnitOfWorkParticipant participant);
}

/// <summary>
/// Persistence participant managed by <see cref="ICosmosUnitOfWork"/> for staged commits and transaction rollbacks.
/// </summary>
public interface ICosmosUnitOfWorkParticipant
{
    Task CommitChangesAsync(
        bool inTransaction,
        ICollection<Func<Task>> rollbackActions,
        CancellationToken cancellationToken);

    void ResetTracking();
}
