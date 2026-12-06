using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;

/// <summary>
/// Narrow reader adapter (ISP) that paginates through all displayable rooms in the repository
/// so recently published or updated listings beyond page 1 are never missed (US07 AC2).
/// </summary>
public sealed class RecentDisplayableRoomsReader : IRecentDisplayableRoomsReader
{
    public const int DefaultBatchSize = 100;
    private const int MaxPagesSafetyLimit = 1000;

    private readonly IRoomRepository _roomRepository;
    private readonly int _batchSize;

    public RecentDisplayableRoomsReader(
        IRoomRepository roomRepository,
        int batchSize = DefaultBatchSize)
    {
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
        _batchSize = Math.Clamp(batchSize, 1, 500);
    }

    public async Task<IReadOnlyList<Room>> GetDisplayableUpdatedSinceAsync(
        DateTimeOffset sinceUtc,
        CancellationToken cancellationToken = default)
    {
        var sinceDateTimeUtc = sinceUtc.UtcDateTime;
        var results = new List<Room>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var pageNumber = 1;
        var scannedCount = 0;

        while (pageNumber <= MaxPagesSafetyLimit)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var query = new SearchRoomsQuery(
                pageNumber: pageNumber,
                pageSize: _batchSize,
                sortBy: "newest");

            var (items, totalCount) = await _roomRepository.SearchAsync(query, cancellationToken);
            if (items.Count == 0)
            {
                break;
            }

            foreach (var room in items)
            {
                if (room.IsDisplayable &&
                    (room.LastUpdatedDate >= sinceDateTimeUtc || room.CreatedAt >= sinceDateTimeUtc) &&
                    seenIds.Add(room.Id))
                {
                    results.Add(room);
                }
            }

            scannedCount += items.Count;
            if (items.Count < _batchSize || (totalCount > 0 && scannedCount >= totalCount))
            {
                break;
            }

            pageNumber++;
        }

        return results;
    }
}
