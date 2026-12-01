using RoomToRentRadar.Ports.Models.Nearby;
using RoomToRentRadar.Shared.Nearby;
using RoomToRentRadar.UseCases.Nearby;

namespace RoomToRentRadar.Api.Tests.Unit;

[TestFixture]
public sealed class PlacesTypeMapperTests
{
    [TestCase("school", AmenityCategory.Education)]
    [TestCase("primary_school", AmenityCategory.Education)]
    [TestCase("secondary_school", AmenityCategory.Education)]
    [TestCase("kindergarten", AmenityCategory.Education)]
    [TestCase("university", AmenityCategory.Education)]
    [TestCase("library", AmenityCategory.Education)]
    [TestCase("supermarket", AmenityCategory.Shopping)]
    [TestCase("convenience_store", AmenityCategory.Shopping)]
    [TestCase("grocery_store", AmenityCategory.Shopping)]
    [TestCase("shopping_mall", AmenityCategory.Shopping)]
    [TestCase("market", AmenityCategory.Shopping)]
    [TestCase("bus_station", AmenityCategory.Transport)]
    [TestCase("bus_stop", AmenityCategory.Transport)]
    [TestCase("train_station", AmenityCategory.Transport)]
    [TestCase("subway_station", AmenityCategory.Transport)]
    [TestCase("light_rail_station", AmenityCategory.Transport)]
    [TestCase("transit_station", AmenityCategory.Transport)]
    [TestCase("parking", AmenityCategory.Transport)]
    [TestCase("hospital", AmenityCategory.Health)]
    [TestCase("clinic", AmenityCategory.Health)]
    [TestCase("pharmacy", AmenityCategory.Health)]
    [TestCase("doctor", AmenityCategory.Health)]
    [TestCase("dentist", AmenityCategory.Health)]
    [TestCase("gym", AmenityCategory.Health)]
    [TestCase("police", AmenityCategory.Administration)]
    [TestCase("local_government_office", AmenityCategory.Administration)]
    [TestCase("city_hall", AmenityCategory.Administration)]
    [TestCase("post_office", AmenityCategory.Administration)]
    [TestCase("atm", AmenityCategory.Administration)]
    [TestCase("bank", AmenityCategory.Administration)]
    [TestCase("restaurant", AmenityCategory.FoodLeisure)]
    [TestCase("cafe", AmenityCategory.FoodLeisure)]
    [TestCase("park", AmenityCategory.FoodLeisure)]
    [TestCase("movie_theater", AmenityCategory.FoodLeisure)]
    public void TryMap_KnownPrimaryType_MapsToExpectedCategory(
        string providerType,
        AmenityCategory expected)
    {
        var place = Place(primaryType: providerType);

        Assert.Multiple(() =>
        {
            Assert.That(PlacesTypeMapper.TryMap(place, out var category), Is.True);
            Assert.That(category, Is.EqualTo(expected));
        });
    }

    [Test]
    public void TryMap_PrimaryTypeWinsOverTypes()
    {
        var place = Place(primaryType: "school", types: ["restaurant", "cafe"]);

        Assert.Multiple(() =>
        {
            Assert.That(PlacesTypeMapper.TryMap(place, out var category), Is.True);
            Assert.That(category, Is.EqualTo(AmenityCategory.Education));
        });
    }

    [Test]
    public void TryMap_FallsBackToTypesWhenPrimaryTypeIsMissing()
    {
        var place = Place(primaryType: null, types: ["point_of_interest", "supermarket"]);

        Assert.Multiple(() =>
        {
            Assert.That(PlacesTypeMapper.TryMap(place, out var category), Is.True);
            Assert.That(category, Is.EqualTo(AmenityCategory.Shopping));
        });
    }

    [Test]
    public void TryMap_UnknownTypes_AreDropped()
    {
        var place = Place(primaryType: "point_of_interest", types: ["establishment", "tourist_attraction"]);

        Assert.That(PlacesTypeMapper.TryMap(place, out _), Is.False);
    }

    [Test]
    public void TryMap_IsCaseInsensitive()
    {
        var place = Place(primaryType: "SCHOOL");

        Assert.Multiple(() =>
        {
            Assert.That(PlacesTypeMapper.TryMap(place, out var category), Is.True);
            Assert.That(category, Is.EqualTo(AmenityCategory.Education));
        });
    }

    private static PlacesPlace Place(string? primaryType, params string[] types)
        => new("Test place", primaryType, types, 10.7769, 106.7009, null, null);
}
