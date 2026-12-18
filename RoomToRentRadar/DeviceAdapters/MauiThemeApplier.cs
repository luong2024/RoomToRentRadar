using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Session;
#if ANDROID
using AndroidX.Core.View;
#endif

namespace RoomToRentRadar.DeviceAdapters;

public sealed class MauiThemeApplier : IThemeApplier
{
#if ANDROID
    private static int _themeChangedSubscribed;
#endif

    public void Apply(string themeCode)
    {
        var target = themeCode switch
        {
            ThemeCodes.Light => AppTheme.Light,
            ThemeCodes.Dark => AppTheme.Dark,
            _ => AppTheme.Unspecified
        };

        void SetTheme()
        {
            var app = Application.Current;
            if (app is null)
            {
                return;
            }

            app.UserAppTheme = target;
#if ANDROID
            EnsureRequestedThemeHook(app);
            SyncAndroidSystemBars(target);
#endif
        }

        if (MainThread.IsMainThread)
        {
            SetTheme();
        }
        else
        {
            MainThread.BeginInvokeOnMainThread(SetTheme);
        }
    }

#if ANDROID
    /// <summary>
    /// Ensures Android 15/16 edge-to-edge status and navigation bar icons stay dark on light surfaces
    /// and light on dark surfaces, matching the active app theme.
    /// </summary>
    public static void SyncAndroidSystemBars(AppTheme? explicitTheme = null)
    {
        var activity = Platform.CurrentActivity;
        var window = activity?.Window;
        var decorView = window?.DecorView;
        if (window is null || decorView is null)
        {
            return;
        }

        var effectiveTheme = explicitTheme is AppTheme.Light or AppTheme.Dark
            ? explicitTheme.Value
            : Application.Current?.RequestedTheme ?? AppTheme.Light;
        var useLightBars = effectiveTheme != AppTheme.Dark;

        var controller = WindowCompat.GetInsetsController(window, decorView);
        if (controller is not null)
        {
            controller.AppearanceLightStatusBars = useLightBars;
            controller.AppearanceLightNavigationBars = useLightBars;
        }
    }

    private static void EnsureRequestedThemeHook(Application app)
    {
        if (Interlocked.Exchange(ref _themeChangedSubscribed, 1) != 0)
        {
            return;
        }

        app.RequestedThemeChanged += (_, e) =>
        {
            MainThread.BeginInvokeOnMainThread(() => SyncAndroidSystemBars(e.RequestedTheme));
        };
    }
#endif
}
