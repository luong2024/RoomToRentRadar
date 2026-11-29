using System.Globalization;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Search.Core;

namespace RoomToRentRadarUnitTests.Search;

[TestFixture]
public class SavedSearchHelperTests
{
    [SetUp]
    public void SetUp() => LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));

    [TearDown]
    public void TearDown() => LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));

    [Test]
    public void ToSearchCriteriaDto_WithPolygonAndNewestSort_ClampsSortToDistance()
    {
        var criteria = new RoomSearchCriteria
        {
            CampusId = "ICTU",
            MaxRentVnd = 2_500_000,
            Sort = "newest"
        };
        var polygon = new[]
        {
            new GeoPoint(21.580, 105.800),
            new GeoPoint(21.580, 105.815),
            new GeoPoint(21.592, 105.815)
        };

        var dto = SavedSearchHelper.ToSearchCriteriaDto(criteria, "ICTU", polygon);

        Assert.Multiple(() =>
        {
            Assert.That(dto.Sort, Is.EqualTo("distance"));
            Assert.That(dto.Polygon, Has.Count.EqualTo(3));
            Assert.That(dto.MaxRentVnd, Is.EqualTo(2_500_000));
        });
    }

    [Test]
    public void ToRoomSearchCriteria_RoundTripsFiltersAndDefaultSort()
    {
        var dto = new SearchCriteriaDto(
            "TNUT",
            1_000_000,
            3_000_000,
            15,
            30,
            new[] { RoomType.BoardingRoom },
            2.0,
            "price_asc",
            null);

        var criteria = SavedSearchHelper.ToRoomSearchCriteria(dto, "TNUT");

        Assert.Multiple(() =>
        {
            Assert.That(criteria.CampusId, Is.EqualTo("TNUT"));
            Assert.That(criteria.MinRentVnd, Is.EqualTo(1_000_000));
            Assert.That(criteria.MaxRentVnd, Is.EqualTo(3_000_000));
            Assert.That(criteria.RoomTypes, Is.EquivalentTo(new[] { RoomType.BoardingRoom }));
            Assert.That(criteria.Sort, Is.EqualTo("price_asc"));
        });
    }

    [Test]
    public void SuggestDefaultName_AlwaysFitsWithinMaxLength()
    {
        var longCampus = new string('A', 60);
        var dto = new SearchCriteriaDto("ICTU", null, 2_500_000, null, null, null, null, "distance", null);

        var name = SavedSearchHelper.SuggestDefaultName(dto, longCampus);

        Assert.That(name.Length, Is.LessThanOrEqualTo(SavedSearch.MaxNameLength));
        Assert.That(name, Is.Not.Empty);
    }

    [Test]
    public void DraftStore_ConsumesDraftAndMapAreaOnce()
    {
        var store = new SavedSearchDraftStore();
        var dto = new SearchCriteriaDto("ICTU", null, null, null, null, null, null, "distance", null);
        store.SetPendingDraft(new SavedSearchDraft(dto, "ICTU", false), resumeAfterSignIn: true);
        store.SetPendingMapArea(new PendingMapAreaDraft("TUAF", "TUAF", [new GeoPointDto(21.58, 105.80)]));

        Assert.Multiple(() =>
        {
            Assert.That(store.ConsumeResumeAfterSignIn(), Is.True);
            Assert.That(store.ConsumeResumeAfterSignIn(), Is.False);
            Assert.That(store.ConsumePendingDraft(), Is.Not.Null);
            Assert.That(store.ConsumePendingDraft(), Is.Null);
            var area = store.ConsumePendingMapArea();
            Assert.That(area, Is.Not.Null);
            Assert.That(area!.CampusId, Is.EqualTo("TUAF"));
            Assert.That(area.Polygon, Has.Count.EqualTo(1));
            Assert.That(store.ConsumePendingMapArea(), Is.Null);
        });
    }

    [Test]
    public void BuildSummary_NoFilters_UsesCampusDisplayName()
    {
        var dto = new SearchCriteriaDto("tuaf-id", null, null, null, null, null, null, "distance", null);

        var summary = SavedSearchHelper.BuildSummary(dto, "TUAF");

        Assert.That(summary, Is.EqualTo("All rooms near TUAF"));
    }
}
