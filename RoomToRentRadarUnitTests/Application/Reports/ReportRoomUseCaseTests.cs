using RoomToRentRadar.Application.UseCases.Reports;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadarUnitTests.Application.Admin;

namespace RoomToRentRadarUnitTests.Application.Reports;

/// <summary>
/// US12 / UC-15 / BR-RPT-01..03 / BR-LST-04a: unit tests for <see cref="ReportRoomUseCase"/>.
/// </summary>
[TestFixture]
public class ReportRoomUseCaseTests
{
    private static readonly DateTime Now = new(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);

    private IRoomRepository _rooms = null!;
    private IListingReportRepository _reports = null!;
    private InlineUnitOfWork _unitOfWork = null!;
    private IClock _clock = null!;
    private ReportRoomUseCase _useCase = null!;

    [SetUp]
    public void SetUp()
    {
        _rooms = Substitute.For<IRoomRepository>();
        _reports = Substitute.For<IListingReportRepository>();
        _unitOfWork = new InlineUnitOfWork();
        _clock = Substitute.For<IClock>();

        _clock.UtcNow.Returns(Now);
        _rooms.GetByIdAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.NewRoom(id: "room-1", landlordId: "landlord-1", status: ListingStatus.Available));
        _reports.HasOpenReportAsync("room-1", "student-1", Arg.Any<CancellationToken>())
            .Returns(false);
        _reports.CountByReporterInWindowAsync("student-1", Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(0);

        _useCase = new ReportRoomUseCase(_rooms, _reports, _unitOfWork, _clock);
    }

    [TestCase(ListingStatus.Available)]
    [TestCase(ListingStatus.Rented)]
    [TestCase(ListingStatus.Unpublished)]
    public async Task ExecuteAsync_PubliclyViewableRoom_CreatesOpenReport(ListingStatus status)
    {
        _rooms.GetByIdAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.NewRoom(id: "room-1", landlordId: "landlord-1", status: status));

        ListingReport? saved = null;
        await _reports.AddAsync(Arg.Do<ListingReport>(r => saved = r), Arg.Any<CancellationToken>());

        var result = await _useCase.ExecuteAsync(new ReportRoomCommand(
            "student-1",
            "room-1",
            new CreateReportRequest(ReportReason.Scam, "  Asked for deposit upfront  ")));

        Assert.Multiple(() =>
        {
            Assert.That(result.Id, Is.Not.Empty);
            Assert.That(result.Status, Is.EqualTo(ReportStatus.Open));
            Assert.That(result.CreatedAtUtc, Is.EqualTo(Now));
            Assert.That(_unitOfWork.Executions, Is.EqualTo(1));
            Assert.That(saved, Is.Not.Null);
            Assert.That(saved!.Id, Is.EqualTo(result.Id));
            Assert.That(saved.RoomId, Is.EqualTo("room-1"));
            Assert.That(saved.ReporterUserId, Is.EqualTo("student-1"));
            Assert.That(saved.Reason, Is.EqualTo(ReportReason.Scam));
            Assert.That(saved.Note, Is.EqualTo("Asked for deposit upfront"));
        });
    }

    [Test]
    public async Task ExecuteAsync_OtherReasonWithoutNote_ThrowsValidationFailedBeforePersistence()
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(() => _useCase.ExecuteAsync(new ReportRoomCommand(
            "student-1",
            "room-1",
            new CreateReportRequest(ReportReason.Other, "   "))));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
        await _rooms.DidNotReceiveWithAnyArgs().GetByIdAsync(default!, default);
        await _reports.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_MissingRoom_ThrowsRoomNotFound()
    {
        _rooms.GetByIdAsync("room-missing", Arg.Any<CancellationToken>()).Returns((Room?)null);

        var ex = Assert.ThrowsAsync<EntityNotFoundException>(() => _useCase.ExecuteAsync(new ReportRoomCommand(
            "student-1",
            "room-missing",
            new CreateReportRequest(ReportReason.IncorrectInformation, null))));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.RoomNotFound));
        await _reports.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [TestCase(ListingStatus.PendingReview)]
    [TestCase(ListingStatus.Rejected)]
    [TestCase(ListingStatus.Suspended)]
    public async Task ExecuteAsync_HiddenRoomStatus_ThrowsRoomNotFound(ListingStatus hiddenStatus)
    {
        _rooms.GetByIdAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.NewRoom(id: "room-1", landlordId: "landlord-1", status: hiddenStatus));

        var ex = Assert.ThrowsAsync<EntityNotFoundException>(() => _useCase.ExecuteAsync(new ReportRoomCommand(
            "student-1",
            "room-1",
            new CreateReportRequest(ReportReason.IncorrectInformation, null))));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.RoomNotFound));
        await _reports.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_LandlordReportsOwnListing_ThrowsValidationFailed()
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(() => _useCase.ExecuteAsync(new ReportRoomCommand(
            "landlord-1",
            "room-1",
            new CreateReportRequest(ReportReason.Duplicate, null))));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
        await _reports.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_DuplicateOpenReport_ThrowsAlreadyReported()
    {
        _reports.HasOpenReportAsync("room-1", "student-1", Arg.Any<CancellationToken>())
            .Returns(true);

        Assert.ThrowsAsync<AlreadyReportedException>(() => _useCase.ExecuteAsync(new ReportRoomCommand(
            "student-1",
            "room-1",
            new CreateReportRequest(ReportReason.Scam, null))));

        await _reports.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_AtDailyLimitInVietnamCalendarDay_ThrowsRateLimitExceeded()
    {
        // 2026-12-08 17:30 UTC == 2026-12-09 00:30 UTC+7 -> window is [2026-12-08 17:00Z, 2026-12-09 17:00Z).
        var lateUtc = new DateTime(2026, 12, 8, 17, 30, 0, DateTimeKind.Utc);
        _clock.UtcNow.Returns(lateUtc);

        var expectedStart = new DateTime(2026, 12, 8, 17, 0, 0, DateTimeKind.Utc);
        var expectedEnd = new DateTime(2026, 12, 9, 17, 0, 0, DateTimeKind.Utc);

        _reports.CountByReporterInWindowAsync("student-1", expectedStart, expectedEnd, Arg.Any<CancellationToken>())
            .Returns(ListingReport.MaxDailyReportsPerUser);

        Assert.ThrowsAsync<RateLimitExceededException>(() => _useCase.ExecuteAsync(new ReportRoomCommand(
            "student-1",
            "room-1",
            new CreateReportRequest(ReportReason.AlreadyRented, null))));

        await _reports.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_WithConversationId_ThrowsValidationFailed()
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(() => _useCase.ExecuteAsync(new ReportRoomCommand(
            "student-1",
            "room-1",
            new CreateReportRequest(ReportReason.Scam, "Suspicious", ConversationId: "conv-1"))));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
        await _reports.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }
}
