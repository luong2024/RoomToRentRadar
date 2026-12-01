using RoomToRentRadar.Ports.Models.Amenities;
using RoomToRentRadar.Shared.Amenities;

namespace RoomToRentRadar.UseCases.Amenities;

/// <summary>
/// Batches the six categories into the fewest provider queries: categories that
/// share a radius are fetched with one request that includes all their types.
/// </summary>
public static class AmenitySearchPlanner
{
    /// <summary>Places Nearby Search accepts at most 20 results per request.</summary>
    public const int ProviderMaxResultsPerRequest = 20;

    public static IReadOnlyList<AmenitySearchPlan> CreatePlans(NearbyAmenitiesOptions options)
        => Enum.GetValues<AmenityCategory>()
            .GroupBy(options.RadiusKmFor)
            .OrderByDescending(group => group.Key)
            .Select(group => new AmenitySearchPlan(
                group.SelectMany(AmenityCategoryMapper.ProviderTypesFor)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(type => type, StringComparer.Ordinal)
                    .ToArray(),
                group.Key,
                ProviderMaxResultsPerRequest))
            .ToArray();
}
