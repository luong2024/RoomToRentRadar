namespace RoomToRentRadar.Ports.Models.Payments;

/// <summary>Signed form payload posted to the SePay checkout initialization endpoint.</summary>
public sealed record PaymentCheckoutPayload(
    Uri CheckoutUrl,
    IReadOnlyDictionary<string, string> FormFields);

/// <summary>Parsed, secret-verified SePay IPN webhook values.</summary>
public sealed record PaymentIpnData(
    string NotificationType,
    string TxnRef,
    long Amount,
    string? OrderStatus,
    string? ProviderTransactionId,
    string? TransactionStatus);

/// <summary>Order status returned by SePay's server-to-server order detail API.</summary>
public sealed record PaymentOrderStatus(
    string TxnRef,
    long Amount,
    bool IsCaptured,
    string? ProviderTransactionId);

public enum PaymentIpnOutcome
{
    Confirmed,
    AlreadyConfirmed,
    InvalidSecret,
    InvalidPayload,
    OrderNotFound,
    AmountMismatch,
    Ignored
}

public sealed record PaymentIpnResult(PaymentIpnOutcome Outcome, string Message);

public sealed record PaymentReturnResult(bool IsValid, Guid? BookingId, string Result);
