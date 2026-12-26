using RoomToRentRadar.Models.Notifications;

namespace RoomToRentRadar.Services.Notifications;

/// <summary>
/// Default push token provider when a native FCM/APNs SDK is not yet integrated.
/// Intentionally returns <see cref="PushTokenResult.Unavailable"/> rather than fabricating a fake GUID token.
/// </summary>
public sealed class NativePushTokenProvider : INativePushTokenProvider
{
    public Task<PushTokenResult> GetRegistrationTokenAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(PushTokenResult.Unavailable());
}
