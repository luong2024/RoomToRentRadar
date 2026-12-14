using System.Globalization;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Ports.Contracts.Requests.Profile;

namespace RoomToRentRadar.Client.Adapters.Session;

/// <summary>
/// Default <see cref="ILanguageService"/>. Applies language changes synchronously on the device and
/// synchronises <c>preferredLanguage</c> with the signed-in profile without surfacing network failures
/// (US15, BR-I18N-01, BR-I18N-02, UC-25).
/// </summary>
public sealed class LanguageService : ILanguageService
{
    /// <summary>erd §5 device preference key.</summary>
    public const string LanguageKey = "AppLanguage";

    /// <summary>erd §5 flag set only when the user explicitly selects a language in the picker.</summary>
    public const string ExplicitKey = "AppLanguageExplicit";

    /// <summary>erd §5 flag set while a local choice has not yet been uploaded to the profile.</summary>
    public const string PendingUploadKey = "AppLanguagePendingUpload";

    private const string FlagValue = "1";

    private readonly IPreferencesStore _preferences;
    private readonly ISessionStore _sessionStore;
    private readonly IAuthGateway _authGateway;
    private readonly IProfileGateway _profileGateway;
    private readonly ICultureApplier _cultureApplier;
    private readonly Func<CultureInfo> _deviceCulture;
    private readonly ILogger<LanguageService>? _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _stateLock = new();

    private string _currentLanguage;

    public LanguageService(
        IPreferencesStore preferences,
        ISessionStore sessionStore,
        IAuthGateway authGateway,
        IProfileGateway profileGateway,
        ICultureApplier cultureApplier,
        Func<CultureInfo>? deviceCulture = null,
        ILogger<LanguageService>? logger = null)
    {
        _preferences = preferences ?? throw new ArgumentNullException(nameof(preferences));
        _sessionStore = sessionStore ?? throw new ArgumentNullException(nameof(sessionStore));
        _authGateway = authGateway ?? throw new ArgumentNullException(nameof(authGateway));
        _profileGateway = profileGateway ?? throw new ArgumentNullException(nameof(profileGateway));
        _cultureApplier = cultureApplier ?? throw new ArgumentNullException(nameof(cultureApplier));
        _deviceCulture = deviceCulture ?? (() => CultureInfo.CurrentUICulture);
        _logger = logger;

        _currentLanguage = ResolveInitialLanguage();
    }

    public string CurrentLanguage
    {
        get
        {
            lock (_stateLock)
            {
                return _currentLanguage;
            }
        }
    }

    public bool HasExplicitChoice
    {
        get
        {
            lock (_stateLock)
            {
                return _preferences.GetString(ExplicitKey) == FlagValue;
            }
        }
    }

    public event EventHandler? LanguageChanged;

    private bool HasPendingUpload => _preferences.GetString(PendingUploadKey) == FlagValue;

    public void ApplyStartupLanguage()
    {
        string resolved;
        lock (_stateLock)
        {
            resolved = ResolveInitialLanguage();
            _currentLanguage = resolved;
        }

        // BR-I18N-01: always apply culture at start-up (even for en) so number/date formatting matches en-US.
        _cultureApplier.Apply(resolved);
    }

    public void ChangeLanguage(string code)
    {
        var normalized = LanguageCodes.NormalizeOrThrow(code, nameof(code));

        bool changed;
        lock (_stateLock)
        {
            changed = !string.Equals(_currentLanguage, normalized, StringComparison.Ordinal);
            _currentLanguage = normalized;
            _preferences.SetString(LanguageKey, normalized);
            _preferences.SetString(ExplicitKey, FlagValue);
            _preferences.SetString(PendingUploadKey, FlagValue);
        }

        _cultureApplier.Apply(normalized);

        if (changed)
        {
            LanguageChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public async Task SynchronizeAsync(CancellationToken ct = default)
    {
        var changed = false;
        string? adoptedLanguage = null;

        await _gate.WaitAsync(ct);
        try
        {
            if (!await _sessionStore.HasValidTokenAsync(ct))
            {
                return;
            }

            // Read inside the gate so a stale profile response cannot overwrite a newer local choice.
            var profile = await _authGateway.GetCurrentUserProfileAsync(ct: ct);
            var hasValidRemote = LanguageCodes.TryNormalize(profile?.PreferredLanguage, out var remoteLanguage);

            string localLanguage;
            bool isExplicit;
            bool isPending;
            lock (_stateLock)
            {
                localLanguage = _currentLanguage;
                isExplicit = _preferences.GetString(ExplicitKey) == FlagValue;
                isPending = HasPendingUpload;
            }

            if (isExplicit)
            {
                if (hasValidRemote && string.Equals(remoteLanguage, localLanguage, StringComparison.Ordinal))
                {
                    if (isPending)
                    {
                        ClearPendingIfStillMatches(localLanguage);
                    }
                }
                else
                {
                    // BR-I18N-02: device explicit choice is uploaded to the signed-in profile.
                    await _profileGateway.UpdateMyProfileAsync(
                        new UpdateMyProfileRequest(null, null, null, localLanguage),
                        ct);
                    ClearPendingIfStillMatches(localLanguage);
                }
            }
            else if (hasValidRemote && !string.Equals(remoteLanguage, localLanguage, StringComparison.Ordinal))
            {
                lock (_stateLock)
                {
                    // Re-check inside the lock in case the user picked a language while the profile was loading.
                    if (_preferences.GetString(ExplicitKey) != FlagValue &&
                        !string.Equals(_currentLanguage, remoteLanguage, StringComparison.Ordinal))
                    {
                        // BR-I18N-02: adopt profile language without marking Explicit or uploading.
                        _currentLanguage = remoteLanguage;
                        _preferences.SetString(LanguageKey, remoteLanguage);
                        adoptedLanguage = remoteLanguage;
                        changed = true;
                    }
                }

                if (changed && adoptedLanguage is not null)
                {
                    _cultureApplier.Apply(adoptedLanguage);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // UC-25 A1 / E1: keep local language and pending flag; never crash or block the UI.
            _logger?.LogWarning(ex, "Could not synchronise the app language with the profile.");
        }
        finally
        {
            _gate.Release();
        }

        if (changed)
        {
            LanguageChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private string ResolveInitialLanguage()
    {
        var stored = _preferences.GetString(LanguageKey);
        if (LanguageCodes.TryNormalize(stored, out var normalized))
        {
            return normalized;
        }

        return LanguageCodes.FromDeviceCulture(_deviceCulture());
    }

    private void ClearPendingIfStillMatches(string uploadedLanguage)
    {
        lock (_stateLock)
        {
            if (string.Equals(_currentLanguage, uploadedLanguage, StringComparison.Ordinal))
            {
                _preferences.Remove(PendingUploadKey);
            }
        }
    }
}
