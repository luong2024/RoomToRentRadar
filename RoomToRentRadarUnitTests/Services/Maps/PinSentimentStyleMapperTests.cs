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
}
