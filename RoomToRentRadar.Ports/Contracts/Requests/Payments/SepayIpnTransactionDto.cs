namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

public sealed record SepayIpnTransactionDto(
    string TransactionId,
    string TransactionStatus,
    string TransactionAmount,
    string TransactionCurrency);
