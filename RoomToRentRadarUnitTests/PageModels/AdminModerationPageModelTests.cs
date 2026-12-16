using System.Globalization;
using System.Net;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Device.Core;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.PageModels;

/// <summary>
/// US19 / T19.2 &amp; T19.3 — Unit tests for <see cref="AdminModerationPageModel"/> (SCR-ADM-01: Users [UC-40 + UC-45] &amp; Reports [UC-42], US15).
/// </summary>
[TestFixture]
public class AdminModerationPageModelTests
{
    private static readonly DateTime FixedNowUtc = new(2026, 12, 8, 9, 0, 0, DateTimeKind.Utc);

    private IAdminGateway _adminGateway = null!;
    private INavigationService _navigation = null!;
    private IDeviceActions _deviceActions = null!;
    private AdminModerationPageModel _sut = null!;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));

        _adminGateway = Substitute.For<IAdminGateway>();
        _navigation = Substitute.For<INavigationService>();
        _deviceActions = Substitute.For<IDeviceActions>();

        _sut = new AdminModerationPageModel(_adminGateway, _navigation, _deviceActions);
    }

    [Test]
    public async Task InitializeAsync_DefaultsToUsersTabAndPopulatesUsers()
    {
        _adminGateway.ListAdminUsersAsync(null, null, null, 1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<AdminUserSummaryDto>(
                [SampleSummary("ll-1", UserRole.Landlord, isVerified: false, status: LandlordVerificationStatus.Pending, version: 2)],
                TotalCount: 1, PageNumber: 1, PageSize: 20));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.ActiveTab, Is.EqualTo(AdminModerationTab.Users));
            Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.Users, Has.Count.EqualTo(1));
            Assert.That(_sut.Users[0].IsPendingLandlord, Is.True);
            Assert.That(_sut.Users[0].FullName, Is.EqualTo("Nguyen Van A"));
        });
    }

    [Test]
    public async Task InitializeAsync_EmptyUsers_SetsEmptyState()
    {
        _adminGateway.ListAdminUsersAsync(null, null, null, 1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<AdminUserSummaryDto>([], 0, 1, 20));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Empty));
            Assert.That(_sut.HasContent, Is.False);
            Assert.That(_sut.UsersTabTitle, Is.EqualTo("Users"));
        });
    }

    [Test]
    public async Task ApproveLandlordCommand_SendsExpectedVersionAndUpdatesUserInPlace()
    {
        _adminGateway.ListAdminUsersAsync(null, null, null, 1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<AdminUserSummaryDto>(
                [SampleSummary("ll-1", UserRole.Landlord, isVerified: false, status: LandlordVerificationStatus.Pending, version: 3)],
                1, 1, 20));
        _adminGateway.ApproveLandlordAdminAsync("ll-1", 3, Arg.Any<CancellationToken>())
            .Returns(SampleDetail("ll-1", version: 4, isVerified: true, status: LandlordVerificationStatus.Approved));

        await _sut.InitializeAsync();
        await _sut.ApproveLandlordCommand.ExecuteAsync(_sut.Users[0]);

        await _adminGateway.Received(1).ApproveLandlordAdminAsync("ll-1", 3, Arg.Any<CancellationToken>());
        Assert.Multiple(() =>
        {
            Assert.That(_sut.Users, Has.Count.EqualTo(1));
            Assert.That(_sut.Users[0].IsPendingLandlord, Is.False);
            Assert.That(_sut.Users[0].IsVerified, Is.True);
            Assert.That(_sut.Users[0].Version, Is.EqualTo(4));
            Assert.That(_sut.HasFeedback, Is.True);
            Assert.That(_sut.IsFeedbackError, Is.False);
        });
    }

    [Test]
    public async Task ApproveLandlordCommand_WhenFilteredByPendingLandlord_RemovesApprovedAndReloadsIfMoreExist()
    {
        _adminGateway.ListAdminUsersAsync(null, null, "PendingLandlord", 1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>())
            .Returns(
                new PagedResult<AdminUserSummaryDto>(
                    [SampleSummary("ll-1", UserRole.Landlord, isVerified: false, status: LandlordVerificationStatus.Pending, version: 1)],
                    TotalCount: 2, PageNumber: 1, PageSize: 20),
                new PagedResult<AdminUserSummaryDto>(
                    [SampleSummary("ll-2", UserRole.Landlord, isVerified: false, status: LandlordVerificationStatus.Pending, version: 1, fullName: "Tran Van B")],
                    TotalCount: 1, PageNumber: 1, PageSize: 20));
        _adminGateway.ApproveLandlordAdminAsync("ll-1", 1, Arg.Any<CancellationToken>())
            .Returns(SampleDetail("ll-1", version: 2, isVerified: true, status: LandlordVerificationStatus.Approved));

        await _sut.FilterStatusCommand.ExecuteAsync("PendingLandlord");
        await _sut.ApproveLandlordCommand.ExecuteAsync(_sut.Users[0]);

        await _adminGateway.Received(2).ListAdminUsersAsync(null, null, "PendingLandlord", 1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>());
        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.Users, Has.Count.EqualTo(1));
            Assert.That(_sut.Users[0].Id, Is.EqualTo("ll-2"));
        });
    }

    [Test]
    public async Task ApproveLandlordCommand_PreconditionFailed_ShowsErrorAndReloadsUsers()
    {
        _adminGateway.ListAdminUsersAsync(null, null, null, 1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<AdminUserSummaryDto>(
                [SampleSummary("ll-1", UserRole.Landlord, isVerified: false, status: LandlordVerificationStatus.Pending, version: 1)],
                1, 1, 20));
        _adminGateway.ApproveLandlordAdminAsync("ll-1", 1, Arg.Any<CancellationToken>())
            .Returns<AdminUserDetailDto>(_ => throw new ApiException("Stale", HttpStatusCode.PreconditionFailed, "ETAG_MISMATCH"));

        await _sut.InitializeAsync();
        await _sut.ApproveLandlordCommand.ExecuteAsync(_sut.Users[0]);

        await _adminGateway.Received(2).ListAdminUsersAsync(null, null, null, 1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>());
        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasFeedback, Is.True);
            Assert.That(_sut.IsFeedbackError, Is.True);
        });
    }

    [Test]
    public async Task ConfirmRejectLandlordCommand_ValidatesReasonAndRejectsPendingLandlord()
    {
        _adminGateway.ListAdminUsersAsync(null, null, null, 1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<AdminUserSummaryDto>(
                [SampleSummary("ll-1", UserRole.Landlord, isVerified: false, status: LandlordVerificationStatus.Pending, version: 2)],
                1, 1, 20));
        _adminGateway.RejectLandlordAsync("ll-1", Arg.Any<ReasonRequest>(), 2, Arg.Any<CancellationToken>())
            .Returns(SampleDetail("ll-1", version: 3, isVerified: false, status: LandlordVerificationStatus.Rejected));

        await _sut.InitializeAsync();
        _sut.BeginRejectLandlordCommand.Execute(_sut.Users[0]);
        Assert.That(_sut.IsRejectPanelVisible, Is.True);

        // Blank reason blocked
        _sut.RejectReason = "   ";
        await _sut.ConfirmRejectLandlordCommand.ExecuteAsync(null);
        Assert.That(_sut.HasRejectReasonError, Is.True);
        await _adminGateway.DidNotReceive().RejectLandlordAsync(Arg.Any<string>(), Arg.Any<ReasonRequest>(), Arg.Any<long>(), Arg.Any<CancellationToken>());

        // Valid reason succeeds
        _sut.RejectReason = "  Phone unreachable  ";
        await _sut.ConfirmRejectLandlordCommand.ExecuteAsync(null);

        await _adminGateway.Received(1).RejectLandlordAsync(
            "ll-1",
            Arg.Is<ReasonRequest>(r => r.Reason == "Phone unreachable"),
            2,
            Arg.Any<CancellationToken>());
        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsRejectPanelVisible, Is.False);
            Assert.That(_sut.Users[0].IsPendingLandlord, Is.False);
            Assert.That(_sut.IsFeedbackError, Is.False);
        });
    }

    [Test]
    public async Task UsersTab_SearchFilterAndOpenUserDetail_CallsGatewayAndNavigates()
    {
        _adminGateway.ListAdminUsersAsync("nguyen", "Student", "Locked", 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<AdminUserSummaryDto>(
                [SampleSummary("u-42", UserRole.Student, isVerified: true, status: null, version: 1, isLocked: true)],
                TotalCount: 1, PageNumber: 1, PageSize: 20));

        _sut.SearchText = "  nguyen  ";
        await _sut.FilterRoleCommand.ExecuteAsync("Student");
        await _sut.FilterStatusCommand.ExecuteAsync("Locked");

        Assert.That(_sut.Users, Has.Count.EqualTo(1));
        await _sut.OpenUserDetailCommand.ExecuteAsync(_sut.Users[0]);
        await _navigation.Received(1).GoToAsync($"{AppRoutes.AdminUser}?userId=u-42");
    }

    [Test]
    public async Task SelectReportsTabCommand_LoadsOpenReportsAndNavigatesToReportDetail()
    {
        _adminGateway.ListReportsAsync(ReportStatus.Open, 1, AdminModerationPageModel.DefaultPageSize, Arg.Any<ReportTargetType?>(), Arg.Any<ReportReason?>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ReportDto>(
                [SampleReport("rep-1", "room-99", isHighPriority: true)],
                TotalCount: 3, PageNumber: 1, PageSize: 20));

        await _sut.SelectReportsTabCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.ActiveTab, Is.EqualTo(AdminModerationTab.Reports));
            Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.Reports, Has.Count.EqualTo(1));
            Assert.That(_sut.OpenReportsCount, Is.EqualTo(3));
            Assert.That(_sut.ReportsTabTitle, Is.EqualTo("Reports (3)"));
            Assert.That(_sut.ReportsTotalPages, Is.EqualTo(1));
            Assert.That(_sut.HasMultipleReportPages, Is.False);
        });

        await _sut.OpenReportDetailCommand.ExecuteAsync(_sut.Reports[0]);
        await _navigation.Received(1).GoToAsync($"{AppRoutes.AdminReport}?reportId=rep-1");
    }

    [Test]
    public async Task CultureSwitch_UpdatesLocalizedTabAndItemLabels()
    {
        _adminGateway.ListReportsAsync(ReportStatus.Open, 1, 20, Arg.Any<ReportTargetType?>(), Arg.Any<ReportReason?>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ReportDto>(
                [SampleReport("rep-1", "room-1", isHighPriority: true)],
                2, 1, 20));

        await _sut.SelectReportsTabCommand.ExecuteAsync(null);
        Assert.That(_sut.ReportsTabTitle, Is.EqualTo("Reports (2)"));
        Assert.That(_sut.UsersTabTitle, Is.EqualTo("Users"));

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        Assert.Multiple(() =>
        {
            Assert.That(_sut.ReportsTabTitle, Is.EqualTo("Báo cáo (2)"));
            Assert.That(_sut.UsersTabTitle, Is.EqualTo("Người dùng"));
            Assert.That(_sut.Reports[0].HighPriorityLabel, Is.EqualTo("Ưu tiên cao"));
        });
    }

    [Test]
    public async Task SessionRoleChanged_ToNonAdmin_ClearsAllSensitivePiiAndFilters()
    {
        var session = Substitute.For<IAppSession>();
        session.CurrentRole.Returns("Admin");
        var sut = new AdminModerationPageModel(_adminGateway, _navigation, _deviceActions, session);

        _adminGateway.ListAdminUsersAsync(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(), 1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<AdminUserSummaryDto>(
                [SampleSummary("ll-1", UserRole.Landlord, isVerified: false, status: LandlordVerificationStatus.Pending, version: 1)],
                TotalCount: 1, PageNumber: 1, PageSize: 20));
        _adminGateway.ListReportsAsync(ReportStatus.Open, 1, AdminModerationPageModel.DefaultPageSize, Arg.Any<ReportTargetType?>(), Arg.Any<ReportReason?>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ReportDto>(
                [SampleReport("rep-1", "room-1", isHighPriority: true)],
                TotalCount: 1, PageNumber: 1, PageSize: 20));

        await sut.InitializeAsync();
        sut.BeginRejectLandlordCommand.Execute(sut.Users[0]);
        sut.RejectReason = "Invalid ID";
        sut.SearchText = "landlord";
        await sut.FilterRoleCommand.ExecuteAsync("Landlord");
        await sut.FilterStatusCommand.ExecuteAsync("PendingLandlord");
        await sut.SelectReportsTabCommand.ExecuteAsync(null);

        session.CurrentRole.Returns((string?)null);
        session.RoleChanged += Raise.Event();

        Assert.Multiple(() =>
        {
            Assert.That(sut.Users, Is.Empty);
            Assert.That(sut.Reports, Is.Empty);
            Assert.That(sut.OpenReportsCount, Is.EqualTo(0));
            Assert.That(sut.SearchText, Is.Empty);
            Assert.That(sut.SelectedRole, Is.Null);
            Assert.That(sut.SelectedStatus, Is.Null);
            Assert.That(sut.RejectingLandlord, Is.Null);
            Assert.That(sut.RejectReason, Is.Empty);
            Assert.That(sut.HasContent, Is.False);
            Assert.That(sut.State, Is.EqualTo(ViewState.Empty));
        });
    }

    [Test]
    public async Task SessionEnded_ClearsAllSensitivePiiAndRejectState()
    {
        var session = Substitute.For<IAppSession>();
        session.CurrentRole.Returns("Admin");
        var sut = new AdminModerationPageModel(_adminGateway, _navigation, _deviceActions, session);

        _adminGateway.ListAdminUsersAsync(null, null, null, 1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<AdminUserSummaryDto>(
                [SampleSummary("ll-1", UserRole.Landlord, isVerified: false, status: LandlordVerificationStatus.Pending, version: 1)],
                TotalCount: 1, PageNumber: 1, PageSize: 20));

        await sut.InitializeAsync();
        sut.BeginRejectLandlordCommand.Execute(sut.Users[0]);
        sut.RejectReason = "Pending documents";

        session.SessionEnded += Raise.Event();

        Assert.Multiple(() =>
        {
            Assert.That(sut.Users, Is.Empty);
            Assert.That(sut.Reports, Is.Empty);
            Assert.That(sut.RejectingLandlord, Is.Null);
            Assert.That(sut.RejectReason, Is.Empty);
            Assert.That(sut.State, Is.EqualTo(ViewState.Empty));
        });
    }

    [Test]
    public async Task WhenBusyAction_BlocksTabSwitchSearchAndFilters()
    {
        _sut.IsBusyAction = true;
        _sut.SearchText = "keep-me";

        await _sut.SelectReportsTabCommand.ExecuteAsync(null);
        await _sut.SelectUsersTabCommand.ExecuteAsync(null);
        await _sut.SearchUsersCommand.ExecuteAsync(null);
        await _sut.ClearSearchCommand.ExecuteAsync(null);
        await _sut.FilterRoleCommand.ExecuteAsync("Student");
        await _sut.FilterStatusCommand.ExecuteAsync("Locked");
        await _sut.RefreshCommand.ExecuteAsync(null);

        await _adminGateway.DidNotReceive().ListAdminUsersAsync(
            Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(),
            Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        await _adminGateway.DidNotReceive().ListReportsAsync(
            Arg.Any<ReportStatus?>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<ReportTargetType?>(), Arg.Any<ReportReason?>(), Arg.Any<CancellationToken>());
        Assert.Multiple(() =>
        {
            Assert.That(_sut.ActiveTab, Is.EqualTo(AdminModerationTab.Users));
            Assert.That(_sut.SearchText, Is.EqualTo("keep-me"));
            Assert.That(_sut.SelectedRole, Is.Null);
            Assert.That(_sut.SelectedStatus, Is.Null);
        });
    }

    [Test]
    public async Task UsersPagination_NextAndPreviousPage_ReplacesPageItemsAndUpdatesIndicator()
    {
        _adminGateway.ListAdminUsersAsync(null, null, null, 1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<AdminUserSummaryDto>(
                [SampleSummary("u-1", UserRole.Student, isVerified: true, status: null, version: 1, fullName: "Page One User")],
                TotalCount: 25, PageNumber: 1, PageSize: 20));
        _adminGateway.ListAdminUsersAsync(null, null, null, 2, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<AdminUserSummaryDto>(
                [SampleSummary("u-21", UserRole.Student, isVerified: true, status: null, version: 1, fullName: "Page Two User")],
                TotalCount: 25, PageNumber: 2, PageSize: 20));

        await _sut.InitializeAsync();
        Assert.Multiple(() =>
        {
            Assert.That(_sut.UsersTotalPages, Is.EqualTo(2));
            Assert.That(_sut.HasMultipleUserPages, Is.True);
            Assert.That(_sut.CanGoPreviousUsersPage, Is.False);
            Assert.That(_sut.CanGoNextUsersPage, Is.True);
            Assert.That(_sut.UsersPageIndicatorText, Is.EqualTo("Page 1 / 2"));
        });

        await _sut.NextUsersPageCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(_sut.UsersCurrentPage, Is.EqualTo(2));
            Assert.That(_sut.Users, Has.Count.EqualTo(1));
            Assert.That(_sut.Users[0].Id, Is.EqualTo("u-21"));
            Assert.That(_sut.CanGoPreviousUsersPage, Is.True);
            Assert.That(_sut.CanGoNextUsersPage, Is.False);
            Assert.That(_sut.UsersPageIndicatorText, Is.EqualTo("Page 2 / 2"));
        });

        await _sut.PreviousUsersPageCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(_sut.UsersCurrentPage, Is.EqualTo(1));
            Assert.That(_sut.Users, Has.Count.EqualTo(1));
            Assert.That(_sut.Users[0].Id, Is.EqualTo("u-1"));
        });
    }

    [Test]
    public async Task RefreshCommand_WhenAlreadyLoading_DropsReentrantCallToPreventInfiniteLoop()
    {
        var tcs = new TaskCompletionSource<PagedResult<AdminUserSummaryDto>>();
        _adminGateway.ListAdminUsersAsync(null, null, null, 1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>())
            .Returns(_ => tcs.Task);

        var firstLoad = _sut.InitializeAsync();
        await _sut.RefreshCommand.ExecuteAsync(null);
        await _sut.RefreshSilentlyAsync();

        tcs.SetResult(new PagedResult<AdminUserSummaryDto>(
            [SampleSummary("u-1", UserRole.Student, isVerified: true, status: null, version: 1)],
            TotalCount: 1, PageNumber: 1, PageSize: 20));
        await firstLoad;

        await _adminGateway.Received(1).ListAdminUsersAsync(null, null, null, 1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>());
        Assert.That(_sut.IsRefreshing, Is.False);
    }

    [Test]
    public async Task ResetFiltersCommand_ClearsSearchAndDropdownIndicesAndReloadsPageOne()
    {
        _adminGateway.ListAdminUsersAsync(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(), 1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<AdminUserSummaryDto>([], 0, 1, 20));

        _sut.SearchText = "abc";
        await _sut.FilterRoleCommand.ExecuteAsync("Landlord");
        await _sut.FilterStatusCommand.ExecuteAsync("PendingLandlord");
        Assert.Multiple(() =>
        {
            Assert.That(_sut.SelectedRoleIndex, Is.EqualTo(2));
            Assert.That(_sut.SelectedStatusIndex, Is.EqualTo(1));
            Assert.That(_sut.HasActiveFilters, Is.True);
        });

        await _sut.ResetFiltersCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(_sut.SearchText, Is.Empty);
            Assert.That(_sut.SelectedRole, Is.Null);
            Assert.That(_sut.SelectedStatus, Is.Null);
            Assert.That(_sut.SelectedRoleIndex, Is.EqualTo(0));
            Assert.That(_sut.SelectedStatusIndex, Is.EqualTo(0));
            Assert.That(_sut.HasActiveFilters, Is.False);
        });
    }

    [Test]
    public async Task CultureSwitch_RebuildsFilterDropdownsWithoutTriggeringExtraApiCalls()
    {
        _adminGateway.ListAdminUsersAsync(null, "Student", null, 1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<AdminUserSummaryDto>([], 0, 1, 20));

        await _sut.FilterRoleCommand.ExecuteAsync("Student");
        Assert.That(_sut.SelectedRoleIndex, Is.EqualTo(1));

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(_sut.SelectedRoleIndex, Is.EqualTo(1));
            Assert.That(_sut.RoleFilterOptions[0], Is.EqualTo("Vai trò: Tất cả"));
            Assert.That(_sut.StatusFilterOptions[0], Is.EqualTo("Trạng thái: Tất cả"));
        });
        await _adminGateway.Received(1).ListAdminUsersAsync(null, "Student", null, 1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>());
    }

    [Test]
    public void CanCallPendingLandlord_RequiresPendingLandlordWithPhoneNumber()
    {
        var pendingWithPhone = new AdminUserListItemModel(SampleSummary("ll-1", UserRole.Landlord, isVerified: false, status: LandlordVerificationStatus.Pending, version: 1));
        var pendingWithoutPhone = new AdminUserListItemModel(SampleSummary("ll-2", UserRole.Landlord, isVerified: false, status: LandlordVerificationStatus.Pending, version: 1) with { PhoneNumber = "   " });
        var verifiedWithPhone = new AdminUserListItemModel(SampleSummary("ll-3", UserRole.Landlord, isVerified: true, status: LandlordVerificationStatus.Approved, version: 1));

        Assert.Multiple(() =>
        {
            Assert.That(pendingWithPhone.CanCallPendingLandlord, Is.True);
            Assert.That(pendingWithoutPhone.CanCallPendingLandlord, Is.False);
            Assert.That(verifiedWithPhone.CanCallPendingLandlord, Is.False);
        });
    }

    [Test]
    public async Task InitializeAsync_PreloadsOpenReportsCountForBadge_AndIgnoresPreloadErrors()
    {
        _adminGateway.ListAdminUsersAsync(null, null, null, 1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<AdminUserSummaryDto>(
                [SampleSummary("u-1", UserRole.Student, isVerified: true, status: null, version: 1)],
                TotalCount: 1, PageNumber: 1, PageSize: 20));
        _adminGateway.ListReportsAsync(ReportStatus.Open, 1, 1, Arg.Any<ReportTargetType?>(), Arg.Any<ReportReason?>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ReportDto>([], TotalCount: 4, PageNumber: 1, PageSize: 1));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.OpenReportsCount, Is.EqualTo(4));
            Assert.That(_sut.ReportsTabTitle, Is.EqualTo("Reports (4)"));
        });

        _adminGateway.ListReportsAsync(ReportStatus.Open, 1, 1, Arg.Any<ReportTargetType?>(), Arg.Any<ReportReason?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PagedResult<ReportDto>>(new HttpRequestException("offline")));

        await _sut.InitializeAsync();

        Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
    }

    [Test]
    public async Task InitializeAsync_ComputesKpiCountsInitialsFormattedPhoneAndCallHint()
    {
        var recentPending = new AdminUserSummaryDto(
            "ll-1",
            "hoa.rooms@gmail.com",
            "Nguyễn Thị Hoa",
            UserRole.Landlord,
            "0912345678",
            false,
            LandlordVerificationStatus.Pending,
            false,
            false,
            DateTime.UtcNow.AddHours(-5),
            1);
        var noPhonePending = new AdminUserSummaryDto(
            "ll-2",
            "nophone@gmail.com",
            "Admin",
            UserRole.Landlord,
            null,
            false,
            LandlordVerificationStatus.Pending,
            false,
            false,
            DateTime.UtcNow.AddDays(-2),
            1);

        _adminGateway.ListAdminUsersAsync(null, null, null, 1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<AdminUserSummaryDto>([recentPending, noPhonePending], TotalCount: 12, PageNumber: 1, PageSize: 20));
        _adminGateway.ListReportsAsync(ReportStatus.Open, 1, 1, Arg.Any<ReportTargetType?>(), Arg.Any<ReportReason?>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ReportDto>([], TotalCount: 3, PageNumber: 1, PageSize: 1));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.UsersCountText, Is.EqualTo("12"));
            Assert.That(_sut.ReportsCountText, Is.EqualTo("3"));
            Assert.That(_sut.ShowLandlordCallHint, Is.True);

            Assert.That(_sut.Users[0].Initials, Is.EqualTo("NH"));
            Assert.That(_sut.Users[0].FormattedPhoneNumber, Is.EqualTo("0912 345 678"));
            Assert.That(_sut.Users[0].CanCallPendingLandlord, Is.True);
            Assert.That(_sut.Users[0].IsPendingWithoutPhone, Is.False);
            Assert.That(_sut.Users[0].RelativeRegisteredText, Is.EqualTo("Registered 5 h ago"));

            Assert.That(_sut.Users[1].Initials, Is.EqualTo("AD"));
            Assert.That(_sut.Users[1].FormattedPhoneNumber, Is.EqualTo(string.Empty));
            Assert.That(_sut.Users[1].CanCallPendingLandlord, Is.False);
            Assert.That(_sut.Users[1].IsPendingWithoutPhone, Is.True);
            Assert.That(_sut.Users[1].RelativeRegisteredText, Is.EqualTo("Registered 2 d ago"));
        });

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Users[0].RelativeRegisteredText, Is.EqualTo("Đăng ký 5 giờ trước"));
            Assert.That(_sut.Users[1].RelativeRegisteredText, Is.EqualTo("Đăng ký 2 ngày trước"));
        });
    }

    [Test]
    public void AdminReportQueueItemModel_UserReportWithNullRoom_FallsBackToTargetUserName()
    {
        var dto = new ReportDto(
            Id: "rpt-u1",
            RoomId: null,
            RoomTitle: null,
            RoomStatus: null,
            ReporterId: "stu-1",
            ReporterName: "Sinh Vien 1",
            Reason: ReportReason.Harassment,
            Note: "Abusive chat",
            Status: ReportStatus.Open,
            IsHighPriority: false,
            CreatedAtUtc: FixedNowUtc,
            ResolvedAtUtc: null,
            ResolutionNote: null,
            TargetType: ReportTargetType.User,
            TargetUserId: "ll-1",
            TargetUserName: "Chu Tro Vi Pham",
            TargetUserRole: UserRole.Landlord);

        var item = new AdminReportQueueItemModel(dto);

        Assert.Multiple(() =>
        {
            Assert.That(item.RoomId, Is.EqualTo(string.Empty));
            Assert.That(item.RoomTitle, Is.EqualTo("Chu Tro Vi Pham"));
            Assert.That(item.Reason, Is.EqualTo(ReportReason.Harassment));
        });
    }

    [Test]
    public void AdminModerationTab_ExposesOnlyUsersAndReports_RetiringListingApprovalQueues()
    {
        var tabs = Enum.GetValues<AdminModerationTab>();
        var tabNames = Enum.GetNames<AdminModerationTab>();

        Assert.Multiple(() =>
        {
            Assert.That(tabs, Is.EqualTo(new[] { AdminModerationTab.Users, AdminModerationTab.Reports }));
            Assert.That(tabNames, Is.EqualTo(new[] { "Users", "Reports" }));
        });
    }

    [Test]
    public async Task ReportsTab_ThreeWayFilters_QueryGatewayPreserveOpenKpiAndNarrowReasons()
    {
        _adminGateway.ListReportsAsync(
                ReportStatus.Open, 1, AdminModerationPageModel.DefaultPageSize, null, null, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ReportDto>(
                [SampleReport("rep-open-1", "room-1", isHighPriority: true)],
                TotalCount: 7, PageNumber: 1, PageSize: 20));
        _adminGateway.ListReportsAsync(
                ReportStatus.ActionTaken, 1, AdminModerationPageModel.DefaultPageSize, null, null, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ReportDto>([], TotalCount: 2, PageNumber: 1, PageSize: 20));
        _adminGateway.ListReportsAsync(
                ReportStatus.ActionTaken, 1, AdminModerationPageModel.DefaultPageSize, ReportTargetType.User, null, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ReportDto>([], TotalCount: 1, PageNumber: 1, PageSize: 20));
        _adminGateway.ListReportsAsync(
                ReportStatus.ActionTaken, 1, AdminModerationPageModel.DefaultPageSize, ReportTargetType.User, ReportReason.Harassment, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ReportDto>(
                [SampleUserReport("rep-u1", "ll-1", ReportReason.Harassment, ReportStatus.ActionTaken, ReportEnforcementAction.LockUser, "conv-9")],
                TotalCount: 1, PageNumber: 1, PageSize: 20));
        _adminGateway.ListReportsAsync(
                ReportStatus.ActionTaken, 1, AdminModerationPageModel.DefaultPageSize, ReportTargetType.Listing, null, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ReportDto>([], TotalCount: 0, PageNumber: 1, PageSize: 20));

        await _sut.SelectReportsTabCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(_sut.OpenReportsCount, Is.EqualTo(7));
            Assert.That(_sut.ReportsTotalCount, Is.EqualTo(7));
            Assert.That(_sut.AvailableReportReasons, Has.Count.EqualTo(10)); // All + 9 reasons
            Assert.That(_sut.HasActiveReportFilters, Is.False);
        });

        await _sut.FilterReportStatusCommand.ExecuteAsync("ActionTaken");
        Assert.Multiple(() =>
        {
            Assert.That(_sut.SelectedReportStatus, Is.EqualTo(ReportStatus.ActionTaken));
            Assert.That(_sut.IsReportStatusActionTaken, Is.True);
            Assert.That(_sut.OpenReportsCount, Is.EqualTo(7)); // Global open KPI preserved
            Assert.That(_sut.ReportsTotalCount, Is.EqualTo(2));
            Assert.That(_sut.HasActiveReportFilters, Is.True);
        });

        await _sut.FilterReportTargetTypeCommand.ExecuteAsync("User");
        Assert.Multiple(() =>
        {
            Assert.That(_sut.SelectedReportTargetType, Is.EqualTo(ReportTargetType.User));
            Assert.That(_sut.AvailableReportReasons, Has.Count.EqualTo(7)); // All + 6 user reasons
            Assert.That(_sut.AvailableReportReasons.Select(c => c.Reason), Does.Contain(ReportReason.Harassment));
            Assert.That(_sut.AvailableReportReasons.Select(c => c.Reason), Does.Not.Contain(ReportReason.AlreadyRented));
        });

        var harassmentChip = _sut.AvailableReportReasons.Single(c => c.Reason == ReportReason.Harassment);
        await _sut.SelectReportReasonCommand.ExecuteAsync(harassmentChip);
        Assert.Multiple(() =>
        {
            Assert.That(_sut.SelectedReportReason, Is.EqualTo(ReportReason.Harassment));
            Assert.That(harassmentChip.IsSelected, Is.True);
            Assert.That(_sut.Reports, Has.Count.EqualTo(1));
            Assert.That(_sut.Reports[0].IsUserTarget, Is.True);
            Assert.That(_sut.Reports[0].HasChatContext, Is.True);
            Assert.That(_sut.Reports[0].HasEnforcementAction, Is.True);
            Assert.That(_sut.Reports[0].EnforcementActionLabel, Is.EqualTo("Account locked"));
            Assert.That(_sut.Reports[0].ReasonLabel, Is.EqualTo("Harassment or abusive behaviour"));
        });

        // Switching to Listing target automatically clears incompatible User-only reason (Harassment).
        await _sut.FilterReportTargetTypeCommand.ExecuteAsync("Listing");
        Assert.Multiple(() =>
        {
            Assert.That(_sut.SelectedReportTargetType, Is.EqualTo(ReportTargetType.Listing));
            Assert.That(_sut.SelectedReportReason, Is.Null);
            Assert.That(_sut.AvailableReportReasons, Has.Count.EqualTo(7)); // All + 6 listing reasons
            Assert.That(_sut.AvailableReportReasons.Select(c => c.Reason), Does.Contain(ReportReason.AlreadyRented));
            Assert.That(_sut.AvailableReportReasons.Select(c => c.Reason), Does.Not.Contain(ReportReason.Harassment));
            Assert.That(_sut.State, Is.EqualTo(ViewState.Empty));
            Assert.That(_sut.EmptyTitle, Is.EqualTo("No matching reports"));
            Assert.That(_sut.EmptyActionCommand, Is.EqualTo(_sut.ResetReportFiltersCommand));
        });

        await _sut.ResetReportFiltersCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(_sut.SelectedReportStatus, Is.EqualTo(ReportStatus.Open));
            Assert.That(_sut.SelectedReportTargetType, Is.Null);
            Assert.That(_sut.SelectedReportReason, Is.Null);
            Assert.That(_sut.HasActiveReportFilters, Is.False);
            Assert.That(_sut.AvailableReportReasons, Has.Count.EqualTo(10));
            Assert.That(_sut.EmptyActionCommand, Is.Null);
            Assert.That(_sut.Reports, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task ReportsTab_WhenBusyAction_BlocksAllReportFilterCommands()
    {
        _sut.IsBusyAction = true;

        await _sut.FilterReportStatusCommand.ExecuteAsync("Dismissed");
        await _sut.FilterReportTargetTypeCommand.ExecuteAsync("User");
        await _sut.SelectReportReasonCommand.ExecuteAsync(_sut.AvailableReportReasons[1]);
        await _sut.ResetReportFiltersCommand.ExecuteAsync(null);

        await _adminGateway.DidNotReceive().ListReportsAsync(
            Arg.Any<ReportStatus?>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<ReportTargetType?>(), Arg.Any<ReportReason?>(), Arg.Any<CancellationToken>());
        Assert.Multiple(() =>
        {
            Assert.That(_sut.SelectedReportStatus, Is.EqualTo(ReportStatus.Open));
            Assert.That(_sut.SelectedReportTargetType, Is.Null);
            Assert.That(_sut.SelectedReportReason, Is.Null);
        });
    }

    [Test]
    public async Task ReportsTab_CultureSwitch_RefreshesAllNineReasonsTargetStatusAndEnforcementLabels()
    {
        _adminGateway.ListReportsAsync(
                ReportStatus.Open, 1, AdminModerationPageModel.DefaultPageSize, null, null, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ReportDto>(
                [SampleUserReport("rep-u2", "ll-2", ReportReason.FakeProfile, ReportStatus.ActionTaken, ReportEnforcementAction.WarnUser, "conv-5")],
                TotalCount: 1, PageNumber: 1, PageSize: 20));

        await _sut.SelectReportsTabCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(_sut.Reports[0].TargetTypeLabel, Is.EqualTo("User"));
            Assert.That(_sut.Reports[0].StatusLabel, Is.EqualTo("Action taken"));
            Assert.That(_sut.Reports[0].ReasonLabel, Is.EqualTo("Fake or misleading profile"));
            Assert.That(_sut.Reports[0].EnforcementActionLabel, Is.EqualTo("Warning issued"));
            Assert.That(_sut.Reports[0].ChatBadgeLabel, Is.EqualTo("Chat"));
        });

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        Assert.Multiple(() =>
        {
            Assert.That(_sut.Reports[0].TargetTypeLabel, Is.EqualTo("Người dùng"));
            Assert.That(_sut.Reports[0].StatusLabel, Is.EqualTo("Đã xử lý"));
            Assert.That(_sut.Reports[0].ReasonLabel, Is.EqualTo("Tài khoản giả mạo hoặc sai lệch"));
            Assert.That(_sut.Reports[0].EnforcementActionLabel, Is.EqualTo("Đã cảnh báo"));
            Assert.That(_sut.Reports[0].ChatBadgeLabel, Is.EqualTo("Tin nhắn"));
            Assert.That(_sut.AvailableReportReasons.Single(c => c.Reason == ReportReason.Spam).Label, Is.EqualTo("Spam hoặc tin nhắn rác"));
        });
    }

    [Test]
    public async Task ReportsTab_RefreshWhenFiltered_RefreshesFilteredQueueAndGlobalOpenKpi()
    {
        _adminGateway.ListReportsAsync(
                ReportStatus.Dismissed, 1, AdminModerationPageModel.DefaultPageSize, null, null, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ReportDto>(
                [SampleUserReport("rep-d1", "ll-3", ReportReason.Spam, ReportStatus.Dismissed, null, null)],
                TotalCount: 1, PageNumber: 1, PageSize: 20));
        _adminGateway.ListReportsAsync(
                ReportStatus.Open, 1, 1, null, null, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ReportDto>([], TotalCount: 4, PageNumber: 1, PageSize: 1));

        await _sut.FilterReportStatusCommand.ExecuteAsync("Dismissed");
        await _sut.RefreshSilentlyAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.ReportsTotalCount, Is.EqualTo(1));
            Assert.That(_sut.OpenReportsCount, Is.EqualTo(4));
            Assert.That(_sut.ReportsCountText, Is.EqualTo("4"));
        });
    }

    [Test]
    public async Task ReportsTab_PaginationClamp_WhenLastItemOnPage2IsResolved_ReloadsPage1InsteadOfEmpty()
    {
        var page1Items = Enumerable.Range(1, 20)
            .Select(i => SampleReport($"rep-{i}", $"room-{i}", isHighPriority: false))
            .ToArray();

        _adminGateway.ListReportsAsync(
                ReportStatus.Open, 1, AdminModerationPageModel.DefaultPageSize, null, null, Arg.Any<CancellationToken>())
            .Returns(
                new PagedResult<ReportDto>(page1Items, TotalCount: 21, PageNumber: 1, PageSize: 20),
                new PagedResult<ReportDto>(page1Items, TotalCount: 20, PageNumber: 1, PageSize: 20));
        _adminGateway.ListReportsAsync(
                ReportStatus.Open, 2, AdminModerationPageModel.DefaultPageSize, null, null, Arg.Any<CancellationToken>())
            .Returns(
                new PagedResult<ReportDto>([SampleReport("rep-21", "room-21", isHighPriority: false)], TotalCount: 21, PageNumber: 2, PageSize: 20),
                new PagedResult<ReportDto>([], TotalCount: 20, PageNumber: 2, PageSize: 20));

        await _sut.SelectReportsTabCommand.ExecuteAsync(null);
        await _sut.NextReportsPageCommand.ExecuteAsync(null);
        Assert.That(_sut.ReportsCurrentPage, Is.EqualTo(2));

        // Returning from SCR-ADM-03 after resolving the sole item on page 2 triggers silent refresh.
        await _sut.RefreshSilentlyAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.HasContent, Is.True);
            Assert.That(_sut.ReportsCurrentPage, Is.EqualTo(1));
            Assert.That(_sut.ReportsTotalCount, Is.EqualTo(20));
            Assert.That(_sut.OpenReportsCount, Is.EqualTo(20));
            Assert.That(_sut.Reports, Has.Count.EqualTo(20));
        });
    }

    [Test]
    public async Task ReportsTab_ConcurrentFilterSwitch_DoesNotOverwriteGlobalOpenReportsKpi()
    {
        var firstLoadGate = new TaskCompletionSource<PagedResult<ReportDto>>();
        _adminGateway.ListReportsAsync(
                ReportStatus.Open, 1, AdminModerationPageModel.DefaultPageSize, null, null, Arg.Any<CancellationToken>())
            .Returns(_ => firstLoadGate.Task);
        _adminGateway.ListReportsAsync(
                ReportStatus.Dismissed, 1, AdminModerationPageModel.DefaultPageSize, null, null, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ReportDto>([], TotalCount: 2, PageNumber: 1, PageSize: 20));

        var selectTabTask = _sut.SelectReportsTabCommand.ExecuteAsync(null);
        var switchFilterTask = _sut.FilterReportStatusCommand.ExecuteAsync("Dismissed");

        firstLoadGate.SetResult(new PagedResult<ReportDto>(
            [SampleReport("rep-open-1", "room-1", isHighPriority: true)],
            TotalCount: 9, PageNumber: 1, PageSize: 20));

        await Task.WhenAll(selectTabTask, switchFilterTask);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.SelectedReportStatus, Is.EqualTo(ReportStatus.Dismissed));
            Assert.That(_sut.OpenReportsCount, Is.EqualTo(9));
            Assert.That(_sut.ReportsTotalCount, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task ReportsTab_InvalidFilterValues_AreIgnoredWithoutCallingGateway()
    {
        await _sut.FilterReportStatusCommand.ExecuteAsync("UnknownStatus");
        await _sut.FilterReportTargetTypeCommand.ExecuteAsync("UnknownTarget");
        await _sut.SelectReportReasonCommand.ExecuteAsync(null);

        await _adminGateway.DidNotReceive().ListReportsAsync(
            Arg.Any<ReportStatus?>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<ReportTargetType?>(), Arg.Any<ReportReason?>(), Arg.Any<CancellationToken>());
        Assert.Multiple(() =>
        {
            Assert.That(_sut.SelectedReportStatus, Is.EqualTo(ReportStatus.Open));
            Assert.That(_sut.SelectedReportTargetType, Is.Null);
            Assert.That(_sut.SelectedReportReason, Is.Null);
        });
    }

    [Test]
    public async Task OpenReportDetailCommand_ConcurrentDoubleTap_NavigatesOnlyOnce()
    {
        var navGate = new TaskCompletionSource();
        _navigation.GoToAsync(Arg.Any<string>(), Arg.Any<IDictionary<string, object>?>())
            .Returns(_ => navGate.Task);

        var item = new AdminReportQueueItemModel(SampleReport("rep-1", "room-1", isHighPriority: true));

        var firstTap = _sut.OpenReportDetailCommand.ExecuteAsync(item);
        var secondTap = _sut.OpenReportDetailCommand.ExecuteAsync(item);

        navGate.SetResult();
        await Task.WhenAll(firstTap, secondTap);

        await _navigation.Received(1).GoToAsync(
            $"{AppRoutes.AdminReport}?reportId=rep-1",
            Arg.Any<IDictionary<string, object>?>());
    }

    [Test]
    public async Task ReportsTab_AccessibilityText_ReflectsSelectionAndReLocalizesOnCultureSwitch()
    {
        _adminGateway.ListReportsAsync(
                ReportStatus.Open, 1, AdminModerationPageModel.DefaultPageSize, null, null, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ReportDto>(
                [SampleUserReport("rep-u1", "ll-1", ReportReason.Harassment, ReportStatus.Open, null, "conv-1")],
                TotalCount: 1, PageNumber: 1, PageSize: 20));

        await _sut.SelectReportsTabCommand.ExecuteAsync(null);

        var openChip = _sut.ReportStatusChips.Single(c => c.Parameter == "Open");
        var dismissedChip = _sut.ReportStatusChips.Single(c => c.Parameter == "Dismissed");
        var targetAllChip = _sut.ReportTargetTypeChips.Single(c => c.Parameter == "All");
        var targetUserChip = _sut.ReportTargetTypeChips.Single(c => c.Parameter == "User");

        Assert.Multiple(() =>
        {
            Assert.That(_sut.ReportStatusChips, Has.Count.EqualTo(4));
            Assert.That(_sut.ReportTargetTypeChips, Has.Count.EqualTo(3));
            Assert.That(openChip.IsSelected, Is.True);
            Assert.That(openChip.AccessibilityText, Is.EqualTo("Open, selected"));
            Assert.That(dismissedChip.IsSelected, Is.False);
            Assert.That(dismissedChip.AccessibilityText, Is.EqualTo("Dismissed"));
            Assert.That(targetAllChip.IsSelected, Is.True);
            Assert.That(targetAllChip.AccessibilityText, Is.EqualTo("All, selected"));
            Assert.That(targetUserChip.IsSelected, Is.False);
            Assert.That(targetUserChip.AccessibilityText, Is.EqualTo("User"));
            Assert.That(_sut.Reports[0].AccessibilityText, Does.Contain("User").And.Contain("Chu Tro X").And.Contain("Open"));
        });

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(openChip.AccessibilityText, Is.EqualTo("Đang mở, đã chọn"));
            Assert.That(targetUserChip.AccessibilityText, Is.EqualTo("Người dùng"));
            Assert.That(_sut.Reports[0].AccessibilityText, Does.Contain("Người dùng").And.Contain("Chu Tro X").And.Contain("Đang mở"));
        });
    }

    [Test]
    public async Task SessionEnded_ResetsReportFiltersAndCounts()
    {
        var session = Substitute.For<IAppSession>();
        session.CurrentRole.Returns("Admin");
        var sut = new AdminModerationPageModel(_adminGateway, _navigation, _deviceActions, session);

        _adminGateway.ListReportsAsync(
                ReportStatus.Dismissed, 1, AdminModerationPageModel.DefaultPageSize, null, null, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ReportDto>(
                [SampleUserReport("rep-d1", "ll-3", ReportReason.Spam, ReportStatus.Dismissed, null, null)],
                TotalCount: 1, PageNumber: 1, PageSize: 20));

        await sut.FilterReportStatusCommand.ExecuteAsync("Dismissed");
        Assert.That(sut.Reports, Has.Count.EqualTo(1));

        session.SessionEnded += Raise.Event();

        Assert.Multiple(() =>
        {
            Assert.That(sut.Reports, Is.Empty);
            Assert.That(sut.ReportsTotalCount, Is.EqualTo(0));
            Assert.That(sut.OpenReportsCount, Is.EqualTo(0));
            Assert.That(sut.SelectedReportStatus, Is.EqualTo(ReportStatus.Open));
            Assert.That(sut.SelectedReportTargetType, Is.Null);
            Assert.That(sut.SelectedReportReason, Is.Null);
        });
    }

    private static ReportDto SampleUserReport(
        string id,
        string targetUserId,
        ReportReason reason,
        ReportStatus status,
        ReportEnforcementAction? enforcementAction,
        string? conversationId) => new(
        Id: id,
        RoomId: null,
        RoomTitle: null,
        RoomStatus: null,
        ReporterId: "stu-1",
        ReporterName: "Sinh Vien A",
        Reason: reason,
        Note: "Abusive behaviour",
        Status: status,
        IsHighPriority: false,
        CreatedAtUtc: FixedNowUtc,
        ResolvedAtUtc: status == ReportStatus.Open ? null : FixedNowUtc,
        ResolutionNote: status == ReportStatus.Open ? null : "Handled",
        TargetType: ReportTargetType.User,
        TargetUserId: targetUserId,
        TargetUserName: "Chu Tro X",
        TargetUserRole: UserRole.Landlord,
        EnforcementAction: enforcementAction,
        ConversationId: conversationId,
        Version: 2);

    private static AdminUserSummaryDto SampleSummary(
        string id,
        UserRole role,
        bool isVerified,
        LandlordVerificationStatus? status,
        int version,
        bool isLocked = false,
        string fullName = "Nguyen Van A") => new(
        id,
        $"{id}@example.com",
        fullName,
        role,
        "0912345678",
        isVerified,
        status,
        isLocked,
        isLocked,
        FixedNowUtc,
        version);

    private static AdminUserDetailDto SampleDetail(
        string id,
        int version,
        bool isVerified,
        LandlordVerificationStatus? status) => new(
        id, "ll@example.com", "Nguyen Van A", UserRole.Landlord, AuthProvider.Local,
        "0912345678", null, isVerified, status, null, false, false, null, null, null, 0, "en",
        FixedNowUtc, FixedNowUtc, version);

    private static ReportDto SampleReport(string id, string roomId, bool isHighPriority) => new(
        id,
        roomId,
        "Boarding room near ICTU",
        ListingStatus.Available,
        "student-1",
        "Student Reporter",
        ReportReason.Scam,
        "Suspicious deposit request",
        ReportStatus.Open,
        isHighPriority,
        FixedNowUtc,
        null,
        null);
}
