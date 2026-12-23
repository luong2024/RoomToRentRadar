using Microsoft.Azure.Cosmos;
using Moq;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;
using System.Net;

namespace RoomToRentRadar.Adapters.Tests.Persistence;

[TestFixture]
public class CosmosRoomRepositoryTests
{
    private Mock<Container> _containerMock = null!;
    private CosmosRoomRepository _repository = null!;

    [SetUp]
    public void SetUp()
    {
        _containerMock = new Mock<Container>();
        _repository = new CosmosRoomRepository(_containerMock.Object);
    }

    [TestCase("distance_asc", 0)]
    [TestCase("distance_desc", 4)]
    public async Task DistancePage_ReadsOnlySelectedFullDocuments(string sort, int latitude)
    {
        var rows = Enumerable.Range(0, 250).Reverse().Select(i => new RoomDocument
        {
            Id = $"room-{i:D3}", Latitude = i % 5, Longitude = 0
        }).ToArray();
        var expected = rows.Where(row => row.Latitude == latitude).Select(row => row.Id)
            .Order(StringComparer.Ordinal).Skip(10).Take(10).ToArray();
        _containerMock.Setup(c => c.GetItemQueryIterator<int>(It.IsAny<QueryDefinition>(), null, It.IsAny<QueryRequestOptions>()))
            .Returns(Feed(new[] { rows.Length }));
        _containerMock.Setup(c => c.GetItemQueryIterator<RoomDocument>(
            It.Is<QueryDefinition>(q => q.QueryText.StartsWith("SELECT c.id, c.latitude, c.longitude") && !q.QueryText.Contains('*')), null, null))
            .Returns(Feed(rows));
        _containerMock.Setup(c => c.GetItemQueryIterator<RoomDocument>(
            It.Is<QueryDefinition>(q => q.QueryText.StartsWith("SELECT * FROM c WHERE ARRAY_CONTAINS(@ids, c.id)")), null, It.IsAny<QueryRequestOptions>()))
            .Returns((QueryDefinition q, string _, QueryRequestOptions options) =>
            {
                var ids = (string[])q.GetQueryParameters().Single(p => p.Name == "@ids").Value;
                Assert.That(ids, Is.EqualTo(expected));
                return Feed(rows.Where(row => ids.Contains(row.Id)).ToArray());
            });

        var query = new SearchRoomsQuery(latitude: 0, longitude: 0, sortBy: sort, pageNumber: 2, pageSize: 10);
        var page = await _repository.SearchAsync(query);
        Assert.That(page.TotalCount, Is.EqualTo(250));
        Assert.That(page.Items.Select(room => room.Id), Is.EqualTo(expected));
    }

    private static FeedIterator<T> Feed<T>(T[] items)
    {
        var response = new Mock<FeedResponse<T>>();
        response.Setup(r => r.GetEnumerator()).Returns(() => ((IEnumerable<T>)items).GetEnumerator());
        var iterator = new Mock<FeedIterator<T>>();
        iterator.SetupSequence(i => i.HasMoreResults).Returns(true).Returns(false);
        iterator.Setup(i => i.ReadNextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(response.Object);
        return iterator.Object;
    }

    [Test]
    public async Task CreateAsync_ShouldPersistRoomThroughRoomDocumentWithGeoJsonLocation()
    {
        // Arrange
        var room = new Room
        {
            Id = "room-123",
            Title = "Phòng trọ cao cấp",
            Description = "Mô tả phòng",
            Price = 3000000m,
            Area = 30.5,
            Address = "123 Đường Lương Ngọc Quyến",
            Latitude = 21.5890,
            Longitude = 105.8100,
            Status = RoomStatus.Available,
            IsVerified = true,
            RoomType = "Khép kín"
        };

        RoomDocument? capturedDoc = null;
        PartitionKey? capturedPk = null;

        var mockResponse = new Mock<ItemResponse<RoomDocument>>();
        mockResponse.Setup(r => r.Resource).Returns(() => capturedDoc!);

        _containerMock
            .Setup(c => c.CreateItemAsync(
                It.IsAny<RoomDocument>(),
                It.IsAny<PartitionKey?>(),
                It.IsAny<ItemRequestOptions>(),
                It.IsAny<CancellationToken>()))
            .Callback<RoomDocument, PartitionKey?, ItemRequestOptions, CancellationToken>((doc, pk, _, _) =>
            {
                capturedDoc = doc;
                capturedPk = pk;
            })
            .ReturnsAsync(mockResponse.Object);

        // Act
        var result = await _repository.CreateAsync(room);

        // Assert
        Assert.That(capturedDoc, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(capturedDoc!.Id, Is.EqualTo(room.Id));
            Assert.That(capturedDoc.Latitude, Is.EqualTo(21.5890));
            Assert.That(capturedDoc.Longitude, Is.EqualTo(105.8100));
            Assert.That(capturedDoc.Location, Is.Not.Null);
            Assert.That(capturedDoc.Location!.Type, Is.EqualTo("Point"));
            // GeoJSON coordinates format: [longitude, latitude]
            Assert.That(capturedDoc.Location.Coordinates, Has.Length.EqualTo(2));
            Assert.That(capturedDoc.Location.Coordinates[0], Is.EqualTo(105.8100));
            Assert.That(capturedDoc.Location.Coordinates[1], Is.EqualTo(21.5890));
            Assert.That(capturedPk, Is.EqualTo(new PartitionKey(room.Id)));

            // Result returned mapped back to Domain Entity
            Assert.That(result, Is.Not.Null);
            Assert.That(result.Id, Is.EqualTo(room.Id));
            Assert.That(result.Latitude, Is.EqualTo(room.Latitude));
            Assert.That(result.Longitude, Is.EqualTo(room.Longitude));
            Assert.That(result.Title, Is.EqualTo(room.Title));
        });
    }

    [TestCase(21.5, null)]
    [TestCase(null, 105.8)]
    [TestCase(21.5, double.NegativeInfinity)]
    public void CreateAsync_RejectsInvalidDomainCoordinatesBeforeCallingCosmos(double? latitude, double? longitude)
    {
        var room = new Room { Id = "invalid-room", Latitude = latitude, Longitude = longitude };

        Assert.ThrowsAsync<InvalidLocationException>(() => _repository.CreateAsync(room));
        _containerMock.VerifyNoOtherCalls();
    }

    [Test]
    public void RoomDocument_FromDomain_WithCoordinates_ShouldSetGeoJsonPoint()
    {
        var room = new Room
        {
            Id = "room-test",
            Title = "Test Room",
            Latitude = 21.0285,
            Longitude = 105.8542
        };

        var doc = RoomDocument.FromDomain(room);

        Assert.That(doc.Location, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(doc.Location!.Type, Is.EqualTo("Point"));
            Assert.That(doc.Location.Coordinates[0], Is.EqualTo(105.8542)); // Longitude first
            Assert.That(doc.Location.Coordinates[1], Is.EqualTo(21.0285));  // Latitude second
        });
    }

    [Test]
    public void RoomDocument_FromDomainAndToDomain_PreservesLandlordOwnerId()
    {
        var ownerId = Guid.NewGuid();
        var room = new Room { Id = "owned-listing", LandlordId = ownerId };

        var roundTripped = RoomDocument.FromDomain(room).ToDomain();

        Assert.That(roundTripped.LandlordId, Is.EqualTo(ownerId));
    }

    [TestCase(RoomStatus.Available, false)]
    [TestCase(RoomStatus.Pending, true)]
    public async Task UpdateAsync_PreservesOwnerAndProjectionVersion(
        RoomStatus status, bool queuesVisibilitySync)
    {
        var existing = new RoomDocument { Id = "owned-listing", ETag = "etag-current", ProjectionVersion = 42 };
        var readResponse = new Mock<ItemResponse<RoomDocument>>();
        readResponse.SetupGet(response => response.Resource).Returns(existing);
        _containerMock.Setup(container => container.ReadItemAsync<RoomDocument>(
                "owned-listing", It.IsAny<PartitionKey>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(readResponse.Object);

        RoomDocument? replacedDocument = null;
        ItemRequestOptions? replacedOptions = null;
        _containerMock.Setup(container => container.ReplaceItemAsync(
                It.IsAny<RoomDocument>(), "owned-listing", It.IsAny<PartitionKey?>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Callback<RoomDocument, string, PartitionKey?, ItemRequestOptions, CancellationToken>((document, _, _, options, _) =>
            {
                replacedDocument = document;
                replacedOptions = options;
            })
            .ReturnsAsync(new Mock<ItemResponse<RoomDocument>>().Object);

        var room = new Room
        {
            Id = "owned-listing", LandlordId = Guid.NewGuid(), Title = "Updated",
            Status = status,
            ConcurrencyToken = "etag-current"
        };
        await _repository.UpdateAsync(room);

        Assert.Multiple(() =>
        {
            Assert.That(replacedDocument!.LandlordId, Is.EqualTo(room.LandlordId));
            Assert.That(replacedDocument.Title, Is.EqualTo("Updated"));
            Assert.That(replacedDocument.Status, Is.EqualTo((int)status));
            Assert.That(replacedDocument.PendingVisibilitySyncId.HasValue, Is.EqualTo(queuesVisibilitySync));
            Assert.That(replacedDocument.ProjectionVersion, Is.EqualTo(42));
            Assert.That(replacedOptions!.IfMatchEtag, Is.EqualTo("etag-current"));
        });
    }

    [Test]
    public async Task UpdateAsync_WhenSnapshotIsStale_UsesOriginalEtagAndReportsConflict()
    {
        var original = new RoomDocument { Id = "owned-listing", ImageUrls = ["old-url"] };
        var originalResponse = new Mock<ItemResponse<RoomDocument>>();
        originalResponse.SetupGet(response => response.Resource).Returns(original);
        originalResponse.SetupGet(response => response.ETag).Returns("etag-snapshot");
        var latest = new RoomDocument { Id = "owned-listing", ETag = "etag-newer" };
        var readResponse = new Mock<ItemResponse<RoomDocument>>();
        readResponse.SetupGet(response => response.Resource).Returns(latest);
        _containerMock.SetupSequence(container => container.ReadItemAsync<RoomDocument>(
                "owned-listing", It.IsAny<PartitionKey>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(originalResponse.Object)
            .ReturnsAsync(readResponse.Object);

        _containerMock.Setup(container => container.ReplaceItemAsync(
                It.IsAny<RoomDocument>(), "owned-listing", It.IsAny<PartitionKey?>(),
                It.Is<ItemRequestOptions>(options => options.IfMatchEtag == "etag-snapshot"), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CosmosException("Stale snapshot", HttpStatusCode.PreconditionFailed, 0, "activity", 0));

        var room = await _repository.GetByIdAsync("owned-listing");

        Assert.That(room!.ConcurrencyToken, Is.EqualTo("etag-snapshot"));
        Assert.ThrowsAsync<ConcurrencyConflictException>(() => _repository.UpdateAsync(room));
    }

    [Test]
    public void UpdateAsync_WithoutOriginalEtag_DoesNotReadOrReplaceTheDocument()
    {
        Assert.ThrowsAsync<ConcurrencyConflictException>(() => _repository.UpdateAsync(new Room { Id = "owned-listing" }));
        _containerMock.VerifyNoOtherCalls();
    }

    [Test]
    public void RoomDocument_ToDomain_CarriesEtagAsConcurrencyToken()
    {
        var room = new RoomDocument { Id = "etag-room", ETag = "etag-read" }.ToDomain();

        Assert.That(room.ConcurrencyToken, Is.EqualTo("etag-read"));
    }

    [Test]
    public async Task GetByIdAsync_WhenProjectionIsTombstoned_ReturnsNull()
    {
        var response = new Mock<ItemResponse<RoomDocument>>();
        response.SetupGet(item => item.Resource).Returns(new RoomDocument
        {
            Id = "room-deleted",
            IsDeleted = true,
            ProjectionVersion = 11
        });
        _containerMock.Setup(container => container.ReadItemAsync<RoomDocument>(
                "room-deleted", It.IsAny<PartitionKey>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(response.Object);

        var result = await _repository.GetByIdAsync("room-deleted");

        Assert.That(result, Is.Null);
    }

    [Test]
    public void RoomDocument_FromDomain_WithoutCoordinates_ShouldHaveNullLocation()
    {
        var room = new Room
        {
            Id = "room-test-no-gps",
            Title = "Test Room Without GPS",
            Latitude = null,
            Longitude = null
        };

        var doc = RoomDocument.FromDomain(room);

        Assert.That(doc.Location, Is.Null);
    }

    [Test]
    public void RoomDocument_ToDomain_WhenLatLongNull_ShouldFallbackToLocationCoordinates()
    {
        var doc = new RoomDocument
        {
            Id = "room-doc-fallback",
            Title = "Test Doc",
            Latitude = null,
            Longitude = null,
            Location = new CosmosPoint
            {
                Type = "Point",
                Coordinates = [105.8542, 21.0285]
            }
        };

        var room = doc.ToDomain();

        Assert.Multiple(() =>
        {
            Assert.That(room.Longitude, Is.EqualTo(105.8542));
            Assert.That(room.Latitude, Is.EqualTo(21.0285));
        });
    }

    [Test]
    public void MergeListingFields_WhenDetailAlreadyExists_PreservesDetailOnlyFieldsAndGallery()
    {
        var existing = new RoomDocument
        {
            Id = "room-detail-1",
            Deposit = 1_500_000m,
            RoomType = "Studio",
            Bedrooms = 2,
            Bathrooms = 1,
            Amenities = ["Air conditioner", "Washing machine"],
            HouseRules = ["No smoking"],
            LandlordPhone = "0912345678",
            LastUpdatedDate = new DateTime(2026, 11, 18, 9, 30, 0, DateTimeKind.Utc),
            ImageUrls = ["https://images.example/gallery-1.jpg", "https://images.example/gallery-2.jpg"]
        };
        var listing = new RoomListingDocument
        {
            Id = existing.Id,
            Title = "Updated listing title",
            Description = "Updated listing description",
            MonthlyRentAmount = 3_000_000m,
            AreaSquareMeters = 28,
            Address = "Updated address",
            ThumbnailUrl = "https://images.example/new-thumbnail.jpg",
            VerificationStatus = 2,
            Status = (int)RoomStatus.Available,
            Latitude = 21.587,
            Longitude = 105.808,
            CreatedAtUtc = new DateTime(2026, 11, 17, 0, 0, 0, DateTimeKind.Utc)
        };

        var merged = RoomDocument.MergeListingFields(listing, existing);

        Assert.Multiple(() =>
        {
            Assert.That(merged.Title, Is.EqualTo(listing.Title));
            Assert.That(merged.Price, Is.EqualTo(listing.MonthlyRentAmount));
            Assert.That(merged.ThumbnailUrl, Is.EqualTo(listing.ThumbnailUrl));
            Assert.That(merged.Deposit, Is.EqualTo(1_500_000m));
            Assert.That(merged.RoomType, Is.EqualTo("Studio"));
            Assert.That(merged.Bedrooms, Is.EqualTo(2));
            Assert.That(merged.Bathrooms, Is.EqualTo(1));
            Assert.That(merged.Amenities, Is.EqualTo(["Air conditioner", "Washing machine"]));
            Assert.That(merged.HouseRules, Is.EqualTo(["No smoking"]));
            Assert.That(merged.LandlordPhone, Is.EqualTo("0912345678"));
            Assert.That(merged.LastUpdatedDate, Is.EqualTo(new DateTime(2026, 11, 18, 9, 30, 0, DateTimeKind.Utc)));
            Assert.That(merged.ImageUrls, Is.EqualTo(["https://images.example/gallery-1.jpg", "https://images.example/gallery-2.jpg"]));
        });
    }

    [Test]
    public void MergeListingFields_WhenExistingDetailLacksLandlordId_BackfillsFromListing()
    {
        var landlordId = Guid.NewGuid();
        var existing = new RoomDocument
        {
            Id = "room-legacy-1",
            LandlordId = null
        };
        var listing = new RoomListingDocument
        {
            Id = "room-legacy-1",
            LandlordId = landlordId,
            CreatedAtUtc = DateTime.UtcNow
        };

        var merged = RoomDocument.MergeListingFields(listing, existing);

        Assert.That(merged.LandlordId, Is.EqualTo(landlordId));
    }

    [Test]
    public void MergeListingFields_WhenExistingDetailHasLandlordId_PreservesExistingLandlordId()
    {
        var existingLandlordId = Guid.NewGuid();
        var listingLandlordId = Guid.NewGuid();
        var existing = new RoomDocument
        {
            Id = "room-detail-2",
            LandlordId = existingLandlordId
        };
        var listing = new RoomListingDocument
        {
            Id = "room-detail-2",
            LandlordId = listingLandlordId,
            CreatedAtUtc = DateTime.UtcNow
        };

        var merged = RoomDocument.MergeListingFields(listing, existing);

        Assert.That(merged.LandlordId, Is.EqualTo(existingLandlordId));
    }

    [Test]
    public void MergeListingFields_WhenDetailIsNew_InitializesLastUpdatedDateFromListingCreation()
    {
        var createdAt = new DateTime(2026, 11, 17, 0, 0, 0, DateTimeKind.Utc);
        var listing = new RoomListingDocument
        {
            Id = "new-room",
            CreatedAtUtc = createdAt
        };

        var merged = RoomDocument.MergeListingFields(listing, existingDetail: null);

        Assert.That(merged.LastUpdatedDate, Is.EqualTo(createdAt));
    }

    [Test]
    public async Task SearchAsync_WhenKeywordHasWhitespace_ShouldBindTrimmedKeywordParameter()
    {
        // Arrange
        QueryDefinition? capturedQueryDef = null;

        var feedResponseMock = new Mock<FeedResponse<int>>();
        feedResponseMock.Setup(r => r.GetEnumerator()).Returns(new List<int> { 0 }.GetEnumerator());

        var feedIteratorMock = new Mock<FeedIterator<int>>();
        feedIteratorMock.SetupSequence(i => i.HasMoreResults)
            .Returns(true)
            .Returns(false);
        feedIteratorMock.Setup(i => i.ReadNextAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(feedResponseMock.Object);

        _containerMock
            .Setup(c => c.GetItemQueryIterator<int>(
                It.IsAny<QueryDefinition>(),
                It.IsAny<string>(),
                It.IsAny<QueryRequestOptions>()))
            .Callback<QueryDefinition, string, QueryRequestOptions>((qd, _, _) =>
            {
                capturedQueryDef = qd;
            })
            .Returns(feedIteratorMock.Object);

        var query = new SearchRoomsQuery(keyword: "  Phòng trọ giá rẻ  ");

        // Act
        await _repository.SearchAsync(query);

        // Assert
        Assert.That(capturedQueryDef, Is.Not.Null);
        var parameters = capturedQueryDef!.GetQueryParameters();
        Assert.That(parameters.Any(p => p.Name == "@keyword" && (string)p.Value == "Phòng trọ giá rẻ"), Is.True);
    }

    [Test]
    public async Task SearchAsync_WhenKeywordIsWhitespaceOnly_ShouldNotBindKeywordParameter()
    {
        // Arrange
        QueryDefinition? capturedQueryDef = null;

        var feedResponseMock = new Mock<FeedResponse<int>>();
        feedResponseMock.Setup(r => r.GetEnumerator()).Returns(new List<int> { 0 }.GetEnumerator());

        var feedIteratorMock = new Mock<FeedIterator<int>>();
        feedIteratorMock.SetupSequence(i => i.HasMoreResults)
            .Returns(true)
            .Returns(false);
        feedIteratorMock.Setup(i => i.ReadNextAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(feedResponseMock.Object);

        _containerMock
            .Setup(c => c.GetItemQueryIterator<int>(
                It.IsAny<QueryDefinition>(),
                It.IsAny<string>(),
                It.IsAny<QueryRequestOptions>()))
            .Callback<QueryDefinition, string, QueryRequestOptions>((qd, _, _) =>
            {
                capturedQueryDef = qd;
            })
            .Returns(feedIteratorMock.Object);

        var query = new SearchRoomsQuery(keyword: "   ");

        // Act
        await _repository.SearchAsync(query);

        // Assert
        Assert.That(capturedQueryDef, Is.Not.Null);
        var parameters = capturedQueryDef!.GetQueryParameters();
        Assert.That(parameters.Any(p => p.Name == "@keyword"), Is.False);
        Assert.That(capturedQueryDef.QueryText, Does.Not.Contain("@keyword"));
    }

    [Test]
    public async Task GetSimilarRoomsAsync_ShouldIncludeIsVerifiedConditionInQuery()
    {
        QueryDefinition? capturedQueryDef = null;

        var feedResponseMock = new Mock<FeedResponse<RoomDocument>>();
        feedResponseMock.Setup(r => r.GetEnumerator()).Returns(new List<RoomDocument>().GetEnumerator());

        var feedIteratorMock = new Mock<FeedIterator<RoomDocument>>();
        feedIteratorMock.SetupSequence(i => i.HasMoreResults)
            .Returns(true)
            .Returns(false);
        feedIteratorMock.Setup(i => i.ReadNextAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(feedResponseMock.Object);

        _containerMock
            .Setup(c => c.GetItemQueryIterator<RoomDocument>(
                It.IsAny<QueryDefinition>(),
                It.IsAny<string>(),
                It.IsAny<QueryRequestOptions>()))
            .Callback<QueryDefinition, string, QueryRequestOptions>((qd, _, _) =>
            {
                capturedQueryDef = qd;
            })
            .Returns(feedIteratorMock.Object);

        await _repository.GetSimilarRoomsAsync("target-room", price: 2000000m, area: 25.0);

        Assert.That(capturedQueryDef, Is.Not.Null);
        Assert.That(capturedQueryDef!.QueryText, Does.Contain("c.isVerified = true"));
    }

    [Test]
    public async Task SearchAsync_AndGetSimilarRoomsAsync_ExcludeRemovedModerationStatusInSql()
    {
        var capturedCountQueries = new List<QueryDefinition>();
        var capturedItemQueries = new List<QueryDefinition>();

        _containerMock
            .Setup(c => c.GetItemQueryIterator<int>(
                It.IsAny<QueryDefinition>(),
                It.IsAny<string?>(),
                It.IsAny<QueryRequestOptions?>()))
            .Callback<QueryDefinition, string?, QueryRequestOptions?>((qd, _, _) => capturedCountQueries.Add(qd))
            .Returns(() => Feed([1]));

        _containerMock
            .Setup(c => c.GetItemQueryIterator<RoomDocument>(
                It.IsAny<QueryDefinition>(),
                It.IsAny<string?>(),
                It.IsAny<QueryRequestOptions?>()))
            .Callback<QueryDefinition, string?, QueryRequestOptions?>((qd, _, _) => capturedItemQueries.Add(qd))
            .Returns(() => Feed(Array.Empty<RoomDocument>()));

        await _repository.SearchAsync(new SearchRoomsQuery(pageNumber: 1, pageSize: 10) { CampusId = "campus-ictu" });
        await _repository.GetSimilarRoomsAsync("room-ref", price: 2_000_000m, area: 22.0);

        Assert.Multiple(() =>
        {
            Assert.That(capturedCountQueries, Has.Count.EqualTo(1));
            Assert.That(capturedItemQueries, Has.Count.EqualTo(2));

            foreach (var query in capturedCountQueries.Concat(capturedItemQueries))
            {
                Assert.That(query.QueryText, Does.Contain("c.moderationStatus != 4"));
                Assert.That(query.QueryText, Does.Contain("(NOT IS_DEFINED(c.requiresAdminApproval) OR c.requiresAdminApproval = false)"));
            }
        });
    }
}
