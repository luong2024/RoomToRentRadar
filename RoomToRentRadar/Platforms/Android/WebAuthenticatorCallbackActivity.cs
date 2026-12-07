using Android.App;
using Android.Content;
using Android.Content.PM;

namespace RoomToRentRadar;

/// <summary>
/// Receives the custom-URI-scheme OAuth callback (<c>com.companyname.roomtorentradar:/oauth2redirect</c>)
/// from Chrome Custom Tabs and resumes <see cref="Microsoft.Maui.Authentication.WebAuthenticator"/> (ADR-005, T13.6).
/// </summary>
[Activity(NoHistory = true, LaunchMode = LaunchMode.SingleTop, Exported = true)]
[IntentFilter(
    new[] { Intent.ActionView },
    Categories = new[] { Intent.CategoryDefault, Intent.CategoryBrowsable },
    DataScheme = "com.companyname.roomtorentradar",
    DataPath = "/oauth2redirect")]
public sealed class WebAuthenticatorCallbackActivity : Microsoft.Maui.Authentication.WebAuthenticatorCallbackActivity
{
}
