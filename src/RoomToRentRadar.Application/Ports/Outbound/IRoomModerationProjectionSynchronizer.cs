using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.Ports.Outbound;

/// <summary>
/// Outbound port for synchronizing room moderation decisions to public listing projections
/// using durable sync intents and conditional version guards.
/// </summary>
public interface IRoomModerationProjectionSynchronizer
{
    /// <summary>
    /// Publishes an approved room snapshot to public listing projections only when the
    /// durable sync intent (<paramref name="syncId"/>) is still current on the authoritative room.
    /// Returns the campus IDs whose caches must be invalidated, or an empty list if superseded.
    /// </summary>
    Task<IReadOnlyList<string>> PublishApprovedAsync(
        Room room,
        Guid? syncId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Hides any public listing projections for a rejected room and returns affected campus IDs.
    /// </summary>
    Task<IReadOnlyList<string>> HideRejectedAsync(
        Room room,
        Guid? syncId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Hides any public listing projections for an admin-removed room using durable hide outbox semantics
    /// and returns affected campus IDs.
    /// </summary>
    Task<IReadOnlyList<string>> HideRemovedAsync(
        Room room,
        Guid? syncId,
        CancellationToken cancellationToken = default) =>
        HideRejectedAsync(room, syncId, cancellationToken);

    /// <summary>
    /// Marks the durable moderation sync intent complete after both projection synchronization
    /// and campus cache invalidation succeed.
    /// </summary>
    Task CompleteSyncAsync(
        string roomId,
        Guid? syncId,
        bool isPublication,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks open listing reports for a removed room as reconciled so background reconciliation can skip already-closed rooms.
    /// </summary>
    Task MarkReportsReconciledAsync(
        string roomId,
        CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}
