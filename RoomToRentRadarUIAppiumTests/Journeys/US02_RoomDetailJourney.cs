using RoomToRentRadarUIAppiumTests.Support;

namespace RoomToRentRadarUIAppiumTests.Journeys;

[TestFixture]
public sealed class US02_RoomDetailJourney : JourneyBase
{
    [Test]
    public void RoomDetail_TapFirstCard_MatchesTitleHasPriceAndReturnsToList()
    {
        GoToExploreAsGuestWithDefaultCampusAndNoFilters();

        var cardTitle = App.WaitForVisible(Locators.RoomCardTitle).Text?.Trim();
        Assert.That(cardTitle, Is.Not.Null.And.Not.Empty);

        App.Tap(Locators.RoomCard);

        App.WaitForVisible(Locators.RoomDetailContent);
        var detailTitle = App.WaitForVisible(Locators.RoomDetailTitle).Text?.Trim();
        var detailPrice = App.WaitForVisible(Locators.RoomDetailPrice).Text?.Trim();

        Assert.That(detailTitle, Is.EqualTo(cardTitle));
        Assert.That(detailPrice, Is.Not.Null.And.Not.Empty);

        App.Tap(Locators.RoomDetailBackButton);

        App.WaitForVisible(Locators.ExploreRoomsList);
        App.WaitForVisible(Locators.RoomCard);
    }
}
