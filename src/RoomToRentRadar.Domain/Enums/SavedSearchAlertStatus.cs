namespace RoomToRentRadar.Domain.Enums;

/// <summary>
/// Represents the notification state for a saved search alert rule (US07 AC1, AC3).
/// </summary>
public enum SavedSearchAlertStatus
{
    /// <summary>
    /// Search is saved for convenience only; alerts are turned off.
    /// </summary>
    Disabled = 0,

    /// <summary>
    /// Alerts are active and matching listings will trigger notifications up to the daily limit.
    /// </summary>
    Active = 1,

    /// <summary>
    /// Alerts are temporarily paused by the user and can be resumed at any time.
    /// </summary>
    Paused = 2
}
