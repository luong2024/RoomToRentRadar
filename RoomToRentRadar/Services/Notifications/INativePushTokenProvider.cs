using RoomToRentRadar.Models.Notifications;

namespace RoomToRentRadar.Services.Notifications;

/// <summary>
/// Platform abstraction for obtaining a native push registration token (FCM / APNs / WNS).
/// </summary>
public interface INativePushTokenProvider
{
    Task<PushTokenResult> GetRegistrationTokenAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Invalidates/deletes the native push registration token locally and with the platform push service
    /// (e.g., FirebaseMessaging.Instance.DeleteToken() on Android) during logout to prevent cross-account leakage even when offline.
    /// </summary>
    Task DeleteRegistrationTokenAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
