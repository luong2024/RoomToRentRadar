using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Services.Deposits;

namespace RoomToRentRadar;

/// <summary>
/// Receives optional Sandbox payment return callbacks on Android and hands control back
/// to the active MAUI app so Backend reconciliation verifies the true transaction status.
/// Never reads or trusts payment status query parameters from the callback URI.
/// </summary>
[Activity(NoHistory = true, LaunchMode = LaunchMode.SingleTop, Exported = true)]
[IntentFilter(
    [Intent.ActionView],
    Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable],
    DataScheme = DepositPaymentCallbackCoordinator.CustomCallbackScheme,
    DataHost = "payments",
    DataPathPrefix = "/momo/return")]
public sealed class DepositPaymentCallbackActivity : Activity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        ForwardCallbackIntent(Intent);
        BringMainActivityToFront();
        Finish();
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        ForwardCallbackIntent(intent);
        BringMainActivityToFront();
        Finish();
    }

    private static void ForwardCallbackIntent(Intent? intent)
    {
        var rawUri = intent?.DataString;
        if (string.IsNullOrWhiteSpace(rawUri) || !Uri.TryCreate(rawUri, UriKind.Absolute, out var callbackUri))
        {
            return;
        }

        try
        {
            var coordinator = IPlatformApplication.Current?.Services.GetService<IDepositPaymentCallbackCoordinator>();
            coordinator?.TryHandleCallbackUri(callbackUri);
        }
        catch
        {
            // Never crash on malformed external intent delivery.
        }
    }

    private void BringMainActivityToFront()
    {
        try
        {
            var mainIntent = new Intent(this, typeof(MainActivity));
            mainIntent.AddFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop);
            StartActivity(mainIntent);
        }
        catch
        {
            // Ignore platform launch errors if activity is already active.
        }
    }
}
