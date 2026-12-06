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
/// UC-41 A1 / BR-LST-05 / ADR-011: acknowledge clears NeedsReReview only on a live listing
/// (Available/Rented), validates the strong If-Match (428/412), commits and audits; no notification
/// or domain event is produced (this use case has no such dependency).
/// </summary>
[TestFixture]
public class AcknowledgeListingChangesUseCaseTests
{
    private IRoomRepository _rooms = null!;
    private IRoomPhotoRepository _photos = null!;
    private InlineUnitOfWork _unitOfWork = null!;
    private IAuditLogRepository _audit = null!;
    private IClock _clock = null!;
    private FakePhotoStorage _storage = null!;
    private Room _room = null!;
    private AcknowledgeListingChangesUseCase _useCase = null!;

    [SetUp]
    public void SetUp()
    {
        _rooms = Substitute.For<IRoomRepository>();
        _photos = Substitute.For<IRoomPhotoRepository>();
        _audit = Substitute.For<IAuditLogRepository>();
        _clock = Substitute.For<IClock>();
        _storage = new FakePhotoStorage();
        _unitOfWork = new InlineUnitOfWork();

        _clock.UtcNow.Returns(AdminModerationTestData.Now);
        _room = AdminModerationTestData.NewRoom(
            status: ListingStatus.Available,
            needsReReview: true);

        _rooms.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(_room);
        _photos.ListByRoomAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<RoomPhoto>());

        _useCase = new AcknowledgeListingChangesUseCase(
            _rooms, _photos, _unitOfWork, _audit, _storage, _clock);
    }

    [TestCase(ListingStatus.Available)]
    [TestCase(ListingStatus.Rented)]
    public async Task ExecuteAsync_LiveListingWithFlag_ClearsFlagAndAudits(ListingStatus status)
    {
        _room = AdminModerationTestData.NewRoom(
            status: status,
            needsReReview: true,
            publishedAtUtc: AdminModerationTestData.Now.AddDays(-5));
        _rooms.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(_room);

        var result = await _useCase.ExecuteAsync(new AcknowledgeListingChangesCommand("admin-1", "room-1", "\"2\""));

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(status));
            Assert.That(result.NeedsReReview, Is.False);
            Assert.That(result.Version, Is.EqualTo(3));
            Assert.That(_unitOfWork.Executions, Is.EqualTo(1));
        });

        await _rooms.Received(1).UpdateAsync(_room, Arg.Any<CancellationToken>());
        await _audit.Received(1).InsertAsync(
            Arg.Is<AuditLogEntry>(entry =>
                entry.Action == "LISTING_CHANGES_ACKNOWLEDGED" &&
                entry.EntityId == "room-1" &&
                entry.DetailsJson != null &&
                entry.DetailsJson.Contains("true")),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_UnpublishedRoom_ThrowsInvalidStateTransition()
    {
        _room = AdminModerationTestData.NewRoom(
            status: ListingStatus.Unpublished,
            needsReReview: true);
        _rooms.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(_room);

        await Assert.ThatAsync(() => ExecuteAsync("\"2\""), Throws.TypeOf<InvalidStateTransitionException>());

        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_FlagAlreadyFalse_ThrowsInvalidStateTransition()
    {
        _room = AdminModerationTestData.NewRoom(
            status: ListingStatus.Available,
            needsReReview: false);
        _rooms.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(_room);

        await Assert.ThatAsync(() => ExecuteAsync("\"2\""), Throws.TypeOf<InvalidStateTransitionException>());

        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_MissingIfMatch_ThrowsIfMatchRequired()
    {
        await Assert.ThatAsync(() => ExecuteAsync(null), Throws.TypeOf<IfMatchRequiredException>());

        await _rooms.DidNotReceiveWithAnyArgs().GetByIdAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_WeakIfMatch_ThrowsEtagMismatch()
    {
        await Assert.ThatAsync(() => ExecuteAsync("W/\"2\""), Throws.TypeOf<EtagMismatchException>());

        await _rooms.DidNotReceiveWithAnyArgs().GetByIdAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_StaleIfMatch_ThrowsEtagMismatch()
    {
        await Assert.ThatAsync(() => ExecuteAsync("\"1\""), Throws.TypeOf<EtagMismatchException>());

        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_MissingRoom_ThrowsRoomNotFound()
    {
        _rooms.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns((Room?)null);

        await Assert.ThatAsync(
            () => ExecuteAsync("\"2\""),
            Throws.TypeOf<EntityNotFoundException>().With.Property("ErrorCode").EqualTo("ROOM_NOT_FOUND"));
    }

    private Task ExecuteAsync(string? ifMatch) =>
        _useCase.ExecuteAsync(new AcknowledgeListingChangesCommand("admin-1", "room-1", ifMatch));
}
