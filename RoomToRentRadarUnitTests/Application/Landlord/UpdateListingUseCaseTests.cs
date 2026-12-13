using Microsoft.Extensions.Logging;
using RoomToRentRadar.Application.UseCases.Landlord;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Requests.Landlord;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadarUnitTests.Application.Photos;

namespace RoomToRentRadarUnitTests.Application.Landlord;

/// <summary>
/// UC-32 / US08 AC3: <c>updateListing</c> requires If-Match (428/412), scopes the load to the owner
/// (404 anti-IDOR), re-validates the photo mix, ignores <c>houseRules</c> and applies BR-LST-05 edits
/// immediately: status/reason are kept and the retired NeedsReReview flag stays false.
/// </summary>
[TestFixture]
public class UpdateListingUseCaseTests
{
    private IRoomRepository _rooms = null!;
    private IRoomPhotoRepository _photos = null!;
    private IAddressCatalogRepository _catalog = null!;
    private InlineUnitOfWork _unitOfWork = null!;
    private FakePhotoStorage _storage = null!;
    private ITravelTimeCacheRepository _travelTimeCache = null!;
    private IUserRepository _users = null!;
    private IClock _clock = null!;
    private CapturingLogger<UpdateListingUseCase> _logger = null!;
    private UpdateListingUseCase _useCase = null!;
    private readonly Dictionary<string, RoomPhoto> _photosById = new(StringComparer.Ordinal);
    private Room _room = null!;
    private IReadOnlyList<RoomPhoto> _removedPhotos = Array.Empty<RoomPhoto>();
    private List<RoomPhoto> _storedPhotos = new();

    [SetUp]
    public void SetUp()
    {
        _rooms = Substitute.For<IRoomRepository>();
        _photos = Substitute.For<IRoomPhotoRepository>();
        _catalog = Substitute.For<IAddressCatalogRepository>();
        _unitOfWork = new InlineUnitOfWork();
        _storage = new FakePhotoStorage();
        _travelTimeCache = Substitute.For<ITravelTimeCacheRepository>();
        _users = Substitute.For<IUserRepository>();
        _clock = Substitute.For<IClock>();
        _clock.UtcNow.Returns(_ => DateTime.UtcNow);
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(RoomToRentRadarUnitTests.Application.Admin.AdminModerationTestData.Landlord(
                "landlord-1", verified: true));
        _logger = new CapturingLogger<UpdateListingUseCase>();
        _useCase = new UpdateListingUseCase(
            _rooms, _photos, _unitOfWork, _storage, _travelTimeCache, _users, _clock, _logger, _catalog);

        _room = AppTestData.NewRoom("room-1", status: ListingStatus.Available, version: 3);
        _photosById.Clear();
        _removedPhotos = Array.Empty<RoomPhoto>();
        _storedPhotos = new List<RoomPhoto>();

        ArrangeAttached("p1", 0);
        ArrangeAttached("p2", 1);
        ArrangeAttached("p3", 2);

        _rooms.GetOwnedByIdAsync("room-1", "landlord-1", Arg.Any<CancellationToken>()).Returns(_room);
        _rooms.UpdateAsync(Arg.Any<Room>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        _photos
            .ListOwnedByIdsAsync(Arg.Any<string>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var landlordId = call.Arg<string>();
                var ids = call.Arg<IReadOnlyCollection<string>>();
                return Task.FromResult<IReadOnlyList<RoomPhoto>>(ids
                    .Where(_photosById.ContainsKey)
                    .Select(id => _photosById[id])
                    .Where(photo => photo.UploadedByUserId == landlordId)
                    .ToList());
            });
        _photos
            .RemoveNotInListAsync(Arg.Any<string>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(_removedPhotos));
        _photos
            .AttachAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Do<IReadOnlyList<string>>(ids =>
                _storedPhotos = ids
                    .Select((id, index) => AppTestData.Attached(_photosById[id], "room-1", index))
                    .ToList()), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        _photos
            .ListByRoomAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<IReadOnlyList<RoomPhoto>>(_storedPhotos));
    }

    [Test]
    public async Task ExecuteAsync_MissingIfMatch_ThrowsIfMatchRequired()
    {
        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(Command(ifMatch: null, "p1", "p2", "p3")),
            Throws.TypeOf<IfMatchRequiredException>());

        await _rooms.DidNotReceiveWithAnyArgs().GetOwnedByIdAsync(default!, default!, default);
        Assert.That(_unitOfWork.Executions, Is.Zero);
    }

    [Test]
    public async Task ExecuteAsync_NonNumericIfMatch_ThrowsEtagMismatch()
    {
        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(Command(ifMatch: "not-a-version", "p1", "p2", "p3")),
            Throws.TypeOf<EtagMismatchException>());
    }

    // ADR-012 §5: If-Match uses strong comparison, so a weak ETag never matches.
    [Test]
    public async Task ExecuteAsync_WeakIfMatch_ThrowsEtagMismatchWithoutLoadingRoom()
    {
        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(Command(ifMatch: "W/\"3\"", "p1", "p2", "p3")),
            Throws.TypeOf<EtagMismatchException>());

        await _rooms.DidNotReceiveWithAnyArgs().GetOwnedByIdAsync(default!, default!, default);
        Assert.That(_unitOfWork.Executions, Is.Zero);
    }

    [Test]
    public async Task ExecuteAsync_StaleIfMatch_ThrowsEtagMismatch()
    {
        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(Command(ifMatch: "\"2\"", "p1", "p2", "p3")),
            Throws.TypeOf<EtagMismatchException>());

        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_RoomOfAnotherLandlord_ThrowsRoomNotFound()
    {
        _rooms.GetOwnedByIdAsync("room-1", "landlord-1", Arg.Any<CancellationToken>()).Returns((Room?)null);

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(Command(ifMatch: "\"3\"", "p1", "p2", "p3")),
            Throws.TypeOf<EntityNotFoundException>().With.Property("ErrorCode").EqualTo("ROOM_NOT_FOUND"));
    }

    [Test]
    public async Task ExecuteAsync_AdminLockedLandlord_ThrowsAccountLockedWithoutLoadingOrSaving()
    {
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(RoomToRentRadarUnitTests.Application.Admin.AdminModerationTestData.Landlord(
                "landlord-1", isLockedByAdmin: true));

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(Command(ifMatch: "\"3\"", "p1", "p2", "p3")),
            Throws.TypeOf<AccountLockedException>());

        await _rooms.DidNotReceiveWithAnyArgs().GetOwnedByIdAsync(default!, default!, default);
        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
        Assert.That(_unitOfWork.Executions, Is.Zero);
    }

    [Test]
    public async Task ExecuteAsync_UnverifiedLandlord_ThrowsLandlordNotApprovedWithoutSaving()
    {
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(RoomToRentRadarUnitTests.Application.Admin.AdminModerationTestData.Landlord(
                "landlord-1", verified: false));

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(Command(ifMatch: "\"3\"", "p1", "p2", "p3")),
            Throws.TypeOf<LandlordNotApprovedException>());

        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_ReorderedPhotos_DoesNotRaiseNeedsReReview()
    {
        var result = await _useCase.ExecuteAsync(Command(ifMatch: "\"3\"", "p3", "p1", "p2"));

        Assert.Multiple(() =>
        {
            Assert.That(_room.NeedsReReview, Is.False, "BR-LST-05: đổi thứ tự ảnh không phải thay đổi material.");
            Assert.That(result.Listing.PhotoIds, Is.EqualTo(new[] { "p3", "p1", "p2" }));
            Assert.That(result.Photos.Select(photo => photo.SortOrder), Is.EqualTo(new[] { 0, 1, 2 }));
            Assert.That(result.Version, Is.EqualTo(4));
            Assert.That(_unitOfWork.Executions, Is.EqualTo(1));
        });

        await _photos.Received(1).AttachAsync(
            "landlord-1", "room-1",
            Arg.Is<IReadOnlyList<string>>(ids => ids.SequenceEqual(new[] { "p3", "p1", "p2" })),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_NewPhotoOnAvailable_KeepsStatusAvailableWithoutReReview()
    {
        _photosById["p4"] = AppTestData.Photo("p4");

        var result = await _useCase.ExecuteAsync(Command(ifMatch: "\"3\"", "p1", "p2", "p3", "p4"));

        Assert.Multiple(() =>
        {
            Assert.That(_room.Status, Is.EqualTo(ListingStatus.Available),
                "BR-LST-05: sửa tin Available áp dụng ngay, không quay lại hàng chờ.");
            Assert.That(_room.NeedsReReview, Is.False,
                "BR-LST-05: cờ NeedsReReview đã ngừng dùng cho tin mới.");
            Assert.That(result.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(result.Listing.PhotoIds, Has.Count.EqualTo(4));
        });
    }

    [Test]
    public async Task ExecuteAsync_DroppedPhotos_AreRemovedAndTheirFilesDeletedAfterCommit()
    {
        var dropped = AppTestData.Attached(AppTestData.Photo("p4"), "room-1", 3);
        _photosById["p4"] = dropped;
        _removedPhotos = new[] { dropped };

        var result = await _useCase.ExecuteAsync(Command(ifMatch: "\"3\"", "p1", "p2", "p3"));

        Assert.Multiple(() =>
        {
            Assert.That(result.Listing.PhotoIds, Is.EqualTo(new[] { "p1", "p2", "p3" }));
            Assert.That(_storage.DeletedKeys, Is.EquivalentTo(new[]
            {
                "rooms/2026/11/p4/original.jpg",
                "rooms/2026/11/p4/medium.jpg",
                "rooms/2026/11/p4/thumb.jpg"
            }));
        });

        await _photos.Received(1).RemoveNotInListAsync(
            "room-1",
            Arg.Is<IReadOnlyCollection<string>>(ids => ids.SequenceEqual(new[] { "p1", "p2", "p3" })),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_FileCleanupFails_StillSucceedsAndLogsEveryFailure()
    {
        var dropped = AppTestData.Attached(AppTestData.Photo("p4"), "room-1", 3);
        _photosById["p4"] = dropped;
        _removedPhotos = new[] { dropped };
        _storage.DeleteFailure = new IOException("disk full");

        var result = await _useCase.ExecuteAsync(Command(ifMatch: "\"3\"", "p1", "p2", "p3"));

        Assert.Multiple(() =>
        {
            Assert.That(result.Listing.PhotoIds, Is.EqualTo(new[] { "p1", "p2", "p3" }),
                "DB là source of truth; lỗi xoá file sau commit là best-effort.");
            Assert.That(_logger.Entries, Has.Count.EqualTo(3), "Mỗi lỗi xoá file phải được log.");
            Assert.That(_logger.Entries.All(entry => entry.Level == LogLevel.Warning), Is.True);
            Assert.That(_logger.Entries.Any(entry =>
                    entry.Message.Contains("rooms/2026/11/p4/", StringComparison.Ordinal)
                    && entry.Message.Contains("IOException", StringComparison.Ordinal)),
                Is.True);
        });
    }

    [Test]
    public async Task ExecuteAsync_HouseRulesInPayload_AreIgnored()
    {
        var existingRules = AppTestData.HouseRulesVersion();
        _room = AppTestData.NewRoom(
            "room-1", status: ListingStatus.Available, version: 3, houseRules: existingRules);
        _rooms.GetOwnedByIdAsync("room-1", "landlord-1", Arg.Any<CancellationToken>()).Returns(_room);

        var payloadRules = AppTestData.HouseRules() with { GuestPolicy = GuestPolicy.NotAllowed };
        var command = Command(ifMatch: "\"3\"", "p1", "p2", "p3") with
        {
            Listing = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }, houseRules: payloadRules)
        };

        var result = await _useCase.ExecuteAsync(command);

        Assert.Multiple(() =>
        {
            Assert.That(_room.CurrentHouseRules, Is.SameAs(existingRules),
                "BR-HR-02: updateListing bỏ qua houseRules; current version giữ nguyên.");
            Assert.That(result.HouseRules, Is.Not.Null);
            Assert.That(result.HouseRules!.VersionNumber, Is.EqualTo(1));
            Assert.That(result.HouseRules.GuestPolicy, Is.EqualTo(GuestPolicy.DaytimeOnly));
        });
    }

    [Test]
    public async Task ExecuteAsync_RejectedListing_EditKeepsRejectedStatusAndReason()
    {
        _room = AppTestData.NewRoom(
            "room-1", status: ListingStatus.Rejected, version: 3, statusReason: "Ảnh mờ, thiếu thông tin.");
        _rooms.GetOwnedByIdAsync("room-1", "landlord-1", Arg.Any<CancellationToken>()).Returns(_room);

        var result = await _useCase.ExecuteAsync(Command(ifMatch: "\"3\"", "p1", "p2", "p3"));

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ListingStatus.Rejected),
                "BR-LST-05: hàng chờ duyệt lại đã bỏ, sửa tin Rejected không mở lại PendingReview.");
            Assert.That(result.StatusReason, Is.EqualTo("Ảnh mờ, thiếu thông tin."),
                "BR-LST-05: lý do lưu trữ được giữ nguyên.");
        });
    }

    [Test]
    public async Task ExecuteAsync_SuspendedListing_StaysSuspendedUntilResubmit()
    {
        _room = AppTestData.NewRoom(
            "room-1", status: ListingStatus.Suspended, version: 3, statusReason: "Khiếu nại đang xử lý.");
        _rooms.GetOwnedByIdAsync("room-1", "landlord-1", Arg.Any<CancellationToken>()).Returns(_room);

        var result = await _useCase.ExecuteAsync(Command(ifMatch: "\"3\"", "p1", "p2", "p3"));

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ListingStatus.Suspended),
                "BR-LST-04: Suspended chỉ đổi qua resubmit, sửa nội dung không đổi trạng thái.");
            Assert.That(result.StatusReason, Is.EqualTo("Khiếu nại đang xử lý."));
        });
    }

    [Test]
    public async Task ExecuteAsync_PhotoAlreadyAttachedToAnotherRoom_ThrowsValidationFailed()
    {
        _photosById["p4"] = AppTestData.Attached(AppTestData.Photo("p4"), "room-other", 0);

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(Command(ifMatch: "\"3\"", "p1", "p2", "p3", "p4")),
            Throws.TypeOf<DomainValidationException>().With.Property("ErrorCode").EqualTo("VALIDATION_FAILED"));
    }

    [Test]
    public async Task ExecuteAsync_UpdateAndAttachRunInsideOneUnitOfWork()
    {
        await _useCase.ExecuteAsync(Command(ifMatch: "\"3\"", "p1", "p2", "p3"));

        Assert.That(_unitOfWork.Executions, Is.EqualTo(1));
        await _rooms.Received(1).UpdateAsync(_room, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_UndefinedFurnishingEnum_ThrowsDomainValidationException()
    {
        // Room.UpdateDetails re-runs EnsureInvariants, so an out-of-range enum is rejected on edit too
        // (GUARDRAILS 1.5.1 -> INVALID_FURNISHING) and nothing is written.
        var command = Command(ifMatch: "\"3\"", "p1", "p2", "p3") with
        {
            Listing = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with { Furnishing = (Furnishing)999 }
        };

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(command),
            Throws.TypeOf<DomainValidationException>()
                .With.Property(nameof(DomainValidationException.ErrorCode)).EqualTo("INVALID_FURNISHING"));
        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
        Assert.That(_unitOfWork.Executions, Is.Zero);
    }

    [Test]
    public async Task ExecuteAsync_WhenPinCoordinatesChange_InvalidatesTravelTimeCacheInsideUnitOfWork()
    {
        var movedRequest = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Location = new RoomToRentRadar.Ports.Contracts.Responses.Rooms.GeoPointDto(_room.Latitude + 0.005, _room.Longitude + 0.005)
        };
        var command = new UpdateListingCommand("landlord-1", "room-1", "\"3\"", movedRequest);

        await _useCase.ExecuteAsync(command);

        await _travelTimeCache.Received(1).InvalidateByRoomIdAsync("room-1", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_WhenPinCoordinatesUnchanged_DoesNotInvalidateTravelTimeCache()
    {
        await _useCase.ExecuteAsync(Command(ifMatch: "\"3\"", "p1", "p2", "p3"));

        await _travelTimeCache.DidNotReceiveWithAnyArgs().InvalidateByRoomIdAsync(default!, default);
    }

    // ----------------------------------------------------------------- T08.8 catalog address (BR-ADDR-02/03)

    [Test]
    public async Task CatalogAddress_UpdatesRoomCatalogFields()
    {
        ArrangeCatalog("19", "05455");
        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Address = new AddressDto(
                AddressLine: "Số 18 Ngõ 12",
                Ward: "Bogus",
                District: "TP. Thái Nguyên",
                ProvinceId: "19",
                ProvinceName: "Fake",
                WardId: "05455",
                WardName: "Fake")
        };

        var result = await _useCase.ExecuteAsync(
            new UpdateListingCommand("landlord-1", "room-1", "\"3\"", request));

        Assert.Multiple(() =>
        {
            Assert.That(_room.Ward, Is.EqualTo("Phường Quyết Thắng"), "BR-ADDR-03: tên phường lấy từ catalog.");
            Assert.That(_room.ProvinceId, Is.EqualTo("19"));
            Assert.That(_room.ProvinceName, Is.EqualTo("Tỉnh Thái Nguyên"));
            Assert.That(_room.WardId, Is.EqualTo("05455"));
            Assert.That(_room.WardName, Is.EqualTo("Phường Quyết Thắng"));
            Assert.That(_room.District, Is.EqualTo("Tỉnh Thái Nguyên"),
                "BR-ADDR-03: catalog mode bỏ qua quận/huyện client gửi và dùng tên tỉnh.");
            Assert.That(_room.NeedsReReview, Is.False,
                "BR-LST-05: edits apply immediately; the retired re-review flag stays false.");
            Assert.That(result.Listing.Address.ProvinceId, Is.EqualTo("19"));
            Assert.That(result.Listing.Address.WardName, Is.EqualTo("Phường Quyết Thắng"));
        });

        await _rooms.Received(1).UpdateAsync(_room, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task LegacyEdit_UnchangedWardAndDistrict_PreservesBackfilledCatalogIds()
    {
        // H2: the current MAUI app (no T08.9) sends no catalog ids. Editing only the rent of a
        // backfilled room must not wipe ProvinceId/WardId.
        var room = BackfilledRoom();
        _rooms.GetOwnedByIdAsync("room-1", "landlord-1", Arg.Any<CancellationToken>()).Returns(room);

        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            MonthlyRentVnd = 1_900_000L
        };

        await _useCase.ExecuteAsync(
            new UpdateListingCommand("landlord-1", "room-1", "\"3\"", request));

        Assert.Multiple(() =>
        {
            Assert.That(room.ProvinceId, Is.EqualTo("19"), "BR-ADDR-04: giữ catalog id đã backfill.");
            Assert.That(room.ProvinceName, Is.EqualTo("Tỉnh Thái Nguyên"));
            Assert.That(room.WardId, Is.EqualTo("05443"));
            Assert.That(room.WardName, Is.EqualTo("Phường Phan Đình Phùng"));
            Assert.That(room.Ward, Is.EqualTo("Tân Thịnh"), "Ward hiển thị legacy không đổi.");
            Assert.That(room.District, Is.EqualTo("TP. Thái Nguyên"));
        });
        await _catalog.DidNotReceiveWithAnyArgs().GetProvinceByIdAsync(default!, default);
    }

    [Test]
    public async Task LegacyEdit_ChangedWard_ClearsCatalogIds()
    {
        // BR-ADDR-04: a legacy payload that changes Ward/District cannot be mapped to the catalog,
        // so the stale catalog ids are cleared.
        var room = BackfilledRoom();
        _rooms.GetOwnedByIdAsync("room-1", "landlord-1", Arg.Any<CancellationToken>()).Returns(room);

        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Address = new AddressDto("Tân Thịnh", "Đồng Quang", "TP. Thái Nguyên")
        };

        await _useCase.ExecuteAsync(
            new UpdateListingCommand("landlord-1", "room-1", "\"3\"", request));

        Assert.Multiple(() =>
        {
            Assert.That(room.ProvinceId, Is.Null);
            Assert.That(room.WardId, Is.Null);
            Assert.That(room.Ward, Is.EqualTo("Đồng Quang"));
        });
    }

    private static Room BackfilledRoom() => Room.Reconstitute(
        "room-1", "landlord-1", "Phòng kiểm thử US08", RoomType.BoardingRoom,
        1_800_000L, 1_800_000L, 20.0, "Tân Thịnh", "Tân Thịnh", "TP. Thái Nguyên",
        21.5851, 105.8066, ListingStatus.Available,
        AppTestData.Now.AddDays(-1), AppTestData.Now, version: 3,
        provinceId: "19", provinceName: "Tỉnh Thái Nguyên",
        wardId: "05443", wardName: "Phường Phan Đình Phùng");

    [Test]
    public async Task UnsupportedProvince_ThrowsUsesCaseErrorAndDoesNotUpdate()
    {
        _catalog.GetProvinceByIdAsync("01", Arg.Any<CancellationToken>())
            .Returns(Province("01", "Thành phố Hà Nội", isListingSupported: false));

        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Address = new AddressDto("Số 1", "Ward", "District", ProvinceId: "01", WardId: "01840")
        };

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await _useCase.ExecuteAsync(
                new UpdateListingCommand("landlord-1", "room-1", "\"3\"", request)));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo("UNSUPPORTED_LISTING_PROVINCE"));
            Assert.That(_unitOfWork.Executions, Is.Zero);
        });
        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task OnlyWardId_ThrowsInvalidAddressSelection()
    {
        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Address = new AddressDto("Số 1", "Ward", "District", WardId: "05455")
        };

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await _useCase.ExecuteAsync(
                new UpdateListingCommand("landlord-1", "room-1", "\"3\"", request)));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo("INVALID_ADDRESS_SELECTION"));
            Assert.That(_unitOfWork.Executions, Is.Zero);
        });
        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ProvinceNotFound_ThrowsInvalidAddressSelection()
    {
        _catalog.GetProvinceByIdAsync("19", Arg.Any<CancellationToken>()).Returns((AddressProvince?)null);

        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Address = new AddressDto("Số 1", "Ward", "District", ProvinceId: "19", WardId: "05455")
        };

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await _useCase.ExecuteAsync(
                new UpdateListingCommand("landlord-1", "room-1", "\"3\"", request)));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo("INVALID_ADDRESS_SELECTION"));
            Assert.That(_unitOfWork.Executions, Is.Zero);
        });
        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task InactiveProvince_ThrowsInvalidAddressSelection()
    {
        // BR-ADDR-03: catalog records must be active, not just resolvable.
        _catalog.GetProvinceByIdAsync("19", Arg.Any<CancellationToken>())
            .Returns(new AddressProvince(
                "19", "Tỉnh Thái Nguyên", "Tỉnh Thái Nguyên", "Province",
                isActive: false, isListingSupported: true, sortOrder: 1));

        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Address = new AddressDto("Số 1", "Ward", "District", ProvinceId: "19", WardId: "05455")
        };

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await _useCase.ExecuteAsync(
                new UpdateListingCommand("landlord-1", "room-1", "\"3\"", request)));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo("INVALID_ADDRESS_SELECTION"));
            Assert.That(_unitOfWork.Executions, Is.Zero);
        });
        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task WardNotFound_ThrowsInvalidAddressSelection()
    {
        _catalog.GetProvinceByIdAsync("19", Arg.Any<CancellationToken>())
            .Returns(Province("19", "Tỉnh Thái Nguyên"));
        _catalog.GetWardByIdAsync("05455", Arg.Any<CancellationToken>()).Returns((AddressWard?)null);

        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Address = new AddressDto("Số 1", "Ward", "District", ProvinceId: "19", WardId: "05455")
        };

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await _useCase.ExecuteAsync(
                new UpdateListingCommand("landlord-1", "room-1", "\"3\"", request)));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo("INVALID_ADDRESS_SELECTION"));
            Assert.That(_unitOfWork.Executions, Is.Zero);
        });
        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task InactiveWard_ThrowsInvalidAddressSelection()
    {
        _catalog.GetProvinceByIdAsync("19", Arg.Any<CancellationToken>())
            .Returns(Province("19", "Tỉnh Thái Nguyên"));
        _catalog.GetWardByIdAsync("05455", Arg.Any<CancellationToken>())
            .Returns(new AddressWard("05455", "19", "Phường Quyết Thắng", "Ward", isActive: false, sortOrder: 1));

        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Address = new AddressDto("Số 1", "Ward", "District", ProvinceId: "19", WardId: "05455")
        };

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await _useCase.ExecuteAsync(
                new UpdateListingCommand("landlord-1", "room-1", "\"3\"", request)));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo("INVALID_ADDRESS_SELECTION"));
            Assert.That(_unitOfWork.Executions, Is.Zero);
        });
        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task HamletNotFound_ThrowsInvalidAddressSelection()
    {
        ArrangeCatalog("19", "05455");
        _catalog.GetHamletByIdAsync("05455-STR-Z115", Arg.Any<CancellationToken>())
            .Returns((AddressHamlet?)null);

        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Address = new AddressDto(
                "Số 1", "Ward", "District", ProvinceId: "19", WardId: "05455", HamletId: "05455-STR-Z115")
        };

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await _useCase.ExecuteAsync(
                new UpdateListingCommand("landlord-1", "room-1", "\"3\"", request)));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo("INVALID_ADDRESS_SELECTION"));
            Assert.That(_unitOfWork.Executions, Is.Zero);
        });
        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task InactiveHamlet_ThrowsInvalidAddressSelection()
    {
        ArrangeCatalog("19", "05455");
        _catalog.GetHamletByIdAsync("05455-STR-Z115", Arg.Any<CancellationToken>())
            .Returns(new AddressHamlet(
                "05455-STR-Z115", "05455", "Đường Z115", AddressSubdivisionKind.Street, isActive: false, sortOrder: 1));

        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with
        {
            Address = new AddressDto(
                "Số 1", "Ward", "District", ProvinceId: "19", WardId: "05455", HamletId: "05455-STR-Z115")
        };

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await _useCase.ExecuteAsync(
                new UpdateListingCommand("landlord-1", "room-1", "\"3\"", request)));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo("INVALID_ADDRESS_SELECTION"));
            Assert.That(_unitOfWork.Executions, Is.Zero);
        });
        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    private void ArrangeCatalog(string provinceId, string wardId)
    {
        _catalog.GetProvinceByIdAsync(provinceId, Arg.Any<CancellationToken>())
            .Returns(Province(provinceId, "Tỉnh Thái Nguyên"));
        _catalog.GetWardByIdAsync(wardId, Arg.Any<CancellationToken>())
            .Returns(Ward(wardId, provinceId, "Phường Quyết Thắng"));
    }

    private static AddressProvince Province(string id, string nameVi, bool isListingSupported = true) =>
        new(id, nameVi, nameVi, "Province", isActive: true, isListingSupported, sortOrder: 1);

    private static AddressWard Ward(string id, string provinceId, string nameVi) =>
        new(id, provinceId, nameVi, "Ward", isActive: true, sortOrder: 1);

    private UpdateListingCommand Command(string? ifMatch, params string[] photoIds) =>
        new("landlord-1", "room-1", ifMatch, AppTestData.ListingRequest(photoIds));

    private void ArrangeAttached(string id, int sortOrder) =>
        _photosById[id] = AppTestData.Attached(AppTestData.Photo(id), "room-1", sortOrder);
}
