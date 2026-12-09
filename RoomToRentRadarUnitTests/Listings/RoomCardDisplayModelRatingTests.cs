using System.Globalization;
using RoomToRentRadar.Pages.Controls.Cards.Models;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadarUnitTests.Listings;

[TestFixture]
public class RoomCardDisplayModelRatingTests
{
    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
    }

    [TearDown]
    public void TearDown()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
    }

    [Test]
    public void RatedCard_ShowsFormattedBadgeAndIncludesRatingInAccessibilityText()
    {
        var card = new RoomCardDisplayModel
        {
            Id = "room-1",
            Title = "Cozy Room",
            PricePerMonth = 2500000,
            AreaSquareMeters = 25,
            DistanceMeters = 800,
            AverageRating = 4.5,
            TotalReviews = 12
        };

        Assert.Multiple(() =>
        {
            Assert.That(card.HasRating, Is.True);
            Assert.That(card.RatingBadgeText, Is.EqualTo("4.5 (12)"));
            Assert.That(card.AccessibilityText, Does.Contain("4.5"));
            Assert.That(card.AccessibilityText, Does.Contain("12"));
        });
    }

    [Test]
    public void UnratedCard_HidesBadgeAndLeavesAccessibilityTextClean()
    {
        var card = new RoomCardDisplayModel
        {
            Id = "room-2",
            Title = "New Room",
            PricePerMonth = 2000000,
            AreaSquareMeters = 20,
            DistanceMeters = 500,
            AverageRating = null,
            TotalReviews = 0
        };

        Assert.Multiple(() =>
        {
            Assert.That(card.HasRating, Is.False);
            Assert.That(card.RatingBadgeText, Is.Empty);
            Assert.That(card.RatingAccessibilityText, Is.Empty);
        });
    }

    [TestCase(double.PositiveInfinity)]
    [TestCase(double.NegativeInfinity)]
    [TestCase(double.NaN)]
    public void NonFiniteAverageRating_HidesBadge(double nonFiniteRating)
    {
        var card = new RoomCardDisplayModel
        {
            Id = "room-3",
            Title = "Invalid Rating Room",
            PricePerMonth = 2000000,
            AreaSquareMeters = 20,
            DistanceMeters = 500,
            AverageRating = nonFiniteRating,
            TotalReviews = 3
        };

        Assert.Multiple(() =>
        {
            Assert.That(card.HasRating, Is.False);
            Assert.That(card.RatingBadgeText, Is.Empty);
            Assert.That(card.RatingAccessibilityText, Is.Empty);
        });
    }
}
