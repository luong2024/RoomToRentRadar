using Microsoft.Extensions.Options;
using RoomToRentRadar.Ports.Inbound;
using RoomToRentRadar.Ports.Models.Payments;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.UseCases.Payments;

public sealed class PaymentExpiryService(
    IBookingRepository bookingRepository,
    IPaymentRepository paymentRepository,
    INotificationRepository notificationRepository,
    IUnitOfWork unitOfWork,
    IOptions<PaymentsOptions> options) : IPaymentExpiryUseCase
{
    public async Task<int> ExpireDueAsync(DateTime utcNow, CancellationToken cancellationToken)
    {
        var dueBookings = await bookingRepository.GetDueForExpiryAsync(
            utcNow,
            Math.Max(1, options.Value.ExpirySweepBatchSize),
            cancellationToken);

        var expired = 0;
        foreach (var due in dueBookings)
        {
            if (due.PaymentId == Guid.Empty)
            {
                continue;
            }

            await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);

            // Expire the payment first: a callback that already flipped it to
            // succeeded wins the race and the hold is left for the IPN path.
            if (!await paymentRepository.MarkExpiredAsync(due.PaymentId, utcNow, cancellationToken))
            {
                continue;
            }

            if (await bookingRepository.MarkExpiredAsync(due.BookingId, utcNow, cancellationToken))
            {
                notificationRepository.Add(PaymentNotifications.BookingExpired(
                    due.RenterId,
                    due.ListingId,
                    due.ListingTitle,
                    utcNow));
                await unitOfWork.SaveChangesAsync(cancellationToken);
                expired++;
            }

            await transaction.CommitAsync(cancellationToken);
        }

        return expired;
    }
}
