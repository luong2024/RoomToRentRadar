using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadar.Services.Auth.Core;

/// <summary>
/// Reconciles the device language with the user's profile whenever a session becomes active
/// (sign-in or start-up with a stored session, US15 / BR-I18N-02).
/// </summary>
public sealed class LanguageSessionBridge
{
    private readonly ILanguageService _language;
    private readonly IAppSession _appSession;
    private readonly ILogger<LanguageSessionBridge>? _logger;

    public LanguageSessionBridge(
        ILanguageService language,
        IAppSession appSession,
        ILogger<LanguageSessionBridge>? logger = null)
    {
        _language = language ?? throw new ArgumentNullException(nameof(language));
        _appSession = appSession ?? throw new ArgumentNullException(nameof(appSession));
        _logger = logger;

        _appSession.RoleChanged += OnRoleChanged;
    }

    private void OnRoleChanged(object? sender, EventArgs e)
    {
        if (_appSession.CurrentRole is not null)
        {
            _ = SynchronizeSafelyAsync();
        }
    }

    private async Task SynchronizeSafelyAsync()
    {
        try
        {
            await _language.SynchronizeAsync();
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Language profile synchronisation failed after session change.");
        }
    }
}
