using RoomToRentRadar.Ports.Contracts.Common;

namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

public sealed record ReconcilePendingPaymentsCommand(
    PaymentReconciliationCursor? After = null,
    string? CorrelationId = null)
{
    public const int MaxOrdersPerSweep = 100;
}
