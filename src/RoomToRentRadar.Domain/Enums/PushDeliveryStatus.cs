namespace RoomToRentRadar.Domain.Enums;

/// <summary>
/// Standardized delivery outcome returned by any push notification provider implementation (LSP).
/// </summary>
public enum PushDeliveryStatus
{
    Delivered = 0,
    Simulated = 1,
    Failed = 2
}
