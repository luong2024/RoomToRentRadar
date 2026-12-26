namespace RoomToRentRadar.Services.Notifications;

internal readonly record struct IncomingPushMessagePayload(
    string? NotificationTitle,
    string? NotificationBody,
    IReadOnlyDictionary<string, string>? Data = null);

internal readonly record struct ResolvedSystemNotification(
    string Title,
    string Body,
    string? RoomId);

/// <summary>
/// Evaluates notification permission immediately prior to posting incoming push messages
/// and coordinates safe suppression plus revocation cleanup when OS notification permission is revoked.
/// </summary>
internal static class PushNotificationDeliveryCoordinator
{
    public const string DefaultTitle = "New matching room";
    public const string DefaultBody = "Tap to view room details.";

    public static ResolvedSystemNotification ResolveContent(IncomingPushMessagePayload payload)
    {
        var title = payload.NotificationTitle;
        var body = payload.NotificationBody;
        string? roomId = null;

        if (payload.Data is not null)
        {
            if (string.IsNullOrWhiteSpace(title) &&
                payload.Data.TryGetValue("title", out var dataTitle) &&
                !string.IsNullOrWhiteSpace(dataTitle))
            {
                title = dataTitle;
            }

            if (string.IsNullOrWhiteSpace(body) &&
                payload.Data.TryGetValue("body", out var dataBody) &&
                !string.IsNullOrWhiteSpace(dataBody))
            {
                body = dataBody;
            }

            if (payload.Data.TryGetValue("roomId", out var rawRoomId) &&
                !string.IsNullOrWhiteSpace(rawRoomId))
            {
                roomId = rawRoomId;
            }
        }

        var finalTitle = string.IsNullOrWhiteSpace(title) ? DefaultTitle : title;
        var finalBody = string.IsNullOrWhiteSpace(body) ? DefaultBody : body;
        return new ResolvedSystemNotification(finalTitle, finalBody, roomId);
    }

    public static bool TryDeliver(
        IncomingPushMessagePayload payload,
        Func<bool> isPostPermissionGranted,
        Action<ResolvedSystemNotification> postNotification,
        Action? onPermissionRevoked = null)
    {
        ArgumentNullException.ThrowIfNull(isPostPermissionGranted);
        ArgumentNullException.ThrowIfNull(postNotification);

        if (!isPostPermissionGranted())
        {
            try
            {
                onPermissionRevoked?.Invoke();
            }
            catch
            {
                // Best-effort revocation handling; never fault background message receiver.
            }

            return false;
        }

        var resolved = ResolveContent(payload);
        postNotification(resolved);
        return true;
    }
}
