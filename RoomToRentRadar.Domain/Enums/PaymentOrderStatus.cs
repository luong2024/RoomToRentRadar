namespace RoomToRentRadar.Domain.Enums;

/// <summary>US15 / ADR-016: lifecycle states of a room-deposit payment order.</summary>
public enum PaymentOrderStatus
{
    Created = 1,
    Pending = 2,
    Succeeded = 3,
    Failed = 4,
    Cancelled = 5,
    Expired = 6,
    RequiresReview = 7,
    ResolvedOffline = 8
}
