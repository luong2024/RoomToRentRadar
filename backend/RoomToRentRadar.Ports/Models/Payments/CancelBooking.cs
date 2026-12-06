using RoomToRentRadar.Shared.Payments;

namespace RoomToRentRadar.Ports.Models.Payments;

public enum CancelBookingOutcome
{
    Cancelled,
    BookingNotFound,
    CancellationNotAllowed
}

public sealed record CancelBookingResult(CancelBookingOutcome Outcome, BookingDetailDto? Booking)
{
    public static CancelBookingResult Success(BookingDetailDto booking)
        => new(CancelBookingOutcome.Cancelled, booking);

    public static CancelBookingResult Failure(CancelBookingOutcome outcome)
        => new(outcome, null);
}
