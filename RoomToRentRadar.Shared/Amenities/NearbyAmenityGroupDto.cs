namespace RoomToRentRadar.Shared.Amenities;

public sealed record NearbyAmenityGroupDto(
    AmenityCategory Category,
    IReadOnlyList<NearbyAmenityItemDto> Items);
