using System.Text.RegularExpressions;
using System.Xml.Linq;
using RoomToRentRadar.Services.Device.Core;

namespace RoomToRentRadarUnitTests.Resources;

[TestFixture]
public class DarkModeTokenConsistencyTests
{
    private static readonly XNamespace MauiNs = "http://schemas.microsoft.com/dotnet/2021/maui";
    private static readonly XNamespace XNs = "http://schemas.microsoft.com/winfx/2009/xaml";

    [Test]
    public void AccountHeroCards_UseThemeAwareSurfaceAndBorderTokens_NotFixedNavy800()
    {
        var path = Locate("RoomToRentRadar/Pages/AccountPlaceholderPage.xaml");
        var raw = File.ReadAllText(path);
        var doc = XDocument.Load(path);

        var authHero = doc.Descendants(MauiNs + "Border")
            .First(b => (string?)b.Attribute("IsVisible") == "{Binding IsAuthenticated}");
        var guestHero = doc.Descendants(MauiNs + "Border")
            .Single(b => (string?)b.Attribute("AutomationId") == "AccountGuestCard");

        var rawPaletteRegex = new Regex(@"\b(Navy|Ocean|Teal|Slate)\d+\b", RegexOptions.CultureInvariant);

        Assert.Multiple(() =>
        {
            Assert.That((string?)authHero.Attribute("BackgroundColor"),
                Does.Contain("ActionPrimaryLight").And.Contain("SurfaceElevatedDark"));
            Assert.That((string?)authHero.Attribute("Stroke"),
                Does.Contain("ActionPrimaryLight").And.Contain("BorderInputDark"));
            Assert.That((string?)guestHero.Attribute("BackgroundColor"),
                Does.Contain("ActionPrimaryLight").And.Contain("SurfaceElevatedDark"));
            Assert.That((string?)guestHero.Attribute("Stroke"),
                Does.Contain("ActionPrimaryLight").And.Contain("BorderInputDark"));
            Assert.That(rawPaletteRegex.IsMatch(raw), Is.False,
                "AccountPlaceholderPage.xaml must use semantic tokens instead of raw Navy/Ocean/Teal/Slate keys.");
        });
    }

    [Test]
    public void RoomHeroGalleryControl_UsesOverlayScrimDark_WithNoHardCodedHexColors()
    {
        var raw = File.ReadAllText(Locate("RoomToRentRadar/Pages/Controls/RoomDetail/RoomHeroGalleryControl.xaml"));

        Assert.Multiple(() =>
        {
            Assert.That(raw, Does.Not.Contain("#DD1E293B"));
            Assert.That(raw, Does.Not.Contain("#B3000000"));
            Assert.That(raw, Does.Contain("OverlayScrimDark"));
            Assert.That(raw, Does.Contain("TextPrimaryDark"));
        });
    }

    [Test]
    public void BottomNavBarControl_UsesThemeAwareTokensForIndicatorBadgeAndIcons()
    {
        var xaml = File.ReadAllText(Locate("RoomToRentRadar/Pages/Controls/Navigation/BottomNavBarControl.xaml"));
        var code = File.ReadAllText(Locate("RoomToRentRadar/Pages/Controls/Navigation/BottomNavBarControl.xaml.cs"));

        Assert.Multiple(() =>
        {
            Assert.That(xaml, Does.Not.Contain("{StaticResource Teal500}"));
            Assert.That(xaml, Does.Contain("Light={StaticResource TextBrandLight}, Dark={StaticResource TextBrandDark}"));
            Assert.That(xaml, Does.Contain("Light={StaticResource StatusDangerLight}, Dark={StaticResource StatusDangerDark}"));
            Assert.That(xaml, Does.Contain("Light={StaticResource TextInverseLight}, Dark={StaticResource TextInverseDark}"));
            Assert.That(xaml, Does.Not.Contain("TextColor=\"White\""));
            Assert.That(code, Does.Contain("\"TextBrandDark\""));
            Assert.That(code, Does.Contain("\"TextBrandLight\""));
            Assert.That(code, Does.Contain("\"TextMutedDark\""));
            Assert.That(code, Does.Contain("\"TextMutedLight\""));
            Assert.That(code, Does.Not.Contain("\"Teal400\""));
            Assert.That(code, Does.Not.Contain("\"Slate400\""));
        });
    }

    [Test]
    public void SnackbarVisualConfig_ResolvesThemeTokens_AndAppShellHasNoHardCodedRedYellow()
    {
        var palette = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ActionPrimaryLight"] = "#134E4A",
            ["SurfaceElevatedDark"] = "#232E2A",
            ["TextInverseLight"] = "#FFFFFF",
            ["TextPrimaryDark"] = "#F5F3EF",
            ["TextBrandDark"] = "#2DD4BF"
        };

        var light = SnackbarVisualConfig.Resolve(isDark: false, key => palette.GetValueOrDefault(key));
        var dark = SnackbarVisualConfig.Resolve(isDark: true, key => palette.GetValueOrDefault(key));
        var appShell = File.ReadAllText(Locate("RoomToRentRadar/AppShell.xaml.cs"));

        Assert.Multiple(() =>
        {
            Assert.That(light.BackgroundHex, Is.EqualTo("#134E4A"));
            Assert.That(light.TextHex, Is.EqualTo("#FFFFFF"));
            Assert.That(light.ActionTextHex, Is.EqualTo("#2DD4BF"));
            Assert.That(light.CornerRadius, Is.EqualTo(12));

            Assert.That(dark.BackgroundHex, Is.EqualTo("#232E2A"));
            Assert.That(dark.TextHex, Is.EqualTo("#F5F3EF"));
            Assert.That(dark.ActionTextHex, Is.EqualTo("#2DD4BF"));
            Assert.That(dark.CornerRadius, Is.EqualTo(12));

            Assert.That(appShell, Does.Not.Contain("#FF3300"));
            Assert.That(appShell, Does.Not.Contain("Colors.Yellow"));
            Assert.That(appShell, Does.Not.Contain("CornerRadius(0)"));
            Assert.That(appShell, Does.Contain("SnackbarVisualConfig.Resolve"));
        });
    }

    private static string Locate(string relativePath)
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, relativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate {relativePath}.");
    }
}
