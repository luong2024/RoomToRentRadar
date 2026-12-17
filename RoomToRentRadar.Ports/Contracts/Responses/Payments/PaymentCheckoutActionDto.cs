namespace RoomToRentRadar.Ports.Contracts.Responses.Payments;

/// <summary>Matches <c>PaymentCheckoutActionDto</c> in <c>docs/api/openapi.payment.proposed.yaml</c> 1:1 (BR-PAY-05).</summary>
public sealed record PaymentCheckoutActionDto(
    string LaunchType,
    string LaunchUrl,
    DateTime ExpiresAtUtc);
