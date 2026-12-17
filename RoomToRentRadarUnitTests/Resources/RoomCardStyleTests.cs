using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace RoomToRentRadarUnitTests.Resources;

[TestFixture]
public class RoomCardStyleTests
{
    private static readonly XNamespace MauiNs = "http://schemas.microsoft.com/dotnet/2021/maui";
    private static readonly XNamespace XNs = "http://schemas.microsoft.com/winfx/2009/xaml";

    [Test]
    public void RoomCardView_HasPhotoFirstHierarchy_CompiledBindings_48DpTargets_AndNoHardCodedHex()
    {
        var path = Locate("RoomToRentRadar/Pages/Controls/Cards/RoomCardView.xaml");
        var raw = File.ReadAllText(path);
        var doc = XDocument.Load(path);

        var hexRegex = new Regex(@"#[0-9A-Fa-f]{6,8}\b", RegexOptions.CultureInvariant);
        var emojiRegex = new Regex(@"[\uD83C-\uDBFF][\uDC00-\uDFFF]|[\u2600-\u27BF]", RegexOptions.CultureInvariant);

        var namedElements = doc.Descendants()
            .Select(el => (string?)el.Attribute(XNs + "Name"))
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToHashSet(StringComparer.Ordinal);

        Assert.Multiple(() =>
        {
            Assert.That((string?)doc.Root?.Attribute(XNs + "DataType"), Is.EqualTo("cards:RoomCardView"));
            Assert.That(hexRegex.IsMatch(raw), Is.False, "RoomCardView.xaml must use semantic tokens, not hard-coded hex.");
            Assert.That(emojiRegex.IsMatch(raw), Is.False, "RoomCardView.xaml must not contain emoji icons.");
            Assert.That(raw, Does.Contain("{Binding Room.RoomTypeText}"));
            Assert.That(raw, Does.Contain("{Binding Room.EstimatedMotorbikeText}"));
            Assert.That(raw, Does.Contain("OverlayScrimDark"));
            Assert.That(raw, Does.Not.Contain("Margin=\"0,2,104,0\""));
            Assert.That(raw, Does.Contain("WidthRequest=\"48\""));
            Assert.That(raw, Does.Contain("HeightRequest=\"48\""));
            Assert.That(namedElements, Does.Contain("HeartGlyph"));
            Assert.That(namedElements, Does.Contain("ComparePill"));
            Assert.That(namedElements, Does.Contain("CompareGlyph"));
            Assert.That(namedElements, Does.Contain("CompareLabel"));

            var priceLabel = doc.Descendants(MauiNs + "Label")
                .Single(l => (string?)l.Attribute("AutomationId") == "RoomCardPrice");
            Assert.That((string?)priceLabel.Attribute("MaxLines"), Is.EqualTo("1"));
            Assert.That(priceLabel.Parent?.Name.LocalName, Is.EqualTo("VerticalStackLayout"),
                "Price label must occupy its own full-width row so 130% OS font scaling never squeezes or wraps prices.");

            var badgeFlex = doc.Descendants(MauiNs + "FlexLayout")
                .FirstOrDefault(f => (string?)f.Attribute("Wrap") == "Wrap"
                    && f.Value.Length == 0
                    && f.Descendants(MauiNs + "Label").Any(l => (string?)l.Attribute("Text") == "{Binding Room.AreaFormatted}"));
            Assert.That(badgeFlex, Is.Not.Null,
                "Area and Furnishing pills must live in a wrapping FlexLayout below the price row.");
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
