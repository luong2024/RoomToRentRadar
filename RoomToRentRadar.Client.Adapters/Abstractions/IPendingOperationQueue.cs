namespace RoomToRentRadar.Client.Adapters.Abstractions;

public readonly record struct InFlightReplayResolution(
    bool WasSuperseded,
    PendingOperationKind? CompensatingKind,
    long LatestRoomSequence = 0);

/// <summary>
/// Persistent FIFO queue for offline favourite mutations (erd.md §5, ADR-004).
/// </summary>
public interface IPendingOperationQueue
{
    long CurrentGeneration { get; }

    event EventHandler? QueueChanged;

    IDisposable BeginOnlineOperation(string roomId);

    bool ShouldSkipReplay(PendingOperation operation, long expectedGeneration);

    Task<bool> EnqueueAddFavouriteAsync(string roomId, CancellationToken ct = default);

    Task<bool> EnqueueRemoveFavouriteAsync(string roomId, CancellationToken ct = default);

    Task AcknowledgeOnlineOperationAsync(
        PendingOperationKind completedKind,
        string roomId,
        long expectedGeneration,
        CancellationToken ct = default);

    long GetRoomSequence(string roomId);

    Task<InFlightReplayResolution> ResolveAfterInFlightReplayAsync(
        string operationId,
        PendingOperationKind sentKind,
        string roomId,
        long sequenceBefore,
        long expectedGeneration,
        CancellationToken ct = default);

    Task<IReadOnlyList<PendingOperation>> GetPendingAsync(CancellationToken ct = default);

    Task RemoveAsync(string operationId, long expectedGeneration, CancellationToken ct = default);

    Task MarkAttemptAsync(string operationId, long expectedGeneration, CancellationToken ct = default);

    IReadOnlyDictionary<string, PendingOperationKind> GetPendingStatesSnapshot();
}
