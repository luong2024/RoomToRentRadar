using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Ports.Outbound.ExternalServices;

/// <summary>Single maneuver step returned by the outbound directions service.</summary>
public sealed record DirectionsPortStep(
    ManeuverType Maneuver,
    string? StreetName,
    int DistanceMeters,
    int DurationSeconds,
    int PathStartIndex,
    int PathEndIndex,
    int? RoundaboutExit);

/// <summary>Routed geometry and turn steps returned by <see cref="IDirectionsPort"/>.</summary>
public sealed record DirectionsPortResult(
    int DistanceMeters,
    int DurationSeconds,
    IReadOnlyList<GeoPoint> Path,
    IReadOnlyList<DirectionsPortStep> Steps);

/// <summary>
/// Outbound routing service port for in-app turn-by-turn directions (ADR-007, BR-DIR-01..03).
/// Implementations enforce timeout and return <c>null</c> when routing is unavailable.
/// </summary>
public interface IDirectionsPort
{
    Task<DirectionsPortResult?> GetDirectionsAsync(
        double originLat,
        double originLng,
        double destinationLat,
        double destinationLng,
        TravelMode mode,
        CancellationToken ct = default);
}
