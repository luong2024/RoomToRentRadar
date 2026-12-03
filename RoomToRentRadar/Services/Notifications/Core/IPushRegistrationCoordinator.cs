namespace RoomToRentRadar.Services.Notifications.Core;

/// <summary>
/// Coordinates client push notification preference, OS permission prompt, and server device registration
/// (<c>registerDevice</c> / <c>unregisterDevice</c>, ADR-010, BR-ALR-06).
/// </summary>
public interface IPushRegistrationCoordinator
{
    bool IsPushEnabled { get; }

    bool LastPermissionDenied { get; }

    Task SyncOnSignedInAsync(CancellationToken ct = default);

    Task<bool> SetPushEnabledAsync(bool enabled, CancellationToken ct = default);

    Task UnregisterOnSignOutAsync(CancellationToken ct = default);
}
