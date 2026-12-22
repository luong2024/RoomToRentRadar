using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;

namespace RoomToRentRadar.Ports.Outbound.ExternalServices;

public enum PaymentProviderLookupOutcome
{
    NotFoundAtProvider = 1,
    Pending = 2,
    Captured = 3,
    TerminalAttemptFailed = 4,
    TerminalOrderFailed = 5,
    Voided = 6,
    Contradictory = 7
}

public sealed record PaymentCheckoutFormBuildRequest(
    string PaymentOrderId,
    int AttemptNumber,
    string ProviderOrderRef,
    long AmountVnd,
    PaymentCurrency Currency,
    Uri ReturnUrl);

public sealed record PaymentSignedCheckoutForm(
    Uri FormActionUrl,
    string FormActionOrigin,
    IReadOnlyDictionary<string, string> FormFields);

public sealed record PaymentWebhookAuthResult(
    bool IsAuthenticated,
    string PayloadSha256,
    SepayIpnRequest? NormalizedPayload,
    bool IsMalformedPayload = false)
{
    public static PaymentWebhookAuthResult Rejected(string payloadSha256) =>
        new(IsAuthenticated: false, payloadSha256, NormalizedPayload: null, IsMalformedPayload: false);

    public static PaymentWebhookAuthResult Authenticated(string payloadSha256, SepayIpnRequest normalizedPayload) =>
        new(IsAuthenticated: true, payloadSha256, normalizedPayload, IsMalformedPayload: false);

    public static PaymentWebhookAuthResult Malformed(string payloadSha256) =>
        new(IsAuthenticated: true, payloadSha256, NormalizedPayload: null, IsMalformedPayload: true);
}

public sealed record PaymentProviderOrderLookupResult(
    PaymentProviderLookupOutcome Outcome,
    string ProviderOrderRef,
    string? ProviderOrderStatus,
    string? ProviderTransactionStatus,
    string? ProviderInternalOrderId,
    string? ProviderTransactionRef,
    string? ReportedAmountRaw,
    string? ReportedCurrency,
    string? NormalizedFailureCode);

public interface IPaymentProviderPort
{
    PaymentProvider Provider { get; }

    PaymentSignedCheckoutForm BuildSignedCheckoutForm(PaymentCheckoutFormBuildRequest request);

    PaymentWebhookAuthResult AuthenticateAndNormalizeWebhook(ReadOnlySpan<byte> rawBodyUtf8, string? secretKeyHeader);

    Task<PaymentProviderOrderLookupResult> LookupOrderAsync(string providerOrderRef, CancellationToken ct = default);
}
