namespace RoomToRentRadar.Shared.Amenities;

public sealed record NearbyAmenityItemDto(
    string Name,
    double Lat,
    double Lng,
    int DistanceMeters,
    string DistanceText,
    string? Address,
    double? Rating);
