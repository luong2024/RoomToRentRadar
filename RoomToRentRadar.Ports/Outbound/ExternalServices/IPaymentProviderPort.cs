using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;

namespace RoomToRentRadar.Ports.Outbound.ExternalServices;

/// <summary>Normalized outcome of a provider order-detail lookup (BR-PAY-08, BR-PAY-12, BR-PAY-13).</summary>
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

/// <summary>Input for signing one auto-submitting checkout form locally (BR-PAY-05).</summary>
public sealed record PaymentCheckoutFormBuildRequest(
    string PaymentOrderId,
    int AttemptNumber,
    string ProviderOrderRef,
    long AmountVnd,
    PaymentCurrency Currency,
    Uri ReturnUrl);

/// <summary>Locally signed checkout form; the browser posts it to <see cref="FormActionUrl"/>.</summary>
public sealed record PaymentSignedCheckoutForm(
    Uri FormActionUrl,
    string FormActionOrigin,
    IReadOnlyDictionary<string, string> FormFields);

/// <summary>
/// Result of authenticating and normalizing a raw provider webhook body (BR-PAY-09).
/// Unauthenticated calls carry only <see cref="PayloadSha256"/>; authenticated malformed payloads are
/// represented by <see cref="IsMalformedPayload"/> instead of leaking provider details.
/// </summary>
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

/// <summary>Normalized provider order-detail lookup result used by cancel and reconciliation (BR-PAY-08/12/13).</summary>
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

/// <summary>
/// Outbound payment provider port (ADR-016 §1, BR-PAY-05/08/12/13). Implemented by the SePay adapter;
/// network timeouts or 5xx raise <c>PaymentProviderUnavailableException</c> instead of faking an outcome.
/// </summary>
public interface IPaymentProviderPort
{
    PaymentProvider Provider { get; }

    PaymentSignedCheckoutForm BuildSignedCheckoutForm(PaymentCheckoutFormBuildRequest request);

    PaymentWebhookAuthResult AuthenticateAndNormalizeWebhook(ReadOnlySpan<byte> rawBodyUtf8, string? secretKeyHeader);

    Task<PaymentProviderOrderLookupResult> LookupOrderAsync(string providerOrderRef, CancellationToken ct = default);
}
