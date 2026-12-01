namespace RoomToRentRadar.Shared.Nearby;

public sealed record NearbyAmenityItemDto(
    string Name,
    AmenityCategory Category,
    int DistanceM,
    double Latitude,
    double Longitude,
    string? Address,
    double? Rating);
