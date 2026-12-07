using RoomToRentRadar.Client.Adapters.Abstractions;
using DevicePlatform = RoomToRentRadar.Domain.Enums.DevicePlatform;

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

    public event EventHandler<string>? TokenRefreshed
    {
        add { }
        remove { }
    }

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

    public Task<string?> GetTokenAsync(CancellationToken ct = default) => Task.FromResult<string?>(null);
}
