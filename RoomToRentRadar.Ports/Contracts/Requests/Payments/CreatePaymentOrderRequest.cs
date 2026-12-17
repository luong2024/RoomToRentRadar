namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

/// <summary>
/// Matches <c>CreatePaymentOrderRequest</c> in <c>docs/api/openapi.payment.proposed.yaml</c> 1:1 (BR-PAY-01, GUARDRAILS 1.5.1).
/// <see cref="PurposeType"/> stays a raw string so the use case can whitelist it against <c>PaymentPurposeType</c>
/// and return <c>400 PAYMENT_INVALID_PURPOSE</c> instead of a model-binding <c>400 VALIDATION_FAILED</c>.
/// </summary>
public sealed record CreatePaymentOrderRequest(string PurposeType, string RoomId);
