using Android.Content;
using Firebase;
using RoomToRentRadar.Services.Notifications;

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
                if (!FirebaseClientConfigParser.TryInitialize(
                        stream,
                        appContext.PackageName,
                        config => FirebaseApp.InitializeApp(appContext, BuildFirebaseOptions(config))))
                {
                    return false;
                }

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

    private static FirebaseOptions BuildFirebaseOptions(FirebaseClientOptionsData config)
    {
        var builder = new FirebaseOptions.Builder()
            .SetApplicationId(config.ApplicationId)
            .SetApiKey(config.ApiKey)
            .SetProjectId(config.ProjectId);

        if (!string.IsNullOrWhiteSpace(config.GcmSenderId))
        {
            builder.SetGcmSenderId(config.GcmSenderId);
        }

        if (!string.IsNullOrWhiteSpace(config.StorageBucket))
        {
            builder.SetStorageBucket(config.StorageBucket);
        }

        return builder.Build();
    }
}
