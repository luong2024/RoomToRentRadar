namespace RoomToRentRadar.Shared.Amenities;

/// <summary>
/// One provider place reduced to the fields the provider's caching terms allow.
/// <paramref name="DistanceKm"/> is always computed server-side from the listing
/// (or map centre) with <c>GeoDistance.HaversineKm</c>; provider distances are
/// never trusted (US16 AC3).
/// </summary>
public sealed record NearbyAmenityDto(
    string Id,
    string Name,
    AmenityCategory Category,
    double Lat,
    double Lng,
    double DistanceKm,
    string? Address,
    double? Rating);

/// <summary>
/// One of the six groups. <paramref name="RadiusKm"/> is the configured search
/// radius for the group and is echoed so the app can word its empty state.
/// Groups with no results carry an empty item list, never an error (US16 AC1).
/// </summary>
public sealed record AmenityGroupDto(
    AmenityCategory Category,
    double RadiusKm,
    IReadOnlyList<NearbyAmenityDto> Items);

/// <summary>
/// Response for both the listing section and the map endpoint.
/// <paramref name="Stale"/> is true when at least one group was served from
/// cache after the provider failed; <paramref name="Unavailable"/> is true when
/// at least one group had neither fresh nor stale data. <paramref name="FetchedAt"/>
/// is the oldest fetch timestamp among the served groups (US16 AC4, AC5, AC10).
/// </summary>
public sealed record NearbyAmenitiesResponse(
    DateTime? FetchedAt,
    bool Stale,
    bool Unavailable,
    string Attribution,
    IReadOnlyList<AmenityGroupDto> Groups);
