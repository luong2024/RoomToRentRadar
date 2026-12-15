using RoomToRentRadar.Application.UseCases.Reports;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Application.Reports;

[TestFixture]
public class GetReportDetailUseCaseTests
{
    private static readonly DateTime Now = new(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);

    private IListingReportRepository _reports = null!;
    private IPhotoStoragePort _photoStorage = null!;
    private IClock _clock = null!;
    private GetReportDetailUseCase _useCase = null!;

    [SetUp]
    public void SetUp()
    {
        _reports = Substitute.For<IListingReportRepository>();
        _photoStorage = Substitute.For<IPhotoStoragePort>();
        _clock = Substitute.For<IClock>();

        _clock.UtcNow.Returns(Now);
        _photoStorage.GetPublicUrl(Arg.Any<string>())
            .Returns(call => $"/media/{call.ArgAt<string>(0)}");

        _useCase = new GetReportDetailUseCase(_reports, _photoStorage, _clock);
    }

    [Test]
    public async Task ExecuteAsync_ListingReport_MapsFullContextCoverUrlAndLockStatus()
    {
        var row = new ReportDetailRow(
            Id: "rpt-1",
            TargetType: ReportTargetType.Listing,
            Reason: ReportReason.Scam,
            Note: "Deposit scam",
            Status: ReportStatus.Open,
            IsHighPriority: true,
            ViolationHistoryCount: 3,
            OpenReportsCount: 4,
            Reporter: new ReportReporterRow("stu-1", "Student One", "stu1@example.com", UserRole.Student),
            Listing: new ReportListingContextRow(
                RoomId: "room-1",
                Title: "Room Near ICTU",
                Status: ListingStatus.Available,
                MonthlyRentVnd: 2_000_000,
                AddressDisplay: "12 Z115, Quyet Thang, TP. Thai Nguyen",
                CoverThumbStoragePath: "rooms/room-1/thumb.jpg",
                LandlordId: "ll-1",
                LandlordName: "Landlord A",
                LandlordEmail: "ll@example.com",
                LandlordPhoneNumber: "0912345678",
                LandlordIsVerified: true,
                LandlordIsLockedByAdmin: false,
                LandlordLockoutEndUtc: Now.AddMinutes(10)),
            TargetUser: null,
            ChatSnippet: null,
            ResolvedByUserId: null,
            ResolvedByUserName: null,
            EnforcementAction: null,
            ResolutionNote: null,
            CreatedAtUtc: Now.AddHours(-2),
            ResolvedAtUtc: null,
            Version: 2);

        _reports.GetFullDetailByIdAsync("rpt-1", GetReportDetailUseCase.DefaultMaxChatMessages, Arg.Any<CancellationToken>())
            .Returns(row);

        var result = await _useCase.ExecuteAsync("  rpt-1  ");

        Assert.Multiple(() =>
        {
            Assert.That(result.Id, Is.EqualTo("rpt-1"));
            Assert.That(result.ViolationHistoryCount, Is.EqualTo(3));
            Assert.That(result.OpenReportsCount, Is.EqualTo(4));
            Assert.That(result.Version, Is.EqualTo(2));
            Assert.That(result.Listing, Is.Not.Null);
            Assert.That(result.Listing!.CoverThumbUrl, Is.EqualTo("/media/rooms/room-1/thumb.jpg"));
            Assert.That(result.Listing.LandlordIsLocked, Is.True);
            Assert.That(result.TargetUser, Is.Null);
            Assert.That(result.ChatSnippet, Is.Null);
        });
    }

    [Test]
    public async Task ExecuteAsync_UserReportWithChatSnippet_MapsTargetUserAndMessages()
    {
        var row = new ReportDetailRow(
            Id: "rpt-u1",
            TargetType: ReportTargetType.User,
            Reason: ReportReason.Harassment,
            Note: "Abusive chat",
            Status: ReportStatus.Open,
            IsHighPriority: false,
            ViolationHistoryCount: 1,
            OpenReportsCount: 1,
            Reporter: new ReportReporterRow("stu-1", "Student One", "stu1@example.com", UserRole.Student),
            Listing: null,
            TargetUser: new ReportUserContextRow(
                UserId: "ll-1",
                FullName: "Landlord A",
                Email: "ll@example.com",
                PhoneNumber: "0912345678",
                Role: UserRole.Landlord,
                IsVerified: true,
                IsLockedByAdmin: false,
                LockoutEndUtc: Now.AddMinutes(-5),
                AdminLockReason: null,
                CreatedAtUtc: Now.AddDays(-10)),
            ChatSnippet: new ReportChatSnippetRow(
                ConversationId: "conv-1",
                RoomId: "room-1",
                RoomTitle: "Room Near ICTU",
                Messages:
                [
                    new ReportChatMessageRow("m-1", "stu-1", "Student One", UserRole.Student, "Hello", Now.AddMinutes(-10)),
                    new ReportChatMessageRow("m-2", "ll-1", "Landlord A", UserRole.Landlord, "Rude reply", Now.AddMinutes(-9))
                ]),
            ResolvedByUserId: null,
            ResolvedByUserName: null,
            EnforcementAction: null,
            ResolutionNote: null,
            CreatedAtUtc: Now.AddMinutes(-5),
            ResolvedAtUtc: null,
            Version: 1);

        _reports.GetFullDetailByIdAsync("rpt-u1", GetReportDetailUseCase.DefaultMaxChatMessages, Arg.Any<CancellationToken>())
            .Returns(row);

        var result = await _useCase.ExecuteAsync("rpt-u1");

        Assert.Multiple(() =>
        {
            Assert.That(result.TargetUser, Is.Not.Null);
            Assert.That(result.TargetUser!.IsLocked, Is.False);
            Assert.That(result.ChatSnippet, Is.Not.Null);
            Assert.That(result.ChatSnippet!.Messages, Has.Count.EqualTo(2));
            Assert.That(result.ChatSnippet.Messages[1].Body, Is.EqualTo("Rude reply"));
        });
    }

    [Test]
    public async Task ExecuteAsync_BlankReportId_ThrowsValidationFailed()
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(() => _useCase.ExecuteAsync("   "));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
        await _reports.DidNotReceiveWithAnyArgs().GetFullDetailByIdAsync(default!, default, default);
    }

    [Test]
    public void ExecuteAsync_MissingReport_ThrowsNotFound()
    {
        _reports.GetFullDetailByIdAsync("missing", GetReportDetailUseCase.DefaultMaxChatMessages, Arg.Any<CancellationToken>())
            .Returns((ReportDetailRow?)null);

        var ex = Assert.ThrowsAsync<EntityNotFoundException>(() => _useCase.ExecuteAsync("missing"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.NotFound));
    }
}
