namespace RoomToRentRadar.Services.Notifications.Core;

/// <summary>
/// Shared unread notification counter driving the Explore bell dot and Account row badge (US07 / T07.3).
/// Kept pure C# for unit testing; subscribers should use weak references.
/// </summary>
public interface INotificationBadgeService
{
    int UnreadCount { get; }

    bool HasUnread { get; }

    event EventHandler? UnreadCountChanged;

    Task RefreshUnreadCountAsync(CancellationToken ct = default);

    void SetUnreadCount(int count);

    void DecrementUnreadCount();

    void Clear();
}
