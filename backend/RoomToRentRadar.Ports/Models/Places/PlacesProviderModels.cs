namespace RoomToRentRadar.Ports.Models.Places;

/// <summary>
/// One provider nearby-search call. All provider types of a group are batched
/// into a single request (AC6); <paramref name="RadiusMeters"/> is the group cap.
/// </summary>
public sealed record PlacesSearchRequest(
    double CenterLat,
    double CenterLng,
    int RadiusMeters,
    IReadOnlyList<string> IncludedTypes,
    int MaxResults);

/// <summary>
/// A provider place reduced to the fields the caching terms allow. Provider
/// distances are never part of the model: distance is always recomputed
/// server-side (AC3).
/// </summary>
public sealed record PlaceResult(
    string ProviderId,
    string Name,
    IReadOnlyList<string> Types,
    double Lat,
    double Lng,
    string? Address,
    double? Rating);
