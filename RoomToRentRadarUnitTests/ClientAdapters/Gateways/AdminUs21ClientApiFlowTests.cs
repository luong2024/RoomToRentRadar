using System.Globalization;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.ClientAdapters.Gateways;

/// <summary>
/// US21 / T21.3 full-stack Client-to-API E2E tests wiring real MAUI PageModels
/// (<see cref="AdminDashboardPageModel"/>, <see cref="AdminCampusEditorPageModel"/>, <see cref="AdminAuditLogsPageModel"/>)
/// through <see cref="HttpAdminGateway"/> into <see cref="TestApiFactory"/> + SQLite.
/// </summary>
[TestFixture]
public class AdminUs21ClientApiFlowTests
{
    private const string AdminAId = "admin-e2e-a";
    private const string AdminBId = "admin-e2e-b";

    private TestApiFactory _factory = null!;
    private HttpClient _adminAClient = null!;
    private HttpClient _adminBClient = null!;
    private HttpAdminGateway _adminAGateway = null!;
    private HttpAdminGateway _adminBGateway = null!;
    private INavigationService _navigation = null!;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));

        _factory = new TestApiFactory(new TestApiHostOptions
        {
            SeedDemoRooms = false,
            SeedExtendedDemoData = false,
            UseMockPush = true
        });

        _adminAClient = _factory.CreateAuthenticatedClient(AdminAId, role: "Admin", isVerified: true);
        _adminBClient = _factory.CreateAuthenticatedClient(AdminBId, role: "Admin", isVerified: true);
        _adminAGateway = new HttpAdminGateway(_adminAClient);
        _adminBGateway = new HttpAdminGateway(_adminBClient);
        _navigation = Substitute.For<INavigationService>();
    }

    [TearDown]
    public void TearDown()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
        _adminAClient.Dispose();
        _adminBClient.Dispose();
        _factory.Dispose();
    }

    // AC1, ADR-003: Dashboard PageModel loads live KPI counters from the real backend API.
    [Test]
    public async Task AdminDashboardFlow_LoadsLiveKpiCountersFromRealApi()
    {
        var pageModel = new AdminDashboardPageModel(_adminAGateway, _navigation);

        await pageModel.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(pageModel.State, Is.EqualTo(ViewState.Content));
            Assert.That(pageModel.HasContent, Is.True);
            Assert.That(pageModel.TotalUsers, Is.GreaterThanOrEqualTo(0));
            Assert.That(pageModel.TotalUsers, Is.EqualTo(
                pageModel.TotalStudents + pageModel.TotalLandlords + pageModel.TotalAdmins));
            Assert.That(pageModel.UpdatedAtText, Does.StartWith("Updated "));
        });
    }

    // AC2, ADR-003, ADR-012: Two-admin Campus Editor flow hits 412 on stale version,
    // recovers via ReloadSelectedCampusCommand, and saves v3 cleanly.
    [Test]
    public async Task AdminCampusEditorFlow_TwoAdminConcurrencyConflict_RecoversAndSavesLatestVersion()
    {
        var adminAPage = new AdminCampusEditorPageModel(_adminAGateway, _navigation);
        var adminBPage = new AdminCampusEditorPageModel(_adminBGateway, _navigation);

        await adminAPage.InitializeAsync();
        await adminBPage.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(adminAPage.State, Is.EqualTo(ViewState.Content));
            Assert.That(adminAPage.SelectedCampusId, Is.EqualTo("ICTU"));
            Assert.That(adminAPage.EditingVersion, Is.EqualTo(1));
            Assert.That(adminBPage.SelectedCampusId, Is.EqualTo("ICTU"));
            Assert.That(adminBPage.EditingVersion, Is.EqualTo(1));
        });

        // Admin A updates v1 -> v2
        adminAPage.NameInput = "ICTU Updated By Admin A";
        adminAPage.AddressInput = "Z115 Street, Thai Nguyen";
        adminAPage.IsCoordinatesVerifiedInput = true;
        await adminAPage.SaveCampusCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(adminAPage.IsFeedbackError, Is.False);
            Assert.That(adminAPage.EditingVersion, Is.EqualTo(2));
        });

        // Admin B attempts stale save with v1 -> 412 ETAG_MISMATCH
        adminBPage.NameInput = "ICTU Stale Edit By Admin B";
        await adminBPage.SaveCampusCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(adminBPage.IsConcurrencyConflict, Is.True);
            Assert.That(adminBPage.IsFeedbackError, Is.True);
        });

        // Admin B reloads latest server state (v2) and saves v3
        await adminBPage.ReloadSelectedCampusCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(adminBPage.IsConcurrencyConflict, Is.False);
            Assert.That(adminBPage.EditingVersion, Is.EqualTo(2));
            Assert.That(adminBPage.NameInput, Is.EqualTo("ICTU Updated By Admin A"));
        });

        adminBPage.NameInput = "ICTU Final By Admin B";
        await adminBPage.SaveCampusCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(adminBPage.IsFeedbackError, Is.False);
            Assert.That(adminBPage.EditingVersion, Is.EqualTo(3));
        });
    }

    // AC3, UC-44, ADR-003: Audit Logs Explorer filters live CAMPUS_UPDATED entries by actor, action, and UTC range.
    [Test]
    public async Task AdminAuditLogsFlow_FiltersLiveCampusUpdatedEntriesAndClearsFilters()
    {
        var editor = new AdminCampusEditorPageModel(_adminAGateway, _navigation);
        await editor.InitializeAsync();
        editor.NameInput = "ICTU Audited Name";
        await editor.SaveCampusCommand.ExecuteAsync(null);

        var todayUtc = DateTime.UtcNow.Date;
        var auditPage = new AdminAuditLogsPageModel(_adminAGateway, _navigation);
        await auditPage.InitializeAsync();

        auditPage.ActorQuery = AdminAId;
        auditPage.SelectedActionIndex = 1; // CAMPUS_UPDATED
        auditPage.FilterByDateRange = true;
        auditPage.FromDate = todayUtc.AddDays(-1);
        auditPage.ToDate = todayUtc.AddDays(1);
        await auditPage.ApplyFiltersCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(auditPage.State, Is.EqualTo(ViewState.Content));
            Assert.That(auditPage.HasValidationError, Is.False);
            Assert.That(auditPage.Logs, Is.Not.Empty);
            Assert.That(auditPage.Logs.All(l => l.Action == "CAMPUS_UPDATED" && l.UserId == AdminAId), Is.True);
        });

        await auditPage.ClearFiltersCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(auditPage.ActorQuery, Is.Empty);
            Assert.That(auditPage.SelectedActionIndex, Is.EqualTo(0));
            Assert.That(auditPage.FilterByDateRange, Is.False);
            Assert.That(auditPage.PageNumber, Is.EqualTo(1));
        });
    }
}
