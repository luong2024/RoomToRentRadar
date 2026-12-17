using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Responses.Payments;

/// <summary>
/// Matches <c>AdminPaymentWebhookEventDto</c> in <c>docs/api/openapi.payment.proposed.yaml</c> 1:1.
/// Append-only zero-PII projection; never exposes raw JSON, headers, secrets or card fields.
/// </summary>
public sealed record AdminPaymentWebhookEventDto(
    string Id,
    PaymentProvider Provider,
    string? ProviderEventKey,
    string PayloadSha256,
    PaymentWebhookAuthenticationResult AuthenticationResult,
    PaymentWebhookProcessingStatus ProcessingStatus,
    string? ProviderNotificationType,
    string? ProviderOrderInvoiceNumber,
    string? ProviderTransactionRef,
    string? ProviderOrderStatus,
    string? ProviderTransactionStatus,
    string? ReportedAmountRaw,
    string? ReportedCurrency,
    string? NoteCode,
    DateTime ReceivedAtUtc,
    DateTime? ProcessedAtUtc);
