using System.Net;
using Microsoft.Azure.Cosmos;
using Moq;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.RoomListings;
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

    [Test]
    public async Task CosmosRoomPhotoRepository_LegacyUs03PanoramaAndStateWithLegacyImageUrls_MergesOncePreservingUs03IdsAndDeduplicatingUrls()
    {
        var repo = new CosmosRoomPhotoRepository(_dbContext);
        const string roomId = "room-legacy-us03-mixed";
        var ownerId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        // Simulate a pre-T08.7 US03 room that ALREADY has a gallery-state doc (LegacyUrlsMerged = false)
        // plus 1 panorama and 1 US03 standard photo sharing a URL with Room.ImageUrls.
        var duplicateUrl = "https://legacy.blob.core.windows.net/listing-images/shared.jpg";
        await _dbContext.RoomPhotos.CreateItemAsync(new RoomPhotoDocument
        {
            Id = $"gallery-state-{roomId}",
            RoomId = roomId,
            DocumentType = RoomPhotoDocument.GalleryStateDocumentType,
            PhotoCount = 2,
            NextDisplayOrder = 2,
            CoverPhotoId = "us03-pano-1",
            StateVersion = 0,
            MinStandardPhotosRequired = 0,
            LegacyUrlsMerged = false
        }, roomId);

        await _dbContext.RoomPhotos.CreateItemAsync(RoomPhotoDocument.FromDomain(
            RoomPhoto.Create(
                "us03-pano-1", roomId, "https://r2.test/rooms/us03-pano-1.jpg", "https://r2.test/rooms/us03-pano-1_thumb.jpg",
                "rooms/us03-pano-1.jpg", "rooms/us03-pano-1_thumb.jpg", "image/jpeg", 2048, 4096, 2048,
                is360: true, isCover: true, displayOrder: 0, caption: null, uploadedByUserId: ownerId, uploadedAtUtc: now)), roomId);

        await _dbContext.RoomPhotos.CreateItemAsync(RoomPhotoDocument.FromDomain(
            RoomPhoto.Create(
                "us03-std-dup", roomId, duplicateUrl, duplicateUrl,
                "rooms/us03-std-dup.jpg", "rooms/us03-std-dup_thumb.jpg", "image/jpeg", 2048, 1920, 1080,
                is360: false, isCover: false, displayOrder: 1, caption: null, uploadedByUserId: ownerId, uploadedAtUtc: now)), roomId);

        // Room.ImageUrls contains 3 standard URLs: 1 overlapping duplicateUrl + 2 missing legacy standard URLs.
        var room = new Room
        {
            Id = roomId,
            LandlordId = ownerId,
            ImageUrls =
            [
                duplicateUrl,
                "https://legacy.blob.core.windows.net/listing-images/legacy-a.jpg",
                "https://legacy.blob.core.windows.net/listing-images/legacy-b.jpg"
            ],
            ThumbnailUrl = "https://legacy.blob.core.windows.net/listing-images/legacy-a.jpg",
            CreatedAt = now.UtcDateTime
        };

        var syncService = new ListingGallerySyncService(
            new Mock<IRoomRepository>().Object,
            repo,
            new Mock<IRoomListingVisibilityWriter>().Object,
            new Mock<IRoomListingCacheInvalidator>().Object);

        // 1. Read path merges missing legacy URLs without duplicating duplicateUrl or replacing US03 IDs.
        var effectiveBeforePublish = await syncService.ResolveEffectiveGalleryAsync(room);
        Assert.Multiple(() =>
        {
            Assert.That(effectiveBeforePublish, Has.Count.EqualTo(4));
            Assert.That(effectiveBeforePublish.Count(p => !p.Is360), Is.EqualTo(3));
            Assert.That(effectiveBeforePublish.Count(p => p.Is360), Is.EqualTo(1));
            Assert.That(effectiveBeforePublish.Select(p => p.Id), Does.Contain("us03-pano-1"));
            Assert.That(effectiveBeforePublish.Select(p => p.Id), Does.Contain("us03-std-dup"));
            Assert.That(effectiveBeforePublish.Count(p => p.Url == duplicateUrl), Is.EqualTo(1));
            Assert.That(effectiveBeforePublish.Single(p => p.IsCover).Is360, Is.False);
        });

        // 2. Publish guard atomically merges the 2 missing legacy photos once, enforces 3 standard photos, and marks LegacyUrlsMerged = true.
        var legacySeed = syncService.BuildLegacySeedPhotos(room);
        var publishedSnapshot = await repo.ApplyPublicationGuardAsync(
            roomId,
            RoomPhoto.MinStandardPhotosForPublish,
            legacySeedPhotos: legacySeed);

        Assert.Multiple(() =>
        {
            Assert.That(publishedSnapshot.LegacyUrlsMerged, Is.True);
            Assert.That(publishedSnapshot.Photos, Has.Count.EqualTo(4));
            Assert.That(publishedSnapshot.Photos.Count(p => !p.Is360), Is.EqualTo(3));
            Assert.That(publishedSnapshot.Photos.Select(p => p.Id), Does.Contain("us03-pano-1"));
            Assert.That(publishedSnapshot.Photos.Select(p => p.Id), Does.Contain("us03-std-dup"));
            Assert.That(publishedSnapshot.Photos.Single(p => p.IsCover).Is360, Is.False);
            Assert.That(publishedSnapshot.Photos.Single(p => p.Id == "us03-pano-1").IsCover, Is.False);
        });

        // 3. Adding a 4th standard photo then deleting a merged legacy photo must NOT re-seed it (merged strictly once).
        await repo.AddWithinQuotaAsync(roomId, new RoomPhotoUploadPolicy(LegacySeedPhotos: legacySeed), false,
            (order, isCover) => CreatePhoto("new-std-4", roomId, order, isCover, is360: false));
        var legacyAId = RoomPhoto.CreateDeterministicLegacyId("https://legacy.blob.core.windows.net/listing-images/legacy-a.jpg");
        await repo.MarkPendingDeletionAsync(roomId, legacyAId, RoomPhoto.MinStandardPhotosForPublish, legacySeed);
        await repo.DeleteAsync(roomId, legacyAId);

        var afterDelete = await syncService.ResolveEffectiveGalleryAsync(room);
        Assert.Multiple(() =>
        {
            Assert.That(afterDelete, Has.Count.EqualTo(4));
            Assert.That(afterDelete.Select(p => p.Id), Does.Not.Contain(legacyAId));
        });
    }

    [Test]
    public async Task CosmosRoomPhotoRepository_ReplaceGallerySnapshot_WithStaleExpectedStateVersion_Throws409AndPreservesConcurrentUpload()
    {
        var repo = new CosmosRoomPhotoRepository(_dbContext);
        const string roomId = "room-stale-replace";

        var initial = await repo.AddWithinQuotaAsync(roomId, new RoomPhotoUploadPolicy(), true,
            (order, isCover) => CreatePhoto("std-0", roomId, order, isCover, is360: false));
        var snapshotBeforeConcurrentUpload = await repo.GetGallerySnapshotAsync(roomId);

        // Concurrent Gallery API upload commits a second photo, advancing StateVersion.
        var concurrentUpload = await repo.AddWithinQuotaAsync(roomId, new RoomPhotoUploadPolicy(), false,
            (order, isCover) => CreatePhoto("concurrent-std-1", roomId, order, isCover, is360: false));

        // Stale ReplaceGallerySnapshotAsync built from snapshotBeforeConcurrentUpload must fail with 409 Conflict.
        Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            repo.ReplaceGallerySnapshotAsync(
                roomId,
                [initial],
                minStandardPhotosRequired: 0,
                expectedStateVersion: snapshotBeforeConcurrentUpload.StateVersion));

        var remaining = await repo.GetByRoomIdAsync(roomId);
        Assert.Multiple(() =>
        {
            Assert.That(remaining, Has.Count.EqualTo(2));
            Assert.That(remaining.Select(p => p.Id), Does.Contain(concurrentUpload.Id));
        });
    }

    [Test]
    public async Task CosmosRoomPhotoRepository_ReserveGalleryReplace_BlocksInterleavedUploadAndReleasePreservesPhotoAndClientUploadId()
    {
        var repo = new CosmosRoomPhotoRepository(_dbContext);
        const string roomId = "room-reserve-guard";
        const string originalClientUploadId = "upload-key-photo-x";

        var photoX = await repo.AddWithinQuotaAsync(
            roomId,
            new RoomPhotoUploadPolicy(ClientUploadId: originalClientUploadId),
            requestCover: true,
            (order, isCover) => CreatePhoto("photo-x", roomId, order, isCover, is360: false));
        var snapshotBeforePut = await repo.GetGallerySnapshotAsync(roomId);
        var syncId = Guid.NewGuid();

        // Phase 1: PUT reserves gallery replace without touching photo-x document.
        await repo.ReserveGalleryReplaceAsync(roomId, snapshotBeforePut.StateVersion, syncId);

        // Interleaved Upload B MUST be blocked with 409 ConcurrencyConflictException.
        Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            repo.AddWithinQuotaAsync(
                roomId,
                new RoomPhotoUploadPolicy(),
                requestCover: false,
                (order, isCover) => CreatePhoto("upload-b", roomId, order, isCover, is360: false)));

        // Reads still see the original committed gallery untouched.
        var duringReservation = await repo.GetByRoomIdAsync(roomId);
        Assert.That(duringReservation.Select(p => p.Id), Is.EqualTo(new[] { photoX.Id }));

        // Phase 2 fails (e.g. Room ETag 409) -> PUT releases reservation.
        await repo.ReleaseGalleryReplaceReservationAsync(roomId, syncId);

        // photo-x AND its original ClientUploadId are 100% preserved for idempotent retry,
        // and subsequent uploads succeed again.
        var foundByOriginalKey = await repo.FindByClientUploadIdAsync(roomId, originalClientUploadId);
        var retryWithSameKey = await repo.AddWithinQuotaAsync(
            roomId,
            new RoomPhotoUploadPolicy(ClientUploadId: originalClientUploadId),
            requestCover: false,
            (order, isCover) => CreatePhoto("duplicate-x", roomId, order, isCover, is360: false));
        var afterRelease = await repo.GetByRoomIdAsync(roomId);

        Assert.Multiple(() =>
        {
            Assert.That(foundByOriginalKey, Is.Not.Null);
            Assert.That(foundByOriginalKey!.Id, Is.EqualTo(photoX.Id));
            Assert.That(retryWithSameKey.Id, Is.EqualTo(photoX.Id));
            Assert.That(afterRelease, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task CosmosRoomPhotoRepository_ExpiredReservationSupersededByUpload_DoesNotMarkPutSnapshotAppliedAndReconcilesRoomOn409()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero));
        var photoRepo = new CosmosRoomPhotoRepository(_dbContext, clock);
        var roomRepo = new RoomToRentRadar.Adapters.Outbound.Persistence.InMemory.InMemoryRoomRepository();
        var syncService = new ListingGallerySyncService(
            roomRepo,
            photoRepo,
            new Mock<IRoomListingVisibilityWriter>().Object,
            new Mock<IRoomListingCacheInvalidator>().Object);

        const string roomId = "room-expired-reservation";
        var ownerId = Guid.NewGuid();
        var std0 = await photoRepo.AddWithinQuotaAsync(
            roomId,
            new RoomPhotoUploadPolicy(),
            requestCover: true,
            (order, isCover) => CreatePhoto("std-0", roomId, order, isCover, is360: false));
        var snapshotBeforePut = await photoRepo.GetGallerySnapshotAsync(roomId);

        // PUT A acquires a gallery replace reservation at t = 0.
        var putSyncId = Guid.NewGuid();
        await photoRepo.ReserveGalleryReplaceAsync(roomId, snapshotBeforePut.StateVersion, putSyncId);

        // Advance wall clock past the 30-second reservation TTL so another upload can proceed.
        clock.Advance(TimeSpan.FromSeconds(31));

        // Concurrent Upload B runs past the expired reservation and advances StateVersion.
        var uploadB = await photoRepo.AddWithinQuotaAsync(
            roomId,
            new RoomPhotoUploadPolicy(),
            requestCover: false,
            (order, isCover) => CreatePhoto("upload-b", roomId, order, isCover, is360: false));

        // PUT A now commits its stale snapshot into Room with PendingGallerySync.
        var putAPhoto = CreatePhoto("put-a-new", roomId, 1, isCover: false, is360: false);
        var room = new Room
        {
            Id = roomId,
            CampusId = "campus-ictu",
            LandlordId = ownerId,
            Title = "Room With Expired Reservation",
            Description = "Testing stale snapshot reconciliation",
            Address = "10 Z115 Street",
            Price = 2_500_000m,
            Area = 25,
            RoomType = "MiniApartment",
            CoverImageId = std0.Id,
            ThumbnailUrl = std0.ThumbnailUrl,
            ImageUrls = [std0.Url, putAPhoto.Url],
            GalleryStateVersion = snapshotBeforePut.StateVersion,
            LastUpdateIdempotencyKey = "put-a-key",
            LastWriteOperationId = putSyncId,
            PendingGallerySync = PendingGallerySyncState.FromPhotos(
                putSyncId,
                expectedStateVersion: snapshotBeforePut.StateVersion,
                minStandardPhotosRequired: 0,
                [std0, putAPhoto])
        };
        await roomRepo.CreateAsync(room);

        // CompletePendingGallerySyncAsync MUST NOT treat putSyncId as applied (LastAppliedReplaceSyncId != putSyncId):
        // it must reconcile Room back to authoritative RoomPhotos ([std-0, upload-b]) and throw 409 Conflict.
        Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            syncService.CompletePendingGallerySyncAsync(room));

        var reconciledRoom = await roomRepo.GetByIdAsync(roomId);
        var authoritativeSnapshot = await photoRepo.GetGallerySnapshotAsync(roomId);

        Assert.Multiple(() =>
        {
            Assert.That(authoritativeSnapshot.LastAppliedReplaceSyncId, Is.Null);
            Assert.That(authoritativeSnapshot.Photos.Select(p => p.Id), Is.EqualTo(new[] { std0.Id, uploadB.Id }));
            Assert.That(reconciledRoom, Is.Not.Null);
            Assert.That(reconciledRoom!.PendingGallerySync, Is.Null);
            Assert.That(reconciledRoom.LastUpdateIdempotencyKey, Is.Null);
            Assert.That(reconciledRoom.GalleryStateVersion, Is.EqualTo(authoritativeSnapshot.StateVersion));
            Assert.That(reconciledRoom.ImageUrls, Is.EqualTo(new[] { std0.Url, uploadB.Url }));
        });
    }

    [Test]
    public async Task CosmosRoomPhotoRepository_UnpublishClearsMinStandardGuardWhilePutHoldsReservation_AllowsDeletingBelowThreeAfterRelease()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero));
        var repo = new CosmosRoomPhotoRepository(_dbContext, clock);
        const string roomId = "room-unpublish-while-reserved";

        var p1 = await repo.AddWithinQuotaAsync(roomId, new RoomPhotoUploadPolicy(), true,
            (order, isCover) => CreatePhoto("std-1", roomId, order, isCover, is360: false));
        var p2 = await repo.AddWithinQuotaAsync(roomId, new RoomPhotoUploadPolicy(), false,
            (order, isCover) => CreatePhoto("std-2", roomId, order, isCover, is360: false));
        var p3 = await repo.AddWithinQuotaAsync(roomId, new RoomPhotoUploadPolicy(), false,
            (order, isCover) => CreatePhoto("std-3", roomId, order, isCover, is360: false));

        // Listing is published -> min standard guard is 3.
        var published = await repo.ApplyPublicationGuardAsync(roomId, RoomPhoto.MinStandardPhotosForPublish);
        Assert.That(published.MinStandardPhotosRequired, Is.EqualTo(3));

        // PUT acquires Phase-1 reservation while listing is published.
        var putSyncId = Guid.NewGuid();
        await repo.ReserveGalleryReplaceAsync(roomId, published.StateVersion, putSyncId);

        // Landlord unpublishes while PUT still holds its reservation -> ApplyPublicationGuardAsync(0) MUST succeed
        // without throwing 409, clearing MinStandardPhotosRequired to 0 while leaving reservation & StateVersion intact.
        var afterUnpublishGuard = await repo.ApplyPublicationGuardAsync(roomId, minStandardPhotosRequired: 0);
        Assert.Multiple(() =>
        {
            Assert.That(afterUnpublishGuard.MinStandardPhotosRequired, Is.EqualTo(0));
            Assert.That(afterUnpublishGuard.PendingReplaceSyncId, Is.EqualTo(putSyncId.ToString("D")));
            Assert.That(afterUnpublishGuard.StateVersion, Is.EqualTo(published.StateVersion));
        });

        // PUT fails Phase 2 (Room ETag 409) and releases its reservation.
        await repo.ReleaseGalleryReplaceReservationAsync(roomId, putSyncId);

        // Deleting 1 of the 3 standard photos on the unpublished listing MUST succeed.
        var deleted = await repo.MarkPendingDeletionAsync(roomId, p3.Id, minStandardPhotosRequired: 0);
        var remaining = await repo.GetByRoomIdAsync(roomId);
        Assert.Multiple(() =>
        {
            Assert.That(deleted, Is.Not.Null);
            Assert.That(remaining.Select(p => p.Id), Is.EqualTo(new[] { p1.Id, p2.Id }));
        });
    }

    private sealed class ManualTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtc;
        public override DateTimeOffset GetUtcNow() => _utcNow;
        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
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
