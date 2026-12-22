namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

public sealed record ResolvePaymentOrderReviewCommand(
    string AdminUserId,
    string PaymentOrderId,
    string? IfMatch,
    ResolvePaymentReviewRequest Request);
