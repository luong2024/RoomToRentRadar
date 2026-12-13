using RoomToRentRadarUIAppiumTests.Support;

namespace RoomToRentRadarUIAppiumTests.Journeys;

[TestFixture]
public sealed class US04_FilterRoomsJourney : JourneyBase
{
    [Test]
    public void Filters_MaxDistance1KmThenClear_FiltersAndRestoresRooms()
    {
        GoToExploreAsGuestWithDefaultCampusAndNoFilters();
        App.WaitForVisible(Locators.RoomCard);

        // J3a: open Filters -> select <= 1 km -> Apply
        App.Tap(Locators.ExploreFiltersButton);
        App.ScrollToAndTap(Locators.FiltersMaxDistance1Km);
        App.Tap(Locators.FiltersApplyButton);

        App.WaitForVisible(Locators.ActiveFilterChip);
        App.WaitForVisible(Locators.RoomCardDistance);

        var filteredDistances = App.FindAllVisible(Locators.RoomCardDistance)
            .Select(el => new { Raw = el.Text, Km = DistanceParser.ParseKm(el.Text) })
            .ToList();
        Assert.That(filteredDistances, Is.Not.Empty, "Expected filtered room cards within 1 km.");

        foreach (var item in filteredDistances)
        {
            Assert.That(
                item.Km,
                Is.LessThanOrEqualTo(1.0),
                $"Expected room distance <= 1.0 km after applying filter, but got '{item.Raw}' ({item.Km} km).");
        }

        // J3b: Clear filters -> chip disappears -> rooms > 1 km appear when scrolling
        App.Tap(Locators.ExploreClearFiltersButton);
        App.WaitUntilGone(Locators.ActiveFilterChip);
        App.WaitForVisible(Locators.RoomCardDistance);

        var foundOver1Km = false;
        for (var swipe = 0; swipe < 8 && !foundOver1Km; swipe++)
        {
            foundOver1Km = App.FindAllVisible(Locators.RoomCardDistance)
                .Select(el => DistanceParser.ParseKm(el.Text))
                .Any(km => km > 1.0);

            if (!foundOver1Km)
            {
                App.ScrollDown(0.75);
            }
        }

        Assert.That(foundOver1Km, Is.True, "Expected rooms > 1.0 km to reappear after clearing filters.");
    }
}
