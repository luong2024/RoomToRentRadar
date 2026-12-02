using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadar.Services.Notifications.Core;

public sealed class NotificationBadgeService : INotificationBadgeService
{
    public NotificationBadgeService(INotificationGateway gateway, IAppSession appSession)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(appSession);
    }

    public int UnreadCount => 0;

    public bool HasUnread => false;

    public event EventHandler? UnreadCountChanged;

    public Task RefreshUnreadCountAsync(CancellationToken ct = default) => Task.CompletedTask;

    public void SetUnreadCount(int count) => UnreadCountChanged?.Invoke(this, EventArgs.Empty);

    public void DecrementUnreadCount()
    {
    }

    public void Clear()
    {
    }
}
