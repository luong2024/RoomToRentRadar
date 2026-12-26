namespace RoomToRentRadar.Ports.Contracts.Common;

public sealed record PaymentReconciliationCursor(DateTime ExpiresAtUtc, string PaymentOrderId);
