using RoomToRentRadar.Shared.Nearby;

namespace RoomToRentRadar.Ports.Models.Nearby;

public sealed record PlacesSearchRequest(
    double Latitude,
    double Longitude,
    double RadiusKm,
    IReadOnlyList<AmenityCategory> Categories);

public sealed record PlacesPlace(
    string Name,
    string? PrimaryType,
    IReadOnlyList<string> Types,
    double Latitude,
    double Longitude,
    string? Address,
    double? Rating);

public sealed record PlacesSearchResult(IReadOnlyList<PlacesPlace> Places);
