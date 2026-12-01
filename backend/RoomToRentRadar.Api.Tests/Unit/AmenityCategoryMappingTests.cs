using RoomToRentRadar.Shared.Amenities;

namespace RoomToRentRadar.Api.Tests.Unit;

[TestFixture]
public sealed class AmenityCategoryMappingTests
{
    /// <summary>AC2 coverage list: every provider type the story names explicitly.</summary>
    private static readonly string[] RequiredProviderTypes =
    [
        "preschool",
        "primary_school",
        "secondary_school",
        "school",
        "university",
        "library",
        "market",
        "supermarket",
        "convenience_store",
        "grocery_store",
        "department_store",
        "shopping_mall",
        "bus_station",
        "train_station",
        "subway_station",
        "light_rail_station",
        "transit_station",
        "parking",
        "hospital",
        "pharmacy",
        "doctor",
        "dentist",
        "medical_lab",
        "police",
        "city_hall",
        "local_government_office",
        "post_office",
        "atm",
        "bank",
        "restaurant",
        "cafe",
        "food_court",
        "meal_takeaway",
        "park",
        "national_park",
        "gym",
        "yoga_studio"
    ];

    [Test]
    public void ProviderTypesByCategory_CoversAllSixGroups()
    {
        Assert.That(
            AmenityCategoryMapping.ProviderTypesByCategory.Keys,
            Is.EquivalentTo(AmenityCategoryMapping.CategoryOrder));
    }

    [Test]
    public void ProviderTypesByCategory_CoversEveryRequiredProviderType()
    {
        var mapped = AmenityCategoryMapping.ProviderTypesByCategory.Values
            .SelectMany(types => types)
            .ToHashSet(StringComparer.Ordinal);

        Assert.That(mapped, Is.SupersetOf(RequiredProviderTypes));
    }

    [Test]
    public void MapCategory_EachConfiguredType_MapsBackToItsOwnCategory()
    {
        foreach (var (category, types) in AmenityCategoryMapping.ProviderTypesByCategory)
        {
            foreach (var type in types)
            {
                Assert.That(
                    AmenityCategoryMapping.MapCategory([type]),
                    Is.EqualTo(category),
                    $"Expected '{type}' to map to {category}.");
            }
        }
    }

    [TestCase("casino")]
    [TestCase("stadium")]
    [TestCase("")]
    public void MapCategory_UnknownOrUnmappedType_IsIgnored(string type)
    {
        Assert.That(AmenityCategoryMapping.MapCategory([type]), Is.Null);
    }

    [Test]
    public void MapCategory_NoTypes_ReturnsNull()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AmenityCategoryMapping.MapCategory(null), Is.Null);
            Assert.That(AmenityCategoryMapping.MapCategory([]), Is.Null);
        });
    }

    [TestCase("university", "cafe", AmenityCategory.Education)]
    [TestCase("market", "transit_station", AmenityCategory.Shopping)]
    [TestCase("hospital", "bank", AmenityCategory.Healthcare)]
    [TestCase("atm", "cafe", AmenityCategory.Administration)]
    [TestCase("park", "restaurant", AmenityCategory.FoodLeisure)]
    [TestCase("subway_station", "pharmacy", AmenityCategory.Transport)]
    public void MapCategory_MultipleMatchingTypes_UsesFixedCategoryOrder(
        string first,
        string second,
        AmenityCategory expected)
    {
        Assert.That(
            AmenityCategoryMapping.MapCategory([first, second]),
            Is.EqualTo(expected));
    }

    [Test]
    public void MapCategory_IsCaseInsensitiveAndTrimsWhitespace()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AmenityCategoryMapping.MapCategory([" SCHOOL "]), Is.EqualTo(AmenityCategory.Education));
            Assert.That(AmenityCategoryMapping.MapCategory(["Cafe"]), Is.EqualTo(AmenityCategory.FoodLeisure));
        });
    }
}
