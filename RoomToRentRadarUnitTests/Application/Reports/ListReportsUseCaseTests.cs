using RoomToRentRadar.Application.UseCases.Reports;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Application.Reports;

/// <summary>
/// US12 / UC-42 / BR-RPT-05: unit tests for <see cref="ListReportsUseCase"/>.
/// </summary>
[TestFixture]
public class ListReportsUseCaseTests
{
    private static readonly DateTime Now = new(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);

    private IListingReportRepository _reports = null!;
    private ListReportsUseCase _useCase = null!;

    [SetUp]
    public void SetUp()
    {
        _reports = Substitute.For<IListingReportRepository>();
        _useCase = new ListReportsUseCase(_reports);
    }

    [Test]
    public async Task ExecuteAsync_NullStatus_MapsRowsAndPagingMetadata()
    {
        var row = new ReportQueueRow(
            Id: "rpt-1",
            RoomId: "room-1",
            RoomTitle: "Phong tro ICTU",
            RoomStatus: ListingStatus.Available,
            ReporterId: "student-1",
            ReporterName: "Nguyen An",
            Reason: ReportReason.Scam,
            Note: "Suspicious deposit request",
            Status: ReportStatus.Open,
            IsHighPriority: true,
            CreatedAtUtc: Now.AddHours(-2),
            ResolvedAtUtc: null,
            ResolutionNote: null);

        _reports.ListQueueAsync(null, null, null, 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedReportRows(new[] { row }, TotalCount: 25, PageNumber: 1, PageSize: 20));

        var result = await _useCase.ExecuteAsync(new ListReportsQuery(Status: null, PageNumber: 1, PageSize: 20));

        Assert.Multiple(() =>
        {
            Assert.That(result.TotalCount, Is.EqualTo(25));
            Assert.That(result.TotalPages, Is.EqualTo(2));
            Assert.That(result.HasNextPage, Is.True);
            Assert.That(result.Items, Has.Count.EqualTo(1));
            Assert.That(result.Items[0].Id, Is.EqualTo("rpt-1"));
            Assert.That(result.Items[0].RoomTitle, Is.EqualTo("Phong tro ICTU"));
            Assert.That(result.Items[0].RoomStatus, Is.EqualTo(ListingStatus.Available));
            Assert.That(result.Items[0].IsHighPriority, Is.True);
        });
    }

    [TestCase("Open", ReportStatus.Open)]
    [TestCase("open", ReportStatus.Open)]
    [TestCase("Dismissed", ReportStatus.Dismissed)]
    [TestCase("ActionTaken", ReportStatus.ActionTaken)]
    public async Task ExecuteAsync_ValidStatusString_PassesParsedEnumToRepository(string raw, ReportStatus expected)
    {
        _reports.ListQueueAsync(expected, null, null, 1, 50, Arg.Any<CancellationToken>())
            .Returns(new PagedReportRows(Array.Empty<ReportQueueRow>(), 0, 1, 50));

        var result = await _useCase.ExecuteAsync(new ListReportsQuery(raw, PageNumber: 1, PageSize: 50));

        Assert.That(result.Items, Is.Empty);
        await _reports.Received(1).ListQueueAsync(expected, null, null, 1, 50, Arg.Any<CancellationToken>());
    }

    [TestCase("Listing", ReportTargetType.Listing)]
    [TestCase("user", ReportTargetType.User)]
    public async Task ExecuteAsync_ValidTargetTypeString_PassesParsedEnumToRepository(string raw, ReportTargetType expected)
    {
        _reports.ListQueueAsync(ReportStatus.Open, expected, null, 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedReportRows(Array.Empty<ReportQueueRow>(), 0, 1, 20));

        var result = await _useCase.ExecuteAsync(new ListReportsQuery("Open", PageNumber: 1, PageSize: 20, TargetType: raw));

        Assert.That(result.Items, Is.Empty);
        await _reports.Received(1).ListQueueAsync(ReportStatus.Open, expected, null, 1, 20, Arg.Any<CancellationToken>());
    }

    [TestCase("Scam", ReportReason.Scam)]
    [TestCase("harassment", ReportReason.Harassment)]
    [TestCase("FakeProfile", ReportReason.FakeProfile)]
    public async Task ExecuteAsync_ValidReasonString_PassesParsedEnumToRepository(string raw, ReportReason expected)
    {
        _reports.ListQueueAsync(ReportStatus.Open, ReportTargetType.Listing, expected, 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedReportRows(Array.Empty<ReportQueueRow>(), 0, 1, 20));

        var result = await _useCase.ExecuteAsync(new ListReportsQuery("Open", PageNumber: 1, PageSize: 20, TargetType: "Listing", Reason: raw));

        Assert.That(result.Items, Is.Empty);
        await _reports.Received(1).ListQueueAsync(ReportStatus.Open, ReportTargetType.Listing, expected, 1, 20, Arg.Any<CancellationToken>());
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("1")]
    [TestCase("InvalidReason")]
    public async Task ExecuteAsync_InvalidReasonString_ThrowsValidationFailed(string raw)
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(new ListReportsQuery(null, PageNumber: 1, PageSize: 20, Reason: raw)));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
        await _reports.DidNotReceiveWithAnyArgs().ListQueueAsync(default, default, default, default, default, default);
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("Room")]
    public async Task ExecuteAsync_InvalidTargetTypeString_ThrowsValidationFailed(string raw)
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(new ListReportsQuery(null, PageNumber: 1, PageSize: 20, TargetType: raw)));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
        await _reports.DidNotReceiveWithAnyArgs().ListQueueAsync(default, default, default, default, default, default);
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("1")]
    [TestCase("Closed")]
    [TestCase("Open,Dismissed")]
    public async Task ExecuteAsync_InvalidStatusString_ThrowsValidationFailed(string raw)
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(() =>
            _useCase.ExecuteAsync(new ListReportsQuery(raw, PageNumber: 1, PageSize: 20)));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
        await _reports.DidNotReceiveWithAnyArgs().ListQueueAsync(default, default, default, default, default, default);
    }

    [TestCase(0, 20)]
    [TestCase(-1, 20)]
    [TestCase(1, 0)]
    [TestCase(1, 51)]
    public async Task ExecuteAsync_InvalidPaging_ThrowsValidationFailed(int pageNumber, int pageSize)
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(() =>
            _useCase.ExecuteAsync(new ListReportsQuery(null, pageNumber, pageSize)));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
        await _reports.DidNotReceiveWithAnyArgs().ListQueueAsync(default, default, default, default, default, default);
    }
}
