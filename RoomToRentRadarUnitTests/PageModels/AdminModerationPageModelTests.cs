using System.Globalization;
using System.Net;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Device.Core;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.PageModels;

/// <summary>
/// US19 / T19.2 & T19.3 — Unit tests for <see cref="AdminModerationPageModel"/> (SCR-ADM-01, UC-40, UC-45, US15).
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
    public async Task InitializeAsync_WithPendingLandlords_PopulatesQueueAndCount()
    {
        _adminGateway.ListPendingLandlordsAsync(1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<PendingLandlordDto>(
                [new PendingLandlordDto("ll-1", "Nguyen Van A", "ll@example.com", "0912345678", FixedNowUtc, Version: 2)],
                TotalCount: 1, PageNumber: 1, PageSize: 20));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.PendingLandlords, Has.Count.EqualTo(1));
            Assert.That(_sut.PendingLandlordsCount, Is.EqualTo(1));
            Assert.That(_sut.LandlordsTabTitle, Is.EqualTo("Landlords (1)"));
            Assert.That(_sut.PendingLandlords[0].FullName, Is.EqualTo("Nguyen Van A"));
        });
    }

    [Test]
    public async Task InitializeAsync_EmptyQueue_SetsEmptyState()
    {
        _adminGateway.ListPendingLandlordsAsync(1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<PendingLandlordDto>([], 0, 1, 20));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Empty));
            Assert.That(_sut.HasContent, Is.False);
            Assert.That(_sut.LandlordsTabTitle, Is.EqualTo("Landlords"));
        });
    }

    [Test]
    public async Task ApproveLandlordCommand_SendsExpectedVersionAndRemovesItem()
    {
        _adminGateway.ListPendingLandlordsAsync(1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<PendingLandlordDto>(
                [new PendingLandlordDto("ll-1", "Nguyen Van A", "ll@example.com", "0912345678", FixedNowUtc, Version: 3)],
                1, 1, 20));
        _adminGateway.ApproveLandlordAdminAsync("ll-1", 3, Arg.Any<CancellationToken>())
            .Returns(SampleDetail("ll-1", version: 4, isVerified: true, status: LandlordVerificationStatus.Approved));

        await _sut.InitializeAsync();
        await _sut.ApproveLandlordCommand.ExecuteAsync(_sut.PendingLandlords[0]);

        await _adminGateway.Received(1).ApproveLandlordAdminAsync("ll-1", 3, Arg.Any<CancellationToken>());
        Assert.Multiple(() =>
        {
            Assert.That(_sut.PendingLandlords, Is.Empty);
            Assert.That(_sut.PendingLandlordsCount, Is.EqualTo(0));
            Assert.That(_sut.State, Is.EqualTo(ViewState.Empty));
            Assert.That(_sut.HasFeedback, Is.True);
            Assert.That(_sut.IsFeedbackError, Is.False);
        });
    }

    [Test]
    public async Task ApproveLandlordCommand_PreconditionFailed_ShowsErrorAndReloadsQueue()
    {
        _adminGateway.ListPendingLandlordsAsync(1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<PendingLandlordDto>(
                [new PendingLandlordDto("ll-1", "Nguyen Van A", "ll@example.com", "0912345678", FixedNowUtc, Version: 1)],
                1, 1, 20));
        _adminGateway.ApproveLandlordAdminAsync("ll-1", 1, Arg.Any<CancellationToken>())
            .Returns<AdminUserDetailDto>(_ => throw new ApiException("Stale", HttpStatusCode.PreconditionFailed, "ETAG_MISMATCH"));

        await _sut.InitializeAsync();
        await _sut.ApproveLandlordCommand.ExecuteAsync(_sut.PendingLandlords[0]);

        await _adminGateway.Received(2).ListPendingLandlordsAsync(1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>());
        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasFeedback, Is.True);
            Assert.That(_sut.IsFeedbackError, Is.True);
        });
    }

    [Test]
    public async Task ConfirmRejectLandlordCommand_BlankReasonShowsValidationError_ValidReasonCallsGateway()
    {
        _adminGateway.ListPendingLandlordsAsync(1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<PendingLandlordDto>(
                [new PendingLandlordDto("ll-1", "Nguyen Van A", "ll@example.com", "0912345678", FixedNowUtc, Version: 2)],
                1, 1, 20));
        _adminGateway.RejectLandlordAsync("ll-1", Arg.Any<ReasonRequest>(), 2, Arg.Any<CancellationToken>())
            .Returns(SampleDetail("ll-1", version: 3, isVerified: false, status: LandlordVerificationStatus.Rejected));

        await _sut.InitializeAsync();
        _sut.BeginRejectLandlordCommand.Execute(_sut.PendingLandlords[0]);

        // Blank reason -> blocked client-side
        _sut.RejectReason = "   ";
        await _sut.ConfirmRejectLandlordCommand.ExecuteAsync(null);
        Assert.That(_sut.HasRejectReasonError, Is.True);
        await _adminGateway.DidNotReceive().RejectLandlordAsync(Arg.Any<string>(), Arg.Any<ReasonRequest>(), Arg.Any<long>(), Arg.Any<CancellationToken>());

        // Valid reason -> calls gateway with trimmed text
        _sut.RejectReason = "  Unreachable phone  ";
        await _sut.ConfirmRejectLandlordCommand.ExecuteAsync(null);

        await _adminGateway.Received(1).RejectLandlordAsync(
            "ll-1",
            Arg.Is<ReasonRequest>(r => r.Reason == "Unreachable phone"),
            2,
            Arg.Any<CancellationToken>());
        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsRejectPanelVisible, Is.False);
            Assert.That(_sut.PendingLandlords, Is.Empty);
        });
    }

    [Test]
    public async Task CallLandlordCommand_DialsPhoneViaDeviceActions()
    {
        var item = new PendingLandlordItemModel(
            new PendingLandlordDto("ll-1", "Nguyen Van A", "ll@example.com", "0912345678", FixedNowUtc, 1));

        await _sut.CallLandlordCommand.ExecuteAsync(item);

        await _deviceActions.Received(1).DialPhoneAsync("0912345678");
    }

    [Test]
    public async Task UsersTab_SearchFilterAndOpenDetail_CallsGatewayAndNavigatesToAdminUserRoute()
    {
        _adminGateway.ListAdminUsersAsync(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(), 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<AdminUserSummaryDto>(
                [new AdminUserSummaryDto("u-99", "st@ictu.edu.vn", "Tran B", UserRole.Student, "0900111222", true, null, false, false, FixedNowUtc, 1)],
                1, 1, 20));

        await _sut.SelectUsersTabCommand.ExecuteAsync(null);
        _sut.SearchText = "Tran";
        await _sut.FilterRoleCommand.ExecuteAsync("Student");
        await _sut.FilterStatusCommand.ExecuteAsync("Active");

        await _adminGateway.Received(1).ListAdminUsersAsync("Tran", "Student", "Active", 1, 20, Arg.Any<CancellationToken>());

        await _sut.OpenUserDetailCommand.ExecuteAsync(_sut.Users[0]);
        await _navigation.Received(1).GoToAsync($"{AppRoutes.AdminUser}?userId=u-99");
    }

    [Test]
    public async Task CultureSwitch_UpdatesLocalizedTabAndItemLabels()
    {
        _adminGateway.ListPendingLandlordsAsync(1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<PendingLandlordDto>(
                [new PendingLandlordDto("ll-1", "Nguyen Van A", "ll@example.com", "0912345678", FixedNowUtc, 1)],
                2, 1, 20));

        await _sut.InitializeAsync();
        Assert.That(_sut.LandlordsTabTitle, Is.EqualTo("Landlords (2)"));

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        Assert.That(_sut.LandlordsTabTitle, Is.EqualTo("Chủ trọ (2)"));
    }

    [Test]
    public async Task ApproveLandlordCommand_WhenMorePendingExistOnServer_ReloadsNextPageInsteadOfShowingEmpty()
    {
        _adminGateway.ListPendingLandlordsAsync(1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>())
            .Returns(
                new PagedResult<PendingLandlordDto>(
                    [new PendingLandlordDto("ll-1", "Nguyen Van A", "ll1@example.com", "0912345678", FixedNowUtc, Version: 1)],
                    TotalCount: 2, PageNumber: 1, PageSize: 20),
                new PagedResult<PendingLandlordDto>(
                    [new PendingLandlordDto("ll-2", "Tran Van B", "ll2@example.com", "0912345679", FixedNowUtc, Version: 1)],
                    TotalCount: 1, PageNumber: 1, PageSize: 20));
        _adminGateway.ApproveLandlordAdminAsync("ll-1", 1, Arg.Any<CancellationToken>())
            .Returns(SampleDetail("ll-1", version: 2, isVerified: true, status: LandlordVerificationStatus.Approved));

        await _sut.InitializeAsync();
        await _sut.ApproveLandlordCommand.ExecuteAsync(_sut.PendingLandlords[0]);

        await _adminGateway.Received(2).ListPendingLandlordsAsync(1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>());
        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.PendingLandlords, Has.Count.EqualTo(1));
            Assert.That(_sut.PendingLandlords[0].Id, Is.EqualTo("ll-2"));
            Assert.That(_sut.PendingLandlordsCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task SessionRoleChanged_ToNonAdmin_ClearsAllSensitivePiiAndFilters()
    {
        var session = Substitute.For<IAppSession>();
        session.CurrentRole.Returns("Admin");
        var sut = new AdminModerationPageModel(_adminGateway, _navigation, _deviceActions, session);

        _adminGateway.ListPendingLandlordsAsync(1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<PendingLandlordDto>(
                [new PendingLandlordDto("ll-1", "Nguyen Van A", "ll@example.com", "0912345678", FixedNowUtc, Version: 1)],
                TotalCount: 1, PageNumber: 1, PageSize: 20));
        _adminGateway.ListAdminUsersAsync(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(), 1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<AdminUserSummaryDto>(
                [new AdminUserSummaryDto("u-1", "student@ictu.edu.vn", "Student One", UserRole.Student, "0987654321", true, null, false, false, FixedNowUtc, 1)],
                TotalCount: 1, PageNumber: 1, PageSize: 20));

        await sut.InitializeAsync();
        sut.BeginRejectLandlordCommand.Execute(sut.PendingLandlords[0]);
        sut.RejectReason = "Invalid ID";
        await sut.SelectUsersTabCommand.ExecuteAsync(null);
        sut.SearchText = "student";
        await sut.FilterRoleCommand.ExecuteAsync("Student");
        await sut.FilterStatusCommand.ExecuteAsync("Active");

        session.CurrentRole.Returns((string?)null);
        session.RoleChanged += Raise.Event();

        Assert.Multiple(() =>
        {
            Assert.That(sut.PendingLandlords, Is.Empty);
            Assert.That(sut.Users, Is.Empty);
            Assert.That(sut.PendingLandlordsCount, Is.EqualTo(0));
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

        _adminGateway.ListPendingLandlordsAsync(1, AdminModerationPageModel.DefaultPageSize, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<PendingLandlordDto>(
                [new PendingLandlordDto("ll-1", "Nguyen Van A", "ll@example.com", "0912345678", FixedNowUtc, Version: 1)],
                TotalCount: 1, PageNumber: 1, PageSize: 20));

        await sut.InitializeAsync();
        sut.BeginRejectLandlordCommand.Execute(sut.PendingLandlords[0]);
        sut.RejectReason = "Pending documents";

        session.SessionEnded += Raise.Event();

        Assert.Multiple(() =>
        {
            Assert.That(sut.PendingLandlords, Is.Empty);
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

        await _sut.SelectUsersTabCommand.ExecuteAsync(null);
        await _sut.SelectLandlordsTabCommand.ExecuteAsync(null);
        await _sut.SearchUsersCommand.ExecuteAsync(null);
        await _sut.ClearSearchCommand.ExecuteAsync(null);
        await _sut.FilterRoleCommand.ExecuteAsync("Student");
        await _sut.FilterStatusCommand.ExecuteAsync("Locked");
        await _sut.RefreshCommand.ExecuteAsync(null);

        await _adminGateway.DidNotReceive().ListPendingLandlordsAsync(Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        await _adminGateway.DidNotReceive().ListAdminUsersAsync(
            Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(),
            Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        Assert.Multiple(() =>
        {
            Assert.That(_sut.ActiveTab, Is.EqualTo(AdminModerationTab.Landlords));
            Assert.That(_sut.SearchText, Is.EqualTo("keep-me"));
            Assert.That(_sut.SelectedRole, Is.Null);
            Assert.That(_sut.SelectedStatus, Is.Null);
        });
    }

    private static AdminUserDetailDto SampleDetail(
        string id,
        int version,
        bool isVerified,
        LandlordVerificationStatus? status) => new(
        id, "ll@example.com", "Nguyen Van A", UserRole.Landlord, AuthProvider.Local,
        "0912345678", null, isVerified, status, null, false, false, null, null, null, 0, "en",
        FixedNowUtc, FixedNowUtc, version);
}
