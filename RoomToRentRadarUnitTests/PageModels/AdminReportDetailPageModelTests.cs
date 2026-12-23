using System.Globalization;
using System.Net;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Device.Core;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.PageModels;

/// <summary>
/// US20 / T20.2 (extending US12 / T12.3) — Unit tests for <see cref="AdminReportDetailPageModel"/>
/// (SCR-ADM-03, UC-42, BR-RPT-04..09, BR-LST-04, BR-CHT-02, US15).
/// </summary>
[TestFixture]
public class AdminReportDetailPageModelTests
{
    private static readonly DateTime FixedNowUtc = new(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);

    private IAdminGateway _adminGateway = null!;
    private ISessionStore _sessionStore = null!;
    private INavigationService _navigation = null!;
    private IDeviceActions _deviceActions = null!;
    private AdminReportDetailPageModel _sut = null!;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));

        _adminGateway = Substitute.For<IAdminGateway>();
        _sessionStore = Substitute.For<ISessionStore>();
        _navigation = Substitute.For<INavigationService>();
        _deviceActions = Substitute.For<IDeviceActions>();

        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(true);

        _adminGateway.GetReportDetailAsync("rpt-listing-1", Arg.Any<CancellationToken>())
            .Returns(CreateListingReportDetail());

        _adminGateway.GetReportDetailAsync("rpt-user-1", Arg.Any<CancellationToken>())
            .Returns(CreateUserReportDetailWithChat());

        _adminGateway.ResolveReportAsync(
                Arg.Any<string>(),
                Arg.Any<ResolveReportRequest>(),
                Arg.Any<long>(),
                Arg.Any<CancellationToken>())
            .Returns(call => new ReportDto(
                Id: call.ArgAt<string>(0),
                RoomId: "room-1",
                RoomTitle: "Cheap room near ICTU",
                RoomStatus: ListingStatus.Suspended,
                ReporterId: "stu-1",
                ReporterName: "Lê Minh",
                Reason: ReportReason.Scam,
                Note: "Landlord asked for deposit before visiting.",
                Status: call.ArgAt<ResolveReportRequest>(1).Resolution == ReportResolution.Dismissed
                    ? ReportStatus.Dismissed
                    : ReportStatus.ActionTaken,
                IsHighPriority: false,
                CreatedAtUtc: FixedNowUtc.AddHours(-2),
                ResolvedAtUtc: FixedNowUtc,
                ResolutionNote: call.ArgAt<ResolveReportRequest>(1).Note,
                TargetType: ReportTargetType.Listing,
                EnforcementAction: call.ArgAt<ResolveReportRequest>(1).Action,
                Version: (int)call.ArgAt<long>(2) + 1));

        _sut = new AdminReportDetailPageModel(_adminGateway, _sessionStore, _navigation, () => FixedNowUtc, _deviceActions)
        {
            ReportId = "rpt-listing-1"
        };
    }

    [TearDown]
    public void TearDown()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
    }

    #region Initialization & Contextual Inspection (AC2)

    [Test]
    public async Task InitializeAsync_ListingReport_PopulatesContextMetricsLandlordAndListingActions()
    {
        await _sut.InitializeAsync();

        await _adminGateway.Received(1).GetReportDetailAsync("rpt-listing-1", Arg.Any<CancellationToken>());
        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.HasContent, Is.True);
            Assert.That(_sut.IsListingTarget, Is.True);
            Assert.That(_sut.IsUserTarget, Is.False);
            Assert.That(_sut.IsOpen, Is.True);
            Assert.That(_sut.IsResolved, Is.False);
            Assert.That(_sut.ShowStickyResolveBar, Is.True);
            Assert.That(_sut.IsHighPriority, Is.True);
            Assert.That(_sut.HeaderTitle, Is.EqualTo("Report · high priority"));
            Assert.That(_sut.OpenReportsCount, Is.EqualTo(3));
            Assert.That(_sut.OpenReportsText, Is.EqualTo("3 open reports"));
            Assert.That(_sut.ViolationHistoryCount, Is.EqualTo(2));
            Assert.That(_sut.HasPriorViolations, Is.True);
            Assert.That(_sut.ViolationHistoryText, Is.EqualTo("2 prior violations"));
            Assert.That(_sut.ListingTitle, Is.EqualTo("Cheap room near ICTU"));
            Assert.That(_sut.ListingMetaLine, Is.EqualTo("900k/mo · Live"));
            Assert.That(_sut.ListingAddress, Is.EqualTo("123 Z115, Quyết Thắng"));
            Assert.That(_sut.ListingThumbnailUrl, Is.EqualTo("https://cdn.example/thumb.jpg"));
            Assert.That(_sut.LandlordName, Is.EqualTo("Trần Văn Nam"));
            Assert.That(_sut.LandlordInitials, Is.EqualTo("TN"));
            Assert.That(_sut.HasLandlordPhone, Is.True);
            Assert.That(_sut.ReporterName, Is.EqualTo("Lê Minh"));
            Assert.That(_sut.ReporterEmail, Is.EqualTo("minh@ictu.edu.vn"));
            Assert.That(_sut.ReasonLabel, Is.EqualTo("Scam or fraud"));
            Assert.That(_sut.HasChatSnippet, Is.False);
            Assert.That(_sut.EnforcementOptions.Select(o => o.Action).ToArray(), Is.EqualTo(new[]
            {
                ReportEnforcementAction.WarnUser,
                ReportEnforcementAction.SuspendListing
            }));
            Assert.That(_sut.CanSubmit, Is.False);
        });
    }

    [Test]
    public async Task InitializeAsync_UserReportWithChatSnippet_PopulatesUserContextChatMessagesAndUserActions()
    {
        await _sut.InitializeAsync("rpt-user-1");

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.IsUserTarget, Is.True);
            Assert.That(_sut.IsListingTarget, Is.False);
            Assert.That(_sut.TargetUserName, Is.EqualTo("Nguyễn Văn X"));
            Assert.That(_sut.TargetUserInitials, Is.EqualTo("NX"));
            Assert.That(_sut.TargetUserEmail, Is.EqualTo("userx@example.com"));
            Assert.That(_sut.TargetUserRoleLabel, Is.EqualTo("Landlord"));
            Assert.That(_sut.HasTargetUserPhone, Is.True);
            Assert.That(_sut.ViolationHistoryCount, Is.EqualTo(0));
            Assert.That(_sut.HasPriorViolations, Is.False);
            Assert.That(_sut.ViolationHistoryText, Is.EqualTo("0 prior violations"));
            Assert.That(_sut.ReasonLabel, Is.EqualTo("Harassment or abusive behaviour"));
            Assert.That(_sut.HasChatSnippet, Is.True);
            Assert.That(_sut.HasChatRoomLink, Is.True);
            Assert.That(_sut.ChatRoomContextText, Is.EqualTo("Listing: Boarding room near Z115"));
            Assert.That(_sut.ChatMessages, Has.Count.EqualTo(2));
            Assert.That(_sut.ChatMessages[0].IsFromReportedUser, Is.False);
            Assert.That(_sut.ChatMessages[0].SenderTagText, Is.EqualTo("Reporter"));
            Assert.That(_sut.ChatMessages[1].IsFromReportedUser, Is.True);
            Assert.That(_sut.ChatMessages[1].SenderTagText, Is.EqualTo("Reported user"));
            Assert.That(_sut.EnforcementOptions.Select(o => o.Action).ToArray(), Is.EqualTo(new[]
            {
                ReportEnforcementAction.WarnUser,
                ReportEnforcementAction.LockUser
            }));
        });
    }

    [Test]
    public async Task InitializeAsync_ResolvedReport_ShowsReadOnlyResolutionSummaryAndHidesForm()
    {
        var resolved = CreateUserReportDetailWithChat() with
        {
            Status = ReportStatus.ActionTaken,
            EnforcementAction = ReportEnforcementAction.LockUser,
            ResolvedByUserId = "admin-1",
            ResolvedByUserName = "Admin Thiện",
            ResolutionNote = "Confirmed abusive threats in chat.",
            ResolvedAtUtc = FixedNowUtc.AddMinutes(-30),
            Version = 4
        };
        _adminGateway.GetReportDetailAsync("rpt-resolved", Arg.Any<CancellationToken>()).Returns(resolved);

        await _sut.InitializeAsync("rpt-resolved");

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.IsOpen, Is.False);
            Assert.That(_sut.IsResolved, Is.True);
            Assert.That(_sut.ShowStickyResolveBar, Is.False);
            Assert.That(_sut.CanSubmit, Is.False);
            Assert.That(_sut.StatusLabel, Is.EqualTo("Action taken"));
            Assert.That(_sut.ResolvedActionLabel, Is.EqualTo("Account locked"));
            Assert.That(_sut.HasResolvedAction, Is.True);
            Assert.That(_sut.ResolvedByText, Does.Contain("Admin Thiện"));
            Assert.That(_sut.ResolvedNote, Is.EqualTo("Confirmed abusive threats in chat."));
            Assert.That(_sut.HasResolvedNote, Is.True);
        });
    }

    [Test]
    public async Task InitializeAsync_WhenReportNotFound404_SetsEmptyState()
    {
        _adminGateway.GetReportDetailAsync("missing-rpt", Arg.Any<CancellationToken>())
            .Returns<ReportDetailDto>(_ => throw new ApiException("Not found", HttpStatusCode.NotFound, ProblemCodes.NotFound));

        await _sut.InitializeAsync("missing-rpt");

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Empty));
            Assert.That(_sut.HasContent, Is.False);
            Assert.That(_sut.ShowStickyResolveBar, Is.False);
        });
    }

    [Test]
    public async Task InitializeAsync_WhenReportIdMissing_SetsErrorState()
    {
        await _sut.InitializeAsync(string.Empty);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Error));
            Assert.That(_sut.HasContent, Is.False);
            Assert.That(_sut.ErrorMessage, Is.EqualTo(AppResources.GetString("AdminReport_InvalidParams")));
        });
    }

    [Test]
    public async Task InitializeAsync_WhenSessionInvalid_SetsErrorAndDoesNotCallGateway()
    {
        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(false);

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Error));
            Assert.That(_sut.ErrorMessage, Is.EqualTo(AppResources.GetString("AdminReport_SessionExpired")));
        });
        await _adminGateway.DidNotReceive().GetReportDetailAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task InitializeAsync_WhenNetworkError_SetsOfflineAndRetryRecovers()
    {
        _adminGateway.GetReportDetailAsync("rpt-listing-1", Arg.Any<CancellationToken>())
            .Returns<ReportDetailDto>(_ => throw new ApiException("offline", 0, ApiErrorCodes.NetworkError));

        await _sut.InitializeAsync();
        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Error));
            Assert.That(_sut.IsOffline, Is.True);
        });

        _adminGateway.GetReportDetailAsync("rpt-listing-1", Arg.Any<CancellationToken>())
            .Returns(CreateListingReportDetail());

        await _sut.RetryCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.IsOffline, Is.False);
            Assert.That(_sut.HasContent, Is.True);
        });
    }

    #endregion

    #region Resolution Validation & Target-Scoped Enforcement (AC3, BR-RPT-04, BR-RPT-08, BR-LST-04)

    [Test]
    public async Task Dismiss_WithBlankNote_IsAllowedAndSendsNullActionAndNullNote()
    {
        await _sut.InitializeAsync();
        _sut.SelectDismissCommand.Execute(null);
        _sut.ResolutionNote = "   ";

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsDismissSelected, Is.True);
            Assert.That(_sut.CanSubmit, Is.True);
            Assert.That(_sut.IsDestructiveActionSelected, Is.False);
            Assert.That(_sut.ResolveButtonText, Is.EqualTo("Dismiss report"));
            Assert.That(_sut.NoteLabelText, Is.EqualTo("Resolution note (optional)"));
        });

        await _sut.ResolveReportCommand.ExecuteAsync(null);

        await _adminGateway.Received(1).ResolveReportAsync(
            "rpt-listing-1",
            Arg.Is<ResolveReportRequest>(r =>
                r.Resolution == ReportResolution.Dismissed
                && r.Action == null
                && r.Note == null),
            3,
            Arg.Any<CancellationToken>());
        Received.InOrder(() =>
        {
            _deviceActions.DisplayToastAsync(AppResources.GetString("AdminReport_Toast_Dismissed"));
            _navigation.GoBackAsync();
        });
    }

    [Test]
    public async Task SelectDismiss_AfterSelectingSuspendListing_ClearsActionAndImpactWarning()
    {
        await _sut.InitializeAsync();
        var suspendOption = _sut.EnforcementOptions.Single(o => o.Action == ReportEnforcementAction.SuspendListing);
        _sut.SelectEnforcementActionCommand.Execute(suspendOption);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsDestructiveActionSelected, Is.True);
            Assert.That(_sut.ShowImpactWarning, Is.True);
            Assert.That(suspendOption.IsSelected, Is.True);
        });

        _sut.SelectDismissCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.SelectedEnforcementAction, Is.Null);
            Assert.That(_sut.IsDestructiveActionSelected, Is.False);
            Assert.That(_sut.ShowImpactWarning, Is.False);
            Assert.That(suspendOption.IsSelected, Is.False);
        });
    }

    [Test]
    public async Task TakeAction_WithoutEnforcementAction_BlocksSubmitWithActionError()
    {
        await _sut.InitializeAsync();
        _sut.SelectTakeActionCommand.Execute(null);
        _sut.ResolutionNote = "Valid note text";

        Assert.That(_sut.CanSubmit, Is.False);

        await _sut.ResolveReportCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasActionError, Is.True);
            Assert.That(_sut.ActionErrorMessage, Is.EqualTo(AppResources.GetString("AdminReport_Action_RequiredError")));
        });
        await _adminGateway.DidNotReceive().ResolveReportAsync(
            Arg.Any<string>(), Arg.Any<ResolveReportRequest>(), Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task SelectEnforcementAction_CrossTargetAction_IsIgnored()
    {
        await _sut.InitializeAsync(); // Listing target
        var invalidOption = new AdminReportEnforcementOption(ReportTargetType.User, ReportEnforcementAction.LockUser, false);

        _sut.SelectEnforcementActionCommand.Execute(invalidOption);

        Assert.That(_sut.SelectedEnforcementAction, Is.Null);
    }

    [Test]
    public async Task SuspendListing_EnforcesMinFiveChars_AndSendsExpectedVersionAndToast()
    {
        await _sut.InitializeAsync();
        var suspendOption = _sut.EnforcementOptions.Single(o => o.Action == ReportEnforcementAction.SuspendListing);
        _sut.SelectEnforcementActionCommand.Execute(suspendOption);

        // 4 chars violates BR-LST-04 (5-500 chars)
        _sut.ResolutionNote = "scam";
        Assert.That(_sut.CanSubmit, Is.False);
        await _sut.ResolveReportCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasNoteError, Is.True);
            Assert.That(_sut.NoteErrorMessage, Is.EqualTo(AppResources.GetString("AdminReport_Note_MinSuspendError")));
            Assert.That(_sut.ResolveButtonText, Is.EqualTo("Suspend listing & resolve"));
        });
        await _adminGateway.DidNotReceive().ResolveReportAsync(
            Arg.Any<string>(), Arg.Any<ResolveReportRequest>(), Arg.Any<long>(), Arg.Any<CancellationToken>());

        // >= 5 chars succeeds
        _sut.ResolutionNote = "  Deposit scam confirmed by 3 students.  ";
        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasNoteError, Is.False);
            Assert.That(_sut.CanSubmit, Is.True);
        });

        await _sut.ResolveReportCommand.ExecuteAsync(null);

        await _adminGateway.Received(1).ResolveReportAsync(
            "rpt-listing-1",
            Arg.Is<ResolveReportRequest>(r =>
                r.Resolution == ReportResolution.ActionTaken
                && r.Action == ReportEnforcementAction.SuspendListing
                && r.Note == "Deposit scam confirmed by 3 students."),
            3,
            Arg.Any<CancellationToken>());
        Received.InOrder(() =>
        {
            _deviceActions.DisplayToastAsync(AppResources.GetString("AdminReport_Toast_Suspended"));
            _navigation.GoBackAsync();
        });
    }

    [Test]
    public async Task UserReport_LockUser_ShowsImpactWarningIdempotentHintAndResolvesWithVersion()
    {
        var alreadyLockedDetail = CreateUserReportDetailWithChat() with
        {
            Id = "rpt-user-locked",
            TargetUser = CreateUserReportDetailWithChat().TargetUser! with
            {
                IsLocked = true,
                IsLockedByAdmin = true,
                AdminLockReason = "Repeated harassment"
            },
            Version = 5
        };
        _adminGateway.GetReportDetailAsync("rpt-user-locked", Arg.Any<CancellationToken>()).Returns(alreadyLockedDetail);

        await _sut.InitializeAsync("rpt-user-locked");
        var lockOption = _sut.EnforcementOptions.Single(o => o.Action == ReportEnforcementAction.LockUser);
        _sut.SelectEnforcementActionCommand.Execute(lockOption);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsDestructiveActionSelected, Is.True);
            Assert.That(_sut.ShowImpactWarning, Is.True);
            Assert.That(_sut.HasIdempotentHint, Is.True);
            Assert.That(_sut.IdempotentHintText, Is.EqualTo(AppResources.GetString("AdminReport_Hint_AlreadyLocked")));
            Assert.That(_sut.ResolveButtonText, Is.EqualTo("Lock account & resolve"));
        });

        _sut.ResolutionNote = "Confirmed abusive language";
        await _sut.ResolveReportCommand.ExecuteAsync(null);

        await _adminGateway.Received(1).ResolveReportAsync(
            "rpt-user-locked",
            Arg.Is<ResolveReportRequest>(r =>
                r.Resolution == ReportResolution.ActionTaken
                && r.Action == ReportEnforcementAction.LockUser
                && r.Note == "Confirmed abusive language"),
            5,
            Arg.Any<CancellationToken>());
        await _deviceActions.Received(1).DisplayToastAsync(AppResources.GetString("AdminReport_Toast_Locked"));
        await _navigation.Received(1).GoBackAsync();
    }

    [Test]
    public async Task ResolutionNote_WhenExceeds500Chars_DisablesSubmitAndShowsLengthError()
    {
        await _sut.InitializeAsync();
        _sut.SelectDismissCommand.Execute(null);
        _sut.ResolutionNote = new string('x', 501);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsNoteOverLimit, Is.True);
            Assert.That(_sut.HasNoteError, Is.True);
            Assert.That(_sut.NoteErrorMessage, Is.EqualTo(AppResources.GetString("AdminReport_Note_TooLongError")));
            Assert.That(_sut.CanSubmit, Is.False);
        });
    }

    #endregion

    #region Concurrency Recovery (412 / 409) & Error Handling

    [Test]
    public async Task ResolveReportCommand_On412EtagMismatch_ShowsErrorAndAutoReloadsResolvedState()
    {
        var initial = CreateListingReportDetail(version: 3);
        var resolvedByOtherAdmin = initial with
        {
            Status = ReportStatus.Dismissed,
            ResolvedByUserId = "admin-2",
            ResolvedByUserName = "Admin B",
            ResolutionNote = "Checked and cleared.",
            ResolvedAtUtc = FixedNowUtc.AddMinutes(-1),
            Version = 4
        };
        _adminGateway.GetReportDetailAsync("rpt-listing-1", Arg.Any<CancellationToken>())
            .Returns(initial, resolvedByOtherAdmin);
        _adminGateway.ResolveReportAsync(Arg.Any<string>(), Arg.Any<ResolveReportRequest>(), 3, Arg.Any<CancellationToken>())
            .Returns<ReportDto>(_ => throw new ApiException("Stale ETag", HttpStatusCode.PreconditionFailed, ProblemCodes.EtagMismatch));

        await _sut.InitializeAsync();
        _sut.SelectDismissCommand.Execute(null);
        await _sut.ResolveReportCommand.ExecuteAsync(null);

        await _adminGateway.Received(2).GetReportDetailAsync("rpt-listing-1", Arg.Any<CancellationToken>());
        await _navigation.DidNotReceive().GoBackAsync();
        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasSubmitError, Is.True);
            Assert.That(_sut.SubmitErrorMessage, Is.EqualTo(AppResources.GetString("Error_ETAG_MISMATCH")));
            Assert.That(_sut.IsResolved, Is.True);
            Assert.That(_sut.ShowStickyResolveBar, Is.False);
            Assert.That(_sut.ResolvedByText, Does.Contain("Admin B"));
            Assert.That(_sut.IsSubmitting, Is.False);
        });
    }

    [Test]
    public async Task ResolveReportCommand_On409ConflictWhileStillOpen_ReloadsVersionAndPreservesDraftForRetry()
    {
        var v3 = CreateListingReportDetail(version: 3);
        var v4 = CreateListingReportDetail(version: 4);
        _adminGateway.GetReportDetailAsync("rpt-listing-1", Arg.Any<CancellationToken>())
            .Returns(v3, v4);

        var attempts = 0;
        _adminGateway.ResolveReportAsync("rpt-listing-1", Arg.Any<ResolveReportRequest>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                attempts++;
                if (attempts == 1)
                {
                    throw new ApiException("Conflict", HttpStatusCode.Conflict, ProblemCodes.ConcurrencyConflict);
                }

                return new ReportDto(
                    "rpt-listing-1", "room-1", "Cheap room near ICTU", ListingStatus.Available,
                    "stu-1", "Lê Minh", ReportReason.Scam, "Note", ReportStatus.ActionTaken,
                    false, FixedNowUtc.AddHours(-2), FixedNowUtc, "Warning sent",
                    ReportTargetType.Listing, EnforcementAction: ReportEnforcementAction.WarnUser, Version: 5);
            });

        await _sut.InitializeAsync();
        var warnOption = _sut.EnforcementOptions.Single(o => o.Action == ReportEnforcementAction.WarnUser);
        _sut.SelectEnforcementActionCommand.Execute(warnOption);
        _sut.ResolutionNote = "Please verify deposit policy.";

        await _sut.ResolveReportCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasSubmitError, Is.True);
            Assert.That(_sut.SubmitErrorMessage, Is.EqualTo(AppResources.GetString("Error_CONCURRENCY_CONFLICT")));
            Assert.That(_sut.IsOpen, Is.True);
            Assert.That(_sut.SelectedEnforcementAction, Is.EqualTo(ReportEnforcementAction.WarnUser));
            Assert.That(_sut.ResolutionNote, Is.EqualTo("Please verify deposit policy."));
        });

        // Second submit automatically uses refreshed version 4.
        await _sut.ResolveReportCommand.ExecuteAsync(null);
        await _adminGateway.Received(1).ResolveReportAsync("rpt-listing-1", Arg.Any<ResolveReportRequest>(), 4, Arg.Any<CancellationToken>());
        await _navigation.Received(1).GoBackAsync();
    }

    [Test]
    public async Task ResolveReportCommand_WhenNetworkError_ShowsErrorWithoutTogglingOfflineBanner()
    {
        _adminGateway.ResolveReportAsync(Arg.Any<string>(), Arg.Any<ResolveReportRequest>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns<ReportDto>(_ => throw new ApiException("offline", 0, ApiErrorCodes.NetworkError));

        await _sut.InitializeAsync();
        _sut.SelectDismissCommand.Execute(null);
        await _sut.ResolveReportCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsOffline, Is.False);
            Assert.That(_sut.HasSubmitError, Is.True);
            Assert.That(_sut.SubmitErrorMessage, Is.EqualTo(AppResources.GetString("Error_NETWORK_ERROR")));
        });
    }

    #endregion

    #region Drill-Down Actions, Localization (US15) & Session Security

    [Test]
    public async Task DrillDownCommands_ListingAndUserReports_NavigateAndDialPhone()
    {
        await _sut.InitializeAsync("rpt-listing-1");
        await _sut.OpenListingDetailCommand.ExecuteAsync(null);
        await _sut.OpenSubjectUserDetailCommand.ExecuteAsync(null);
        await _sut.CallSubjectPhoneCommand.ExecuteAsync(null);

        await _navigation.Received(1).GoToAsync(
            AppRoutes.RoomDetail,
            Arg.Is<IDictionary<string, object>?>(q => q != null && Equals(q["roomId"], "room-1")));
        await _navigation.Received(1).GoToAsync($"{AppRoutes.AdminUser}?userId=ll-1");
        await _deviceActions.Received(1).DialPhoneAsync("0987654321");

        await _sut.InitializeAsync("rpt-user-1");
        await _sut.OpenSubjectUserDetailCommand.ExecuteAsync(null);
        await _sut.OpenChatRoomCommand.ExecuteAsync(null);
        await _sut.CallSubjectPhoneCommand.ExecuteAsync(null);

        await _navigation.Received(1).GoToAsync($"{AppRoutes.AdminUser}?userId=user-bad-1");
        await _navigation.Received(1).GoToAsync(
            AppRoutes.RoomDetail,
            Arg.Is<IDictionary<string, object>?>(q => q != null && Equals(q["roomId"], "room-chat-9")));
        await _deviceActions.Received(1).DialPhoneAsync("0912000999");
    }

    [Test]
    public async Task CultureSwitch_FromEnglishToVietnamese_RefreshesAllContextAndActionStrings()
    {
        await _sut.InitializeAsync("rpt-user-1");
        var lockOption = _sut.EnforcementOptions.Single(o => o.Action == ReportEnforcementAction.LockUser);
        _sut.SelectEnforcementActionCommand.Execute(lockOption);

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(_sut.TargetTypeLabel, Is.EqualTo("Người dùng"));
            Assert.That(_sut.StatusLabel, Is.EqualTo("Đang mở"));
            Assert.That(_sut.ReasonLabel, Is.EqualTo("Quấy rối hoặc hành vi xúc phạm"));
            Assert.That(_sut.ViolationHistoryText, Is.EqualTo("0 vi phạm trước đó"));
            Assert.That(_sut.ChatRoomContextText, Is.EqualTo("Tin đăng: Boarding room near Z115"));
            Assert.That(_sut.ChatMessages[0].SenderTagText, Is.EqualTo("Người báo cáo"));
            Assert.That(_sut.ChatMessages[1].SenderTagText, Is.EqualTo("Người bị báo cáo"));
            Assert.That(lockOption.Title, Is.EqualTo("Khóa tài khoản người dùng"));
            Assert.That(_sut.ResolveButtonText, Is.EqualTo("Khóa tài khoản & xử lý"));
            Assert.That(_sut.ImpactWarningText, Does.Contain("Khóa tài khoản"));
        });
    }

    [Test]
    public async Task SessionEnded_ClearsSensitiveReportAndChatPii()
    {
        var session = Substitute.For<IAppSession>();
        session.CurrentRole.Returns("Admin");
        var vm = new AdminReportDetailPageModel(_adminGateway, _sessionStore, _navigation, () => FixedNowUtc, _deviceActions, session);

        await vm.InitializeAsync("rpt-user-1");
        Assert.That(vm.HasContent, Is.True);
        Assert.That(vm.ChatMessages, Has.Count.EqualTo(2));

        session.SessionEnded += Raise.Event();

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasContent, Is.False);
            Assert.That(vm.State, Is.EqualTo(ViewState.Empty));
            Assert.That(vm.TargetUserName, Is.Empty);
            Assert.That(vm.TargetUserEmail, Is.Empty);
            Assert.That(vm.ReporterEmail, Is.Empty);
            Assert.That(vm.ChatMessages, Is.Empty);
            Assert.That(vm.HasChatMessages, Is.False);
            Assert.That(vm.EnforcementOptions, Is.Empty);
            Assert.That(vm.IsOffline, Is.False);
            Assert.That(vm.Status, Is.EqualTo(ReportStatus.Open));
        });
    }

    [Test]
    public async Task SuspendListing_LiveMin5CharValidation_ShowsErrorFor1To4CharsAndClearsOn5OrSwitch()
    {
        await _sut.InitializeAsync("rpt-listing-1");
        var suspendOption = _sut.EnforcementOptions.Single(o => o.Action == ReportEnforcementAction.SuspendListing);
        var warnOption = _sut.EnforcementOptions.Single(o => o.Action == ReportEnforcementAction.WarnUser);

        _sut.SelectEnforcementActionCommand.Execute(suspendOption);
        Assert.That(_sut.HasNoteError, Is.False);

        _sut.ResolutionNote = "Scam"; // 4 chars
        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasNoteError, Is.True);
            Assert.That(_sut.NoteErrorMessage, Is.EqualTo(AppResources.GetString("AdminReport_Note_MinSuspendError")));
            Assert.That(_sut.CanSubmit, Is.False);
            Assert.That(_sut.IsDestructiveSubmitEnabled, Is.False);
        });

        _sut.ResolutionNote = "  ab  "; // 2 trimmed chars
        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasNoteError, Is.True);
            Assert.That(_sut.CanSubmit, Is.False);
        });

        _sut.ResolutionNote = "  abcde  "; // 5 trimmed chars -> valid
        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasNoteError, Is.False);
            Assert.That(_sut.CanSubmit, Is.True);
            Assert.That(_sut.IsDestructiveSubmitEnabled, Is.True);
        });

        // Switching to WarnUser clears SuspendListing min-5 error even for short text.
        _sut.ResolutionNote = "Warn";
        Assert.That(_sut.HasNoteError, Is.True);
        _sut.SelectEnforcementActionCommand.Execute(warnOption);
        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasNoteError, Is.False);
            Assert.That(_sut.CanSubmit, Is.True);
            Assert.That(_sut.IsDestructiveSubmitEnabled, Is.False);
        });
    }

    [Test]
    public async Task ResolutionNote_Exact500TrimmedChars_IsAllowedAnd501IsRejected()
    {
        await _sut.InitializeAsync("rpt-listing-1");
        var warnOption = _sut.EnforcementOptions.Single(o => o.Action == ReportEnforcementAction.WarnUser);
        _sut.SelectEnforcementActionCommand.Execute(warnOption);

        _sut.ResolutionNote = "  " + new string('a', 500) + "  ";
        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsNoteOverLimit, Is.False);
            Assert.That(_sut.HasNoteError, Is.False);
            Assert.That(_sut.CanSubmit, Is.True);
        });

        _sut.ResolutionNote = new string('a', 501);
        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsNoteOverLimit, Is.True);
            Assert.That(_sut.HasNoteError, Is.True);
            Assert.That(_sut.CanSubmit, Is.False);
        });
    }

    [Test]
    public async Task VerifiedBadgeFlags_AreMutuallyExclusiveWhenAccountIsLocked()
    {
        var lockedVerifiedListing = CreateListingReportDetail() with
        {
            Listing = CreateListingReportDetail().Listing! with
            {
                LandlordIsVerified = true,
                LandlordIsLocked = true
            }
        };
        _adminGateway.GetReportDetailAsync("rpt-listing-1", Arg.Any<CancellationToken>())
            .Returns(lockedVerifiedListing);

        await _sut.InitializeAsync("rpt-listing-1");
        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsLandlordLocked, Is.True);
            Assert.That(_sut.IsLandlordVerified, Is.True);
            Assert.That(_sut.IsLandlordVerifiedBadge, Is.False);
        });

        var lockedVerifiedUser = CreateUserReportDetailWithChat() with
        {
            TargetUser = CreateUserReportDetailWithChat().TargetUser! with
            {
                IsVerified = true,
                IsLocked = true,
                IsLockedByAdmin = true
            }
        };
        _adminGateway.GetReportDetailAsync("rpt-user-1", Arg.Any<CancellationToken>())
            .Returns(lockedVerifiedUser);

        await _sut.InitializeAsync("rpt-user-1");
        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsTargetUserLocked, Is.True);
            Assert.That(_sut.IsTargetUserVerified, Is.True);
            Assert.That(_sut.IsTargetUserVerifiedBadge, Is.False);
        });
    }

    [Test]
    public async Task RefreshSilentlyAsync_ReloadsLiveTargetStateWhilePreservingOpenDraft()
    {
        var initial = CreateUserReportDetailWithChat(version: 2);
        var afterManualLock = initial with
        {
            TargetUser = initial.TargetUser! with
            {
                IsLocked = true,
                IsLockedByAdmin = true,
                AdminLockReason = "Locked on AdminUserDetail"
            },
            Version = 3
        };
        _adminGateway.GetReportDetailAsync("rpt-user-1", Arg.Any<CancellationToken>())
            .Returns(initial, afterManualLock);

        await _sut.InitializeAsync("rpt-user-1");
        var lockOption = _sut.EnforcementOptions.Single(o => o.Action == ReportEnforcementAction.LockUser);
        _sut.SelectEnforcementActionCommand.Execute(lockOption);
        _sut.ResolutionNote = "Draft note kept on return";

        Assert.That(_sut.HasIdempotentHint, Is.False);

        await _sut.RefreshSilentlyAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsTargetUserLockedByAdmin, Is.True);
            Assert.That(_sut.HasIdempotentHint, Is.True);
            Assert.That(_sut.SelectedEnforcementAction, Is.EqualTo(ReportEnforcementAction.LockUser));
            Assert.That(_sut.ResolutionNote, Is.EqualTo("Draft note kept on return"));
        });
    }

    [Test]
    public async Task ResolveReportCommand_On412FollowedBy404Reload_TransitionsToEmptyState()
    {
        var initial = CreateListingReportDetail(version: 3);
        _adminGateway.GetReportDetailAsync("rpt-listing-1", Arg.Any<CancellationToken>())
            .Returns(
                _ => Task.FromResult(initial),
                _ => throw new ApiException("Not found", HttpStatusCode.NotFound, ProblemCodes.NotFound));
        _adminGateway.ResolveReportAsync(Arg.Any<string>(), Arg.Any<ResolveReportRequest>(), 3, Arg.Any<CancellationToken>())
            .Returns<ReportDto>(_ => throw new ApiException("Stale ETag", HttpStatusCode.PreconditionFailed, ProblemCodes.EtagMismatch));

        await _sut.InitializeAsync("rpt-listing-1");
        _sut.SelectDismissCommand.Execute(null);
        await _sut.ResolveReportCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Empty));
            Assert.That(_sut.HasContent, Is.False);
            Assert.That(_sut.ShowStickyResolveBar, Is.False);
            Assert.That(_sut.SubmitErrorMessage, Is.EqualTo(AppResources.GetString("Error_ETAG_MISMATCH")));
        });
    }

    [Test]
    public async Task ResolveReportCommand_On401Unauthorized_ShowsLocalizedSessionExpiredAndReLocalizes()
    {
        _adminGateway.ResolveReportAsync(Arg.Any<string>(), Arg.Any<ResolveReportRequest>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns<ReportDto>(_ => throw new ApiException("Unauthorized", HttpStatusCode.Unauthorized, "UNAUTHORIZED"));

        await _sut.InitializeAsync("rpt-listing-1");
        _sut.SelectDismissCommand.Execute(null);
        await _sut.ResolveReportCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasSubmitError, Is.True);
            Assert.That(_sut.SubmitErrorMessage, Is.EqualTo(AppResources.GetString("AdminReport_SessionExpired")));
        });

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        Assert.That(_sut.SubmitErrorMessage, Is.EqualTo(AppResources.GetString("AdminReport_SessionExpired")));
    }

    [Test]
    public async Task ResolveReportCommand_On403ForbiddenRole_ShowsLocalizedForbiddenMessageAndReLocalizes()
    {
        // UC-42 E5: locking an admin account returns 403 FORBIDDEN_ROLE.
        _adminGateway.ResolveReportAsync(Arg.Any<string>(), Arg.Any<ResolveReportRequest>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns<ReportDto>(_ => throw new ApiException("Forbidden", HttpStatusCode.Forbidden, "FORBIDDEN_ROLE"));

        await _sut.InitializeAsync("rpt-user-1");
        var lockOption = _sut.EnforcementOptions.Single(o => o.Action == ReportEnforcementAction.LockUser);
        _sut.SelectEnforcementActionCommand.Execute(lockOption);
        _sut.ResolutionNote = "Attempt to lock admin account";
        await _sut.ResolveReportCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasSubmitError, Is.True);
            Assert.That(_sut.SubmitErrorMessage, Is.EqualTo(AppResources.GetString("AdminReport_ForbiddenRoleError")));
        });

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        Assert.That(_sut.SubmitErrorMessage, Is.EqualTo(AppResources.GetString("AdminReport_ForbiddenRoleError")));
    }

    [Test]
    public async Task ChatSnippet_WithEmptyMessages_ShowsSnippetCardAndEmptyFallbackState()
    {
        var detailWithEmptyChat = CreateUserReportDetailWithChat() with
        {
            ChatSnippet = new ReportChatSnippetDto("conv-empty", "room-chat-9", "Room Title", [])
        };
        _adminGateway.GetReportDetailAsync("rpt-user-1", Arg.Any<CancellationToken>())
            .Returns(detailWithEmptyChat);

        await _sut.InitializeAsync("rpt-user-1");

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasChatSnippet, Is.True);
            Assert.That(_sut.HasChatMessages, Is.False);
            Assert.That(_sut.ChatMessages, Is.Empty);
            Assert.That(_sut.HasChatRoomLink, Is.True);
        });
    }

    [Test]
    public async Task DismissedReport_WithMissingResolvedMetadata_FormatsWithoutTrailingSeparator()
    {
        var onlyAdminName = CreateListingReportDetail() with
        {
            Status = ReportStatus.Dismissed,
            ResolvedByUserName = "Admin One",
            ResolvedAtUtc = null,
            ResolutionNote = null
        };
        _adminGateway.GetReportDetailAsync("rpt-listing-1", Arg.Any<CancellationToken>())
            .Returns(onlyAdminName);

        await _sut.InitializeAsync("rpt-listing-1");
        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsStatusDismissed, Is.True);
            Assert.That(_sut.IsStatusActionTaken, Is.False);
            Assert.That(_sut.ResolvedByText, Is.EqualTo("Admin One"));
            Assert.That(_sut.HasResolvedByText, Is.True);
            Assert.That(_sut.HasResolvedNote, Is.False);
            Assert.That(_sut.HasResolvedAction, Is.False);
        });

        var noMetadata = onlyAdminName with { ResolvedByUserName = null, ResolvedAtUtc = null };
        _adminGateway.GetReportDetailAsync("rpt-listing-1", Arg.Any<CancellationToken>())
            .Returns(noMetadata);

        await _sut.InitializeAsync("rpt-listing-1");
        Assert.Multiple(() =>
        {
            Assert.That(_sut.ResolvedByText, Is.Empty);
            Assert.That(_sut.HasResolvedByText, Is.False);
        });
    }

    [Test]
    public async Task DrillDownCommands_ConcurrentDoubleTapAndMidSubmit_AreBlocked()
    {
        await _sut.InitializeAsync("rpt-listing-1");

        var navGate = new TaskCompletionSource();
        _navigation.GoToAsync(AppRoutes.RoomDetail, Arg.Any<IDictionary<string, object>?>())
            .Returns(_ => navGate.Task);

        var tap1 = _sut.OpenListingDetailCommand.ExecuteAsync(null);
        var tap2 = _sut.OpenListingDetailCommand.ExecuteAsync(null);
        navGate.SetResult();
        await Task.WhenAll(tap1, tap2);

        await _navigation.Received(1).GoToAsync(AppRoutes.RoomDetail, Arg.Any<IDictionary<string, object>?>());

        var submitGate = new TaskCompletionSource<ReportDto>();
        _adminGateway.ResolveReportAsync(Arg.Any<string>(), Arg.Any<ResolveReportRequest>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(_ => submitGate.Task);

        _sut.SelectDismissCommand.Execute(null);
        var resolveTask = _sut.ResolveReportCommand.ExecuteAsync(null);

        await _sut.OpenSubjectUserDetailCommand.ExecuteAsync(null);
        await _sut.CallSubjectPhoneCommand.ExecuteAsync(null);

        await _navigation.DidNotReceive().GoToAsync($"{AppRoutes.AdminUser}?userId=ll-1");
        await _deviceActions.DidNotReceive().DialPhoneAsync(Arg.Any<string>());

        submitGate.SetResult(new ReportDto(
            "rpt-listing-1", "room-1", "Cheap room near ICTU", ListingStatus.Available,
            "stu-1", "Lê Minh", ReportReason.Scam, "Note", ReportStatus.Dismissed,
            false, FixedNowUtc.AddHours(-2), FixedNowUtc, null,
            ReportTargetType.Listing, Version: 4));
        await resolveTask;
    }

    [Test]
    public async Task TargetTypeChange_NotifiesSubjectAndCallAccessibilityProperties()
    {
        await _sut.InitializeAsync("rpt-listing-1");

        var notified = new List<string>();
        _sut.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not null)
            {
                notified.Add(e.PropertyName);
            }
        };

        await _sut.InitializeAsync("rpt-user-1");

        Assert.Multiple(() =>
        {
            Assert.That(notified, Does.Contain(nameof(AdminReportDetailPageModel.SubjectUserAccessibilityText)));
            Assert.That(notified, Does.Contain(nameof(AdminReportDetailPageModel.CallSubjectAccessibilityText)));
            Assert.That(_sut.SubjectUserAccessibilityText, Does.Contain("Nguyễn Văn X"));
            Assert.That(_sut.CallSubjectAccessibilityText, Does.Contain("Nguyễn Văn X"));
        });
    }

    #endregion

    private static ReportDetailDto CreateListingReportDetail(int version = 3) => new(
        Id: "rpt-listing-1",
        TargetType: ReportTargetType.Listing,
        Reason: ReportReason.Scam,
        Note: "Landlord asked me to transfer deposit before visiting.",
        Status: ReportStatus.Open,
        IsHighPriority: true,
        ViolationHistoryCount: 2,
        OpenReportsCount: 3,
        Reporter: new ReportReporterContextDto("stu-1", "Lê Minh", "minh@ictu.edu.vn", UserRole.Student),
        Listing: new ReportListingContextDto(
            RoomId: "room-1",
            Title: "Cheap room near ICTU",
            Status: ListingStatus.Available,
            MonthlyRentVnd: 900_000,
            AddressDisplay: "123 Z115, Quyết Thắng",
            CoverThumbUrl: "https://cdn.example/thumb.jpg",
            LandlordId: "ll-1",
            LandlordName: "Trần Văn Nam",
            LandlordEmail: "nam@example.com",
            LandlordPhoneNumber: "0987654321",
            LandlordIsVerified: true,
            LandlordIsLocked: false),
        TargetUser: null,
        ChatSnippet: null,
        ResolvedByUserId: null,
        ResolvedByUserName: null,
        EnforcementAction: null,
        ResolutionNote: null,
        CreatedAtUtc: FixedNowUtc.AddHours(-2),
        ResolvedAtUtc: null,
        Version: version);

    private static ReportDetailDto CreateUserReportDetailWithChat(int version = 2) => new(
        Id: "rpt-user-1",
        TargetType: ReportTargetType.User,
        Reason: ReportReason.Harassment,
        Note: "Sent threatening messages after I declined the room.",
        Status: ReportStatus.Open,
        IsHighPriority: false,
        ViolationHistoryCount: 0,
        OpenReportsCount: 1,
        Reporter: new ReportReporterContextDto("stu-2", "Vũ Thảo", "thao@ictu.edu.vn", UserRole.Student),
        Listing: null,
        TargetUser: new ReportUserContextDto(
            UserId: "user-bad-1",
            FullName: "Nguyễn Văn X",
            Email: "userx@example.com",
            PhoneNumber: "0912000999",
            Role: UserRole.Landlord,
            IsVerified: true,
            IsLocked: false,
            IsLockedByAdmin: false,
            AdminLockReason: null,
            CreatedAtUtc: FixedNowUtc.AddDays(-60)),
        ChatSnippet: new ReportChatSnippetDto(
            ConversationId: "conv-77",
            RoomId: "room-chat-9",
            RoomTitle: "Boarding room near Z115",
            Messages:
            [
                new ReportChatMessageDto("msg-1", "stu-2", "Vũ Thảo", UserRole.Student, "Sorry, I decided to rent elsewhere.", FixedNowUtc.AddHours(-3)),
                new ReportChatMessageDto("msg-2", "user-bad-1", "Nguyễn Văn X", UserRole.Landlord, "Threatening message content", FixedNowUtc.AddHours(-2).AddMinutes(45))
            ]),
        ResolvedByUserId: null,
        ResolvedByUserName: null,
        EnforcementAction: null,
        ResolutionNote: null,
        CreatedAtUtc: FixedNowUtc.AddHours(-1),
        ResolvedAtUtc: null,
        Version: version);
}
