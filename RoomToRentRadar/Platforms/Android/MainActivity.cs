using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Platforms.Android;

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

            intent?.RemoveExtra(RoomToRentRadarFirebaseMessagingService.RoomIdIntentExtraKey);

            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try
                {
                    var nav = IPlatformApplication.Current?.Services?.GetService<INavigationService>();
                    if (nav is not null)
                    {
                        await nav.GoToAsync(AppRoutes.RoomDetail, new Dictionary<string, object> { ["roomId"] = roomId });
                    }
                }
                catch
                {
                    // Ignore navigation errors when Shell is not yet mounted.
                }
            });
        }
    }
}
