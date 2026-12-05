namespace RoomToRentRadar.Client.Adapters.Abstractions;

/// <summary>
/// Replays queued offline mutations sequentially when connectivity is restored (ADR-004).
/// </summary>
public interface IPendingOperationReplayer
{
    event EventHandler<PendingOperationDroppedEventArgs>? OperationDropped;

    event EventHandler? OperationSynced;

    Task ReplayPendingAsync(CancellationToken ct = default);
}
