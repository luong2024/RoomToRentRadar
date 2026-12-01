namespace RoomToRentRadar.Shared.Nearby;

public sealed record NearbyAmenitiesDto(
    DateTime FetchedAtUtc,
    bool Stale,
    bool Unavailable,
    string? Attribution,
    IReadOnlyList<NearbyAmenityGroupDto> Groups);
