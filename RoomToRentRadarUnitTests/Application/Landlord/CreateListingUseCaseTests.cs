using Microsoft.Extensions.Logging;
using RoomToRentRadar.Application.UseCases.Landlord;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Events;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Requests.Landlord;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;
using RoomToRentRadarUnitTests.Application.Admin;
using RoomToRentRadarUnitTests.Application.Photos;

namespace RoomToRentRadarUnitTests.Application.Landlord;

/// <summary>
/// UC-30 / US08 AC1–AC2: <c>createListing</c> reloads the caller from the DB (BR-AUTH-03), enforces
/// BR-LST-11 before and inside the transaction, validates the BR-MED-01 photo mix and BR-MED-03
/// ownership/expiry rules, builds an <c>Available</c> aggregate with house-rules v1, inserts room +
/// attach in one unit of work, and publishes <c>ListingPublished</c> only after the commit.
/// </summary>
[TestFixture]
public class CreateListingUseCaseTests
{
    private static readonly DateTime FixedNow = AdminModerationTestData.Now;

    private IRoomRepository _rooms = null!;
    private IRoomPhotoRepository _photos = null!;
    private IUserRepository _users = null!;
    private IDomainEventPublisher _events = null!;
    private IClock _clock = null!;
    private InlineUnitOfWork _unitOfWork = null!;
    private FakePhotoStorage _storage = null!;
    private CapturingLogger<CreateListingUseCase> _logger = null!;
    private CreateListingUseCase _useCase = null!;
    private readonly Dictionary<string, RoomPhoto> _availablePhotos = new(StringComparer.Ordinal);
    private List<RoomPhoto> _storedPhotos = new();

    [SetUp]
    public void SetUp()
    {
        _rooms = Substitute.For<IRoomRepository>();
        _photos = Substitute.For<IRoomPhotoRepository>();
        _users = Substitute.For<IUserRepository>();
        _events = Substitute.For<IDomainEventPublisher>();
        _clock = Substitute.For<IClock>();
        _unitOfWork = new InlineUnitOfWork();
        _storage = new FakePhotoStorage();
        _logger = new CapturingLogger<CreateListingUseCase>();
        _useCase = new CreateListingUseCase(
            _rooms, _photos, _unitOfWork, _storage, _users, _events, _clock, _logger);
        _availablePhotos.Clear();
        _storedPhotos = new List<RoomPhoto>();

        _clock.UtcNow.Returns(FixedNow);
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord("landlord-1", verified: true));
        _events.PublishListingPublishedAsync(Arg.Any<ListingPublished>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        _rooms.CountNonArchivedByLandlordAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(0));
        _rooms.AddAsync(Arg.Any<Room>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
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
    public async Task ExecuteAsync_ValidRequest_CreatesAvailableListingWithChildrenAndHouseRulesV1()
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
            Assert.That(added.Status, Is.EqualTo(ListingStatus.Available), "BR-LST-04: verified landlord publishes directly.");
            Assert.That(added.PublishedAtUtc, Is.EqualTo(FixedNow), "BR-LST-06: published at creation.");
            Assert.That(added.VerifiedAtUtc, Is.EqualTo(FixedNow), "BR-LST-06: verified at creation.");
            Assert.That(added.VerifiedByUserId, Is.Null, "The landlord, not an Admin, is the publisher.");
            Assert.That(added.IsSafetyVerified, Is.False, "BR-LST-08: safety features are not Admin-confirmed yet.");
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
            Assert.That(result.Status, Is.EqualTo(ListingStatus.Available));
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
    public async Task ExecuteAsync_MissingUser_ThrowsForbiddenRoleWithoutWritingOrPublishing()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>()).Returns((User?)null);

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(
                new CreateListingCommand("landlord-1", AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }))),
            Throws.TypeOf<ForbiddenRoleException>());

        await _rooms.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
        await _photos.DidNotReceiveWithAnyArgs().AttachAsync(default!, default!, default!, default);
        await _events.DidNotReceiveWithAnyArgs().PublishListingPublishedAsync(default!, default);
        Assert.That(_unitOfWork.Executions, Is.Zero);
    }

    [Test]
    public async Task ExecuteAsync_LockedLandlord_ThrowsAccountLockedBeforeWriting()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord("landlord-1", lockoutEndUtc: FixedNow.AddMinutes(5)));

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(
                new CreateListingCommand("landlord-1", AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }))),
            Throws.TypeOf<AccountLockedException>());

        await _rooms.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
        await _events.DidNotReceiveWithAnyArgs().PublishListingPublishedAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_AdminLockedLandlord_ThrowsAccountLockedBeforeWriting()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord("landlord-1", isLockedByAdmin: true));

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(
                new CreateListingCommand("landlord-1", AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }))),
            Throws.TypeOf<AccountLockedException>());

        await _rooms.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
        await _events.DidNotReceiveWithAnyArgs().PublishListingPublishedAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_LockedLandlordWithMissingAddress_ReturnsAccountLockedBeforeValidation()
    {
        // M2: the DB trust gate runs before payload validation, so a blocked account never gets a 400.
        var request = AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }) with { Address = null! };
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord("landlord-1", isLockedByAdmin: true));

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(new CreateListingCommand("landlord-1", request)),
            Throws.TypeOf<AccountLockedException>());

        await _rooms.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_LockDuringTransaction_RechecksAccountAndDoesNotWrite()
    {
        // M3: a lock that lands after the first guard but before commit must abort the write.
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(
                Task.FromResult<User?>(AdminModerationTestData.Landlord("landlord-1", verified: true)),
                Task.FromResult<User?>(AdminModerationTestData.Landlord("landlord-1", isLockedByAdmin: true)));

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(
                new CreateListingCommand("landlord-1", AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }))),
            Throws.TypeOf<AccountLockedException>());

        await _rooms.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
        await _photos.DidNotReceiveWithAnyArgs().AttachAsync(default!, default!, default!, default);
        await _events.DidNotReceiveWithAnyArgs().PublishListingPublishedAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_StudentRole_ThrowsForbiddenRole()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord("landlord-1", role: UserRole.Student));

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(
                new CreateListingCommand("landlord-1", AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }))),
            Throws.TypeOf<ForbiddenRoleException>());

        await _rooms.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
        await _events.DidNotReceiveWithAnyArgs().PublishListingPublishedAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_UnverifiedLandlord_ThrowsLandlordNotApproved()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord("landlord-1", verified: false));

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(
                new CreateListingCommand("landlord-1", AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }))),
            Throws.TypeOf<LandlordNotApprovedException>());

        await _rooms.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
        await _events.DidNotReceiveWithAnyArgs().PublishListingPublishedAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_QuotaReachedInsideTransaction_ThrowsLimitExceededWithoutWritingOrPublishing()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        _rooms.CountNonArchivedByLandlordAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(0), Task.FromResult(CreateListingUseCase.MaxActiveListings));

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(
                new CreateListingCommand("landlord-1", AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }))),
            Throws.TypeOf<LimitExceededException>().With.Property("ErrorCode").EqualTo("LIMIT_EXCEEDED"));

        Assert.That(_unitOfWork.Executions, Is.EqualTo(1));
        await _rooms.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
        await _photos.DidNotReceiveWithAnyArgs().AttachAsync(default!, default!, default!, default);
        await _events.DidNotReceiveWithAnyArgs().PublishListingPublishedAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_AddThrows_DoesNotPublishEvent()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        _rooms.AddAsync(Arg.Any<Room>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("insert failed")));

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(
                new CreateListingCommand("landlord-1", AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }))),
            Throws.TypeOf<InvalidOperationException>());

        await _events.DidNotReceiveWithAnyArgs().PublishListingPublishedAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_AttachThrows_DoesNotPublishEvent()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        _photos
            .AttachAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("attach failed")));

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(
                new CreateListingCommand("landlord-1", AppTestData.ListingRequest(new[] { "p1", "p2", "p3" }))),
            Throws.TypeOf<InvalidOperationException>());

        await _events.DidNotReceiveWithAnyArgs().PublishListingPublishedAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_ValidRequest_PublishesListingPublishedOnlyAfterCommit()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        var tracking = new CompletionTrackingUnitOfWork(new InlineUnitOfWork());
        var useCase = new CreateListingUseCase(
            _rooms, _photos, tracking, _storage, _users, _events, _clock, _logger);

        Room? added = null;
        _rooms.AddAsync(Arg.Do<Room>(room => added = room), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        var eventPublishedAfterCommit = false;
        _events
            .PublishListingPublishedAsync(Arg.Any<ListingPublished>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                eventPublishedAfterCommit = tracking.Completed;
                return Task.CompletedTask;
            });

        var result = await useCase.ExecuteAsync(
            new CreateListingCommand("landlord-1", AppTestData.ListingRequest(new[] { "p1", "p2", "p3" })));

        Assert.Multiple(() =>
        {
            Assert.That(tracking.Completed, Is.True);
            Assert.That(eventPublishedAfterCommit, Is.True, "C11: event only after the transaction commits.");
            Assert.That(result.Status, Is.EqualTo(ListingStatus.Available));
        });

        await _events.Received(1).PublishListingPublishedAsync(
            Arg.Is<ListingPublished>(domainEvent =>
                domainEvent.RoomId == added!.Id &&
                domainEvent.PublishedAtUtc == FixedNow),
            Arg.Is<CancellationToken>(token => token == CancellationToken.None));
    }

    [Test]
    public async Task ExecuteAsync_EventPublisherThrows_StillReturnsCreatedListingAndLogsWarning()
    {
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        _events
            .PublishListingPublishedAsync(Arg.Any<ListingPublished>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("channel down")));

        var result = await _useCase.ExecuteAsync(
            new CreateListingCommand("landlord-1", AppTestData.ListingRequest(new[] { "p1", "p2", "p3" })));

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(result.Listing.PhotoIds, Is.EqualTo(new[] { "p1", "p2", "p3" }));
            Assert.That(_logger.Entries.Any(entry =>
                    entry.Level == LogLevel.Warning &&
                    entry.Message.Contains("Failed to publish ListingPublished", StringComparison.Ordinal)),
                Is.True, "C12: a lost post-commit event is logged, never surfaced to the client.");
        });
    }

    [Test]
    public async Task ExecuteAsync_EventPublisherCancelledAfterCommit_StillReturnsCreatedListingAndLogsWarning()
    {
        // M4: the enqueue after commit must not be tied to the request cancellation token.
        ArrangePhotos(("p1", PhotoKind.Standard), ("p2", PhotoKind.Standard), ("p3", PhotoKind.Standard));
        _events
            .PublishListingPublishedAsync(Arg.Any<ListingPublished>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new OperationCanceledException("client disconnected")));

        var result = await _useCase.ExecuteAsync(
            new CreateListingCommand("landlord-1", AppTestData.ListingRequest(new[] { "p1", "p2", "p3" })));

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(result.Version, Is.EqualTo(1));
            Assert.That(_logger.Entries.Any(entry =>
                    entry.Level == LogLevel.Warning &&
                    entry.Message.Contains("Failed to publish ListingPublished", StringComparison.Ordinal)),
                Is.True, "C12: a cancelled post-commit enqueue is logged, never surfaced to the client.");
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
        _availablePhotos["p3"] = AppTestData.Photo("p3", createdAtUtc: FixedNow.AddHours(-25));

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

    private void ArrangePhotos(params (string Id, PhotoKind Kind)[] photos)
    {
        foreach (var (id, kind) in photos)
        {
            _availablePhotos[id] = AppTestData.Photo(id, kind: kind);
        }
    }

    /// <summary>Local wrapper that records when the unit of work has committed (C11 ordering assertion).</summary>
    private sealed class CompletionTrackingUnitOfWork : IUnitOfWork
    {
        private readonly IUnitOfWork _inner;

        public CompletionTrackingUnitOfWork(IUnitOfWork inner)
        {
            _inner = inner;
        }

        public bool Completed { get; private set; }

        public async Task ExecuteAsync(Func<CancellationToken, Task> action, CancellationToken ct = default)
        {
            await _inner.ExecuteAsync(action, ct);
            Completed = true;
        }
    }
}
