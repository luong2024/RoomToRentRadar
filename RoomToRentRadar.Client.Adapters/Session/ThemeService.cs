using RoomToRentRadar.Client.Adapters.Abstractions;

namespace RoomToRentRadar.Client.Adapters.Session;

public sealed class ThemeService : IThemeService
{
    public const string ThemeKey = "AppTheme";

    private readonly IPreferencesStore _preferences;
    private readonly IThemeApplier _themeApplier;
    private readonly object _stateLock = new();
    private string _currentTheme;

    public ThemeService(IPreferencesStore preferences, IThemeApplier themeApplier)
    {
        _preferences = preferences ?? throw new ArgumentNullException(nameof(preferences));
        _themeApplier = themeApplier ?? throw new ArgumentNullException(nameof(themeApplier));
        _currentTheme = ResolveStoredTheme();
    }

    public string CurrentTheme
    {
        get
        {
            lock (_stateLock)
            {
                return _currentTheme;
            }
        }
    }

    public event EventHandler? ThemeChanged;

    public void ApplyStartupTheme()
    {
        string resolved;
        lock (_stateLock)
        {
            resolved = ResolveStoredTheme();
            _currentTheme = resolved;
        }

        _themeApplier.Apply(resolved);
    }

    public void ChangeTheme(string themeCode)
    {
        var normalized = ThemeCodes.NormalizeOrThrow(themeCode, nameof(themeCode));

        bool changed;
        lock (_stateLock)
        {
            changed = !string.Equals(_currentTheme, normalized, StringComparison.Ordinal);
            _currentTheme = normalized;
            _preferences.SetString(ThemeKey, normalized);
        }

        _themeApplier.Apply(normalized);

        if (changed)
        {
            ThemeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private string ResolveStoredTheme()
    {
        var stored = _preferences.GetString(ThemeKey);
        return ThemeCodes.TryNormalize(stored, out var normalized) ? normalized : ThemeCodes.System;
    }
}
