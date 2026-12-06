using RoomToRentRadar.Shared.Payments;

namespace RoomToRentRadar.Ports.Models.Payments;

public enum CancelDemoBookingOutcome
{
    Cancelled,
    BookingNotFound,
    CancellationNotAllowed
}

public sealed record CancelDemoBookingResult(CancelDemoBookingOutcome Outcome, BookingDetailDto? Booking)
{
    public static CancelDemoBookingResult Success(BookingDetailDto booking)
        => new(CancelDemoBookingOutcome.Cancelled, booking);

    public static CancelDemoBookingResult Failure(CancelDemoBookingOutcome outcome)
        => new(outcome, null);
}
