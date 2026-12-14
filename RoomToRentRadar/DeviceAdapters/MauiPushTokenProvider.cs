using System.Diagnostics;
using RoomToRentRadar.Client.Adapters.Abstractions;
using DevicePlatform = RoomToRentRadar.Domain.Enums.DevicePlatform;
#if ANDROID
using Plugin.Firebase.CloudMessaging;
using Plugin.Firebase.CloudMessaging.EventArgs;
using Plugin.Firebase.Core.Platforms.Android;
#endif

namespace RoomToRentRadar.DeviceAdapters;

/// <summary>
/// Provides the persisted device <c>InstallationId</c> (<c>docs/erd.md</c> §5) and FCM push token when configured.
/// Per ADR-010, if Firebase client config (<c>google-services.json</c>) is not present yet, <see cref="GetTokenAsync"/>
/// safely returns <c>null</c> so alerts continue landing in the in-app Notifications inbox without crashing.
/// </summary>
public sealed class MauiPushTokenProvider : IPushTokenProvider
{
    public const string InstallationIdPreferenceKey = "InstallationId";

    private readonly IPreferencesStore _preferences;
#if ANDROID
    private bool _subscribed;
#endif

    public MauiPushTokenProvider(IPreferencesStore preferences)
    {
        _preferences = preferences ?? throw new ArgumentNullException(nameof(preferences));
    }

    public DevicePlatform Platform =>
#if IOS || MACCATALYST
        DevicePlatform.iOS;
#else
        DevicePlatform.Android;
#endif

#if ANDROID
    public event EventHandler<string>? TokenRefreshed;
#else
    public event EventHandler<string>? TokenRefreshed
    {
        add { }
        remove { }
    }
#endif

    public Guid GetOrCreateInstallationId()
    {
        var raw = _preferences.GetString(InstallationIdPreferenceKey);
        if (Guid.TryParse(raw, out var existing) && existing != Guid.Empty)
        {
            return existing;
        }

        var created = Guid.NewGuid();
        _preferences.SetString(InstallationIdPreferenceKey, created.ToString("D"));
        return created;
    }

    public async Task<string?> GetTokenAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

#if ANDROID
        try
        {
            if (!CrossFirebase.TryGetDefaultApp(out _) || !CrossFirebaseCloudMessaging.IsSupported)
            {
                return null;
            }

            EnsureTokenRefreshSubscription();
            var token = await CrossFirebaseCloudMessaging.Current.GetTokenAsync().ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(token) ? null : token.Trim();
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("FCM token retrieval failed: {0}", ex.GetType().Name);
            return null;
        }
#else
        await Task.CompletedTask;
        return null;
#endif
    }

#if ANDROID
    private void EnsureTokenRefreshSubscription()
    {
        if (_subscribed)
        {
            return;
        }

        _subscribed = true;
        CrossFirebaseCloudMessaging.Current.TokenChanged += OnFirebaseTokenChanged;
    }

    private void OnFirebaseTokenChanged(object? sender, FCMTokenChangedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(e.Token))
        {
            TokenRefreshed?.Invoke(this, e.Token.Trim());
        }
    }
#endif
}
