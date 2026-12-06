using RoomToRentRadar.Ports.Models.Payments;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Services;
using RoomToRentRadar.Shared.Payments;

namespace RoomToRentRadar.UseCases.Payments;

internal static class PaymentSettlement
{
    private const int MaximumProviderTransactionIdLength = 64;

    public static async Task<bool> TryConfirmPaidAsync(
        PaymentCallbackState state,
        string? rawProviderTransactionId,
        DateTime now,
        IPaymentRepository paymentRepository,
        IBookingRepository bookingRepository,
        INotificationRepository notificationRepository,
        IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);

        var providerTransactionId = Truncate(rawProviderTransactionId, MaximumProviderTransactionIdLength);
        var paid = await paymentRepository.MarkSucceededAsync(
            state.PaymentId,
            providerTransactionId,
            now,
            cancellationToken);
        if (!paid)
        {
            return false;
        }

        if (await bookingRepository.MarkDepositedAsync(state.BookingId, now, cancellationToken))
        {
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
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public static async Task<bool> TryVerifyAndConfirmFromGatewayAsync(
        PaymentCallbackState state,
        IPaymentGateway paymentGateway,
        IPaymentRepository paymentRepository,
        IBookingRepository bookingRepository,
        INotificationRepository notificationRepository,
        IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        if (!paymentGateway.IsConfigured
            || state.Status != PaymentStatus.Pending
            || string.IsNullOrWhiteSpace(state.TxnRef)
            || state.TxnRef.StartsWith("demo-", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var orderStatus = await paymentGateway.GetOrderStatusAsync(state.TxnRef, cancellationToken);
        if (orderStatus is not { IsCaptured: true } || orderStatus.Amount != state.Amount)
        {
            return false;
        }

        return await TryConfirmPaidAsync(
            state,
            orderStatus.ProviderTransactionId,
            DateTime.UtcNow,
            paymentRepository,
            bookingRepository,
            notificationRepository,
            unitOfWork,
            cancellationToken);
    }

    internal static string? Truncate(string? value, int maxLength)
        => value is { Length: > 0 } && value.Length > maxLength
            ? value[..maxLength]
            : value;
}
