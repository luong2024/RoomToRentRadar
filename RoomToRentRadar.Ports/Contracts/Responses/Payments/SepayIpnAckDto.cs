using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Responses.Payments;

/// <summary>Matches <c>SepayIpnAckDto</c> in <c>docs/api/openapi.payment.proposed.yaml</c> 1:1 (BR-PAY-09..11).</summary>
public sealed record SepayIpnAckDto(
    bool Received,
    PaymentWebhookProcessingStatus ProcessingStatus,
    string? PaymentOrderId);
