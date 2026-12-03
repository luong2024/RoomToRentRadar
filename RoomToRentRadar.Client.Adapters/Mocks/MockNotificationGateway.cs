using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Requests.Notifications;
using RoomToRentRadar.Ports.Contracts.Responses.Notifications;

namespace RoomToRentRadar.Client.Adapters.Mocks;

/// <summary>
/// Deterministic in-memory <see cref="INotificationGateway"/> for Debug builds (<c>UseMocks = true</c>).
/// </summary>
public sealed class MockNotificationGateway : INotificationGateway
{
    private readonly object _gate = new();
    private readonly Dictionary<Guid, RegisterDeviceRequest> _devices = [];
    private readonly List<NotificationDto> _notifications =
    [
        new(
            Id: "mock-noti-1",
            Type: NotificationType.NewListingMatch,
            Title: "New room matching \"Near ICTU\"",
            Body: "Phòng trọ mới gần ICTU · 2,200,000 ₫/mo · 22 m²",
            TargetType: NotificationTargetType.Room,
            TargetId: "room-ictu-1",
            IsRead: false,
            CreatedAtUtc: DateTime.UtcNow.AddMinutes(-15))
    ];

    public Task RegisterDeviceAsync(Guid installationId, RegisterDeviceRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            _devices[installationId] = request;
        }

        return Task.CompletedTask;
    }

    public Task UnregisterDeviceAsync(Guid installationId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _devices.Remove(installationId);
        }

        return Task.CompletedTask;
    }

    public Task<PagedNotifications> ListMyNotificationsAsync(int pageNumber = 1, int pageSize = 20, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var ordered = _notifications
                .OrderByDescending(n => n.CreatedAtUtc)
                .ThenBy(n => n.Id, StringComparer.Ordinal)
                .ToList();
            var unreadCount = ordered.Count(n => !n.IsRead);
            var safePage = Math.Max(1, pageNumber);
            var safeSize = Math.Clamp(pageSize, 1, 50);
            var items = ordered.Skip((safePage - 1) * safeSize).Take(safeSize).ToArray();
            return Task.FromResult(new PagedNotifications(items, ordered.Count, safePage, safeSize, unreadCount));
        }
    }

    public Task MarkNotificationsReadAsync(MarkNotificationsReadRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            var idSet = request.Ids is null
                ? null
                : new HashSet<string>(request.Ids, StringComparer.Ordinal);

            for (var i = 0; i < _notifications.Count; i++)
            {
                var item = _notifications[i];
                if (item.IsRead)
                {
                    continue;
                }

                if (request.All || (idSet is not null && idSet.Contains(item.Id)))
                {
                    _notifications[i] = item with { IsRead = true };
                }
            }
        }

        return Task.CompletedTask;
    }
}
