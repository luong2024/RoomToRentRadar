using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Services.Maps.Core;
using RoomToRentRadar.Services.Search.Core;

namespace RoomToRentRadarUnitTests.Services.Maps;

/// <summary>US05 AC2 / BR-SRCH-01, -04: the current filters and sort travel with the drawn area.</summary>
[TestFixture]
public class AreaSearchRequestFactoryTests
{
    private static readonly GeoPoint[] Area = [new(21.57, 105.79), new(21.57, 105.82), new(21.60, 105.80)];

    [Test]
    public void Create_CopiesFiltersCampusAndPoints()
    {
        var criteria = new RoomSearchCriteria
        {
            CampusId = "IGNORED",
            MinRentVnd = 1_000_000,
            MaxRentVnd = 3_000_000,
            MinAreaM2 = 10,
            MaxAreaM2 = 40,
            RoomTypes = [RoomType.BoardingRoom, RoomType.Dormitory],
            MaxDistanceKm = 5,
            Sort = "price_desc"
        };

        var request = AreaSearchRequestFactory.Create(criteria, "TNUT", Area);

        Assert.Multiple(() =>
        {
            Assert.That(request.CampusId, Is.EqualTo("TNUT"));
            Assert.That(request.MinRentVnd, Is.EqualTo(1_000_000));
            Assert.That(request.MaxRentVnd, Is.EqualTo(3_000_000));
            Assert.That(request.MinAreaM2, Is.EqualTo(10));
            Assert.That(request.MaxAreaM2, Is.EqualTo(40));
            Assert.That(request.RoomTypes, Is.EqualTo(new[] { RoomType.BoardingRoom, RoomType.Dormitory }));
            Assert.That(request.MaxDistanceKm, Is.EqualTo(5));
            Assert.That(request.Sort, Is.EqualTo("price_desc"));
            Assert.That(request.Polygon, Is.EqualTo(new GeoPointDto[]
            {
                new(21.57, 105.79), new(21.57, 105.82), new(21.60, 105.80)
            }));
        });
    }

    [Test]
    public void Create_NoRoomTypes_SendsNoRoomTypeFilter()
    {
        var request = AreaSearchRequestFactory.Create(RoomSearchCriteria.Default, "ICTU", Area);

        Assert.That(request.RoomTypes, Is.Null);
    }

    [TestCase(null, "distance")]
    [TestCase("distance", "distance")]
    [TestCase("price_asc", "price_asc")]
    [TestCase("price_desc", "price_desc")]
    [TestCase("newest", "distance")]
    [TestCase("something", "distance")]
    public void Create_Sort_IsAlwaysOneAnAreaAccepts(string? chosen, string expected)
    {
        var request = AreaSearchRequestFactory.Create(RoomSearchCriteria.Default with { Sort = chosen }, "ICTU", Area);

        Assert.That(request.Sort, Is.EqualTo(expected));
    }
}
