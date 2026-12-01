using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using User = RoomToRentRadar.Domain.Entities.User;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb;

/// <summary>
/// Coordinates staged Cosmos DB persistence participants and compensating transaction rollbacks.
/// </summary>
public sealed class CosmosUnitOfWork : ICosmosUnitOfWork
{
    private readonly List<ICosmosUnitOfWorkParticipant> _participants = [];
    private readonly List<Func<Task>> _rollbackActions = [];
    private bool _inTransaction;

    public CosmosUnitOfWork()
    {
    }

    public CosmosUnitOfWork(ICosmosDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
    }

    public void RegisterParticipant(ICosmosUnitOfWorkParticipant participant)
    {
        ArgumentNullException.ThrowIfNull(participant);
        if (!_participants.Contains(participant))
        {
            _participants.Add(participant);
        }
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        foreach (var participant in _participants.ToList())
        {
            await participant.CommitChangesAsync(_inTransaction, _rollbackActions, cancellationToken);
        }
    }

    public async Task ExecuteInTransactionAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);

        if (_inTransaction)
        {
            await operation(cancellationToken);
            return;
        }

        _inTransaction = true;
        var startRollbackIndex = _rollbackActions.Count;

        try
        {
            await operation(cancellationToken);
        }
        catch
        {
            await RollbackAsync(startRollbackIndex);
            throw;
        }
        finally
        {
            _inTransaction = false;
            _rollbackActions.Clear();
        }
    }

    public async Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);

        if (_inTransaction)
        {
            return await operation(cancellationToken);
        }

        _inTransaction = true;
        var startRollbackIndex = _rollbackActions.Count;

        try
        {
            return await operation(cancellationToken);
        }
        catch
        {
            await RollbackAsync(startRollbackIndex);
            throw;
        }
        finally
        {
            _inTransaction = false;
            _rollbackActions.Clear();
        }
    }

    private async Task RollbackAsync(int fromIndex)
    {
        foreach (var participant in _participants)
        {
            participant.ResetTracking();
        }

        for (var i = _rollbackActions.Count - 1; i >= fromIndex; i--)
        {
            try
            {
                await _rollbackActions[i]();
            }
            catch
            {
                // Best-effort rollback
            }
        }
    }

    public static UserDocument MapUserToDocument(User user) =>
        CosmosUserRepository.MapToDocument(user);
}
