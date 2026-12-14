namespace RoomToRentRadar.Domain.ValueObjects;

/// <summary>
/// Value-based comparison metrics per compared room (BR-CPR-04): rent per m², estimated monthly cost
/// per m² (BR-LST-03), estimated move-in cost (first month's rent + deposit) and the monthly cost breakdown.
/// </summary>
public sealed record RoomValueMetrics(
    long? RentPerM2Vnd,
    long? EstimatedMonthlyCostPerM2Vnd,
    long? EstimatedMoveInCostVnd,
    MonthlyCostBreakdown MonthlyCostBreakdown
);
