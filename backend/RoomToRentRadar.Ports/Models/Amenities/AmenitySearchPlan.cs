namespace RoomToRentRadar.Ports.Models.Amenities;

/// <summary>
/// One provider query: the amenity types that share a search radius, the radius
/// itself, and the maximum number of raw provider results to request.
/// </summary>
public sealed record AmenitySearchPlan(
    IReadOnlyList<string> IncludedTypes,
    double RadiusKm,
    int MaxResults);
