using RoomToRentRadar.Shared.Payments;

namespace RoomToRentRadar.Ports.Models.Payments;

public sealed record BookingDetailRow(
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
    DateTime? DepositedAt,
    Guid? PaymentId = null);

/// <summary>A pending booking whose payment hold elapsed, with everything the sweep needs.</summary>
public sealed record DueBooking(
    Guid BookingId,
    Guid PaymentId,
    Guid RenterId,
    Guid ListingId,
    string ListingTitle);

public sealed record PaymentCallbackState(
    Guid PaymentId,
    Guid BookingId,
    long Amount,
    PaymentStatus Status,
    Guid RenterId,
    Guid ListingId,
    string ListingTitle,
    Guid? ListingOwnerId,
    string? TxnRef = null);
