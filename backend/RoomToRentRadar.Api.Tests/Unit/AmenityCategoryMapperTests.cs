using RoomToRentRadar.Shared.Amenities;
using RoomToRentRadar.UseCases.Amenities;

namespace RoomToRentRadar.Api.Tests.Unit;

[TestFixture]
public sealed class AmenityCategoryMapperTests
{
    [TestCase("school", AmenityCategory.Education)]
    [TestCase("primary_school", AmenityCategory.Education)]
    [TestCase("secondary_school", AmenityCategory.Education)]
    [TestCase("university", AmenityCategory.Education)]
    [TestCase("library", AmenityCategory.Education)]
    [TestCase("hospital", AmenityCategory.Healthcare)]
    [TestCase("doctor", AmenityCategory.Healthcare)]
    [TestCase("dentist", AmenityCategory.Healthcare)]
    [TestCase("pharmacy", AmenityCategory.Healthcare)]
    [TestCase("medical_lab", AmenityCategory.Healthcare)]
    [TestCase("physiotherapist", AmenityCategory.Healthcare)]
    [TestCase("bus_station", AmenityCategory.Transport)]
    [TestCase("train_station", AmenityCategory.Transport)]
    [TestCase("subway_station", AmenityCategory.Transport)]
    [TestCase("light_rail_station", AmenityCategory.Transport)]
    [TestCase("transit_station", AmenityCategory.Transport)]
    [TestCase("parking", AmenityCategory.Transport)]
    [TestCase("parking_lot", AmenityCategory.Transport)]
    [TestCase("parking_garage", AmenityCategory.Transport)]
    [TestCase("supermarket", AmenityCategory.Shopping)]
    [TestCase("convenience_store", AmenityCategory.Shopping)]
    [TestCase("grocery_store", AmenityCategory.Shopping)]
    [TestCase("market", AmenityCategory.Shopping)]
    [TestCase("shopping_mall", AmenityCategory.Shopping)]
    [TestCase("department_store", AmenityCategory.Shopping)]
    [TestCase("cafe", AmenityCategory.FoodLeisure)]
    [TestCase("restaurant", AmenityCategory.FoodLeisure)]
    [TestCase("food_court", AmenityCategory.FoodLeisure)]
    [TestCase("gym", AmenityCategory.FoodLeisure)]
    [TestCase("park", AmenityCategory.FoodLeisure)]
    [TestCase("police", AmenityCategory.SecurityAdministration)]
    [TestCase("city_hall", AmenityCategory.SecurityAdministration)]
    [TestCase("local_government_office", AmenityCategory.SecurityAdministration)]
    [TestCase("post_office", AmenityCategory.SecurityAdministration)]
    [TestCase("atm", AmenityCategory.SecurityAdministration)]
    [TestCase("bank", AmenityCategory.SecurityAdministration)]
    public void Map_KnownProviderType_MapsToExpectedCategory(
        string providerType,
        AmenityCategory expected)
    {
        Assert.That(AmenityCategoryMapper.Map([providerType]), Is.EqualTo(expected));
    }

    [Test]
    public void Map_UnknownTypesOnly_ReturnsNull()
    {
        Assert.That(
            AmenityCategoryMapper.Map(["natural_feature", "locality", "establishment"]),
            Is.Null);
    }

    [Test]
    public void Map_EmptyTypes_ReturnsNull()
    {
        Assert.That(AmenityCategoryMapper.Map([]), Is.Null);
    }

    [Test]
    public void Map_SeveralMappedTypes_UsesFixedPrecedenceRegardlessOfOrder()
    {
        Assert.Multiple(() =>
        {
            Assert.That(
                AmenityCategoryMapper.Map(["atm", "hospital"]),
                Is.EqualTo(AmenityCategory.Healthcare));
            Assert.That(
                AmenityCategoryMapper.Map(["hospital", "atm"]),
                Is.EqualTo(AmenityCategory.Healthcare));
            Assert.That(
                AmenityCategoryMapper.Map(["park", "school"]),
                Is.EqualTo(AmenityCategory.Education));
        });
    }

    [Test]
    public void ProviderTypesFor_EveryCategory_RoundTripsThroughMap()
    {
        foreach (var category in Enum.GetValues<AmenityCategory>())
        {
            var types = AmenityCategoryMapper.ProviderTypesFor(category);

            Assert.That(types, Is.Not.Empty, $"Category {category} has no provider types.");
            Assert.That(
                types.Select(type => AmenityCategoryMapper.Map([type])),
                Is.All.EqualTo(category),
                $"Category {category} has a type that maps elsewhere.");
        }
    }
}
