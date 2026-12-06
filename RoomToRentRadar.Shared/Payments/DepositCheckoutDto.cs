namespace RoomToRentRadar.Shared.Payments;

/// <summary>A deposit checkout result; development simulations have no gateway payment URL.</summary>
public sealed record DepositCheckoutDto(
    Guid BookingId,
    Guid PaymentId,
    string TxnRef,
    long Amount,
    string Currency,
    string PaymentUrl,
    DateTime ExpiresAt,
    Guid ListingId,
    string ListingTitle,
    string ListingAddress,
    IReadOnlyDictionary<string, string>? CheckoutFields = null);
