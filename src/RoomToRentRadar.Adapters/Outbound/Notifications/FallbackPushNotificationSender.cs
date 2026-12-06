using Microsoft.Extensions.Logging;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Outbound.Notifications;

/// <summary>
/// Safe fallback push notification sender used when external push credentials (e.g., FCM key)
/// are not yet provisioned (US07 / T07.2). Always honors LSP by returning PushDeliveryResult.Simulated.
/// </summary>
public sealed class FallbackPushNotificationSender : IPushNotificationSender
{
    private readonly ILogger<FallbackPushNotificationSender> _logger;

    public bool IsSimulatedProvider => true;

    public FallbackPushNotificationSender(ILogger<FallbackPushNotificationSender> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public Task<PushDeliveryResult> SendAsync(
        PushDeviceRegistration device,
        PushNotificationMessage message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(message);

        var simulatedId = $"sim-{Guid.NewGuid():N}";
        _logger.LogInformation(
            "Simulated push notification {MessageId} to user {UserId} ({Platform}): {Title} | RoomId={RoomId}",
            simulatedId,
            device.UserId,
            device.Platform,
            message.Title,
            message.RoomId);

        return Task.FromResult(PushDeliveryResult.Simulated(simulatedId));
    }
}
