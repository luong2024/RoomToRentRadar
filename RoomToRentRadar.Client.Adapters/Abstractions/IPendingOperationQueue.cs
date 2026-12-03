namespace RoomToRentRadar.Client.Adapters.Abstractions;

/// <summary>
/// Persistent FIFO queue for offline favourite mutations (erd.md §5, ADR-004).
/// </summary>
public interface IPendingOperationQueue
{
    long CurrentGeneration { get; }

    event EventHandler? QueueChanged;

    Task<bool> EnqueueAddFavouriteAsync(string roomId, CancellationToken ct = default);

    Task<bool> EnqueueRemoveFavouriteAsync(string roomId, CancellationToken ct = default);

    Task<IReadOnlyList<PendingOperation>> GetPendingAsync(CancellationToken ct = default);

    Task RemoveAsync(string operationId, long expectedGeneration, CancellationToken ct = default);

    Task MarkAttemptAsync(string operationId, long expectedGeneration, CancellationToken ct = default);

    IReadOnlyDictionary<string, PendingOperationKind> GetPendingStatesSnapshot();
}
