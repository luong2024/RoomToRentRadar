using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Azure.Cosmos;
using Moq;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Adapters.Outbound.Persistence.InMemory;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Adapters.Tests;

public class RoomSearchRefactoringTests
{
    [Test]
    public async Task Search_CacheKeyVersionAndTtlPreserveNormalizedUnresolvedQuery()
    {
        var rooms = new Mock<IRoomRepository>();
        rooms.Setup(r => r.SearchAsync(It.IsAny<SearchRoomsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Array.Empty<Room>(), 0));
        var campuses = new Mock<ICampusRepository>();
        campuses.Setup(r => r.GetByIdAsync("campus", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Campus("campus", "Campus", "C", new GeoLocation(21, 105), "Address"));
        var cache = new Mock<ICacheService>();
        cache.Setup(c => c.GetAsync<string>("rooms:campus:campus:version", It.IsAny<CancellationToken>()))
            .ReturnsAsync("7");
        var query = new SearchRoomsQuery { CampusId = " campus ", Keyword = " room ", SortBy = "price", SortOrder = "desc" };
        var normalized = query with { CampusId = "campus", Keyword = "room", SortBy = "price_desc", SortOrder = null };
        var expectedKey = "rooms:search:v7:" + Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(normalized)));
        var useCase = new SearchRoomsUseCase(rooms.Object, campuses.Object, cache.Object);

        var result = await useCase.ExecuteUnifiedAsync(query);

        cache.Verify(c => c.SetAsync(expectedKey, result, TimeSpan.FromMinutes(2), It.IsAny<CancellationToken>()), Times.Once);
        rooms.Verify(r => r.SearchAsync(It.Is<SearchRoomsQuery>(q => q.Latitude == 21 && q.Longitude == 105), It.IsAny<CancellationToken>()), Times.Once);

        cache.Setup(c => c.GetAsync<UnifiedRoomSearchResult>(expectedKey, It.IsAny<CancellationToken>())).ReturnsAsync(result);
        Assert.That(await useCase.ExecuteUnifiedAsync(query), Is.SameAs(result));
        campuses.Verify(c => c.GetByIdAsync("campus", It.IsAny<CancellationToken>()), Times.Once);
        rooms.Verify(r => r.SearchAsync(It.IsAny<SearchRoomsQuery>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestCase(RoomStatus.Available, true)]
    [TestCase(RoomStatus.Available, false)]
    [TestCase(RoomStatus.Pending, false)]
    [TestCase(RoomStatus.Rented, true)]
    public async Task DetailRepositories_PreserveVisibilityAndMissingCollectionContract(RoomStatus status, bool verified)
    {
        var room = new Room { Id = "room", Status = status, IsVerified = verified, ImageUrls = null!, Amenities = null! };
        var inMemory = new InMemoryRoomRepository([room]);
        var response = new Mock<ItemResponse<RoomDocument>>();
        response.Setup(r => r.Resource).Returns(new RoomDocument
        {
            Id = "room", Status = (int)status, IsVerified = verified, ImageUrls = null!, Amenities = null!
        });
        var container = new Mock<Container>();
        container.Setup(c => c.ReadItemAsync<RoomDocument>("room", new PartitionKey("room"), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(response.Object);
        IRoomRepository[] repositories = [inMemory, new CosmosRoomRepository(container.Object)];

        foreach (var repository in repositories)
        {
            var stored = await repository.GetByIdAsync("room");
            Assert.That(stored, Is.Not.Null);
            var dto = new RoomDetailsMapper().ToDetails(stored!, false);
            Assert.Multiple(() =>
            {
                Assert.That(dto.Status, Is.EqualTo(status.ToString()));
                Assert.That(dto.IsVerified, Is.EqualTo(verified));
                Assert.That(dto.ImageUrls, Is.Empty);
                Assert.That(dto.Amenities, Is.Empty);
                Assert.That(dto.Latitude, Is.Null);
                Assert.That(dto.Longitude, Is.Null);
            });
        }
    }

    [Test]
    public async Task DetailRepositories_MissingRoomReturnsNull()
    {
        var container = new Mock<Container>();
        container.Setup(c => c.ReadItemAsync<RoomDocument>("missing", new PartitionKey("missing"), null, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CosmosException("missing", HttpStatusCode.NotFound, 0, "test", 0));
        IRoomRepository[] repositories = [new InMemoryRoomRepository(), new CosmosRoomRepository(container.Object)];
        foreach (var repository in repositories)
        {
            Assert.That(await repository.GetByIdAsync("missing"), Is.Null);
        }
    }
}
