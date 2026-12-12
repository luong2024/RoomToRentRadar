namespace RoomToRentRadar.Features.Map;

internal static class GoogleMapsLauncher
{
    public static async Task<bool> OpenAsync(Uri url)
    {
#if ANDROID
        if (Platform.CurrentActivity is { } activity)
        {
            using var target = Android.Net.Uri.Parse(url.AbsoluteUri);
            using var intent = new Android.Content.Intent(Android.Content.Intent.ActionView, target);
            intent.SetPackage("com.google.android.apps.maps");
            try
            {
                activity.StartActivity(intent);
                return true;
            }
            catch (Android.Content.ActivityNotFoundException)
            {
                // Devices without Google Maps can open the same link in the browser.
            }
        }
#elif IOS
        var nativeUrl = new Uri($"comgooglemapsurl://{url.Host}{url.PathAndQuery}");
        if (await Launcher.Default.TryOpenAsync(nativeUrl)) return true;
#endif

        return await Browser.Default.OpenAsync(url, BrowserLaunchMode.External);
    }
}
