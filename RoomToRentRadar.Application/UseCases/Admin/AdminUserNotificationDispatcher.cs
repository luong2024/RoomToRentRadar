using System.Diagnostics;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Admin;

/// <summary>
/// Best-effort post-commit inbox + push notification dispatcher for Admin landlord verification
/// decisions (UC-40, BR-ADM-01, BR-I18N-04). Never fails the already-committed admin operation.
/// </summary>
internal static class AdminUserNotificationDispatcher
{
    public static async Task DispatchAsync(
        INotificationRepository notificationRepository,
        IDeviceRegistrationRepository deviceRepository,
        IPushNotificationPort pushPort,
        string recipientUserId,
        NotificationType type,
        string title,
        string body,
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
                targetType: null,
                targetId: null,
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
                new PushMessage(title, body, type, null, null),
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
                "Admin user notification '{0}' for user '{1}' failed: {2}", type, recipientUserId, ex.GetType().Name);
        }
    }
}
