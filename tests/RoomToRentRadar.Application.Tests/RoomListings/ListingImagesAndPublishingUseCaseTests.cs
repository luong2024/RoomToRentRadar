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
        public int Count => _rooms.Count;

        public Task<Room> CreateAsync(Room room, CancellationToken cancellationToken = default)
        {
            room.ConcurrencyToken ??= Guid.NewGuid().ToString("N");
            _rooms[room.Id] = room;
            return Task.FromResult(room);
        }

        public Task UpdateAsync(Room room, GeoLocation? locationUpdate = null, CancellationToken cancellationToken = default)
        {
            if (locationUpdate is { } loc) room.SetLocation(loc);
            room.ConcurrencyToken = Guid.NewGuid().ToString("N");
            room.PendingSyncId = Guid.NewGuid();
            _rooms[room.Id] = room;
            return Task.CompletedTask;
        }

        public Task<Room?> GetByIdAsync(string id, CancellationToken cancellationToken = default) =>
            Task.FromResult(_rooms.GetValueOrDefault(id));

        public Task<IReadOnlyList<Room>> GetByIdsAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Room>>(ids.Select(id => _rooms.GetValueOrDefault(id)).Where(r => r is not null).Cast<Room>().ToList());

        public Task<bool> AssignLandlordAsync(string roomId, Guid landlordId, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<IReadOnlyList<Room>> GetSimilarRoomsAsync(string roomId, decimal price, double area, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Room>>([]);

        public Task<(IReadOnlyList<Room> Items, int TotalCount)> SearchAsync(SearchRoomsQuery query, CancellationToken ct = default) =>
            Task.FromResult<(IReadOnlyList<Room>, int)>((_rooms.Values.Where(r => r.IsDisplayable).ToList(), _rooms.Values.Count(r => r.IsDisplayable)));
    }

    private sealed class InMemoryTestPhotoRepository : IRoomPhotoRepository
    {
        private readonly List<RoomPhoto> _photos = [];
        private readonly Dictionary<string, long> _versions = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _minStd = new(StringComparer.Ordinal);

        public void Seed(RoomPhoto photo)
        {
            _photos.Add(photo);
            _versions[photo.RoomId] = _versions.GetValueOrDefault(photo.RoomId) + 1;
        }

        public Task<IReadOnlyList<RoomPhoto>> GetByRoomIdAsync(string roomId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RoomPhoto>>(_photos.Where(p => p.RoomId == roomId).OrderBy(p => p.DisplayOrder).ToList());

        public Task<RoomPhoto?> GetByIdAsync(string roomId, string photoId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_photos.FirstOrDefault(p => p.RoomId == roomId && p.Id == photoId));

        public Task<int> CountByRoomIdAsync(string roomId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_photos.Count(p => p.RoomId == roomId));

        public Task AddAsync(RoomPhoto photo, CancellationToken cancellationToken = default)
        {
            Seed(photo);
            return Task.CompletedTask;
        }

        public Task<RoomPhoto> AddWithinQuotaAsync(string roomId, int maxPhotosPerRoom, bool requestCover, Func<int, bool, RoomPhoto> photoFactory, CancellationToken cancellationToken = default) =>
            AddWithinQuotaAsync(roomId, new RoomPhotoUploadPolicy(MaxTotalPhotos: maxPhotosPerRoom), requestCover, photoFactory, cancellationToken);

        public Task<RoomPhoto> AddWithinQuotaAsync(string roomId, RoomPhotoUploadPolicy policy, bool requestCover, Func<int, bool, RoomPhoto> photoFactory, CancellationToken cancellationToken = default)
        {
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
            Seed(created);
            return Task.FromResult(created);
        }

        public Task<IReadOnlyList<RoomPhoto>> ReorderAsync(string roomId, IReadOnlyList<string> orderedPhotoIds, string? coverPhotoId, CancellationToken cancellationToken = default) =>
            ReorderAsync(roomId, orderedPhotoIds, coverPhotoId, null, cancellationToken);

        public Task<IReadOnlyList<RoomPhoto>> ReorderAsync(string roomId, IReadOnlyList<string> orderedPhotoIds, string? coverPhotoId, IReadOnlyList<RoomPhoto>? legacySeedPhotos, CancellationToken cancellationToken = default)
        {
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

        public Task<RoomPhoto?> MarkPendingDeletionAsync(string roomId, string photoId, CancellationToken cancellationToken = default) =>
            MarkPendingDeletionAsync(roomId, photoId, 0, null, cancellationToken);

        public Task<RoomPhoto?> MarkPendingDeletionAsync(string roomId, string photoId, int minStandardPhotosRequired, IReadOnlyList<RoomPhoto>? legacySeedPhotos = null, CancellationToken cancellationToken = default)
        {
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

        public Task<IReadOnlyList<RoomPhoto>> GetPendingDeletionAsync(string roomId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RoomPhoto>>([]);

        public Task UpdateAsync(RoomPhoto photo, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task DeleteAsync(string roomId, string photoId, CancellationToken cancellationToken = default)
        {
            _photos.RemoveAll(p => p.RoomId == roomId && p.Id == photoId);
            return Task.CompletedTask;
        }

        public Task<GallerySnapshot> GetGallerySnapshotAsync(string roomId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GallerySnapshot(
                _photos.Where(p => p.RoomId == roomId).OrderBy(p => p.DisplayOrder).ToList(),
                _versions.GetValueOrDefault(roomId),
                _minStd.GetValueOrDefault(roomId)));

        public Task<GallerySnapshot> ApplyPublicationGuardAsync(string roomId, int minStandardPhotosRequired, IReadOnlyList<RoomPhoto>? legacySeedPhotos = null, string? requestedCoverPhotoId = null, CancellationToken cancellationToken = default)
        {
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
            return Task.FromResult(new GallerySnapshot(existing, _versions[roomId], minStandardPhotosRequired));
        }

        public Task<GallerySnapshot> ReplaceGallerySnapshotAsync(string roomId, IReadOnlyList<RoomPhoto> photos, int minStandardPhotosRequired, CancellationToken cancellationToken = default)
        {
            _photos.RemoveAll(p => p.RoomId == roomId);
            _photos.AddRange(photos);
            _minStd[roomId] = minStandardPhotosRequired;
            _versions[roomId] = _versions.GetValueOrDefault(roomId) + 1;
            return Task.FromResult(new GallerySnapshot(photos, _versions[roomId], minStandardPhotosRequired));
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
        public List<string> StoredUrls { get; } = [];
        public List<string> DeletedUrls { get; } = [];

        public bool OwnsUrl(string imageUrl) =>
            imageUrl.StartsWith("https://listing-images.test/", StringComparison.Ordinal);

        public Task<string> StoreAsync(Guid ownerId, string listingId, Stream content, string fileName, string contentType, long length, CancellationToken cancellationToken = default)
        {
            var url = $"https://listing-images.test/{ownerId:D}/{listingId}/{Guid.NewGuid():N}.png";
            StoredUrls.Add(url);
            return Task.FromResult(url);
        }

        public Task DeleteAsync(string imageUrl, CancellationToken cancellationToken = default)
        {
            DeletedUrls.Add(imageUrl);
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
