namespace RoomToRentRadar.Domain.Enums;

/// <summary>Turn maneuver types mapped from OpenRouteService step types (0..13), matching <c>ManeuverType</c> in <c>docs/api/openapi.yaml</c>.</summary>
public enum ManeuverType
{
    TurnLeft = 1,
    TurnRight = 2,
    SharpLeft = 3,
    SharpRight = 4,
    SlightLeft = 5,
    SlightRight = 6,
    Continue = 7,
    EnterRoundabout = 8,
    ExitRoundabout = 9,
    UTurn = 10,
    Arrive = 11,
    Depart = 12,
    KeepLeft = 13,
    KeepRight = 14
}
