namespace RoomToRentRadar.Services.Notifications;

/// <summary>
/// Buffers room-detail deep-link targets from OS push notifications across cold start,
/// background resume, and foreground delivery, clearing the pending target only after
/// navigation succeeds against a ready Shell instance.
/// </summary>
public interface INotificationNavigationCoordinator
{
    string? PendingRoomId { get; }

    bool IsNavigationReady { get; }

    void EnqueueRoomNavigation(string? roomId);

    void MarkNavigationReady();

    void MarkNavigationNotReady();

    Task<bool> TryProcessPendingNavigationAsync(CancellationToken cancellationToken = default);
}
