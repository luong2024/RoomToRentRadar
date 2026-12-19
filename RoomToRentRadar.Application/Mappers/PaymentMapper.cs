using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Application.Mappers;

/// <summary>
/// Least-privilege payment projections (BR-PAY-06/15, UC-53..57): student/landlord projections never expose
/// admin review audit notes or launch token hashes, and admin webhook evidence never exposes raw payloads.
/// </summary>
internal static class PaymentMapper
{
    public static PaymentOrderDetailDto ToDetail(
        PaymentOrder order,
        PaymentCheckoutActionDto? checkoutAction = null)
    {
        ArgumentNullException.ThrowIfNull(order);

        return new PaymentOrderDetailDto(
            PaymentOrderId: order.Id,
            RoomId: order.RoomId,
            PurposeType: order.PurposeType,
            AmountVnd: order.AmountVnd,
            Currency: order.Currency,
            Provider: order.Provider,
            Status: order.Status,
            AttemptCount: order.AttemptCount,
            CreatedAtUtc: order.CreatedAtUtc,
            ExpiresAtUtc: order.ExpiresAtUtc,
            SucceededAtUtc: order.SucceededAtUtc,
            CancelledAtUtc: order.CancelledAtUtc,
            ExpiredAtUtc: order.ExpiredAtUtc,
            FailedAtUtc: order.FailedAtUtc,
            ReviewReasonCode: order.ReviewReasonCode,
            CheckoutAction: checkoutAction);
    }

    public static PaymentOrderSummaryDto ToSummary(PaymentOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);

        return new PaymentOrderSummaryDto(
            PaymentOrderId: order.Id,
            RoomId: order.RoomId,
            PurposeType: order.PurposeType,
            AmountVnd: order.AmountVnd,
            Currency: order.Currency,
            Provider: order.Provider,
            Status: order.Status,
            CreatedAtUtc: order.CreatedAtUtc,
            ExpiresAtUtc: order.ExpiresAtUtc,
            SucceededAtUtc: order.SucceededAtUtc);
    }

    public static AdminPaymentOrderDetailDto ToAdminDetail(
        PaymentOrder order,
        IReadOnlyList<PaymentWebhookEvent> webhookEvents)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(webhookEvents);

        return new AdminPaymentOrderDetailDto(
            PaymentOrderId: order.Id,
            PayerUserId: order.PayerUserId,
            RoomId: order.RoomId,
            PurposeType: order.PurposeType,
            AmountVnd: order.AmountVnd,
            Currency: order.Currency,
            Provider: order.Provider,
            Status: order.Status,
            AttemptCount: order.AttemptCount,
            CreatedAtUtc: order.CreatedAtUtc,
            UpdatedAtUtc: order.UpdatedAtUtc,
            ExpiresAtUtc: order.ExpiresAtUtc,
            SucceededAtUtc: order.SucceededAtUtc,
            CancelledAtUtc: order.CancelledAtUtc,
            ExpiredAtUtc: order.ExpiredAtUtc,
            FailedAtUtc: order.FailedAtUtc,
            ReviewReasonCode: order.ReviewReasonCode,
            ReviewedByUserId: order.ReviewedByUserId,
            ReviewedAtUtc: order.ReviewedAtUtc,
            ReviewResolutionNote: order.ReviewResolutionNote,
            Attempts: order.Attempts.Select(ToAdminAttempt).ToList(),
            WebhookEvents: webhookEvents.Select(ToAdminWebhookEvent).ToList());
    }

    public static AdminPaymentAttemptDto ToAdminAttempt(PaymentAttempt attempt)
    {
        ArgumentNullException.ThrowIfNull(attempt);

        return new AdminPaymentAttemptDto(
            Id: attempt.Id,
            AttemptNumber: attempt.AttemptNumber,
            Provider: attempt.Provider,
            ProviderOrderRef: attempt.ProviderOrderRef,
            ProviderInternalOrderId: attempt.ProviderInternalOrderId,
            ProviderTransactionRef: attempt.ProviderTransactionRef,
            Status: attempt.Status,
            LaunchedAtUtc: attempt.LaunchedAtUtc,
            CompletedAtUtc: attempt.CompletedAtUtc,
            FailureCode: attempt.FailureCode,
            CreatedAtUtc: attempt.CreatedAtUtc);
    }

    public static AdminPaymentWebhookEventDto ToAdminWebhookEvent(PaymentWebhookEvent webhookEvent)
    {
        ArgumentNullException.ThrowIfNull(webhookEvent);

        return new AdminPaymentWebhookEventDto(
            Id: webhookEvent.Id,
            Provider: webhookEvent.Provider,
            ProviderEventKey: webhookEvent.ProviderEventKey,
            PayloadSha256: webhookEvent.PayloadSha256,
            AuthenticationResult: webhookEvent.AuthenticationResult,
            ProcessingStatus: webhookEvent.ProcessingStatus,
            ProviderNotificationType: webhookEvent.ProviderNotificationType,
            ProviderOrderInvoiceNumber: webhookEvent.ProviderOrderInvoiceNumber,
            ProviderTransactionRef: webhookEvent.ProviderTransactionRef,
            ProviderOrderStatus: webhookEvent.ProviderOrderStatus,
            ProviderTransactionStatus: webhookEvent.ProviderTransactionStatus,
            ReportedAmountRaw: webhookEvent.ReportedAmountRaw,
            ReportedCurrency: webhookEvent.ReportedCurrency,
            NoteCode: webhookEvent.NoteCode,
            ReceivedAtUtc: webhookEvent.ReceivedAtUtc,
            ProcessedAtUtc: webhookEvent.ProcessedAtUtc);
    }

    public static AdminPaymentOrderSummaryDto ToAdminSummary(PaymentOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);

        return new AdminPaymentOrderSummaryDto(
            PaymentOrderId: order.Id,
            PayerUserId: order.PayerUserId,
            RoomId: order.RoomId,
            PurposeType: order.PurposeType,
            AmountVnd: order.AmountVnd,
            Currency: order.Currency,
            Provider: order.Provider,
            Status: order.Status,
            AttemptCount: order.AttemptCount,
            CreatedAtUtc: order.CreatedAtUtc,
            ExpiresAtUtc: order.ExpiresAtUtc,
            SucceededAtUtc: order.SucceededAtUtc,
            ReviewReasonCode: order.ReviewReasonCode);
    }
}
