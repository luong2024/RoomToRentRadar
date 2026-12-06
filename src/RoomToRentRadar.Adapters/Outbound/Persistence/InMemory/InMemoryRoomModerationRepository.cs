using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.InMemory;

public sealed class InMemoryRoomModerationRepository : IRoomModerationRepository
{
    private readonly InMemoryRoomRepository _roomRepository;

    public InMemoryRoomModerationRepository(InMemoryRoomRepository roomRepository)
    {
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
    }

    public Task<(IReadOnlyList<Room> Items, int TotalCount)> GetPendingAsync(
        string? campusId,
        int page,
        int pageSize,
        bool descending,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var query = _roomRepository
            .GetAllSnapshot()
            .Where(room => room.IsPendingModeration);

        if (!string.IsNullOrWhiteSpace(campusId))
        {
            var trimmedCampus = campusId.Trim();
            query = query.Where(room => string.Equals(room.CampusId, trimmedCampus, StringComparison.Ordinal));
        }

        var ordered = descending
            ? query.OrderByDescending(room => room.CreatedAt).ThenByDescending(room => room.Id, StringComparer.Ordinal)
            : query.OrderBy(room => room.CreatedAt).ThenBy(room => room.Id, StringComparer.Ordinal);

        var matching = ordered.ToList();
        var totalCount = matching.Count;

        var safePage = Math.Max(1, page);
        var safePageSize = Math.Clamp(pageSize, 1, 100);
        var rawOffset = ((long)safePage - 1) * safePageSize;

        IReadOnlyList<Room> pageItems = rawOffset >= totalCount || rawOffset > int.MaxValue
            ? Array.Empty<Room>()
            : matching.Skip((int)rawOffset).Take(safePageSize).ToList();

        return Task.FromResult((pageItems, totalCount));
    }

    public Task<Room?> GetByIdForModerationAsync(
        string roomId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_roomRepository.GetSnapshotById(roomId));
    }

    public Task SaveModerationAsync(
        Room room,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _roomRepository.CompareAndSwapModeration(room);
        return Task.CompletedTask;
    }
}
