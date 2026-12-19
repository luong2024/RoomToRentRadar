namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

/// <summary>
/// Internal normalized camelCase projection of an authenticated SePay IPN (BR-PAY-09, ADR-016 §8).
/// Never model-bound from the raw snake_case HTTP body; it is produced only after <c>X-Secret-Key</c> authentication.
/// </summary>
public sealed record SepayIpnRequest(
    string NotificationId,
    string NotificationType,
    SepayIpnOrderDto Order,
    SepayIpnTransactionDto Transaction);
