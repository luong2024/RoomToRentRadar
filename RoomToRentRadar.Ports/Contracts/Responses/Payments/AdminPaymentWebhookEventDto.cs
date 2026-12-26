using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Responses.Payments;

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
