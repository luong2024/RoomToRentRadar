using RoomToRentRadar.Ports.Models.Payments;
using RoomToRentRadar.Shared.Payments;

namespace RoomToRentRadar.Ports.Inbound;

public interface IBookingPaymentsUseCase
{
    /// <summary>
    /// Creates a pending-payment booking plus a pending payment for the listing deposit
    /// and returns the signed gateway URL. <paramref name="ipAddress"/> is forwarded to
    /// the gateway as the payer address.
    /// </summary>
    Task<CreateBookingResult> CreateBookingAsync(
        Guid renterId,
        Guid listingId,
        string ipAddress,
        CancellationToken cancellationToken);

    /// <summary>
    /// Creates a deposited demo booking without a gateway call or notifications.
    /// The caller must restrict this operation to Development.
    /// </summary>
    Task<CreateBookingResult> CreateDemoBookingAsync(
        Guid renterId,
        Guid listingId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Cancels an owned deposited demo booking and records its simulated refund, idempotently.
    /// The caller must restrict this operation to Development.
    /// </summary>
    Task<CancelDemoBookingResult> CancelDemoBookingAsync(
        Guid renterId,
        Guid bookingId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Cancels an owned pending-payment or deposited booking in any environment, releasing the listing hold immediately.
    /// </summary>
    Task<CancelBookingResult> CancelBookingAsync(
        Guid renterId,
        Guid bookingId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Rebuilds the signed SePay checkout payload for an existing unpaid pending booking.
    /// </summary>
    Task<ResumeBookingCheckoutResult> ResumeCheckoutAsync(
        Guid renterId,
        Guid bookingId,
        CancellationToken cancellationToken);

    /// <summary>All renter bookings with their latest payment state, newest first, then booking id ascending.</summary>
    Task<IReadOnlyList<BookingDetailDto>> GetBookingsAsync(
        Guid renterId,
        CancellationToken cancellationToken);

    /// <summary>The renter's booking with its latest payment state, or <c>null</c>.</summary>
    Task<BookingDetailDto?> GetBookingAsync(
        Guid renterId,
        Guid bookingId,
        CancellationToken cancellationToken);
}
