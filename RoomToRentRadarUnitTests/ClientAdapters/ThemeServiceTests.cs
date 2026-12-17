using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Mocks;
using RoomToRentRadar.Client.Adapters.Session;

namespace RoomToRentRadarUnitTests.ClientAdapters;

[TestFixture]
public sealed class ThemeServiceTests
{
    private InMemoryPreferencesStore _preferences = null!;
    private RecordingThemeApplier _applier = null!;

    [SetUp]
    public void SetUp()
    {
        _preferences = new InMemoryPreferencesStore();
        _applier = new RecordingThemeApplier();
    }

    [Test]
    public void Constructor_WhenNoPreferenceStored_DefaultsToSystem()
    {
        var sut = new ThemeService(_preferences, _applier);

        Assert.That(sut.CurrentTheme, Is.EqualTo(ThemeCodes.System));
    }

    [Test]
    public void Constructor_WhenCorruptPreferenceStored_FallsBackToSystem()
    {
        _preferences.SetString(ThemeService.ThemeKey, "neon-purple");

        var sut = new ThemeService(_preferences, _applier);

        Assert.That(sut.CurrentTheme, Is.EqualTo(ThemeCodes.System));
    }

    [Test]
    public void ApplyStartupTheme_AppliesStoredThemePreference()
    {
        _preferences.SetString(ThemeService.ThemeKey, "DARK");
        var sut = new ThemeService(_preferences, _applier);

        sut.ApplyStartupTheme();

        Assert.Multiple(() =>
        {
            Assert.That(sut.CurrentTheme, Is.EqualTo(ThemeCodes.Dark));
            Assert.That(_applier.AppliedThemes, Is.EqualTo(new[] { ThemeCodes.Dark }));
        });
    }

    [Test]
    public void ChangeTheme_ValidTheme_PersistsAppliesAndRaisesEventOncePerChange()
    {
        var sut = new ThemeService(_preferences, _applier);
        var raisedCount = 0;
        sut.ThemeChanged += (_, _) => raisedCount++;

        sut.ChangeTheme(" Light ");
        sut.ChangeTheme("light");
        sut.ChangeTheme("dark");

        Assert.Multiple(() =>
        {
            Assert.That(sut.CurrentTheme, Is.EqualTo(ThemeCodes.Dark));
            Assert.That(_preferences.GetString(ThemeService.ThemeKey), Is.EqualTo(ThemeCodes.Dark));
            Assert.That(_applier.AppliedThemes, Is.EqualTo(new[] { ThemeCodes.Light, ThemeCodes.Light, ThemeCodes.Dark }));
            Assert.That(raisedCount, Is.EqualTo(2));
        });
    }

    [Test]
    public void ChangeTheme_UnsupportedCode_ThrowsArgumentExceptionWithoutMutatingState()
    {
        var sut = new ThemeService(_preferences, _applier);

        Assert.Throws<ArgumentException>(() => sut.ChangeTheme("sepia"));

        Assert.Multiple(() =>
        {
            Assert.That(sut.CurrentTheme, Is.EqualTo(ThemeCodes.System));
            Assert.That(_preferences.GetString(ThemeService.ThemeKey), Is.Null);
            Assert.That(_applier.AppliedThemes, Is.Empty);
        });
    }

    private sealed class RecordingThemeApplier : IThemeApplier
    {
        public List<string> AppliedThemes { get; } = [];

        public void Apply(string themeCode) => AppliedThemes.Add(themeCode);
    }
}
