namespace RoomToRentRadar.Ports.Models.Payments;

public static class PaymentErrorCodes
{
    public const string ListingNotFound = "listing_not_found";
    public const string ListingNotAvailable = "listing_not_available";
    public const string DepositNotAvailable = "deposit_not_available";
    public const string SelfBookingNotAllowed = "self_booking_not_allowed";
    public const string ActiveBookingExists = "active_booking_exists";
    public const string ListingAlreadyReserved = "listing_already_reserved";
    public const string PaymentProviderUnavailable = "payment_provider_unavailable";
    public const string BookingNotFound = "booking_not_found";
    public const string BookingCancellationNotAllowed = "booking_cancellation_not_allowed";
    public const string BookingNotPayable = "booking_not_payable";
    public const string BookingExpired = "booking_expired";
}
