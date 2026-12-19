namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

/// <summary>Normalized whitelisted transaction fields from a SePay IPN; never carries card or customer PII (BR-PAY-09).</summary>
public sealed record SepayIpnTransactionDto(
    string TransactionId,
    string TransactionStatus,
    string TransactionAmount,
    string TransactionCurrency);
