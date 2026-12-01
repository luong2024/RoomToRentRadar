namespace RoomToRentRadar.Shared.Nearby;

public sealed record NearbyAmenityGroupDto(
    AmenityCategory Category,
    double RadiusKm,
    IReadOnlyList<NearbyAmenityItemDto> Items);
