using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Ports.Models.Payments;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Services;
using RoomToRentRadar.Shared.Payments;

namespace RoomToRentRadar.UseCases.Payments;

public sealed class PaymentSettlement(
    IPaymentRepository paymentRepository,
    IBookingRepository bookingRepository,
    INotificationRepository notificationRepository,
    IUnitOfWork unitOfWork,
    IPaymentStatusReader paymentStatusReader,
    ILogger<PaymentSettlement> logger) : IPaymentSettlement
{
    private const int MaximumProviderTransactionIdLength = 64;
    private static readonly TimeSpan StatusLookupCooldown = TimeSpan.FromSeconds(3);
    private static readonly ConcurrentDictionary<Guid, DateTime> LastLookupByBooking = new();

    public async Task<PaymentSettlementOutcome> TryConfirmPaidAsync(
        PaymentCallbackState state,
        string? rawProviderTransactionId,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var providerTransactionId = Truncate(rawProviderTransactionId, MaximumProviderTransactionIdLength);
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);

        var deposited = await bookingRepository.MarkDepositedAsync(state.BookingId, now, cancellationToken);
        if (!deposited)
        {
            logger.LogWarning(
                "Paid confirmation received for booking {BookingId} (payment {PaymentId}, txn {TxnRef}, providerTx {ProviderTransactionId}, amount {Amount}) but booking is already terminal; manual reconciliation required.",
                state.BookingId,
                state.PaymentId,
                state.TxnRef,
                providerTransactionId,
                state.Amount);
            return PaymentSettlementOutcome.BookingAlreadyTerminal;
        }

        var paid = await paymentRepository.MarkSucceededAsync(
            state.PaymentId,
            providerTransactionId,
            now,
            cancellationToken);
        if (!paid)
        {
            return PaymentSettlementOutcome.AlreadySettled;
        }

        notificationRepository.Add(PaymentNotifications.DepositSucceeded(
            state.RenterId,
            state.ListingId,
            state.ListingTitle,
            state.Amount,
            now));
        if (state.ListingOwnerId is { } landlordId && landlordId != state.RenterId)
        {
            notificationRepository.Add(PaymentNotifications.DepositReceived(
                landlordId,
                state.ListingId,
                state.ListingTitle,
                state.Amount,
                now));
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        LastLookupByBooking.TryRemove(state.BookingId, out _);
        return PaymentSettlementOutcome.Settled;
    }

    public async Task<PaymentSettlementOutcome> TryVerifyAndConfirmFromGatewayAsync(
        PaymentCallbackState state,
        bool bypassCooldown,
        CancellationToken cancellationToken)
    {
        if (!paymentStatusReader.IsConfigured
            || state.Status != PaymentStatus.Pending
            || string.IsNullOrWhiteSpace(state.TxnRef)
            || state.TxnRef.StartsWith("demo-", StringComparison.OrdinalIgnoreCase))
        {
            return PaymentSettlementOutcome.NotCaptured;
        }

        var now = DateTime.UtcNow;
        if (!bypassCooldown && IsWithinCooldown(state.BookingId, now))
        {
            return PaymentSettlementOutcome.NotCaptured;
        }

        LastLookupByBooking[state.BookingId] = now;
        PruneExpiredCooldownsIfNeeded(now);

        var result = await paymentStatusReader.GetOrderStatusAsync(state.TxnRef, cancellationToken);
        if (result.Outcome != PaymentOrderStatusOutcome.Found
            || result.Status is not { IsCaptured: true } orderStatus
            || orderStatus.Amount != state.Amount)
        {
            return PaymentSettlementOutcome.NotCaptured;
        }

        return await TryConfirmPaidAsync(
            state,
            orderStatus.ProviderTransactionId,
            DateTime.UtcNow,
            cancellationToken);
    }

    internal static string? Truncate(string? value, int maxLength)
        => value is { Length: > 0 } && value.Length > maxLength
            ? value[..maxLength]
            : value;

    private static bool IsWithinCooldown(Guid bookingId, DateTime now)
        => LastLookupByBooking.TryGetValue(bookingId, out var last)
            && now - last < StatusLookupCooldown;

    private static void PruneExpiredCooldownsIfNeeded(DateTime now)
    {
        if (LastLookupByBooking.Count < 256)
        {
            return;
        }

        foreach (var entry in LastLookupByBooking)
        {
            if (now - entry.Value >= StatusLookupCooldown)
            {
                LastLookupByBooking.TryRemove(entry.Key, out _);
            }
        }
    }
}
