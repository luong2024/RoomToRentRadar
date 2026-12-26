namespace RoomToRentRadar.Domain.Enums;

/// <summary>
/// Delivery lifecycle state of a generated saved-search alert record.
/// </summary>
public enum AlertDispatchStatus
{
    Pending = 0,
    Sent = 1,
    Failed = 2,
    Simulated = 3,
    Dispatching = 4
}
