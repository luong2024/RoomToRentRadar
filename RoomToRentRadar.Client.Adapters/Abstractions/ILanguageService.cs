namespace RoomToRentRadar.Client.Adapters.Abstractions;

/// <summary>
/// Manages the active UI language (<c>en</c> or <c>vi</c>), device persistence and profile synchronisation
/// (US15, BR-I18N-01, BR-I18N-02, UC-25).
/// </summary>
public interface ILanguageService
{
    string CurrentLanguage { get; }
    bool HasExplicitChoice { get; }
    event EventHandler? LanguageChanged;

    void ApplyStartupLanguage();
    void ChangeLanguage(string code);
    Task SynchronizeAsync(CancellationToken ct = default);
}
