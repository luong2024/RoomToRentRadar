namespace RoomToRentRadar.Ports.Models.Amenities;

/// <summary>
/// The provider fields the cache is allowed to store: place id, name, coordinates,
/// types, address and rating. Distances are always recomputed server-side.
/// </summary>
public sealed record ProviderPlace(
    string ProviderId,
    string Name,
    double Lat,
    double Lng,
    IReadOnlyList<string> Types,
    string? Address,
    double? Rating);
