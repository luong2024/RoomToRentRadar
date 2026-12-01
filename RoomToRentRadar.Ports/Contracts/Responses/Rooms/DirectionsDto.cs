using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Responses.Rooms;

/// <summary>Matches <c>DirectionsDto</c> in <c>docs/api/openapi.yaml</c> 1:1 (US05, UC-18).</summary>
public sealed record DirectionsDto(
    TravelMode Mode,
    bool IsFallback,
    int StraightLineMeters,
    int DistanceMeters,
    int DurationSeconds,
    IReadOnlyList<GeoPointDto> Path,
    IReadOnlyList<DirectionStepDto> Steps
);
