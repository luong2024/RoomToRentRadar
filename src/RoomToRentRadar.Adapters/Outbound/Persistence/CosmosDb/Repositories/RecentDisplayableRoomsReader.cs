using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;

/// <summary>
/// Narrow reader adapter (ISP) that queries recently updated displayable rooms for background alert dispatch.
/// </summary>
public sealed class RecentDisplayableRoomsReader : IRecentDisplayableRoomsReader
{
    private const int ScanBatchSize = 100;
    private readonly IRoomRepository _roomRepository;

    public RecentDisplayableRoomsReader(IRoomRepository roomRepository)
    {
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
    }

    public async Task<IReadOnlyList<Room>> GetDisplayableUpdatedSinceAsync(
        DateTimeOffset sinceUtc,
        CancellationToken cancellationToken = default)
    {
        var query = new SearchRoomsQuery(
            pageNumber: 1,
            pageSize: ScanBatchSize,
            sortBy: "newest");

        var (items, _) = await _roomRepository.SearchAsync(query, cancellationToken);
        var sinceDateTimeUtc = sinceUtc.UtcDateTime;

        return items
            .Where(room => room.IsDisplayable &&
                           (room.LastUpdatedDate >= sinceDateTimeUtc || room.CreatedAt >= sinceDateTimeUtc))
            .ToList();
    }
}
