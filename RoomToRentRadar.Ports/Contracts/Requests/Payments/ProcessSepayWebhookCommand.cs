namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

public sealed record ProcessSepayWebhookCommand(
    ReadOnlyMemory<byte> RawBodyUtf8,
    string? SecretKeyHeader,
    string? CorrelationId = null);
