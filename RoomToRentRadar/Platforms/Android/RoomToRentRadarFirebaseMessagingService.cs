using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using Firebase.Messaging;
using RoomToRentRadar.Services.Notifications;

namespace RoomToRentRadar.Platforms.Android;

/// <summary>
/// Handles incoming FCM push notifications and FCM token rotation on Android (US07 / T07.2).
/// </summary>
[Service(Exported = false)]
[IntentFilter(["com.google.firebase.MESSAGING_EVENT"])]
public sealed class RoomToRentRadarFirebaseMessagingService : FirebaseMessagingService
{
    public const string RoomAlertsChannelId = "room_alerts";
    public const string RoomIdIntentExtraKey = "roomId";

#pragma warning disable CS0672, CS0618
    public override void OnNewToken(string token)
    {
        base.OnNewToken(token);
#pragma warning restore CS0672, CS0618

        if (string.IsNullOrWhiteSpace(token))
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                var pushService = IPlatformApplication.Current?.Services?.GetService<IPushNotificationService>();
                if (pushService is not null)
                {
                    await pushService.SyncRefreshedTokenAsync(token);
                }
            }
            catch
            {
                // Best-effort background sync; token will also be registered on next app open / alert toggle.
            }
        });
    }

    public override void OnMessageReceived(RemoteMessage message)
    {
        base.OnMessageReceived(message);

        var notification = message.GetNotification();
        var data = message.Data is { Count: > 0 }
            ? new Dictionary<string, string>(message.Data, StringComparer.Ordinal)
            : null;
        var payload = new IncomingPushMessagePayload(notification?.Title, notification?.Body, data);

        PushNotificationDeliveryCoordinator.TryDeliver(
            payload,
            isPostPermissionGranted: () => CanPostSystemNotifications(NotificationManagerCompat.From(this)),
            postNotification: resolved => ShowSystemNotification(resolved.Title, resolved.Body, resolved.RoomId),
            onPermissionRevoked: ScheduleRevokedPermissionSync);
    }

    private void ShowSystemNotification(string title, string body, string? roomId)
    {
        var notificationManager = NotificationManagerCompat.From(this);
        if (!CanPostSystemNotifications(notificationManager) || notificationManager is null)
        {
            return;
        }

        EnsureNotificationChannel();

        var intent = new Intent(this, typeof(MainActivity));
        intent.AddFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop);
        if (!string.IsNullOrWhiteSpace(roomId))
        {
            intent.PutExtra(RoomIdIntentExtraKey, roomId);
        }

        var flags = PendingIntentFlags.UpdateCurrent;
        if (OperatingSystem.IsAndroidVersionAtLeast(23))
        {
            flags |= PendingIntentFlags.Immutable;
        }

        var requestCode = (int)(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() & 0x7FFFFFFF);
        var pendingIntent = PendingIntent.GetActivity(this, requestCode, intent, flags);

        var builder = new NotificationCompat.Builder(this, RoomAlertsChannelId);
        builder.SetSmallIcon(Resource.Mipmap.appicon);
        builder.SetContentTitle(title);
        builder.SetContentText(body);
        builder.SetStyle(new NotificationCompat.BigTextStyle().BigText(body));
        builder.SetAutoCancel(true);
        builder.SetPriority(NotificationCompat.PriorityHigh);
        if (pendingIntent is not null)
        {
            builder.SetContentIntent(pendingIntent);
        }

        try
        {
            notificationManager.Notify(requestCode, builder.Build());
        }
        catch (Java.Lang.SecurityException)
        {
            // Permission was revoked concurrently between check and notify; drop notification safely.
        }
    }

    private bool CanPostSystemNotifications(NotificationManagerCompat? notificationManager)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33) &&
            ContextCompat.CheckSelfPermission(this, global::Android.Manifest.Permission.PostNotifications) != Permission.Granted)
        {
            return false;
        }

        if (notificationManager is null || !notificationManager.AreNotificationsEnabled())
        {
            return false;
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(26) &&
            GetSystemService(NotificationService) is NotificationManager systemManager &&
            systemManager.GetNotificationChannel(RoomAlertsChannelId) is { Importance: NotificationImportance.None })
        {
            return false;
        }

        return true;
    }

    private static void ScheduleRevokedPermissionSync()
    {
        _ = Task.Run(async () =>
        {
            try
            {
                var pushService = IPlatformApplication.Current?.Services?.GetService<IPushNotificationService>();
                if (pushService is not null)
                {
                    await pushService.RegisterIfPermissionGrantedAsync();
                }
            }
            catch
            {
                // Best-effort deactivation of previously registered token when OS permission was revoked.
            }
        });
    }

    private void EnsureNotificationChannel()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            return;
        }

        if (GetSystemService(NotificationService) is NotificationManager manager &&
            manager.GetNotificationChannel(RoomAlertsChannelId) is null)
        {
            var channel = new NotificationChannel(
                RoomAlertsChannelId,
                "New Room Alerts",
                NotificationImportance.High)
            {
                Description = "Notifications when new rental rooms match your saved searches."
            };
            manager.CreateNotificationChannel(channel);
        }
    }
}
