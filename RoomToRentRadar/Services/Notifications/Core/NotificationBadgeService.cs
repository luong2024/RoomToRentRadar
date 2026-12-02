using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadar.Services.Notifications.Core;

public sealed class NotificationBadgeService : INotificationBadgeService
{
    private readonly INotificationGateway _gateway;
    private readonly IAppSession _appSession;
    private int _unreadCount;

    public NotificationBadgeService(INotificationGateway gateway, IAppSession appSession)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
        _appSession = appSession ?? throw new ArgumentNullException(nameof(appSession));
    }

    public int UnreadCount => Volatile.Read(ref _unreadCount);

    public bool HasUnread => UnreadCount > 0;

    public event EventHandler? UnreadCountChanged;

    public async Task RefreshUnreadCountAsync(CancellationToken ct = default)
    {
        if (_appSession.CurrentRole is null)
        {
            Clear();
            return;
        }

        try
        {
            var page = await _gateway.ListMyNotificationsAsync(pageNumber: 1, pageSize: 1, ct).ConfigureAwait(false);
            SetUnreadCount(page.UnreadCount);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Keep last known count on transient/offline failure.
        }
    }

    public void SetUnreadCount(int count)
    {
        var normalized = Math.Max(0, count);
        var previous = Interlocked.Exchange(ref _unreadCount, normalized);
        if (previous != normalized)
        {
            UnreadCountChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void DecrementUnreadCount()
    {
        while (true)
        {
            var current = Volatile.Read(ref _unreadCount);
            if (current <= 0)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref _unreadCount, current - 1, current) == current)
            {
                UnreadCountChanged?.Invoke(this, EventArgs.Empty);
                return;
            }
        }
    }

    public void Clear() => SetUnreadCount(0);
}
