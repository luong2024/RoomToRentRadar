using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

public sealed record PagedNotificationEntries(
    IReadOnlyList<Notification> Items,
    int TotalCount,
    int UnreadCount);

/// <summary>Persistence port for in-app notifications (<c>docs/erd.md</c> §4.13, anti-IDOR ownership scoped).</summary>
public interface INotificationRepository
{
    Task AddAsync(Notification notification, CancellationToken ct = default);

    Task<PagedNotificationEntries> ListByUserIdAsync(
        string userId,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default);

    Task MarkReadAsync(
        string userId,
        IReadOnlyCollection<string>? ids,
        bool markAll,
        CancellationToken ct = default);
}
