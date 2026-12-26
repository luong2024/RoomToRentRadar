using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using RoomToRentRadar.Platforms.Android;
using RoomToRentRadar.Services.Notifications;

namespace RoomToRentRadar
{
    [Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
    public class MainActivity : MauiAppCompatActivity
    {
        protected override void OnCreate(Bundle? savedInstanceState)
        {
            base.OnCreate(savedInstanceState);
            FirebaseBootstrapper.EnsureInitialized(ApplicationContext);
            TryHandleNotificationIntent(Intent);
        }

        protected override void OnNewIntent(Intent? intent)
        {
            base.OnNewIntent(intent);
            TryHandleNotificationIntent(intent);
        }

        private static void TryHandleNotificationIntent(Intent? intent)
        {
            var roomId = intent?.GetStringExtra(RoomToRentRadarFirebaseMessagingService.RoomIdIntentExtraKey);
            if (string.IsNullOrWhiteSpace(roomId))
            {
                return;
            }

            var coordinator = IPlatformApplication.Current?.Services?.GetService<INotificationNavigationCoordinator>();
            if (coordinator is not null)
            {
                coordinator.EnqueueRoomNavigation(roomId);
                intent?.RemoveExtra(RoomToRentRadarFirebaseMessagingService.RoomIdIntentExtraKey);
                _ = coordinator.TryProcessPendingNavigationAsync();
            }
            else
            {
                NotificationNavigationCoordinator.CaptureEarlyLaunchRoomId(roomId);
                intent?.RemoveExtra(RoomToRentRadarFirebaseMessagingService.RoomIdIntentExtraKey);
            }
        }
    }
}
