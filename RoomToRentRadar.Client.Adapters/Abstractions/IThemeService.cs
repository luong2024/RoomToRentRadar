namespace RoomToRentRadar.Client.Adapters.Abstractions;

public interface IThemeApplier
{
    void Apply(string themeCode);
}

public interface IThemeService
{
    string CurrentTheme { get; }

    event EventHandler? ThemeChanged;

    void ApplyStartupTheme();

    void ChangeTheme(string themeCode);
}
