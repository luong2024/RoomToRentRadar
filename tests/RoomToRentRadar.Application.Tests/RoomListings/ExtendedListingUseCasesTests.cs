using RoomToRentRadar.Application.Common;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Options;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.RoomListings;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Application.Tests.RoomListings;

[TestFixture]
public sealed class ExtendedListingUseCasesTests
{
    private static readonly Guid OwnerId = Guid.Parse("2a4d3f5a-5d22-4a2b-9f1a-89f82be4d321");

    private FakeRoomRepository _repository = null!;
    private FakeImageStorage _storage = null!;
    private FakeVisibilityWriter _visibilityWriter = null!;
    private FakeCacheInvalidator _cacheInvalidator = null!;
    private StubAdministrativeCatalog _catalog = null!;

    [SetUp]
    public void SetUp()
    {
        _repository = new FakeRoomRepository();
        _storage = new FakeImageStorage();
        _visibilityWriter = new FakeVisibilityWriter();
        _cacheInvalidator = new FakeCacheInvalidator();
        _catalog = new StubAdministrativeCatalog();
    }

    [Test]
    public async Task CreateListing_DraftWithTransitionalFlagDisabled_PreservesNullsWithoutEnumDefaults()
    {
        var useCase = new CreateListingUseCase(
            _repository,
            _storage,
            _catalog,
            new ListingValidationOptions { RequireExtendedFieldsOnCreate = false });

        var result = await useCase.ExecuteAsync(OwnerId, BaseRequest(3) with { Latitude = 21.0285, Longitude = 105.8542 });
        var created = await _repository.GetByIdAsync(result.ListingId);

        Assert.Multiple(() =>
        {
            Assert.That(created, Is.Not.Null);
            Assert.That(created!.Address, Is.EqualTo("10 Main Street"));
            Assert.That(created.AdministrativeAddress, Is.Null);
            Assert.That(created.AvailableRoomCount, Is.Null);
            Assert.That(created.MaxOccupants, Is.Null);
            Assert.That(created.ContactInformation, Is.Null);
            Assert.That(created.Facilities, Is.Null);
            Assert.That(created.RentalRules, Is.Null);
        });
    }

    [Test]
    public void CreateListing_DefaultStrictMode_RejectsLegacyPayloadAndEnforcesScalarBoundsAndPublishCoordinates()
    {
        var useCase = new CreateListingUseCase(_repository, _storage, _catalog);

        var legacyEx = Assert.ThrowsAsync<RequestValidationException>(() =>
            useCase.ExecuteAsync(OwnerId, BaseRequest(3)));

        var scalarInvalid = FullExtendedRequest(3) with
        {
            Title = "Short",
            MonthlyRentVnd = 50_000m,
            DepositVnd = 1_000_000m,
            AreaM2 = 4.5,
            Description = new string('x', 2001),
            Latitude = null,
            Longitude = null
        };
        var scalarEx = Assert.ThrowsAsync<RequestValidationException>(() =>
            useCase.ExecuteAsync(OwnerId, scalarInvalid));

        var excessiveDeposit = FullExtendedRequest(3) with
        {
            MonthlyRentVnd = 2_000_000m,
            DepositVnd = 6_000_001m
        };
        var depositEx = Assert.ThrowsAsync<RequestValidationException>(() =>
            useCase.ExecuteAsync(OwnerId, excessiveDeposit));

        Assert.Multiple(() =>
        {
            Assert.That(_storage.StoredUrls, Is.Empty);
            Assert.That(legacyEx!.Errors.ContainsKey("availableRoomCount"), Is.True);
            Assert.That(legacyEx.Errors.ContainsKey("provinceCode"), Is.True);
            Assert.That(legacyEx.Errors.ContainsKey("contactInformation"), Is.True);
            Assert.That(legacyEx.Errors.ContainsKey("facilities"), Is.True);
            Assert.That(legacyEx.Errors.ContainsKey("rentalRules"), Is.True);
            Assert.That(legacyEx.Errors.ContainsKey("coordinates"), Is.True);

            Assert.That(scalarEx!.Errors.ContainsKey("title"), Is.True);
            Assert.That(scalarEx.Errors.ContainsKey("monthlyRentVnd"), Is.True);
            Assert.That(scalarEx.Errors.ContainsKey("areaM2"), Is.True);
            Assert.That(scalarEx.Errors.ContainsKey("description"), Is.True);
            Assert.That(scalarEx.Errors.ContainsKey("coordinates"), Is.True);

            Assert.That(depositEx!.Errors.ContainsKey("depositVnd"), Is.True);
        });
    }

    [Test]
    public async Task CreateListing_UnpublishedDraft_AllowsDeferredPhotosAndCoordinatesWhileEnforcingExtendedFields()
    {
        var useCase = new CreateListingUseCase(_repository, _storage, _catalog);
        var draftRequest = FullExtendedRequest(0) with
        {
            PublishImmediately = false,
            Latitude = null,
            Longitude = null
        };

        var result = await useCase.ExecuteAsync(OwnerId, draftRequest);
        var saved = await _repository.GetByIdAsync(result.ListingId);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsPublished, Is.False);
            Assert.That(result.IsPubliclyVisible, Is.False);
            Assert.That(saved!.ModerationStatus, Is.EqualTo(ModerationStatus.Unpublished));
            Assert.That(saved.AvailableRoomCount, Is.EqualTo(3));
            Assert.That(saved.AdministrativeAddress!.ProvinceCode, Is.EqualTo("01"));
            Assert.That(saved.ContactInformation!.ContactPhone, Is.EqualTo("0901234567"));
        });
    }

    [Test]
    public void CreateListing_StrictModeMissingRequiredExtendedFields_RejectsWithoutUploadingPhotos()
    {
        var useCase = new CreateListingUseCase(
            _repository,
            _storage,
            _catalog,
            new ListingValidationOptions { RequireExtendedFieldsOnCreate = true });

        var ex = Assert.ThrowsAsync<RequestValidationException>(() =>
            useCase.ExecuteAsync(OwnerId, BaseRequest(3)));

        Assert.Multiple(() =>
        {
            Assert.That(_storage.StoredUrls, Is.Empty);
            Assert.That(ex!.Errors.ContainsKey("availableRoomCount"), Is.True);
            Assert.That(ex.Errors.ContainsKey("maxOccupants"), Is.True);
            Assert.That(ex.Errors.ContainsKey("provinceCode"), Is.True);
            Assert.That(ex.Errors.ContainsKey("wardCode"), Is.True);
            Assert.That(ex.Errors.ContainsKey("streetAddress"), Is.True);
            Assert.That(ex.Errors.ContainsKey("contactInformation"), Is.True);
            Assert.That(ex.Errors.ContainsKey("facilities"), Is.True);
            Assert.That(ex.Errors.ContainsKey("rentalRules"), Is.True);
        });
    }

    [Test]
    public void CreateListing_InvalidProvinceOrWardHierarchyOrConflictingAddress_RejectsWith400()
    {
        var useCase = new CreateListingUseCase(_repository, _storage, _catalog);

        var wrongProvince = FullExtendedRequest(3) with
        {
            Address = null,
            ProvinceCode = OptionalField<string?>.FromValue("99"),
            WardCode = OptionalField<string?>.FromValue("00004"),
            StreetAddress = OptionalField<string?>.FromValue("10 Street")
        };

        var mismatchedWard = FullExtendedRequest(3) with
        {
            Address = null,
            ProvinceCode = OptionalField<string?>.FromValue("19"),
            WardCode = OptionalField<string?>.FromValue("00004"),
            StreetAddress = OptionalField<string?>.FromValue("10 Street")
        };

        var conflictingAddress = FullExtendedRequest(3) with
        {
            Address = "Completely Different Address",
            ProvinceCode = OptionalField<string?>.FromValue("01"),
            WardCode = OptionalField<string?>.FromValue("00004"),
            StreetAddress = OptionalField<string?>.FromValue("10 Street")
        };

        Assert.Multiple(() =>
        {
            var ex1 = Assert.ThrowsAsync<RequestValidationException>(() => useCase.ExecuteAsync(OwnerId, wrongProvince));
            Assert.That(ex1!.Errors.ContainsKey("provinceCode"), Is.True);

            var ex2 = Assert.ThrowsAsync<RequestValidationException>(() => useCase.ExecuteAsync(OwnerId, mismatchedWard));
            Assert.That(ex2!.Errors.ContainsKey("wardCode"), Is.True);

            var ex3 = Assert.ThrowsAsync<RequestValidationException>(() => useCase.ExecuteAsync(OwnerId, conflictingAddress));
            Assert.That(ex3!.Errors.ContainsKey("address"), Is.True);
            Assert.That(_storage.StoredUrls, Is.Empty);
        });
    }

    [Test]
    public async Task UpdateListing_NestedObjectPartialUpdate_PreservesUntouchedPropertiesAndClearsExplicitNulls()
    {
        var create = new CreateListingUseCase(_repository, _storage, _catalog, new ListingValidationOptions { RequireExtendedFieldsOnCreate = true });
        var created = await create.ExecuteAsync(OwnerId, FullExtendedRequest(3));

        var update = new UpdateListingUseCase(_repository, _storage, _visibilityWriter, _cacheInvalidator, _catalog);
        var patchRequest = new ListingWriteRequest(
            "Updated title",
            null,
            2800000m,
            2500000m,
            26,
            "BoardingRoom",
            "Updated description",
            [],
            Latitude: 21.0285,
            Longitude: 105.8542)
        {
            AvailableRoomCount = OptionalField<int?>.FromValue(0),
            AvailableFrom = OptionalField<DateOnly?>.ExplicitNull,
            Fees = OptionalField<RentalFeesPatch?>.FromValue(new RentalFeesPatch
            {
                ElectricityFee = OptionalField<UtilityFeeInput?>.FromValue(new UtilityFeeInput(0m, FeeBillingType.PerKwh)),
                WaterFee = OptionalField<UtilityFeeInput?>.ExplicitNull
            }),
            ContactInformation = OptionalField<ContactInformationPatch?>.FromValue(new ContactInformationPatch
            {
                ContactZalo = OptionalField<string?>.ExplicitNull
            }),
            RentalRules = OptionalField<RentalRulesPatch?>.FromValue(new RentalRulesPatch
            {
                AccessHoursType = OptionalField<AccessHoursType?>.FromValue(AccessHoursType.Unrestricted),
                AllowsPets = OptionalField<bool?>.FromValue(false),
                VisitorPolicy = OptionalField<VisitorPolicy?>.FromValue(VisitorPolicy.Allowed)
            })
        };

        await update.ExecuteAsync(OwnerId, created.ListingId, patchRequest);
        var saved = await _repository.GetByIdAsync(created.ListingId);

        Assert.Multiple(() =>
        {
            Assert.That(saved!.AvailableRoomCount, Is.Zero);
            Assert.That(saved.MaxOccupants, Is.EqualTo(2));
            Assert.That(saved.AvailableFrom, Is.Null);
            Assert.That(saved.RentalFees!.ElectricityFee!.Amount, Is.Zero);
            Assert.That(saved.RentalFees.WaterFee, Is.Null);
            // Untouched sibling fees & OtherFees must remain intact.
            Assert.That(saved.RentalFees.InternetFee!.BillingType, Is.EqualTo(FeeBillingType.IncludedInRent));
            Assert.That(saved.RentalFees.OtherFees, Has.Count.EqualTo(1));

            // Untouched ContactName, ContactPhone, LandlordType preserved while ContactZalo cleared.
            Assert.That(saved.ContactInformation!.ContactName, Is.EqualTo("Nguyen Van A"));
            Assert.That(saved.ContactInformation.ContactPhone, Is.EqualTo("0901234567"));
            Assert.That(saved.ContactInformation.ContactZalo, Is.Null);

            // Amenities & Facilities omitted -> preserved.
            Assert.That(saved.Amenities, Is.EqualTo(new[] { AmenityCatalog.Codes.AirConditioner, AmenityCatalog.Codes.Wifi }));
            Assert.That(saved.Facilities!.BathroomType, Is.EqualTo(FacilityAccessType.Private));

            // Dependent fields automatically cleared when switching to Unrestricted & Allowed.
            Assert.That(saved.RentalRules!.AccessHoursType, Is.EqualTo(AccessHoursType.Unrestricted));
            Assert.That(saved.RentalRules.CurfewTime, Is.Null);
            Assert.That(saved.RentalRules.AllowsPets, Is.False);
            Assert.That(saved.RentalRules.AllowsCooking, Is.True);
            Assert.That(saved.RentalRules.VisitorPolicy, Is.EqualTo(VisitorPolicy.Allowed));
            Assert.That(saved.RentalRules.VisitorConditions, Is.Null);
        });
    }

    [Test]
    public async Task UpdateListing_AddressChangeRules_RequiresCoordinatesAndBlocksLegacyTextOverrideOfStructuredAddress()
    {
        var create = new CreateListingUseCase(_repository, _storage, _catalog, new ListingValidationOptions { RequireExtendedFieldsOnCreate = true });
        var created = await create.ExecuteAsync(OwnerId, FullExtendedRequest(3));
        var update = new UpdateListingUseCase(_repository, _storage, _visibilityWriter, _cacheInvalidator, _catalog);

        var changeStreetWithoutCoords = BaseRequest(0) with
        {
            Address = null,
            StreetAddress = OptionalField<string?>.FromValue("99 New Street")
        };

        var legacyClientEditsAddressText = BaseRequest(0) with
        {
            Address = "Tampered address text"
        };

        Assert.Multiple(() =>
        {
            var exCoords = Assert.ThrowsAsync<RequestValidationException>(() =>
                update.ExecuteAsync(OwnerId, created.ListingId, changeStreetWithoutCoords));
            Assert.That(exCoords!.Errors.ContainsKey("coordinates"), Is.True);

            var exLegacy = Assert.ThrowsAsync<RequestValidationException>(() =>
                update.ExecuteAsync(OwnerId, created.ListingId, legacyClientEditsAddressText));
            Assert.That(exLegacy!.Errors.ContainsKey("address"), Is.True);
        });
    }

    [Test]
    public async Task UpdateListing_VisibilitySyncFailureAfterRoomSave_PersistsExtendedRoomFieldsWithoutDeletingPhotos()
    {
        var create = new CreateListingUseCase(_repository, _storage, _catalog, new ListingValidationOptions { RequireExtendedFieldsOnCreate = true });
        var created = await create.ExecuteAsync(OwnerId, FullExtendedRequest(3));
        _visibilityWriter.ErrorToThrow = new IOException("Cosmos RoomListings unavailable.");

        var update = new UpdateListingUseCase(_repository, _storage, _visibilityWriter, _cacheInvalidator, _catalog);
        var patch = FullExtendedRequest(1) with
        {
            ImageUrlsToRetain = (await _repository.GetByIdAsync(created.ListingId))!.ImageUrls.ToList(),
            AvailableRoomCount = OptionalField<int?>.FromValue(0)
        };

        var syncEx = Assert.ThrowsAsync<ListingPublicationSyncException>(() => update.ExecuteAsync(OwnerId, created.ListingId, patch));

        var saved = await _repository.GetByIdAsync(created.ListingId);
        Assert.Multiple(() =>
        {
            Assert.That(syncEx!.InnerException, Is.InstanceOf<IOException>());
            Assert.That(saved!.AvailableRoomCount, Is.Zero);
            Assert.That(saved.ImageUrls, Has.Count.EqualTo(4));
            Assert.That(_storage.DeletedUrls, Is.Empty);
        });
    }

    [Test]
    public async Task UpdateListing_OmittedAmenitiesOnLegacyListing_PreservesLegacyAmenitiesWithoutCatalogRejection()
    {
        var legacy = new Room
        {
            Id = "legacy-amenities-room",
            CampusId = "campus-ictu",
            LandlordId = OwnerId,
            Title = "Legacy room",
            Address = "10 Main Street",
            Price = 1500000m,
            Deposit = 0m,
            Area = 18,
            RoomType = "BoardingRoom",
            ImageUrls = ["https://img.test/1.jpg", "https://img.test/2.jpg", "https://img.test/3.jpg"],
            Amenities = ["Bed & wardrobe", "Independent access", "AC"]
        };
        await _repository.CreateAsync(legacy);

        var update = new UpdateListingUseCase(_repository, _storage, _visibilityWriter, _cacheInvalidator, _catalog);
        var request = new ListingWriteRequest(
            "Updated legacy title",
            "10 Main Street",
            1700000m,
            0m,
            18,
            "BoardingRoom",
            "Updated description",
            []);

        await update.ExecuteAsync(OwnerId, legacy.Id, request);
        var saved = await _repository.GetByIdAsync(legacy.Id);

        Assert.Multiple(() =>
        {
            Assert.That(saved!.Title, Is.EqualTo("Updated legacy title"));
            Assert.That(saved.Amenities, Is.EqualTo(new[] { "Bed & wardrobe", "Independent access", "AC" }));
            Assert.That(saved.ModifiedRentalRuleFields, Is.EqualTo(RentalRuleFieldMask.None));
        });
    }

    [Test]
    public async Task UpdateListing_PartialRentalRulesPatch_TracksOnlyExplicitlyModifiedRuleFields()
    {
        var existing = new Room
        {
            Id = "partial-rules-mask-room",
            CampusId = "campus-ictu",
            LandlordId = OwnerId,
            Title = "Legacy rules room",
            Address = "10 Main Street",
            Price = 1500000m,
            Deposit = 0m,
            Area = 18,
            RoomType = "BoardingRoom",
            ImageUrls = ["https://img.test/1.jpg", "https://img.test/2.jpg", "https://img.test/3.jpg"],
            RentalRules = RentalRules.Rehydrate(allowsPets: true)
        };
        await _repository.CreateAsync(existing);

        var update = new UpdateListingUseCase(_repository, _storage, _visibilityWriter, _cacheInvalidator, _catalog);
        var request = new ListingWriteRequest(
            "Legacy rules room",
            "10 Main Street",
            1500000m,
            0m,
            18,
            "BoardingRoom",
            "Updated description",
            [])
        {
            RentalRules = OptionalField<RentalRulesPatch?>.FromValue(new RentalRulesPatch
            {
                VisitorPolicy = OptionalField<VisitorPolicy?>.FromValue(VisitorPolicy.Allowed)
            })
        };

        await update.ExecuteAsync(OwnerId, existing.Id, request);
        var saved = await _repository.GetByIdAsync(existing.Id);

        Assert.Multiple(() =>
        {
            Assert.That(saved!.RentalRules?.VisitorPolicy, Is.EqualTo(VisitorPolicy.Allowed));
            Assert.That(saved.ModifiedRentalRuleFields, Is.EqualTo(RentalRuleFieldMask.VisitorPolicy | RentalRuleFieldMask.VisitorConditions));
            Assert.That(saved.ModifiedRentalRuleFields.HasFlag(RentalRuleFieldMask.AccessHoursType), Is.False);
            Assert.That(saved.ModifiedRentalRuleFields.HasFlag(RentalRuleFieldMask.TenantGenderPreference), Is.False);
        });
    }

    [Test]
    public void CreateListing_ExplicitNullOnNonNullableStructuredFields_RejectsConsistentlyWithUpdate()
    {
        var useCase = new CreateListingUseCase(_repository, _storage, _catalog);

        var explicitNullProvince = FullExtendedRequest(3) with
        {
            ProvinceCode = OptionalField<string?>.ExplicitNull
        };

        var explicitNullContact = FullExtendedRequest(3) with
        {
            ContactInformation = OptionalField<ContactInformationPatch?>.ExplicitNull
        };

        Assert.Multiple(() =>
        {
            var exAddress = Assert.ThrowsAsync<RequestValidationException>(() =>
                useCase.ExecuteAsync(OwnerId, explicitNullProvince));
            Assert.That(exAddress!.Errors.ContainsKey("provinceCode"), Is.True);

            var exContact = Assert.ThrowsAsync<RequestValidationException>(() =>
                useCase.ExecuteAsync(OwnerId, explicitNullContact));
            Assert.That(exContact!.Errors.ContainsKey("contactInformation"), Is.True);
            Assert.That(_storage.StoredUrls, Is.Empty);
        });
    }

    private static ListingWriteRequest BaseRequest(int photos) => new(
        "Room title",
        "10 Main Street",
        2500000m,
        2500000m,
        25,
        "BoardingRoom",
        "Description",
        Enumerable.Range(0, photos).Select(i => new ListingImageUpload(
            () => new MemoryStream([1, 2, (byte)i]), $"img-{i}.jpg", "image/jpeg", 3)).ToList());

    private static ListingWriteRequest FullExtendedRequest(int photos) => BaseRequest(photos) with
    {
        Address = null,
        Latitude = 21.0285,
        Longitude = 105.8542,
        AvailableRoomCount = OptionalField<int?>.FromValue(3),
        MaxOccupants = OptionalField<int?>.FromValue(2),
        AvailableFrom = OptionalField<DateOnly?>.FromValue(new DateOnly(2026, 12, 20)),
        ProvinceCode = OptionalField<string?>.FromValue("01"),
        WardCode = OptionalField<string?>.FromValue("00004"),
        StreetAddress = OptionalField<string?>.FromValue("10 Main Street"),
        Fees = OptionalField<RentalFeesPatch?>.FromValue(new RentalFeesPatch
        {
            ElectricityFee = OptionalField<UtilityFeeInput?>.FromValue(new UtilityFeeInput(3500m, FeeBillingType.PerKwh)),
            WaterFee = OptionalField<UtilityFeeInput?>.FromValue(new UtilityFeeInput(100000m, FeeBillingType.PerPersonPerMonth)),
            InternetFee = OptionalField<UtilityFeeInput?>.FromValue(new UtilityFeeInput(0m, FeeBillingType.IncludedInRent))
        }),
        OtherFees = OptionalField<IReadOnlyList<AdditionalFeeInput>?>.FromValue(
        [
            new AdditionalFeeInput("Cleaning", 30000m, FeeBillingType.PerRoomPerMonth)
        ]),
        ContactInformation = OptionalField<ContactInformationPatch?>.FromValue(new ContactInformationPatch
        {
            ContactName = OptionalField<string?>.FromValue("Nguyen Van A"),
            ContactPhone = OptionalField<string?>.FromValue("0901234567"),
            ContactZalo = OptionalField<string?>.FromValue("0901234567"),
            LandlordType = OptionalField<LandlordType?>.FromValue(LandlordType.Owner)
        }),
        Amenities = OptionalField<IReadOnlyList<string>?>.FromValue(["AirConditioner", "Wifi"]),
        Facilities = OptionalField<RoomFacilitiesPatch?>.FromValue(new RoomFacilitiesPatch
        {
            WashingMachineType = OptionalField<FacilityAccessType?>.FromValue(FacilityAccessType.Shared),
            BathroomType = OptionalField<FacilityAccessType?>.FromValue(FacilityAccessType.Private),
            KitchenType = OptionalField<FacilityAccessType?>.FromValue(FacilityAccessType.Private),
            ParkingType = OptionalField<FacilityAccessType?>.FromValue(FacilityAccessType.Shared)
        }),
        RentalRules = OptionalField<RentalRulesPatch?>.FromValue(new RentalRulesPatch
        {
            AccessHoursType = OptionalField<AccessHoursType?>.FromValue(AccessHoursType.Curfew),
            CurfewTime = OptionalField<TimeOnly?>.FromValue(new TimeOnly(23, 0)),
            LivesWithLandlord = OptionalField<bool?>.FromValue(false),
            AllowsPets = OptionalField<bool?>.FromValue(true),
            AllowsCooking = OptionalField<bool?>.FromValue(true),
            VisitorPolicy = OptionalField<VisitorPolicy?>.FromValue(VisitorPolicy.Conditional),
            VisitorConditions = OptionalField<string?>.FromValue("Register ID"),
            TenantGenderPreference = OptionalField<TenantGenderPreference?>.FromValue(TenantGenderPreference.Any),
            MinimumLeaseMonths = OptionalField<int?>.FromValue(3),
            PaymentCycleMonths = OptionalField<int?>.FromValue(1),
            HasRentalContract = OptionalField<bool?>.FromValue(true)
        })
    };

    internal sealed class StubAdministrativeCatalog : IAdministrativeDivisionCatalog
    {
        public string DatasetVersion => "2025.07.01";
        public DateOnly EffectiveDate => new(2025, 7, 1);

        public bool ProvinceExists(string? provinceCode) => provinceCode is "01" or "19";

        public bool TryGetProvince(string? provinceCode, out AdministrativeProvinceInfo province)
        {
            province = provinceCode switch
            {
                "01" => new AdministrativeProvinceInfo("01", "Thành phố Hà Nội"),
                "19" => new AdministrativeProvinceInfo("19", "Tỉnh Thái Nguyên"),
                _ => null!
            };
            return province is not null;
        }

        public bool TryGetWard(string? wardCode, out AdministrativeWardInfo ward)
        {
            ward = wardCode switch
            {
                "00004" => new AdministrativeWardInfo("00004", "Phường Ba Đình", "01"),
                "01840" => new AdministrativeWardInfo("01840", "Phường Đức Xuân", "19"),
                _ => null!
            };
            return ward is not null;
        }

        public bool TryResolve(string? provinceCode, string? wardCode, out AdministrativeDivisionInfo division)
        {
            if (TryGetProvince(provinceCode, out var p) && TryGetWard(wardCode, out var w) && w.ProvinceCode == p.Code)
            {
                division = new AdministrativeDivisionInfo(p.Code, p.Name, w.Code, w.Name);
                return true;
            }

            division = null!;
            return false;
        }
    }

    private sealed class FakeImageStorage : IListingImageStorageService
    {
        public List<string> StoredUrls { get; } = [];
        public List<string> DeletedUrls { get; } = [];

        public Task<string> StoreAsync(Guid ownerId, string listingId, Stream content, string fileName, string contentType, long length, CancellationToken cancellationToken = default)
        {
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

    private sealed class FakeVisibilityWriter : IRoomListingVisibilityWriter
    {
        public Exception? ErrorToThrow { get; set; }

        public Task<IReadOnlyList<string>> HideAsync(string roomId, CancellationToken cancellationToken = default)
        {
            if (ErrorToThrow is not null) throw ErrorToThrow;
            return Task.FromResult<IReadOnlyList<string>>(["campus-ictu"]);
        }

        public Task<IReadOnlyList<string>> PublishAsync(Room room, Guid? syncId = null, CancellationToken cancellationToken = default)
        {
            if (ErrorToThrow is not null) throw ErrorToThrow;
            return Task.FromResult<IReadOnlyList<string>>([string.IsNullOrWhiteSpace(room.CampusId) ? "campus-ictu" : room.CampusId]);
        }
    }

    private sealed class FakeCacheInvalidator : IRoomListingCacheInvalidator
    {
        public Task InvalidateCampusAsync(string campusId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeRoomRepository : IRoomRepository
    {
        private readonly Dictionary<string, Room> _rooms = new(StringComparer.Ordinal);

        public Task<Room> CreateAsync(Room room, CancellationToken cancellationToken = default)
        {
            _rooms.Add(room.Id, room);
            return Task.FromResult(room);
        }

        public Task UpdateAsync(Room room, GeoLocation? locationUpdate = null, CancellationToken cancellationToken = default)
        {
            if (locationUpdate is { } loc) room.SetLocation(loc);
            _rooms[room.Id] = room;
            return Task.CompletedTask;
        }

        public Task<Room?> GetByIdAsync(string id, CancellationToken cancellationToken = default) =>
            Task.FromResult(_rooms.GetValueOrDefault(id));

        public Task<IReadOnlyList<Room>> GetByIdsAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Room>>([]);

        public Task<bool> AssignLandlordAsync(string roomId, Guid landlordId, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<IReadOnlyList<Room>> GetSimilarRoomsAsync(string roomId, decimal price, double area, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Room>>([]);

        public Task<(IReadOnlyList<Room> Items, int TotalCount)> SearchAsync(RoomToRentRadar.Application.DTOs.SearchRoomsQuery query, CancellationToken ct = default) =>
            Task.FromResult<(IReadOnlyList<Room>, int)>(([], 0));
    }
}
