using System.Text.Json;
using Android.Content;
using Firebase;

namespace RoomToRentRadar.Platforms.Android;

/// <summary>
/// Initializes FirebaseApp on Android directly from the gitignored google-services.json asset when present.
/// Safe on CI and developer machines without google-services.json (returns false without crashing).
/// </summary>
internal static class FirebaseBootstrapper
{
    private static readonly object InitLock = new();
    private static bool _initialized;
    private static bool _attempted;

    public static bool EnsureInitialized(Context? context = null)
    {
        if (_initialized)
        {
            return true;
        }

        lock (InitLock)
        {
            if (_initialized)
            {
                return true;
            }

            if (_attempted)
            {
                return false;
            }

            _attempted = true;
            var appContext = context ?? global::Android.App.Application.Context;

            try
            {
                if (FirebaseApp.GetApps(appContext).Count > 0)
                {
                    _initialized = true;
                    return true;
                }

                using var stream = appContext.Assets?.Open("google-services.json");
                if (stream is null)
                {
                    return false;
                }

                using var doc = JsonDocument.Parse(stream);
                var options = ParseOptions(doc.RootElement, appContext.PackageName);
                if (options is null)
                {
                    return false;
                }

                FirebaseApp.InitializeApp(appContext, options);
                _initialized = true;
                return true;
            }
            catch
            {
                // google-services.json is absent or malformed; keep app running cleanly without native FCM.
                return false;
            }
        }
    }

    private static FirebaseOptions? ParseOptions(JsonElement root, string? packageName)
    {
        if (!root.TryGetProperty("project_info", out var projectInfo) ||
            !root.TryGetProperty("client", out var clients) ||
            clients.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var projectId = projectInfo.TryGetProperty("project_id", out var pid) ? pid.GetString() : null;
        var senderId = projectInfo.TryGetProperty("project_number", out var pnum) ? pnum.GetString() : null;
        var storageBucket = projectInfo.TryGetProperty("storage_bucket", out var sb) ? sb.GetString() : null;

        JsonElement? matchedClient = null;
        foreach (var client in clients.EnumerateArray())
        {
            if (client.TryGetProperty("client_info", out var clientInfo) &&
                clientInfo.TryGetProperty("android_client_info", out var androidInfo) &&
                androidInfo.TryGetProperty("package_name", out var pkg) &&
                string.Equals(pkg.GetString(), packageName, StringComparison.OrdinalIgnoreCase))
            {
                matchedClient = client;
                break;
            }

            matchedClient ??= client;
        }

        if (matchedClient is null)
        {
            return null;
        }

        var c = matchedClient.Value;
        var appId = c.TryGetProperty("client_info", out var ci) && ci.TryGetProperty("mobilesdk_app_id", out var aid)
            ? aid.GetString()
            : null;

        string? apiKey = null;
        if (c.TryGetProperty("api_key", out var apiKeys) &&
            apiKeys.ValueKind == JsonValueKind.Array &&
            apiKeys.GetArrayLength() > 0 &&
            apiKeys[0].TryGetProperty("current_key", out var keyProp))
        {
            apiKey = keyProp.GetString();
        }

        if (string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(projectId))
        {
            return null;
        }

        var builder = new FirebaseOptions.Builder()
            .SetApplicationId(appId)
            .SetApiKey(apiKey)
            .SetProjectId(projectId);

        if (!string.IsNullOrWhiteSpace(senderId))
        {
            builder.SetGcmSenderId(senderId);
        }

        if (!string.IsNullOrWhiteSpace(storageBucket))
        {
            builder.SetStorageBucket(storageBucket);
        }

        return builder.Build();
    }
}
