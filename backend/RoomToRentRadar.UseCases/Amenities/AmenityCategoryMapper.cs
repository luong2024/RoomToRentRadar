using RoomToRentRadar.Shared.Amenities;

namespace RoomToRentRadar.UseCases.Amenities;

/// <summary>
/// Deterministic provider-type to category mapping. The ordered table also defines
/// the precedence when a place carries several mapped types, so the result never
/// depends on the order the provider returns its types in. Unmapped types are
/// ignored by the caller.
/// </summary>
public static class AmenityCategoryMapper
{
    private static readonly (string Type, AmenityCategory Category)[] OrderedTypes =
    [
        ("school", AmenityCategory.Education),
        ("primary_school", AmenityCategory.Education),
        ("secondary_school", AmenityCategory.Education),
        ("university", AmenityCategory.Education),
        ("library", AmenityCategory.Education),

        ("hospital", AmenityCategory.Healthcare),
        ("doctor", AmenityCategory.Healthcare),
        ("dentist", AmenityCategory.Healthcare),
        ("pharmacy", AmenityCategory.Healthcare),
        ("medical_lab", AmenityCategory.Healthcare),
        ("physiotherapist", AmenityCategory.Healthcare),

        ("bus_station", AmenityCategory.Transport),
        ("train_station", AmenityCategory.Transport),
        ("subway_station", AmenityCategory.Transport),
        ("light_rail_station", AmenityCategory.Transport),
        ("transit_station", AmenityCategory.Transport),
        ("parking", AmenityCategory.Transport),
        ("parking_lot", AmenityCategory.Transport),
        ("parking_garage", AmenityCategory.Transport),

        ("supermarket", AmenityCategory.Shopping),
        ("convenience_store", AmenityCategory.Shopping),
        ("grocery_store", AmenityCategory.Shopping),
        ("market", AmenityCategory.Shopping),
        ("shopping_mall", AmenityCategory.Shopping),
        ("department_store", AmenityCategory.Shopping),

        ("cafe", AmenityCategory.FoodLeisure),
        ("restaurant", AmenityCategory.FoodLeisure),
        ("food_court", AmenityCategory.FoodLeisure),
        ("gym", AmenityCategory.FoodLeisure),
        ("park", AmenityCategory.FoodLeisure),

        ("police", AmenityCategory.SecurityAdministration),
        ("city_hall", AmenityCategory.SecurityAdministration),
        ("local_government_office", AmenityCategory.SecurityAdministration),
        ("post_office", AmenityCategory.SecurityAdministration),
        ("atm", AmenityCategory.SecurityAdministration),
        ("bank", AmenityCategory.SecurityAdministration)
    ];

    public static AmenityCategory? Map(IEnumerable<string> providerTypes)
    {
        var typeSet = providerTypes as ISet<string>
            ?? new HashSet<string>(providerTypes, StringComparer.Ordinal);

        foreach (var (type, category) in OrderedTypes)
        {
            if (typeSet.Contains(type))
            {
                return category;
            }
        }

        return null;
    }

    public static IReadOnlyList<string> ProviderTypesFor(AmenityCategory category)
        => OrderedTypes
            .Where(entry => entry.Category == category)
            .Select(entry => entry.Type)
            .ToArray();
}
