namespace RoomToRentRadar.Application.Ports.Outbound;

public enum GatewayCreateOutcome
{
    Created = 0,
    DefiniteRejection = 1,
    UncertainOrTimeout = 2
}

public enum GatewayTransactionState
{
    Pending = 0,
    Succeeded = 1,
    Failed = 2,
    Expired = 3,
    NotFound = 4,
    UncertainOrTimeout = 5
}

public sealed record GatewayCreatePaymentRequest(
    Guid TransactionId,
    string TransactionCode,
    decimal AmountVnd,
    string Currency,
    string OrderInfo,
    DateTimeOffset ExpiresAtUtc);

public sealed record GatewayCreatePaymentResult(
    GatewayCreateOutcome Outcome,
    string ProviderOrderId,
    string? PaymentUrl,
    string? ProviderResponseCode,
    string? ProviderResponseMessage,
    string? FailureCode = null,
    string? PaymentQrPayload = null);

public sealed record GatewayQueryTransactionRequest(
    string TransactionCode,
    string ProviderOrderId,
    decimal ExpectedAmountVnd,
    string ExpectedCurrency);

public sealed record GatewayQueryTransactionResult(
    GatewayTransactionState State,
    string? ProviderTransactionId,
    decimal? VerifiedAmount,
    string? VerifiedCurrency,
    DateTimeOffset? PaidAtUtc,
    string? ProviderResponseCode,
    string? ProviderResponseMessage,
    string? FailureCode = null,
    bool IsAwaitingUserConfirmation = false);

public sealed record GatewayWebhookPayload(
    string RawBody,
    IReadOnlyDictionary<string, string> Headers);

public sealed record GatewayVerifiedWebhookEvent(
    string Provider,
    string EventKey,
    string TransactionCode,
    string ProviderOrderId,
    string? ProviderTransactionId,
    decimal Amount,
    string Currency,
    GatewayTransactionState State,
    DateTimeOffset EventTimeUtc,
    string? ProviderResponseCode,
    string? ProviderResponseMessage,
    string? FailureCode = null);

public sealed record GatewayWebhookVerificationResult(
    bool IsSignatureValid,
    bool IsPayloadValid,
    string? RejectionCode,
    string? RejectionReason,
    GatewayVerifiedWebhookEvent? Event)
{
    public bool IsValid => IsSignatureValid && IsPayloadValid && Event is not null;

    public static GatewayWebhookVerificationResult InvalidSignature(string reason) =>
        new(false, true, "invalid_webhook_signature", reason, null);

    public static GatewayWebhookVerificationResult InvalidPayload(string code, string reason) =>
        new(false, false, code, reason, null);

    public static GatewayWebhookVerificationResult Valid(GatewayVerifiedWebhookEvent verifiedEvent) =>
        new(true, true, null, null, verifiedEvent);
}

/// <summary>
/// Outbound Hexagonal port isolating Application deposit use cases from specific sandbox
/// payment gateway protocols, HTTP clients, and cryptographic signature schemes (US21 / T21.1).
/// </summary>
public interface IDepositPaymentGateway
{
    bool IsEnabled { get; }

    string ProviderName { get; }

    string Environment { get; }

    decimal MinAmountVnd { get; }

    decimal MaxAmountVnd { get; }

    TimeSpan TransactionTtl { get; }

    Task<GatewayCreatePaymentResult> CreatePaymentAsync(
        GatewayCreatePaymentRequest request,
        CancellationToken cancellationToken = default);

    Task<GatewayQueryTransactionResult> QueryTransactionAsync(
        GatewayQueryTransactionRequest request,
        CancellationToken cancellationToken = default);

    GatewayWebhookVerificationResult VerifyAndParseWebhook(GatewayWebhookPayload payload);
}
