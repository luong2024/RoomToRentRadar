using System.Globalization;
using System.Net;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Chat.Core;
using RoomToRentRadar.Services.Device.Core;
using RoomToRentRadar.Services.Moderation.Core;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.PageModels;

/// <summary>
/// T08.5 / US08 — Unit tests for <see cref="ModerationPageModel"/> (SCR-ADM-01, UC-40..42,
/// BR-AUTH-03, BR-LST-04..05, BR-RPT-05, US15).
/// </summary>
[TestFixture]
public class ModerationPageModelTests
{
    private static readonly DateTime FixedNowUtc = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);

    private IAdminGateway _adminGateway = null!;
    private IAppSession _appSession = null!;
    private INavigationService _navigation = null!;
    private IDeviceActions _deviceActions = null!;
    private IModerationRefreshSignal _refreshSignal = null!;
    private RecordingUiDispatcher _uiDispatcher = null!;
    private ModerationPageModel _sut = null!;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));

        _adminGateway = Substitute.For<IAdminGateway>();
        _appSession = Substitute.For<IAppSession>();
        _navigation = Substitute.For<INavigationService>();
        _deviceActions = Substitute.For<IDeviceActions>();
        _refreshSignal = new ModerationRefreshSignal();
        _uiDispatcher = new RecordingUiDispatcher();

        _appSession.CurrentRole.Returns("Admin");
        _deviceActions.DisplayAlertAsync(
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<string>())
            .Returns(true);

        StubDefaultQueues();

        _adminGateway.ApproveLandlordAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => CreateProfile(call.ArgAt<string>(0)));

        _sut = new ModerationPageModel(
            _adminGateway,
            _appSession,
            _navigation,
            _refreshSignal,
            _uiDispatcher,
            () => FixedNowUtc,
            _deviceActions);
    }

    [TearDown]
    public void TearDown()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
    }

    #region Loading & tabs

    [Test]
    public async Task InitializeAsync_AsAdmin_LoadsAllFourQueuesWithCounts()
    {
        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.SelectedTab, Is.EqualTo(ModerationHubTab.Landlords));
            Assert.That(_sut.IsLandlordsTab, Is.True);
            Assert.That(_sut.LandlordQueue.Items, Has.Count.EqualTo(2));
            Assert.That(_sut.ListingQueue.Items, Has.Count.EqualTo(2));
            Assert.That(_sut.ChangeQueue.Items, Has.Count.EqualTo(1));
            Assert.That(_sut.ReportQueue.Items, Has.Count.EqualTo(3));
            Assert.That(_sut.LandlordsBadgeText, Is.EqualTo("2"));
            Assert.That(_sut.ListingsBadgeText, Is.EqualTo("2"));
            Assert.That(_sut.ChangesBadgeText, Is.EqualTo("1"));
            Assert.That(_sut.ReportsBadgeText, Is.EqualTo("3"));
            Assert.That(_sut.ActiveState, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.ActiveHasContent, Is.True);
            Assert.That(_sut.ActiveHelpText, Is.EqualTo(AppResources.GetString("AdminMod_Help_Landlords")));
            Assert.That(_sut.TitleText, Is.EqualTo(AppResources.GetString("AdminMod_Title")));
            Assert.That(_sut.AdminBadgeText, Is.EqualTo(AppResources.GetString("AdminMod_Badge_Admin")));
        });
    }

    [Test]
    public async Task InitializeAsync_OrdersQueuesOldestFirstAndFormatsWaiting()
    {
        await _sut.InitializeAsync();

        var culture = CultureInfo.CurrentCulture;
        Assert.Multiple(() =>
        {
            // Pending landlords and listings are shown oldest first; the Changes queue uses the last edit.
            Assert.That(_sut.LandlordQueue.Items[0].Id, Is.EqualTo("landlord-old"));
            Assert.That(_sut.LandlordQueue.Items[0].Initials, Is.EqualTo("TN"));
            Assert.That(_sut.LandlordQueue.Items[1].Id, Is.EqualTo("landlord-new"));
            Assert.That(_sut.LandlordQueue.Items[1].Initials, Is.EqualTo("NH"));
            Assert.That(
                _sut.LandlordQueue.Items[1].RegisteredText,
                Is.EqualTo(string.Format(culture, AppResources.GetString("AdminMod_Registered_Hours"), 3)));
            Assert.That(_sut.LandlordQueue.Items[1].HasPhone, Is.True);
            Assert.That(_sut.LandlordQueue.Items[0].HasPhone, Is.False);
            Assert.That(_sut.ListingQueue.Items[0].Id, Is.EqualTo("room-1"));
            Assert.That(_sut.ListingQueue.Items[0].IsLongWait, Is.True);
            Assert.That(_sut.ListingQueue.Items[1].IsLongWait, Is.False);
            Assert.That(
                _sut.ListingQueue.Items[0].WaitingText,
                Is.EqualTo(string.Format(culture, AppResources.GetString("AdminMod_Waiting_Hours"), 18)));
            Assert.That(_sut.ListingQueue.Items[0].HasOpenReports, Is.True);
            Assert.That(
                _sut.ListingQueue.Items[0].OpenReportsBadgeText,
                Is.EqualTo(string.Format(culture, AppResources.GetString("AdminMod_OpenReports_Many"), 2)));
            Assert.That(_sut.ChangeQueue.Items[0].IsReReviewQueue, Is.True);
            Assert.That(_sut.ChangeQueue.Items[0].StatusBadgeText, Is.EqualTo(AppResources.GetString("AdminReport_ListingStatus_Available")));
            Assert.That(_sut.ReportQueue.Items[0].ReporterDisplayText, Is.EqualTo("by Đỗ Mai Anh"));
        });
    }

    [Test]
    public async Task InitializeAsync_WhenRoleIsNotAdmin_ClearsDataAndSkipsRequests()
    {
        _appSession.CurrentRole.Returns("Student");

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.LandlordQueue.Items, Is.Empty);
            Assert.That(_sut.ListingQueue.Items, Is.Empty);
            Assert.That(_sut.ChangeQueue.Items, Is.Empty);
            Assert.That(_sut.ReportQueue.Items, Is.Empty);
            Assert.That(_sut.LandlordsBadgeText, Is.Empty);
            Assert.That(_sut.ActiveState, Is.EqualTo(ViewState.Empty));
        });

        await _adminGateway.DidNotReceive().ListPendingLandlordsAsync(
            Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        await _adminGateway.DidNotReceive().ListReportsAsync(
            Arg.Any<ReportStatus?>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task InitializeAsync_WhenOneQueueFails_KeepsOtherQueuesAndShowsErrorOnlyOnThatTab()
    {
        _adminGateway.ListModerationRoomsAsync(
                ModerationQueue.Pending, 1, 20, Arg.Any<CancellationToken>())
            .Returns<PagedResult<ModerationRoomSummaryDto>>(_ =>
                throw new ApiException("boom", HttpStatusCode.InternalServerError));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.ListingQueue.HasError, Is.True);
            Assert.That(_sut.ListingQueue.Items, Is.Empty);
            Assert.That(_sut.ListingQueue.ErrorMessage, Is.Not.Empty);
            Assert.That(_sut.LandlordQueue.Items, Has.Count.EqualTo(2));
            Assert.That(_sut.ChangeQueue.Items, Has.Count.EqualTo(1));
            Assert.That(_sut.ReportQueue.Items, Has.Count.EqualTo(3));
            Assert.That(_sut.ActiveState, Is.EqualTo(ViewState.Content));
        });

        _sut.SelectListingsTabCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsListingsTab, Is.True);
            Assert.That(_sut.ActiveState, Is.EqualTo(ViewState.Error));
            Assert.That(_sut.ActiveErrorMessage, Is.Not.Empty);
        });
    }

    [Test]
    public async Task InitializeAsync_WhenLandlordsQueueHasNetworkError_ShowsOfflineStateForThatTab()
    {
        _adminGateway.ListPendingLandlordsAsync(1, 20, Arg.Any<CancellationToken>())
            .Returns<PagedResult<PendingLandlordDto>>(_ =>
                throw new ApiException("offline", 0, ApiErrorCodes.NetworkError));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            // A network failure keeps HasError true for the later retry reset but must render Offline, not Error.
            Assert.That(_sut.LandlordQueue.IsOffline, Is.True);
            Assert.That(_sut.LandlordQueue.HasError, Is.True);
            Assert.That(_sut.ActiveState, Is.EqualTo(ViewState.Offline));
            Assert.That(_sut.ActiveIsOffline, Is.True);
            // Offline reuses the empty-state card, so it must explain the connection gap instead of "queue empty".
            Assert.That(_sut.ActiveEmptyTitle, Is.EqualTo(AppResources.GetString("AdminMod_Offline_Title")));
            Assert.That(_sut.ActiveEmptyMessage, Is.EqualTo(AppResources.GetString("AdminMod_Offline_Message")));
        });

        Assert.Multiple(() =>
        {
            Assert.That(_sut.ListingQueue.Items, Has.Count.EqualTo(2));
            Assert.That(_sut.ChangeQueue.Items, Has.Count.EqualTo(1));
            Assert.That(_sut.ReportQueue.Items, Has.Count.EqualTo(3));
        });

        _sut.SelectListingsTabCommand.Execute(null);
        Assert.That(_sut.ActiveState, Is.EqualTo(ViewState.Content));

        _sut.SelectChangesTabCommand.Execute(null);
        Assert.That(_sut.ActiveState, Is.EqualTo(ViewState.Content));

        _sut.SelectReportsTabCommand.Execute(null);
        Assert.That(_sut.ActiveState, Is.EqualTo(ViewState.Content));
    }

    [Test]
    public async Task InitializeAsync_WhenAlreadyLoadedAndNotDirty_DoesNotReload()
    {
        await _sut.InitializeAsync();
        await _sut.InitializeAsync();

        await _adminGateway.Received(1).ListPendingLandlordsAsync(1, 20, Arg.Any<CancellationToken>());

        _refreshSignal.MarkDirty();
        await _sut.InitializeAsync();

        await _adminGateway.Received(2).ListPendingLandlordsAsync(1, 20, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task InitializeAsync_WhenFirstLoadWasOffline_RetriesOnNextCallAndRecovers()
    {
        _adminGateway.ListPendingLandlordsAsync(1, 20, Arg.Any<CancellationToken>())
            .Returns<PagedResult<PendingLandlordDto>>(_ =>
                throw new ApiException("offline", 0, ApiErrorCodes.NetworkError));

        await _sut.InitializeAsync();
        Assert.That(_sut.ActiveState, Is.EqualTo(ViewState.Offline));

        // A failed pass is not "initialized": the next appearance retries even without a dirty flag.
        _adminGateway.ListPendingLandlordsAsync(1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<PendingLandlordDto>(CreateLandlords(), 2, 1, 20));

        await _sut.InitializeAsync();

        await _adminGateway.Received(2).ListPendingLandlordsAsync(1, 20, Arg.Any<CancellationToken>());
        Assert.Multiple(() =>
        {
            Assert.That(_sut.LandlordQueue.IsOffline, Is.False);
            Assert.That(_sut.LandlordQueue.HasError, Is.False);
            Assert.That(_sut.ActiveState, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.ActiveHasContent, Is.True);
            Assert.That(_sut.LandlordQueue.Items, Has.Count.EqualTo(2));
        });
    }

    [Test]
    public async Task SelectTab_ChangesOnlyTheSelectedTabWithoutReloading()
    {
        await _sut.InitializeAsync();

        _sut.SelectReportsTabCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsReportsTab, Is.True);
            Assert.That(_sut.IsLandlordsTab, Is.False);
            Assert.That(_sut.ActiveState, Is.EqualTo(ViewState.Content));
        });

        await _adminGateway.Received(1).ListReportsAsync(
            ReportStatus.Open, 1, 20, Arg.Any<CancellationToken>());
        await _adminGateway.Received(1).ListPendingLandlordsAsync(1, 20, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task RefreshCommand_ReloadsOnlyTheSelectedTab()
    {
        await _sut.InitializeAsync();
        _sut.SelectChangesTabCommand.Execute(null);

        await _sut.RefreshCommand.ExecuteAsync(null);

        await _adminGateway.Received(2).ListModerationRoomsAsync(
            ModerationQueue.Rereview, 1, 20, Arg.Any<CancellationToken>());
        await _adminGateway.Received(1).ListModerationRoomsAsync(
            ModerationQueue.Pending, 1, 20, Arg.Any<CancellationToken>());
        await _adminGateway.Received(1).ListPendingLandlordsAsync(1, 20, Arg.Any<CancellationToken>());
        await _adminGateway.Received(1).ListReportsAsync(
            ReportStatus.Open, 1, 20, Arg.Any<CancellationToken>());
    }

    [Test]
    public void RetryCommand_IsTheRefreshCommand()
    {
        Assert.That(_sut.RetryCommand, Is.SameAs(_sut.RefreshCommand));
    }

    #endregion

    #region Landlord approval

    [Test]
    public async Task ApproveLandlord_WithConfirmation_ApprovesRemovesItemAndReloadsCount()
    {
        await _sut.InitializeAsync();
        var item = _sut.LandlordQueue.Items.Single(landlord => landlord.Id == "landlord-new");

        // After approval the queue only contains the other landlord.
        _adminGateway.ListPendingLandlordsAsync(1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<PendingLandlordDto>([CreateLandlords()[1]], 1, 1, 20));

        await _sut.ApproveLandlordCommand.ExecuteAsync(item);

        await _adminGateway.Received(1).ApproveLandlordAsync("landlord-new", Arg.Any<CancellationToken>());
        await _deviceActions.Received(1).DisplayToastAsync(AppResources.GetString("AdminMod_Approve_Toast"));
        Assert.Multiple(() =>
        {
            Assert.That(_sut.LandlordQueue.Items.Select(landlord => landlord.Id), Has.No.Member("landlord-new"));
            Assert.That(_sut.LandlordQueue.Items, Has.Count.EqualTo(1));
            Assert.That(_sut.LandlordsBadgeText, Is.EqualTo("1"));
            Assert.That(item.IsApproving, Is.False);
            Assert.That(_sut.LandlordQueue.HasError, Is.False);
        });
    }

    [Test]
    public async Task ApproveLandlord_WhenConfirmationCancelled_DoesNotCallGateway()
    {
        await _sut.InitializeAsync();
        var item = _sut.LandlordQueue.Items[0];
        _deviceActions.DisplayAlertAsync(
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<string>())
            .Returns(false);

        await _sut.ApproveLandlordCommand.ExecuteAsync(item);

        await _adminGateway.DidNotReceive().ApproveLandlordAsync(
            Arg.Any<string>(), Arg.Any<CancellationToken>());
        Assert.That(_sut.LandlordQueue.Items, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task ApproveLandlord_WhenAnotherApprovalIsInFlight_IgnoresTheSecondTap()
    {
        await _sut.InitializeAsync();
        var item = _sut.LandlordQueue.Items[1];
        var approval = new TaskCompletionSource<UserProfileDto>();
        _adminGateway.ApproveLandlordAsync("landlord-new", Arg.Any<CancellationToken>())
            .Returns(approval.Task);

        var first = _sut.ApproveLandlordCommand.ExecuteAsync(item);
        var second = _sut.ApproveLandlordCommand.ExecuteAsync(item);

        approval.SetResult(CreateProfile("landlord-new"));
        await first;
        await second;

        await _adminGateway.Received(1).ApproveLandlordAsync(
            "landlord-new", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ApproveLandlord_WhenServerFails_KeepsItemAndSetsTabMessageWithoutErrorState()
    {
        await _sut.InitializeAsync();
        var item = _sut.LandlordQueue.Items[1];
        _adminGateway.ApproveLandlordAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<UserProfileDto>(_ => throw new ApiException("boom", HttpStatusCode.InternalServerError));

        await _sut.ApproveLandlordCommand.ExecuteAsync(item);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.LandlordQueue.Items, Has.Count.EqualTo(2));
            Assert.That(_sut.LandlordQueue.TotalCount, Is.EqualTo(2));
            Assert.That(_sut.LandlordQueue.HasError, Is.False);
            Assert.That(_sut.LandlordQueue.ErrorMessage, Is.Not.Empty);
            Assert.That(_sut.ActiveState, Is.EqualTo(ViewState.Content));
            Assert.That(item.IsApproving, Is.False);
        });
    }

    [Test]
    public async Task ApproveLandlord_WhenLandlordIsGone_RemovesItemAndReloads()
    {
        await _sut.InitializeAsync();
        var item = _sut.LandlordQueue.Items.Single(landlord => landlord.Id == "landlord-new");
        _adminGateway.ApproveLandlordAsync("landlord-new", Arg.Any<CancellationToken>())
            .Returns<UserProfileDto>(_ => throw new ApiException("gone", HttpStatusCode.NotFound));
        _adminGateway.ListPendingLandlordsAsync(1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<PendingLandlordDto>([CreateLandlords()[1]], 1, 1, 20));

        await _sut.ApproveLandlordCommand.ExecuteAsync(item);

        await _deviceActions.Received(1).DisplayToastAsync(AppResources.GetString("AdminMod_Approve_NotFound"));
        await _adminGateway.Received(2).ListPendingLandlordsAsync(1, 20, Arg.Any<CancellationToken>());
        Assert.Multiple(() =>
        {
            Assert.That(_sut.LandlordQueue.Items.Select(landlord => landlord.Id), Has.No.Member("landlord-new"));
            Assert.That(_sut.LandlordsBadgeText, Is.EqualTo("1"));
        });
    }

    #endregion

    #region Load more

    [Test]
    public async Task LoadMore_AppendsOnlyItemsThatAreNotAlreadyShown()
    {
        _adminGateway.ListModerationRoomsAsync(
                ModerationQueue.Pending, 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ModerationRoomSummaryDto>(CreateListings(), 22, 1, 20));
        _adminGateway.ListModerationRoomsAsync(
                ModerationQueue.Pending, 2, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ModerationRoomSummaryDto>(
                [CreateListings()[0], CreateListings()[1] with { Id = "room-9", Title = "Room in Tân Thịnh" }],
                22,
                2,
                20));

        await _sut.InitializeAsync();
        _sut.SelectListingsTabCommand.Execute(null);

        await _sut.LoadMoreCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.ListingQueue.Items, Has.Count.EqualTo(3));
            Assert.That(
                _sut.ListingQueue.Items.Select(item => item.Id).Distinct().Count(),
                Is.EqualTo(3));
            Assert.That(_sut.ListingQueue.Items.Select(item => item.Id), Has.Member("room-9"));
            Assert.That(_sut.ListingQueue.CurrentPage, Is.EqualTo(2));
            Assert.That(_sut.ListingQueue.IsLoadingMore, Is.False);
            Assert.That(_sut.ListingQueue.IsLoadMoreFailed, Is.False);
        });
    }

    [Test]
    public async Task LoadMore_WhenThereIsNoNextPage_DoesNothing()
    {
        await _sut.InitializeAsync();
        _sut.SelectListingsTabCommand.Execute(null);

        await _sut.LoadMoreCommand.ExecuteAsync(null);

        await _adminGateway.DidNotReceive().ListModerationRoomsAsync(
            ModerationQueue.Pending, 2, Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    #endregion

    #region Reports backend availability

    [Test]
    public async Task InitializeAsync_WhenReportsReturn404_DegradesGracefullyWithoutBreakingOtherTabs()
    {
        _adminGateway.ListReportsAsync(
                ReportStatus.Open, 1, 20, Arg.Any<CancellationToken>())
            .Returns<PagedResult<ReportDto>>(_ => throw new ApiException("not found", HttpStatusCode.NotFound));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsReportsBackendUnavailable, Is.True);
            Assert.That(_sut.ReportQueue.Items, Is.Empty);
            Assert.That(_sut.ReportQueue.HasError, Is.False);
            Assert.That(_sut.ReportQueue.TotalCount, Is.Null);
            Assert.That(
                _sut.ReportsBadgeText,
                Is.EqualTo(AppResources.GetString("AdminMod_ReportsBadge_Unavailable")));
            Assert.That(_sut.LandlordQueue.Items, Has.Count.EqualTo(2));
            Assert.That(_sut.ListingQueue.Items, Has.Count.EqualTo(2));
            Assert.That(_sut.ChangeQueue.Items, Has.Count.EqualTo(1));
        });

        // The deliberate degradation is not a retryable failure, so the next appearance does not reload.
        await _sut.InitializeAsync();
        await _adminGateway.Received(1).ListReportsAsync(
            ReportStatus.Open, 1, 20, Arg.Any<CancellationToken>());

        _sut.SelectReportsTabCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.ActiveState, Is.EqualTo(ViewState.Empty));
            Assert.That(_sut.ActiveEmptyTitle, Is.EqualTo(AppResources.GetString("AdminMod_ReportsWait_Title")));
            Assert.That(_sut.ActiveEmptyMessage, Is.EqualTo(AppResources.GetString("AdminMod_ReportsWait_Message")));
            Assert.That(_sut.ActiveHelpText, Is.EqualTo(AppResources.GetString("AdminMod_ReportsWait_Message")));
        });
    }

    [Test]
    public async Task InitializeAsync_WhenReportsAreAvailable_PinsHighPriorityFirstAndBuildsBanner()
    {
        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsReportsBackendUnavailable, Is.False);
            Assert.That(_sut.ReportQueue.Items[0].Id, Is.EqualTo("rpt-high-2"));
            Assert.That(_sut.ReportQueue.Items[0].IsHighPriority, Is.True);
            Assert.That(_sut.ReportQueue.Items[1].IsHighPriority, Is.True);
            Assert.That(_sut.ReportQueue.Items[2].IsHighPriority, Is.False);
            Assert.That(_sut.HasHighPriorityReports, Is.True);
            Assert.That(
                _sut.HighPriorityBannerText,
                Is.EqualTo(string.Format(
                    CultureInfo.CurrentCulture,
                    AppResources.GetString("AdminMod_HighPriority_MessageFormat"),
                    2,
                    "Cheap room near ICTU")));
            Assert.That(_sut.ReportQueue.Items[0].ReasonLabel, Is.EqualTo(AppResources.GetString("ReportReason_Scam")));
            Assert.That(
                _sut.ReportQueue.Items[0].RelativeTimeText,
                Is.EqualTo(string.Format(
                    CultureInfo.CurrentCulture,
                    AppResources.GetString("AdminReport_Time_HoursAgo"),
                    1)));
        });
    }

    #endregion

    #region Session & localisation

    [Test]
    public async Task RoleChange_ToStudent_ClearsAllAdminData()
    {
        await _sut.InitializeAsync();

        _appSession.CurrentRole.Returns("Student");
        _appSession.RoleChanged += Raise.Event();

        // The clear is marshaled to the UI thread, so it only runs once the dispatcher drains.
        _uiDispatcher.Drain();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.LandlordQueue.Items, Is.Empty);
            Assert.That(_sut.ListingQueue.Items, Is.Empty);
            Assert.That(_sut.ChangeQueue.Items, Is.Empty);
            Assert.That(_sut.ReportQueue.Items, Is.Empty);
            Assert.That(_sut.LandlordQueue.TotalCount, Is.Null);
            Assert.That(_sut.ListingQueue.TotalCount, Is.Null);
            Assert.That(_sut.ReportQueue.TotalCount, Is.Null);
            Assert.That(_sut.LandlordsBadgeText, Is.Empty);
            Assert.That(_sut.ListingsBadgeText, Is.Empty);
            Assert.That(_sut.ChangesBadgeText, Is.Empty);
            Assert.That(_sut.ReportsBadgeText, Is.Empty);
            Assert.That(_sut.IsReportsBackendUnavailable, Is.False);
            Assert.That(_sut.SelectedTab, Is.EqualTo(ModerationHubTab.Landlords));
            Assert.That(_sut.ActiveState, Is.EqualTo(ViewState.Empty));
        });
    }

    [Test]
    public async Task RoleChange_ToStudent_QueuesClearOnUiDispatcherUntilDrained()
    {
        await _sut.InitializeAsync();

        _appSession.CurrentRole.Returns("Student");
        _appSession.RoleChanged += Raise.Event();

        // IAppSession may raise from the thread pool: the page model must not clear bound collections there.
        Assert.Multiple(() =>
        {
            Assert.That(_uiDispatcher.PendingCount, Is.EqualTo(1));
            Assert.That(_sut.LandlordQueue.Items, Has.Count.EqualTo(2));
            Assert.That(_sut.ListingQueue.Items, Has.Count.EqualTo(2));
            Assert.That(_sut.ChangeQueue.Items, Has.Count.EqualTo(1));
            Assert.That(_sut.ReportQueue.Items, Has.Count.EqualTo(3));
        });

        _uiDispatcher.Drain();

        Assert.Multiple(() =>
        {
            Assert.That(_uiDispatcher.PendingCount, Is.Zero);
            Assert.That(_sut.LandlordQueue.Items, Is.Empty);
            Assert.That(_sut.ListingQueue.Items, Is.Empty);
            Assert.That(_sut.ChangeQueue.Items, Is.Empty);
            Assert.That(_sut.ReportQueue.Items, Is.Empty);
            Assert.That(_sut.LandlordQueue.TotalCount, Is.Null);
            Assert.That(_sut.ListingQueue.TotalCount, Is.Null);
            Assert.That(_sut.ChangeQueue.TotalCount, Is.Null);
            Assert.That(_sut.ReportQueue.TotalCount, Is.Null);
        });
    }

    [Test]
    public async Task SessionEnded_ClearsAllAdminData()
    {
        await _sut.InitializeAsync();

        _appSession.CurrentRole.Returns((string?)null);
        _appSession.SessionEnded += Raise.Event();

        _uiDispatcher.Drain();

        Assert.That(_sut.LandlordQueue.Items, Is.Empty);
        Assert.That(_sut.ReportQueue.Items, Is.Empty);
    }

    [Test]
    public async Task LanguageSwitch_UpdatesTextsWithoutReloadingQueues()
    {
        await _sut.InitializeAsync();
        var englishTitle = _sut.TabTitleLandlords;
        var englishRegistered = _sut.LandlordQueue.Items[1].RegisteredText;

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(_sut.TabTitleLandlords, Is.EqualTo(AppResources.GetString("AdminMod_Tab_Landlords")));
            Assert.That(_sut.TabTitleLandlords, Is.Not.EqualTo(englishTitle));
            Assert.That(_sut.TitleText, Is.EqualTo(AppResources.GetString("AdminMod_Title")));
            Assert.That(_sut.LandlordQueue.Items[1].RegisteredText, Is.Not.EqualTo(englishRegistered));
            Assert.That(
                _sut.LandlordQueue.Items[1].RegisteredText,
                Is.EqualTo(string.Format(
                    CultureInfo.CurrentCulture,
                    AppResources.GetString("AdminMod_Registered_Hours"),
                    3)));
            Assert.That(
                _sut.ActiveHelpText,
                Is.EqualTo(AppResources.GetString("AdminMod_Help_Landlords")));
        });

        await _adminGateway.Received(1).ListPendingLandlordsAsync(1, 20, Arg.Any<CancellationToken>());
        await _adminGateway.Received(1).ListModerationRoomsAsync(
            ModerationQueue.Pending, 1, 20, Arg.Any<CancellationToken>());
        await _adminGateway.Received(1).ListModerationRoomsAsync(
            ModerationQueue.Rereview, 1, 20, Arg.Any<CancellationToken>());
        await _adminGateway.Received(1).ListReportsAsync(
            ReportStatus.Open, 1, 20, Arg.Any<CancellationToken>());
    }

    #endregion

    #region Item commands

    [Test]
    public async Task CallLandlord_WithPhone_DialsTheNumber()
    {
        await _sut.InitializeAsync();
        var item = _sut.LandlordQueue.Items.Single(landlord => landlord.Id == "landlord-new");

        await _sut.CallLandlordCommand.ExecuteAsync(item);

        await _deviceActions.Received(1).DialPhoneAsync("0912 345 678");
    }

    [Test]
    public async Task CallLandlord_WithoutPhone_DoesNothing()
    {
        await _sut.InitializeAsync();
        var item = _sut.LandlordQueue.Items.Single(landlord => landlord.Id == "landlord-old");

        await _sut.CallLandlordCommand.ExecuteAsync(item);

        await _deviceActions.DidNotReceive().DialPhoneAsync(Arg.Any<string>());
    }

    [Test]
    public async Task CallLandlord_WithoutDeviceActions_DoesNotThrow()
    {
        var sut = new ModerationPageModel(
            _adminGateway,
            _appSession,
            _navigation,
            _refreshSignal,
            _uiDispatcher,
            () => FixedNowUtc);
        await sut.InitializeAsync();
        var item = sut.LandlordQueue.Items.Single(landlord => landlord.HasPhone);

        Assert.DoesNotThrowAsync(async () => await sut.CallLandlordCommand.ExecuteAsync(item));
    }

    [Test]
    public async Task OpenListingReview_NavigatesWithRoomId()
    {
        await _sut.InitializeAsync();
        var item = _sut.ListingQueue.Items[0];

        await _sut.OpenListingReviewCommand.ExecuteAsync(item);

        await _navigation.Received(1).GoToAsync(
            AppRoutes.AdminReview,
            Arg.Is<IDictionary<string, object>>(query => (string)query["roomId"] == "room-1"));
    }

    [Test]
    public async Task OpenReport_NavigatesWithRoomIdAndReportId()
    {
        await _sut.InitializeAsync();
        var item = _sut.ReportQueue.Items[0];

        await _sut.OpenReportCommand.ExecuteAsync(item);

        await _navigation.Received(1).GoToAsync(
            AppRoutes.AdminReport,
            Arg.Is<IDictionary<string, object>>(query =>
                (string)query["roomId"] == "room-A" && (string)query["reportId"] == "rpt-high-2"));
    }

    #endregion

    private void StubDefaultQueues()
    {
        _adminGateway.ListPendingLandlordsAsync(1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<PendingLandlordDto>(CreateLandlords(), 2, 1, 20));

        _adminGateway.ListModerationRoomsAsync(
                ModerationQueue.Pending, 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ModerationRoomSummaryDto>(CreateListings(), 2, 1, 20));

        _adminGateway.ListModerationRoomsAsync(
                ModerationQueue.Rereview, 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ModerationRoomSummaryDto>(CreateChanges(), 1, 1, 20));

        _adminGateway.ListReportsAsync(
                ReportStatus.Open, 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ReportDto>(CreateReports(), 3, 1, 20));
    }

    private static PendingLandlordDto[] CreateLandlords() =>
    [
        new(
            "landlord-new",
            "Nguyễn Thị Hoa",
            "hoa.rooms@gmail.com",
            "0912 345 678",
            FixedNowUtc.AddHours(-3)),
        new(
            "landlord-old",
            "Trần Văn Nam",
            "nam.tv@gmail.com",
            string.Empty,
            FixedNowUtc.AddDays(-10))
    ];

    private static ModerationRoomSummaryDto[] CreateListings() =>
    [
        new(
            "room-1",
            "Corner room, Z115 alley",
            ListingStatus.PendingReview,
            false,
            "https://cdn.example/room-1.jpg",
            "landlord-new",
            "Nguyễn Thị Hoa",
            2,
            FixedNowUtc.AddHours(-18),
            FixedNowUtc.AddHours(-18)),
        new(
            "room-2",
            "Mini apartment near TNUT",
            ListingStatus.PendingReview,
            false,
            null,
            "landlord-old",
            "Trần Văn Nam",
            0,
            FixedNowUtc.AddHours(-6),
            FixedNowUtc.AddHours(-6))
    ];

    private static ModerationRoomSummaryDto[] CreateChanges() =>
    [
        new(
            "room-3",
            "Room with balcony, Tân Thịnh",
            ListingStatus.Available,
            true,
            "https://cdn.example/room-3.jpg",
            "landlord-new",
            "Nguyễn Thị Hoa",
            0,
            FixedNowUtc.AddDays(-5),
            FixedNowUtc.AddHours(-30))
    ];

    private static ReportDto[] CreateReports() =>
    [
        new(
            "rpt-low",
            "room-B",
            "Room far away",
            ListingStatus.Available,
            "u-2",
            "Phạm Quốc Huy",
            ReportReason.IncorrectInformation,
            null,
            ReportStatus.Open,
            false,
            FixedNowUtc.AddMinutes(-30),
            null,
            null),
        new(
            "rpt-high-1",
            "room-A",
            "Cheap room near ICTU",
            ListingStatus.Available,
            "u-1",
            "Lê Minh",
            ReportReason.Scam,
            "Landlord asked for a deposit before a viewing.",
            ReportStatus.Open,
            true,
            FixedNowUtc.AddHours(-2),
            null,
            null),
        new(
            "rpt-high-2",
            "room-A",
            "Cheap room near ICTU",
            ListingStatus.Available,
            "u-3",
            "Đỗ Mai Anh",
            ReportReason.Scam,
            null,
            ReportStatus.Open,
            true,
            FixedNowUtc.AddHours(-1),
            null,
            null)
    ];

    private static UserProfileDto CreateProfile(string id) => new(
        id,
        "hoa.rooms@gmail.com",
        "Nguyễn Thị Hoa",
        "Landlord",
        "Local",
        "0912 345 678",
        null,
        true,
        FixedNowUtc.AddDays(-3));

    /// <summary>Captures posted actions so tests control when the "UI thread" runs them.</summary>
    private sealed class RecordingUiDispatcher : IUiDispatcher
    {
        private readonly List<Action> _pending = [];

        public int PendingCount => _pending.Count;

        public void Post(Action action) => _pending.Add(action);

        public void Drain()
        {
            var actions = _pending.ToArray();
            _pending.Clear();
            foreach (var action in actions)
            {
                action();
            }
        }
    }
}
