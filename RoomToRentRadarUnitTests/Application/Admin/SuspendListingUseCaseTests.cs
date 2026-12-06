using RoomToRentRadar.Application.UseCases.Admin;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;
using RoomToRentRadarUnitTests.Application;

namespace RoomToRentRadarUnitTests.Application.Admin;

/// <summary>
/// UC-41 / UC-42 / BR-LST-04 / ADR-011: suspend validates the strong If-Match and the 5..500 reason,
/// only transitions Available/Rented/Unpublished, commits once, then audits and notifies the landlord.
/// </summary>
[TestFixture]
public class SuspendListingUseCaseTests
{
    private const string ValidReason = "Phong bi bao cao va tam ngung.";

    private IRoomRepository _rooms = null!;
    private IRoomPhotoRepository _photos = null!;
    private IUserRepository _users = null!;
    private InlineUnitOfWork _unitOfWork = null!;
    private IAuditLogRepository _audit = null!;
    private INotificationRepository _notifications = null!;
    private IDeviceRegistrationRepository _devices = null!;
    private IPushNotificationPort _push = null!;
    private IClock _clock = null!;
    private FakePhotoStorage _storage = null!;
    private Room _room = null!;
    private SuspendListingUseCase _useCase = null!;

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
        _clock = Substitute.For<IClock>();
        _storage = new FakePhotoStorage();
        _unitOfWork = new InlineUnitOfWork();

        _clock.UtcNow.Returns(AdminModerationTestData.Now);
        _room = AdminModerationTestData.NewRoom(
            status: ListingStatus.Available,
            publishedAtUtc: AdminModerationTestData.Now.AddDays(-5));

        _rooms.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(_room);
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord());
        _photos.ListByRoomAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<RoomPhoto>());
        _devices.ListByUserIdAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<DeviceRegistration>());

        _useCase = new SuspendListingUseCase(
            _rooms, _photos, _users, _unitOfWork, _audit,
            _notifications, _devices, _push, _storage, _clock);
    }

    [Test]
    public async Task ExecuteAsync_HappyPath_SuspendsCommitsAuditsAndNotifies()
    {
        var result = await _useCase.ExecuteAsync(Command("\"2\""));

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ListingStatus.Suspended));
            Assert.That(result.StatusReason, Is.EqualTo(ValidReason));
            Assert.That(result.Version, Is.EqualTo(3));
            Assert.That(_unitOfWork.Executions, Is.EqualTo(1));
        });

        await _rooms.Received(1).UpdateAsync(_room, Arg.Any<CancellationToken>());
        await _audit.Received(1).InsertAsync(
            Arg.Is<AuditLogEntry>(entry =>
                entry.Action == "LISTING_SUSPENDED" &&
                entry.EntityId == "room-1" &&
                entry.DetailsJson != null &&
                entry.DetailsJson.Contains("Available")),
            Arg.Any<CancellationToken>());
        await _notifications.Received(1).AddAsync(
            Arg.Is<Notification>(notification =>
                notification.UserId == "landlord-1" &&
                notification.Type == NotificationType.ListingSuspended &&
                notification.TargetId == "room-1"),
            Arg.Any<CancellationToken>());
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("abc")]
    public async Task ExecuteAsync_InvalidReason_ThrowsValidation(string? reason)
    {
        var command = new SuspendListingCommand(
            "admin-1", "room-1", "\"2\"", new ReasonRequest(reason!));

        await Assert.ThatAsync(() => _useCase.ExecuteAsync(command), Throws.TypeOf<DomainValidationException>());

        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [TestCase(ListingStatus.PendingReview)]
    [TestCase(ListingStatus.Rejected)]
    [TestCase(ListingStatus.Suspended)]
    public async Task ExecuteAsync_WrongStartingState_ThrowsInvalidStateTransition(ListingStatus from)
    {
        _room = AdminModerationTestData.NewRoom(status: from);
        _rooms.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(_room);

        await Assert.ThatAsync(() => _useCase.ExecuteAsync(Command("\"2\"")), Throws.TypeOf<InvalidStateTransitionException>());

        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_MissingIfMatch_ThrowsIfMatchRequired()
    {
        await Assert.ThatAsync(() => _useCase.ExecuteAsync(Command(null)), Throws.TypeOf<IfMatchRequiredException>());

        await _rooms.DidNotReceiveWithAnyArgs().GetByIdAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_MissingRoom_ThrowsRoomNotFound()
    {
        _rooms.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns((Room?)null);

        await Assert.ThatAsync(
            () => _useCase.ExecuteAsync(Command("\"2\"")),
            Throws.TypeOf<EntityNotFoundException>().With.Property("ErrorCode").EqualTo("ROOM_NOT_FOUND"));
    }

    private static SuspendListingCommand Command(string? ifMatch) =>
        new("admin-1", "room-1", ifMatch, new ReasonRequest(ValidReason));
}
