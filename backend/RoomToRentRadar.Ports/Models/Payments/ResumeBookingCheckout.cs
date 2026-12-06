using RoomToRentRadar.Shared.Payments;

namespace RoomToRentRadar.Ports.Models.Payments;

public enum ResumeBookingCheckoutOutcome
{
    Ready,
    BookingNotFound,
    BookingNotPayable,
    BookingExpired,
    PaymentUnavailable
}

public sealed record ResumeBookingCheckoutResult(
    ResumeBookingCheckoutOutcome Outcome,
    DepositCheckoutDto? Checkout)
{
    public static ResumeBookingCheckoutResult Success(DepositCheckoutDto checkout)
        => new(ResumeBookingCheckoutOutcome.Ready, checkout);

    public static ResumeBookingCheckoutResult Failure(ResumeBookingCheckoutOutcome outcome)
        => new(outcome, null);
}
