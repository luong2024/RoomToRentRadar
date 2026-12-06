namespace RoomToRentRadar.Shared.Payments;

public sealed record BookingDetailDto(
    Guid BookingId,
    Guid ListingId,
    string ListingTitle,
    string ListingAddress,
    long Amount,
    string Currency,
    BookingStatus Status,
    PaymentStatus? PaymentStatus,
    string? TxnRef,
    DateTime CreatedAt,
    DateTime ExpiresAt,
    DateTime? DepositedAt);
