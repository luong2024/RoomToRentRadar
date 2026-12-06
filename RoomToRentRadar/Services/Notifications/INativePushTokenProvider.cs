using RoomToRentRadar.Models.Notifications;

namespace RoomToRentRadar.Services.Notifications;

/// <summary>
/// Platform abstraction for obtaining a native push registration token (FCM / APNs / WNS).
/// </summary>
public interface INativePushTokenProvider
{
    Task<PushTokenResult> GetRegistrationTokenAsync(CancellationToken cancellationToken = default);
}
