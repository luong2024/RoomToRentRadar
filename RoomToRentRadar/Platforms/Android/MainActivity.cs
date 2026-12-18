using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Microsoft.Extensions.DependencyInjection;
using Plugin.Firebase.CloudMessaging;
using Plugin.Firebase.CloudMessaging.EventArgs;
using Plugin.Firebase.Core.Platforms.Android;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.DeviceAdapters;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Notifications.Core;

namespace RoomToRentRadar
{
    [Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
    public class MainActivity : MauiAppCompatActivity
    {
        internal const string DefaultNotificationChannelId = "roomtorentradar_general";
        private static bool _pushTappedSubscribed;

        protected override void OnCreate(Bundle? savedInstanceState)
        {
            base.OnCreate(savedInstanceState);
            MauiThemeApplier.SyncAndroidSystemBars();
            InitializeFirebaseSafe();
            ProcessPushIntent(Intent);
        }

        protected override void OnResume()
        {
            base.OnResume();
            MauiThemeApplier.SyncAndroidSystemBars();
        }

        protected override void OnNewIntent(Intent? intent)
        {
            base.OnNewIntent(intent);
            Intent = intent;
            ProcessPushIntent(intent);
        }

        private void InitializeFirebaseSafe()
        {
            try
            {
                EnsureNotificationChannel();

                if (!CrossFirebase.TryGetDefaultApp(out _))
                {
                    return;
                }

                CrossFirebase.Initialize(this, () => Platform.CurrentActivity ?? this);

                if (CrossFirebaseCloudMessaging.IsSupported)
                {
                    FirebaseCloudMessagingImplementation.ChannelId = DefaultNotificationChannelId;

                    if (!_pushTappedSubscribed)
                    {
                        _pushTappedSubscribed = true;
                        CrossFirebaseCloudMessaging.Current.NotificationTapped += OnFirebaseNotificationTapped;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning("Firebase Android initialization skipped: {0}", ex.GetType().Name);
            }
        }

        private void EnsureNotificationChannel()
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                return;
            }

            if (GetSystemService(NotificationService) is not NotificationManager manager)
            {
                return;
            }

            if (manager.GetNotificationChannel(DefaultNotificationChannelId) is not null)
            {
                return;
            }

            var channelName = AppResources.GetString("Notification_ChannelName");
            if (string.IsNullOrWhiteSpace(channelName) || channelName.StartsWith('['))
            {
                channelName = "RoomToRentRadar Notifications";
            }

            var channel = new NotificationChannel(
                DefaultNotificationChannelId,
                channelName,
                NotificationImportance.Default);
            manager.CreateNotificationChannel(channel);
        }

        private static void ProcessPushIntent(Intent? intent)
        {
            if (intent is null)
            {
                return;
            }

            var hasPluginPayload = intent.HasExtra(FirebaseCloudMessagingImplementation.IntentKeyFCMNotification);
            if (hasPluginPayload)
            {
                ForwardFirebaseIntentSafe(intent);
                return;
            }

            HandlePushIntent(intent);
        }

        private static void ForwardFirebaseIntentSafe(Intent intent)
        {
            try
            {
                if (!CrossFirebase.TryGetDefaultApp(out _) || !CrossFirebaseCloudMessaging.IsSupported)
                {
                    return;
                }

                FirebaseCloudMessagingImplementation.OnNewIntent(intent);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning("Firebase notification intent handling skipped: {0}", ex.GetType().Name);
            }
        }

        private static void OnFirebaseNotificationTapped(object? sender, FCMNotificationTappedEventArgs e)
        {
            if (e.Notification?.Data is not { } data)
            {
                return;
            }

            data.TryGetValue("targetType", out var targetType);
            data.TryGetValue("targetId", out var targetId);
            NavigateFromPushData(targetType, targetId);
        }

        private static void HandlePushIntent(Intent? intent)
        {
            var extras = intent?.Extras;
            if (extras is null)
            {
                return;
            }

            var targetType = extras.GetString("targetType");
            var targetId = extras.GetString("targetId");
            NavigateFromPushData(targetType, targetId);
        }

        private static void NavigateFromPushData(string? targetType, string? targetId)
        {
            var campusId = IPlatformApplication.Current?.Services.GetService<ICampusSelectionService>()?.SelectedCampusId;
            var route = PushDeepLinkMapper.TryBuildRoute(targetType, targetId, campusId);
            if (string.IsNullOrWhiteSpace(route))
            {
                return;
            }

            var shell = Microsoft.Maui.Controls.Shell.Current;
            if (shell is null)
            {
                AppShell.SetPendingDeepLink(route);
                return;
            }

            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try
                {
                    await shell.GoToAsync(route);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.TraceWarning("Push deep-link navigation failed: {0}", ex.GetType().Name);
                }
            });
        }
    }
}
