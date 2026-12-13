namespace RoomToRentRadar.Ports.Contracts.Responses.Rooms;

/// <summary>
/// Matches <c>CompareRoomValueMetricsDto</c> in <c>docs/api/openapi.yaml</c> 1:1: value-based comparison
/// metrics per compared room (rent per m², estimated monthly cost per m², estimated move-in cost and the
/// monthly cost breakdown) used by Best Value highlighting (BR-CPR-04).
/// </summary>
public sealed record CompareRoomValueMetricsDto(
    long? RentPerM2Vnd,
    long? EstimatedMonthlyCostPerM2Vnd,
    long? EstimatedMoveInCostVnd,
    MonthlyCostBreakdownDto MonthlyCostBreakdown
);
