using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Models.Payments;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

public interface IBookingRepository
{
    Task<BookingCheckoutTarget?> FindCheckoutTargetAsync(
        Guid listingId,
        CancellationToken cancellationToken);

    Task<bool> ExistsAsync(Guid bookingId, CancellationToken cancellationToken);

    Task<bool> HasActiveBookingAsync(Guid listingId, CancellationToken cancellationToken);

    Task<bool> HasActiveBookingForRenterAsync(
        Guid listingId,
        Guid renterId,
        CancellationToken cancellationToken);

    /// <summary>All renter bookings ordered by created time descending, then booking id ascending.</summary>
    Task<IReadOnlyList<BookingDetailRow>> GetDetailsForRenterAsync(
        Guid renterId,
        CancellationToken cancellationToken);

    Task<BookingDetailRow?> GetDetailAsync(
        Guid bookingId,
        Guid renterId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Inserts the booking and its first payment in one save. Returns <c>false</c> when the
    /// active-booking unique guard rejects a concurrent reservation.
    /// </summary>
    Task<bool> TryCreateAsync(
        Booking booking,
        Payment payment,
        CancellationToken cancellationToken);

    /// <summary>
    /// Atomically cancels an owned deposited booking and refunds its latest succeeded demo payment.
    /// Revalidates the persisted demo markers; already cancelled/refunded demo bookings return true.
    /// A false result leaves both rows unchanged.
    /// </summary>
    Task<bool> TryCancelDemoBookingAsync(
        Guid renterId,
        Guid bookingId,
        DateTime closedAtUtc,
        CancellationToken cancellationToken);

    /// <summary>
    /// Atomically cancels an owned pending-payment or deposited booking and marks any pending payments failed.
    /// Succeeded payments are left untouched. A false result leaves both tables unchanged.
    /// </summary>
    Task<bool> TryCancelActiveBookingAsync(
        Guid renterId,
        Guid bookingId,
        DateTime closedAtUtc,
        CancellationToken cancellationToken);

    Task<bool> MarkDepositedAsync(
        Guid bookingId,
        DateTime depositedAtUtc,
        CancellationToken cancellationToken);

    Task<bool> MarkCancelledAsync(
        Guid bookingId,
        DateTime closedAtUtc,
        CancellationToken cancellationToken);

    Task<bool> MarkExpiredAsync(
        Guid bookingId,
        DateTime closedAtUtc,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<DueBooking>> GetDueForExpiryAsync(
        DateTime utcNow,
        int limit,
        CancellationToken cancellationToken);
}
