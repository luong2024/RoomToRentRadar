namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

/// <summary>
/// Input of <c>operationId: receiveSepayPaymentNotification</c> (POST /api/webhooks/payments/sepay, UC-55, BR-PAY-09).
/// <see cref="RawBodyUtf8"/> is the untouched request body so authentication runs before any parsing or model binding.
/// </summary>
public sealed record ProcessSepayWebhookCommand(
    ReadOnlyMemory<byte> RawBodyUtf8,
    string? SecretKeyHeader,
    string? CorrelationId = null);
