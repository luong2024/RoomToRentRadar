namespace RoomToRentRadar.Shared.Amenities;

/// <summary>
/// Deterministic provider-type-to-group mapping shared by the backend and its
/// tests (US16 AC2). A place is assigned to exactly one group: the first group in
/// <see cref="CategoryOrder"/> whose provider type set matches. Unknown or
/// unmapped provider types are ignored; places with no mapped type are dropped.
/// </summary>
public static class AmenityCategoryMapping
{
    /// <summary>
    /// Fixed group order: also the precedence order when a place carries types
    /// from more than one group, and the order the API returns groups in.
    /// </summary>
    public static readonly IReadOnlyList<AmenityCategory> CategoryOrder =
    [
        AmenityCategory.Education,
        AmenityCategory.Shopping,
        AmenityCategory.Transport,
        AmenityCategory.Healthcare,
        AmenityCategory.Administration,
        AmenityCategory.FoodLeisure
    ];

    /// <summary>
    /// Provider place types requested per group. The coverage list is the one
    /// required by AC2: schools at all levels, libraries, wet markets, grocery and
    /// convenience chains, malls, bus/train/metro stations, parking, hospitals,
    /// clinics, pharmacies, police, local government, post office, ATM/bank, food
    /// streets, cafes, parks and gyms/yoga.
    /// </summary>
    public static readonly IReadOnlyDictionary<AmenityCategory, IReadOnlyList<string>> ProviderTypesByCategory =
        new Dictionary<AmenityCategory, IReadOnlyList<string>>
        {
            [AmenityCategory.Education] =
            [
                "preschool",
                "primary_school",
                "secondary_school",
                "school",
                "university",
                "library"
            ],
            [AmenityCategory.Shopping] =
            [
                "market",
                "supermarket",
                "convenience_store",
                "grocery_store",
                "department_store",
                "shopping_mall"
            ],
            [AmenityCategory.Transport] =
            [
                "bus_station",
                "train_station",
                "subway_station",
                "light_rail_station",
                "transit_station",
                "parking"
            ],
            [AmenityCategory.Healthcare] =
            [
                "hospital",
                "pharmacy",
                "doctor",
                "dentist",
                "medical_lab"
            ],
            [AmenityCategory.Administration] =
            [
                "police",
                "city_hall",
                "local_government_office",
                "post_office",
                "atm",
                "bank"
            ],
            [AmenityCategory.FoodLeisure] =
            [
                "restaurant",
                "cafe",
                "food_court",
                "meal_takeaway",
                "park",
                "national_park",
                "gym",
                "yoga_studio"
            ]
        };

    private static readonly Dictionary<string, AmenityCategory> CategoryByType = BuildLookup();

    /// <summary>
    /// Maps a provider result to its single group, or <c>null</c> when none of its
    /// types is mapped.
    /// </summary>
    public static AmenityCategory? MapCategory(IEnumerable<string>? providerTypes)
    {
        if (providerTypes is null)
        {
            return null;
        }

        var matchedGroups = new HashSet<AmenityCategory>();
        foreach (var type in providerTypes)
        {
            if (type is null)
            {
                continue;
            }

            if (CategoryByType.TryGetValue(type.Trim().ToLowerInvariant(), out var category))
            {
                matchedGroups.Add(category);
            }
        }

        foreach (var category in CategoryOrder)
        {
            if (matchedGroups.Contains(category))
            {
                return category;
            }
        }

        return null;
    }

    private static Dictionary<string, AmenityCategory> BuildLookup()
    {
        var lookup = new Dictionary<string, AmenityCategory>(StringComparer.Ordinal);
        foreach (var (category, types) in ProviderTypesByCategory)
        {
            foreach (var type in types)
            {
                lookup[type] = category;
            }
        }

        return lookup;
    }
}
