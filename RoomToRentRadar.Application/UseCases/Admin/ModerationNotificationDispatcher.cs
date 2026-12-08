using System.Diagnostics;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Admin;

/// <summary>
/// Best-effort post-commit notification for moderation decisions (BR-I18N-04, ADR-010, BR-RPT-08): persists the
/// recipient's inbox item, pushes to the registered devices and removes invalid tokens. A notification
/// failure never fails the moderation request that already committed.
/// </summary>
internal static class ModerationNotificationDispatcher
{
    public static Task DispatchAsync(
        INotificationRepository notificationRepository,
        IDeviceRegistrationRepository deviceRepository,
        IPushNotificationPort pushPort,
        string recipientUserId,
        NotificationType type,
        string title,
        string body,
        string roomId,
        DateTime utcNow,
        CancellationToken ct = default) =>
        DispatchAsync(
            notificationRepository,
            deviceRepository,
            pushPort,
            recipientUserId,
            type,
            title,
            body,
            NotificationTargetType.Room,
            roomId,
            utcNow,
            ct);

    public static async Task DispatchAsync(
        INotificationRepository notificationRepository,
        IDeviceRegistrationRepository deviceRepository,
        IPushNotificationPort pushPort,
        string recipientUserId,
        NotificationType type,
        string title,
        string body,
        NotificationTargetType? targetType,
        string? targetId,
        DateTime utcNow,
        CancellationToken ct = default)
    {
        try
        {
            var notification = Notification.Create(
                id: Guid.NewGuid().ToString("N"),
                userId: recipientUserId,
                type: type,
                title: title,
                body: body,
                targetType: targetType,
                targetId: targetId,
                utcNow: utcNow);

            await notificationRepository.AddAsync(notification, ct).ConfigureAwait(false);

            var registrations = await deviceRepository.ListByUserIdAsync(recipientUserId, ct).ConfigureAwait(false);
            var tokens = registrations
                .Select(registration => registration.PushToken)
                .Where(token => !string.IsNullOrWhiteSpace(token))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            if (tokens.Count == 0)
            {
                return;
            }

            var result = await pushPort.SendAsync(
                tokens,
                new PushMessage(title, body, type, targetType, targetId),
                ct).ConfigureAwait(false);

            if (result.InvalidTokens.Count > 0)
            {
                await deviceRepository.DeleteByPushTokensAsync(result.InvalidTokens, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning(
                "Moderation notification '{0}' for target '{1}:{2}' failed: {3}",
                type, targetType, targetId, ex.GetType().Name);
        }
    }
}
