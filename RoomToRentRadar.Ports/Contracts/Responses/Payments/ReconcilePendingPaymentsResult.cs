using RoomToRentRadar.Ports.Contracts.Common;

namespace RoomToRentRadar.Ports.Contracts.Responses.Payments;

public sealed record ReconcilePendingPaymentsResult(
    int ProcessedCount,
    bool HasMore,
    PaymentReconciliationCursor? LastProcessedCursor);
