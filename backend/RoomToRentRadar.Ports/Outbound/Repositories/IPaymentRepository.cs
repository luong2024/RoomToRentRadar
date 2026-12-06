using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Models.Payments;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

public interface IPaymentRepository
{
    void Add(Payment payment);

    Task<PaymentCallbackState?> FindByTxnRefAsync(
        string txnRef,
        CancellationToken cancellationToken);

    Task<PaymentCallbackState?> FindLatestPendingByBookingIdAsync(
        Guid bookingId,
        CancellationToken cancellationToken);

    Task<Guid?> FindBookingIdByTxnRefAsync(
        string txnRef,
        CancellationToken cancellationToken);

    Task<bool> MarkSucceededAsync(
        Guid paymentId,
        string? providerTransactionId,
        DateTime completedAtUtc,
        CancellationToken cancellationToken);

    Task<bool> MarkFailedAsync(
        Guid paymentId,
        string failureCode,
        DateTime completedAtUtc,
        CancellationToken cancellationToken);

    Task<bool> MarkExpiredAsync(
        Guid paymentId,
        DateTime completedAtUtc,
        CancellationToken cancellationToken);
}
