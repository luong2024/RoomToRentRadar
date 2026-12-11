using RoomToRentRadar.Application.UseCases.Landlord;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Requests.Landlord;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Application.Landlord;

/// <summary>
/// UC-30 / US08 AC1–AC2: <c>createListing</c> enforces BR-LST-11, the BR-MED-01 photo mix and the
/// ownership/expiry rules of BR-MED-03, builds a PendingReview aggregate with house-rules v1 and
/// inserts room + attach in one unit of work.
/// </summary>
[TestFixture]
public class CreateListingUseCaseTests
{
    private IRoomRepository _rooms = null!;
    private IRoomPhotoRepository _photos = null!;
    private IAddressCatalogRepository _catalog = null!;
    private InlineUnitOfWork _unitOfWork = null!;
    private CreateListingUseCase _useCase = null!;
    private readonly Dictionary<string, RoomPhoto> _availablePhotos = new(StringComparer.Ordinal);
    private List<RoomPhoto> _storedPhotos = new();

    [SetUp]
    public void SetUp()
    {
        _rooms = Substitute.For<IRoomRepository>();
        _photos = Substitute.For<IRoomPhotoRepository>();
        _catalog = Substitute.For<IAddressCatalogRepository>();
        _unitOfWork = new InlineUnitOfWork();
        _useCase = new CreateListingUseCase(_rooms, _photos, _unitOfWork, new FakePhotoStorage(), _catalog);
        _availablePhotos.Clear();
        _storedPhotos = new List<RoomPhoto>();

        _rooms.CountNonArchivedByLandlordAsync("landlord-1", Arg.Any<CancellationToken>()).Returns(0);
        _photos
            .ListOwnedByIdsAsync(Arg.Any<string>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var landlordId = call.ArgAt<string>(0);
                var ids = call.ArgAt<IReadOnlyCollection<string>>(1);
                return Task.FromResult<IReadOnlyList<RoomPhoto>>(ids
                    .Where(_availablePhotos.ContainsKey)
                    .Select(id => _availablePhotos[id])
                    .Where(photo => photo.UploadedByUserId == landlordId)
                    .ToList());
            });
        _photos.AddAsync(Arg.Any<RoomPhoto>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        _photos
            .AttachAsync(
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<IReadOnlyList<string>>(),
                Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var roomId = call.ArgAt<string>(1);
                var ids = call.ArgAt<IReadOnlyList<string>>(2);
                _storedPhotos = ids
                    .Select((id, index) => AppTestData.Attached(_availablePhotos[id], roomId, index))
                    .ToList();
                return Task.CompletedTask;
            });
        _photos
            .ListByRoomAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<IReadOnlyList<RoomPhoto>>(_storedPhotos));
    }

    [Test]
    public async Task ExecuteAsync_ValidRequest_CreatesPendingReviewWithChildrenAndHouseRulesV1()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard),
            ("p4", PhotoKind.Panorama));
        Room? added = null;
        _rooms.AddAsync(Arg.Do<Room>(room => added = room), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        var command = new CreateListingCommand("landlord-1", AppTestData.ListingRequest(
            new[] { "p1", "p2", "p3", "p4" },
            amenities: new[] { Amenity.Wifi, Amenity.Bed },
            safetyFeatures: new[] { SafetyFeature.Cctv },
            houseRules: AppTestData.HouseRules()));

        var result = await _useCase.ExecuteAsync(command);

        Assert.That(added, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(added!.LandlordId, Is.EqualTo("landlord-1"));
            Assert.That(added.Status, Is.EqualTo(ListingStatus.PendingReview), "BR-LST-04: luôn chờ duyệt.");
            Assert.That(added.Version, Is.EqualTo(1));
            Assert.That(added.Amenities, Is.EquivalentTo(new[] { Amenity.Wifi, Amenity.Bed }));
            Assert.That(added.SafetyFeatures, Is.EqualTo(new[]
            {
                new RoomSafetyFeatureEntry(SafetyFeature.Cctv, IsConfirmed: false)
            }), "BR-LST-08: feature khai báo mới chưa được Admin xác nhận.");
            Assert.That(added.CurrentHouseRules, Is.Not.Null);
            Assert.That(added.CurrentHouseRules!.VersionNumber, Is.EqualTo(1));
            Assert.That(added.CurrentHouseRules.CreatedByUserId, Is.EqualTo("landlord-1"));
            Assert.That(_storedPhotos.Select(photo => photo.Id), Is.EqualTo(new[] { "p1", "p2", "p3", "p4" }),
                "Thứ tự ảnh giữ nguyên.");
            Assert.That(_storedPhotos.Select(photo => photo.RoomId), Is.All.EqualTo(added.Id));
            Assert.That(_unitOfWork.Executions, Is.EqualTo(1), "Room + attach phải nằm trong một transaction.");
        });

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ListingStatus.PendingReview));
            Assert.That(result.Version, Is.EqualTo(1));
            Assert.That(result.Listing.PhotoIds, Is.EqualTo(new[] { "p1", "p2", "p3", "p4" }));
            Assert.That(result.Listing.Amenities, Is.EquivalentTo(new[] { Amenity.Wifi, Amenity.Bed }));
            Assert.That(result.Listing.SafetyFeatures, Is.EqualTo(new[] { SafetyFeature.Cctv }));
            Assert.That(result.Photos.Select(photo => photo.Id), Is.EqualTo(new[] { "p1", "p2", "p3", "p4" }));
            Assert.That(result.Photos.Select(photo => photo.SortOrder), Is.EqualTo(new[] { 0, 1, 2, 3 }));
            Assert.That(result.HouseRules, Is.Not.Null);
            Assert.That(result.HouseRules!.VersionNumber, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task ExecuteAsync_WithoutHouseRules_LeavesCurrentRulesNull()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        Room? added = null;
        _rooms.AddAsync(Arg.Do<Room>(room => added = room), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        var result = await _useCase.ExecuteAsync(
            new CreateListingCommand("landlord-1", AppTestData.ListingRequest(new[] { "p1", "p2", "p3" })));

        Assert.Multiple(() =>
        {
            Assert.That(added!.CurrentHouseRules, Is.Null);
            Assert.That(result.HouseRules, Is.Null);
        });
    }

    [Test]
    public async Task ExecuteAsync_TwoStandardPhotos_ThrowsValidationFailed()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard));

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(
                new CreateListingCommand("landlord-1", AppTestData.ListingRequest(new[] { "p1", "p2" }))),
            Throws.TypeOf<DomainValidationException>().With.Property("ErrorCode").EqualTo("VALIDATION_FAILED"));

        await _rooms.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
        Assert.That(_unitOfWork.Executions, Is.Zero);
    }

    [Test]
    public async Task ExecuteAsync_TwentyOneStandardPhotos_ThrowsValidationFailed()
    {
        var ids = Enumerable.Range(1, 21).Select(index => $"s{index}").ToArray();
        ArrangePhotos(ids.Select(id => (id, PhotoKind.Standard)).ToArray());

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(
                new CreateListingCommand("landlord-1", AppTestData.ListingRequest(ids))),
            Throws.TypeOf<DomainValidationException>().With.Property("ErrorCode").EqualTo("VALIDATION_FAILED"));
    }

    [Test]
    public async Task ExecuteAsync_FourPanoramas_ThrowsValidationFailed()
    {
        var ids = new[] { "s1", "s2", "s3", "p1", "p2", "p3", "p4" };
        ArrangePhotos(
            ("s1", PhotoKind.Standard), ("s2", PhotoKind.Standard), ("s3", PhotoKind.Standard),
            ("p1", PhotoKind.Panorama), ("p2", PhotoKind.Panorama), ("p3", PhotoKind.Panorama),
            ("p4", PhotoKind.Panorama));

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(
                new CreateListingCommand("landlord-1", AppTestData.ListingRequest(ids))),
            Throws.TypeOf<DomainValidationException>().With.Property("ErrorCode").EqualTo("VALIDATION_FAILED"));
    }

    [Test]
    public async Task ExecuteAsync_PhotoOwnedByAnotherLandlord_ThrowsValidationFailed()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard));
        // p3 exists but belongs to someone else, so the ownership-scoped query does not return it.
        _availablePhotos["p3"] = AppTestData.Photo("p3", ownerId: "landlord-2");

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(
                new CreateListingCommand("landlord-1", AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }))),
            Throws.TypeOf<DomainValidationException>().With.Property("ErrorCode").EqualTo("VALIDATION_FAILED"));
    }

    [Test]
    public async Task ExecuteAsync_PhotoAlreadyAttachedToARoom_ThrowsValidationFailed()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard));
        _availablePhotos["p3"] = AppTestData.Photo("p3", roomId: "room-other");

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(
                new CreateListingCommand("landlord-1", AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }))),
            Throws.TypeOf<DomainValidationException>().With.Property("ErrorCode").EqualTo("VALIDATION_FAILED"));
    }

    [Test]
    public async Task ExecuteAsync_ExpiredUnattachedPhoto_ThrowsValidationFailed()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard));
        _availablePhotos["p3"] = AppTestData.Photo("p3", createdAtUtc: DateTime.UtcNow.AddHours(-25));

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(
                new CreateListingCommand("landlord-1", AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }))),
            Throws.TypeOf<DomainValidationException>().With.Property("ErrorCode").EqualTo("VALIDATION_FAILED"));
    }

    [Test]
    public async Task ExecuteAsync_DuplicatePhotoIds_ThrowsValidationFailed()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard));

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(
                new CreateListingCommand("landlord-1", AppTestData.ListingRequest(new[] { "p1", "p2", "p1" }))),
            Throws.TypeOf<DomainValidationException>().With.Property("ErrorCode").EqualTo("VALIDATION_FAILED"));
    }

    [Test]
    public async Task ExecuteAsync_LandlordAtFiftyActiveListings_ThrowsLimitExceeded()
    {
        _rooms.CountNonArchivedByLandlordAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(CreateListingUseCase.MaxActiveListings);

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(
                new CreateListingCommand("landlord-1", AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }))),
            Throws.TypeOf<LimitExceededException>().With.Property("ErrorCode").EqualTo("LIMIT_EXCEEDED"));

        await _photos.DidNotReceiveWithAnyArgs().ListOwnedByIdsAsync(default!, default!, default);
    }

    [Test]
    public async Task ExecuteAsync_MissingAddress_ThrowsValidationFailed()
    {
        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with { Address = null! };

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(new CreateListingCommand("landlord-1", request)),
            Throws.TypeOf<DomainValidationException>().With.Property("ErrorCode").EqualTo("VALIDATION_FAILED"));
    }

    [Test]
    public async Task ExecuteAsync_UndefinedFurnishingEnum_ThrowsDomainValidationException()
    {
        // GUARDRAILS 1.5.1: an out-of-range enum must be rejected by the Room aggregate, not persisted
        // as the numeric string "999" (Room.EnsureInvariants -> INVALID_FURNISHING).
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Furnishing = (Furnishing)999
        };

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await _useCase.ExecuteAsync(new CreateListingCommand("landlord-1", request)));

        Assert.That(exception!.ErrorCode, Is.EqualTo("INVALID_FURNISHING"));
        await _rooms.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
        Assert.That(_unitOfWork.Executions, Is.Zero);
    }

    [Test]
    public async Task ExecuteAsync_DefaultEnumValues_MapToNullOnTheRoom()
    {
        // Furnishing/WaterPriceUnit are non-nullable enums whose 0 value is undefined, so "not provided"
        // must be stored as null on the aggregate instead of "0".
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        Room? added = null;
        _rooms.AddAsync(Arg.Do<Room>(room => added = room), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Furnishing = default,
            Utilities = new UtilitiesDto(3_800L, 70_000L, default, 120_000L, 60_000L, "Phí rác 25.000 đ")
        };

        await _useCase.ExecuteAsync(new CreateListingCommand("landlord-1", request));

        Assert.Multiple(() =>
        {
            Assert.That(added!.Furnishing, Is.Null, "Furnishing = default phải thành null, không phải '0'.");
            Assert.That(added.WaterPriceUnit, Is.Null,
                "WaterPriceUnit = default phải thành null, không phải '0'.");
            Assert.That(added.WaterPriceVnd, Is.EqualTo(70_000L), "Chỉ đơn vị nước về null; số tiền giữ nguyên.");
        });
    }

    // ----------------------------------------------------------------- T08.8 catalog address (BR-ADDR-02/03)

    [Test]
    public async Task CatalogAddress_UsesCatalogNamesAndIgnoresClientNames()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        ArrangeCatalog();
        Room? added = null;
        _rooms.AddAsync(Arg.Do<Room>(room => added = room), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Address = new AddressDto(
                AddressLine: "Số 18 Ngõ 12",
                Ward: "Bogus",
                District: "TP. Thái Nguyên",
                ProvinceId: "19",
                ProvinceName: "Fake",
                WardId: "05455",
                WardName: "Fake",
                HamletId: "05455-STR-Z115",
                HamletName: "Fake",
                StreetName: " Z115 ")
        };

        await _useCase.ExecuteAsync(new CreateListingCommand("landlord-1", request));

        Assert.That(added, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(added!.AddressLine, Is.EqualTo("Số 18 Ngõ 12"));
            Assert.That(added.Ward, Is.EqualTo("Phường Quyết Thắng"), "BR-ADDR-03: tên phường lấy từ catalog.");
            Assert.That(added.District, Is.EqualTo("Tỉnh Thái Nguyên"),
                "BR-ADDR-03: catalog mode bỏ qua quận/huyện client gửi và dùng tên tỉnh.");
            Assert.That(added.ProvinceId, Is.EqualTo("19"));
            Assert.That(added.ProvinceName, Is.EqualTo("Tỉnh Thái Nguyên"));
            Assert.That(added.WardId, Is.EqualTo("05455"));
            Assert.That(added.WardName, Is.EqualTo("Phường Quyết Thắng"));
            Assert.That(added.HamletId, Is.EqualTo("05455-STR-Z115"));
            Assert.That(added.HamletName, Is.EqualTo("Đường Z115"));
            Assert.That(added.StreetName, Is.EqualTo("Z115"), "StreetName được trim.");
        });
    }

    [Test]
    public async Task CatalogAddress_WithoutDistrict_StoresProvinceName()
    {
        // H1: a ward outside TP. Thái Nguyên (Bắc Kạn 01843) with no district in the payload must not
        // inherit the AddressDto default "TP. Thái Nguyên"; the province name is the correct district.
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        _catalog.GetProvinceByIdAsync("19", Arg.Any<CancellationToken>())
            .Returns(Province("19", "Tỉnh Thái Nguyên", isListingSupported: true));
        _catalog.GetWardByIdAsync("01843", Arg.Any<CancellationToken>())
            .Returns(Ward("01843", "19", "Phường Bắc Kạn"));
        Room? added = null;
        _rooms.AddAsync(Arg.Do<Room>(room => added = room), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Address = new AddressDto("Số 1", "Bogus", ProvinceId: "19", WardId: "01843")
        };

        await _useCase.ExecuteAsync(new CreateListingCommand("landlord-1", request));

        Assert.Multiple(() =>
        {
            Assert.That(added!.District, Is.EqualTo("Tỉnh Thái Nguyên"),
                "The AddressDto default district must not leak into catalog mode.");
            Assert.That(added.Ward, Is.EqualTo("Phường Bắc Kạn"));
        });
    }

    [Test]
    public async Task CatalogAddress_WhitespaceOnlyStreetName_ThrowsInvalidAddress()
    {
        // M1: the resolver must not silently drop a whitespace-only street name; Room rejects it.
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        ArrangeCatalog();

        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Address = new AddressDto(
                "Số 1", "Ward", "District", ProvinceId: "19", WardId: "05455", StreetName: "   ")
        };

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await _useCase.ExecuteAsync(new CreateListingCommand("landlord-1", request)));

        Assert.That(exception!.ErrorCode, Is.EqualTo("INVALID_ADDRESS"));
        await _rooms.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task UnsupportedProvince_ThrowsUnsupportedListingProvince()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        _catalog.GetProvinceByIdAsync("01", Arg.Any<CancellationToken>())
            .Returns(Province("01", "Thành phố Hà Nội", isListingSupported: false));

        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Address = new AddressDto("Số 1", "Ward", "District", ProvinceId: "01", WardId: "01840")
        };

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await _useCase.ExecuteAsync(new CreateListingCommand("landlord-1", request)));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo("UNSUPPORTED_LISTING_PROVINCE"));
            Assert.That(_unitOfWork.Executions, Is.Zero);
        });
        await _rooms.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task WardFromAnotherProvince_ThrowsInvalidAddressSelection()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        _catalog.GetProvinceByIdAsync("19", Arg.Any<CancellationToken>())
            .Returns(Province("19", "Tỉnh Thái Nguyên", isListingSupported: true));
        _catalog.GetWardByIdAsync("05455", Arg.Any<CancellationToken>())
            .Returns(new AddressWard("05455", "01", "Phường Quyết Thắng", "Ward", isActive: true, sortOrder: 1));

        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Address = new AddressDto("Số 1", "Ward", "District", ProvinceId: "19", WardId: "05455")
        };

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await _useCase.ExecuteAsync(new CreateListingCommand("landlord-1", request)));

        Assert.That(exception!.ErrorCode, Is.EqualTo("INVALID_ADDRESS_SELECTION"));
        await _rooms.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task HamletFromAnotherWard_ThrowsInvalidAddressSelection()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        ArrangeCatalog();
        _catalog.GetHamletByIdAsync("05455-STR-Z115", Arg.Any<CancellationToken>())
            .Returns(new AddressHamlet(
                "05455-STR-Z115", "01840", "Đường Z115", AddressSubdivisionKind.Street, isActive: true, sortOrder: 1));

        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Address = new AddressDto(
                "Số 1", "Ward", "District", ProvinceId: "19", WardId: "05455", HamletId: "05455-STR-Z115")
        };

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await _useCase.ExecuteAsync(new CreateListingCommand("landlord-1", request)));

        Assert.That(exception!.ErrorCode, Is.EqualTo("INVALID_ADDRESS_SELECTION"));
        await _rooms.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task OnlyProvinceId_ThrowsInvalidAddressSelection()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));

        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Address = new AddressDto("Số 1", "Ward", "District", ProvinceId: "19")
        };

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await _useCase.ExecuteAsync(new CreateListingCommand("landlord-1", request)));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo("INVALID_ADDRESS_SELECTION"));
            Assert.That(_unitOfWork.Executions, Is.Zero);
        });
        await _rooms.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task LegacyAddressWithoutCatalogIds_StillCreates()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        Room? added = null;
        _rooms.AddAsync(Arg.Do<Room>(room => added = room), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Address = new AddressDto("Số 1 Ngõ 2", "Tân Thịnh", "TP. Thái Nguyên")
        };

        await _useCase.ExecuteAsync(new CreateListingCommand("landlord-1", request));

        Assert.That(added, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(added!.Ward, Is.EqualTo("Tân Thịnh"), "BR-ADDR-04: legacy mode vẫn hợp lệ.");
            Assert.That(added.District, Is.EqualTo("TP. Thái Nguyên"));
            Assert.That(added.ProvinceId, Is.Null);
            Assert.That(added.WardId, Is.Null);
            Assert.That(added.HamletId, Is.Null);
            Assert.That(added.StreetName, Is.Null);
        });
        await _catalog.DidNotReceiveWithAnyArgs().GetProvinceByIdAsync(default!, default);
    }

    [Test]
    public async Task ProvinceNotFound_ThrowsInvalidAddressSelection()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        _catalog.GetProvinceByIdAsync("19", Arg.Any<CancellationToken>()).Returns((AddressProvince?)null);

        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Address = new AddressDto("Số 1", "Ward", "District", ProvinceId: "19", WardId: "05455")
        };

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await _useCase.ExecuteAsync(new CreateListingCommand("landlord-1", request)));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo("INVALID_ADDRESS_SELECTION"));
            Assert.That(_unitOfWork.Executions, Is.Zero);
        });
        await _rooms.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task InactiveProvince_ThrowsInvalidAddressSelection()
    {
        // BR-ADDR-03: catalog records must be active, not just resolvable.
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        _catalog.GetProvinceByIdAsync("19", Arg.Any<CancellationToken>())
            .Returns(Province("19", "Tỉnh Thái Nguyên", isListingSupported: true, isActive: false));

        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Address = new AddressDto("Số 1", "Ward", "District", ProvinceId: "19", WardId: "05455")
        };

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await _useCase.ExecuteAsync(new CreateListingCommand("landlord-1", request)));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo("INVALID_ADDRESS_SELECTION"));
            Assert.That(_unitOfWork.Executions, Is.Zero);
        });
        await _rooms.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task WardNotFound_ThrowsInvalidAddressSelection()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        _catalog.GetProvinceByIdAsync("19", Arg.Any<CancellationToken>())
            .Returns(Province("19", "Tỉnh Thái Nguyên", isListingSupported: true));
        _catalog.GetWardByIdAsync("05455", Arg.Any<CancellationToken>()).Returns((AddressWard?)null);

        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Address = new AddressDto("Số 1", "Ward", "District", ProvinceId: "19", WardId: "05455")
        };

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await _useCase.ExecuteAsync(new CreateListingCommand("landlord-1", request)));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo("INVALID_ADDRESS_SELECTION"));
            Assert.That(_unitOfWork.Executions, Is.Zero);
        });
        await _rooms.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task InactiveWard_ThrowsInvalidAddressSelection()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        _catalog.GetProvinceByIdAsync("19", Arg.Any<CancellationToken>())
            .Returns(Province("19", "Tỉnh Thái Nguyên", isListingSupported: true));
        _catalog.GetWardByIdAsync("05455", Arg.Any<CancellationToken>())
            .Returns(new AddressWard("05455", "19", "Phường Quyết Thắng", "Ward", isActive: false, sortOrder: 1));

        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Address = new AddressDto("Số 1", "Ward", "District", ProvinceId: "19", WardId: "05455")
        };

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await _useCase.ExecuteAsync(new CreateListingCommand("landlord-1", request)));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo("INVALID_ADDRESS_SELECTION"));
            Assert.That(_unitOfWork.Executions, Is.Zero);
        });
        await _rooms.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task HamletNotFound_ThrowsInvalidAddressSelection()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        ArrangeCatalog();
        _catalog.GetHamletByIdAsync("05455-STR-Z115", Arg.Any<CancellationToken>())
            .Returns((AddressHamlet?)null);

        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Address = new AddressDto(
                "Số 1", "Ward", "District", ProvinceId: "19", WardId: "05455", HamletId: "05455-STR-Z115")
        };

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await _useCase.ExecuteAsync(new CreateListingCommand("landlord-1", request)));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo("INVALID_ADDRESS_SELECTION"));
            Assert.That(_unitOfWork.Executions, Is.Zero);
        });
        await _rooms.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task InactiveHamlet_ThrowsInvalidAddressSelection()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        ArrangeCatalog();
        _catalog.GetHamletByIdAsync("05455-STR-Z115", Arg.Any<CancellationToken>())
            .Returns(new AddressHamlet(
                "05455-STR-Z115", "05455", "Đường Z115", AddressSubdivisionKind.Street, isActive: false, sortOrder: 1));

        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Address = new AddressDto(
                "Số 1", "Ward", "District", ProvinceId: "19", WardId: "05455", HamletId: "05455-STR-Z115")
        };

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await _useCase.ExecuteAsync(new CreateListingCommand("landlord-1", request)));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo("INVALID_ADDRESS_SELECTION"));
            Assert.That(_unitOfWork.Executions, Is.Zero);
        });
        await _rooms.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    private void ArrangeCatalog()
    {
        _catalog.GetProvinceByIdAsync("19", Arg.Any<CancellationToken>())
            .Returns(Province("19", "Tỉnh Thái Nguyên", isListingSupported: true));
        _catalog.GetWardByIdAsync("05455", Arg.Any<CancellationToken>())
            .Returns(Ward("05455", "19", "Phường Quyết Thắng"));
        _catalog.GetHamletByIdAsync("05455-STR-Z115", Arg.Any<CancellationToken>())
            .Returns(Hamlet("05455-STR-Z115", "05455", "Đường Z115", AddressSubdivisionKind.Street));
    }

    private static AddressProvince Province(
        string id,
        string nameVi,
        bool isListingSupported = true,
        bool isActive = true) =>
        new(id, nameVi, nameVi, "Province", isActive, isListingSupported, sortOrder: 1);

    private static AddressWard Ward(string id, string provinceId, string nameVi) =>
        new(id, provinceId, nameVi, "Ward", isActive: true, sortOrder: 1);

    private static AddressHamlet Hamlet(
        string id,
        string wardId,
        string nameVi,
        AddressSubdivisionKind kind) =>
        new(id, wardId, nameVi, kind, isActive: true, sortOrder: 1);

    private void ArrangePhotos(params (string Id, PhotoKind Kind)[] photos)
    {
        foreach (var (id, kind) in photos)
        {
            _availablePhotos[id] = AppTestData.Photo(id, kind: kind);
        }
    }
}
