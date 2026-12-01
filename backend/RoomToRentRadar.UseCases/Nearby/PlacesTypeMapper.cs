using RoomToRentRadar.Ports.Models.Nearby;
using RoomToRentRadar.Shared.Nearby;

namespace RoomToRentRadar.UseCases.Nearby;

/// <summary>
/// Deterministic provider-type to category mapping. The primary type wins; the remaining
/// types act as a fallback. Anything unknown is dropped from the response.
/// </summary>
public static class PlacesTypeMapper
{
    private static readonly Dictionary<string, AmenityCategory> TypeMap = new(StringComparer.OrdinalIgnoreCase)
    {
        // Education
        ["school"] = AmenityCategory.Education,
        ["primary_school"] = AmenityCategory.Education,
        ["secondary_school"] = AmenityCategory.Education,
        ["kindergarten"] = AmenityCategory.Education,
        ["university"] = AmenityCategory.Education,
        ["library"] = AmenityCategory.Education,
        // Shopping
        ["supermarket"] = AmenityCategory.Shopping,
        ["convenience_store"] = AmenityCategory.Shopping,
        ["grocery_store"] = AmenityCategory.Shopping,
        ["shopping_mall"] = AmenityCategory.Shopping,
        ["market"] = AmenityCategory.Shopping,
        // Transport
        ["bus_station"] = AmenityCategory.Transport,
        ["bus_stop"] = AmenityCategory.Transport,
        ["train_station"] = AmenityCategory.Transport,
        ["subway_station"] = AmenityCategory.Transport,
        ["light_rail_station"] = AmenityCategory.Transport,
        ["transit_station"] = AmenityCategory.Transport,
        ["parking"] = AmenityCategory.Transport,
        // Health
        ["hospital"] = AmenityCategory.Health,
        ["clinic"] = AmenityCategory.Health,
        ["pharmacy"] = AmenityCategory.Health,
        ["doctor"] = AmenityCategory.Health,
        ["dentist"] = AmenityCategory.Health,
        ["gym"] = AmenityCategory.Health,
        // Administration
        ["police"] = AmenityCategory.Administration,
        ["local_government_office"] = AmenityCategory.Administration,
        ["city_hall"] = AmenityCategory.Administration,
        ["post_office"] = AmenityCategory.Administration,
        ["atm"] = AmenityCategory.Administration,
        ["bank"] = AmenityCategory.Administration,
        // Food & leisure
        ["restaurant"] = AmenityCategory.FoodLeisure,
        ["cafe"] = AmenityCategory.FoodLeisure,
        ["park"] = AmenityCategory.FoodLeisure,
        ["movie_theater"] = AmenityCategory.FoodLeisure
    };

    public static bool TryMap(PlacesPlace place, out AmenityCategory category)
    {
        if (place.PrimaryType is { Length: > 0 } primaryType
            && TypeMap.TryGetValue(primaryType, out category))
        {
            return true;
        }

        foreach (var type in place.Types)
        {
            if (TypeMap.TryGetValue(type, out category))
            {
                return true;
            }
        }

        category = default;
        return false;
    }
}
