using OpenQA.Selenium;
using RoomToRentRadarUIAppiumTests.Support;

namespace RoomToRentRadarUIAppiumTests.Journeys;

[TestFixture]
public sealed class US01_BrowseListingsJourney : JourneyBase
{
    [Test]
    public void Explore_GuestBrowsesListings_SortedByDistanceAndScrollsToMore()
    {
        GoToExploreAsGuestWithDefaultCampusAndNoFilters();

        App.WaitForVisible(Locators.RoomCard);
        App.WaitForVisible(Locators.RoomCardDistance);

        var cards = App.FindAllVisible(Locators.RoomCard);
        Assert.That(cards.Count, Is.GreaterThanOrEqualTo(1), "Expected at least one RoomCard on Explore.");

        var completeCardCount = 0;
        foreach (var card in cards)
        {
            var priceNodes = card.FindElements(App.Id(Locators.RoomCardPrice));
            var distNodes = card.FindElements(App.Id(Locators.RoomCardDistance));
            if (priceNodes.Count > 0 && distNodes.Count > 0)
            {
                Assert.That(priceNodes[0].Text?.Trim(), Is.Not.Empty, "RoomCardPrice should not be empty.");
                Assert.That(distNodes[0].Text?.Trim(), Is.Not.Empty, "RoomCardDistance should not be empty.");
                completeCardCount++;
            }
        }

        Assert.That(completeCardCount, Is.GreaterThanOrEqualTo(1), "Expected at least one RoomCard with visible price and distance.");

        var visibleDistances = App.FindAllVisible(Locators.RoomCardDistance)
            .Select(el => DistanceParser.ParseKm(el.Text))
            .ToList();
        Assert.That(visibleDistances, Is.Not.Empty);

        for (var i = 1; i < visibleDistances.Count; i++)
        {
            Assert.That(
                visibleDistances[i],
                Is.GreaterThanOrEqualTo(visibleDistances[i - 1]),
                $"Expected distances to be sorted non-descending, but index {i - 1} ({visibleDistances[i - 1]} km) > index {i} ({visibleDistances[i]} km).");
        }

        var initialTitles = App.FindAllVisible(Locators.RoomCardTitle)
            .Select(el => el.Text?.Trim() ?? string.Empty)
            .Where(t => !string.IsNullOrEmpty(t))
            .ToHashSet(StringComparer.Ordinal);
        Assert.That(initialTitles, Is.Not.Empty);

        var sawDifferentCard = false;
        for (var swipe = 0; swipe < 3 && !sawDifferentCard; swipe++)
        {
            App.ScrollDown(0.70);
            try
            {
                var wait = App.CreateWait(TimeSpan.FromSeconds(5));
                sawDifferentCard = wait.Until(_ =>
                {
                    var currentTitles = App.FindAllVisible(Locators.RoomCardTitle)
                        .Select(el => el.Text?.Trim() ?? string.Empty)
                        .Where(t => !string.IsNullOrEmpty(t));
                    return currentTitles.Any(t => !initialTitles.Contains(t));
                });
            }
            catch (WebDriverTimeoutException)
            {
                // Scroll again if the first swipe only moved partial height.
            }
        }

        Assert.That(sawDifferentCard, Is.True, "Scrolling Explore should reveal additional room cards.");
    }
}
