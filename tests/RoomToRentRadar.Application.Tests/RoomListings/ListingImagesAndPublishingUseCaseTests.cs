using RoomToRentRadar.Application.Common;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.Favourites;
using RoomToRentRadar.Application.UseCases.RoomGallery;
using RoomToRentRadar.Application.UseCases.RoomListings;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;
using DetailRoomStatus = RoomToRentRadar.Domain.Entities.RoomStatus;

namespace RoomToRentRadar.Application.Tests.RoomListings;

[TestFixture]
public sealed class ListingImagesAndPublishingUseCaseTests
{
    private static readonly Guid OwnerId = Guid.Parse("a1b2c3d4-1111-2222-3333-444455556666");

    private InMemoryTestRoomRepository _roomRepo = null!;
    private InMemoryTestPhotoRepository _photoRepo = null!;
    private TestListingImageStorage _listingStorage = null!;
    private TestPhotoStorage _r2Storage = null!;
    private TestCompression _compression = null!;
    private TestVisibilityWriter _visibilityWriter = null!;
    private TestCacheInvalidator _cacheInvalidator = null!;
    private ListingGallerySyncService _gallerySync = null!;
    private ExtendedListingUseCasesTests.StubAdministrativeCatalog _catalog = null!;

    [SetUp]
    public void SetUp()
    {
        _roomRepo = new InMemoryTestRoomRepository();
        _photoRepo = new InMemoryTestPhotoRepository();
        _listingStorage = new TestListingImageStorage();
        _r2Storage = new TestPhotoStorage();
        _compression = new TestCompression();
        _visibilityWriter = new TestVisibilityWriter();
        _cacheInvalidator = new TestCacheInvalidator();
        _catalog = new ExtendedListingUseCasesTests.StubAdministrativeCatalog();
        _gallerySync = new ListingGallerySyncService(
            _roomRepo,
            _photoRepo,
            _visibilityWriter,
            _cacheInvalidator,
            _listingStorage);
    }

    [Test]
    public async Task PublishListing_MissingCoordinates_Returns400AndKeepsUnpublished()
    {
        var room = CreateDraftRoom(withCoordinates: false);
        await _roomRepo.CreateAsync(room);
        SeedStandardPhotos(room.Id, 3);

        var publishUseCase = CreatePublishUseCase();

        var ex = Assert.ThrowsAsync<RequestValidationException>(() => publishUseCase.ExecuteAsync(OwnerId, room.Id));
        var stored = await _roomRepo.GetByIdAsync(room.Id);

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Errors.ContainsKey("coordinates"), Is.True);
            Assert.That(stored!.IsPublished, Is.False);
            Assert.That(stored.IsDisplayable, Is.False);
            Assert.That(_visibilityWriter.PublishedRooms, Is.Empty);
        });
    }

    [Test]
    public async Task PublishListing_TwoStandardAndOne360_RejectsBecause360DoesNotCountTowardMinimumThreeStandard()
    {
        var room = CreateDraftRoom(withCoordinates: true);
        await _roomRepo.CreateAsync(room);
        SeedStandardPhotos(room.Id, 2);
        _photoRepo.Seed(CreatePhoto("pano-1", room.Id, 2, isCover: false, is360: true));

        var publishUseCase = CreatePublishUseCase();

        Assert.ThrowsAsync<InvalidRoomPhotoException>(() => publishUseCase.ExecuteAsync(OwnerId, room.Id));
        var stored = await _roomRepo.GetByIdAsync(room.Id);
        Assert.That(stored!.IsPublished, Is.False);
    }

    [Test]
    public async Task PublishListing_WhenProjectionSyncFails_Throws503KeepsPhotosAndAllowsIdempotentRetry()
    {
        var room = CreateDraftRoom(withCoordinates: true);
        await _roomRepo.CreateAsync(room);
        SeedStandardPhotos(room.Id, 3);
        _visibilityWriter.PublishError = new IOException("RoomListings container unavailable");

        var publishUseCase = CreatePublishUseCase();

        var syncEx = Assert.ThrowsAsync<ListingPublicationSyncException>(() => publishUseCase.ExecuteAsync(OwnerId, room.Id));
        var afterFailurePhotos = await _photoRepo.GetByRoomIdAsync(room.Id);
        Assert.Multiple(() =>
        {
            Assert.That(syncEx!.ListingId, Is.EqualTo(room.Id));
            Assert.That(afterFailurePhotos, Has.Count.EqualTo(3));
            Assert.That(_r2Storage.DeletedKeys, Is.Empty);
            Assert.That(_listingStorage.DeletedUrls, Is.Empty);
        });

        // Recover projection storage and retry Publish -> succeeds idempotently without duplicate Room
        _visibilityWriter.PublishError = null;
        var result = await publishUseCase.ExecuteAsync(OwnerId, room.Id);

        Assert.Multiple(() =>
        {
            Assert.That(result.ListingId, Is.EqualTo(room.Id));
            Assert.That(result.IsPublished, Is.True);
            Assert.That(result.IsVerified, Is.False);
            Assert.That(result.IsPubliclyVisible, Is.True);
            Assert.That(_roomRepo.Count, Is.EqualTo(1));
            Assert.That(_visibilityWriter.PublishedRooms, Has.Count.EqualTo(1));
            Assert.That(_cacheInvalidator.InvalidatedCampuses, Does.Contain("campus-ictu"));
        });
    }

    [Test]
    public async Task PublishListing_WhenRemovedByAdmin_ThrowsInvalidRoomModerationTransitionAndDoesNotPublish()
    {
        var room = CreateDraftRoom(withCoordinates: true);
        room.PublishDirectly(DateTimeOffset.UtcNow.AddHours(-2));
        room.RemoveByAdmin(Guid.NewGuid(), "Tin đăng vi phạm quy định cộng đồng", DateTimeOffset.UtcNow.AddHours(-1));
        await _roomRepo.CreateAsync(room);
        SeedStandardPhotos(room.Id, 3);

        var publishUseCase = CreatePublishUseCase();

        Assert.ThrowsAsync<InvalidRoomModerationTransitionException>(
            () => publishUseCase.ExecuteAsync(OwnerId, room.Id));

        var stored = await _roomRepo.GetByIdAsync(room.Id);
        Assert.Multiple(() =>
        {
            Assert.That(stored, Is.Not.Null);
            Assert.That(stored!.ModerationStatus, Is.EqualTo(ModerationStatus.Removed));
            Assert.That(stored.IsPublished, Is.False);
            Assert.That(stored.IsDisplayable, Is.False);
            Assert.That(_visibilityWriter.PublishedRooms, Is.Empty);
            Assert.That(_cacheInvalidator.InvalidatedCampuses, Is.Empty);
        });
    }

    [Test]
    public async Task UpdateListing_VerificationResetSemantics_ClearsOnContentChangeAndPreservesOnNonContentOrCoverChange()
    {
        var room = CreateDraftRoom(withCoordinates: true);
        room.PublishDirectly(DateTimeOffset.UtcNow);
        room.Approve(Guid.NewGuid(), DateTimeOffset.UtcNow);
        room.AvailableRoomCount = 3;
        room.AvailableFrom = new DateOnly(2026, 12, 10);
        room.ImageUrls = ["https://listing-images.test/1.jpg", "https://listing-images.test/2.jpg", "https://listing-images.test/3.jpg"];
        room.ThumbnailUrl = room.ImageUrls[0];
        await _roomRepo.CreateAsync(room);

        var updateUseCase = new UpdateListingUseCase(
            _roomRepo, _listingStorage, _visibilityWriter, _cacheInvalidator, _catalog,
            _photoRepo, _compression, _r2Storage, _gallerySync);

        // 1. Update ONLY AvailableRoomCount & AvailableFrom -> IsVerified MUST remain true
        var nonContentRequest = BuildUpdateFromRoom(room) with
        {
            AvailableRoomCount = OptionalField<int?>.FromValue(1),
            AvailableFrom = OptionalField<DateOnly?>.FromValue(new DateOnly(2026, 12, 20))
        };
        var afterAvailability = await updateUseCase.ExecuteAsync(OwnerId, room.Id, nonContentRequest);
        Assert.Multiple(() =>
        {
            Assert.That(afterAvailability.IsVerified, Is.True);
            Assert.That(afterAvailability.IsPublished, Is.True);
            Assert.That(afterAvailability.IsPubliclyVisible, Is.True);
        });

        // 2. Exact no-op update -> IsVerified MUST remain true
        var afterNoOp = await updateUseCase.ExecuteAsync(OwnerId, room.Id, BuildUpdateFromRoom((await _roomRepo.GetByIdAsync(room.Id))!));
        Assert.That(afterNoOp.IsVerified, Is.True);

        // 3. Cover-only change via SelectListingCoverUseCase -> IsVerified MUST remain true
        var selectCover = new SelectListingCoverUseCase(_roomRepo, _photoRepo, _gallerySync);
        var secondLegacyId = RoomPhoto.CreateDeterministicLegacyId("https://listing-images.test/2.jpg");
        var afterCover = await selectCover.ExecuteAsync(OwnerId, room.Id, secondLegacyId);
        Assert.Multiple(() =>
        {
            Assert.That(afterCover.IsVerified, Is.True);
            Assert.That(afterCover.CoverImageId, Is.EqualTo(secondLegacyId));
            Assert.That(afterCover.CoverImageUrl, Is.EqualTo("https://listing-images.test/2.jpg"));
        });

        // 4. Price change -> IsVerified resets to false, while IsPublished & IsPubliclyVisible stay true!
        var priceChangeRequest = BuildUpdateFromRoom((await _roomRepo.GetByIdAsync(room.Id))!) with
        {
            MonthlyRentVnd = 3_200_000m
        };
        var afterPriceChange = await updateUseCase.ExecuteAsync(OwnerId, room.Id, priceChangeRequest);
        Assert.Multiple(() =>
        {
            Assert.That(afterPriceChange.IsVerified, Is.False);
            Assert.That(afterPriceChange.IsPublished, Is.True);
            Assert.That(afterPriceChange.IsPubliclyVisible, Is.True);
            Assert.That(afterPriceChange.Status, Is.EqualTo(DetailRoomStatus.Available.ToString()));
        });
    }

    [Test]
    public async Task OwnerHiddenListing_RemainsHiddenWhenEdited()
    {
        var room = CreateDraftRoom(withCoordinates: true);
        room.MarkAsUnpublished(DateTimeOffset.UtcNow);
        room.ImageUrls = ["https://listing-images.test/1.jpg", "https://listing-images.test/2.jpg", "https://listing-images.test/3.jpg"];
        await _roomRepo.CreateAsync(room);

        var updateUseCase = new UpdateListingUseCase(
            _roomRepo, _listingStorage, _visibilityWriter, _cacheInvalidator, _catalog,
            _photoRepo, _compression, _r2Storage, _gallerySync);

        var updated = await updateUseCase.ExecuteAsync(OwnerId, room.Id, BuildUpdateFromRoom(room) with { Title = "Edited While Hidden" });
        var persisted = await _roomRepo.GetByIdAsync(room.Id);

        Assert.Multiple(() =>
        {
            Assert.That(updated.IsPublished, Is.False);
            Assert.That(updated.IsPubliclyVisible, Is.False);
            Assert.That(persisted!.ModerationStatus, Is.EqualTo(ModerationStatus.Unpublished));
            Assert.That(persisted.Title, Is.EqualTo("Edited While Hidden"));
        });
    }

    [Test]
    public async Task AdminRejectedListing_BlocksPublishUnpublishCoverAndGalleryMutations_AndResubmissionStillBlocksDirectPublish()
    {
        var room = CreateDraftRoom(withCoordinates: true);
        room.ImageUrls = ["https://listing-images.test/1.jpg", "https://listing-images.test/2.jpg", "https://listing-images.test/3.jpg"];
        room.PublishDirectly(DateTimeOffset.UtcNow);
        room.Reject(Guid.NewGuid(), "Fraudulent listing", DateTimeOffset.UtcNow);
        await _roomRepo.CreateAsync(room);

        var publishUseCase = CreatePublishUseCase();
        var updateUseCase = new UpdateListingUseCase(
            _roomRepo, _listingStorage, _visibilityWriter, _cacheInvalidator, _catalog,
            _photoRepo, _compression, _r2Storage, _gallerySync);
        var unpublishUseCase = new UnpublishListingUseCase(_roomRepo, _visibilityWriter, _cacheInvalidator, _photoRepo);
        var coverUseCase = new SelectListingCoverUseCase(_roomRepo, _photoRepo, _gallerySync);
        var uploadUseCase = new UploadRoomPhotoUseCase(_roomRepo, _photoRepo, _compression, _r2Storage, gallerySyncService: _gallerySync);
        var reorderUseCase = new ReorderRoomPhotosUseCase(_roomRepo, _photoRepo, _gallerySync);
        var deleteUseCase = new DeleteRoomPhotoUseCase(_roomRepo, _photoRepo, _r2Storage, _listingStorage, _gallerySync);

        Assert.Multiple(() =>
        {
            Assert.ThrowsAsync<InvalidRoomModerationTransitionException>(() => publishUseCase.ExecuteAsync(OwnerId, room.Id));
            Assert.ThrowsAsync<InvalidRoomModerationTransitionException>(() => unpublishUseCase.ExecuteAsync(OwnerId, room.Id));
            Assert.ThrowsAsync<InvalidRoomModerationTransitionException>(() => coverUseCase.ExecuteAsync(OwnerId, room.Id, "any"));
            Assert.ThrowsAsync<InvalidRoomModerationTransitionException>(() => uploadUseCase.ExecuteAsync(
                new UploadRoomPhotoCommand(room.Id, OwnerId, "a.jpg", "image/jpeg", [0xFF, 0xD8, 0xFF])));
            Assert.ThrowsAsync<InvalidRoomModerationTransitionException>(() => reorderUseCase.ExecuteAsync(
                new ReorderRoomPhotosCommand(room.Id, OwnerId, [], null)));
            Assert.ThrowsAsync<InvalidRoomModerationTransitionException>(() => deleteUseCase.ExecuteAsync(room.Id, "any", OwnerId));
        });

        // Corrective resubmission via Update moves the listing into hidden Pending admin queue without allowing direct publish bypass.
        var resubmitted = await updateUseCase.ExecuteAsync(OwnerId, room.Id, BuildUpdateFromRoom(room) with { Title = "Fixed Listing" });
        var persisted = await _roomRepo.GetByIdAsync(room.Id);

        Assert.Multiple(() =>
        {
            Assert.That(resubmitted.IsPublished, Is.False);
            Assert.That(resubmitted.IsPubliclyVisible, Is.False);
            Assert.That(persisted!.ModerationStatus, Is.EqualTo(ModerationStatus.Pending));
            Assert.That(persisted.RequiresAdminApproval, Is.True);
            Assert.That(persisted.IsDisplayable, Is.False);
            Assert.ThrowsAsync<InvalidRoomModerationTransitionException>(() => publishUseCase.ExecuteAsync(OwnerId, room.Id));
        });
    }

    [Test]
    public async Task UploadPhoto_WhenAdminRejectsConcurrentlyDuringUpload_RollsBackPhotoAndThrows409()
    {
        var room = CreateDraftRoom(withCoordinates: true);
        room.PublishDirectly(DateTimeOffset.UtcNow);
        await _roomRepo.CreateAsync(room);

        // Simulate Admin Reject committing right while R2 upload is in flight
        _r2Storage.OnUploadAsync = async () =>
        {
            var latest = await _roomRepo.GetByIdAsync(room.Id);
            latest!.Reject(Guid.NewGuid(), "Rejected mid-upload", DateTimeOffset.UtcNow);
            await _roomRepo.UpdateAsync(latest);
        };

        var uploadUseCase = new UploadRoomPhotoUseCase(_roomRepo, _photoRepo, _compression, _r2Storage, gallerySyncService: _gallerySync);

        Assert.ThrowsAsync<InvalidRoomModerationTransitionException>(() => uploadUseCase.ExecuteAsync(
            new UploadRoomPhotoCommand(room.Id, OwnerId, "race.jpg", "image/jpeg", [0xFF, 0xD8, 0xFF])));

        var remaining = await _photoRepo.GetByRoomIdAsync(room.Id);
        var persistedRoom = await _roomRepo.GetByIdAsync(room.Id);
        Assert.Multiple(() =>
        {
            Assert.That(remaining, Is.Empty);
            Assert.That(_r2Storage.DeletedKeys, Has.Count.EqualTo(2));
            Assert.That(persistedRoom!.ModerationStatus, Is.EqualTo(ModerationStatus.Rejected));
            Assert.That(persistedRoom.IsDisplayable, Is.False);
        });
    }

    [Test]
    public async Task DeleteLegacyPhotos_DeletesManagedAzureBlobAndSkipsExternalUrl()
    {
        var room = CreateDraftRoom(withCoordinates: true);
        var azureUrl = "https://listing-images.test/owner/room/azure-1.jpg";
        var externalUrl = "https://third-party-cdn.example/external-2.jpg";
        room.ImageUrls = [azureUrl, externalUrl];
        room.ThumbnailUrl = azureUrl;
        await _roomRepo.CreateAsync(room);

        var deleteUseCase = new DeleteRoomPhotoUseCase(_roomRepo, _photoRepo, _r2Storage, _listingStorage, _gallerySync);
        var azureId = RoomPhoto.CreateDeterministicLegacyId(azureUrl);
        var externalId = RoomPhoto.CreateDeterministicLegacyId(externalUrl);

        await deleteUseCase.ExecuteAsync(room.Id, azureId, OwnerId);
        await deleteUseCase.ExecuteAsync(room.Id, externalId, OwnerId);

        Assert.Multiple(() =>
        {
            Assert.That(_listingStorage.DeletedUrls, Is.EqualTo(new[] { azureUrl }));
            Assert.That(_r2Storage.DeletedKeys, Is.Empty);
        });
    }

    [Test]
    public async Task Favourites_AllowsPublishedUnverifiedAndRejectsLegacyUnverifiedRejectedAndUnpublished()
    {
        var userId = Guid.NewGuid();
        var favRepo = new InMemoryTestFavouriteRepository();

        var publishedUnverified = new Room { Id = "room-pub", Status = DetailRoomStatus.Available, IsPublished = true, IsVerified = false };
        var legacyUnverified = new Room { Id = "room-legacy-unv", Status = DetailRoomStatus.Available, IsPublished = false, IsVerified = false };
        var rejected = new Room { Id = "room-rej", Status = DetailRoomStatus.Available, IsPublished = true, ModerationStatus = ModerationStatus.Rejected };
        var unpublished = new Room { Id = "room-unpub", Status = DetailRoomStatus.Pending, IsPublished = false, ModerationStatus = ModerationStatus.Unpublished };

        await _roomRepo.CreateAsync(publishedUnverified);
        await _roomRepo.CreateAsync(legacyUnverified);
        await _roomRepo.CreateAsync(rejected);
        await _roomRepo.CreateAsync(unpublished);

        var addUseCase = new AddFavouriteUseCase(favRepo, _roomRepo);
        var syncUseCase = new SyncFavouritesUseCase(favRepo, _roomRepo);

        var added = await addUseCase.ExecuteAsync(userId, publishedUnverified.Id);
        Assert.That(added.RoomId, Is.EqualTo(publishedUnverified.Id));

        Assert.Multiple(() =>
        {
            Assert.ThrowsAsync<RequestValidationException>(() => addUseCase.ExecuteAsync(userId, legacyUnverified.Id));
            Assert.ThrowsAsync<RequestValidationException>(() => addUseCase.ExecuteAsync(userId, rejected.Id));
            Assert.ThrowsAsync<RequestValidationException>(() => addUseCase.ExecuteAsync(userId, unpublished.Id));
        });

        var otherUserId = Guid.NewGuid();
        var synced = await syncUseCase.ExecuteAsync(otherUserId, [publishedUnverified.Id, legacyUnverified.Id, rejected.Id, unpublished.Id]);
        Assert.Multiple(() =>
        {
            Assert.That(synced.AddedCount, Is.EqualTo(1));
            Assert.That(synced.Favourites.Select(f => f.RoomId), Is.EqualTo(new[] { publishedUnverified.Id }));
            Assert.That(synced.SkippedRoomIds, Is.EquivalentTo(new[] { legacyUnverified.Id, rejected.Id, unpublished.Id }));
        });
    }

    [Test]
    public async Task CreateListing_ConcurrentMultipartPostsWithSameIdempotencyKey_PreservesWinningGalleryAndCleansOnlyLoserBlobs()
    {
        var createUseCase = new CreateListingUseCase(
            _roomRepo, _listingStorage, _catalog,
            photoRepository: _photoRepo,
            compressionService: _compression,
            roomPhotoStorage: _r2Storage,
            visibilityWriter: _visibilityWriter,
            cacheInvalidator: _cacheInvalidator,
            gallerySyncService: _gallerySync);

        // Hold both concurrent requests until both pass the initial GetByIdAsync existence check.
        var bothPassedRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var storeArrived = 0;
        _listingStorage.OnBeforeStoreAsync = async () =>
        {
            if (Interlocked.Increment(ref storeArrived) <= 2)
            {
                if (storeArrived == 2) bothPassedRead.TrySetResult();
                await bothPassedRead.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
        };

        ListingWriteRequest BuildCreateRequest() => WithRequiredExtendedFields(new ListingWriteRequest(
            Title: "Concurrent Idempotent Listing",
            Address: null,
            MonthlyRentVnd: 2_500_000m,
            DepositVnd: 2_500_000m,
            AreaM2: 24,
            RoomType: "MiniApartment",
            Description: "Bright room",
            Photos:
            [
                CreateUpload("p1.png"),
                CreateUpload("p2.png"),
                CreateUpload("p3.png")
            ],
            ImageUrlsToRetain: null,
            Latitude: 21.5855,
            Longitude: 105.8075,
            CampusId: "campus-ictu")
        {
            PublishImmediately = true,
            IdempotencyKey = "idem-concurrent-create-001"
        });

        var taskA = createUseCase.ExecuteAsync(OwnerId, BuildCreateRequest());
        var taskB = createUseCase.ExecuteAsync(OwnerId, BuildCreateRequest());

        var outcomes = await Task.WhenAll(
            taskA.ContinueWith<object>(t => t.IsFaulted ? t.Exception!.InnerException! : t.Result),
            taskB.ContinueWith<object>(t => t.IsFaulted ? t.Exception!.InnerException! : t.Result));

        var winner = outcomes.OfType<ListingWriteResult>().First();
        var storedRoom = await _roomRepo.GetByIdAsync(winner.ListingId);
        var storedGallery = await _photoRepo.GetByRoomIdAsync(winner.ListingId);

        Assert.Multiple(() =>
        {
            Assert.That(outcomes.OfType<ListingWriteResult>().Count(), Is.GreaterThanOrEqualTo(1));
            Assert.That(_roomRepo.Count, Is.EqualTo(1));
            Assert.That(storedRoom, Is.Not.Null);
            Assert.That(storedRoom!.ImageUrls, Has.Count.EqualTo(3));
            Assert.That(storedGallery, Has.Count.EqualTo(3));
            Assert.That(storedGallery.Count(p => p.IsCover && !p.Is360), Is.EqualTo(1));
            // None of the winning listing's URLs may have been deleted by the losing request's cleanup.
            foreach (var winningUrl in storedRoom.ImageUrls)
            {
                Assert.That(_listingStorage.DeletedUrls, Does.Not.Contain(winningUrl));
            }
            // The losing request's 3 redundant blobs must have been cleaned up.
            Assert.That(_listingStorage.DeletedUrls, Has.Count.EqualTo(3));
        });
    }

    [Test]
    public async Task CreateListing_WhenGallerySnapshotFailsAfterRoomCreate_PersistsPendingSnapshotIncludingPanoramaAndCompletesOnRetry()
    {
        var createUseCase = new CreateListingUseCase(
            _roomRepo, _listingStorage, _catalog,
            photoRepository: _photoRepo,
            compressionService: _compression,
            roomPhotoStorage: _r2Storage,
            visibilityWriter: _visibilityWriter,
            cacheInvalidator: _cacheInvalidator,
            gallerySyncService: _gallerySync);

        _photoRepo.ReplaceError = new IOException("Transient RoomPhotos outage");

        ListingWriteRequest BuildRequest() => WithRequiredExtendedFields(new ListingWriteRequest(
            Title: "Gallery Sync Failure Listing",
            Address: null,
            MonthlyRentVnd: 2_500_000m,
            DepositVnd: 2_500_000m,
            AreaM2: 24,
            RoomType: "MiniApartment",
            Description: "Bright room",
            Photos: [CreateUpload("p1.png"), CreateUpload("p2.png"), CreateUpload("p3.png")],
            ImageUrlsToRetain: null,
            Latitude: 21.5855,
            Longitude: 105.8075,
            CampusId: "campus-ictu")
        {
            PublishImmediately = true,
            PanoramaPhotos = [CreateUpload("pano1.png")],
            IdempotencyKey = "idem-create-503-retry-with-pano"
        });

        // 1. First attempt: Room commits with PendingGallerySync (3 standard + 1 panorama), RoomPhotos fails -> 503, no blobs deleted.
        var firstEx = Assert.ThrowsAsync<ListingPublicationSyncException>(() => createUseCase.ExecuteAsync(OwnerId, BuildRequest()));
        var roomAfterFirst = await _roomRepo.GetByIdAsync(firstEx!.ListingId);
        Assert.Multiple(() =>
        {
            Assert.That(roomAfterFirst, Is.Not.Null);
            Assert.That(roomAfterFirst!.ImageUrls, Has.Count.EqualTo(3));
            Assert.That(roomAfterFirst.PendingGallerySync, Is.Not.Null);
            Assert.That(roomAfterFirst.PendingGallerySync!.Photos, Has.Count.EqualTo(4));
            Assert.That(roomAfterFirst.PendingGallerySync.Photos.Count(p => p.Is360), Is.EqualTo(1));
            Assert.That(_listingStorage.DeletedUrls, Is.Empty);
            Assert.That(_r2Storage.DeletedKeys, Is.Empty);
        });

        // 2. Retry with SAME Idempotency-Key while RoomPhotos is STILL down -> MUST still return 503, never false 201!
        Assert.ThrowsAsync<ListingPublicationSyncException>(() => createUseCase.ExecuteAsync(OwnerId, BuildRequest()));

        // 3. RoomPhotos recovers -> retry with SAME Idempotency-Key completes snapshot (including panorama) and returns 201!
        _photoRepo.ReplaceError = null;
        var recovered = await createUseCase.ExecuteAsync(OwnerId, BuildRequest());
        var roomAfterRecovery = await _roomRepo.GetByIdAsync(recovered.ListingId);
        var galleryAfterRecovery = await _photoRepo.GetByRoomIdAsync(recovered.ListingId);

        Assert.Multiple(() =>
        {
            Assert.That(recovered.ListingId, Is.EqualTo(firstEx.ListingId));
            Assert.That(recovered.Images, Has.Count.EqualTo(4));
            Assert.That(recovered.Images!.Count(i => i.Is360), Is.EqualTo(1));
            Assert.That(roomAfterRecovery!.PendingGallerySync, Is.Null);
            Assert.That(galleryAfterRecovery, Has.Count.EqualTo(4));
            Assert.That(galleryAfterRecovery.Count(p => !p.Is360), Is.EqualTo(3));
            Assert.That(galleryAfterRecovery.Count(p => p.Is360), Is.EqualTo(1));
            Assert.That(_roomRepo.Count, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task UpdateListing_WhenGalleryReserveFails_DoesNotMutateRoomAndCleansOnlyNewBlobs()
    {
        var room = CreateDraftRoom(withCoordinates: true);
        room.PublishDirectly(DateTimeOffset.UtcNow);
        await _roomRepo.CreateAsync(room);
        SeedStandardPhotos(room.Id, 3);
        var originalPhotos = (await _photoRepo.GetByRoomIdAsync(room.Id)).ToList();
        room.ImageUrls = originalPhotos.Select(p => p.Url).ToList();
        room.CoverImageId = originalPhotos[0].Id;
        room.ThumbnailUrl = originalPhotos[0].Url;
        room.GalleryStateVersion = (await _photoRepo.GetGallerySnapshotAsync(room.Id)).StateVersion;
        await _roomRepo.UpdateAsync(room);

        _photoRepo.ReserveError = new IOException("Gallery store failed");
        var updateUseCase = new UpdateListingUseCase(
            _roomRepo, _listingStorage, _visibilityWriter, _cacheInvalidator, _catalog,
            _photoRepo, _compression, _r2Storage, _gallerySync);

        var updateReq = BuildUpdateFromRoom(room) with
        {
            Title = "Updated Title Should Not Persist",
            Photos = [CreateUpload("new-4.png")]
        };

        Assert.ThrowsAsync<IOException>(() => updateUseCase.ExecuteAsync(OwnerId, room.Id, updateReq));

        var after = await _roomRepo.GetByIdAsync(room.Id);
        var afterGallery = await _photoRepo.GetByRoomIdAsync(room.Id);
        Assert.Multiple(() =>
        {
            Assert.That(after!.Title, Is.EqualTo("Modern ICTU Studio"));
            Assert.That(after.ImageUrls, Is.EqualTo(originalPhotos.Select(p => p.Url).ToList()));
            Assert.That(afterGallery, Has.Count.EqualTo(3));
            Assert.That(_listingStorage.StoredUrls, Has.Count.EqualTo(1));
            Assert.That(_listingStorage.DeletedUrls, Is.EqualTo(_listingStorage.StoredUrls));
        });
    }

    [Test]
    public async Task UpdateListing_WhenGalleryCommitFailsAfterRoomSave_Throws503KeepsBlobsAndRecoversPendingSnapshot()
    {
        var room = CreateDraftRoom(withCoordinates: true);
        room.PublishDirectly(DateTimeOffset.UtcNow);
        await _roomRepo.CreateAsync(room);
        SeedStandardPhotos(room.Id, 3);
        var originalPhotos = (await _photoRepo.GetByRoomIdAsync(room.Id)).ToList();
        room.ImageUrls = originalPhotos.Select(p => p.Url).ToList();
        room.CoverImageId = originalPhotos[0].Id;
        room.ThumbnailUrl = originalPhotos[0].Url;
        room.GalleryStateVersion = (await _photoRepo.GetGallerySnapshotAsync(room.Id)).StateVersion;
        await _roomRepo.UpdateAsync(room);

        // Phase 1 reserve & Phase 2 Room commit succeed, then Phase 3 ReplaceGallerySnapshotAsync fails.
        _photoRepo.ReplaceError = new IOException("Transient RoomPhotos outage after Room save");

        var updateUseCase = new UpdateListingUseCase(
            _roomRepo, _listingStorage, _visibilityWriter, _cacheInvalidator, _catalog,
            _photoRepo, _compression, _r2Storage, _gallerySync);

        var updateReq = BuildUpdateFromRoom(room) with { Photos = [CreateUpload("new-4.png")] };
        Assert.ThrowsAsync<ListingPublicationSyncException>(() => updateUseCase.ExecuteAsync(OwnerId, room.Id, updateReq));

        var roomAfter503 = await _roomRepo.GetByIdAsync(room.Id);
        Assert.Multiple(() =>
        {
            Assert.That(_listingStorage.StoredUrls, Has.Count.EqualTo(1));
            Assert.That(_listingStorage.DeletedUrls, Is.Empty, "Must never delete blobs already referenced by committed Room.");
            Assert.That(roomAfter503!.PendingGallerySync, Is.Not.Null);
            Assert.That(roomAfter503.PendingGallerySync!.Photos, Has.Count.EqualTo(4));
        });

        // Once RoomPhotos recovers, next operation flushes PendingGallerySync cleanly.
        _photoRepo.ReplaceError = null;
        await _gallerySync.CompletePendingGallerySyncAsync(roomAfter503!);
        var recoveredGallery = await _photoRepo.GetByRoomIdAsync(room.Id);
        var recoveredRoom = await _roomRepo.GetByIdAsync(room.Id);
        Assert.Multiple(() =>
        {
            Assert.That(recoveredGallery, Has.Count.EqualTo(4));
            Assert.That(recoveredRoom!.PendingGallerySync, Is.Null);
        });
    }

    [Test]
    public async Task UpdateListing_WhenUploadBInterleavesBetweenReserveAndRoomUpdateAndPutGets409_BlocksUploadBAndPreservesPhotoXAndClientUploadId()
    {
        var room = CreateDraftRoom(withCoordinates: true);
        room.PublishDirectly(DateTimeOffset.UtcNow);
        await _roomRepo.CreateAsync(room);

        var uploadUseCase = new UploadRoomPhotoUseCase(_roomRepo, _photoRepo, _compression, _r2Storage, gallerySyncService: _gallerySync);
        var photoX = await uploadUseCase.ExecuteAsync(
            new UploadRoomPhotoCommand(room.Id, OwnerId, "x.jpg", "image/jpeg", [0xFF, 0xD8, 0xFF], ClientUploadId: "key-photo-x"));
        var photoY = await uploadUseCase.ExecuteAsync(
            new UploadRoomPhotoCommand(room.Id, OwnerId, "y.jpg", "image/jpeg", [0xFF, 0xD8, 0xFF], ClientUploadId: "key-photo-y"));
        var photoZ = await uploadUseCase.ExecuteAsync(
            new UploadRoomPhotoCommand(room.Id, OwnerId, "z.jpg", "image/jpeg", [0xFF, 0xD8, 0xFF], ClientUploadId: "key-photo-z"));
        var loadedRoom = (await _roomRepo.GetByIdAsync(room.Id))!;

        var updateUseCase = new UpdateListingUseCase(
            _roomRepo, _listingStorage, _visibilityWriter, _cacheInvalidator, _catalog,
            _photoRepo, _compression, _r2Storage, _gallerySync);

        // Interleave AFTER PUT A reserves gallery replace and BEFORE PUT A commits Room:
        // 1) Upload B tries to upload -> blocked with 409 by PUT A's active reservation.
        // 2) PUT A's Room.UpdateAsync fails with 409 (simulating concurrent Room ETag change).
        Exception? uploadBException = null;
        _roomRepo.OnBeforeUpdateAsync = async () =>
        {
            _roomRepo.OnBeforeUpdateAsync = null;
            try
            {
                await uploadUseCase.ExecuteAsync(
                    new UploadRoomPhotoCommand(room.Id, OwnerId, "b.jpg", "image/jpeg", [0xFF, 0xD8, 0xFF]));
            }
            catch (Exception ex)
            {
                uploadBException = ex;
            }

            throw new ConcurrencyConflictException("Simulated Room ETag mismatch");
        };

        // PUT A attempts to remove photoX and replace it with put-new.png.
        var updateReq = BuildUpdateFromRoom(loadedRoom) with
        {
            Title = "Failed PUT A Title",
            ImageUrlsToRetain = [photoY.Url, photoZ.Url],
            Photos = [CreateUpload("put-new.png")]
        };

        Assert.ThrowsAsync<ConcurrencyConflictException>(() => updateUseCase.ExecuteAsync(OwnerId, room.Id, updateReq));

        // Verify: Upload B was blocked (409), photoX is STILL in gallery, Room is untouched,
        // PUT A's new blob was deleted, AND photoX's ClientUploadId still deduplicates retries!
        var galleryAfter = await _photoRepo.GetByRoomIdAsync(room.Id);
        var roomAfter = await _roomRepo.GetByIdAsync(room.Id);
        var retryPhotoX = await uploadUseCase.ExecuteAsync(
            new UploadRoomPhotoCommand(room.Id, OwnerId, "x.jpg", "image/jpeg", [0xFF, 0xD8, 0xFF], ClientUploadId: "key-photo-x"));

        Assert.Multiple(() =>
        {
            Assert.That(uploadBException, Is.InstanceOf<ConcurrencyConflictException>());
            Assert.That(galleryAfter, Has.Count.EqualTo(3));
            Assert.That(galleryAfter.Select(p => p.Id), Does.Contain(photoX.Id));
            Assert.That(roomAfter!.Title, Is.EqualTo("Modern ICTU Studio"));
            Assert.That(roomAfter.ImageUrls, Does.Contain(photoX.Url));
            Assert.That(_listingStorage.DeletedUrls, Is.EqualTo(_listingStorage.StoredUrls));
            Assert.That(retryPhotoX.Id, Is.EqualTo(photoX.Id));
            Assert.That(_photoRepo.CountByRoomIdAsync(room.Id).Result, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task UpdateListing_WhenGalleryUploadCommitsBetweenReadAndReplace_Throws409AndPreservesConcurrentUpload()
    {
        var room = CreateDraftRoom(withCoordinates: true);
        room.PublishDirectly(DateTimeOffset.UtcNow);
        await _roomRepo.CreateAsync(room);
        SeedStandardPhotos(room.Id, 3);
        var originalPhotos = (await _photoRepo.GetByRoomIdAsync(room.Id)).ToList();
        room.ImageUrls = originalPhotos.Select(p => p.Url).ToList();
        room.CoverImageId = originalPhotos[0].Id;
        room.ThumbnailUrl = originalPhotos[0].Url;
        room.GalleryStateVersion = (await _photoRepo.GetGallerySnapshotAsync(room.Id)).StateVersion;
        await _roomRepo.UpdateAsync(room);

        var uploadUseCase = new UploadRoomPhotoUseCase(_roomRepo, _photoRepo, _compression, _r2Storage, gallerySyncService: _gallerySync);
        var updateUseCase = new UpdateListingUseCase(
            _roomRepo, _listingStorage, _visibilityWriter, _cacheInvalidator, _catalog,
            _photoRepo, _compression, _r2Storage, _gallerySync);

        // Inject a completed Gallery API upload right while PUT is uploading its file (after PUT read existingGallery).
        RoomPhotoDto? concurrentUploadedPhoto = null;
        _listingStorage.OnBeforeStoreAsync = async () =>
        {
            _listingStorage.OnBeforeStoreAsync = null;
            concurrentUploadedPhoto = await uploadUseCase.ExecuteAsync(
                new UploadRoomPhotoCommand(room.Id, OwnerId, "concurrent.jpg", "image/jpeg", [0xFF, 0xD8, 0xFF]));
        };

        var updateReq = BuildUpdateFromRoom(room) with
        {
            Title = "Stale PUT Title",
            Photos = [CreateUpload("put-photo.png")]
        };

        Assert.ThrowsAsync<ConcurrencyConflictException>(() => updateUseCase.ExecuteAsync(OwnerId, room.Id, updateReq));

        var galleryAfter = await _photoRepo.GetByRoomIdAsync(room.Id);
        var roomAfter = await _roomRepo.GetByIdAsync(room.Id);
        Assert.Multiple(() =>
        {
            Assert.That(concurrentUploadedPhoto, Is.Not.Null);
            Assert.That(galleryAfter, Has.Count.EqualTo(4));
            Assert.That(galleryAfter.Select(p => p.Id), Does.Contain(concurrentUploadedPhoto!.Id));
            Assert.That(roomAfter!.Title, Is.EqualTo("Modern ICTU Studio"));
            Assert.That(_listingStorage.DeletedUrls, Is.EqualTo(_listingStorage.StoredUrls));
        });
    }

    [Test]
    public async Task UploadPhoto_RetryWithSameIdempotencyKeyAfterSyncCancellation_CompletesRoomSyncAndPreservesLaterVerification()
    {
        var room = CreateDraftRoom(withCoordinates: true);
        room.PublishDirectly(DateTimeOffset.UtcNow);
        room.Approve(Guid.NewGuid(), DateTimeOffset.UtcNow);
        room.GalleryStateVersion = 0;
        await _roomRepo.CreateAsync(room);

        var uploadUseCase = new UploadRoomPhotoUseCase(_roomRepo, _photoRepo, _compression, _r2Storage, gallerySyncService: _gallerySync);
        const string uploadKey = "retry-after-sync-cancel-key";

        // First attempt: photo commits to RoomPhotos, then Room sync is cancelled before updating Room.
        _roomRepo.UpdateError = new OperationCanceledException("Client disconnected during Room sync");
        Assert.ThrowsAsync<OperationCanceledException>(() => uploadUseCase.ExecuteAsync(
            new UploadRoomPhotoCommand(room.Id, OwnerId, "photo.jpg", "image/jpeg", [0xFF, 0xD8, 0xFF], ClientUploadId: uploadKey)));

        var staleRoom = await _roomRepo.GetByIdAsync(room.Id);
        var committedPhotos = await _photoRepo.GetByRoomIdAsync(room.Id);
        Assert.Multiple(() =>
        {
            Assert.That(committedPhotos, Has.Count.EqualTo(1));
            Assert.That(staleRoom!.GalleryStateVersion, Is.Zero);
            Assert.That(staleRoom.IsVerified, Is.True);
            Assert.That(staleRoom.ImageUrls, Is.Empty);
        });

        // Second attempt with the SAME Idempotency-Key: returns the existing photo AND completes interrupted Room sync.
        _roomRepo.UpdateError = null;
        var retriedDto = await uploadUseCase.ExecuteAsync(
            new UploadRoomPhotoCommand(room.Id, OwnerId, "photo.jpg", "image/jpeg", [0xFF, 0xD8, 0xFF], ClientUploadId: uploadKey));

        var syncedRoom = await _roomRepo.GetByIdAsync(room.Id);
        var photosAfterRetry = await _photoRepo.GetByRoomIdAsync(room.Id);
        Assert.Multiple(() =>
        {
            Assert.That(photosAfterRetry, Has.Count.EqualTo(1));
            Assert.That(retriedDto.Id, Is.EqualTo(committedPhotos[0].Id));
            Assert.That(syncedRoom!.GalleryStateVersion, Is.GreaterThanOrEqualTo(1));
            Assert.That(syncedRoom.CoverImageId, Is.EqualTo(committedPhotos[0].Id));
            Assert.That(syncedRoom.ImageUrls, Does.Contain(committedPhotos[0].Url));
            Assert.That(syncedRoom.IsVerified, Is.False);
        });

        // Third replay AFTER Admin subsequently approves/verifies the room must NOT clear Admin's newer verification.
        syncedRoom!.Approve(Guid.NewGuid(), DateTimeOffset.UtcNow);
        await _roomRepo.UpdateAsync(syncedRoom);
        var thirdDto = await uploadUseCase.ExecuteAsync(
            new UploadRoomPhotoCommand(room.Id, OwnerId, "photo.jpg", "image/jpeg", [0xFF, 0xD8, 0xFF], ClientUploadId: uploadKey));
        var roomAfterThird = await _roomRepo.GetByIdAsync(room.Id);
        Assert.Multiple(() =>
        {
            Assert.That(thirdDto.Id, Is.EqualTo(committedPhotos[0].Id));
            Assert.That(roomAfterThird!.IsVerified, Is.True);
        });
    }

    [Test]
    public async Task UpdateListing_WhenUnpublishedBetweenInitialReadAndPendingGallerySyncCompletion_UsesRefreshedRoomAndDoesNotRepublish()
    {
        _roomRepo.EnforceConcurrencyToken = true;
        var room = CreateDraftRoom(withCoordinates: true);
        await _roomRepo.CreateAsync(room);
        SeedStandardPhotos(room.Id, 3);
        await CreatePublishUseCase().ExecuteAsync(OwnerId, room.Id);

        var updateUseCase = new UpdateListingUseCase(
            _roomRepo, _listingStorage, _visibilityWriter, _cacheInvalidator, _catalog,
            _photoRepo, _compression, _r2Storage, _gallerySync);
        var unpublishUseCase = new UnpublishListingUseCase(
            _roomRepo, _visibilityWriter, _cacheInvalidator, _photoRepo, _gallerySync);

        // First PUT saves PendingGallerySync on the published listing, then fails in Phase 3 (503).
        var initialPublished = (await _roomRepo.GetByIdAsync(room.Id))!;
        _photoRepo.ReplaceError = new IOException("Transient Cosmos gallery timeout");
        Assert.ThrowsAsync<ListingPublicationSyncException>(() => updateUseCase.ExecuteAsync(
            OwnerId,
            room.Id,
            BuildUpdateFromRoom(initialPublished) with
            {
                Photos = [CreateUpload("pending-4.png")]
            }));
        _photoRepo.ReplaceError = null;

        // Interleave Unpublish AFTER the second PUT has already read the stale Published Room
        // and BEFORE CompletePendingGallerySyncAsync completes.
        var unpublishTriggered = false;
        _photoRepo.OnBeforeReplaceAsync = async () =>
        {
            if (unpublishTriggered) return;
            unpublishTriggered = true;
            _photoRepo.OnBeforeReplaceAsync = null;
            await unpublishUseCase.ExecuteAsync(OwnerId, room.Id);
        };

        var result = await updateUseCase.ExecuteAsync(
            OwnerId,
            room.Id,
            BuildUpdateFromRoom(initialPublished) with
            {
                Title = "Edited While Unpublished"
            });

        var persisted = await _roomRepo.GetByIdAsync(room.Id);
        Assert.Multiple(() =>
        {
            Assert.That(unpublishTriggered, Is.True);
            Assert.That(result.IsPublished, Is.False);
            Assert.That(result.IsPubliclyVisible, Is.False);
            Assert.That(persisted, Is.Not.Null);
            Assert.That(persisted!.Title, Is.EqualTo("Edited While Unpublished"));
            Assert.That(persisted.IsPublished, Is.False);
            Assert.That(persisted.ModerationStatus, Is.EqualTo(ModerationStatus.Unpublished));
            Assert.That(persisted.IsDisplayable, Is.False);
            Assert.That(persisted.PendingGallerySync, Is.Null);
        });
    }

    [Test]
    public async Task UpdateListing_WhenReservationExpiresAndConcurrentUploadAdvancesVersion_FailsWith409AndReconcilesRoomToAuthoritativeGallery()
    {
        var room = CreateDraftRoom(withCoordinates: true);
        await _roomRepo.CreateAsync(room);
        SeedStandardPhotos(room.Id, 3);
        await _gallerySync.SyncRoomFromGalleryAsync(room.Id, invalidatesVerification: false);

        var updateUseCase = new UpdateListingUseCase(
            _roomRepo, _listingStorage, _visibilityWriter, _cacheInvalidator, _catalog,
            _photoRepo, _compression, _r2Storage, _gallerySync);
        var uploadUseCase = new UploadRoomPhotoUseCase(
            _roomRepo, _photoRepo, _compression, _r2Storage, gallerySyncService: _gallerySync);

        RoomPhotoDto? concurrentUploaded = null;
        var simulatedExpiry = false;
        _roomRepo.OnBeforeUpdateAsync = async () =>
        {
            if (simulatedExpiry) return;
            simulatedExpiry = true;
            _roomRepo.OnBeforeUpdateAsync = null;

            // Simulate 30s reservation TTL expiry followed by a concurrent Upload B advancing StateVersion.
            _photoRepo.ExpireReservation(room.Id);
            concurrentUploaded = await uploadUseCase.ExecuteAsync(
                new UploadRoomPhotoCommand(room.Id, OwnerId, "upload-b.jpg", "image/jpeg", [0xFF, 0xD8, 0xFF]));
        };

        var beforePut = (await _roomRepo.GetByIdAsync(room.Id))!;
        Assert.ThrowsAsync<ConcurrencyConflictException>(() => updateUseCase.ExecuteAsync(
            OwnerId,
            room.Id,
            BuildUpdateFromRoom(beforePut) with
            {
                IdempotencyKey = "put-expired-reservation-key",
                Photos = [CreateUpload("put-new.png")]
            }));

        var reconciledRoom = await _roomRepo.GetByIdAsync(room.Id);
        var authoritativePhotos = await _photoRepo.GetByRoomIdAsync(room.Id);
        Assert.Multiple(() =>
        {
            Assert.That(simulatedExpiry, Is.True);
            Assert.That(concurrentUploaded, Is.Not.Null);
            Assert.That(authoritativePhotos, Has.Count.EqualTo(4));
            Assert.That(authoritativePhotos.Select(p => p.Id), Does.Contain(concurrentUploaded!.Id));
            Assert.That(reconciledRoom, Is.Not.Null);
            Assert.That(reconciledRoom!.PendingGallerySync, Is.Null);
            Assert.That(reconciledRoom.LastUpdateIdempotencyKey, Is.Null);
            Assert.That(reconciledRoom.ImageUrls, Is.EqualTo(authoritativePhotos.Where(p => !p.Is360).Select(p => p.Url).ToList()));
        });
    }

    [Test]
    public async Task UnpublishListing_WithPendingGallerySyncFromPublishedPut_AllowsDeletingThirdStandardPhotoAfterUnpublish()
    {
        var updateUseCase = new UpdateListingUseCase(
            _roomRepo, _listingStorage, _visibilityWriter, _cacheInvalidator, _catalog,
            _photoRepo, _compression, _r2Storage, _gallerySync);
        var unpublishUseCase = new UnpublishListingUseCase(
            _roomRepo, _visibilityWriter, _cacheInvalidator, _photoRepo, _gallerySync);
        var deleteUseCase = new DeleteRoomPhotoUseCase(
            _roomRepo, _photoRepo, _r2Storage, _listingStorage, _gallerySync);

        // Case 1: Unpublish flushes PendingGallerySync immediately with effectiveMinStandard = 0.
        var roomA = CreateDraftRoom(withCoordinates: true);
        await _roomRepo.CreateAsync(roomA);
        SeedStandardPhotos(roomA.Id, 3);
        await CreatePublishUseCase().ExecuteAsync(OwnerId, roomA.Id);

        var publishedA = (await _roomRepo.GetByIdAsync(roomA.Id))!;
        _photoRepo.ReplaceError = new IOException("Transient Phase 3 failure");
        Assert.ThrowsAsync<ListingPublicationSyncException>(() => updateUseCase.ExecuteAsync(
            OwnerId,
            roomA.Id,
            BuildUpdateFromRoom(publishedA) with { ImageUrlsToRetain = publishedA.ImageUrls.ToList() }));
        _photoRepo.ReplaceError = null;

        await unpublishUseCase.ExecuteAsync(OwnerId, roomA.Id);
        var photosA = await _photoRepo.GetByRoomIdAsync(roomA.Id);
        await deleteUseCase.ExecuteAsync(roomA.Id, photosA[2].Id, OwnerId);
        var remainingA = await _photoRepo.GetByRoomIdAsync(roomA.Id);

        // Case 2: RoomPhotos is unreachable during Unpublish so PendingGallerySync (MinStandard=3)
        // stays pending until DeleteRoomPhotoUseCase flushes it using live Unpublished Room state.
        var roomB = CreateDraftRoom(withCoordinates: true);
        await _roomRepo.CreateAsync(roomB);
        SeedStandardPhotos(roomB.Id, 3);
        await CreatePublishUseCase().ExecuteAsync(OwnerId, roomB.Id);

        var publishedB = (await _roomRepo.GetByIdAsync(roomB.Id))!;
        _photoRepo.ReplaceError = new IOException("Gallery unavailable during PUT and Unpublish");
        _photoRepo.GuardError = new IOException("Gallery unavailable during Unpublish");
        Assert.ThrowsAsync<ListingPublicationSyncException>(() => updateUseCase.ExecuteAsync(
            OwnerId,
            roomB.Id,
            BuildUpdateFromRoom(publishedB) with { ImageUrlsToRetain = publishedB.ImageUrls.ToList() }));

        await unpublishUseCase.ExecuteAsync(OwnerId, roomB.Id);
        var roomBAfterUnpublish = await _roomRepo.GetByIdAsync(roomB.Id);
        Assert.That(roomBAfterUnpublish!.PendingGallerySync, Is.Not.Null);

        _photoRepo.ReplaceError = null;
        _photoRepo.GuardError = null;

        var photosB = await _photoRepo.GetByRoomIdAsync(roomB.Id);
        await deleteUseCase.ExecuteAsync(roomB.Id, photosB[2].Id, OwnerId);
        var remainingB = await _photoRepo.GetByRoomIdAsync(roomB.Id);

        Assert.Multiple(() =>
        {
            Assert.That(remainingA, Has.Count.EqualTo(2));
            Assert.That(remainingB, Has.Count.EqualTo(2));
        });
    }

    [Test]
    public async Task UpdateListing_RetryWithSameIdempotencyKeyAfter503GallerySyncFailure_CompletesWithoutDuplicatingUploadedPhoto()
    {
        var room = CreateDraftRoom(withCoordinates: true);
        await _roomRepo.CreateAsync(room);
        SeedStandardPhotos(room.Id, 3);
        await _gallerySync.SyncRoomFromGalleryAsync(room.Id, invalidatesVerification: false);

        var updateUseCase = new UpdateListingUseCase(
            _roomRepo, _listingStorage, _visibilityWriter, _cacheInvalidator, _catalog,
            _photoRepo, _compression, _r2Storage, _gallerySync);

        const string idempotencyKey = "put-retry-503-idempotency-key";
        var initial = (await _roomRepo.GetByIdAsync(room.Id))!;

        // First PUT: omitted ImageUrlsToRetain + 1 new photo -> Phase 2 commits Room, Phase 3 fails with 503.
        _photoRepo.ReplaceError = new IOException("Transient Cosmos gallery error");
        Assert.ThrowsAsync<ListingPublicationSyncException>(() => updateUseCase.ExecuteAsync(
            OwnerId,
            room.Id,
            BuildUpdateFromRoom(initial) with
            {
                IdempotencyKey = idempotencyKey,
                ImageUrlsToRetain = null,
                Photos = [CreateUpload("new-photo-4.png")]
            }));
        Assert.That(_listingStorage.StoredUrls, Has.Count.EqualTo(1));

        // Retry the exact same multipart PUT with the same Idempotency-Key after transient error clears.
        _photoRepo.ReplaceError = null;
        var retried = await updateUseCase.ExecuteAsync(
            OwnerId,
            room.Id,
            BuildUpdateFromRoom(initial) with
            {
                IdempotencyKey = idempotencyKey,
                ImageUrlsToRetain = null,
                Photos = [CreateUpload("new-photo-4.png")]
            });

        var persistedRoom = await _roomRepo.GetByIdAsync(room.Id);
        var gallery = await _photoRepo.GetByRoomIdAsync(room.Id);
        Assert.Multiple(() =>
        {
            Assert.That(_listingStorage.StoredUrls, Has.Count.EqualTo(1));
            Assert.That(_listingStorage.DeletedUrls, Is.Empty);
            Assert.That(gallery, Has.Count.EqualTo(4));
            Assert.That(retried.Images, Has.Count.EqualTo(4));
            Assert.That(retried.ImageUrls, Has.Count.EqualTo(4));
            Assert.That(persistedRoom!.ImageUrls, Has.Count.EqualTo(4));
            Assert.That(persistedRoom.PendingGallerySync, Is.Null);
        });
    }

    [Test]
    public async Task CreateListing_WhenRepositoryTimesOutAfterCommittingRoom_PreservesUploadedBlobsAndRetryCompletesAllPhotos()
    {
        var createUseCase = new CreateListingUseCase(
            _roomRepo, _listingStorage, _catalog,
            photoRepository: _photoRepo,
            compressionService: _compression,
            roomPhotoStorage: _r2Storage,
            gallerySyncService: _gallerySync,
            visibilityWriter: _visibilityWriter,
            cacheInvalidator: _cacheInvalidator);

        const string idempotencyKey = "create-timeout-after-commit-key";
        var request = WithRequiredExtendedFields(new ListingWriteRequest(
            Title: "Listing Committed Before Timeout",
            Address: null,
            MonthlyRentVnd: 2_500_000m,
            DepositVnd: 2_500_000m,
            AreaM2: 24,
            RoomType: "MiniApartment",
            Description: "Bright studio near campus",
            Photos: [CreateUpload("std-1.png"), CreateUpload("std-2.png"), CreateUpload("std-3.png")],
            ImageUrlsToRetain: null,
            Latitude: 21.5855,
            Longitude: 105.8075,
            CampusId: "campus-ictu")
        {
            IdempotencyKey = idempotencyKey,
            PublishImmediately = false,
            PanoramaPhotos = [CreateUpload("pano-1.png")]
        });

        _roomRepo.ThrowAfterCreateCommit = new TimeoutException("Cosmos response timed out after commit.");
        Assert.ThrowsAsync<TimeoutException>(() => createUseCase.ExecuteAsync(OwnerId, request));

        // Room was committed -> cleanup MUST verify commit and preserve ALL uploaded Standard and 360 blobs.
        Assert.Multiple(() =>
        {
            Assert.That(_listingStorage.StoredUrls, Has.Count.EqualTo(3));
            Assert.That(_listingStorage.DeletedUrls, Is.Empty);
            Assert.That(_r2Storage.DeletedKeys, Is.Empty);
        });

        // Retrying POST with the same Idempotency-Key completes PendingGallerySync without re-uploading.
        _roomRepo.ThrowAfterCreateCommit = null;
        var retried = await createUseCase.ExecuteAsync(OwnerId, request);
        var gallery = await _photoRepo.GetByRoomIdAsync(retried.ListingId);
        var persisted = await _roomRepo.GetByIdAsync(retried.ListingId);

        Assert.Multiple(() =>
        {
            Assert.That(_listingStorage.StoredUrls, Has.Count.EqualTo(3));
            Assert.That(_listingStorage.DeletedUrls, Is.Empty);
            Assert.That(_r2Storage.DeletedKeys, Is.Empty);
            Assert.That(gallery, Has.Count.EqualTo(4));
            Assert.That(gallery.Count(p => !p.Is360), Is.EqualTo(3));
            Assert.That(gallery.Count(p => p.Is360), Is.EqualTo(1));
            Assert.That(persisted!.PendingGallerySync, Is.Null);
        });
    }

    [Test]
    public async Task GetRoomGalleryForManager_LegacyRoomWithoutSeededPhotos_ResolvesLegacyImages()
    {
        var legacyRoom = CreateDraftRoom(withCoordinates: true);
        legacyRoom.ImageUrls =
        [
            "https://listing-images.test/legacy-1.jpg",
            "https://listing-images.test/legacy-2.jpg",
            "https://listing-images.test/legacy-3.jpg"
        ];
        legacyRoom.ThumbnailUrl = legacyRoom.ImageUrls[1];
        await _roomRepo.CreateAsync(legacyRoom);

        var galleryUseCase = new GetRoomGalleryUseCase(_roomRepo, _photoRepo, _gallerySync);
        var response = await galleryUseCase.ExecuteForManagerAsync(legacyRoom.Id, OwnerId);

        Assert.Multiple(() =>
        {
            Assert.That(response.TotalCount, Is.EqualTo(3));
            Assert.That(response.Photos.Select(p => p.Url), Is.EqualTo(legacyRoom.ImageUrls));
            Assert.That(response.Photos.Single(p => p.IsCover).Url, Is.EqualTo(legacyRoom.ImageUrls[1]));
        });
    }

    [Test]
    public async Task GetRoomDetails_BlocksUnpublishedAndRejectedDraftsAndHidesContactWhenUnavailable()
    {
        var unpublished = CreateDraftRoom(withCoordinates: true);
        unpublished.Id = "draft-hidden-1";
        unpublished.ModerationStatus = ModerationStatus.Unpublished;
        unpublished.ContactInformation = ContactInformation.Create("Secret Host", "0901234567", "0901234567", LandlordType.Owner);
        await _roomRepo.CreateAsync(unpublished);

        var rejected = CreateDraftRoom(withCoordinates: true);
        rejected.Id = "rejected-hidden-1";
        rejected.PublishDirectly(DateTimeOffset.UtcNow);
        rejected.Reject(Guid.NewGuid(), "Policy violation", DateTimeOffset.UtcNow);
        rejected.ContactInformation = ContactInformation.Create("Rejected Host", "0901234567", null, LandlordType.Owner);
        await _roomRepo.CreateAsync(rejected);

        var rented = CreateDraftRoom(withCoordinates: true);
        rented.Id = "rented-room-1";
        rented.PublishDirectly(DateTimeOffset.UtcNow);
        rented.Status = DetailRoomStatus.Rented;
        rented.ContactInformation = ContactInformation.Create("Rented Host", "0901234567", "0901234567", LandlordType.Owner);
        rented.AdministrativeAddress = AdministrativeAddress.Create("01", "00004", "10 Street");
        await _roomRepo.CreateAsync(rented);

        var useCase = new RoomToRentRadar.Application.UseCases.GetRoomDetailsUseCase(
            _roomRepo,
            new StubHouseRulesRepository(),
            new RoomToRentRadar.Application.UseCases.RoomDetailsMapper(_catalog),
            new RoomToRentRadar.Application.UseCases.RoomDetailsQueryValidator(),
            _gallerySync);

        Assert.ThrowsAsync<NotFoundException>(() => useCase.ExecuteAsync(unpublished.Id, isUserAuthenticated: true));
        Assert.ThrowsAsync<NotFoundException>(() => useCase.ExecuteAsync(rejected.Id, isUserAuthenticated: true));

        var rentedDto = await useCase.ExecuteAsync(rented.Id, isUserAuthenticated: true);
        Assert.Multiple(() =>
        {
            Assert.That(rentedDto.IsAvailable, Is.False);
            Assert.That(rentedDto.ContactInformation, Is.Null);
            Assert.That(rentedDto.AdministrativeAddress, Is.Null);
            Assert.That(rentedDto.LandlordPhone, Is.Empty);
        });
    }

    private static ListingWriteRequest WithRequiredExtendedFields(ListingWriteRequest request) => request with
    {
        AvailableRoomCount = OptionalField<int?>.FromValue(2),
        MaxOccupants = OptionalField<int?>.FromValue(2),
        ProvinceCode = OptionalField<string?>.FromValue("01"),
        WardCode = OptionalField<string?>.FromValue("00004"),
        StreetAddress = OptionalField<string?>.FromValue("10 Z115 Street"),
        ContactInformation = OptionalField<ContactInformationPatch?>.FromValue(new ContactInformationPatch
        {
            ContactName = OptionalField<string?>.FromValue("Landlord Test"),
            ContactPhone = OptionalField<string?>.FromValue("0901234567"),
            LandlordType = OptionalField<LandlordType?>.FromValue(LandlordType.Owner)
        }),
        Facilities = OptionalField<RoomFacilitiesPatch?>.FromValue(new RoomFacilitiesPatch
        {
            WashingMachineType = OptionalField<FacilityAccessType?>.FromValue(FacilityAccessType.Shared),
            BathroomType = OptionalField<FacilityAccessType?>.FromValue(FacilityAccessType.Private),
            KitchenType = OptionalField<FacilityAccessType?>.FromValue(FacilityAccessType.Private),
            ParkingType = OptionalField<FacilityAccessType?>.FromValue(FacilityAccessType.Shared)
        }),
        RentalRules = OptionalField<RentalRulesPatch?>.FromValue(new RentalRulesPatch
        {
            AccessHoursType = OptionalField<AccessHoursType?>.FromValue(AccessHoursType.Unrestricted),
            LivesWithLandlord = OptionalField<bool?>.FromValue(false),
            AllowsPets = OptionalField<bool?>.FromValue(false),
            AllowsCooking = OptionalField<bool?>.FromValue(true),
            VisitorPolicy = OptionalField<VisitorPolicy?>.FromValue(VisitorPolicy.Allowed),
            TenantGenderPreference = OptionalField<TenantGenderPreference?>.FromValue(TenantGenderPreference.Any),
            MinimumLeaseMonths = OptionalField<int?>.FromValue(3),
            PaymentCycleMonths = OptionalField<int?>.FromValue(1),
            HasRentalContract = OptionalField<bool?>.FromValue(true)
        })
    };

    private sealed class StubHouseRulesRepository : IHouseRulesRepository
    {
        public Task<RoomHouseRules?> GetByRoomIdAsync(string roomId, CancellationToken cancellationToken = default) =>
            Task.FromResult<RoomHouseRules?>(null);

        public Task<IReadOnlyList<HouseRulesRevision>> GetRevisionsByRoomIdAsync(string roomId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<HouseRulesRevision>>([]);

        public Task SaveAsync(RoomHouseRules houseRules, HouseRulesRevision newRevision, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    [Test]
    public async Task UpdateListing_WhenRepositoryTimesOutAfterCommittingRoom_PreservesBlobsAndReservationAndRetryCompletesWithoutDuplicates()
    {
        var room = CreateDraftRoom(withCoordinates: true);
        await _roomRepo.CreateAsync(room);
        SeedStandardPhotos(room.Id, 3);
        await _gallerySync.SyncRoomFromGalleryAsync(room.Id, invalidatesVerification: false);

        var updateUseCase = new UpdateListingUseCase(
            _roomRepo, _listingStorage, _visibilityWriter, _cacheInvalidator, _catalog,
            _photoRepo, _compression, _r2Storage, _gallerySync);

        const string idempotencyKey = "update-timeout-after-commit-key";
        var initial = (await _roomRepo.GetByIdAsync(room.Id))!;
        var request = BuildUpdateFromRoom(initial) with
        {
            IdempotencyKey = idempotencyKey,
            ImageUrlsToRetain = null,
            Photos = [CreateUpload("std-4.png")],
            PanoramaPhotos = [CreateUpload("pano-1.png")]
        };

        _roomRepo.ThrowAfterUpdateCommit = new TimeoutException("Cosmos response timed out after Room update commit.");
        Assert.ThrowsAsync<TimeoutException>(() => updateUseCase.ExecuteAsync(OwnerId, room.Id, request));

        var snapshotAfterTimeout = await _photoRepo.GetGallerySnapshotAsync(room.Id);
        Assert.Multiple(() =>
        {
            Assert.That(_listingStorage.StoredUrls, Has.Count.EqualTo(1));
            Assert.That(_listingStorage.DeletedUrls, Is.Empty);
            Assert.That(_r2Storage.DeletedKeys, Is.Empty);
            Assert.That(snapshotAfterTimeout.PendingReplaceSyncId, Is.Not.Null);
        });

        // Retrying PUT with the same Idempotency-Key flushes PendingGallerySync and returns all 5 photos without duplicates.
        _roomRepo.ThrowAfterUpdateCommit = null;
        var retried = await updateUseCase.ExecuteAsync(OwnerId, room.Id, request);
        var gallery = await _photoRepo.GetByRoomIdAsync(room.Id);
        var persisted = await _roomRepo.GetByIdAsync(room.Id);

        Assert.Multiple(() =>
        {
            Assert.That(_listingStorage.StoredUrls, Has.Count.EqualTo(1));
            Assert.That(_listingStorage.DeletedUrls, Is.Empty);
            Assert.That(_r2Storage.DeletedKeys, Is.Empty);
            Assert.That(gallery, Has.Count.EqualTo(5));
            Assert.That(gallery.Count(p => !p.Is360), Is.EqualTo(4));
            Assert.That(gallery.Count(p => p.Is360), Is.EqualTo(1));
            Assert.That(retried.Images, Has.Count.EqualTo(5));
            Assert.That(persisted!.ImageUrls, Has.Count.EqualTo(4));
            Assert.That(persisted.PendingGallerySync, Is.Null);
        });
    }

    [Test]
    public async Task UpdateListing_WithRetainedPanoramaUrlsAndNewPanorama_PreservesExistingAndAddsNew()
    {
        var room = CreateDraftRoom(withCoordinates: true);
        await _roomRepo.CreateAsync(room);
        SeedStandardPhotos(room.Id, 3);
        var existingPano = CreatePhoto("pano-existing", room.Id, 3, isCover: false, is360: true);
        _photoRepo.Seed(existingPano);
        await _gallerySync.SyncRoomFromGalleryAsync(room.Id, invalidatesVerification: false);

        var updateUseCase = new UpdateListingUseCase(
            _roomRepo, _listingStorage, _visibilityWriter, _cacheInvalidator, _catalog,
            _photoRepo, _compression, _r2Storage, _gallerySync);

        var initial = (await _roomRepo.GetByIdAsync(room.Id))!;
        var request = BuildUpdateFromRoom(initial) with
        {
            ImageUrlsToRetain = initial.ImageUrls.ToList(),
            PanoramaUrlsToRetain = [existingPano.Url],
            Photos = [],
            PanoramaPhotos = [CreateUpload("pano-new.png")]
        };

        var result = await updateUseCase.ExecuteAsync(OwnerId, room.Id, request);
        var gallery = await _photoRepo.GetByRoomIdAsync(room.Id);
        var panoramas = gallery.Where(p => p.Is360).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(panoramas, Has.Count.EqualTo(2));
            Assert.That(panoramas.Any(p => p.Url == existingPano.Url), Is.True);
            Assert.That(result.Images!.Count(i => i.Is360), Is.EqualTo(2));
        });
    }

    [Test]
    public async Task UpdateListing_WithEmptyRetainedPanoramaUrlsAndNoNewPanorama_DeletesExistingPanoramas()
    {
        var room = CreateDraftRoom(withCoordinates: true);
        await _roomRepo.CreateAsync(room);
        SeedStandardPhotos(room.Id, 3);
        var existingPano = CreatePhoto("pano-delete", room.Id, 3, isCover: false, is360: true);
        _photoRepo.Seed(existingPano);
        await _gallerySync.SyncRoomFromGalleryAsync(room.Id, invalidatesVerification: false);

        var updateUseCase = new UpdateListingUseCase(
            _roomRepo, _listingStorage, _visibilityWriter, _cacheInvalidator, _catalog,
            _photoRepo, _compression, _r2Storage, _gallerySync);

        var initial = (await _roomRepo.GetByIdAsync(room.Id))!;
        var request = BuildUpdateFromRoom(initial) with
        {
            ImageUrlsToRetain = initial.ImageUrls.ToList(),
            PanoramaUrlsToRetain = [],
            Photos = [],
            PanoramaPhotos = null
        };

        var result = await updateUseCase.ExecuteAsync(OwnerId, room.Id, request);
        var gallery = await _photoRepo.GetByRoomIdAsync(room.Id);

        Assert.Multiple(() =>
        {
            Assert.That(gallery.Where(p => p.Is360), Is.Empty);
            Assert.That(gallery.Count(p => !p.Is360), Is.EqualTo(3));
            Assert.That(result.Images!.Any(i => i.Is360), Is.False);
        });
    }

    [Test]
    public async Task UpdateListing_WithSubsetOfRetainedPanoramaUrls_KeepsSelectedAndDeletesUnselected()
    {
        var room = CreateDraftRoom(withCoordinates: true);
        await _roomRepo.CreateAsync(room);
        SeedStandardPhotos(room.Id, 3);
        var panoKeep = CreatePhoto("pano-keep", room.Id, 3, isCover: false, is360: true);
        var panoDrop = CreatePhoto("pano-drop", room.Id, 4, isCover: false, is360: true);
        _photoRepo.Seed(panoKeep);
        _photoRepo.Seed(panoDrop);
        await _gallerySync.SyncRoomFromGalleryAsync(room.Id, invalidatesVerification: false);

        var updateUseCase = new UpdateListingUseCase(
            _roomRepo, _listingStorage, _visibilityWriter, _cacheInvalidator, _catalog,
            _photoRepo, _compression, _r2Storage, _gallerySync);

        var initial = (await _roomRepo.GetByIdAsync(room.Id))!;
        var request = BuildUpdateFromRoom(initial) with
        {
            ImageUrlsToRetain = initial.ImageUrls.ToList(),
            PanoramaUrlsToRetain = [panoKeep.Url],
            Photos = [],
            PanoramaPhotos = null
        };

        await updateUseCase.ExecuteAsync(OwnerId, room.Id, request);
        var gallery = await _photoRepo.GetByRoomIdAsync(room.Id);
        var panoramas = gallery.Where(p => p.Is360).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(panoramas, Has.Count.EqualTo(1));
            Assert.That(panoramas[0].Url, Is.EqualTo(panoKeep.Url));
        });
    }

    [Test]
    public async Task UpdateListing_WithNullImageUrlsToRetainAndEmptyPanoramaUrlsToRetain_PersistsGalleryDeletion()
    {
        var room = CreateDraftRoom(withCoordinates: true);
        await _roomRepo.CreateAsync(room);
        SeedStandardPhotos(room.Id, 3);
        var existingPano = CreatePhoto("pano-only-delete", room.Id, 3, isCover: false, is360: true);
        _photoRepo.Seed(existingPano);
        await _gallerySync.SyncRoomFromGalleryAsync(room.Id, invalidatesVerification: false);

        var updateUseCase = new UpdateListingUseCase(
            _roomRepo, _listingStorage, _visibilityWriter, _cacheInvalidator, _catalog,
            _photoRepo, _compression, _r2Storage, _gallerySync);

        var initial = (await _roomRepo.GetByIdAsync(room.Id))!;
        var request = BuildUpdateFromRoom(initial) with
        {
            ImageUrlsToRetain = null,
            PanoramaUrlsToRetain = [],
            Photos = [],
            PanoramaPhotos = null
        };

        var result = await updateUseCase.ExecuteAsync(OwnerId, room.Id, request);
        var gallery = await _photoRepo.GetByRoomIdAsync(room.Id);

        Assert.Multiple(() =>
        {
            Assert.That(gallery.Where(p => p.Is360), Is.Empty);
            Assert.That(gallery.Count(p => !p.Is360), Is.EqualTo(3));
            Assert.That(result.Images!.Any(i => i.Is360), Is.False);
        });
    }

    private static ListingImageUpload CreateUpload(string fileName)
    {
        var pngHeader = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D };
        return new ListingImageUpload(() => new MemoryStream(pngHeader), fileName, "image/png", pngHeader.Length);
    }

    [Test]
    public async Task UnpublishAndSelectCover_WhenRemovedByAdmin_ThrowInvalidRoomModerationTransitionWithoutMutatingState()
    {
        var room = CreateDraftRoom(withCoordinates: true);
        room.RemoveByAdmin(Guid.NewGuid(), "Policy violation", DateTimeOffset.UtcNow);
        await _roomRepo.CreateAsync(room);
        SeedStandardPhotos(room.Id, 3);

        var unpublishUseCase = new UnpublishListingUseCase(_roomRepo, _visibilityWriter, _cacheInvalidator, _photoRepo, _gallerySync);
        var selectCoverUseCase = new SelectListingCoverUseCase(_roomRepo, _photoRepo, _gallerySync);

        Assert.ThrowsAsync<InvalidRoomModerationTransitionException>(
            () => unpublishUseCase.ExecuteAsync(OwnerId, room.Id));
        Assert.ThrowsAsync<InvalidRoomModerationTransitionException>(
            () => selectCoverUseCase.ExecuteAsync(OwnerId, room.Id, "std-1"));

        var stored = await _roomRepo.GetByIdAsync(room.Id);
        Assert.Multiple(() =>
        {
            Assert.That(stored, Is.Not.Null);
            Assert.That(stored!.ModerationStatus, Is.EqualTo(ModerationStatus.Removed));
            Assert.That(stored.IsPublished, Is.False);
            Assert.That(stored.IsDisplayable, Is.False);
            Assert.That(_visibilityWriter.HiddenRoomIds, Is.Empty);
            Assert.That(_visibilityWriter.PublishedRooms, Is.Empty);
            Assert.That(_cacheInvalidator.InvalidatedCampuses, Is.Empty);
        });
    }

    private PublishListingUseCase CreatePublishUseCase() =>
        new(_roomRepo, _photoRepo, _gallerySync, _visibilityWriter, _cacheInvalidator);

    private static Room CreateDraftRoom(bool withCoordinates)
    {
        var room = new Room
        {
            Id = $"room-{Guid.NewGuid():N}",
            CampusId = "campus-ictu",
            LandlordId = OwnerId,
            Title = "Modern ICTU Studio",
            Description = "Bright room near campus",
            Address = "10 Z115 Street",
            Price = 2_500_000m,
            Deposit = 2_500_000m,
            Area = 25,
            RoomType = "MiniApartment",
            Status = DetailRoomStatus.Pending,
            IsPublished = false,
            IsVerified = false,
            ModerationStatus = ModerationStatus.Unpublished,
            CreatedAt = DateTime.UtcNow
        };
        if (withCoordinates)
        {
            room.SetLocation(new GeoLocation(21.5855, 105.8075));
        }

        return room;
    }

    private void SeedStandardPhotos(string roomId, int count)
    {
        for (var i = 0; i < count; i++)
        {
            _photoRepo.Seed(CreatePhoto($"std-{i}", roomId, i, isCover: i == 0, is360: false));
        }
    }

    private static ListingWriteRequest BuildUpdateFromRoom(Room room) => new(
        Title: room.Title,
        Address: room.Address,
        MonthlyRentVnd: room.Price,
        DepositVnd: room.Deposit ?? 0m,
        AreaM2: room.Area,
        RoomType: room.RoomType,
        Description: room.Description,
        Photos: [],
        ImageUrlsToRetain: null,
        Latitude: null,
        Longitude: null,
        CampusId: room.CampusId);

    private static RoomPhoto CreatePhoto(string id, string roomId, int order, bool isCover, bool is360) =>
        RoomPhoto.Create(
            id, roomId, $"https://r2.test/{roomId}/{id}.jpg", $"https://r2.test/{roomId}/{id}_thumb.jpg",
            $"rooms/{roomId}/{id}.jpg", $"rooms/{roomId}/{id}_thumb.jpg",
            "image/jpeg", 1024, is360 ? 4096 : 1920, is360 ? 2048 : 1080,
            is360, isCover, order, null, OwnerId, DateTimeOffset.UtcNow);

    private sealed class InMemoryTestRoomRepository : IRoomRepository
    {
        private readonly Dictionary<string, Room> _rooms = new(StringComparer.Ordinal);
        private readonly object _sync = new();
        public Exception? UpdateError { get; set; }
        public Exception? ThrowAfterCreateCommit { get; set; }
        public Exception? ThrowAfterUpdateCommit { get; set; }
        public bool EnforceConcurrencyToken { get; set; }
        public Func<Task>? OnBeforeUpdateAsync { get; set; }
        public int Count
        {
            get { lock (_sync) return _rooms.Count; }
        }

        public Task<Room> CreateAsync(Room room, CancellationToken cancellationToken = default)
        {
            Room created;
            lock (_sync)
            {
                if (_rooms.ContainsKey(room.Id))
                {
                    throw new ConcurrencyConflictException($"A room with id '{room.Id}' already exists.");
                }

                room.ConcurrencyToken ??= Guid.NewGuid().ToString("N");
                room.PendingSyncId = room.IsDisplayable && room.GetLocation() is not null ? Guid.NewGuid() : null;
                _rooms[room.Id] = Clone(room);
                created = Clone(room);
            }

            if (ThrowAfterCreateCommit is not null)
            {
                throw ThrowAfterCreateCommit;
            }

            return Task.FromResult(created);
        }

        public async Task UpdateAsync(Room room, GeoLocation? locationUpdate = null, CancellationToken cancellationToken = default)
        {
            var hook = OnBeforeUpdateAsync;
            if (hook is not null) await hook();
            if (UpdateError is not null) throw UpdateError;
            lock (_sync)
            {
                if (EnforceConcurrencyToken &&
                    _rooms.TryGetValue(room.Id, out var existing) &&
                    !string.Equals(existing.ConcurrencyToken, room.ConcurrencyToken, StringComparison.Ordinal))
                {
                    throw new ConcurrencyConflictException($"Room '{room.Id}' was modified concurrently.");
                }

                if (locationUpdate is { } loc) room.SetLocation(loc);
                room.ConcurrencyToken = Guid.NewGuid().ToString("N");
                room.PendingSyncId = room.IsDisplayable && room.GetLocation() is not null ? Guid.NewGuid() : null;
                _rooms[room.Id] = Clone(room);
            }

            if (ThrowAfterUpdateCommit is not null)
            {
                throw ThrowAfterUpdateCommit;
            }
        }

        public Task<Room?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
        {
            lock (_sync) return Task.FromResult(_rooms.TryGetValue(id, out var found) ? Clone(found) : null);
        }

        public Task<IReadOnlyList<Room>> GetByIdsAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default)
        {
            lock (_sync)
            {
                return Task.FromResult<IReadOnlyList<Room>>(ids
                    .Select(id => _rooms.TryGetValue(id, out var found) ? Clone(found) : null)
                    .Where(r => r is not null)
                    .Cast<Room>()
                    .ToList());
            }
        }

        private static Room Clone(Room source) => new()
        {
            Id = source.Id,
            CampusId = source.CampusId,
            LandlordId = source.LandlordId,
            Title = source.Title,
            Description = source.Description,
            Price = source.Price,
            Deposit = source.Deposit,
            Area = source.Area,
            Address = source.Address,
            ThumbnailUrl = source.ThumbnailUrl,
            CoverImageId = source.CoverImageId,
            ImageUrls = source.ImageUrls.ToList(),
            IsVerified = source.IsVerified,
            IsPublished = source.IsPublished,
            RequiresAdminApproval = source.RequiresAdminApproval,
            GalleryStateVersion = source.GalleryStateVersion,
            Status = source.Status,
            ModerationStatus = source.ModerationStatus,
            ModeratedBy = source.ModeratedBy,
            ModeratedAt = source.ModeratedAt,
            RejectionReason = source.RejectionReason,
            RoomType = source.RoomType,
            Bedrooms = source.Bedrooms,
            Bathrooms = source.Bathrooms,
            Amenities = source.Amenities.ToList(),
            HouseRules = source.HouseRules.ToList(),
            LandlordPhone = source.LandlordPhone,
            ConcurrencyToken = source.ConcurrencyToken,
            PendingSyncId = source.PendingSyncId,
            PendingGallerySync = source.PendingGallerySync?.DeepCopy(),
            LastUpdateIdempotencyKey = source.LastUpdateIdempotencyKey,
            LastWriteOperationId = source.LastWriteOperationId,
            LastUpdatedDate = source.LastUpdatedDate,
            Latitude = source.Latitude,
            Longitude = source.Longitude,
            AvailableRoomCount = source.AvailableRoomCount,
            MaxOccupants = source.MaxOccupants,
            AvailableFrom = source.AvailableFrom,
            RentalFees = source.RentalFees,
            AdministrativeAddress = source.AdministrativeAddress,
            ContactInformation = source.ContactInformation,
            Facilities = source.Facilities,
            RentalRules = source.RentalRules,
            CreatedAt = source.CreatedAt
        };

        public Task<bool> AssignLandlordAsync(string roomId, Guid landlordId, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<IReadOnlyList<Room>> GetSimilarRoomsAsync(string roomId, decimal price, double area, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Room>>([]);

        public Task<(IReadOnlyList<Room> Items, int TotalCount)> SearchAsync(SearchRoomsQuery query, CancellationToken ct = default)
        {
            lock (_sync)
            {
                return Task.FromResult<(IReadOnlyList<Room>, int)>((_rooms.Values.Where(r => r.IsDisplayable).ToList(), _rooms.Values.Count(r => r.IsDisplayable)));
            }
        }
    }

    private sealed class InMemoryTestPhotoRepository : IRoomPhotoRepository
    {
        private readonly List<RoomPhoto> _photos = [];
        private readonly Dictionary<string, long> _versions = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _minStd = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _reservations = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string?> _lastAppliedReplaceSyncIds = new(StringComparer.Ordinal);
        private readonly Dictionary<(string RoomId, string ClientUploadId), string> _clientUploadIds = new();
        private readonly object _sync = new();

        public Exception? ReplaceError { get; set; }
        public Exception? ReserveError { get; set; }
        public Exception? GuardError { get; set; }
        public Func<Task>? OnBeforeReplaceAsync { get; set; }
        public Action? OnAfterReplaceSuccess { get; set; }

        public void ExpireReservation(string roomId)
        {
            lock (_sync) _reservations.Remove(roomId);
        }

        public void Seed(RoomPhoto photo)
        {
            lock (_sync)
            {
                _photos.Add(photo);
                _versions[photo.RoomId] = _versions.GetValueOrDefault(photo.RoomId) + 1;
            }
        }

        public Task<IReadOnlyList<RoomPhoto>> GetByRoomIdAsync(string roomId, CancellationToken cancellationToken = default)
        {
            lock (_sync) return Task.FromResult<IReadOnlyList<RoomPhoto>>(_photos.Where(p => p.RoomId == roomId).OrderBy(p => p.DisplayOrder).ToList());
        }

        public Task<RoomPhoto?> GetByIdAsync(string roomId, string photoId, CancellationToken cancellationToken = default)
        {
            lock (_sync) return Task.FromResult(_photos.FirstOrDefault(p => p.RoomId == roomId && p.Id == photoId));
        }

        public Task<int> CountByRoomIdAsync(string roomId, CancellationToken cancellationToken = default)
        {
            lock (_sync) return Task.FromResult(_photos.Count(p => p.RoomId == roomId));
        }

        public Task<RoomPhoto?> FindByClientUploadIdAsync(string roomId, string clientUploadId, CancellationToken cancellationToken = default)
        {
            lock (_sync)
            {
                if (_clientUploadIds.TryGetValue((roomId, clientUploadId), out var photoId))
                {
                    return Task.FromResult(_photos.FirstOrDefault(p => p.RoomId == roomId && p.Id == photoId));
                }

                return Task.FromResult<RoomPhoto?>(null);
            }
        }

        public Task AddAsync(RoomPhoto photo, CancellationToken cancellationToken = default)
        {
            Seed(photo);
            return Task.CompletedTask;
        }

        public Task<RoomPhoto> AddWithinQuotaAsync(string roomId, int maxPhotosPerRoom, bool requestCover, Func<int, bool, RoomPhoto> photoFactory, CancellationToken cancellationToken = default) =>
            AddWithinQuotaAsync(roomId, new RoomPhotoUploadPolicy(MaxTotalPhotos: maxPhotosPerRoom), requestCover, photoFactory, cancellationToken);

        public Task<RoomPhoto> AddWithinQuotaAsync(string roomId, RoomPhotoUploadPolicy policy, bool requestCover, Func<int, bool, RoomPhoto> photoFactory, CancellationToken cancellationToken = default)
        {
            lock (_sync)
            {
                EnsureNotReserved(roomId);
                if (!string.IsNullOrWhiteSpace(policy.ClientUploadId) &&
                    _clientUploadIds.TryGetValue((roomId, policy.ClientUploadId.Trim()), out var dupId))
                {
                    var dup = _photos.FirstOrDefault(p => p.RoomId == roomId && p.Id == dupId);
                    if (dup is not null) return Task.FromResult(dup);
                }

                SeedLegacyIfEmpty(roomId, policy.LegacySeedPhotos);
                var existing = _photos.Where(p => p.RoomId == roomId).ToList();
                if (existing.Count >= policy.MaxTotalPhotos) throw new RoomPhotoQuotaExceededException("Quota exceeded.");
                var nextOrder = existing.Count == 0 ? 0 : existing.Max(p => p.DisplayOrder) + 1;
                var probe = photoFactory(nextOrder, false);
                if (probe.Is360 && requestCover) throw new InvalidRoomPhotoException("360 cannot be cover.");
                if (probe.Is360 && existing.Count(p => p.Is360) >= policy.Max360Photos) throw new RoomPhotoQuotaExceededException("360 quota exceeded.");
                var isCover = !probe.Is360 && (requestCover || !existing.Any(p => p.IsCover && !p.Is360));
                var created = isCover ? photoFactory(nextOrder, true) : probe;
                if (isCover)
                {
                    foreach (var p in existing.Where(p => p.IsCover)) p.SetAsCover(false);
                }
                _photos.Add(created);
                _versions[roomId] = _versions.GetValueOrDefault(roomId) + 1;
                if (!string.IsNullOrWhiteSpace(policy.ClientUploadId))
                {
                    _clientUploadIds[(roomId, policy.ClientUploadId.Trim())] = created.Id;
                }
                return Task.FromResult(created);
            }
        }

        public Task<IReadOnlyList<RoomPhoto>> ReorderAsync(string roomId, IReadOnlyList<string> orderedPhotoIds, string? coverPhotoId, CancellationToken cancellationToken = default) =>
            ReorderAsync(roomId, orderedPhotoIds, coverPhotoId, null, cancellationToken);

        public Task<IReadOnlyList<RoomPhoto>> ReorderAsync(string roomId, IReadOnlyList<string> orderedPhotoIds, string? coverPhotoId, IReadOnlyList<RoomPhoto>? legacySeedPhotos, CancellationToken cancellationToken = default)
        {
            lock (_sync)
            {
                EnsureNotReserved(roomId);
                SeedLegacyIfEmpty(roomId, legacySeedPhotos);
                var existing = _photos.Where(p => p.RoomId == roomId).OrderBy(p => p.DisplayOrder).ToList();
                if (!string.IsNullOrWhiteSpace(coverPhotoId))
                {
                    var target = existing.FirstOrDefault(p => p.Id == coverPhotoId) ?? throw new RoomPhotoNotFoundException("Not found.");
                    if (target.Is360) throw new InvalidRoomPhotoException("360 cannot be cover.");
                    foreach (var p in existing) p.SetAsCover(p.Id == coverPhotoId);
                }
                _versions[roomId] = _versions.GetValueOrDefault(roomId) + 1;
                return Task.FromResult<IReadOnlyList<RoomPhoto>>(existing);
            }
        }

        public Task<RoomPhoto?> MarkPendingDeletionAsync(string roomId, string photoId, CancellationToken cancellationToken = default) =>
            MarkPendingDeletionAsync(roomId, photoId, 0, null, cancellationToken);

        public Task<RoomPhoto?> MarkPendingDeletionAsync(string roomId, string photoId, int minStandardPhotosRequired, IReadOnlyList<RoomPhoto>? legacySeedPhotos = null, CancellationToken cancellationToken = default)
        {
            lock (_sync)
            {
                EnsureNotReserved(roomId);
                SeedLegacyIfEmpty(roomId, legacySeedPhotos);
                var target = _photos.FirstOrDefault(p => p.RoomId == roomId && p.Id == photoId);
                if (target is null) return Task.FromResult<RoomPhoto?>(null);
                var remaining = _photos.Where(p => p.RoomId == roomId && p.Id != photoId).ToList();
                var minRequired = Math.Max(_minStd.GetValueOrDefault(roomId), minStandardPhotosRequired);
                if (!target.Is360 && minRequired > 0 && remaining.Count(p => !p.Is360) < minRequired)
                {
                    throw new InvalidRoomPhotoException($"At least {minRequired} standard photos required.");
                }
                _photos.Remove(target);
                if (target.IsCover) remaining.FirstOrDefault(p => !p.Is360)?.SetAsCover(true);
                _versions[roomId] = _versions.GetValueOrDefault(roomId) + 1;
                return Task.FromResult<RoomPhoto?>(target);
            }
        }

        public Task<IReadOnlyList<RoomPhoto>> GetPendingDeletionAsync(string roomId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RoomPhoto>>([]);

        public Task UpdateAsync(RoomPhoto photo, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task DeleteAsync(string roomId, string photoId, CancellationToken cancellationToken = default)
        {
            lock (_sync) _photos.RemoveAll(p => p.RoomId == roomId && p.Id == photoId);
            return Task.CompletedTask;
        }

        public Task<GallerySnapshot> GetGallerySnapshotAsync(string roomId, CancellationToken cancellationToken = default)
        {
            lock (_sync)
            {
                return Task.FromResult(new GallerySnapshot(
                    _photos.Where(p => p.RoomId == roomId).OrderBy(p => p.DisplayOrder).ToList(),
                    _versions.GetValueOrDefault(roomId),
                    _minStd.GetValueOrDefault(roomId),
                    LegacyUrlsMerged: _versions.ContainsKey(roomId),
                    PendingReplaceSyncId: _reservations.GetValueOrDefault(roomId),
                    LastAppliedReplaceSyncId: _lastAppliedReplaceSyncIds.GetValueOrDefault(roomId)));
            }
        }

        public Task<GallerySnapshot> ApplyPublicationGuardAsync(string roomId, int minStandardPhotosRequired, IReadOnlyList<RoomPhoto>? legacySeedPhotos = null, string? requestedCoverPhotoId = null, CancellationToken cancellationToken = default)
        {
            if (GuardError is not null) throw GuardError;
            lock (_sync)
            {
                if (minStandardPhotosRequired <= 0 &&
                    legacySeedPhotos is null &&
                    string.IsNullOrWhiteSpace(requestedCoverPhotoId) &&
                    _reservations.TryGetValue(roomId, out var activeSyncId))
                {
                    _minStd[roomId] = 0;
                    var existingWhileReserved = _photos.Where(p => p.RoomId == roomId).OrderBy(p => p.DisplayOrder).ToList();
                    return Task.FromResult(new GallerySnapshot(
                        existingWhileReserved,
                        _versions.GetValueOrDefault(roomId),
                        0,
                        LegacyUrlsMerged: _versions.ContainsKey(roomId),
                        PendingReplaceSyncId: activeSyncId,
                        LastAppliedReplaceSyncId: _lastAppliedReplaceSyncIds.GetValueOrDefault(roomId)));
                }

                EnsureNotReserved(roomId);
                SeedLegacyIfEmpty(roomId, legacySeedPhotos);
                var existing = _photos.Where(p => p.RoomId == roomId).OrderBy(p => p.DisplayOrder).ToList();
                if (minStandardPhotosRequired > 0 && existing.Count(p => !p.Is360) < minStandardPhotosRequired)
                {
                    throw new InvalidRoomPhotoException($"At least {minStandardPhotosRequired} standard photos are required.");
                }
                if (!string.IsNullOrWhiteSpace(requestedCoverPhotoId))
                {
                    var target = existing.FirstOrDefault(p => p.Id == requestedCoverPhotoId) ?? throw new RoomPhotoNotFoundException("Not found.");
                    if (target.Is360) throw new InvalidRoomPhotoException("360 cannot be cover.");
                    foreach (var p in existing) p.SetAsCover(p.Id == requestedCoverPhotoId);
                }
                _minStd[roomId] = minStandardPhotosRequired;
                _versions[roomId] = _versions.GetValueOrDefault(roomId) + 1;
                return Task.FromResult(new GallerySnapshot(
                    existing,
                    _versions[roomId],
                    minStandardPhotosRequired,
                    LegacyUrlsMerged: true,
                    LastAppliedReplaceSyncId: _lastAppliedReplaceSyncIds.GetValueOrDefault(roomId)));
            }
        }

        public Task ReserveGalleryReplaceAsync(string roomId, long expectedStateVersion, Guid reservationSyncId, CancellationToken cancellationToken = default)
        {
            if (ReserveError is not null) throw ReserveError;
            lock (_sync)
            {
                var currentVersion = _versions.GetValueOrDefault(roomId);
                if (currentVersion != expectedStateVersion)
                {
                    throw new ConcurrencyConflictException($"Gallery version conflict: expected {expectedStateVersion}, actual {currentVersion}.");
                }

                var syncKey = reservationSyncId.ToString("D");
                EnsureNotReserved(roomId, syncKey);
                _reservations[roomId] = syncKey;
            }
            return Task.CompletedTask;
        }

        public Task ReleaseGalleryReplaceReservationAsync(string roomId, Guid reservationSyncId, CancellationToken cancellationToken = default)
        {
            lock (_sync)
            {
                if (_reservations.TryGetValue(roomId, out var current) &&
                    string.Equals(current, reservationSyncId.ToString("D"), StringComparison.Ordinal))
                {
                    _reservations.Remove(roomId);
                }
            }
            return Task.CompletedTask;
        }

        public Task<GallerySnapshot> ReplaceGallerySnapshotAsync(string roomId, IReadOnlyList<RoomPhoto> photos, int minStandardPhotosRequired, CancellationToken cancellationToken = default) =>
            ReplaceGallerySnapshotAsync(roomId, photos, minStandardPhotosRequired, expectedStateVersion: null, reservationSyncId: null, cancellationToken);

        public Task<GallerySnapshot> ReplaceGallerySnapshotAsync(string roomId, IReadOnlyList<RoomPhoto> photos, int minStandardPhotosRequired, long? expectedStateVersion, CancellationToken cancellationToken = default) =>
            ReplaceGallerySnapshotAsync(roomId, photos, minStandardPhotosRequired, expectedStateVersion, reservationSyncId: null, cancellationToken);

        public async Task<GallerySnapshot> ReplaceGallerySnapshotAsync(string roomId, IReadOnlyList<RoomPhoto> photos, int minStandardPhotosRequired, long? expectedStateVersion, Guid? reservationSyncId, CancellationToken cancellationToken = default)
        {
            var beforeHook = OnBeforeReplaceAsync;
            if (beforeHook is not null)
            {
                await beforeHook();
            }

            if (ReplaceError is not null) throw ReplaceError;
            GallerySnapshot result;
            lock (_sync)
            {
                var allowedSync = reservationSyncId?.ToString("D");
                EnsureNotReserved(roomId, allowedSync);
                var currentVersion = _versions.GetValueOrDefault(roomId);
                if (expectedStateVersion.HasValue && currentVersion != expectedStateVersion.Value)
                {
                    throw new ConcurrencyConflictException($"Gallery version conflict: expected {expectedStateVersion.Value}, actual {currentVersion}.");
                }
                _photos.RemoveAll(p => p.RoomId == roomId);
                _photos.AddRange(photos);
                _minStd[roomId] = minStandardPhotosRequired;
                _versions[roomId] = currentVersion + 1;
                _reservations.Remove(roomId);
                if (allowedSync is not null)
                {
                    _lastAppliedReplaceSyncIds[roomId] = allowedSync;
                }
                result = new GallerySnapshot(
                    photos,
                    _versions[roomId],
                    minStandardPhotosRequired,
                    LegacyUrlsMerged: true,
                    PendingReplaceSyncId: null,
                    LastAppliedReplaceSyncId: _lastAppliedReplaceSyncIds.GetValueOrDefault(roomId));
            }
            OnAfterReplaceSuccess?.Invoke();
            return result;
        }

        private void EnsureNotReserved(string roomId, string? allowedSyncId = null)
        {
            if (_reservations.TryGetValue(roomId, out var existing) &&
                (allowedSyncId is null || !string.Equals(existing, allowedSyncId, StringComparison.Ordinal)))
            {
                throw new ConcurrencyConflictException("Gallery is currently reserved by another listing operation.");
            }
        }

        private void SeedLegacyIfEmpty(string roomId, IReadOnlyList<RoomPhoto>? legacySeed)
        {
            if (!_versions.ContainsKey(roomId) && !_photos.Any(p => p.RoomId == roomId) && legacySeed is { Count: > 0 })
            {
                _photos.AddRange(legacySeed);
                _versions[roomId] = 1;
            }
        }
    }

    private sealed class TestListingImageStorage : IListingImageStorageService
    {
        private readonly object _sync = new();
        public List<string> StoredUrls { get; } = [];
        public List<string> DeletedUrls { get; } = [];
        public Func<Task>? OnBeforeStoreAsync { get; set; }

        public bool OwnsUrl(string imageUrl) =>
            imageUrl.StartsWith("https://listing-images.test/", StringComparison.Ordinal);

        public async Task<string> StoreAsync(Guid ownerId, string listingId, Stream content, string fileName, string contentType, long length, CancellationToken cancellationToken = default)
        {
            var hook = OnBeforeStoreAsync;
            if (hook is not null) await hook();
            var url = $"https://listing-images.test/{ownerId:D}/{listingId}/{Guid.NewGuid():N}.png";
            lock (_sync) StoredUrls.Add(url);
            return url;
        }

        public Task DeleteAsync(string imageUrl, CancellationToken cancellationToken = default)
        {
            lock (_sync) DeletedUrls.Add(imageUrl);
            return Task.CompletedTask;
        }
    }

    private sealed class TestPhotoStorage : IRoomPhotoStorageService
    {
        public List<string> DeletedKeys { get; } = [];
        public Func<Task>? OnUploadAsync { get; set; }

        public async Task<StoredPhotoResult> UploadAsync(string roomId, string photoId, ProcessedImageResult processedImage, CancellationToken cancellationToken = default)
        {
            if (OnUploadAsync is not null) await OnUploadAsync();
            var key = $"rooms/{roomId}/{photoId}.jpg";
            var thumb = $"rooms/{roomId}/{photoId}_thumb.jpg";
            return new StoredPhotoResult($"https://r2.test/{key}", $"https://r2.test/{thumb}", key, thumb);
        }

        public Task DeleteAsync(string objectKey, string thumbnailObjectKey, CancellationToken cancellationToken = default)
        {
            DeletedKeys.Add(objectKey);
            DeletedKeys.Add(thumbnailObjectKey);
            return Task.CompletedTask;
        }
    }

    private sealed class TestCompression : IImageCompressionService
    {
        public Task<ProcessedImageResult> ProcessAsync(byte[] rawBytes, string declaredContentType, bool is360, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ProcessedImageResult([0xFF, 0xD8, 0xFF], [0xFF, 0xD8, 0xFF], "image/jpeg", ".jpg", is360 ? 4096 : 1920, is360 ? 2048 : 1080));
    }

    private sealed class TestVisibilityWriter : IRoomListingVisibilityWriter
    {
        public Exception? PublishError { get; set; }
        public List<Room> PublishedRooms { get; } = [];
        public List<string> HiddenRoomIds { get; } = [];

        public Task<IReadOnlyList<string>> HideAsync(string roomId, CancellationToken cancellationToken = default)
        {
            HiddenRoomIds.Add(roomId);
            return Task.FromResult<IReadOnlyList<string>>(["campus-ictu"]);
        }

        public Task<IReadOnlyList<string>> PublishAsync(Room room, Guid? syncId = null, CancellationToken cancellationToken = default)
        {
            if (PublishError is not null) throw PublishError;
            PublishedRooms.Add(room);
            return Task.FromResult<IReadOnlyList<string>>([room.CampusId]);
        }
    }

    private sealed class TestCacheInvalidator : IRoomListingCacheInvalidator
    {
        public List<string> InvalidatedCampuses { get; } = [];
        public Task InvalidateCampusAsync(string campusId, CancellationToken cancellationToken = default)
        {
            InvalidatedCampuses.Add(campusId);
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryTestFavouriteRepository : IFavouriteRepository
    {
        private readonly List<FavouriteRoom> _items = [];

        public Task<FavouriteRoom?> GetByUserAndRoomIdAsync(Guid userId, string roomId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.FirstOrDefault(f => f.UserId == userId && string.Equals(f.RoomId, roomId, StringComparison.OrdinalIgnoreCase)));

        public Task<IReadOnlyList<FavouriteRoom>> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<FavouriteRoom>>(_items.Where(f => f.UserId == userId).ToList());

        public Task<int> CountByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.Count(f => f.UserId == userId));

        public Task<(FavouriteRoom Favourite, bool WasCreated)> AddIfNotExistsAsync(FavouriteRoom favourite, CancellationToken cancellationToken = default)
        {
            var existing = _items.FirstOrDefault(f => f.UserId == favourite.UserId && string.Equals(f.RoomId, favourite.RoomId, StringComparison.OrdinalIgnoreCase));
            if (existing is not null) return Task.FromResult((existing, false));
            _items.Add(favourite);
            return Task.FromResult((favourite, true));
        }

        public Task<(FavouriteRoom? Favourite, FavouriteAddStatus Status)> TryAddWithQuotaAsync(FavouriteRoom favourite, int maxQuota, CancellationToken cancellationToken = default)
        {
            var existing = _items.FirstOrDefault(f => f.UserId == favourite.UserId && string.Equals(f.RoomId, favourite.RoomId, StringComparison.OrdinalIgnoreCase));
            if (existing is not null) return Task.FromResult<(FavouriteRoom?, FavouriteAddStatus)>((existing, FavouriteAddStatus.AlreadyExists));
            if (_items.Count(f => f.UserId == favourite.UserId) >= maxQuota) return Task.FromResult<(FavouriteRoom?, FavouriteAddStatus)>((null, FavouriteAddStatus.QuotaExceeded));
            _items.Add(favourite);
            return Task.FromResult<(FavouriteRoom?, FavouriteAddStatus)>((favourite, FavouriteAddStatus.Created));
        }

        public Task RemoveAsync(Guid userId, string roomId, CancellationToken cancellationToken = default)
        {
            _items.RemoveAll(f => f.UserId == userId && string.Equals(f.RoomId, roomId, StringComparison.OrdinalIgnoreCase));
            return Task.CompletedTask;
        }
    }
}
