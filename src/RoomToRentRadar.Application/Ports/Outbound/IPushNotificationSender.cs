using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.Ports.Outbound;

/// <summary>
/// Outbound port for delivering a push notification to a registered client device (OCP/LSP/DIP).
/// Implementations must always return a <see cref="PushDeliveryResult"/> and never throw NotSupportedException.
/// </summary>
public interface IPushNotificationSender
{
    /// <summary>
    /// Indicates whether this provider only simulates delivery without sending a real remote push.
    /// </summary>
    bool IsSimulatedProvider => false;

    Task<PushDeliveryResult> SendAsync(
        PushDeviceRegistration device,
        PushNotificationMessage message,
        CancellationToken cancellationToken = default);
}
