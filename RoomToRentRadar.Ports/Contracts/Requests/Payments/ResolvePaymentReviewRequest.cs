using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

/// <summary>Matches <c>ResolvePaymentReviewRequest</c> in <c>docs/api/openapi.payment.proposed.yaml</c> 1:1 (BR-PAY-14).</summary>
public sealed record ResolvePaymentReviewRequest(
    PaymentReviewResolutionAction Action,
    string? Note = null);
