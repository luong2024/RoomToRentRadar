using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.Ports.Outbound;

/// <summary>
/// Outbound persistence port for administrative room listing moderation (US14).
/// </summary>
public interface IRoomModerationRepository
{
    Task<(IReadOnlyList<Room> Items, int TotalCount)> GetPendingAsync(
        string? campusId,
        int page,
        int pageSize,
        bool descending,
        CancellationToken cancellationToken = default);

    Task<Room?> GetByIdForModerationAsync(
        string roomId,
        CancellationToken cancellationToken = default);

    Task SaveModerationAsync(
        Room room,
        CancellationToken cancellationToken = default);
}
