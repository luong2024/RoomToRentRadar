using System.Text.Json;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Storage;
using RoomToRentRadar.Services.Auth.Core;

namespace RoomToRentRadar.DeviceAdapters;

/// <summary>
/// Builds <see cref="GoogleAuthOptions"/> from local out-of-git configuration (ADR-005 / GUARDRAILS §1.5.4).
/// Priority:
/// 1. Debug Preferences override (<c>GoogleOAuthClientId</c>) — writable via <c>adb run-as</c> or local debug setup.
/// 2. Optional git-ignored bundled raw asset <c>google-oauth.local.json</c> (<c>{ "clientId": "..." }</c>).
/// Never commits or hardcodes OAuth Client IDs in source control.
/// </summary>
internal static class GoogleAuthOptionsFactory
{
    public const string ClientIdPreferenceKey = "GoogleOAuthClientId";
    private const string LocalConfigAssetName = "google-oauth.local.json";

    public static GoogleAuthOptions Create()
    {
        var packageName = string.IsNullOrWhiteSpace(AppInfo.Current.PackageName)
            ? "com.companyname.roomtorentradar"
            : AppInfo.Current.PackageName;
        var redirectUri = GoogleAuthOptions.BuildDefaultRedirectUri(packageName);

        var clientId = string.Empty;

#if DEBUG
        clientId = Preferences.Default.Get(ClientIdPreferenceKey, string.Empty)?.Trim() ?? string.Empty;
#endif

        if (string.IsNullOrWhiteSpace(clientId))
        {
            clientId = TryReadClientIdFromLocalAsset();
        }

        return new GoogleAuthOptions(clientId, redirectUri);
    }

    private static string TryReadClientIdFromLocalAsset()
    {
        try
        {
            using var stream = FileSystem.Current.OpenAppPackageFileAsync(LocalConfigAssetName)
                .GetAwaiter()
                .GetResult();
            using var doc = JsonDocument.Parse(stream);
            if (doc.RootElement.TryGetProperty("clientId", out var prop) &&
                prop.ValueKind == JsonValueKind.String)
            {
                return prop.GetString()?.Trim() ?? string.Empty;
            }
        }
        catch
        {
            // Optional local config asset absent — falls back to unconfigured state cleanly.
        }

        return string.Empty;
    }
}
