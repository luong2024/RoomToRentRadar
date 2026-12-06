using Microsoft.Extensions.Logging;
using RoomToRentRadar.Ports.Inbound;
using RoomToRentRadar.Ports.Models.Payments;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Services;
using RoomToRentRadar.Shared.Payments;

namespace RoomToRentRadar.UseCases.Payments;

/// <summary>
/// Applies SePay Payment Gateway callbacks. The IPN webhook is the primary gateway
/// callback that moves payment and booking state, and <c>sepay/return?result=success</c>
/// also performs best-effort server-to-server verification against SePay's
/// <c>GET /v1/order/detail/{txnRef}</c> API (never trusting the query string alone);
/// duplicate or racing callbacks resolve to the same terminal state because every
/// transition is a conditional update.
/// </summary>
public sealed class PaymentCallbackService(
    IPaymentIpnVerifier paymentIpnVerifier,
    IPaymentRepository paymentRepository,
    IBookingRepository bookingRepository,
    INotificationRepository notificationRepository,
    IUnitOfWork unitOfWork,
    IPaymentSettlement paymentSettlement,
    ILogger<PaymentCallbackService> logger) : IPaymentCallbackUseCase
{
    private const int MaximumFailureCodeLength = 20;

    public async Task<PaymentIpnResult> HandleIpnAsync(
        string? providedSecretKey,
        string rawJsonBody,
        CancellationToken cancellationToken)
    {
        if (!paymentIpnVerifier.TryVerifyIpn(providedSecretKey, rawJsonBody, out var ipn, out var isSecretValid))
        {
            return isSecretValid
                ? new PaymentIpnResult(PaymentIpnOutcome.InvalidPayload, "Invalid IPN payload.")
                : new PaymentIpnResult(PaymentIpnOutcome.InvalidSecret, "Invalid or missing secret key.");
        }

        var state = await paymentRepository.FindByTxnRefAsync(ipn.TxnRef, cancellationToken);
        if (state is null)
        {
            return new PaymentIpnResult(PaymentIpnOutcome.OrderNotFound, "Order not found.");
        }

        if (state.Status == PaymentStatus.Succeeded)
        {
            return AlreadyConfirmed();
        }

        if (state.Status is PaymentStatus.Failed or PaymentStatus.Expired or PaymentStatus.Refunded)
        {
            if (IsPaidEvent(ipn))
            {
                logger.LogWarning(
                    "Paid IPN received after terminal payment state {PaymentStatus} for booking {BookingId} (payment {PaymentId}, txn {TxnRef}, providerTx {ProviderTransactionId}, amount {Amount}); manual reconciliation required.",
                    state.Status,
                    state.BookingId,
                    state.PaymentId,
                    ipn.TxnRef,
                    ipn.ProviderTransactionId,
                    ipn.Amount);
                return PaidAfterTerminal();
            }

            return AlreadyConfirmed();
        }

        if (ipn.Amount != state.Amount)
        {
            return new PaymentIpnResult(PaymentIpnOutcome.AmountMismatch, "Amount mismatch.");
        }

        var now = DateTime.UtcNow;

        if (IsPaidEvent(ipn))
        {
            var outcome = await paymentSettlement.TryConfirmPaidAsync(
                state,
                ipn.ProviderTransactionId,
                now,
                cancellationToken);
            return outcome switch
            {
                PaymentSettlementOutcome.Settled =>
                    new PaymentIpnResult(PaymentIpnOutcome.Confirmed, "Payment confirmed."),
                PaymentSettlementOutcome.BookingAlreadyTerminal =>
                    PaidAfterTerminal(),
                _ => AlreadyConfirmed()
            };
        }

        if (IsFailedOrCancelledEvent(ipn))
        {
            await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);

            var rawFailureCode = !string.IsNullOrWhiteSpace(ipn.TransactionStatus)
                ? ipn.TransactionStatus
                : ipn.NotificationType;
            var failureCode = PaymentSettlement.Truncate(rawFailureCode, MaximumFailureCodeLength)!;

            var failed = await paymentRepository.MarkFailedAsync(
                state.PaymentId,
                failureCode,
                now,
                cancellationToken);
            if (!failed)
            {
                return AlreadyConfirmed();
            }

            if (await bookingRepository.MarkCancelledAsync(state.BookingId, now, cancellationToken))
            {
                notificationRepository.Add(PaymentNotifications.PaymentFailed(
                    state.RenterId,
                    state.ListingId,
                    state.ListingTitle,
                    now));
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return new PaymentIpnResult(PaymentIpnOutcome.Confirmed, "Payment failure recorded.");
        }

        return new PaymentIpnResult(PaymentIpnOutcome.Ignored, "Notification ignored.");
    }

    public async Task<PaymentReturnResult> HandleReturnAsync(
        Guid bookingId,
        string? result,
        CancellationToken cancellationToken)
    {
        if (bookingId == Guid.Empty || !await bookingRepository.ExistsAsync(bookingId, cancellationToken))
        {
            return new PaymentReturnResult(false, null, "invalid");
        }

        var normalized = result?.Trim();
        if (string.Equals(normalized, "success", StringComparison.OrdinalIgnoreCase))
        {
            var pending = await paymentRepository.FindLatestPendingByBookingIdAsync(bookingId, cancellationToken);
            if (pending is not null)
            {
                await paymentSettlement.TryVerifyAndConfirmFromGatewayAsync(
                    pending,
                    bypassCooldown: true,
                    cancellationToken);
            }

            return new PaymentReturnResult(true, bookingId, "processing");
        }

        if (string.Equals(normalized, "cancel", StringComparison.OrdinalIgnoreCase))
        {
            return new PaymentReturnResult(true, bookingId, "cancelled");
        }

        return new PaymentReturnResult(false, bookingId, "invalid");
    }

    private static bool IsPaidEvent(PaymentIpnData ipn)
        => string.Equals(ipn.NotificationType, "ORDER_PAID", StringComparison.OrdinalIgnoreCase)
            || (string.Equals(ipn.OrderStatus, "CAPTURED", StringComparison.OrdinalIgnoreCase)
                && string.Equals(ipn.TransactionStatus, "APPROVED", StringComparison.OrdinalIgnoreCase));

    private static bool IsFailedOrCancelledEvent(PaymentIpnData ipn)
        => string.Equals(ipn.NotificationType, "ORDER_CANCELLED", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ipn.NotificationType, "TRANSACTION_VOID", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ipn.NotificationType, "ORDER_FAILED", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ipn.TransactionStatus, "DECLINED", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ipn.TransactionStatus, "FAILED", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ipn.TransactionStatus, "VOIDED", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ipn.OrderStatus, "CANCELLED", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ipn.OrderStatus, "FAILED", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ipn.OrderStatus, "VOIDED", StringComparison.OrdinalIgnoreCase);

    private static PaymentIpnResult AlreadyConfirmed()
        => new(PaymentIpnOutcome.AlreadyConfirmed, "Order already confirmed.");

    private static PaymentIpnResult PaidAfterTerminal()
        => new(PaymentIpnOutcome.PaidAfterTerminal, "Payment received after booking reached a terminal state.");
}
