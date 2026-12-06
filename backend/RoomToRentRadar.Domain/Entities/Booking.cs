using RoomToRentRadar.Shared.Payments;

namespace RoomToRentRadar.Domain.Entities;

public sealed class Booking
{
    public Guid Id { get; set; }
    public Guid ListingId { get; set; }
    public Listing? Listing { get; set; }
    public Guid RenterId { get; set; }
    public User? Renter { get; set; }
    public long Amount { get; set; }
    public string Currency { get; set; } = "VND";
    public BookingStatus Status { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? DepositedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public ICollection<Payment> Payments { get; set; } = [];
}
