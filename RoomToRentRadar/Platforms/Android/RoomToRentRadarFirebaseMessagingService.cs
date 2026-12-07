using Android.App;
using Android.Content;
using Android.OS;
using AndroidX.Core.App;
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

        var title = message.GetNotification()?.Title;
        var body = message.GetNotification()?.Body;

        if (string.IsNullOrWhiteSpace(title) && message.Data.TryGetValue("title", out var dataTitle))
        {
            title = dataTitle;
        }

        if (string.IsNullOrWhiteSpace(body) && message.Data.TryGetValue("body", out var dataBody))
        {
            body = dataBody;
        }

        title ??= "New matching room";
        body ??= "Tap to view room details.";

        message.Data.TryGetValue("roomId", out var roomId);

        ShowSystemNotification(title, body, roomId);
    }

    private void ShowSystemNotification(string title, string body, string? roomId)
    {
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

        NotificationManagerCompat.From(this)?.Notify(requestCode, builder.Build());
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
