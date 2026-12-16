namespace RoomToRentRadar.Application.Tests.RoomListings;

using RoomToRentRadar.Application.Common;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.RoomListings;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using RoomStatus = RoomToRentRadar.Domain.Entities.RoomStatus;
using ListingRoomStatus = RoomToRentRadar.Domain.Enums.RoomStatus;
using VerificationStatus = RoomToRentRadar.Domain.Enums.VerificationStatus;

public sealed class ListingUseCasesTests
{
    private static readonly Guid OwnerId = Guid.Parse("c95a1a7d-9727-4db3-a2a4-637c99c8dba6");
    private FakeRoomRepository _repository = null!;
    private FakeImageStorage _storage = null!;
    private FakeRoomListingRepository _listingRepository = null!;
    private FakeCacheInvalidator _cacheInvalidator = null!;
    private ExtendedListingUseCasesTests.StubAdministrativeCatalog _catalog = null!;
    private UpdateListingUseCase _updateListing = null!;

    [SetUp]
    public void SetUp()
    {
        _repository = new FakeRoomRepository();
        _storage = new FakeImageStorage();
        _listingRepository = new FakeRoomListingRepository();
        _cacheInvalidator = new FakeCacheInvalidator();
        _catalog = new ExtendedListingUseCasesTests.StubAdministrativeCatalog();
        _updateListing = new UpdateListingUseCase(_repository, _storage, _listingRepository, _cacheInvalidator, _catalog);
    }

    [Test]
    public async Task CreateListing_ValidRequest_SetsTrustedOwnerAndPublishesDirectlyWithoutVerification()
    {
        var result = await new CreateListingUseCase(_repository, _storage, _catalog).ExecuteAsync(OwnerId, ValidRequest(3));
        var created = await _repository.GetByIdAsync(result.ListingId);

        Assert.Multiple(() =>
        {
            Assert.That(created, Is.Not.Null);
            Assert.That(created!.LandlordId, Is.EqualTo(OwnerId));
            Assert.That(created.Status, Is.EqualTo(RoomStatus.Available));
            Assert.That(created.IsPublished, Is.True);
            Assert.That(created.IsVerified, Is.False);
            Assert.That(created.IsDisplayable, Is.True);
            Assert.That(created.Deposit, Is.Zero);
            Assert.That(created.ImageUrls, Has.Count.EqualTo(3));
        });
    }

    [Test]
    public async Task CreateListing_WithCoordinates_PersistsValidatedPairAndPublishesDirectly()
    {
        var result = await new CreateListingUseCase(_repository, _storage, _catalog).ExecuteAsync(
            OwnerId, ValidRequest(3) with { Latitude = 21.5944123456789, Longitude = 105.8482123456789 });

        var room = await _repository.GetByIdAsync(result.ListingId);
        Assert.Multiple(() =>
        {
            Assert.That(result.Location, Is.EqualTo(new GeoLocation(21.5944123456789, 105.8482123456789)));
            Assert.That(room!.GetLocation(), Is.EqualTo(result.Location));
            Assert.That(room.Status, Is.EqualTo(RoomStatus.Available));
            Assert.That(room.IsPublished, Is.True);
            Assert.That(room.IsVerified, Is.False);
        });
    }

    [TestCase(null, 105.8)]
    [TestCase(90.0001, 105.8)]
    [TestCase(21.5, -180.0001)]
    [TestCase(double.NaN, 105.8)]
    [TestCase(21.5, double.PositiveInfinity)]
    public async Task InvalidCoordinates_RejectCreateAndUpdateBeforeUploadOrMutation(double? latitude, double? longitude)
    {
        var room = ExistingListing(OwnerId, ["one", "two", "three"]);
        room.SetLocation(new GeoLocation(21.5, 105.8));
        await _repository.CreateAsync(room);
        var request = ValidRequest(3) with { Latitude = latitude, Longitude = longitude };

        var createError = Assert.ThrowsAsync<RequestValidationException>(
            () => new CreateListingUseCase(_repository, _storage, _catalog).ExecuteAsync(OwnerId, request));
        var updateError = Assert.ThrowsAsync<RequestValidationException>(
            () => _updateListing.ExecuteAsync(OwnerId, room.Id, request));
        var saved = await _repository.GetByIdAsync(room.Id);
        Assert.Multiple(() =>
        {
            Assert.That(createError!.Errors.ContainsKey("coordinates"), Is.True);
            Assert.That(updateError!.Errors.ContainsKey("coordinates"), Is.True);
            Assert.That(_storage.StoredUrls, Is.Empty);
            Assert.That(_repository.Rooms, Has.Count.EqualTo(1));
            Assert.That(saved!.Title, Is.EqualTo("Original title"));
            Assert.That(saved.GetLocation(), Is.EqualTo(new GeoLocation(21.5, 105.8)));
        });
    }

    [Test]
    public async Task GetListingCoordinates_UsesPersistedOwnerAndReadsPendingListing()
    {
        var room = ExistingListing(OwnerId, ["one", "two", "three"]);
        room.SetLocation(new GeoLocation(0, 0));
        await _repository.CreateAsync(room);
        var useCase = new GetListingCoordinatesUseCase(_repository);

        var result = await useCase.ExecuteAsync(OwnerId, room.Id);
        Assert.Multiple(() =>
        {
            Assert.That(result.ListingId, Is.EqualTo(room.Id));
            Assert.That(result.Location, Is.EqualTo(new GeoLocation(0, 0)));
            Assert.ThrowsAsync<NotFoundException>(() => useCase.ExecuteAsync(Guid.NewGuid(), room.Id));
            Assert.ThrowsAsync<NotFoundException>(() => useCase.ExecuteAsync(OwnerId, "missing"));
        });
    }

    [Test]
    public async Task CreateListing_MoreThanThreePhotos_PersistsAllValidPhotos()
    {
        var result = await new CreateListingUseCase(_repository, _storage, _catalog).ExecuteAsync(OwnerId, ValidRequest(5));

        Assert.That((await _repository.GetByIdAsync(result.ListingId))!.ImageUrls, Has.Count.EqualTo(5));
    }

    [Test]
    public void CreateListing_PartialImageStorageFailure_CleansUploadedFilesAndDoesNotPersistListing()
    {
        _storage.FailOnStoreCall = 2;

        Assert.ThrowsAsync<IOException>(async () =>
            await new CreateListingUseCase(_repository, _storage, _catalog).ExecuteAsync(OwnerId, ValidRequest(3)));

        Assert.Multiple(() =>
        {
            Assert.That(_storage.StoredUrls, Has.Count.EqualTo(1));
            Assert.That(_storage.DeletedUrls, Is.EqualTo(_storage.StoredUrls));
            Assert.That(_repository.Rooms, Is.Empty);
        });
    }

    [TestCase("title")]
    [TestCase("streetAddress")]
    [TestCase("monthlyRentVnd")]
    [TestCase("depositVnd")]
    [TestCase("areaM2")]
    [TestCase("roomType")]
    public void CreateListing_MissingRequiredField_ReturnsFieldValidationError(string field)
    {
        var request = ValidRequest(3);
        request = field switch
        {
            "title" => request with { Title = "  " },
            "streetAddress" => request with { Address = null, StreetAddress = OptionalField<string?>.ExplicitNull },
            "monthlyRentVnd" => request with { MonthlyRentVnd = 0 },
            "depositVnd" => request with { DepositVnd = -1 },
            "areaM2" => request with { AreaM2 = 0 },
            _ => request with { RoomType = "unknown" }
        };

        var exception = Assert.ThrowsAsync<RequestValidationException>(async () =>
            await new CreateListingUseCase(_repository, _storage, _catalog).ExecuteAsync(OwnerId, request));
        Assert.That(exception!.Errors.ContainsKey(field), Is.True);
        Assert.That(_storage.StoredUrls, Is.Empty);
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public void CreateListing_FewerThanThreePhotos_IsRejectedBeforeStorage(int count)
    {
        Assert.ThrowsAsync<RequestValidationException>(async () =>
            await new CreateListingUseCase(_repository, _storage, _catalog).ExecuteAsync(OwnerId, ValidRequest(count)));
        Assert.That(_storage.StoredUrls, Is.Empty);
    }

    [Test]
    public void CreateListing_MoreThanTwelvePhotos_IsRejectedBeforeStorage()
    {
        Assert.ThrowsAsync<RequestValidationException>(async () =>
            await new CreateListingUseCase(_repository, _storage, _catalog).ExecuteAsync(OwnerId, ValidRequest(ListingPhotoLimits.MaxCount + 1)));
        Assert.That(_storage.StoredUrls, Is.Empty);
    }

    [Test]
    public async Task UpdateListing_ValidOwnerRetainsExistingImagesAndAddsPhoto()
    {
        var listing = ExistingListing(OwnerId, ["one", "two", "three"]);
        listing.ConcurrencyToken = "etag-before-upload";
        await _repository.CreateAsync(listing);
        var request = ValidRequest(1) with { ImageUrlsToRetain = ["one", "two"] };

        var result = await _updateListing.ExecuteAsync(OwnerId, listing.Id, request);
        var updated = await _repository.GetByIdAsync(listing.Id);

        Assert.Multiple(() =>
        {
            Assert.That(result.ImageUrls, Has.Count.EqualTo(3));
            Assert.That(result.ImageUrls, Does.Contain("one"));
            Assert.That(updated!.Title, Is.EqualTo("Updated title"));
            Assert.That(updated.Status, Is.EqualTo(RoomStatus.Pending));
            Assert.That(updated.IsVerified, Is.False);
            Assert.That(updated.ConcurrencyToken, Is.EqualTo("etag-before-upload"));
            Assert.That(_storage.DeletedUrls, Is.EqualTo(new[] { "three" }));
        });
    }

    [Test]
    public async Task UpdateListing_WhenRetainImageFieldIsOmitted_KeepsExistingGallery()
    {
        var listing = ExistingListing(OwnerId, ["one", "two", "three"]);
        await _repository.CreateAsync(listing);

        var result = await _updateListing.ExecuteAsync(
            OwnerId, listing.Id, ValidRequest(0));

        Assert.Multiple(() =>
        {
            Assert.That(result.ImageUrls, Is.EqualTo(new[] { "one", "two", "three" }));
            Assert.That(_storage.StoredUrls, Is.Empty);
            Assert.That(_storage.DeletedUrls, Is.Empty);
        });
    }

    [Test]
    public async Task UpdateListing_FinalGalleryAboveTwenty_IsRejectedBeforeStorage()
    {
        var listing = ExistingListing(OwnerId, Enumerable.Range(0, 20).Select(i => $"image-{i}").ToList());
        await _repository.CreateAsync(listing);

        Assert.ThrowsAsync<RequestValidationException>(async () =>
            await _updateListing.ExecuteAsync(
                OwnerId, listing.Id, ValidRequest(1) with { ImageUrlsToRetain = listing.ImageUrls }));
        Assert.That(_storage.StoredUrls, Is.Empty);
    }

    [Test]
    public async Task UpdateListing_AnotherLandlordCannotModifyListing()
    {
        var listing = ExistingListing(OwnerId, ["one", "two", "three"]);
        await _repository.CreateAsync(listing);

        Assert.ThrowsAsync<NotFoundException>(async () =>
            await _updateListing.ExecuteAsync(Guid.NewGuid(), listing.Id, ValidRequest(0)));
        Assert.That(_storage.StoredUrls, Is.Empty);
    }

    [Test]
    public async Task UpdateListing_FinalGalleryBelowThree_IsRejectedWithoutChangingListing()
    {
        var listing = ExistingListing(OwnerId, ["one", "two", "three"]);
        await _repository.CreateAsync(listing);
        var request = ValidRequest(0) with { ImageUrlsToRetain = ["one", "two"] };

        Assert.ThrowsAsync<RequestValidationException>(async () =>
            await _updateListing.ExecuteAsync(OwnerId, listing.Id, request));
        var unchanged = await _repository.GetByIdAsync(listing.Id);
        Assert.That(unchanged!.ImageUrls, Is.EqualTo(new[] { "one", "two", "three" }));
    }

    [Test]
    public async Task UpdateListing_CannotAttachImageFromAnotherListing()
    {
        var listing = ExistingListing(OwnerId, ["one", "two", "three"]);
        await _repository.CreateAsync(listing);

        Assert.ThrowsAsync<RequestValidationException>(async () =>
            await _updateListing.ExecuteAsync(OwnerId, listing.Id,
                ValidRequest(0) with { ImageUrlsToRetain = ["https://other-owner.test/private.png"] }));
        Assert.That(_storage.StoredUrls, Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task UpdateListing_SaveFailureCleansNewImagesAndPreservesExistingData(bool concurrencyConflict)
    {
        var listing = ExistingListing(OwnerId, ["one", "two", "three"]);
        await _repository.CreateAsync(listing);
        var projection = CreatePublicProjection(listing.Id);
        await _listingRepository.AddAsync(projection);
        _repository.UpdateError = concurrencyConflict
            ? new ConcurrencyConflictException("Listing was changed.")
            : new InvalidOperationException("Persistence failed.");

        Assert.ThrowsAsync(_repository.UpdateError.GetType(), async () =>
            await _updateListing.ExecuteAsync(OwnerId, listing.Id,
                ValidRequest(1) with { ImageUrlsToRetain = ["one", "two", "three"] }));

        var persisted = await _repository.GetByIdAsync(listing.Id);
        Assert.Multiple(() =>
        {
            Assert.That(persisted!.Title, Is.EqualTo("Original title"));
            Assert.That(persisted.ImageUrls, Is.EqualTo(new[] { "one", "two", "three" }));
            Assert.That(_storage.StoredUrls, Has.Count.EqualTo(1));
            Assert.That(_storage.DeletedUrls, Is.EqualTo(_storage.StoredUrls));
            Assert.That(projection.IsDisplayable, Is.True);
            Assert.That(_cacheInvalidator.CampusIds, Is.Empty);
        });
    }

    [Test]
    public async Task UpdateListing_WithMultiplePublicProjections_KeepsPublishedResetsVerificationAndInvalidatesEveryCampus()
    {
        var listing = ExistingListing(OwnerId, ["one", "two", "three"]);
        listing.Status = RoomStatus.Available;
        listing.IsVerified = true;
        listing.SetLocation(new GeoLocation(21.5944, 105.8482));
        await _repository.CreateAsync(listing);
        var first = CreatePublicProjection(listing.Id, "campus-ictu");
        var second = CreatePublicProjection(listing.Id, "campus-second");
        await _listingRepository.AddAsync(first);
        await _listingRepository.AddAsync(second);

        await _updateListing.ExecuteAsync(OwnerId, listing.Id, ValidRequest(0) with { Latitude = 21.5944, Longitude = 105.8482 });

        var updated = await _repository.GetByIdAsync(listing.Id);
        Assert.Multiple(() =>
        {
            Assert.That(updated!.Status, Is.EqualTo(RoomStatus.Available));
            Assert.That(updated.IsPublished, Is.True);
            Assert.That(updated.IsVerified, Is.False);
            Assert.That(first.IsDisplayable, Is.True);
            Assert.That(_cacheInvalidator.CampusIds, Is.EquivalentTo(new[] { "campus-ictu", "campus-second" }));
        });
    }

    [Test]
    public async Task UnpublishListing_WithMultiplePublicProjections_HidesAndInvalidatesEveryCampus()
    {
        var listing = ExistingListing(OwnerId, ["one", "two", "three"]);
        listing.Status = RoomStatus.Available;
        listing.IsVerified = true;
        listing.IsPublished = true;
        await _repository.CreateAsync(listing);
        var first = CreatePublicProjection(listing.Id, "campus-ictu");
        var second = CreatePublicProjection(listing.Id, "campus-second");
        await _listingRepository.AddAsync(first);
        await _listingRepository.AddAsync(second);
        var unpublish = new UnpublishListingUseCase(_repository, _listingRepository, _cacheInvalidator);

        await unpublish.ExecuteAsync(OwnerId, listing.Id);

        Assert.Multiple(() =>
        {
            Assert.That(new[] { first.Status, second.Status }, Is.All.EqualTo(ListingRoomStatus.Hidden));
            Assert.That(new[] { first.VerificationStatus, second.VerificationStatus }, Is.All.EqualTo(VerificationStatus.Unverified));
            Assert.That(_cacheInvalidator.CampusIds, Is.EquivalentTo(new[] { "campus-ictu", "campus-second" }));
        });
    }

    [Test]
    public async Task UpdateListing_VisibilityFailureAfterSave_PreservesGalleryAndCoordinatesOnRetry()
    {
        var listing = ExistingListing(OwnerId, ["one", "two", "three"]);
        listing.Status = RoomStatus.Available;
        listing.IsVerified = true;
        await _repository.CreateAsync(listing);
        var projection = CreatePublicProjection(listing.Id);
        await _listingRepository.AddAsync(projection);
        _listingRepository.PublishError = new IOException("Projection storage unavailable.");

        var location = new GeoLocation(21.5944, 105.8482);
        var update = ValidRequest(3) with { ImageUrlsToRetain = [], Latitude = location.Latitude, Longitude = location.Longitude };
        var syncEx = Assert.ThrowsAsync<ListingPublicationSyncException>(() => _updateListing.ExecuteAsync(OwnerId, listing.Id, update));

        var saved = await _repository.GetByIdAsync(listing.Id);
        Assert.Multiple(() =>
        {
            Assert.That(syncEx!.InnerException, Is.InstanceOf<IOException>());
            Assert.That(saved!.Status, Is.EqualTo(RoomStatus.Available));
            Assert.That(saved.IsPublished, Is.True);
            Assert.That(saved.IsVerified, Is.False);
            Assert.That(saved.ImageUrls, Is.EqualTo(_storage.StoredUrls));
            Assert.That(saved.GetLocation(), Is.EqualTo(location));
            Assert.That(saved.ImageUrls, Has.Count.EqualTo(3));
            Assert.That(_storage.DeletedUrls, Is.Empty);
        });

        _listingRepository.PublishError = null;
        var retried = await _updateListing.ExecuteAsync(
            OwnerId,
            listing.Id,
            ValidRequest(0) with
            {
                Latitude = null,
                Longitude = null,
                ProvinceCode = default,
                WardCode = default,
                StreetAddress = default
            });
        Assert.Multiple(() =>
        {
            Assert.That(projection.IsDisplayable, Is.True);
            Assert.That(retried.ImageUrls, Is.EqualTo(saved!.ImageUrls));
            Assert.That(retried.Location, Is.EqualTo(location));
            Assert.That(_cacheInvalidator.CampusIds, Is.EqualTo(new[] { projection.CampusId }));
        });
    }

    [Test]
    public async Task UnpublishListing_OwnerCanUnpublishRepeatedlyAndDataIsPreserved()
    {
        var listing = ExistingListing(OwnerId, ["one", "two", "three"]);
        listing.Status = RoomStatus.Available;
        listing.IsVerified = true;
        await _repository.CreateAsync(listing);
        var publicProjection = CreatePublicProjection(listing.Id);
        await _listingRepository.AddAsync(publicProjection);
        var useCase = new UnpublishListingUseCase(_repository, _listingRepository, _cacheInvalidator);

        await useCase.ExecuteAsync(OwnerId, listing.Id);
        await useCase.ExecuteAsync(OwnerId, listing.Id);
        var saved = await _repository.GetByIdAsync(listing.Id);

        Assert.Multiple(() =>
        {
            Assert.That(saved!.Status, Is.EqualTo(RoomStatus.Pending));
            Assert.That(saved.IsVerified, Is.False);
            Assert.That(saved.ImageUrls, Is.EqualTo(new[] { "one", "two", "three" }));
            Assert.That(saved.Title, Is.EqualTo("Original title"));
            Assert.That(publicProjection.Status, Is.EqualTo(ListingRoomStatus.Hidden));
            Assert.That(publicProjection.VerificationStatus, Is.EqualTo(VerificationStatus.Unverified));
            Assert.That(_cacheInvalidator.CampusIds, Is.EqualTo(new[] { "campus-ictu", "campus-ictu" }));
        });
    }

    [Test]
    public async Task UnpublishListing_RequestCancelledAfterSave_StillHidesProjectionAndInvalidatesCache()
    {
        using var request = new CancellationTokenSource();
        var room = ExistingListing(OwnerId, ["one", "two", "three"]);
        room.Status = RoomStatus.Available;
        room.IsVerified = true;
        await _repository.CreateAsync(room);
        var projection = CreatePublicProjection(room.Id);
        await _listingRepository.AddAsync(projection);
        _repository.AfterUpdate = request.Cancel;
        var useCase = new UnpublishListingUseCase(_repository, _listingRepository, _cacheInvalidator);

        await useCase.ExecuteAsync(OwnerId, room.Id, request.Token);

        var saved = await _repository.GetByIdAsync(room.Id);
        Assert.Multiple(() =>
        {
            Assert.That(request.IsCancellationRequested, Is.True);
            Assert.That(saved!.Status, Is.EqualTo(RoomStatus.Pending));
            Assert.That(projection.IsDisplayable, Is.False);
            Assert.That(_cacheInvalidator.CampusIds, Is.EqualTo(new[] { projection.CampusId }));
        });
    }

    [Test]
    public async Task UnpublishListing_AnotherLandlordCannotUnpublishListing()
    {
        var listing = ExistingListing(OwnerId, ["one", "two", "three"]);
        listing.Status = RoomStatus.Available;
        await _repository.CreateAsync(listing);

        Assert.ThrowsAsync<NotFoundException>(async () =>
            await new UnpublishListingUseCase(_repository, _listingRepository, _cacheInvalidator).ExecuteAsync(Guid.NewGuid(), listing.Id));
        Assert.That((await _repository.GetByIdAsync(listing.Id))!.Status, Is.EqualTo(RoomStatus.Available));
    }

    private static RoomListing CreatePublicProjection(string id, string campusId = "campus-ictu") => new(
        id, "Original title", "Description", new Money(2_000_000m, "VND"), 20,
        "Old address", new GeoLocation(21.58, 105.8), ListingRoomStatus.Available,
        VerificationStatus.Verified, campusId, "thumbnail.jpg");

    private static ListingWriteRequest ValidRequest(int photoCount) => new(
        "Updated title", null, 2500000m, 0m, 24, "BoardingRoom", "Description",
        Enumerable.Range(0, photoCount).Select(i => new ListingImageUpload(
            () => new MemoryStream([1, 2, (byte)i]), $"image-{i}.jpg", "image/jpeg", 3)).ToList(),
        Latitude: 21.5855,
        Longitude: 105.8075)
    {
        AvailableRoomCount = OptionalField<int?>.FromValue(2),
        MaxOccupants = OptionalField<int?>.FromValue(2),
        ProvinceCode = OptionalField<string?>.FromValue("01"),
        WardCode = OptionalField<string?>.FromValue("00004"),
        StreetAddress = OptionalField<string?>.FromValue("10 Main Street"),
        ContactInformation = OptionalField<ContactInformationPatch?>.FromValue(new ContactInformationPatch
        {
            ContactName = OptionalField<string?>.FromValue("Owner A"),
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

    private static Room ExistingListing(Guid ownerId, List<string> photos) => new()
    {
        Id = "listing-1", LandlordId = ownerId, Title = "Original title", Address = "Old address",
        Price = 2000000, Deposit = 0, Area = 20, RoomType = "BoardingRoom", ImageUrls = photos,
        ThumbnailUrl = photos[0], Status = RoomStatus.Pending, CreatedAt = DateTime.UtcNow
    };

    private sealed class FakeImageStorage : IListingImageStorageService
    {
        private int _storeCalls;
        public List<string> StoredUrls { get; } = [];
        public List<string> DeletedUrls { get; } = [];
        public int FailOnStoreCall { get; set; }

        public Task<string> StoreAsync(Guid ownerId, string listingId, Stream content, string fileName, string contentType, long length, CancellationToken cancellationToken = default)
        {
            _storeCalls++;
            if (_storeCalls == FailOnStoreCall) throw new IOException("Storage failed.");
            var url = $"https://images.test/{ownerId:D}/{listingId}/{Guid.NewGuid():N}.jpg";
            StoredUrls.Add(url);
            return Task.FromResult(url);
        }

        public Task DeleteAsync(string imageUrl, CancellationToken cancellationToken = default)
        {
            DeletedUrls.Add(imageUrl);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeRoomRepository : IRoomRepository
    {
        private readonly Dictionary<string, Room> _rooms = new(StringComparer.Ordinal);
        public IReadOnlyCollection<Room> Rooms => _rooms.Values;
        public Exception? UpdateError { get; set; }
        public Action? AfterUpdate { get; set; }

        public Task<Room> CreateAsync(Room room, CancellationToken cancellationToken = default)
        {
            if (!_rooms.TryAdd(room.Id, room)) throw new InvalidOperationException("Duplicate listing.");
            return Task.FromResult(room);
        }

        public Task UpdateAsync(Room room, GeoLocation? locationUpdate = null, CancellationToken cancellationToken = default)
        {
            if (UpdateError is not null) throw UpdateError;
            if (locationUpdate is { } location) room.SetLocation(location);
            _rooms[room.Id] = room;
            AfterUpdate?.Invoke();
            return Task.CompletedTask;
        }

        public Task<Room?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
        {
            _rooms.TryGetValue(id, out var room);
            return Task.FromResult(room);
        }

        public Task<IReadOnlyList<Room>> GetSimilarRoomsAsync(string roomId, decimal price, double area, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Room>>([]);

        public Task<(IReadOnlyList<Room> Items, int TotalCount)> SearchAsync(SearchRoomsQuery query, CancellationToken ct = default) =>
            Task.FromResult<(IReadOnlyList<Room> Items, int TotalCount)>((_rooms.Values.ToList(), _rooms.Count));
    }

    private sealed class FakeRoomListingRepository : IRoomListingVisibilityWriter
    {
        private readonly Dictionary<(string RoomId, string CampusId), RoomListing> _listings = new();
        public Exception? HideError { get; set; }
        public Exception? PublishError { get; set; }

        public Task<IReadOnlyList<string>> HideAsync(string roomId, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (HideError is not null) throw HideError;

            var campuses = new List<string>();
            foreach (var listing in _listings.Values.Where(listing => listing.Id == roomId))
            {
                listing.UpdateStatus(ListingRoomStatus.Hidden);
                listing.UpdateVerificationStatus(VerificationStatus.Unverified);
                campuses.Add(listing.CampusId);
            }
            return Task.FromResult<IReadOnlyList<string>>(campuses);
        }

        public Task<IReadOnlyList<string>> PublishAsync(Room room, Guid? syncId = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (PublishError is not null) throw PublishError;

            var campuses = new HashSet<string>(StringComparer.Ordinal);
            foreach (var listing in _listings.Values.Where(listing => listing.Id == room.Id))
            {
                campuses.Add(listing.CampusId);
                listing.SyncFromRoom(room);
                campuses.Add(listing.CampusId);
            }

            if (!string.IsNullOrWhiteSpace(room.CampusId))
            {
                campuses.Add(room.CampusId.Trim());
            }

            return Task.FromResult<IReadOnlyList<string>>(campuses.ToList());
        }

        public Task AddAsync(RoomListing roomListing, CancellationToken cancellationToken = default)
        {
            _listings[(roomListing.Id, roomListing.CampusId)] = roomListing;
            return Task.CompletedTask;
        }

    }

    private sealed class FakeCacheInvalidator : IRoomListingCacheInvalidator
    {
        public List<string> CampusIds { get; } = [];

        public Task InvalidateCampusAsync(string campusId, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CampusIds.Add(campusId);
            return Task.CompletedTask;
        }
    }
}
