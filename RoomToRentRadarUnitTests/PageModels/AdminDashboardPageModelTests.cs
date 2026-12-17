using System.Globalization;
using System.Net;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.PageModels;

/// <summary>
/// US21 / T21.2 (AC1, AC4) — Unit tests for <see cref="AdminDashboardPageModel"/>.
/// </summary>
[TestFixture]
public class AdminDashboardPageModelTests
{
    private static readonly DateTime FixedNowUtc = new(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc);

    private IAdminGateway _adminGateway = null!;
    private INavigationService _navigation = null!;
    private AdminDashboardPageModel _sut = null!;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
        _adminGateway = Substitute.For<IAdminGateway>();
        _navigation = Substitute.For<INavigationService>();
        _sut = new AdminDashboardPageModel(_adminGateway, _navigation);
    }

    [TearDown]
    public void TearDown() => LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));

    [Test]
    public async Task InitializeAsync_Success_PopulatesAllKpiCountersAndContentState()
    {
        var summary = new AdminDashboardSummaryDto(
            UsersByRole: new AdminUsersByRoleCountDto(100, 20, 2, 122),
            PendingLandlordsCount: 5,
            Listings: new AdminListingsSummaryCountDto(64, 4, 3),
            OpenReportsCount: 7,
            GeneratedAtUtc: FixedNowUtc);

        _adminGateway.GetAdminDashboardSummaryAsync(Arg.Any<CancellationToken>())
            .Returns(summary);

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.HasContent, Is.True);
            Assert.That(_sut.TotalUsers, Is.EqualTo(122));
            Assert.That(_sut.TotalStudents, Is.EqualTo(100));
            Assert.That(_sut.TotalLandlords, Is.EqualTo(20));
            Assert.That(_sut.TotalAdmins, Is.EqualTo(2));
            Assert.That(_sut.PendingLandlordsCount, Is.EqualTo(5));
            Assert.That(_sut.ActiveListingsCount, Is.EqualTo(64));
            Assert.That(_sut.SuspendedListingsCount, Is.EqualTo(4));
            Assert.That(_sut.LowRatedFlaggedCount, Is.EqualTo(3));
            Assert.That(_sut.OpenReportsCount, Is.EqualTo(7));
            Assert.That(_sut.UpdatedAtText, Does.StartWith("Updated "));
        });
    }

    [Test]
    public async Task InitializeAsync_ForbiddenApiException_TransitionsToErrorState()
    {
        _adminGateway.GetAdminDashboardSummaryAsync(Arg.Any<CancellationToken>())
            .Returns<AdminDashboardSummaryDto>(_ => throw new ApiException(
                "Admin access required.",
                HttpStatusCode.Forbidden,
                "FORBIDDEN_ROLE"));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Error));
            Assert.That(_sut.ErrorMessage, Is.Not.Empty);
        });
    }

    [Test]
    public async Task NavigationCommands_RouteToCampusesAndAuditLogs()
    {
        await _sut.OpenCampusesCommand.ExecuteAsync(null);
        await _sut.OpenAuditLogsCommand.ExecuteAsync(null);

        await _navigation.Received(1).GoToAsync(AppRoutes.AdminCampuses);
        await _navigation.Received(1).GoToAsync(AppRoutes.AdminAuditLogs);
    }

    [Test]
    public async Task CultureSwitch_UpdatesLocalizedTimestampPrefix()
    {
        var summary = new AdminDashboardSummaryDto(
            new AdminUsersByRoleCountDto(1, 1, 1, 3), 0,
            new AdminListingsSummaryCountDto(1, 0, 0), 0, FixedNowUtc);
        _adminGateway.GetAdminDashboardSummaryAsync(Arg.Any<CancellationToken>()).Returns(summary);

        await _sut.InitializeAsync();
        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.That(_sut.UpdatedAtText, Does.StartWith("Cập nhật "));
    }
}
