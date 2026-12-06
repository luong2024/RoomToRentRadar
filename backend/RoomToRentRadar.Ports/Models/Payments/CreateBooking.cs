using RoomToRentRadar.Shared.Listings;
using RoomToRentRadar.Shared.Payments;

namespace RoomToRentRadar.Ports.Models.Payments;

public enum CreateBookingOutcome
{
    Created,
    ListingNotFound,
    ListingUnavailable,
    DepositNotAvailable,
    SelfBookingNotAllowed,
    ActiveBookingExists,
    ListingAlreadyReserved,
    PaymentUnavailable
}

public sealed record CreateBookingResult(CreateBookingOutcome Outcome, DepositCheckoutDto? Checkout)
{
    public static CreateBookingResult Success(DepositCheckoutDto checkout)
        => new(CreateBookingOutcome.Created, checkout);

    public static CreateBookingResult Failure(CreateBookingOutcome outcome)
        => new(outcome, null);
}

public sealed record BookingCheckoutTarget(
    Guid ListingId,
    Guid? OwnerId,
    string Title,
    string Address,
    long Deposit,
    ListingStatus Status);
