using System.Xml.Linq;

namespace RoomToRentRadarUnitTests.Resources;

[TestFixture]
public class IconographyConsistencyTests
{
    private static readonly XNamespace MauiNs = "http://schemas.microsoft.com/dotnet/2021/maui";

    [Test]
    public void GoogleSignInButton_UsesGoogleLogoSvg_NotGlobeGlyph()
    {
        var svgPath = Locate("RoomToRentRadar/Resources/Images/google_logo.svg");
        var svgDoc = XDocument.Load(svgPath);
        var loginRaw = File.ReadAllText(Locate("RoomToRentRadar/Pages/LoginPage.xaml"));

        Assert.Multiple(() =>
        {
            Assert.That(svgDoc.Root?.Name.LocalName, Is.EqualTo("svg"));
            Assert.That(loginRaw, Does.Contain("LeadingIcon=\"google_logo.png\""));
            Assert.That(loginRaw, Does.Not.Contain("globe_24_regular"));
        });
    }

    [Test]
    public void MapAndExploreFiltersButtons_UseUnifiedFilterGlyph()
    {
        var mapDoc = XDocument.Load(Locate("RoomToRentRadar/Pages/MapPage.xaml"));
        var exploreRaw = File.ReadAllText(Locate("RoomToRentRadar/Pages/Controls/Search/ExploreFilterBarControl.xaml"));

        var mapFilterButton = mapDoc.Descendants(MauiNs + "Button")
            .Single(b => (string?)b.Attribute("Command") == "{Binding OpenFiltersCommand}");
        var mapFilterGlyph = (string?)mapFilterButton.Descendants(MauiNs + "FontImageSource")
            .Single().Attribute("Glyph") ?? string.Empty;

        Assert.Multiple(() =>
        {
            Assert.That(mapFilterGlyph, Does.Contain("filter_20_regular"));
            Assert.That(mapFilterGlyph, Does.Not.Contain("options_20_regular"));
            Assert.That(exploreRaw, Does.Contain("filter_20_regular"));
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
