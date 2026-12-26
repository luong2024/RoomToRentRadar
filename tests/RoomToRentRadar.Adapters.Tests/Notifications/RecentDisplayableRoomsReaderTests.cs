using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Tests.Notifications;

[TestFixture]
public class RecentDisplayableRoomsReaderTests
{
    [Test]
    public async Task GetDisplayableUpdatedSinceAsync_WithMoreThan100Rooms_ShouldReturnUpdatedRoomsBeyondPage1()
    {
        var nowUtc = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        var sinceUtc = nowUtc.AddMinutes(-15);

        // Create 130 displayable rooms: first 100 are older than 15 min, rooms 115 & 128 on page 2 were updated within 15 min.
        var allRooms = new List<Room>();
        for (var i = 1; i <= 130; i++)
        {
            var isRecentlyUpdated = i is 115 or 128;
            allRooms.Add(new Room
            {
                Id = $"room-{i:D3}",
                Title = $"Room {i}",
                Price = 1_500_000m,
                Area = 20,
                Address = "Z115 Street",
                RoomType = "BoardingRoom",
                Status = RoomStatus.Available,
                IsVerified = true,
                CreatedAt = nowUtc.AddDays(-i).UtcDateTime,
                LastUpdatedDate = isRecentlyUpdated
                    ? nowUtc.AddMinutes(-3).UtcDateTime
                    : nowUtc.AddHours(-5).UtcDateTime
            });
        }

        // Add one non-displayable room on page 2 that was recently updated (must be excluded).
        allRooms.Add(new Room
        {
            Id = "room-pending",
            Title = "Pending Room",
            Price = 1_500_000m,
            Area = 20,
            Status = RoomStatus.Pending,
            IsVerified = false,
            CreatedAt = nowUtc.AddDays(-131).UtcDateTime,
            LastUpdatedDate = nowUtc.AddMinutes(-1).UtcDateTime
        });

        var repo = new PagingFakeRoomRepository(allRooms);
        var reader = new RecentDisplayableRoomsReader(repo, batchSize: 100);

        var recent = await reader.GetDisplayableUpdatedSinceAsync(sinceUtc);

        Assert.Multiple(() =>
        {
            Assert.That(repo.RequestedPages, Is.EqualTo(new[] { 1, 2 }));
            Assert.That(recent.Select(r => r.Id), Is.EquivalentTo(new[] { "room-115", "room-128" }));
        });
    }

    private sealed class PagingFakeRoomRepository(IReadOnlyList<Room> rooms) : IRoomRepository
    {
        public List<int> RequestedPages { get; } = [];

        public Task<Room?> GetByIdAsync(string id, CancellationToken cancellationToken = default) =>
            Task.FromResult(rooms.FirstOrDefault(r => r.Id == id));

        public Task<IReadOnlyList<Room>> GetSimilarRoomsAsync(string roomId, decimal price, double area, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Room>>([]);

        public Task<(IReadOnlyList<Room> Items, int TotalCount)> SearchAsync(SearchRoomsQuery query, CancellationToken ct = default)
        {
            RequestedPages.Add(query.PageNumber);
            var pageItems = rooms
                .Skip((query.PageNumber - 1) * query.PageSize)
                .Take(query.PageSize)
                .ToList();

            return Task.FromResult<(IReadOnlyList<Room>, int)>((pageItems, rooms.Count));
        }
    }
}
