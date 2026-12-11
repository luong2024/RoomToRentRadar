using System.Data.Common;
using RoomToRentRadar.Application.UseCases.Admin;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Events;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;
using RoomToRentRadarUnitTests.Application;

namespace RoomToRentRadarUnitTests.Application.Admin;

/// <summary>
/// UC-41 / BR-LST-06/08 / ADR-011: approve is atomic, validates the strong If-Match (428/412), blocks
/// ineligible landlords with 409 (Admin caller, not 403) and runs audit, first-publication event and
/// notification as resilient post-commit side effects.
/// </summary>
[TestFixture]
public class ApproveListingUseCaseTests
{
    private IRoomRepository _rooms = null!;
    private IRoomPhotoRepository _photos = null!;
    private IUserRepository _users = null!;
    private InlineUnitOfWork _unitOfWork = null!;
    private IAuditLogRepository _audit = null!;
    private INotificationRepository _notifications = null!;
    private IDeviceRegistrationRepository _devices = null!;
    private IPushNotificationPort _push = null!;
    private IDomainEventPublisher _events = null!;
    private IClock _clock = null!;
    private FakePhotoStorage _storage = null!;
    private Room _room = null!;
    private User _landlord = null!;
    private ApproveListingUseCase _useCase = null!;

    [SetUp]
    public void SetUp()
    {
        _rooms = Substitute.For<IRoomRepository>();
        _photos = Substitute.For<IRoomPhotoRepository>();
        _users = Substitute.For<IUserRepository>();
        _audit = Substitute.For<IAuditLogRepository>();
        _notifications = Substitute.For<INotificationRepository>();
        _devices = Substitute.For<IDeviceRegistrationRepository>();
        _push = Substitute.For<IPushNotificationPort>();
        _events = Substitute.For<IDomainEventPublisher>();
        _clock = Substitute.For<IClock>();
        _storage = new FakePhotoStorage();
        _unitOfWork = new InlineUnitOfWork();

        _clock.UtcNow.Returns(AdminModerationTestData.Now);
        _room = AdminModerationTestData.NewRoom();
        _landlord = AdminModerationTestData.Landlord();

        _rooms.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(_room);
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>()).Returns(_landlord);
        _photos.ListByRoomAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<RoomPhoto>());
        _devices.ListByUserIdAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<DeviceRegistration>());

        _useCase = new ApproveListingUseCase(
            _rooms, _photos, _users, _unitOfWork, _audit,
            _notifications, _devices, _push, _events, _storage, _clock);
    }

    [Test]
    public async Task ExecuteAsync_HappyPath_ApprovesCommitsAndRunsSideEffects()
    {
        var result = await _useCase.ExecuteAsync(Command("\"2\""));

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(result.Version, Is.EqualTo(3), "Approval increases the version exactly once.");
            Assert.That(result.IsSafetyVerified, Is.True);
            Assert.That(_room.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(_room.NeedsReReview, Is.False);
            Assert.That(_unitOfWork.Executions, Is.EqualTo(1));
        });

        await _rooms.Received(1).UpdateAsync(_room, Arg.Any<CancellationToken>());
        await _audit.Received(1).InsertAsync(
            Arg.Is<AuditLogEntry>(entry =>
                entry.Action == "LISTING_APPROVED" &&
                entry.EntityType == "Room" &&
                entry.EntityId == "room-1" &&
                entry.Role == "Admin" &&
                entry.DetailsJson != null &&
                entry.DetailsJson.Contains("PendingReview") &&
                entry.DetailsJson.Contains("Cctv")),
            Arg.Any<CancellationToken>());
        await _events.Received(1).PublishListingPublishedAsync(
            Arg.Is<ListingPublished>(domainEvent => domainEvent.RoomId == "room-1"),
            Arg.Any<CancellationToken>());
        await _notifications.Received(1).AddAsync(
            Arg.Is<Notification>(notification =>
                notification.UserId == "landlord-1" &&
                notification.Type == NotificationType.ListingApproved &&
                notification.TargetType == NotificationTargetType.Room &&
                notification.TargetId == "room-1"),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_AlreadyPublishedRoom_DoesNotPublishEventAgain()
    {
        _room = AdminModerationTestData.NewRoom(
            status: ListingStatus.PendingReview,
            version: 7,
            publishedAtUtc: AdminModerationTestData.Now.AddDays(-10));
        _rooms.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(_room);

        var result = await _useCase.ExecuteAsync(Command("\"7\""));

        Assert.That(result.Status, Is.EqualTo(ListingStatus.Available));
        Assert.That(result.PublishedAtUtc, Is.EqualTo(AdminModerationTestData.Now.AddDays(-10)));
        await _events.DidNotReceiveWithAnyArgs()
            .PublishListingPublishedAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_DirectPublishedAvailableRoom_CannotBeApproved()
    {
        // BR-LST-04 / ADR-011: a direct-published room is already Available and published, so the legacy
        // approve path must reject it with 409 and never re-emit ListingPublished or notify.
        _room = AdminModerationTestData.NewRoom(
            status: ListingStatus.Available,
            version: 2,
            publishedAtUtc: AdminModerationTestData.Now.AddDays(-1));
        _rooms.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(_room);

        await Assert.ThatAsync(
            () => _useCase.ExecuteAsync(Command("\"2\"")),
            Throws.TypeOf<InvalidStateTransitionException>());

        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
        await _events.DidNotReceiveWithAnyArgs().PublishListingPublishedAsync(default!, default);
        await _notifications.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_MissingIfMatch_ThrowsIfMatchRequired()
    {
        await Assert.ThatAsync(() => _useCase.ExecuteAsync(Command(null)), Throws.TypeOf<IfMatchRequiredException>());

        await _rooms.DidNotReceiveWithAnyArgs().GetByIdAsync(default!, default);
    }

    [TestCase("W/\"2\"")]
    [TestCase("\"abc\"")]
    [TestCase("\"0\"")]
    public async Task ExecuteAsync_WeakOrInvalidIfMatch_ThrowsEtagMismatch(string ifMatch)
    {
        await Assert.ThatAsync(() => _useCase.ExecuteAsync(Command(ifMatch)), Throws.TypeOf<EtagMismatchException>());

        await _rooms.DidNotReceiveWithAnyArgs().GetByIdAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_StaleIfMatch_ThrowsEtagMismatch()
    {
        await Assert.ThatAsync(() => _useCase.ExecuteAsync(Command("\"1\"")), Throws.TypeOf<EtagMismatchException>());

        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_MissingRoom_ThrowsRoomNotFound()
    {
        _rooms.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns((Room?)null);

        await Assert.ThatAsync(
            () => _useCase.ExecuteAsync(Command("\"2\"")),
            Throws.TypeOf<EntityNotFoundException>().With.Property("ErrorCode").EqualTo("ROOM_NOT_FOUND"));
    }

    [Test]
    public async Task ExecuteAsync_MissingLandlord_ThrowsInvalidStateTransition()
    {
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>()).Returns((User?)null);

        await Assert.ThatAsync(
            () => _useCase.ExecuteAsync(Command("\"2\"")),
            Throws.TypeOf<InvalidStateTransitionException>().With.Property("ErrorCode").EqualTo("INVALID_STATE_TRANSITION"));
        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_UnverifiedLandlord_ThrowsInvalidStateTransition()
    {
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord(verified: false));

        await Assert.ThatAsync(() => _useCase.ExecuteAsync(Command("\"2\"")), Throws.TypeOf<InvalidStateTransitionException>());
    }

    [Test]
    public async Task ExecuteAsync_LockedOutLandlord_ThrowsInvalidStateTransition()
    {
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord(lockoutEndUtc: AdminModerationTestData.Now.AddMinutes(5)));

        await Assert.ThatAsync(() => _useCase.ExecuteAsync(Command("\"2\"")), Throws.TypeOf<InvalidStateTransitionException>());
    }

    [Test]
    public async Task ExecuteAsync_NonLandlordOwner_ThrowsInvalidStateTransition()
    {
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord(role: UserRole.Student));

        await Assert.ThatAsync(() => _useCase.ExecuteAsync(Command("\"2\"")), Throws.TypeOf<InvalidStateTransitionException>());
    }

    [Test]
    public async Task ExecuteAsync_NullSafetyFeatures_ThrowsValidation()
    {
        var command = new ApproveListingCommand(
            "admin-1", "room-1", "\"2\"", new ApproveListingRequest(null!));

        await Assert.ThatAsync(() => _useCase.ExecuteAsync(command), Throws.TypeOf<DomainValidationException>());

        await _rooms.DidNotReceiveWithAnyArgs().GetByIdAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_UndeclaredSafetyFeature_ThrowsValidation()
    {
        await Assert.ThatAsync(
            () => _useCase.ExecuteAsync(Command("\"2\"", SafetyFeature.WellLitAccess)),
            Throws.TypeOf<DomainValidationException>());

        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_AuditInsertThrows_StillReturnsApprovedListing()
    {
        _audit.InsertAsync(Arg.Any<AuditLogEntry>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("audit down")));

        var result = await _useCase.ExecuteAsync(Command("\"2\""));

        Assert.That(result.Status, Is.EqualTo(ListingStatus.Available));
        Assert.That(_unitOfWork.Executions, Is.EqualTo(1));
    }

    [Test]
    public async Task ExecuteAsync_TransientAuditFailure_RetriesAuditOnceAndStillReturnsApprovedListing()
    {
        _audit.InsertAsync(Arg.Any<AuditLogEntry>(), Arg.Any<CancellationToken>())
            .Returns(
                Task.FromException(new TransientDbException("database is locked")),
                Task.CompletedTask);

        var result = await _useCase.ExecuteAsync(Command("\"2\""));

        Assert.That(result.Status, Is.EqualTo(ListingStatus.Available));
        await _audit.Received(2).InsertAsync(Arg.Any<AuditLogEntry>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_RepeatedAuditFailure_DoesNotFailCommittedModeration()
    {
        _audit.InsertAsync(Arg.Any<AuditLogEntry>(), Arg.Any<CancellationToken>())
            .Returns(
                Task.FromException(new TransientDbException("database is locked")),
                Task.FromException(new TransientDbException("database is locked")));

        var result = await _useCase.ExecuteAsync(Command("\"2\""));

        Assert.That(result.Status, Is.EqualTo(ListingStatus.Available));
        Assert.That(_unitOfWork.Executions, Is.EqualTo(1));
        await _audit.Received(2).InsertAsync(Arg.Any<AuditLogEntry>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_VietnameseLandlord_NotifiesInVietnamese()
    {
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord(preferredLanguage: "vi"));

        var result = await _useCase.ExecuteAsync(Command("\"2\""));

        Assert.That(result.Status, Is.EqualTo(ListingStatus.Available));
        await _notifications.Received(1).AddAsync(
            Arg.Is<Notification>(notification =>
                notification.UserId == "landlord-1" &&
                notification.Type == NotificationType.ListingApproved &&
                notification.Title == "Tin đăng đã được duyệt" &&
                notification.Body == "Tin đăng \"Phong tro gan ICTU\" của bạn đã được duyệt và hiện đang hiển thị."),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_PushThrows_StillReturnsApprovedListingAndKeepsInboxItem()
    {
        _devices.ListByUserIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(new[]
            {
                DeviceRegistration.Create(
                    Guid.NewGuid(), "landlord-1", "fcm-token-1", DevicePlatform.Android, AdminModerationTestData.Now)
            });
        _push.SendAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<PushMessage>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PushSendResult>(new HttpRequestException("push down")));

        var result = await _useCase.ExecuteAsync(Command("\"2\""));

        Assert.That(result.Status, Is.EqualTo(ListingStatus.Available));
        await _notifications.Received(1).AddAsync(Arg.Any<Notification>(), Arg.Any<CancellationToken>());
    }

    private sealed class TransientDbException : DbException
    {
        public TransientDbException(string message)
            : base(message)
        {
        }
    }

    private static ApproveListingCommand Command(
        string? ifMatch,
        params SafetyFeature[] confirmedSafetyFeatures) =>
        new(
            AdminUserId: "admin-1",
            RoomId: "room-1",
            IfMatch: ifMatch,
            Request: new ApproveListingRequest(
                confirmedSafetyFeatures.Length == 0
                    ? new[] { SafetyFeature.Cctv, SafetyFeature.FireSafety }
                    : confirmedSafetyFeatures));
}
