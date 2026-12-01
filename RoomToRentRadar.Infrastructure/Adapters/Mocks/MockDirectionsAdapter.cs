using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Infrastructure.Adapters.Mocks;

/// <summary>
/// Development-only deterministic directions mock (ADR-007, GUARDRAILS §1.5.4).
/// Produces a 3-point route and turn steps from Haversine distance when routing is mocked.
/// </summary>
public sealed class MockDirectionsAdapter : IDirectionsPort
{
    private const double DrivingDetourFactor = 1.3;
    private const double WalkingDetourFactor = 1.15;
    private const double MotorbikeSpeedKmPerHour = 30.0;
    private const double WalkingSpeedKmPerHour = 5.0;

    public Task<DirectionsPortResult?> GetDirectionsAsync(
        double originLat,
        double originLng,
        double destinationLat,
        double destinationLng,
        TravelMode mode,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (mode is not (TravelMode.Motorbike or TravelMode.Walking))
        {
            return Task.FromResult<DirectionsPortResult?>(null);
        }

        var straightKm = HaversineDistanceCalculator.CalculateDistanceKm(
            originLat, originLng, destinationLat, destinationLng);
        if (!double.IsFinite(straightKm))
        {
            return Task.FromResult<DirectionsPortResult?>(null);
        }

        var effectiveKm = Math.Max(0.2, straightKm);
        var detour = mode == TravelMode.Motorbike ? DrivingDetourFactor : WalkingDetourFactor;
        var speedKmH = mode == TravelMode.Motorbike ? MotorbikeSpeedKmPerHour : WalkingSpeedKmPerHour;

        var totalMeters = Math.Max(200, (int)Math.Round(effectiveKm * detour * 1000.0, MidpointRounding.AwayFromZero));
        var totalSeconds = Math.Max(60, (int)Math.Round((totalMeters / 1000.0) / speedKmH * 3600.0, MidpointRounding.AwayFromZero));

        var firstLegMeters = totalMeters / 2;
        var secondLegMeters = totalMeters - firstLegMeters;
        var firstLegSeconds = totalSeconds / 2;
        var secondLegSeconds = totalSeconds - firstLegSeconds;

        // Deterministic L-shaped elbow point between origin and destination.
        var elbow = new GeoPoint(originLat, destinationLng);
        var path = new List<GeoPoint>
        {
            new(originLat, originLng),
            elbow,
            new(destinationLat, destinationLng)
        };

        var steps = new List<DirectionsPortStep>
        {
            new(ManeuverType.Depart, "Đường Z115", firstLegMeters, firstLegSeconds, 0, 1, null),
            new(ManeuverType.TurnRight, "Đường Quyết Thắng", secondLegMeters, secondLegSeconds, 1, 2, null),
            new(ManeuverType.Arrive, null, 0, 0, 2, 2, null)
        };

        return Task.FromResult<DirectionsPortResult?>(
            new DirectionsPortResult(totalMeters, totalSeconds, path, steps));
    }
}
