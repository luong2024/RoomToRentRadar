namespace RoomToRentRadar.Adapters.Tests.Persistence;

using Microsoft.Azure.Cosmos;
using Moq;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Adapters.Outbound.Persistence.InMemory;
using RoomToRentRadar.Domain.Entities;

[TestFixture]
public sealed class CosmosRoomRepositoryLandlordQueryTests
{
    [Test]
    public async Task CosmosGetByLandlordIdAsync_EmptyGuid_ReturnsEmptyWithoutQueryingContainer()
    {
        var containerMock = new Mock<Container>(MockBehavior.Strict);
        var repository = new CosmosRoomRepository(containerMock.Object);

        var result = await repository.GetByLandlordIdAsync(Guid.Empty);

        Assert.That(result, Is.Empty);
        containerMock.VerifyNoOtherCalls();
    }

    [Test]
    public async Task CosmosGetByLandlordIdAsync_QueriesByLandlordIdAndSkipsSoftDeletedDocuments()
    {
        var landlordId = Guid.NewGuid();
        var activeDoc = new RoomDocument
        {
            Id = "room-active",
            LandlordId = landlordId,
            Title = "Active Room",
            Address = "10 Street",
            Price = 2_000_000m,
            Area = 20,
            Status = (int)RoomStatus.Pending,
            IsVerified = false,
            IsDeleted = false,
            Latitude = 21.585,
            Longitude = 105.807
        };
        var deletedDoc = new RoomDocument
        {
            Id = "room-deleted",
            LandlordId = landlordId,
            Title = "Deleted Room",
            Address = "12 Street",
            Price = 2_000_000m,
            Area = 20,
            IsDeleted = true
        };

        var feedResponseMock = new Mock<FeedResponse<RoomDocument>>();
        feedResponseMock.Setup(r => r.GetEnumerator()).Returns(() => new List<RoomDocument> { activeDoc, deletedDoc }.GetEnumerator());

        var iteratorMock = new Mock<FeedIterator<RoomDocument>>();
        iteratorMock.SetupSequence(i => i.HasMoreResults).Returns(true).Returns(false);
        iteratorMock.Setup(i => i.ReadNextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(feedResponseMock.Object);

        QueryDefinition? capturedQuery = null;
        var containerMock = new Mock<Container>();
        containerMock
            .Setup(c => c.GetItemQueryIterator<RoomDocument>(
                It.IsAny<QueryDefinition>(),
                It.IsAny<string?>(),
                It.IsAny<QueryRequestOptions?>()))
            .Callback<QueryDefinition, string?, QueryRequestOptions?>((q, _, _) => capturedQuery = q)
            .Returns(iteratorMock.Object);

        var repository = new CosmosRoomRepository(containerMock.Object);

        var rooms = await repository.GetByLandlordIdAsync(landlordId);

        Assert.Multiple(() =>
        {
            Assert.That(capturedQuery, Is.Not.Null);
            Assert.That(capturedQuery!.QueryText, Does.Contain("c.landlordId = @landlordId"));
            Assert.That(capturedQuery.QueryText, Does.Contain("isDeleted"));
            Assert.That(rooms, Has.Count.EqualTo(1));
            Assert.That(rooms[0].Id, Is.EqualTo("room-active"));
            Assert.That(rooms[0].Latitude, Is.EqualTo(21.585));
            Assert.That(rooms[0].Longitude, Is.EqualTo(105.807));
        });
    }

    [Test]
    public async Task InMemoryGetByLandlordIdAsync_FiltersByExactOwner()
    {
        var ownerA = Guid.NewGuid();
        var ownerB = Guid.NewGuid();
        var repository = new InMemoryRoomRepository(
        [
            new Room { Id = "a1", LandlordId = ownerA, Title = "A1", Address = "1", Price = 1_000_000m, Area = 15 },
            new Room { Id = "b1", LandlordId = ownerB, Title = "B1", Address = "2", Price = 1_000_000m, Area = 15 },
            new Room { Id = "unowned", LandlordId = null, Title = "U", Address = "3", Price = 1_000_000m, Area = 15 }
        ]);

        var results = await repository.GetByLandlordIdAsync(ownerA);

        Assert.That(results.Select(r => r.Id), Is.EqualTo(new[] { "a1" }));
    }
}
