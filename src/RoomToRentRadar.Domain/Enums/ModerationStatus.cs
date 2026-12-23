namespace RoomToRentRadar.Domain.Enums;

/// <summary>
/// Represents the administrative moderation lifecycle status of a room listing (US14).
/// </summary>
public enum ModerationStatus
{
    Pending = 0,
    Approved = 1,
    Rejected = 2,
    Unpublished = 3,
    Removed = 4
}
