using System.Globalization;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Audit;
using RoomToRentRadar.Ports.Contracts.Responses.Audit;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.PageModels;

/// <summary>
/// US21 / T21.2 (AC3, UC-44) — Unit tests for <see cref="AdminAuditLogsPageModel"/>.
/// </summary>
[TestFixture]
public class AdminAuditLogsPageModelTests
{
    private static readonly DateTime FixedNowUtc = new(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc);

    private IAdminGateway _adminGateway = null!;
    private INavigationService _navigation = null!;
    private AdminAuditLogsPageModel _sut = null!;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
        _adminGateway = Substitute.For<IAdminGateway>();
        _navigation = Substitute.For<INavigationService>();
        _sut = new AdminAuditLogsPageModel(_adminGateway, _navigation);
    }

    [TearDown]
    public void TearDown() => LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));

    [Test]
    public async Task InitializeAsync_WithLogs_PopulatesListAndPagination()
    {
        var page = new PagedResult<AuditLogDto>([SampleLog("log-1")], TotalCount: 45, PageNumber: 1, PageSize: 20);
        _adminGateway.GetAuditLogsAsync(Arg.Any<AuditLogQueryRequest>(), Arg.Any<CancellationToken>())
            .Returns(page);

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.Logs, Has.Count.EqualTo(1));
            Assert.That(_sut.PageNumber, Is.EqualTo(1));
            Assert.That(_sut.TotalPages, Is.EqualTo(3));
            Assert.That(_sut.CanGoPrevious, Is.False);
            Assert.That(_sut.CanGoNext, Is.True);
        });
    }

    [Test]
    public async Task ApplyFiltersCommand_InvalidDateRange_SetsValidationErrorWithoutCallingGateway()
    {
        _sut.FilterByDateRange = true;
        _sut.FromDate = new DateTime(2026, 12, 15);
        _sut.ToDate = new DateTime(2026, 12, 10);

        await _sut.ApplyFiltersCommand.ExecuteAsync(null);

        Assert.That(_sut.HasValidationError, Is.True);
        await _adminGateway.DidNotReceive().GetAuditLogsAsync(
            Arg.Any<AuditLogQueryRequest>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ApplyFiltersCommand_And_Pagination_ForwardExpectedCriteria()
    {
        AuditLogQueryRequest? captured = null;
        _adminGateway.GetAuditLogsAsync(Arg.Any<AuditLogQueryRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                captured = call.Arg<AuditLogQueryRequest>();
                return new PagedResult<AuditLogDto>([SampleLog("log-1")], TotalCount: 45, PageNumber: captured.PageNumber, PageSize: 20);
            });

        _sut.ActorQuery = " admin@ictu.edu.vn ";
        _sut.SelectedActionIndex = 1; // CAMPUS_UPDATED
        _sut.FilterByDateRange = true;
        _sut.FromDate = new DateTime(2026, 12, 1);
        _sut.ToDate = new DateTime(2026, 12, 10);

        await _sut.ApplyFiltersCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(captured, Is.Not.Null);
            Assert.That(captured!.Actor, Is.EqualTo("admin@ictu.edu.vn"));
            Assert.That(captured.Action, Is.EqualTo("CAMPUS_UPDATED"));
            Assert.That(captured.FromUtc, Is.EqualTo(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc)));
            Assert.That(captured.PageNumber, Is.EqualTo(1));
        });

        await _sut.NextPageCommand.ExecuteAsync(null);
        Assert.That(captured!.PageNumber, Is.EqualTo(2));

        await _sut.ClearFiltersCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(_sut.ActorQuery, Is.Empty);
            Assert.That(_sut.SelectedActionIndex, Is.EqualTo(0));
            Assert.That(_sut.FilterByDateRange, Is.False);
            Assert.That(captured!.PageNumber, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task InitializeAsync_NoResults_SetsEmptyState_AndToggleExpandWorks()
    {
        _adminGateway.GetAuditLogsAsync(Arg.Any<AuditLogQueryRequest>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<AuditLogDto>([], TotalCount: 0, PageNumber: 1, PageSize: 20));

        await _sut.InitializeAsync();
        Assert.That(_sut.State, Is.EqualTo(ViewState.Empty));

        var item = new AuditLogItemModel(SampleLog("log-2"));
        Assert.That(item.IsExpanded, Is.False);
        _sut.ToggleExpandCommand.Execute(item);
        Assert.That(item.IsExpanded, Is.True);
    }

    private static AuditLogDto SampleLog(string id) => new(
        Id: id,
        UserId: "admin-1",
        UserEmail: "admin@ictu.edu.vn",
        Role: "Admin",
        Action: "CAMPUS_UPDATED",
        EntityType: "Campus",
        EntityId: "ictu",
        DetailsJson: "{\"shortName\":\"ICTU\"}",
        IpAddress: "127.0.0.1",
        UserAgent: "TestAgent",
        StatusCode: 200,
        DurationMs: 14,
        IsSuccess: true,
        ErrorMessage: null,
        TimestampUtc: FixedNowUtc);
}
