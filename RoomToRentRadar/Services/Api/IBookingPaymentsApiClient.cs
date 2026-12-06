using RoomToRentRadar.Shared.Payments;

namespace RoomToRentRadar.Services.Api;

public interface IBookingPaymentsApiClient
{
    Task<DepositCheckoutDto> CreateBookingAsync(
        Guid listingId,
        CancellationToken cancellationToken = default);

    Task<DepositCheckoutDto> ResumeBookingCheckoutAsync(
        Guid bookingId,
        CancellationToken cancellationToken = default);

    Task<DepositCheckoutDto> CreateDemoBookingAsync(
        Guid listingId,
        CancellationToken cancellationToken = default);

    Task<BookingDetailDto> CancelBookingAsync(
        Guid bookingId,
        CancellationToken cancellationToken = default);

    Task<BookingDetailDto> CancelDemoBookingAsync(
        Guid bookingId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BookingDetailDto>> GetBookingsAsync(
        CancellationToken cancellationToken = default);

    Task<BookingDetailDto?> GetBookingAsync(
        Guid bookingId,
        CancellationToken cancellationToken = default);
}
