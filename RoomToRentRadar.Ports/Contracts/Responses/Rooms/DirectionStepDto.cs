using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Responses.Rooms;

/// <summary>Matches <c>DirectionStepDto</c> in <c>docs/api/openapi.yaml</c> 1:1 (US05, UC-18).</summary>
public sealed record DirectionStepDto(
    ManeuverType Maneuver,
    string? StreetName,
    int DistanceMeters,
    int DurationSeconds,
    int PathStartIndex,
    int PathEndIndex,
    int? RoundaboutExit
);
