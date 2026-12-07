using System.Net;
using Microsoft.Azure.Cosmos;
using Moq;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;
using DetailRoomStatus = RoomToRentRadar.Domain.Entities.RoomStatus;
using ListingRoomStatus = RoomToRentRadar.Domain.Enums.RoomStatus;

namespace RoomToRentRadar.Adapters.Tests.Persistence;

[TestFixture]
public sealed class ListingPublishingAdaptersTests
{
    private CosmosDbContext _dbContext = null!;
    private InMemoryCosmosContainer<RoomPhotoDocument> _photoContainer = null!;

    [SetUp]
    public void SetUp()
    {
        _dbContext = CosmosDbContext.CreateInMemory();
        _photoContainer = (InMemoryCosmosContainer<RoomPhotoDocument>)_dbContext.RoomPhotos;
    }

    [TearDown]
    public void TearDown()
    {
        _dbContext.Dispose();
    }

    [Test]
    public async Task CosmosRoomPhotoRepository_ConcurrentDeletesFromFourStandardPhotos_NeverDropsBelowThree()
    {
        var instanceA = new CosmosRoomPhotoRepository(_dbContext);
        var instanceB = new CosmosRoomPhotoRepository(_dbContext);
        const string roomId = "room-conc-delete";

        for (var i = 0; i < 4; i++)
        {
            await instanceA.AddWithinQuotaAsync(roomId, new RoomPhotoUploadPolicy(), i == 0,
                (order, isCover) => CreatePhoto($"std-{i}", roomId, order, isCover, is360: false));
        }

        await instanceA.ApplyPublicationGuardAsync(roomId, RoomPhoto.MinStandardPhotosForPublish);

        var bothReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrived = 0;
        _photoContainer.OnBeforeBatchAsync = async _ =>
        {
            if (Interlocked.Increment(ref arrived) <= 2)
            {
                if (arrived == 2) bothReady.TrySetResult();
                await bothReady.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
        };

        var deleteA = instanceA.MarkPendingDeletionAsync(roomId, "std-0", RoomPhoto.MinStandardPhotosForPublish);
        var deleteB = instanceB.MarkPendingDeletionAsync(roomId, "std-1", RoomPhoto.MinStandardPhotosForPublish);

        var outcomes = await Task.WhenAll(
            deleteA.ContinueWith<object?>(t => t.IsFaulted ? t.Exception!.InnerException : t.Result),
            deleteB.ContinueWith<object?>(t => t.IsFaulted ? t.Exception!.InnerException : t.Result));

        var remaining = await instanceA.GetByRoomIdAsync(roomId);
        Assert.Multiple(() =>
        {
            Assert.That(outcomes.OfType<RoomPhoto>().Count(), Is.EqualTo(1));
            Assert.That(outcomes.OfType<InvalidRoomPhotoException>().Count(), Is.EqualTo(1));
            Assert.That(remaining.Count(p => !p.Is360), Is.EqualTo(3));
            Assert.That(remaining.Count(p => p.IsCover && !p.Is360), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task CosmosRoomPhotoRepository_Concurrent360UploadsFromTwoExisting_NeverExceedsThree360Photos()
    {
        var instanceA = new CosmosRoomPhotoRepository(_dbContext);
        var instanceB = new CosmosRoomPhotoRepository(_dbContext);
        const string roomId = "room-conc-360";

        await instanceA.AddWithinQuotaAsync(roomId, new RoomPhotoUploadPolicy(), true,
            (order, isCover) => CreatePhoto("std-0", roomId, order, isCover, is360: false));
        for (var i = 0; i < 2; i++)
        {
            await instanceA.AddWithinQuotaAsync(roomId, new RoomPhotoUploadPolicy(), false,
                (order, isCover) => CreatePhoto($"pano-{i}", roomId, order, isCover, is360: true));
        }

        var bothReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrived = 0;
        _photoContainer.OnBeforeBatchAsync = async _ =>
        {
            if (Interlocked.Increment(ref arrived) <= 2)
            {
                if (arrived == 2) bothReady.TrySetResult();
                await bothReady.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
        };

        var uploadA = instanceA.AddWithinQuotaAsync(roomId, new RoomPhotoUploadPolicy(), false,
            (order, isCover) => CreatePhoto("pano-race-a", roomId, order, isCover, is360: true));
        var uploadB = instanceB.AddWithinQuotaAsync(roomId, new RoomPhotoUploadPolicy(), false,
            (order, isCover) => CreatePhoto("pano-race-b", roomId, order, isCover, is360: true));

        var outcomes = await Task.WhenAll(
            uploadA.ContinueWith<object>(t => t.IsFaulted ? t.Exception!.InnerException! : t.Result),
            uploadB.ContinueWith<object>(t => t.IsFaulted ? t.Exception!.InnerException! : t.Result));

        var photos = await instanceA.GetByRoomIdAsync(roomId);
        Assert.Multiple(() =>
        {
            Assert.That(outcomes.OfType<RoomPhoto>().Count(), Is.EqualTo(1));
            Assert.That(outcomes.OfType<RoomPhotoQuotaExceededException>().Count(), Is.EqualTo(1));
            Assert.That(photos.Count(p => p.Is360), Is.EqualTo(RoomPhoto.Max360PhotosPerRoom));
            Assert.That(photos.Single(p => p.IsCover).Is360, Is.False);
        });
    }

    [Test]
    public async Task CosmosRoomPhotoRepository_ConcurrentPublishAndDeleteAtThreeStandard_SerializesWithoutInvariantBreach()
    {
        var publishInstance = new CosmosRoomPhotoRepository(_dbContext);
        var deleteInstance = new CosmosRoomPhotoRepository(_dbContext);
        const string roomId = "room-publish-vs-delete";

        for (var i = 0; i < 3; i++)
        {
            await publishInstance.AddWithinQuotaAsync(roomId, new RoomPhotoUploadPolicy(), i == 0,
                (order, isCover) => CreatePhoto($"std-{i}", roomId, order, isCover, is360: false));
        }

        var bothReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrived = 0;
        _photoContainer.OnBeforeBatchAsync = async _ =>
        {
            if (Interlocked.Increment(ref arrived) <= 2)
            {
                if (arrived == 2) bothReady.TrySetResult();
                await bothReady.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
        };

        var publishTask = publishInstance.ApplyPublicationGuardAsync(roomId, RoomPhoto.MinStandardPhotosForPublish);
        var deleteTask = deleteInstance.MarkPendingDeletionAsync(roomId, "std-2", minStandardPhotosRequired: 0);

        var outcomes = await Task.WhenAll(
            publishTask.ContinueWith<object?>(t => t.IsFaulted ? t.Exception!.InnerException : t.Result),
            deleteTask.ContinueWith<object?>(t => t.IsFaulted ? t.Exception!.InnerException : t.Result));

        var snapshot = await publishInstance.GetGallerySnapshotAsync(roomId);
        var publishSucceeded = outcomes[0] is GallerySnapshot;
        var deleteSucceeded = outcomes[1] is RoomPhoto;

        Assert.Multiple(() =>
        {
            Assert.That(publishSucceeded ^ deleteSucceeded, Is.True,
                "Exactly one of Publish or Delete must succeed; the loser must fail with InvalidRoomPhotoException.");
            if (publishSucceeded)
            {
                Assert.That(outcomes[1], Is.InstanceOf<InvalidRoomPhotoException>());
                Assert.That(snapshot.MinStandardPhotosRequired, Is.EqualTo(3));
                Assert.That(snapshot.Photos.Count(p => !p.Is360), Is.EqualTo(3));
            }
            else
            {
                Assert.That(outcomes[0], Is.InstanceOf<InvalidRoomPhotoException>());
                Assert.That(snapshot.MinStandardPhotosRequired, Is.Zero);
                Assert.That(snapshot.Photos.Count(p => !p.Is360), Is.EqualTo(2));
            }
        });
    }

    [Test]
    public async Task CosmosRoomPhotoRepository_ConcurrentDuplicateClientUploadId_CommitsOnlyOnceIdempotently()
    {
        var instanceA = new CosmosRoomPhotoRepository(_dbContext);
        var instanceB = new CosmosRoomPhotoRepository(_dbContext);
        const string roomId = "room-idempotent-upload";
        const string uploadKey = "client-retry-key-001";

        var bothReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrived = 0;
        _photoContainer.OnBeforeBatchAsync = async _ =>
        {
            if (Interlocked.Increment(ref arrived) <= 2)
            {
                if (arrived == 2) bothReady.TrySetResult();
                await bothReady.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
        };

        var policy = new RoomPhotoUploadPolicy(ClientUploadId: uploadKey);
        var taskA = instanceA.AddWithinQuotaAsync(roomId, policy, false,
            (order, isCover) => CreatePhoto("photo-a", roomId, order, isCover, is360: false));
        var taskB = instanceB.AddWithinQuotaAsync(roomId, policy, false,
            (order, isCover) => CreatePhoto("photo-b", roomId, order, isCover, is360: false));

        var results = await Task.WhenAll(taskA, taskB);
        var stored = await instanceA.GetByRoomIdAsync(roomId);

        Assert.Multiple(() =>
        {
            Assert.That(stored, Has.Count.EqualTo(1));
            Assert.That(results[0].Id, Is.EqualTo(results[1].Id));
            Assert.That(stored[0].Id, Is.EqualTo(results[0].Id));
        });
    }

    [Test]
    public async Task CosmosRoomPhotoRepository_MixedLegacySeedAndNewUploads_EnforcesCombinedQuotaOf12AndStandardCover()
    {
        var repo = new CosmosRoomPhotoRepository(_dbContext);
        const string roomId = "room-legacy-quota";
        var ownerId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        var legacyPhotos = Enumerable.Range(0, 10)
            .Select(i => RoomPhoto.CreateLegacy(
                roomId: roomId,
                url: $"https://legacy.blob.core.windows.net/listing-images/legacy-{i}.jpg",
                isAzureManaged: i < 5,
                isCover: i == 0,
                displayOrder: i,
                uploadedByUserId: ownerId,
                uploadedAtUtc: now))
            .ToList();

        // Add 2 new R2 photos -> 10 legacy + 2 new = 12 (max)
        await repo.AddWithinQuotaAsync(roomId, new RoomPhotoUploadPolicy(LegacySeedPhotos: legacyPhotos), false,
            (order, isCover) => CreatePhoto("new-std", roomId, order, isCover, is360: false));
        await repo.AddWithinQuotaAsync(roomId, new RoomPhotoUploadPolicy(LegacySeedPhotos: legacyPhotos), false,
            (order, isCover) => CreatePhoto("new-pano", roomId, order, isCover, is360: true));

        // 13th photo must fail quota
        Assert.ThrowsAsync<RoomPhotoQuotaExceededException>(() =>
            repo.AddWithinQuotaAsync(roomId, new RoomPhotoUploadPolicy(LegacySeedPhotos: legacyPhotos), false,
                (order, isCover) => CreatePhoto("overflow", roomId, order, isCover, is360: false)));

        // Selecting 360° photo as cover must fail
        Assert.ThrowsAsync<InvalidRoomPhotoException>(() =>
            repo.ReorderAsync(roomId, [], coverPhotoId: "new-pano"));

        // Selecting a legacy photo as cover succeeds
        var legacyTargetId = legacyPhotos[3].Id;
        var reordered = await repo.ReorderAsync(roomId, [], coverPhotoId: legacyTargetId);

        Assert.Multiple(() =>
        {
            Assert.That(reordered, Has.Count.EqualTo(12));
            Assert.That(reordered.Single(p => p.IsCover).Id, Is.EqualTo(legacyTargetId));
            Assert.That(reordered.Count(p => p.IsLegacyAzurePhoto), Is.EqualTo(5));
            Assert.That(reordered.Count(p => p.IsLegacyExternalPhoto), Is.EqualTo(5));
        });
    }

    [Test]
    public async Task CosmosRoomPhotoRepository_DeleteStandardCoverWhenOnly360First_PromotesStandardPhotoNever360()
    {
        var repo = new CosmosRoomPhotoRepository(_dbContext);
        const string roomId = "room-cover-promotion";

        // Upload 360° FIRST -> must NOT become cover
        var pano = await repo.AddWithinQuotaAsync(roomId, new RoomPhotoUploadPolicy(), false,
            (order, isCover) => CreatePhoto("pano-0", roomId, order, isCover, is360: true));
        Assert.That(pano.IsCover, Is.False);

        // Upload first Standard -> automatically becomes cover
        var std1 = await repo.AddWithinQuotaAsync(roomId, new RoomPhotoUploadPolicy(), false,
            (order, isCover) => CreatePhoto("std-1", roomId, order, isCover, is360: false));
        var std2 = await repo.AddWithinQuotaAsync(roomId, new RoomPhotoUploadPolicy(), false,
            (order, isCover) => CreatePhoto("std-2", roomId, order, isCover, is360: false));

        Assert.That(std1.IsCover, Is.True);

        // Delete std-1 (cover) -> std-2 must be promoted, NEVER pano-0 even though pano-0 has displayOrder 0
        await repo.MarkPendingDeletionAsync(roomId, std1.Id, minStandardPhotosRequired: 0);
        var remaining = await repo.GetByRoomIdAsync(roomId);

        Assert.Multiple(() =>
        {
            Assert.That(remaining, Has.Count.EqualTo(2));
            Assert.That(remaining.Single(p => p.Id == pano.Id).IsCover, Is.False);
            Assert.That(remaining.Single(p => p.Id == std2.Id).IsCover, Is.True);
        });
    }

    [Test]
    public async Task CosmosVisibilityQueries_IncludeIsPublishedAndExcludeRejectedAndUnpublished()
    {
        QueryDefinition? roomSearchQuery = null;
        var roomsContainer = new Mock<Container>();
        roomsContainer.Setup(c => c.GetItemQueryIterator<int>(It.IsAny<QueryDefinition>(), null, It.IsAny<QueryRequestOptions>()))
            .Callback<QueryDefinition, string?, QueryRequestOptions?>((q, _, _) => roomSearchQuery = q)
            .Returns(CreateFeed([0]));

        var roomRepo = new CosmosRoomRepository(roomsContainer.Object);
        await roomRepo.SearchAsync(new SearchRoomsQuery { CampusId = "campus-ictu" });

        QueryDefinition? exploreQuery = null;
        QueryDefinition? spatialQuery = null;
        var listingsContainer = new Mock<Container>();
        listingsContainer.Setup(c => c.GetItemQueryIterator<int>(It.IsAny<QueryDefinition>(), null, It.IsAny<QueryRequestOptions>()))
            .Callback<QueryDefinition, string?, QueryRequestOptions?>((q, _, _) =>
            {
                if (q.QueryText.Contains("ST_WITHIN", StringComparison.Ordinal)) spatialQuery = q;
                else exploreQuery = q;
            })
            .Returns(() => CreateFeed([0]));
        listingsContainer.Setup(c => c.GetItemQueryIterator<RoomListingDocument>(It.IsAny<QueryDefinition>(), null, It.IsAny<QueryRequestOptions>()))
            .Returns(() => CreateFeed(Array.Empty<RoomListingDocument>()));

        var listingRepo = new CosmosRoomListingRepository(
            listingsContainer.Object,
            new Mock<Container>().Object,
            new Mock<Container>().Object);

        await listingRepo.GetAvailableVerifiedRoomsByCampusAsync("campus-ictu", new GeoLocation(21.585, 105.807), 1, 10, "distance", false);
        var polygon = new GeoPolygon([
            new GeoLocation(21.58, 105.80),
            new GeoLocation(21.58, 105.82),
            new GeoLocation(21.60, 105.82),
            new GeoLocation(21.60, 105.80)
        ]);
        await listingRepo.SearchByPolygonAsync(polygon, new RoomSearchFilter(), 1, 10);

        Assert.Multiple(() =>
        {
            Assert.That(roomSearchQuery!.QueryText, Does.Contain("c.isVerified = true OR c.isPublished = true"));
            Assert.That(roomSearchQuery.QueryText, Does.Contain("c.moderationStatus != 2"));
            Assert.That(roomSearchQuery.QueryText, Does.Contain("c.moderationStatus != 3"));

            Assert.That(exploreQuery!.QueryText, Does.Contain("c.verificationStatus != @rejectedStatus"));
            Assert.That(exploreQuery.QueryText, Does.Contain("c.verificationStatus = @verificationStatus OR c.isPublished = true"));

            Assert.That(spatialQuery!.QueryText, Does.Contain("c.verificationStatus != @rejectedStatus"));
            Assert.That(spatialQuery.QueryText, Does.Contain("c.verificationStatus = @verificationStatus OR c.isPublished = true"));
        });
    }

    [Test]
    public async Task ReconcilePendingPublicationsAsync_PublishesUnverifiedDirectlyPublishedRoomAndNeverResurrectsRejectedOrUnpublished()
    {
        var publishSyncId = Guid.NewGuid();
        var staleRejectedSyncId = Guid.NewGuid();
        var staleUnpublishedSyncId = Guid.NewGuid();

        var publishedUnverifiedDoc = new RoomDocument
        {
            Id = "room-direct-pub",
            CampusId = "campus-ictu",
            Title = "Directly Published Room",
            Description = "No admin approval needed",
            Price = 2_500_000m,
            Area = 24,
            Address = "Z115",
            Latitude = 21.585,
            Longitude = 105.807,
            Status = (int)DetailRoomStatus.Available,
            IsPublished = true,
            IsVerified = false,
            ModerationStatus = (int)ModerationStatus.Pending,
            PendingPublicationSyncId = publishSyncId,
            ETag = "etag-1"
        };

        var rejectedDoc = new RoomDocument
        {
            Id = "room-rejected-stale",
            CampusId = "campus-ictu",
            Title = "Rejected Room",
            Price = 2_000_000m,
            Area = 20,
            Address = "Z115",
            Latitude = 21.585,
            Longitude = 105.807,
            Status = (int)DetailRoomStatus.Available,
            IsPublished = true,
            IsVerified = false,
            ModerationStatus = (int)ModerationStatus.Rejected,
            PendingPublicationSyncId = staleRejectedSyncId
        };

        var unpublishedDoc = new RoomDocument
        {
            Id = "room-unpublished-stale",
            CampusId = "campus-ictu",
            Title = "Unpublished Room",
            Price = 2_000_000m,
            Area = 20,
            Address = "Z115",
            Latitude = 21.585,
            Longitude = 105.807,
            Status = (int)DetailRoomStatus.Pending,
            IsPublished = false,
            IsVerified = false,
            ModerationStatus = (int)ModerationStatus.Unpublished,
            PendingPublicationSyncId = staleUnpublishedSyncId
        };

        var rooms = new Mock<Container>();
        rooms.Setup(c => c.GetItemQueryIterator<RoomDocument>(
                It.Is<QueryDefinition>(q => q.QueryText.Contains("IS_STRING(c.pendingPublicationSyncId)") && q.QueryText.Contains("c.isPublished = true")),
                null, It.IsAny<QueryRequestOptions>()))
            .Returns(CreateFeed([publishedUnverifiedDoc]));
        SetupRead(rooms, publishedUnverifiedDoc);
        SetupRead(rooms, rejectedDoc);
        SetupRead(rooms, unpublishedDoc);
        rooms.Setup(c => c.PatchItemAsync<RoomDocument>(
                publishedUnverifiedDoc.Id, new PartitionKey(publishedUnverifiedDoc.Id),
                It.IsAny<IReadOnlyList<PatchOperation>>(), It.IsAny<PatchItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Mock<ItemResponse<RoomDocument>>().Object);

        RoomListingDocument? createdListing = null;
        var listings = new Mock<Container>();
        listings.Setup(c => c.ReadItemAsync<RoomListingDocument>(
                publishedUnverifiedDoc.Id, new PartitionKey("campus-ictu"), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CosmosException("Not found", HttpStatusCode.NotFound, 0, "act", 0));
        listings.Setup(c => c.CreateItemAsync(
                It.IsAny<RoomListingDocument>(), new PartitionKey("campus-ictu"), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Callback<RoomListingDocument, PartitionKey?, ItemRequestOptions?, CancellationToken>((doc, _, _, _) => createdListing = doc)
            .ReturnsAsync(new Mock<ItemResponse<RoomListingDocument>>().Object);

        var outbox = new Mock<Container>();
        outbox.Setup(c => c.ReadItemAsync<RoomProjectionSyncDocument>(
                publishedUnverifiedDoc.Id, new PartitionKey(publishedUnverifiedDoc.Id), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CosmosException("Not found", HttpStatusCode.NotFound, 0, "act", 0));
        var intentResp = new Mock<ItemResponse<RoomProjectionSyncDocument>>();
        intentResp.SetupGet(r => r.ETag).Returns("etag-intent");
        outbox.Setup(c => c.CreateItemAsync(
                It.IsAny<RoomProjectionSyncDocument>(), new PartitionKey(publishedUnverifiedDoc.Id), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(intentResp.Object);
        outbox.Setup(c => c.ReplaceItemAsync(
                It.IsAny<RoomProjectionSyncDocument>(), publishedUnverifiedDoc.Id, new PartitionKey(publishedUnverifiedDoc.Id), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(intentResp.Object);

        var cacheInvalidator = new Mock<IRoomListingCacheInvalidator>();
        var repo = new CosmosRoomListingRepository(listings.Object, rooms.Object, outbox.Object);

        await repo.ReconcilePendingPublicationsAsync(cacheInvalidator.Object);

        // Stale publish attempts on Rejected or Unpublished rooms must abort without writing to listings
        var rejectedCampuses = await repo.PublishAsync(rejectedDoc.ToDomain(), staleRejectedSyncId);
        var unpublishedCampuses = await repo.PublishAsync(unpublishedDoc.ToDomain(), staleUnpublishedSyncId);

        Assert.Multiple(() =>
        {
            Assert.That(createdListing, Is.Not.Null);
            Assert.That(createdListing!.Id, Is.EqualTo("room-direct-pub"));
            Assert.That(createdListing.IsPublished, Is.True);
            Assert.That(createdListing.Status, Is.EqualTo((int)ListingRoomStatus.Available));
            Assert.That(createdListing.VerificationStatus, Is.EqualTo((int)VerificationStatus.Pending));
            Assert.That(rejectedCampuses, Is.Empty);
            Assert.That(unpublishedCampuses, Is.Empty);
        });

        cacheInvalidator.Verify(c => c.InvalidateCampusAsync("campus-ictu", It.IsAny<CancellationToken>()), Times.Once);
    }

    private static void SetupRead(Mock<Container> container, RoomDocument doc)
    {
        var resp = new Mock<ItemResponse<RoomDocument>>();
        resp.SetupGet(r => r.Resource).Returns(doc);
        container.Setup(c => c.ReadItemAsync<RoomDocument>(
                doc.Id, new PartitionKey(doc.Id), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(resp.Object);
    }

    private static FeedIterator<T> CreateFeed<T>(T[] items)
    {
        var response = new Mock<FeedResponse<T>>();
        response.Setup(r => r.GetEnumerator()).Returns(() => ((IEnumerable<T>)items).GetEnumerator());
        var iterator = new Mock<FeedIterator<T>>();
        iterator.SetupSequence(i => i.HasMoreResults).Returns(true).Returns(false);
        iterator.Setup(i => i.ReadNextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(response.Object);
        return iterator.Object;
    }

    private static RoomPhoto CreatePhoto(string id, string roomId, int displayOrder, bool isCover, bool is360) =>
        RoomPhoto.Create(
            id: id,
            roomId: roomId,
            url: $"https://cdn.test/rooms/{roomId}/{id}.jpg",
            thumbnailUrl: $"https://cdn.test/rooms/{roomId}/{id}_thumb.jpg",
            objectKey: $"rooms/{roomId}/{id}.jpg",
            thumbnailObjectKey: $"rooms/{roomId}/{id}_thumb.jpg",
            contentType: "image/jpeg",
            sizeBytes: 2048,
            width: is360 ? 4096 : 1920,
            height: is360 ? 2048 : 1080,
            is360: is360,
            isCover: isCover,
            displayOrder: displayOrder,
            caption: null,
            uploadedByUserId: Guid.NewGuid(),
            uploadedAtUtc: DateTimeOffset.UtcNow);
}
