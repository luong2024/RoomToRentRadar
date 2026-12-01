using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Infrastructure.Adapters.Mocks;

/// <summary>
/// Development-only deterministic routing mock (ADR-007, GUARDRAILS §1.5.4).
/// Simulates road routing distances and durations from Haversine distance when ORS is mocked.
/// </summary>
public sealed class MockTravelTimeAdapter : ITravelTimePort
{
    public Task<RoutingModesResult?> GetRoutesAsync(
        double originLat,
        double originLng,
        double destinationLat,
        double destinationLng,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var straightKm = HaversineDistanceCalculator.CalculateDistanceKm(
            originLat, originLng, destinationLat, destinationLng);
        if (!double.IsFinite(straightKm))
        {
            return Task.FromResult<RoutingModesResult?>(null);
        }

        var (drivingMeters, drivingSeconds, walkingMeters, walkingSeconds) =
            TravelTimeEstimator.EstimateRoadLegs(straightKm);

        var result = new RoutingModesResult(
            Driving: new RouteLegResult(drivingMeters, drivingSeconds),
            Walking: new RouteLegResult(walkingMeters, walkingSeconds));

        return Task.FromResult<RoutingModesResult?>(result);
    }
}
