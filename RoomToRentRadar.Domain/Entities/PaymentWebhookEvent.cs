using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Entities;

/// <summary>
/// Append-only, zero-PII provider webhook evidence (<c>docs/erd.md</c> §4.26, BR-PAY-09).
/// Stores only normalized fields and <see cref="PayloadSha256"/>; never raw body, headers or secrets.
/// </summary>
public sealed class PaymentWebhookEvent
{
    private const string ValidationFailed = "VALIDATION_FAILED";

    public string Id { get; private set; }
    public PaymentProvider Provider { get; private set; }
    public string? ProviderEventKey { get; private set; }
    public string PayloadSha256 { get; private set; }
    public string? PaymentOrderId { get; private set; }
    public string? PaymentAttemptId { get; private set; }
    public PaymentWebhookAuthenticationResult AuthenticationResult { get; private set; }
    public PaymentWebhookProcessingStatus ProcessingStatus { get; private set; }
    public string? ProviderNotificationType { get; private set; }
    public string? ProviderOrderInvoiceNumber { get; private set; }
    public string? ProviderTransactionRef { get; private set; }
    public string? ProviderOrderStatus { get; private set; }
    public string? ProviderTransactionStatus { get; private set; }
    public string? ReportedAmountRaw { get; private set; }
    public string? ReportedCurrency { get; private set; }
    public string? NoteCode { get; private set; }
    public DateTime ReceivedAtUtc { get; private set; }
    public DateTime? ProcessedAtUtc { get; private set; }

    private PaymentWebhookEvent(
        string id,
        PaymentProvider provider,
        string? providerEventKey,
        string payloadSha256,
        string? paymentOrderId,
        string? paymentAttemptId,
        PaymentWebhookAuthenticationResult authenticationResult,
        PaymentWebhookProcessingStatus processingStatus,
        string? providerNotificationType,
        string? providerOrderInvoiceNumber,
        string? providerTransactionRef,
        string? providerOrderStatus,
        string? providerTransactionStatus,
        string? reportedAmountRaw,
        string? reportedCurrency,
        string? noteCode,
        DateTime receivedAtUtc,
        DateTime? processedAtUtc)
    {
        Id = id;
        Provider = provider;
        ProviderEventKey = providerEventKey;
        PayloadSha256 = payloadSha256;
        PaymentOrderId = paymentOrderId;
        PaymentAttemptId = paymentAttemptId;
        AuthenticationResult = authenticationResult;
        ProcessingStatus = processingStatus;
        ProviderNotificationType = providerNotificationType;
        ProviderOrderInvoiceNumber = providerOrderInvoiceNumber;
        ProviderTransactionRef = providerTransactionRef;
        ProviderOrderStatus = providerOrderStatus;
        ProviderTransactionStatus = providerTransactionStatus;
        ReportedAmountRaw = reportedAmountRaw;
        ReportedCurrency = reportedCurrency;
        NoteCode = noteCode;
        ReceivedAtUtc = receivedAtUtc;
        ProcessedAtUtc = processedAtUtc;
    }

    public static PaymentWebhookEvent CreateRejectedAuth(
        string id,
        PaymentProvider provider,
        string payloadSha256,
        DateTime receivedAtUtc) =>
        BuildValidated(
            id,
            provider,
            providerEventKey: null,
            payloadSha256,
            paymentOrderId: null,
            paymentAttemptId: null,
            PaymentWebhookAuthenticationResult.Rejected,
            PaymentWebhookProcessingStatus.RejectedAuth,
            providerNotificationType: null,
            providerOrderInvoiceNumber: null,
            providerTransactionRef: null,
            providerOrderStatus: null,
            providerTransactionStatus: null,
            reportedAmountRaw: null,
            reportedCurrency: null,
            noteCode: null,
            receivedAtUtc,
            processedAtUtc: null);

    public static PaymentWebhookEvent CreateAccepted(
        string id,
        PaymentProvider provider,
        string? providerEventKey,
        string payloadSha256,
        string? paymentOrderId,
        string? paymentAttemptId,
        PaymentWebhookProcessingStatus processingStatus,
        string? providerNotificationType,
        string? providerOrderInvoiceNumber,
        string? providerTransactionRef,
        string? providerOrderStatus,
        string? providerTransactionStatus,
        string? reportedAmountRaw,
        string? reportedCurrency,
        string? noteCode,
        DateTime receivedAtUtc,
        DateTime? processedAtUtc) =>
        BuildValidated(
            id,
            provider,
            providerEventKey,
            payloadSha256,
            paymentOrderId,
            paymentAttemptId,
            PaymentWebhookAuthenticationResult.Accepted,
            processingStatus,
            providerNotificationType,
            providerOrderInvoiceNumber,
            providerTransactionRef,
            providerOrderStatus,
            providerTransactionStatus,
            reportedAmountRaw,
            reportedCurrency,
            noteCode,
            receivedAtUtc,
            processedAtUtc);

    public static PaymentWebhookEvent Rehydrate(
        string id,
        PaymentProvider provider,
        string? providerEventKey,
        string payloadSha256,
        string? paymentOrderId,
        string? paymentAttemptId,
        PaymentWebhookAuthenticationResult authenticationResult,
        PaymentWebhookProcessingStatus processingStatus,
        string? providerNotificationType,
        string? providerOrderInvoiceNumber,
        string? providerTransactionRef,
        string? providerOrderStatus,
        string? providerTransactionStatus,
        string? reportedAmountRaw,
        string? reportedCurrency,
        string? noteCode,
        DateTime receivedAtUtc,
        DateTime? processedAtUtc) =>
        BuildValidated(
            id,
            provider,
            providerEventKey,
            payloadSha256,
            paymentOrderId,
            paymentAttemptId,
            authenticationResult,
            processingStatus,
            providerNotificationType,
            providerOrderInvoiceNumber,
            providerTransactionRef,
            providerOrderStatus,
            providerTransactionStatus,
            reportedAmountRaw,
            reportedCurrency,
            noteCode,
            receivedAtUtc,
            processedAtUtc);

    private static PaymentWebhookEvent BuildValidated(
        string id,
        PaymentProvider provider,
        string? providerEventKey,
        string payloadSha256,
        string? paymentOrderId,
        string? paymentAttemptId,
        PaymentWebhookAuthenticationResult authenticationResult,
        PaymentWebhookProcessingStatus processingStatus,
        string? providerNotificationType,
        string? providerOrderInvoiceNumber,
        string? providerTransactionRef,
        string? providerOrderStatus,
        string? providerTransactionStatus,
        string? reportedAmountRaw,
        string? reportedCurrency,
        string? noteCode,
        DateTime receivedAtUtc,
        DateTime? processedAtUtc)
    {
        var validatedId = RequireHex(id, 32, "PaymentWebhookEvent Id");
        ValidateProvider(provider);
        var validatedPayloadSha256 = RequireHex(payloadSha256, 64, "PayloadSha256");

        var normalizedProviderEventKey = NormalizeOptional(providerEventKey);

        string? validatedPaymentOrderId = null;
        if (paymentOrderId is not null)
        {
            validatedPaymentOrderId = RequireHex(paymentOrderId, 32, "PaymentOrderId");
        }

        string? validatedPaymentAttemptId = null;
        if (paymentAttemptId is not null)
        {
            validatedPaymentAttemptId = RequireHex(paymentAttemptId, 32, "PaymentAttemptId");
            if (validatedPaymentOrderId is null)
            {
                throw new DomainValidationException("PaymentAttemptId requires PaymentOrderId.", ValidationFailed);
            }
        }

        ValidateAuthenticationResult(authenticationResult);
        ValidateProcessingStatus(processingStatus);

        // BR-PAY-09: accepted events deduplicate on (Provider, ProviderEventKey); rejected-auth rows may omit it.
        if (authenticationResult == PaymentWebhookAuthenticationResult.Accepted && normalizedProviderEventKey is null)
        {
            throw new DomainValidationException("ProviderEventKey is required for accepted webhook events.", ValidationFailed);
        }

        return new PaymentWebhookEvent(
            validatedId,
            provider,
            normalizedProviderEventKey,
            validatedPayloadSha256,
            validatedPaymentOrderId,
            validatedPaymentAttemptId,
            authenticationResult,
            processingStatus,
            NormalizeOptional(providerNotificationType),
            NormalizeOptional(providerOrderInvoiceNumber),
            NormalizeOptional(providerTransactionRef),
            NormalizeOptional(providerOrderStatus),
            NormalizeOptional(providerTransactionStatus),
            NormalizeOptional(reportedAmountRaw),
            NormalizeOptional(reportedCurrency),
            NormalizeOptional(noteCode),
            EnsureUtc(receivedAtUtc),
            EnsureUtc(processedAtUtc));
    }

    private static void ValidateProvider(PaymentProvider provider)
    {
        if (!Enum.IsDefined(provider))
        {
            throw new DomainValidationException("Unsupported payment provider.", ValidationFailed);
        }
    }

    private static void ValidateAuthenticationResult(PaymentWebhookAuthenticationResult authenticationResult)
    {
        if (!Enum.IsDefined(authenticationResult))
        {
            throw new DomainValidationException("Unsupported webhook authentication result.", ValidationFailed);
        }
    }

    private static void ValidateProcessingStatus(PaymentWebhookProcessingStatus processingStatus)
    {
        if (!Enum.IsDefined(processingStatus))
        {
            throw new DomainValidationException("Unsupported webhook processing status.", ValidationFailed);
        }
    }

    private static string RequireHex(string? value, int length, string fieldName)
    {
        if (value is null || value.Length != length || !value.All(IsLowerHex))
        {
            throw new DomainValidationException($"{fieldName} must be {length} lowercase hex characters.", ValidationFailed);
        }

        return value;
    }

    private static bool IsLowerHex(char character) =>
        character is >= '0' and <= '9' or >= 'a' and <= 'f';

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static DateTime EnsureUtc(DateTime value) =>
        value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };

    private static DateTime? EnsureUtc(DateTime? value) =>
        value.HasValue ? EnsureUtc(value.Value) : null;
}
