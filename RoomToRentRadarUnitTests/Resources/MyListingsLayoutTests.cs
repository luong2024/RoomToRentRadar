using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace RoomToRentRadarUnitTests.Resources;

[TestFixture]
public class MyListingsLayoutTests
{
    private static readonly XNamespace MauiNs = "http://schemas.microsoft.com/dotnet/2021/maui";
    private static readonly XNamespace XNs = "http://schemas.microsoft.com/winfx/2009/xaml";

    [Test]
    public void MyListingsHeader_SetsExplicitRectangleStrokeShape()
    {
        var doc = XDocument.Load(Locate("RoomToRentRadar/Pages/MyListingsPage.xaml"));
        var rootGrid = doc.Root!.Element(MauiNs + "Grid")!;
        var headerBorder = rootGrid.Elements(MauiNs + "Border")
            .Single(b => (string?)b.Attribute(MauiNs + "Grid.Row") == "0" || (string?)b.Attribute("Grid.Row") == "0");

        Assert.That((string?)headerBorder.Attribute("StrokeShape"), Is.EqualTo("Rectangle"));
    }

    [Test]
    public void MyListingsStatusChips_HasTrailingScrollPadding()
    {
        var doc = XDocument.Load(Locate("RoomToRentRadar/Pages/MyListingsPage.xaml"));
        var chipScroll = doc.Descendants(MauiNs + "ScrollView")
            .Single(s => (string?)s.Attribute("Orientation") == "Horizontal");

        var padding = ((string?)chipScroll.Attribute("Padding") ?? string.Empty)
            .Split(',', StringSplitOptions.TrimEntries)
            .Select(double.Parse)
            .ToArray();

        Assert.That(padding, Has.Length.EqualTo(4));
        Assert.That(padding[2], Is.GreaterThanOrEqualTo(24));
    }

    [Test]
    public void MyListingsCardActionRow_IsFullWidthLeftAlignedWithViewAndHouseRulesActions()
    {
        var path = Locate("RoomToRentRadar/Pages/MyListingsPage.xaml");
        var raw = File.ReadAllText(path);
        var doc = XDocument.Load(path);

        var emojiRegex = new Regex(@"[\uD83C-\uDBFF][\uDC00-\uDFFF]|[\u2600-\u27BF]", RegexOptions.CultureInvariant);
        var dataTemplates = doc.Descendants(MauiNs + "DataTemplate").ToList();
        var actionFlex = doc.Descendants(MauiNs + "FlexLayout")
            .Single(f => f.Descendants().Any(d => d.Name.LocalName == "RadaButton"));

        Assert.Multiple(() =>
        {
            Assert.That((string?)doc.Root?.Attribute(XNs + "DataType"), Is.EqualTo("vm:MyListingsPageModel"));
            Assert.That(dataTemplates, Is.Not.Empty);
            foreach (var template in dataTemplates)
            {
                Assert.That((string?)template.Attribute(XNs + "DataType"), Is.Not.Null.And.Not.Empty);
            }

            Assert.That((string?)actionFlex.Attribute("JustifyContent"), Is.EqualTo("Start"));
            Assert.That(raw, Does.Contain("MyListings_Action_View"));
            Assert.That(raw, Does.Contain("MyListings_Action_HouseRules"));
            Assert.That(raw, Does.Contain("OpenHouseRulesCommand"));
            Assert.That(emojiRegex.IsMatch(raw), Is.False);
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
