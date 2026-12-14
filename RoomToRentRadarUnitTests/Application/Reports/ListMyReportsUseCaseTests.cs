using RoomToRentRadar.Application.UseCases.Reports;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Application.Reports;

/// <summary>
/// US18 / UC-26 / BR-RPT-07: unit tests for <see cref="ListMyReportsUseCase"/>.
/// </summary>
[TestFixture]
public class ListMyReportsUseCaseTests
{
    private static readonly DateTime Now = new(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);

    private IListingReportRepository _reports = null!;
    private ListMyReportsUseCase _useCase = null!;

    [SetUp]
    public void SetUp()
    {
        _reports = Substitute.For<IListingReportRepository>();
        _useCase = new ListMyReportsUseCase(_reports);
    }

    [Test]
    public async Task ExecuteAsync_ValidQuery_ScopesToReporterAndMapsRows()
    {
        var row = new MyReportRow(
            Id: "rpt-1",
            TargetType: ReportTargetType.User,
            TargetId: "landlord-1",
            TargetSummary: "Nguyen Chu Tro",
            Reason: ReportReason.Harassment,
            Note: "Abusive chat",
            Status: ReportStatus.ActionTaken,
            CreatedAtUtc: Now.AddHours(-1),
            ResolvedAtUtc: Now,
            ResolutionNote: "Account locked.");

        _reports.ListByReporterAsync("student-1", ReportStatus.ActionTaken, ReportTargetType.User, 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedMyReportRows([row], TotalCount: 1, PageNumber: 1, PageSize: 20));

        var result = await _useCase.ExecuteAsync(new ListMyReportsQuery(
            ReporterUserId: "  student-1  ",
            Status: "actiontaken",
            TargetType: "user",
            PageNumber: 1,
            PageSize: 20));

        Assert.Multiple(() =>
        {
            Assert.That(result.TotalCount, Is.EqualTo(1));
            Assert.That(result.Items, Has.Count.EqualTo(1));
            Assert.That(result.Items[0].Id, Is.EqualTo("rpt-1"));
            Assert.That(result.Items[0].TargetType, Is.EqualTo(ReportTargetType.User));
            Assert.That(result.Items[0].TargetId, Is.EqualTo("landlord-1"));
            Assert.That(result.Items[0].TargetSummary, Is.EqualTo("Nguyen Chu Tro"));
            Assert.That(result.Items[0].ResolutionNote, Is.EqualTo("Account locked."));
        });
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("InvalidStatus")]
    public async Task ExecuteAsync_InvalidStatus_ThrowsValidationFailed(string rawStatus)
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(new ListMyReportsQuery("student-1", Status: rawStatus)));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
        await _reports.DidNotReceiveWithAnyArgs().ListByReporterAsync(default!, default, default, default, default, default);
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("Room")]
    [TestCase("1")]
    public async Task ExecuteAsync_InvalidTargetType_ThrowsValidationFailed(string rawTargetType)
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(new ListMyReportsQuery("student-1", TargetType: rawTargetType)));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
        await _reports.DidNotReceiveWithAnyArgs().ListByReporterAsync(default!, default, default, default, default, default);
    }

    [TestCase(0, 20)]
    [TestCase(1, 0)]
    [TestCase(1, 51)]
    public async Task ExecuteAsync_InvalidPaging_ThrowsValidationFailed(int pageNumber, int pageSize)
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(new ListMyReportsQuery("student-1", PageNumber: pageNumber, PageSize: pageSize)));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    // ----------------------------------------------------------------- T18.4 / US18 Extended Unit Tests

    [TestCase("")]
    [TestCase("   ")]
    public async Task ExecuteAsync_BlankReporterUserId_ThrowsValidationFailed(string reporterUserId)
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(new ListMyReportsQuery(reporterUserId)));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
        await _reports.DidNotReceiveWithAnyArgs().ListByReporterAsync(default!, default, default, default, default, default);
    }

    [Test]
    public async Task ExecuteAsync_TrimmedCaseInsensitiveFiltersAndMaxPageSize_ForwardsParsedFilters()
    {
        var openRow = new MyReportRow(
            Id: "rpt-open",
            TargetType: ReportTargetType.Listing,
            TargetId: "room-1",
            TargetSummary: "Phòng trọ Z115",
            Reason: ReportReason.Scam,
            Note: "Fake photos",
            Status: ReportStatus.Open,
            CreatedAtUtc: Now,
            ResolvedAtUtc: null,
            ResolutionNote: null);

        _reports.ListByReporterAsync("student-9", ReportStatus.Dismissed, ReportTargetType.Listing, 2, ListMyReportsUseCase.MaxPageSize, Arg.Any<CancellationToken>())
            .Returns(new PagedMyReportRows([openRow], TotalCount: 51, PageNumber: 2, PageSize: ListMyReportsUseCase.MaxPageSize));

        var result = await _useCase.ExecuteAsync(new ListMyReportsQuery(
            ReporterUserId: "  student-9  ",
            Status: "  DISMISSED ",
            TargetType: "  Listing  ",
            PageNumber: 2,
            PageSize: ListMyReportsUseCase.MaxPageSize));

        Assert.Multiple(() =>
        {
            Assert.That(result.TotalCount, Is.EqualTo(51));
            Assert.That(result.PageNumber, Is.EqualTo(2));
            Assert.That(result.PageSize, Is.EqualTo(50));
            Assert.That(result.Items[0].ResolutionNote, Is.Null);
        });
    }

    [Test]
    public async Task ExecuteAsync_NullFiltersAndCancelledToken_ForwardsNullsAndRespectsCancellation()
    {
        _reports.ListByReporterAsync("student-1", null, null, 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedMyReportRows([], TotalCount: 0, PageNumber: 1, PageSize: 20));

        var empty = await _useCase.ExecuteAsync(new ListMyReportsQuery("student-1"));
        Assert.That(empty.Items, Is.Empty);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        _reports.ListByReporterAsync("student-1", null, null, 1, 20, Arg.Any<CancellationToken>())
            .Returns(call => Task.FromCanceled<PagedMyReportRows>(call.Arg<CancellationToken>()));

        await Assert.ThatAsync(
            () => _useCase.ExecuteAsync(new ListMyReportsQuery("student-1"), cts.Token),
            Throws.InstanceOf<OperationCanceledException>());
    }
}
