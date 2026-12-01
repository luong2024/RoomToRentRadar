namespace RoomToRentRadar.Shared.Amenities;

public sealed record NearbyAmenitiesDto(
    Guid ListingId,
    IReadOnlyList<NearbyAmenityGroupDto> Groups,
    DateTime FetchedAtUtc,
    bool Stale,
    bool Unavailable,
    string Attribution);
