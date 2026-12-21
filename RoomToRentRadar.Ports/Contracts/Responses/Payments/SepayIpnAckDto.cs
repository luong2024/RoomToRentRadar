using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Responses.Payments;

public sealed record SepayIpnAckDto(
    bool Received,
    PaymentWebhookProcessingStatus ProcessingStatus,
    string? PaymentOrderId);
