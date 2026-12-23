namespace RoomToRentRadar.Domain.Enums;

/// <summary>
/// Lifecycle statuses for a room viewing appointment (US16).
/// </summary>
public enum ViewingAppointmentStatus
{
    Pending = 0,
    Confirmed = 1,
    Declined = 2,
    Cancelled = 3
}
