using Microsoft.EntityFrameworkCore;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Models.Payments;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Shared.Payments;

namespace RoomToRentRadar.SqliteDataAccess.Repositories;

public sealed class PaymentRepository(AppDbContext dbContext) : IPaymentRepository
{
    public void Add(Payment payment) => dbContext.Payments.Add(payment);

    public async Task<PaymentCallbackState?> FindByTxnRefAsync(
        string txnRef,
        CancellationToken cancellationToken)
        => await dbContext.Payments
            .AsNoTracking()
            .Where(payment => payment.TxnRef == txnRef)
            .Select(payment => new PaymentCallbackState(
                payment.Id,
                payment.BookingId,
                payment.Amount,
                payment.Status,
                payment.Booking!.RenterId,
                payment.Booking.ListingId,
                payment.Booking.Listing!.Title,
                payment.Booking.Listing.OwnerId,
                payment.TxnRef))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<PaymentCallbackState?> FindLatestPendingByBookingIdAsync(
        Guid bookingId,
        CancellationToken cancellationToken)
        => await dbContext.Payments
            .AsNoTracking()
            .Where(payment => payment.BookingId == bookingId && payment.Status == PaymentStatus.Pending)
            .OrderByDescending(payment => payment.CreatedAt)
            .ThenBy(payment => payment.Id)
            .Select(payment => new PaymentCallbackState(
                payment.Id,
                payment.BookingId,
                payment.Amount,
                payment.Status,
                payment.Booking!.RenterId,
                payment.Booking.ListingId,
                payment.Booking.Listing!.Title,
                payment.Booking.Listing.OwnerId,
                payment.TxnRef))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<Guid?> FindBookingIdByTxnRefAsync(
        string txnRef,
        CancellationToken cancellationToken)
        => await dbContext.Payments
            .AsNoTracking()
            .Where(payment => payment.TxnRef == txnRef)
            .Select(payment => (Guid?)payment.BookingId)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> MarkSucceededAsync(
        Guid paymentId,
        string? providerTransactionId,
        DateTime completedAtUtc,
        CancellationToken cancellationToken)
        => await dbContext.Payments
            .Where(payment => payment.Id == paymentId && payment.Status == PaymentStatus.Pending)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(payment => payment.Status, PaymentStatus.Succeeded)
                    .SetProperty(payment => payment.ProviderTransactionId, providerTransactionId)
                    .SetProperty(payment => payment.CompletedAt, completedAtUtc),
                cancellationToken) > 0;

    public async Task<bool> MarkFailedAsync(
        Guid paymentId,
        string failureCode,
        DateTime completedAtUtc,
        CancellationToken cancellationToken)
        => await dbContext.Payments
            .Where(payment => payment.Id == paymentId && payment.Status == PaymentStatus.Pending)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(payment => payment.Status, PaymentStatus.Failed)
                    .SetProperty(payment => payment.FailureCode, failureCode)
                    .SetProperty(payment => payment.CompletedAt, completedAtUtc),
                cancellationToken) > 0;

    public async Task<bool> MarkExpiredAsync(
        Guid paymentId,
        DateTime completedAtUtc,
        CancellationToken cancellationToken)
        => await dbContext.Payments
            .Where(payment => payment.Id == paymentId && payment.Status == PaymentStatus.Pending)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(payment => payment.Status, PaymentStatus.Expired)
                    .SetProperty(payment => payment.CompletedAt, completedAtUtc),
                cancellationToken) > 0;
}
