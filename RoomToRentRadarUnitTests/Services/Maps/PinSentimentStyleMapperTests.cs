using System.Xml.Linq;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadarUnitTests.Services.Maps;

/// <summary>T16.3: sentiment color mapping, WCAG AA contrast, and cluster preservation (US16 AC3).</summary>
[TestFixture]
public class PinSentimentStyleMapperTests
{
    [Test]
    public void AllRatingTiers_HaveDistinctFillTokens_AndMeetWcagAaContrast()
    {
        var tiers = Enum.GetValues<RatingTier>();
        var styles = tiers.Select(PinSentimentStyleMapper.GetStyle).ToList();

        Assert.That(styles.Select(s => s.FillToken).ToList(), Is.Unique);

        foreach (var style in styles)
        {
            var contrast = PinSentimentStyleMapper.CalculateContrastRatio(
                style.TextFallbackHex,
                style.FillFallbackHex);
            Assert.That(contrast, Is.GreaterThanOrEqualTo(4.5),
                $"Pin text/fill contrast for {style.Tier} ({style.TextFallbackHex} on {style.FillFallbackHex}) must meet WCAG AA >= 4.5:1.");
        }
    }

    [Test]
    public void UnknownRatingTier_FallsBackToUnrated()
    {
        var style = PinSentimentStyleMapper.GetStyle((RatingTier)999);
        Assert.That(style.Tier, Is.EqualTo(RatingTier.Unrated));
    }

    [Test]
    public void PinClusterer_PreservesRatingTier_OnSingleAndSelectedPins()
    {
        var pins = new[]
        {
            new MapPin("r-high", new GeoPoint(21.5851, 105.8066), "2.5M", RatingTier.High),
            new MapPin("r-low", new GeoPoint(21.5951, 105.8166), "1.8M", RatingTier.Low)
        };

        var clusters = PinClusterer.Group(pins, metersPerDip: 1.0, selectedRoomId: "r-low");

        Assert.That(clusters, Has.Count.EqualTo(2));
        Assert.Multiple(() =>
        {
            Assert.That(clusters[0].Pins[0].RatingTier, Is.EqualTo(RatingTier.High));
            Assert.That(clusters[0].IsSelected, Is.False);
            Assert.That(clusters[1].Pins[0].RatingTier, Is.EqualTo(RatingTier.Low));
            Assert.That(clusters[1].IsSelected, Is.True);
        });
    }

    [TestCase(RatingTier.High, "MapPinHighFill", "#15803D", "MapPinHighOutline", "#14532D", "MapPinHighText", "#FFFFFF")]
    [TestCase(RatingTier.Medium, "MapPinMediumFill", "#B45309", "MapPinMediumOutline", "#78350F", "MapPinMediumText", "#FFFFFF")]
    [TestCase(RatingTier.Low, "MapPinLowFill", "#DC2626", "MapPinLowOutline", "#991B1B", "MapPinLowText", "#FFFFFF")]
    [TestCase(RatingTier.Unrated, "MapPinUnratedFill", "#FFFFFF", "MapPinUnratedOutline", "#CBD5E1", "MapPinUnratedText", "#1E293B")]
    public void GetStyle_EachRatingTier_ReturnsExpectedTokensAndFallbackHex(
        RatingTier tier,
        string fillToken,
        string fillHex,
        string outlineToken,
        string outlineHex,
        string textToken,
        string textHex)
    {
        var style = PinSentimentStyleMapper.GetStyle(tier);

        Assert.Multiple(() =>
        {
            Assert.That(style.Tier, Is.EqualTo(tier));
            Assert.That(style.FillToken, Is.EqualTo(fillToken));
            Assert.That(style.FillFallbackHex, Is.EqualTo(fillHex));
            Assert.That(style.OutlineToken, Is.EqualTo(outlineToken));
            Assert.That(style.OutlineFallbackHex, Is.EqualTo(outlineHex));
            Assert.That(style.TextToken, Is.EqualTo(textToken));
            Assert.That(style.TextFallbackHex, Is.EqualTo(textHex));
        });
    }

    [Test]
    public void AllRatingTierTokens_ExistInColorsXamlAndMatchFallbackHex()
    {
        var colorsPath = FindColorsXamlPath();
        var doc = XDocument.Load(colorsPath);
        XNamespace xNs = "http://schemas.microsoft.com/winfx/2009/xaml";

        var colorMap = doc.Descendants()
            .Where(e => e.Name.LocalName == "Color" && e.Attribute(xNs + "Key") is not null)
            .ToDictionary(
                e => e.Attribute(xNs + "Key")!.Value,
                e => e.Value.Trim(),
                StringComparer.Ordinal);

        foreach (var tier in Enum.GetValues<RatingTier>())
        {
            var style = PinSentimentStyleMapper.GetStyle(tier);
            Assert.Multiple(() =>
            {
                Assert.That(colorMap.TryGetValue(style.FillToken, out var fill), Is.True, $"Missing {style.FillToken} in Colors.xaml");
                Assert.That(fill, Is.EqualTo(style.FillFallbackHex).IgnoreCase);

                Assert.That(colorMap.TryGetValue(style.OutlineToken, out var outline), Is.True, $"Missing {style.OutlineToken} in Colors.xaml");
                Assert.That(outline, Is.EqualTo(style.OutlineFallbackHex).IgnoreCase);

                Assert.That(colorMap.TryGetValue(style.TextToken, out var text), Is.True, $"Missing {style.TextToken} in Colors.xaml");
                Assert.That(text, Is.EqualTo(style.TextFallbackHex).IgnoreCase);
            });
        }
    }

    [Test]
    public void PinClusterer_ZoomOutClustersMixedTiers_ZoomInPreservesIndividualTiers()
    {
        var pins = new[]
        {
            new MapPin("r-high", new GeoPoint(21.5851, 105.8066), "2.5M", RatingTier.High),
            new MapPin("r-low", new GeoPoint(21.5859, 105.8074), "1.8M", RatingTier.Low)
        };

        var zoomedOut = PinClusterer.Group(pins, metersPerDip: 15.0, selectedRoomId: null);
        var zoomedIn = PinClusterer.Group(pins, metersPerDip: 0.5, selectedRoomId: null);

        Assert.Multiple(() =>
        {
            Assert.That(zoomedOut, Has.Count.EqualTo(1));
            Assert.That(zoomedOut[0].Count, Is.EqualTo(2));

            Assert.That(zoomedIn, Has.Count.EqualTo(2));
            Assert.That(zoomedIn.Select(c => (c.Pins[0].RoomId, c.Pins[0].RatingTier)), Is.EquivalentTo(new[]
            {
                ("r-high", RatingTier.High),
                ("r-low", RatingTier.Low)
            }));
        });
    }

    private static string FindColorsXamlPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "RoomToRentRadar", "Resources", "Styles", "Colors.xaml");
            if (File.Exists(candidate))
            {
                return candidate;
            }
            dir = dir.Parent;
        }

        throw new FileNotFoundException("Could not locate RoomToRentRadar/Resources/Styles/Colors.xaml from test base directory.");
    }
}
