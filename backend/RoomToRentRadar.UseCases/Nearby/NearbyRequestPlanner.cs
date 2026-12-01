using RoomToRentRadar.Ports.Models.Nearby;
using RoomToRentRadar.Shared.Nearby;

namespace RoomToRentRadar.UseCases.Nearby;

/// <summary>
/// Groups the requested categories by radius so one provider request covers every
/// category that shares a search radius.
/// </summary>
public static class NearbyRequestPlanner
{
    public static IReadOnlyList<PlacesSearchRequest> Plan(
        double centerLatitude,
        double centerLongitude,
        IReadOnlyList<AmenityCategory>? categories,
        double? radiusKm)
    {
        var selected = (categories is { Count: > 0 } ? categories : Enum.GetValues<AmenityCategory>())
            .Distinct()
            .ToList();

        if (radiusKm is { } radius)
        {
            return [new PlacesSearchRequest(centerLatitude, centerLongitude, radius, selected)];
        }

        return selected
            .GroupBy(NearbyLimits.DefaultRadiusKm)
            .OrderBy(group => group.Key)
            .Select(group => new PlacesSearchRequest(centerLatitude, centerLongitude, group.Key, group.ToList()))
            .ToList();
    }
}
