using RoomToRentRadar.Application.UseCases.Reports;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadarUnitTests.Application.Admin;

namespace RoomToRentRadarUnitTests.Application.Reports;

[TestFixture]
public class ReportUserUseCaseTests
{
    private static readonly DateTime Now = new(2026, 12, 8, 9, 0, 0, DateTimeKind.Utc);

    private IUserRepository _users = null!;
    private IListingReportRepository _reports = null!;
    private IConversationRepository _conversations = null!;
    private InlineUnitOfWork _unitOfWork = null!;
    private IClock _clock = null!;
    private ReportUserUseCase _useCase = null!;

    [SetUp]
    public void SetUp()
    {
        _users = Substitute.For<IUserRepository>();
        _reports = Substitute.For<IListingReportRepository>();
        _conversations = Substitute.For<IConversationRepository>();
        _unitOfWork = new InlineUnitOfWork();
        _clock = Substitute.For<IClock>();

        _clock.UtcNow.Returns(Now);
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord(id: "landlord-1", role: UserRole.Landlord));
        _users.GetByIdAsync("student-2", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord(id: "student-2", role: UserRole.Student));
        _users.GetByIdAsync("admin-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord(id: "admin-1", role: UserRole.Admin));
        _reports.HasOpenUserReportAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(false);
        _reports.CountByReporterInWindowAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(0);

        _useCase = new ReportUserUseCase(_users, _reports, _conversations, _unitOfWork, _clock);
    }

    [TestCase("landlord-1", ReportReason.Harassment)]
    [TestCase("student-2", ReportReason.Spam)]
    [TestCase("landlord-1", ReportReason.FakeProfile)]
    [TestCase("landlord-1", ReportReason.Scam)]
    public async Task ExecuteAsync_ValidUserReport_PersistsOpenReportInsideUnitOfWork(string targetUserId, ReportReason reason)
    {
        ListingReport? persisted = null;
        _reports.AddAsync(Arg.Do<ListingReport>(r => persisted = r), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        var result = await _useCase.ExecuteAsync(new ReportUserCommand(
            ReporterUserId: "student-1",
            TargetUserId: targetUserId,
            Request: new CreateReportRequest(reason, "  Abusive chat behavior  ")));

        Assert.Multiple(() =>
        {
            Assert.That(result.Id, Is.Not.Empty);
            Assert.That(result.Status, Is.EqualTo(ReportStatus.Open));
            Assert.That(result.CreatedAtUtc, Is.EqualTo(Now));
            Assert.That(_unitOfWork.Executions, Is.EqualTo(1));
            Assert.That(persisted, Is.Not.Null);
            Assert.That(persisted!.TargetType, Is.EqualTo(ReportTargetType.User));
            Assert.That(persisted.TargetUserId, Is.EqualTo(targetUserId));
            Assert.That(persisted.RoomId, Is.Null);
            Assert.That(persisted.Note, Is.EqualTo("Abusive chat behavior"));
        });
    }

    [Test]
    public async Task ExecuteAsync_SelfReport_ThrowsValidationFailed()
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(new ReportUserCommand(
                "student-1",
                "student-1",
                new CreateReportRequest(ReportReason.Harassment, "Self"))));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
        await _users.DidNotReceiveWithAnyArgs().GetByIdAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_AdminTarget_ThrowsValidationFailed()
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(new ReportUserCommand(
                "student-1",
                "admin-1",
                new CreateReportRequest(ReportReason.Scam, null))));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
        await _reports.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_MissingUser_ThrowsUserNotFoundException()
    {
        _users.GetByIdAsync("missing-user", Arg.Any<CancellationToken>()).Returns((User?)null);

        Assert.ThrowsAsync<UserNotFoundException>(async () =>
            await _useCase.ExecuteAsync(new ReportUserCommand(
                "student-1",
                "missing-user",
                new CreateReportRequest(ReportReason.Spam, null))));

        await _reports.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [TestCase(ReportReason.AlreadyRented)]
    [TestCase(ReportReason.Duplicate)]
    [TestCase(ReportReason.IncorrectInformation)]
    public async Task ExecuteAsync_ListingOnlyReason_ThrowsValidationFailed(ReportReason reason)
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(new ReportUserCommand(
                "student-1",
                "landlord-1",
                new CreateReportRequest(reason, null))));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
        await _reports.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_OtherWithoutNote_ThrowsValidationFailed()
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(new ReportUserCommand(
                "student-1",
                "landlord-1",
                new CreateReportRequest(ReportReason.Other, "   "))));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [Test]
    public async Task ExecuteAsync_DuplicateOpenReport_ThrowsAlreadyReportedException()
    {
        _reports.HasOpenUserReportAsync("landlord-1", "student-1", Arg.Any<CancellationToken>()).Returns(true);

        Assert.ThrowsAsync<AlreadyReportedException>(async () =>
            await _useCase.ExecuteAsync(new ReportUserCommand(
                "student-1",
                "landlord-1",
                new CreateReportRequest(ReportReason.Scam, null))));

        await _reports.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_DailyQuotaReached_ThrowsRateLimitExceededException()
    {
        _reports.CountByReporterInWindowAsync("student-1", Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(ListingReport.MaxDailyReportsPerUser);

        Assert.ThrowsAsync<RateLimitExceededException>(async () =>
            await _useCase.ExecuteAsync(new ReportUserCommand(
                "student-1",
                "landlord-1",
                new CreateReportRequest(ReportReason.Spam, null))));

        await _reports.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_WithValidParticipantConversationId_PersistsConversationId()
    {
        var conversation = Conversation.Reconstitute("conv-1", "room-1", "student-1", "landlord-1", Now.AddHours(-1));
        _conversations.GetByIdForParticipantAsync("conv-1", "student-1", Arg.Any<CancellationToken>())
            .Returns(conversation);

        ListingReport? persisted = null;
        _reports.AddAsync(Arg.Do<ListingReport>(r => persisted = r), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        await _useCase.ExecuteAsync(new ReportUserCommand(
            "student-1",
            "landlord-1",
            new CreateReportRequest(ReportReason.Harassment, "Abusive chat", ConversationId: "conv-1")));

        Assert.That(persisted, Is.Not.Null);
        Assert.That(persisted!.ConversationId, Is.EqualTo("conv-1"));
    }

    [Test]
    public async Task ExecuteAsync_WithUnrelatedOrMissingConversationId_ThrowsValidationFailed()
    {
        var otherConversation = Conversation.Reconstitute("conv-other", "room-1", "student-1", "landlord-99", Now.AddHours(-1));
        _conversations.GetByIdForParticipantAsync("conv-other", "student-1", Arg.Any<CancellationToken>())
            .Returns(otherConversation);
        _conversations.GetByIdForParticipantAsync("conv-missing", "student-1", Arg.Any<CancellationToken>())
            .Returns((Conversation?)null);

        var exWrongParty = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(new ReportUserCommand(
                "student-1",
                "landlord-1",
                new CreateReportRequest(ReportReason.Harassment, null, ConversationId: "conv-other"))));
        var exMissing = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(new ReportUserCommand(
                "student-1",
                "landlord-1",
                new CreateReportRequest(ReportReason.Harassment, null, ConversationId: "conv-missing"))));

        Assert.Multiple(() =>
        {
            Assert.That(exWrongParty!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
            Assert.That(exMissing!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
        });
        await _reports.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }
}
