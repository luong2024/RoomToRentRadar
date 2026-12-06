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

public enum PaymentOrderStatusOutcome
{
    Found,
    NotFound,
    Unconfigured,
    ProviderError
}

public sealed record PaymentOrderStatusResult(
    PaymentOrderStatusOutcome Outcome,
    PaymentOrderStatus? Status)
{
    public static PaymentOrderStatusResult Found(PaymentOrderStatus status)
        => new(PaymentOrderStatusOutcome.Found, status);

    public static PaymentOrderStatusResult NotFound()
        => new(PaymentOrderStatusOutcome.NotFound, null);

    public static PaymentOrderStatusResult Unconfigured()
        => new(PaymentOrderStatusOutcome.Unconfigured, null);

    public static PaymentOrderStatusResult ProviderError()
        => new(PaymentOrderStatusOutcome.ProviderError, null);
}

public enum PaymentSettlementOutcome
{
    Settled,
    AlreadySettled,
    BookingAlreadyTerminal,
    NotCaptured
}

public enum PaymentIpnOutcome
{
    Confirmed,
    AlreadyConfirmed,
    PaidAfterTerminal,
    InvalidSecret,
    InvalidPayload,
    OrderNotFound,
    AmountMismatch,
    Ignored
}

public sealed record PaymentIpnResult(PaymentIpnOutcome Outcome, string Message);

public sealed record PaymentReturnResult(bool IsValid, Guid? BookingId, string Result);
