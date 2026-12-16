using System.Globalization;
using System.Xml.Linq;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadarUnitTests.Resources;

/// <summary>ADR-014: a floating card never covers the tile credit, whatever the font size.</summary>
[TestFixture]
public sealed class MapAttributionClearanceTests
{
    private static readonly XName Name = XName.Get("Name", "http://schemas.microsoft.com/winfx/2009/xaml");

    [Test]
    public void PreviewCard_BottomMargin_ClearsTheWholeCreditTapArea()
    {
        var app = Path.Combine(FindRepositoryRoot(), "RoomToRentRadar");
        var card = XDocument.Load(Path.Combine(app, "Pages", "MapPage.xaml")).Descendants()
            .Single(element => (string?)element.Attribute(Name) == "PreviewPanel");
        var cardBottom = double.Parse(card.Attribute("Margin")!.Value.Split(',')[3], CultureInfo.InvariantCulture);

        Assert.That(cardBottom, Is.GreaterThanOrEqualTo(GetRequiredCreditClearance(app)));
    }

    [Test]
    public void BottomCards_BottomPadding_ClearsTheWholeCreditTapArea()
    {
        var app = Path.Combine(FindRepositoryRoot(), "RoomToRentRadar");
        var bottomCards = XDocument.Load(Path.Combine(app, "Pages", "MapPage.xaml")).Descendants()
            .Single(element =>
                element.Name.LocalName == "VerticalStackLayout"
                && (string?)element.Attribute("VerticalOptions") == "End"
                && (string?)element.Attribute("IsVisible") == "{Binding IsNoPanel}");
        var paddingBottom = double.Parse(bottomCards.Attribute("Padding")!.Value.Split(',')[3], CultureInfo.InvariantCulture);

        Assert.That(paddingBottom, Is.GreaterThanOrEqualTo(GetRequiredCreditClearance(app)));
    }

    private static double GetRequiredCreditClearance(string appDir)
    {
        var pill = XDocument.Load(Path.Combine(appDir, "Pages", "Controls", "MapAttributionPill.xaml")).Root!;
        var tokens = XDocument.Load(Path.Combine(appDir, "Resources", "Styles", "Spacing.xaml")).Descendants();
        var token = pill.Attribute("MinimumHeightRequest")!.Value["{StaticResource ".Length..^1];
        var pillHeight = double.Parse(
            tokens.Single(element => element.Attributes().Any(attribute => attribute.Value == token)).Value,
            CultureInfo.InvariantCulture);
        var pillBottom = AttributionLayoutCalculator.Compute(MapAttributionMode.Standard, 0).BottomMargin;
        return pillBottom + pillHeight;
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "RoomToRentRadar.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
