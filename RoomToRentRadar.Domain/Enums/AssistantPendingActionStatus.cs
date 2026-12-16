namespace RoomToRentRadar.Domain.Enums;

/// <summary>Lifecycle status of a 2-phase AI mutating action (US17 AC5, BR-AI-02).</summary>
public enum AssistantPendingActionStatus
{
    Pending = 1,
    Confirmed = 2,
    Cancelled = 3,
    Expired = 4
}
