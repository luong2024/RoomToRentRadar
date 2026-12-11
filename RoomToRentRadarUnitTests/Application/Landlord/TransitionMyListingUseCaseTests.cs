using Microsoft.Extensions.Logging;
using RoomToRentRadar.Application.UseCases.Landlord;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Events;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Requests.Landlord;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadarUnitTests.Application.Admin;
using RoomToRentRadarUnitTests.Application.Photos;

namespace RoomToRentRadarUnitTests.Application.Landlord;

/// <summary>
/// UC-33 / BR-LST-04: the landlord transitions share If-Match (428/412), owner scoping (404) and the
/// ADR-011 state machine (409 INVALID_STATE_TRANSITION); republish also re-checks the account in the DB
/// (BR-AUTH-03) and each success persists the aggregate and returns the new ETag version. Resubmit is
/// retired (ADR-011 Addendum 2026-12-08) and always yields 409.
/// </summary>
[TestFixture]
public class TransitionMyListingUseCaseTests
{
    private IRoomRepository _rooms = null!;
    private IRoomPhotoRepository _photos = null!;
    private IUserRepository _users = null!;
    private IDomainEventPublisher _events = null!;
    private IClock _clock = null!;
    private CapturingLogger<RepublishListingUseCase> _logger = null!;
    private InlineUnitOfWork _unitOfWork = null!;
    private Room _room = null!;

    [SetUp]
    public void SetUp()
    {
        _rooms = Substitute.For<IRoomRepository>();
        _photos = Substitute.For<IRoomPhotoRepository>();
        _users = Substitute.For<IUserRepository>();
        _events = Substitute.For<IDomainEventPublisher>();
        _clock = Substitute.For<IClock>();
        _logger = new CapturingLogger<RepublishListingUseCase>();
        _unitOfWork = new InlineUnitOfWork();
        _clock.UtcNow.Returns(AdminModerationTestData.Now);
        _events.PublishListingPublishedAsync(Arg.Any<ListingPublished>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord("landlord-1", verified: true));
        _room = AppTestData.NewRoom("room-1", status: ListingStatus.Available, version: 2);
        _rooms.GetOwnedByIdAsync("room-1", "landlord-1", Arg.Any<CancellationToken>()).Returns(_room);
        _rooms.UpdateAsync(Arg.Any<Room>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        _photos
            .ListByRoomAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<RoomPhoto>());
        _rooms
            .CountNonArchivedByLandlordAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(0));
    }

    [TestCase("mark-rented", ListingStatus.Available, ListingStatus.Rented)]
    [TestCase("mark-available", ListingStatus.Rented, ListingStatus.Available)]
    [TestCase("unpublish", ListingStatus.Available, ListingStatus.Unpublished)]
    [TestCase("unpublish", ListingStatus.Rented, ListingStatus.Unpublished)]
    [TestCase("republish", ListingStatus.Unpublished, ListingStatus.Available)]
    public async Task ExecuteAsync_ValidTransition_PersistsAndReturnsNewStatus(
        string operation,
        ListingStatus from,
        ListingStatus to)
    {
        _room = AppTestData.NewRoom("room-1", status: from, version: 2);
        _rooms.GetOwnedByIdAsync("room-1", "landlord-1", Arg.Any<CancellationToken>()).Returns(_room);

        var result = await ExecuteAsync(operation, ifMatch: "\"2\"");

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(to));
            Assert.That(result.Version, Is.EqualTo(3));
            Assert.That(_room.Status, Is.EqualTo(to));
            Assert.That(_unitOfWork.Executions, Is.EqualTo(1), "Lưu aggregate chạy trong một transaction.");
        });

        await _rooms.Received(1).UpdateAsync(_room, Arg.Any<CancellationToken>());
    }

    [TestCase("mark-rented", ListingStatus.PendingReview)]
    [TestCase("mark-rented", ListingStatus.Rejected)]
    [TestCase("mark-rented", ListingStatus.Rented)]
    [TestCase("mark-rented", ListingStatus.Unpublished)]
    [TestCase("mark-rented", ListingStatus.Suspended)]
    [TestCase("mark-available", ListingStatus.PendingReview)]
    [TestCase("mark-available", ListingStatus.Rejected)]
    [TestCase("mark-available", ListingStatus.Available)]
    [TestCase("mark-available", ListingStatus.Unpublished)]
    [TestCase("mark-available", ListingStatus.Suspended)]
    [TestCase("unpublish", ListingStatus.PendingReview)]
    [TestCase("unpublish", ListingStatus.Rejected)]
    [TestCase("unpublish", ListingStatus.Unpublished)]
    [TestCase("unpublish", ListingStatus.Suspended)]
    [TestCase("republish", ListingStatus.PendingReview)]
    [TestCase("republish", ListingStatus.Rejected)]
    [TestCase("republish", ListingStatus.Available)]
    [TestCase("republish", ListingStatus.Rented)]
    [TestCase("republish", ListingStatus.Suspended)]
    [TestCase("resubmit", ListingStatus.PendingReview)]
    [TestCase("resubmit", ListingStatus.Available)]
    [TestCase("resubmit", ListingStatus.Rented)]
    [TestCase("resubmit", ListingStatus.Unpublished)]
    [TestCase("resubmit", ListingStatus.Rejected)]
    [TestCase("resubmit", ListingStatus.Suspended)]
    public async Task ExecuteAsync_WrongStartingState_ThrowsInvalidStateTransition(
        string operation,
        ListingStatus from)
    {
        _room = AppTestData.NewRoom("room-1", status: from, version: 2);
        _rooms.GetOwnedByIdAsync("room-1", "landlord-1", Arg.Any<CancellationToken>()).Returns(_room);

        await Assert.ThatAsync(
            async () => await ExecuteAsync(operation, ifMatch: "\"2\""),
            Throws.TypeOf<InvalidStateTransitionException>());

        Assert.Multiple(() =>
        {
            Assert.That(_room.Version, Is.EqualTo(2), "A rejected transition must not mutate the aggregate.");
            Assert.That(_unitOfWork.Executions, Is.Zero, "A rejected transition must not open a transaction.");
        });

        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_MissingIfMatch_ThrowsIfMatchRequired()
    {
        await Assert.ThatAsync(
            async () => await ExecuteAsync("mark-rented", ifMatch: null),
            Throws.TypeOf<IfMatchRequiredException>());

        await _rooms.DidNotReceiveWithAnyArgs().GetOwnedByIdAsync(default!, default!, default);
    }

    [Test]
    public async Task ExecuteAsync_StaleIfMatch_ThrowsEtagMismatch()
    {
        await Assert.ThatAsync(
            async () => await ExecuteAsync("mark-rented", ifMatch: "\"1\""),
            Throws.TypeOf<EtagMismatchException>());

        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_RoomOfAnotherLandlord_ThrowsRoomNotFound()
    {
        _rooms.GetOwnedByIdAsync("room-1", "landlord-1", Arg.Any<CancellationToken>()).Returns((Room?)null);

        await Assert.ThatAsync(
            async () => await ExecuteAsync("unpublish", ifMatch: "\"2\""),
            Throws.TypeOf<EntityNotFoundException>().With.Property("ErrorCode").EqualTo("ROOM_NOT_FOUND"));
    }

    // ADR-012 §5: If-Match uses strong comparison, so a weak ETag never matches.
    [Test]
    public async Task ExecuteAsync_WeakIfMatch_ThrowsEtagMismatchWithoutLoadingRoom()
    {
        await Assert.ThatAsync(
            async () => await ExecuteAsync("mark-rented", ifMatch: "W/\"2\""),
            Throws.TypeOf<EtagMismatchException>());

        await _rooms.DidNotReceiveWithAnyArgs().GetOwnedByIdAsync(default!, default!, default);
        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
        Assert.That(_unitOfWork.Executions, Is.Zero);
    }

    // BR-LST-11: republishing re-activates a listing, so it must respect the 50-listing cap.
    [Test]
    public async Task ExecuteAsync_RepublishAtCap_ThrowsLimitExceededWithoutSaving()
    {
        ArrangeRoom(ListingStatus.Unpublished, version: 2);
        _rooms
            .CountNonArchivedByLandlordAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(50));

        await Assert.ThatAsync(
            async () => await ExecuteAsync("republish", ifMatch: "\"2\""),
            Throws.TypeOf<LimitExceededException>()
                .With.Property(nameof(LimitExceededException.ErrorCode)).EqualTo("LIMIT_EXCEEDED"));

        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_RepublishBelowCap_SucceedsToAvailable()
    {
        ArrangeRoom(ListingStatus.Unpublished, version: 2);
        _rooms
            .CountNonArchivedByLandlordAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(49));

        var result = await ExecuteAsync("republish", ifMatch: "\"2\"");

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(result.Version, Is.EqualTo(3));
            Assert.That(_room.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(_unitOfWork.Executions, Is.EqualTo(1));
        });

        await _rooms.Received(1).UpdateAsync(_room, Arg.Any<CancellationToken>());
    }

    // GUARDRAILS §1.5.6 / anti-IDOR: a foreign/missing room is 404 before any cap query.
    [Test]
    public async Task ExecuteAsync_RepublishNotOwned_ThrowsRoomNotFoundBeforeCapCheck()
    {
        _rooms.GetOwnedByIdAsync("room-1", "landlord-1", Arg.Any<CancellationToken>()).Returns((Room?)null);
        _rooms
            .CountNonArchivedByLandlordAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(50));

        await Assert.ThatAsync(
            async () => await ExecuteAsync("republish", ifMatch: "\"2\""),
            Throws.TypeOf<EntityNotFoundException>().With.Property("ErrorCode").EqualTo("ROOM_NOT_FOUND"));

        await _rooms.DidNotReceiveWithAnyArgs().CountNonArchivedByLandlordAsync(default!, default);
        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    // BR-LST-04 / ADR-011: the domain state machine is checked before the abuse cap.
    [Test]
    public async Task ExecuteAsync_RepublishWrongState_ThrowsInvalidStateBeforeCapCheck()
    {
        ArrangeRoom(ListingStatus.Rejected, version: 2);
        _rooms
            .CountNonArchivedByLandlordAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(50));

        await Assert.ThatAsync(
            async () => await ExecuteAsync("republish", ifMatch: "\"2\""),
            Throws.TypeOf<InvalidStateTransitionException>());

        await _rooms.DidNotReceiveWithAnyArgs().CountNonArchivedByLandlordAsync(default!, default);
        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_RepublishPersistenceConflict_PropagatesConcurrencyConflict()
    {
        ArrangeRoom(ListingStatus.Unpublished, version: 2);
        var conflict = new ConcurrencyConflictException("someone else saved first.");
        _rooms.UpdateAsync(_room, Arg.Any<CancellationToken>()).Returns(Task.FromException(conflict));

        await Assert.ThatAsync(
            async () => await ExecuteAsync("republish", ifMatch: "\"2\""),
            Throws.Exception.SameAs(conflict));
    }

    [Test]
    public async Task ExecuteAsync_RepublishMissingUser_ThrowsForbiddenBeforeLoadingRoom()
    {
        ArrangeRoom(ListingStatus.Unpublished, version: 2);
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>()).Returns((User?)null);

        await Assert.ThatAsync(
            async () => await ExecuteAsync("republish", ifMatch: "\"2\""),
            Throws.TypeOf<ForbiddenRoleException>());

        await AssertGuardRejectedBeforeTransition();
    }

    [Test]
    public async Task ExecuteAsync_RepublishLockedLandlord_ThrowsAccountLockedBeforeLoadingRoom()
    {
        ArrangeRoom(ListingStatus.Unpublished, version: 2);
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord(
                "landlord-1", lockoutEndUtc: AdminModerationTestData.Now.AddMinutes(5)));

        await Assert.ThatAsync(
            async () => await ExecuteAsync("republish", ifMatch: "\"2\""),
            Throws.TypeOf<AccountLockedException>());

        await AssertGuardRejectedBeforeTransition();
    }

    [Test]
    public async Task ExecuteAsync_RepublishAdminLockedLandlord_ThrowsAccountLockedBeforeLoadingRoom()
    {
        ArrangeRoom(ListingStatus.Unpublished, version: 2);
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord("landlord-1", isLockedByAdmin: true));

        await Assert.ThatAsync(
            async () => await ExecuteAsync("republish", ifMatch: "\"2\""),
            Throws.TypeOf<AccountLockedException>());

        await AssertGuardRejectedBeforeTransition();
    }

    [Test]
    public async Task ExecuteAsync_RepublishUnverifiedLandlord_ThrowsLandlordNotApprovedBeforeLoadingRoom()
    {
        ArrangeRoom(ListingStatus.Unpublished, version: 2);
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord("landlord-1", verified: false));

        await Assert.ThatAsync(
            async () => await ExecuteAsync("republish", ifMatch: "\"2\""),
            Throws.TypeOf<LandlordNotApprovedException>());

        await AssertGuardRejectedBeforeTransition();
    }

    [Test]
    public async Task ExecuteAsync_MarkAvailableLockedLandlord_ThrowsAccountLockedBeforeLoadingRoom()
    {
        ArrangeRoom(ListingStatus.Rented, version: 2);
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord("landlord-1", isLockedByAdmin: true));

        await Assert.ThatAsync(
            async () => await ExecuteAsync("mark-available", ifMatch: "\"2\""),
            Throws.TypeOf<AccountLockedException>());

        await AssertGuardRejectedBeforeTransition();
    }

    [Test]
    public async Task ExecuteAsync_MarkAvailableUnverifiedLandlord_ThrowsLandlordNotApprovedBeforeLoadingRoom()
    {
        ArrangeRoom(ListingStatus.Rented, version: 2);
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord("landlord-1", verified: false));

        await Assert.ThatAsync(
            async () => await ExecuteAsync("mark-available", ifMatch: "\"2\""),
            Throws.TypeOf<LandlordNotApprovedException>());

        await AssertGuardRejectedBeforeTransition();
    }

    [Test]
    public async Task ExecuteAsync_RepublishLockDuringTransaction_RechecksAccountAndDoesNotSave()
    {
        ArrangeRoom(ListingStatus.Unpublished, version: 2);
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(
                Task.FromResult<User?>(AdminModerationTestData.Landlord("landlord-1", verified: true)),
                Task.FromResult<User?>(AdminModerationTestData.Landlord("landlord-1", isLockedByAdmin: true)));

        await Assert.ThatAsync(
            async () => await ExecuteAsync("republish", ifMatch: "\"2\""),
            Throws.TypeOf<AccountLockedException>());

        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
        Assert.That(_unitOfWork.Executions, Is.EqualTo(1), "The guard re-check runs inside the transaction.");
    }

    [Test]
    public async Task ExecuteAsync_RepublishAdminRole_IsAllowed()
    {
        ArrangeRoom(ListingStatus.Unpublished, version: 2);
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord("landlord-1", role: UserRole.Admin, verified: true));

        var result = await ExecuteAsync("republish", ifMatch: "\"2\"");

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(_room.Status, Is.EqualTo(ListingStatus.Available));
        });
    }

    [Test]
    public async Task ExecuteAsync_RepublishStudentRole_ThrowsForbiddenRoleBeforeLoadingRoom()
    {
        ArrangeRoom(ListingStatus.Unpublished, version: 2);
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord("landlord-1", role: UserRole.Student));

        await Assert.ThatAsync(
            async () => await ExecuteAsync("republish", ifMatch: "\"2\""),
            Throws.TypeOf<ForbiddenRoleException>());

        await AssertGuardRejectedBeforeTransition();
    }

    [Test]
    public async Task ExecuteAsync_FirstRepublishOfLegacyRoom_SetsTimestampsAndPublishesOnceAfterCommit()
    {
        ArrangeRoom(ListingStatus.Unpublished, version: 2);
        Assert.That(_room.PublishedAtUtc, Is.Null);
        var eventPublishedAfterCommit = false;
        _events
            .PublishListingPublishedAsync(Arg.Any<ListingPublished>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                eventPublishedAfterCommit = _unitOfWork.Executions == 1;
                return Task.CompletedTask;
            });

        var result = await ExecuteAsync("republish", ifMatch: "\"2\"");

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(_room.PublishedAtUtc, Is.EqualTo(AdminModerationTestData.Now));
            Assert.That(_room.VerifiedAtUtc, Is.EqualTo(AdminModerationTestData.Now));
            Assert.That(eventPublishedAfterCommit, Is.True, "ListingPublished must fire after the commit.");
        });

        await _events.Received(1).PublishListingPublishedAsync(
            Arg.Is<ListingPublished>(domainEvent =>
                domainEvent.RoomId == "room-1" &&
                domainEvent.PublishedAtUtc == AdminModerationTestData.Now),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_RepublishOfAlreadyPublishedRoom_KeepsTimestampsAndDoesNotPublish()
    {
        var firstPublishedAt = AdminModerationTestData.Now.AddDays(-3);
        _room = AppTestData.NewRoom(
            "room-1",
            status: ListingStatus.Unpublished,
            version: 2,
            publishedAtUtc: firstPublishedAt,
            verifiedAtUtc: firstPublishedAt);
        _rooms.GetOwnedByIdAsync("room-1", "landlord-1", Arg.Any<CancellationToken>()).Returns(_room);

        var result = await ExecuteAsync("republish", ifMatch: "\"2\"");

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(_room.PublishedAtUtc, Is.EqualTo(firstPublishedAt));
            Assert.That(_room.VerifiedAtUtc, Is.EqualTo(firstPublishedAt));
        });

        await _events.DidNotReceiveWithAnyArgs().PublishListingPublishedAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_RepublishEventPublisherThrows_StillReturnsAvailableAndLogsWarning()
    {
        ArrangeRoom(ListingStatus.Unpublished, version: 2);
        _events
            .PublishListingPublishedAsync(Arg.Any<ListingPublished>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("channel down")));

        var result = await ExecuteAsync("republish", ifMatch: "\"2\"");

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(_room.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(_logger.Entries, Has.Some.Matches<CapturingLogEntry>(entry =>
                entry.Level == LogLevel.Warning &&
                entry.Message.Contains("periodic alert sweep", StringComparison.Ordinal)));
        });
    }

    private async Task AssertGuardRejectedBeforeTransition()
    {
        await _rooms.DidNotReceiveWithAnyArgs().GetOwnedByIdAsync(default!, default!, default);
        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
        Assert.That(_unitOfWork.Executions, Is.Zero, "A blocked publish must not open a transaction.");
    }

    private void ArrangeRoom(ListingStatus status, int version)
    {
        _room = AppTestData.NewRoom("room-1", status: status, version: version);
        _rooms.GetOwnedByIdAsync("room-1", "landlord-1", Arg.Any<CancellationToken>()).Returns(_room);
    }

    private Task<MyListingDetailDto> ExecuteAsync(string operation, string? ifMatch)
    {
        var command = new TransitionMyListingCommand("landlord-1", "room-1", ifMatch);
        var storage = new FakePhotoStorage();

        return operation switch
        {
            "mark-rented" => new MarkListingRentedUseCase(_rooms, _photos, _unitOfWork, storage).ExecuteAsync(command),
            "mark-available" => new MarkListingAvailableUseCase(
                _rooms, _photos, _unitOfWork, storage, _users, _clock).ExecuteAsync(command),
            "unpublish" => new UnpublishListingUseCase(_rooms, _photos, _unitOfWork, storage).ExecuteAsync(command),
            "republish" => new RepublishListingUseCase(
                _rooms, _photos, _unitOfWork, storage, _users, _events, _clock, _logger).ExecuteAsync(command),
            "resubmit" => new ResubmitListingUseCase(_rooms, _photos, _unitOfWork, storage).ExecuteAsync(command),
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unknown transition.")
        };
    }
}
