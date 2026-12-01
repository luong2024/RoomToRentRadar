using RoomToRentRadar.Shared.Nearby;

namespace RoomToRentRadar.Infrastructure.Places;

/// <summary>Places API (New) included types used to ask for each amenity category.</summary>
internal static class PlacesTypeCodes
{
    public static IReadOnlyList<string> For(AmenityCategory category) => category switch
    {
        AmenityCategory.Education =>
            ["school", "primary_school", "secondary_school", "university", "library"],
        AmenityCategory.Shopping =>
            ["supermarket", "convenience_store", "grocery_store", "shopping_mall"],
        AmenityCategory.Transport =>
            ["bus_station", "train_station", "subway_station", "light_rail_station", "parking"],
        AmenityCategory.Health =>
            ["hospital", "pharmacy", "doctor", "dentist", "gym"],
        AmenityCategory.Administration =>
            ["police", "local_government_office", "city_hall", "post_office", "atm", "bank"],
        AmenityCategory.FoodLeisure =>
            ["restaurant", "cafe", "park", "movie_theater"],
        _ => throw new ArgumentOutOfRangeException(nameof(category), category, null)
    };

    public static IReadOnlyList<string> Distinct(IEnumerable<AmenityCategory> categories)
        => categories
            .SelectMany(For)
            .Distinct(StringComparer.Ordinal)
            .ToList();
}
