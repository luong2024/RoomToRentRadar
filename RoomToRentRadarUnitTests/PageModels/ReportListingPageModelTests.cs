using System.Globalization;
using System.Net;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.PageModels;

/// <summary>
/// T12.2 / US12 — Unit tests for <see cref="ReportListingPageModel"/> (SCR-ROOM-04, UC-15, BR-RPT-01..03, BR-AUTH-07, US15).
/// </summary>
[TestFixture]
public class ReportListingPageModelTests
{
    private static readonly DateTime FixedCreatedAt = new(2026, 11, 30, 9, 0, 0, DateTimeKind.Utc);

    private IReportGateway _reportGateway = null!;
    private ISessionStore _sessionStore = null!;
    private INavigationService _navigation = null!;
    private ReportListingPageModel _sut = null!;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));

        _reportGateway = Substitute.For<IReportGateway>();
        _sessionStore = Substitute.For<ISessionStore>();
        _navigation = Substitute.For<INavigationService>();

        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(true);
        _reportGateway.ReportRoomAsync(Arg.Any<string>(), Arg.Any<CreateReportRequest>(), Arg.Any<CancellationToken>())
            .Returns(new ReportCreatedDto("rpt-001", ReportStatus.Open, FixedCreatedAt));
        _reportGateway.ReportUserAsync(Arg.Any<string>(), Arg.Any<CreateReportRequest>(), Arg.Any<CancellationToken>())
            .Returns(new ReportCreatedDto("rpt-user-001", ReportStatus.Open, FixedCreatedAt));
        _sessionStore.GetCachedUserProfileAsync(Arg.Any<CancellationToken>())
            .Returns(new UserProfileDto(
                "reporter-1", "reporter@ictu.edu.vn", "Test Reporter", "Student", "Local", null, null, true, FixedCreatedAt));

        _sut = new ReportListingPageModel(_reportGateway, _sessionStore, _navigation)
        {
            RoomId = "room-123"
        };
    }

    [TearDown]
    public void TearDown()
    {
        _sut.Dispose();
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
    }

    #region Initialization & Auth Guard (BR-AUTH-07, UC-15 A1)

    [Test]
    public async Task InitializeAsync_WhenSignedIn_ShowsFormWithSixReasonsNoneSelectedAndSubmitDisabled()
    {
        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsGuest, Is.False);
            Assert.That(_sut.IsInvalidRoom, Is.False);
            Assert.That(_sut.IsSubmitted, Is.False);
            Assert.That(_sut.IsFormVisible, Is.True);
            Assert.That(_sut.SelectedReason, Is.Null);
            Assert.That(_sut.CanSubmit, Is.False);
            Assert.That(_sut.Reasons, Has.Count.EqualTo(6));
            Assert.That(_sut.Reasons.Select(r => r.Reason).ToArray(), Is.EqualTo(new[]
            {
                ReportReason.Scam,
                ReportReason.IncorrectInformation,
                ReportReason.AlreadyRented,
                ReportReason.Duplicate,
                ReportReason.InappropriateContent,
                ReportReason.Other
            }));
            Assert.That(_sut.Reasons.All(r => !r.IsSelected), Is.True);
            Assert.That(_sut.Reasons[^1].ShowDivider, Is.False);
            Assert.That(_sut.Reasons.Take(5).All(r => r.ShowDivider), Is.True);
            Assert.That(_sut.NoteLabelText, Is.EqualTo("Note (optional)"));
            Assert.That(_sut.NoteLengthText, Is.EqualTo("0 / 500"));
        });
    }

    [Test]
    public async Task InitializeAsync_WhenGuest_ShowsSignInPromptAndHidesForm()
    {
        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(false);

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsGuest, Is.True);
            Assert.That(_sut.IsFormVisible, Is.False);
            Assert.That(_sut.CanSubmit, Is.False);
        });
    }

    [TestCase("")]
    [TestCase("   ")]
    public async Task InitializeAsync_WhenRoomIdIsBlank_ShowsInvalidRoomState(string roomId)
    {
        _sut.RoomId = roomId;

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsInvalidRoom, Is.True);
            Assert.That(_sut.IsFormVisible, Is.False);
            Assert.That(_sut.CanSubmit, Is.False);
        });
    }

    [Test]
    public async Task SignInAsync_WhenGuest_PopsGuestPageThenCallsRequireSignInWithReportReturnRoute()
    {
        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(false);
        _navigation.RequireSignInAsync(Arg.Any<string>()).Returns(false);
        await _sut.InitializeAsync();

        await _sut.SignInAsync();

        Received.InOrder(() =>
        {
            _navigation.GoBackAsync();
            _navigation.RequireSignInAsync("//explore/report?roomId=room-123");
        });
    }

    [Test]
    public async Task SignInAsync_WhenAlreadySignedIn_SwitchesToFormWithoutNavigatingToLogin()
    {
        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(false);
        await _sut.InitializeAsync();
        Assert.That(_sut.IsGuest, Is.True);

        // Session became valid before tapping Sign in again (e.g. token refreshed or returned from login).
        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(true);

        await _sut.SignInAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsGuest, Is.False);
            Assert.That(_sut.IsFormVisible, Is.True);
        });
        await _navigation.DidNotReceive().GoBackAsync();
        await _navigation.DidNotReceiveWithAnyArgs().RequireSignInAsync(default!);
    }

    [Test]
    public async Task SignInAsync_WhenRequireSignInReturnsTrue_ReinitializesToForm()
    {
        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(false, false, true);
        _navigation.RequireSignInAsync(Arg.Any<string>()).Returns(true);
        await _sut.InitializeAsync();
        Assert.That(_sut.IsGuest, Is.True);

        await _sut.SignInAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsGuest, Is.False);
            Assert.That(_sut.IsFormVisible, Is.True);
        });
    }

    [Test]
    public async Task RoomIdChanged_AfterBlankInitialize_ClearsInvalidRoomState()
    {
        _sut.RoomId = string.Empty;
        await _sut.InitializeAsync();
        Assert.That(_sut.IsInvalidRoom, Is.True);

        _sut.RoomId = "room-456";

        Assert.That(_sut.IsInvalidRoom, Is.False);
    }

    [Test]
    public async Task CreateAccountAsync_WhenGuest_NavigatesToRoleSelection()
    {
        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(false);
        await _sut.InitializeAsync();

        await _sut.CreateAccountAsync();

        await _navigation.Received(1).GoToAsync(AppRoutes.RoleSelection, null);
    }

    [Test]
    public async Task CloseAsync_NavigatesBack()
    {
        await _sut.CloseAsync();

        await _navigation.Received(1).GoBackAsync();
    }

    [Test]
    public async Task InitializeAsync_AfterGuestSignsIn_SwitchesFromSignInPromptToForm()
    {
        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(false);
        await _sut.InitializeAsync();
        Assert.That(_sut.IsGuest, Is.True);

        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(true);
        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsGuest, Is.False);
            Assert.That(_sut.IsFormVisible, Is.True);
        });
    }

    #endregion

    #region Reason Selection & Validation (US12 AC2, BR-RPT-01, UC-15 E2)

    [Test]
    public async Task SelectReason_NonOther_EnablesSubmitMarksSingleOptionAndKeepsNoteOptional()
    {
        await _sut.InitializeAsync();

        _sut.SelectReason(_sut.Reasons[1]); // IncorrectInformation

        Assert.Multiple(() =>
        {
            Assert.That(_sut.SelectedReason, Is.EqualTo(ReportReason.IncorrectInformation));
            Assert.That(_sut.CanSubmit, Is.True);
            Assert.That(_sut.IsOtherSelected, Is.False);
            Assert.That(_sut.NoteLabelText, Is.EqualTo("Note (optional)"));
            Assert.That(_sut.Reasons.Count(r => r.IsSelected), Is.EqualTo(1));
            Assert.That(_sut.Reasons[1].IsSelected, Is.True);
        });
    }

    [Test]
    public async Task SelectReason_Other_SwitchesNoteLabelToRequired()
    {
        await _sut.InitializeAsync();

        _sut.SelectReason(_sut.Reasons.Single(r => r.Reason == ReportReason.Other));

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsOtherSelected, Is.True);
            Assert.That(_sut.CanSubmit, Is.True);
            Assert.That(_sut.NoteLabelText, Is.EqualTo("Note (required)"));
        });
    }

    [TestCase("")]
    [TestCase("    \t\n  ")]
    public async Task SubmitAsync_OtherWithEmptyOrWhitespaceNote_ShowsInlineErrorAndDoesNotCallGateway(string note)
    {
        await _sut.InitializeAsync();
        _sut.SelectReason(_sut.Reasons.Single(r => r.Reason == ReportReason.Other));
        _sut.Note = note;

        await _sut.SubmitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasNoteError, Is.True);
            Assert.That(_sut.NoteErrorMessage, Is.EqualTo("Please add a note explaining the issue."));
            Assert.That(_sut.IsSubmitted, Is.False);
        });
        await _reportGateway.DidNotReceiveWithAnyArgs().ReportRoomAsync(default!, default!, default);
    }

    [Test]
    public async Task NoteChanged_AfterInlineRequiredError_ClearsNoteErrorAndUpdatesCounter()
    {
        await _sut.InitializeAsync();
        _sut.SelectReason(_sut.Reasons.Single(r => r.Reason == ReportReason.Other));
        await _sut.SubmitAsync();
        Assert.That(_sut.HasNoteError, Is.True);

        _sut.Note = "Wrong address on map";

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasNoteError, Is.False);
            Assert.That(_sut.NoteErrorMessage, Is.Empty);
            Assert.That(_sut.NoteLengthText, Is.EqualTo("20 / 500"));
        });
    }

    [Test]
    public async Task SubmitAsync_NoteExactly500Chars_CallsGatewayAndSucceeds()
    {
        await _sut.InitializeAsync();
        _sut.SelectReason(_sut.Reasons.Single(r => r.Reason == ReportReason.Other));
        _sut.Note = new string('x', 500);

        await _sut.SubmitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasNoteError, Is.False);
            Assert.That(_sut.IsSubmitted, Is.True);
        });
        await _reportGateway.Received(1).ReportRoomAsync(
            "room-123",
            Arg.Is<CreateReportRequest>(r => r.Reason == ReportReason.Other && r.Note!.Length == 500),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Note_Over500WithSurroundingWhitespace_MatchesCounterAndOverLimitFlag()
    {
        await _sut.InitializeAsync();

        _sut.Note = " " + new string('a', 500);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.NoteLength, Is.EqualTo(501));
            Assert.That(_sut.NoteLengthText, Is.EqualTo("501 / 500"));
            Assert.That(_sut.IsNoteOverLimit, Is.True);
        });
    }

    [Test]
    public async Task SubmitAsync_Note501Chars_ShowsInlineErrorAndDoesNotCallGateway()
    {
        await _sut.InitializeAsync();
        _sut.SelectReason(_sut.Reasons[0]);
        _sut.Note = new string('x', 501);

        await _sut.SubmitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasNoteError, Is.True);
            Assert.That(_sut.NoteErrorMessage, Is.EqualTo("Note must be 500 characters or fewer."));
            Assert.That(_sut.IsNoteOverLimit, Is.True);
            Assert.That(_sut.IsSubmitted, Is.False);
        });
        await _reportGateway.DidNotReceiveWithAnyArgs().ReportRoomAsync(default!, default!, default);
    }

    #endregion

    #region Submission & Confirmation State (US12 AC3, UC-15 Main)

    [Test]
    public async Task SubmitAsync_ValidNonOtherWithBlankNote_SendsNullNoteAndShowsConfirmation()
    {
        await _sut.InitializeAsync();
        _sut.SelectReason(_sut.Reasons.Single(r => r.Reason == ReportReason.AlreadyRented));
        _sut.Note = "   ";

        await _sut.SubmitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsSubmitted, Is.True);
            Assert.That(_sut.IsFormVisible, Is.False);
            Assert.That(_sut.CanSubmit, Is.False);
            Assert.That(_sut.CreatedReport, Is.Not.Null);
            Assert.That(_sut.CreatedReport!.Status, Is.EqualTo(ReportStatus.Open));
            Assert.That(_sut.SubmittedReasonText, Is.EqualTo("Reason: Already rented"));
        });
        await _reportGateway.Received(1).ReportRoomAsync(
            "room-123",
            Arg.Is<CreateReportRequest>(r => r.Reason == ReportReason.AlreadyRented && r.Note == null),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task SubmitAsync_ValidReasonAndNote_TrimsNoteBeforeSending()
    {
        await _sut.InitializeAsync();
        _sut.SelectReason(_sut.Reasons.Single(r => r.Reason == ReportReason.IncorrectInformation));
        _sut.Note = "  Rent is 3M, not 2.5M.  ";

        await _sut.SubmitAsync();

        await _reportGateway.Received(1).ReportRoomAsync(
            "room-123",
            Arg.Is<CreateReportRequest>(r =>
                r.Reason == ReportReason.IncorrectInformation &&
                r.Note == "Rent is 3M, not 2.5M."),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task SubmitAsync_WhileInFlight_BlocksConcurrentDuplicateSubmission()
    {
        var tcs = new TaskCompletionSource<ReportCreatedDto>();
        _reportGateway.ReportRoomAsync(Arg.Any<string>(), Arg.Any<CreateReportRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ => tcs.Task);

        await _sut.InitializeAsync();
        _sut.SelectReason(_sut.Reasons[0]);

        var first = _sut.SubmitAsync();
        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsSubmitting, Is.True);
            Assert.That(_sut.CanSubmit, Is.False);
        });

        await _sut.SubmitAsync(); // Second tap while first is in-flight must be ignored.
        tcs.SetResult(new ReportCreatedDto("rpt-once", ReportStatus.Open, FixedCreatedAt));
        await first;

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsSubmitting, Is.False);
            Assert.That(_sut.IsSubmitted, Is.True);
        });
        await _reportGateway.Received(1).ReportRoomAsync(
            Arg.Any<string>(), Arg.Any<CreateReportRequest>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task DoneAsync_AfterConfirmation_NavigatesBack()
    {
        await _sut.InitializeAsync();
        _sut.SelectReason(_sut.Reasons[0]);
        await _sut.SubmitAsync();

        await _sut.DoneAsync();

        await _navigation.Received(1).GoBackAsync();
    }

    #endregion

    #region API Error Mapping (UC-15 E1, E3, 401, 404, Offline)

    [Test]
    public async Task SubmitAsync_Api409AlreadyReported_ShowsLocalizedErrorAndPreservesInput()
    {
        _reportGateway.ReportRoomAsync(Arg.Any<string>(), Arg.Any<CreateReportRequest>(), Arg.Any<CancellationToken>())
            .Returns<ReportCreatedDto>(_ => throw new ApiException("duplicate", HttpStatusCode.Conflict, ProblemCodes.AlreadyReported));

        await _sut.InitializeAsync();
        _sut.SelectReason(_sut.Reasons[0]);
        _sut.Note = "Kept note";

        await _sut.SubmitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsSubmitted, Is.False);
            Assert.That(_sut.HasSubmitError, Is.True);
            Assert.That(_sut.SubmitErrorMessage, Is.EqualTo("You have already reported this listing."));
            Assert.That(_sut.SelectedReason, Is.EqualTo(ReportReason.Scam));
            Assert.That(_sut.Note, Is.EqualTo("Kept note"));
        });
    }

    [Test]
    public async Task SubmitAsync_Api429RateLimited_ShowsLocalizedErrorAndPreservesInput()
    {
        _reportGateway.ReportRoomAsync(Arg.Any<string>(), Arg.Any<CreateReportRequest>(), Arg.Any<CancellationToken>())
            .Returns<ReportCreatedDto>(_ => throw new ApiException("too many", HttpStatusCode.TooManyRequests, ProblemCodes.RateLimited));

        await _sut.InitializeAsync();
        _sut.SelectReason(_sut.Reasons[0]);

        await _sut.SubmitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasSubmitError, Is.True);
            Assert.That(_sut.SubmitErrorMessage, Is.EqualTo("Too many requests, please try again shortly."));
        });
    }

    [Test]
    public async Task SubmitAsync_Api404RoomNotFound_ShowsLocalizedNotFoundError()
    {
        _reportGateway.ReportRoomAsync(Arg.Any<string>(), Arg.Any<CreateReportRequest>(), Arg.Any<CancellationToken>())
            .Returns<ReportCreatedDto>(_ => throw new ApiException("not found", HttpStatusCode.NotFound, ProblemCodes.RoomNotFound));

        await _sut.InitializeAsync();
        _sut.SelectReason(_sut.Reasons[0]);

        await _sut.SubmitAsync();

        Assert.That(_sut.SubmitErrorMessage, Is.EqualTo("Listing does not exist."));
    }

    [Test]
    public async Task SubmitAsync_NetworkError_ShowsLocalizedOfflineErrorAndPreservesInput()
    {
        _reportGateway.ReportRoomAsync(Arg.Any<string>(), Arg.Any<CreateReportRequest>(), Arg.Any<CancellationToken>())
            .Returns<ReportCreatedDto>(_ => throw new ApiException("offline", 0, ApiErrorCodes.NetworkError));

        await _sut.InitializeAsync();
        _sut.SelectReason(_sut.Reasons[1]);
        _sut.Note = "Offline draft";

        await _sut.SubmitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasSubmitError, Is.True);
            Assert.That(_sut.SubmitErrorMessage, Is.EqualTo("No internet connection."));
            Assert.That(_sut.Note, Is.EqualTo("Offline draft"));
        });
    }

    [Test]
    public async Task SubmitAsync_Api401Unauthorized_SwitchesToSignInPromptWithoutClearingInput()
    {
        _reportGateway.ReportRoomAsync(Arg.Any<string>(), Arg.Any<CreateReportRequest>(), Arg.Any<CancellationToken>())
            .Returns<ReportCreatedDto>(_ => throw new ApiException("expired", HttpStatusCode.Unauthorized, ProblemCodes.Unauthorized));

        await _sut.InitializeAsync();
        _sut.SelectReason(_sut.Reasons[1]);
        _sut.Note = "Do not lose this";

        await _sut.SubmitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsGuest, Is.True);
            Assert.That(_sut.IsFormVisible, Is.False);
            Assert.That(_sut.HasSubmitError, Is.False);
            Assert.That(_sut.SelectedReason, Is.EqualTo(ReportReason.IncorrectInformation));
            Assert.That(_sut.Note, Is.EqualTo("Do not lose this"));
        });
    }

    #endregion

    #region Bilingual Live Refresh (US15, BR-I18N-03) & Lifecycle

    [Test]
    public async Task CultureChange_ToVietnamese_UpdatesReasonLabelsNoteLabelErrorsAndConfirmationLive()
    {
        _reportGateway.ReportRoomAsync(Arg.Any<string>(), Arg.Any<CreateReportRequest>(), Arg.Any<CancellationToken>())
            .Returns<ReportCreatedDto>(_ => throw new ApiException("duplicate", HttpStatusCode.Conflict, ProblemCodes.AlreadyReported));

        await _sut.InitializeAsync();
        _sut.SelectReason(_sut.Reasons.Single(r => r.Reason == ReportReason.Other));
        await _sut.SubmitAsync(); // triggers inline NoteRequiredError
        Assert.That(_sut.NoteErrorMessage, Is.EqualTo("Please add a note explaining the issue."));

        _sut.Note = "Chi tiết";
        await _sut.SubmitAsync(); // triggers 409 ALREADY_REPORTED
        Assert.That(_sut.SubmitErrorMessage, Is.EqualTo("You have already reported this listing."));

        // Switch culture live to Vietnamese.
        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Reasons[0].Label, Is.EqualTo("Lừa đảo hoặc gian lận"));
            Assert.That(_sut.Reasons[5].Label, Is.EqualTo("Lý do khác"));
            Assert.That(_sut.NoteLabelText, Is.EqualTo("Ghi chú (bắt buộc)"));
            Assert.That(_sut.SubmitErrorMessage, Is.EqualTo("Bạn đã báo cáo tin đăng này."));
            Assert.That(_sut.SubmittedReasonText, Is.EqualTo("Lý do: Lý do khác"));
        });
    }

    [Test]
    public void AllReportResourceKeys_ExistInBothEnAndViResx()
    {
        string[] keys =
        [
            "Report_Title",
            "Report_Close_Description",
            "ReportReason_Scam",
            "ReportReason_IncorrectInformation",
            "ReportReason_AlreadyRented",
            "ReportReason_Duplicate",
            "ReportReason_InappropriateContent",
            "ReportReason_Other",
            "Report_NoteOptional",
            "Report_NoteRequired",
            "Report_NotePlaceholder",
            "Report_NoteRequiredError",
            "Report_NoteTooLongError",
            "Report_SendButton",
            "Report_ReviewPromise",
            "Report_Confirmation_Title",
            "Report_Confirmation_Message",
            "Report_Confirmation_ReasonLabel",
            "Report_Confirmation_Done",
            "Report_Guest_Title",
            "Report_Guest_Message",
            "Report_Guest_CreateAccount",
            "Report_InvalidRoom_Title",
            "Report_InvalidRoom_Message",
            "Report_OwnListing_Title",
            "Report_OwnListing_Message",
            "Report_Back"
        ];

        var en = new CultureInfo("en-US");
        var vi = new CultureInfo("vi-VN");

        Assert.Multiple(() =>
        {
            foreach (var key in keys)
            {
                var enVal = AppResources.GetString(key, en);
                var viVal = AppResources.GetString(key, vi);
                Assert.That(enVal, Is.Not.EqualTo($"[{key}]").And.Not.Empty, $"Missing EN key {key}");
                Assert.That(viVal, Is.Not.EqualTo($"[{key}]").And.Not.Empty, $"Missing VI key {key}");
            }
        });
    }

    [Test]
    public async Task Dispose_UnsubscribesFromCultureChanges()
    {
        await _sut.InitializeAsync();
        Assert.That(_sut.Reasons[0].Label, Is.EqualTo("Scam or fraud"));

        _sut.Dispose();
        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        // Label stays at its last value because the disposed PageModel no longer receives culture events.
        Assert.That(_sut.Reasons[0].Label, Is.EqualTo("Scam or fraud"));
    }

    [Test]
    public async Task Note_SetToNullByPlatformBinding_DoesNotThrowAndResetsLengthToZero()
    {
        await _sut.InitializeAsync();
        _sut.SelectReason(_sut.Reasons.Single(r => r.Reason == ReportReason.Other));
        _sut.Note = new string('a', 501);
        await _sut.SubmitAsync();
        Assert.That(_sut.HasNoteError, Is.True);

        Assert.DoesNotThrow(() => _sut.Note = null!);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.NoteLength, Is.EqualTo(0));
            Assert.That(_sut.NoteLengthText, Is.EqualTo("0 / 500"));
            Assert.That(_sut.IsNoteOverLimit, Is.False);
            Assert.That(_sut.HasNoteError, Is.False);
        });
    }

    [Test]
    public async Task SelectReason_UpdatesAccessibilityTextWithSelectedState_AndUpdatesOnCultureChange()
    {
        await _sut.InitializeAsync();
        var option = _sut.Reasons[1]; // IncorrectInformation
        Assert.That(option.AccessibilityText, Is.EqualTo("Incorrect information"));

        _sut.SelectReason(option);
        Assert.That(option.AccessibilityText, Is.EqualTo("Incorrect information, selected"));

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        Assert.That(option.AccessibilityText, Does.StartWith("Thông tin không chính xác,"));
    }

    [Test]
    public async Task PauseAndResumeCultureUpdates_DetachesWhileHiddenAndReattachesWhenReturning()
    {
        await _sut.InitializeAsync();
        _sut.PauseCultureUpdates();

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        Assert.That(_sut.Reasons[0].Label, Is.EqualTo("Scam or fraud"));

        _sut.ResumeCultureUpdates();
        Assert.That(_sut.Reasons[0].Label, Is.EqualTo("Lừa đảo hoặc gian lận"));
    }

    #endregion

    #region User Report Mode (US18 / T18.2, UC-19, BR-RPT-01..03, BR-RPT-06, BR-AUTH-07, US15)

    private ReportListingPageModel CreateUserModeVm(
        string userId = "landlord-1",
        string targetName = "Nguyễn Thị Hoa",
        string targetRole = "Landlord",
        string targetTypeParam = "User",
        string conversationId = "") =>
        new(_reportGateway, _sessionStore, _navigation)
        {
            TargetTypeParam = targetTypeParam,
            UserId = userId,
            TargetName = targetName,
            TargetRole = targetRole,
            ConversationId = conversationId
        };

    [Test]
    public async Task UserMode_InitializeAsync_ShowsUserScopedSixReasonsAndTargetSummary()
    {
        using var vm = CreateUserModeVm();

        await vm.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.TargetType, Is.EqualTo(ReportTargetType.User));
            Assert.That(vm.IsUserTarget, Is.True);
            Assert.That(vm.IsFormVisible, Is.True);
            Assert.That(vm.IsGuest, Is.False);
            Assert.That(vm.IsInvalidRoom, Is.False);
            Assert.That(vm.IsSelfReport, Is.False);
            Assert.That(vm.PageTitle, Is.EqualTo("Report this user"));
            Assert.That(vm.NotePlaceholderText, Is.EqualTo("Add details to help our team review this user..."));
            Assert.That(vm.HasTargetSummary, Is.True);
            Assert.That(vm.TargetDisplayName, Is.EqualTo("Nguyễn Thị Hoa"));
            Assert.That(vm.TargetInitials, Is.EqualTo("NH"));
            Assert.That(vm.TargetRoleText, Is.EqualTo("Landlord"));
            Assert.That(vm.TargetCardAccessibilityText, Is.EqualTo("Reporting Nguyễn Thị Hoa, Landlord"));
            Assert.That(vm.Reasons, Has.Count.EqualTo(6));
            Assert.That(vm.Reasons.Select(r => r.Reason).ToArray(), Is.EqualTo(new[]
            {
                ReportReason.Scam,
                ReportReason.Harassment,
                ReportReason.Spam,
                ReportReason.FakeProfile,
                ReportReason.InappropriateContent,
                ReportReason.Other
            }));
        });
    }

    [Test]
    public async Task UserMode_InitializeAsync_WithoutTargetName_HidesTargetSummaryCard()
    {
        using var vm = CreateUserModeVm(targetName: string.Empty, targetRole: string.Empty);

        await vm.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsUserTarget, Is.True);
            Assert.That(vm.HasTargetSummary, Is.False);
            Assert.That(vm.TargetRoleText, Is.EqualTo(string.Empty));
        });
    }

    [Test]
    public async Task UserMode_InitializeAsync_WithEmptyUserId_ShowsUserInvalidState()
    {
        using var vm = CreateUserModeVm(userId: "   ", targetName: string.Empty, targetRole: string.Empty);

        await vm.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsUserTarget, Is.True);
            Assert.That(vm.IsInvalidRoom, Is.True);
            Assert.That(vm.IsFormVisible, Is.False);
            Assert.That(vm.InvalidTargetTitle, Is.EqualTo("User unavailable"));
            Assert.That(vm.InvalidTargetMessage, Is.EqualTo("We could not identify the user to report. Please go back and try again."));
        });
    }

    [Test]
    public async Task UserMode_InitializeAsync_WhenTargetMatchesSignedInUser_ShowsSelfReportGuard()
    {
        using var vm = CreateUserModeVm(userId: "reporter-1");

        await vm.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSelfReport, Is.True);
            Assert.That(vm.IsFormVisible, Is.False);
            Assert.That(vm.CanSubmit, Is.False);
            Assert.That(vm.SelfReportTitleText, Is.EqualTo("Cannot report yourself"));
            Assert.That(vm.SelfReportMessageText, Is.EqualTo("You cannot submit a report against your own account."));
        });
    }

    [Test]
    public async Task UserMode_SubmitAsync_WhenTargetMatchesSignedInUser_BlocksGatewayCall()
    {
        _sessionStore.GetCachedUserProfileAsync(Arg.Any<CancellationToken>())
            .Returns((UserProfileDto?)null, new UserProfileDto(
                "landlord-1", "landlord@ictu.edu.vn", "Landlord", "Landlord", "Local", null, null, true, FixedCreatedAt));
        using var vm = CreateUserModeVm(userId: "landlord-1");

        await vm.InitializeAsync();
        vm.SelectReason(vm.Reasons.Single(r => r.Reason == ReportReason.Harassment));

        await vm.SubmitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSelfReport, Is.True);
            Assert.That(vm.IsSubmitted, Is.False);
            Assert.That(vm.IsFormVisible, Is.False);
        });
        await _reportGateway.DidNotReceiveWithAnyArgs().ReportUserAsync(default!, default!, default);
    }

    [Test]
    public async Task UserMode_GuestSignIn_PreservesUserReportReturnRoute()
    {
        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(false);
        _navigation.RequireSignInAsync(Arg.Any<string>()).Returns(false);
        using var vm = CreateUserModeVm(userId: "landlord-1", targetName: "Nguyễn Thị Hoa", targetRole: "Landlord");

        await vm.InitializeAsync();
        Assert.Multiple(() =>
        {
            Assert.That(vm.IsGuest, Is.True);
            Assert.That(vm.GuestTitleText, Is.EqualTo("Sign in to report this user"));
            Assert.That(vm.GuestMessageText, Does.Contain("moderation team"));
        });

        await vm.SignInAsync();

        var expectedRoute =
            $"//{AppRoutes.Explore}/{AppRoutes.UserReport}?targetType=User&userId=landlord-1&targetName={Uri.EscapeDataString("Nguyễn Thị Hoa")}&targetRole=Landlord";
        await _navigation.Received(1).GoBackAsync();
        await _navigation.Received(1).RequireSignInAsync(expectedRoute);
    }

    [Test]
    public async Task UserMode_SubmitAsync_OtherWithoutNote_ShowsInlineErrorAndSkipsGateway()
    {
        using var vm = CreateUserModeVm();
        await vm.InitializeAsync();
        vm.SelectReason(vm.Reasons.Single(r => r.Reason == ReportReason.Other));
        vm.Note = "   ";

        await vm.SubmitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasNoteError, Is.True);
            Assert.That(vm.NoteErrorMessage, Is.EqualTo("Please add a note explaining the issue."));
            Assert.That(vm.IsSubmitted, Is.False);
        });
        await _reportGateway.DidNotReceiveWithAnyArgs().ReportUserAsync(default!, default!, default);
    }

    [Test]
    public async Task UserMode_SubmitAsync_ValidReasonAndNote_CallsReportUserAndShowsConfirmation()
    {
        using var vm = CreateUserModeVm(userId: "  landlord-1  ");
        await vm.InitializeAsync();
        vm.SelectReason(vm.Reasons.Single(r => r.Reason == ReportReason.FakeProfile));
        vm.Note = "  Uses stolen photos  ";

        await vm.SubmitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSubmitted, Is.True);
            Assert.That(vm.IsFormVisible, Is.False);
            Assert.That(vm.CreatedReport?.Id, Is.EqualTo("rpt-user-001"));
            Assert.That(vm.SubmittedReasonText, Is.EqualTo("Reason: Fake or misleading profile"));
        });
        await _reportGateway.Received(1).ReportUserAsync(
            "landlord-1",
            Arg.Is<CreateReportRequest>(r => r.Reason == ReportReason.FakeProfile && r.Note == "Uses stolen photos" && r.ConversationId == null),
            Arg.Any<CancellationToken>());
        await _reportGateway.DidNotReceiveWithAnyArgs().ReportRoomAsync(default!, default!, default);
    }

    [Test]
    public async Task UserMode_WithConversationId_ShowsChatContextNoticeForwardsIdAndReLocalizes()
    {
        using var vm = CreateUserModeVm(userId: "landlord-1", conversationId: "  conv-88  ");
        await vm.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasChatContext, Is.True);
            Assert.That(vm.ChatContextNoticeText, Is.EqualTo(AppResources.GetString("ReportUser_ChatContextNotice")));
        });

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        Assert.That(vm.ChatContextNoticeText, Does.Contain("10 tin nhắn gần nhất"));

        vm.SelectReason(vm.Reasons.Single(r => r.Reason == ReportReason.Harassment));
        vm.Note = "Threatening chat messages";
        await vm.SubmitAsync();

        await _reportGateway.Received(1).ReportUserAsync(
            "landlord-1",
            Arg.Is<CreateReportRequest>(r =>
                r.Reason == ReportReason.Harassment
                && r.Note == "Threatening chat messages"
                && r.ConversationId == "conv-88"),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task UserMode_GuestSignInWithConversationId_PreservesConversationIdInReturnRoute()
    {
        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(false);
        _navigation.RequireSignInAsync(Arg.Any<string>()).Returns(false);
        using var vm = CreateUserModeVm(userId: "landlord-1", targetName: "Nguyễn Thị Hoa", targetRole: "Landlord", conversationId: "conv-55");

        await vm.InitializeAsync();
        await vm.SignInAsync();

        var expectedRoute =
            $"//{AppRoutes.Explore}/{AppRoutes.UserReport}?targetType=User&userId=landlord-1&targetName={Uri.EscapeDataString("Nguyễn Thị Hoa")}&targetRole=Landlord&conversationId=conv-55";
        await _navigation.Received(1).RequireSignInAsync(expectedRoute);
    }

    [Test]
    public async Task ListingMode_WithStaleConversationId_HidesChatNoticeAndNeverSendsConversationId()
    {
        _sut.ConversationId = "conv-should-be-ignored";
        await _sut.InitializeAsync();
        _sut.SelectReason(_sut.Reasons[0]);

        Assert.That(_sut.HasChatContext, Is.False);

        await _sut.SubmitAsync();

        await _reportGateway.Received(1).ReportRoomAsync(
            "room-123",
            Arg.Is<CreateReportRequest>(r => r.ConversationId == null),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task UserMode_SubmitAsync_Api409AlreadyReported_ShowsUserSpecificErrorAndReLocalizesOnCultureSwitch()
    {
        _reportGateway.ReportUserAsync(Arg.Any<string>(), Arg.Any<CreateReportRequest>(), Arg.Any<CancellationToken>())
            .Returns<ReportCreatedDto>(_ => throw new ApiException("duplicate", HttpStatusCode.Conflict, ProblemCodes.AlreadyReported));
        using var vm = CreateUserModeVm();
        await vm.InitializeAsync();
        vm.SelectReason(vm.Reasons.Single(r => r.Reason == ReportReason.Spam));

        await vm.SubmitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasSubmitError, Is.True);
            Assert.That(vm.SubmitErrorMessage, Is.EqualTo("You have already reported this user."));
            Assert.That(vm.IsSubmitted, Is.False);
        });

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        Assert.That(vm.SubmitErrorMessage, Is.EqualTo("Bạn đã báo cáo người dùng này."));
    }

    [Test]
    public async Task UserMode_SubmitAsync_Api404NotFound_ShowsUserNotFoundErrorAndReLocalizesOnCultureSwitch()
    {
        _reportGateway.ReportUserAsync(Arg.Any<string>(), Arg.Any<CreateReportRequest>(), Arg.Any<CancellationToken>())
            .Returns<ReportCreatedDto>(_ => throw new ApiException("missing", HttpStatusCode.NotFound, ProblemCodes.NotFound));
        using var vm = CreateUserModeVm();
        await vm.InitializeAsync();
        vm.SelectReason(vm.Reasons.Single(r => r.Reason == ReportReason.Harassment));

        await vm.SubmitAsync();

        Assert.That(vm.SubmitErrorMessage, Is.EqualTo("This user account could not be found."));

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        Assert.That(vm.SubmitErrorMessage, Is.EqualTo("Không tìm thấy tài khoản người dùng này."));
    }

    [Test]
    public async Task UserMode_SubmitAsync_Api429And401AndNetwork_HandledCleanly()
    {
        _reportGateway.ReportUserAsync(Arg.Any<string>(), Arg.Any<CreateReportRequest>(), Arg.Any<CancellationToken>())
            .Returns<ReportCreatedDto>(_ => throw new ApiException("limit", HttpStatusCode.TooManyRequests, ProblemCodes.RateLimited));
        using var vm = CreateUserModeVm();
        await vm.InitializeAsync();
        vm.SelectReason(vm.Reasons.Single(r => r.Reason == ReportReason.Scam));
        vm.Note = "Repeated scam messages";

        await vm.SubmitAsync();
        Assert.That(vm.SubmitErrorMessage, Is.EqualTo(AppResources.GetString("Error_RATE_LIMITED")));

        _reportGateway.ReportUserAsync(Arg.Any<string>(), Arg.Any<CreateReportRequest>(), Arg.Any<CancellationToken>())
            .Returns<ReportCreatedDto>(_ => throw new ApiException("expired", HttpStatusCode.Unauthorized, ProblemCodes.InvalidToken));
        await vm.SubmitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsGuest, Is.True);
            Assert.That(vm.SelectedReason, Is.EqualTo(ReportReason.Scam));
            Assert.That(vm.Note, Is.EqualTo("Repeated scam messages"));
            Assert.That(vm.HasSubmitError, Is.False);
        });
    }

    [Test]
    public async Task UserMode_CultureSwitchToVietnamese_UpdatesTitleReasonsRoleAndSelfReportCopy()
    {
        using var vm = CreateUserModeVm(targetName: "Trần Minh", targetRole: "Student");
        await vm.InitializeAsync();

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(vm.PageTitle, Is.EqualTo("Báo cáo người dùng này"));
            Assert.That(vm.TargetRoleText, Is.EqualTo("Sinh viên"));
            Assert.That(vm.TargetCardAccessibilityText, Is.EqualTo("Đang báo cáo Trần Minh, Sinh viên"));
            Assert.That(vm.NotePlaceholderText, Is.EqualTo("Thêm chi tiết để đội ngũ kiểm duyệt dễ xem xét tài khoản này..."));
            Assert.That(vm.Reasons.Single(r => r.Reason == ReportReason.Harassment).Label, Is.EqualTo("Quấy rối hoặc hành vi xúc phạm"));
            Assert.That(vm.Reasons.Single(r => r.Reason == ReportReason.Spam).Label, Is.EqualTo("Spam hoặc tin nhắn rác"));
            Assert.That(vm.Reasons.Single(r => r.Reason == ReportReason.FakeProfile).Label, Is.EqualTo("Tài khoản giả mạo hoặc sai lệch"));
            Assert.That(vm.SelfReportTitleText, Is.EqualTo("Không thể tự báo cáo"));
        });
    }

    [Test]
    public async Task ViewMyReportsCommand_NavigatesToMyReportsWithCreatedReportId()
    {
        await _sut.InitializeAsync();
        _sut.SelectReason(_sut.Reasons[0]);
        _reportGateway.ReportRoomAsync(Arg.Any<string>(), Arg.Any<CreateReportRequest>(), Arg.Any<CancellationToken>())
            .Returns(new ReportCreatedDto("rep-777", ReportStatus.Open, DateTime.UtcNow));

        await _sut.SubmitAsync();
        await _sut.ViewMyReportsCommand.ExecuteAsync(null);

        await _navigation.Received(1).GoToAsync("my-reports?reportId=rep-777");
    }

    [Test]
    public async Task ListingMode_InitializeAsync_WhenSignedInAsOwnLandlord_ShowsOwnListingGuardAndUpdatesOnCultureSwitch()
    {
        _sut.LandlordId = "reporter-1";

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsSelfReport, Is.True);
            Assert.That(_sut.IsFormVisible, Is.False);
            Assert.That(_sut.CanSubmit, Is.False);
            Assert.That(_sut.SelfReportTitleText, Is.EqualTo("Cannot report your own listing"));
            Assert.That(_sut.SelfReportMessageText, Is.EqualTo("You cannot submit a report against your own listing."));
        });

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        Assert.Multiple(() =>
        {
            Assert.That(_sut.SelfReportTitleText, Is.EqualTo("Không thể tự báo cáo tin đăng"));
            Assert.That(_sut.SelfReportMessageText, Is.EqualTo("Bạn không thể gửi báo cáo đối với tin đăng của chính mình."));
        });
    }

    [Test]
    public async Task ListingMode_GuestSignInWithLandlordId_PreservesLandlordIdInReturnRoute()
    {
        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(false);
        _navigation.RequireSignInAsync(Arg.Any<string>()).Returns(false);
        _sut.LandlordId = "landlord-99";
        await _sut.InitializeAsync();

        await _sut.SignInAsync();

        await _navigation.Received(1).GoBackAsync();
        await _navigation.Received(1).RequireSignInAsync("//explore/report?roomId=room-123&landlordId=landlord-99");
    }

    [Test]
    public async Task ListingMode_SubmitAsync_WhenSessionBecomesOwnLandlord_BlocksGatewayCall()
    {
        _sessionStore.GetCachedUserProfileAsync(Arg.Any<CancellationToken>())
            .Returns((UserProfileDto?)null, new UserProfileDto(
                "landlord-own", "landlord@ictu.edu.vn", "Owner", "Landlord", "Local", null, null, true, FixedCreatedAt));
        _sut.LandlordId = "landlord-own";

        await _sut.InitializeAsync();
        _sut.SelectReason(_sut.Reasons[0]);

        await _sut.SubmitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsSelfReport, Is.True);
            Assert.That(_sut.IsFormVisible, Is.False);
            Assert.That(_sut.IsSubmitted, Is.False);
        });
        await _reportGateway.DidNotReceiveWithAnyArgs().ReportRoomAsync(default!, default!, default);
    }

    [Test]
    public async Task SignInAsync_After401WithDraftStore_RestoresReasonAndNoteOnFreshPageModel()
    {
        var draftStore = new RoomToRentRadar.PageModels.Base.ReportDraftStore();
        _navigation.RequireSignInAsync(Arg.Any<string>()).Returns(false);
        _reportGateway.ReportRoomAsync(Arg.Any<string>(), Arg.Any<CreateReportRequest>(), Arg.Any<CancellationToken>())
            .Returns<ReportCreatedDto>(_ => throw new ApiException("expired", HttpStatusCode.Unauthorized, ProblemCodes.Unauthorized));

        using var firstVm = new ReportListingPageModel(_reportGateway, _sessionStore, _navigation, draftStore)
        {
            RoomId = "room-draft-1",
            LandlordId = "landlord-1"
        };

        await firstVm.InitializeAsync();
        firstVm.SelectReason(firstVm.Reasons.Single(r => r.Reason == ReportReason.IncorrectInformation));
        firstVm.Note = "Rent changed after call";
        await firstVm.SubmitAsync();
        Assert.That(firstVm.IsGuest, Is.True);

        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(false);
        await firstVm.SignInAsync();

        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(true);
        using var restoredVm = new ReportListingPageModel(_reportGateway, _sessionStore, _navigation, draftStore)
        {
            RoomId = "room-draft-1",
            LandlordId = "landlord-1"
        };
        await restoredVm.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(restoredVm.SelectedReason, Is.EqualTo(ReportReason.IncorrectInformation));
            Assert.That(restoredVm.Reasons.Single(r => r.Reason == ReportReason.IncorrectInformation).IsSelected, Is.True);
            Assert.That(restoredVm.Note, Is.EqualTo("Rent changed after call"));
            Assert.That(restoredVm.CanSubmit, Is.True);
        });

        // Consumed once; a subsequent fresh visit starts clean.
        using var thirdVm = new ReportListingPageModel(_reportGateway, _sessionStore, _navigation, draftStore)
        {
            RoomId = "room-draft-1",
            LandlordId = "landlord-1"
        };
        await thirdVm.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(thirdVm.SelectedReason, Is.Null);
            Assert.That(thirdVm.Note, Is.Empty);
        });
    }

    [Test]
    public async Task SignInAsync_After401WhenSessionProfileCleared_RestoresForSameAccountA()
    {
        var draftStore = new RoomToRentRadar.PageModels.Base.ReportDraftStore();
        var userA = new UserProfileDto(
            "student-a", "a@ictu.edu.vn", "Student A", "Student", "Local", null, null, true, FixedCreatedAt);

        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(true);
        _sessionStore.GetCachedUserProfileAsync(Arg.Any<CancellationToken>()).Returns(userA);
        _navigation.RequireSignInAsync(Arg.Any<string>()).Returns(false);
        _reportGateway.ReportRoomAsync(Arg.Any<string>(), Arg.Any<CreateReportRequest>(), Arg.Any<CancellationToken>())
            .Returns<ReportCreatedDto>(_ =>
            {
                // Real TokenRefreshCoordinator clears session on definitive 401 before the exception reaches the PageModel.
                _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(false);
                _sessionStore.GetCachedUserProfileAsync(Arg.Any<CancellationToken>()).Returns((UserProfileDto?)null);
                throw new ApiException("expired", HttpStatusCode.Unauthorized, ProblemCodes.Unauthorized);
            });

        using var vmA = new ReportListingPageModel(_reportGateway, _sessionStore, _navigation, draftStore)
        {
            RoomId = "room-401-a",
            LandlordId = "landlord-1"
        };

        await vmA.InitializeAsync();
        vmA.SelectReason(vmA.Reasons.Single(r => r.Reason == ReportReason.Scam));
        vmA.Note = "Private note written by A";
        await vmA.SubmitAsync();
        Assert.That(vmA.IsGuest, Is.True);

        // Even though cached profile is now null after 401, vmA captured student-a before session loss.
        await vmA.SignInAsync();

        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(true);
        _sessionStore.GetCachedUserProfileAsync(Arg.Any<CancellationToken>()).Returns(userA);
        using var restoredVmA = new ReportListingPageModel(_reportGateway, _sessionStore, _navigation, draftStore)
        {
            RoomId = "room-401-a",
            LandlordId = "landlord-1"
        };
        await restoredVmA.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(restoredVmA.SelectedReason, Is.EqualTo(ReportReason.Scam));
            Assert.That(restoredVmA.Reasons.Single(r => r.Reason == ReportReason.Scam).IsSelected, Is.True);
            Assert.That(restoredVmA.Note, Is.EqualTo("Private note written by A"));
            Assert.That(restoredVmA.CanSubmit, Is.True);
        });
    }

    [Test]
    public async Task SignInAsync_After401WhenDifferentAccountBSignsIn_DoesNotLeakDraftAndPurgesStoredDraft()
    {
        var draftStore = new RoomToRentRadar.PageModels.Base.ReportDraftStore();
        var userA = new UserProfileDto(
            "student-a", "a@ictu.edu.vn", "Student A", "Student", "Local", null, null, true, FixedCreatedAt);
        var userB = new UserProfileDto(
            "student-b", "b@ictu.edu.vn", "Student B", "Student", "Local", null, null, true, FixedCreatedAt);

        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(true);
        _sessionStore.GetCachedUserProfileAsync(Arg.Any<CancellationToken>()).Returns(userA);
        _navigation.RequireSignInAsync(Arg.Any<string>()).Returns(false);
        _reportGateway.ReportRoomAsync(Arg.Any<string>(), Arg.Any<CreateReportRequest>(), Arg.Any<CancellationToken>())
            .Returns<ReportCreatedDto>(_ =>
            {
                _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(false);
                _sessionStore.GetCachedUserProfileAsync(Arg.Any<CancellationToken>()).Returns((UserProfileDto?)null);
                throw new ApiException("expired", HttpStatusCode.Unauthorized, ProblemCodes.Unauthorized);
            });

        using var vmA = new ReportListingPageModel(_reportGateway, _sessionStore, _navigation, draftStore)
        {
            RoomId = "room-401-b",
            LandlordId = "landlord-1"
        };
        await vmA.InitializeAsync();
        vmA.SelectReason(vmA.Reasons.Single(r => r.Reason == ReportReason.IncorrectInformation));
        vmA.Note = "Confidential note from student A";
        await vmA.SubmitAsync();
        await vmA.SignInAsync();

        // Account B signs in on the shared device and lands on the same room report screen.
        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(true);
        _sessionStore.GetCachedUserProfileAsync(Arg.Any<CancellationToken>()).Returns(userB);
        using var vmB = new ReportListingPageModel(_reportGateway, _sessionStore, _navigation, draftStore)
        {
            RoomId = "room-401-b",
            LandlordId = "landlord-1"
        };
        await vmB.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vmB.IsFormVisible, Is.True);
            Assert.That(vmB.SelectedReason, Is.Null);
            Assert.That(vmB.Reasons.All(r => !r.IsSelected), Is.True);
            Assert.That(vmB.Note, Is.Empty);
            Assert.That(vmB.CanSubmit, Is.False);
        });

        // Account switch purged A's draft; even if A signs back in later, nothing remains in the store.
        _sessionStore.GetCachedUserProfileAsync(Arg.Any<CancellationToken>()).Returns(userA);
        using var vmALater = new ReportListingPageModel(_reportGateway, _sessionStore, _navigation, draftStore)
        {
            RoomId = "room-401-b",
            LandlordId = "landlord-1"
        };
        await vmALater.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vmALater.SelectedReason, Is.Null);
            Assert.That(vmALater.Note, Is.Empty);
        });
    }

    [Test]
    public async Task SignInAsync_After401WhenSameVmReusedByDifferentAccountB_ClearsInMemoryInputs()
    {
        var draftStore = new RoomToRentRadar.PageModels.Base.ReportDraftStore();
        var userA = new UserProfileDto(
            "student-a", "a@ictu.edu.vn", "Student A", "Student", "Local", null, null, true, FixedCreatedAt);
        var userB = new UserProfileDto(
            "student-b", "b@ictu.edu.vn", "Student B", "Student", "Local", null, null, true, FixedCreatedAt);

        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(true);
        _sessionStore.GetCachedUserProfileAsync(Arg.Any<CancellationToken>()).Returns(userA);
        _reportGateway.ReportRoomAsync(Arg.Any<string>(), Arg.Any<CreateReportRequest>(), Arg.Any<CancellationToken>())
            .Returns<ReportCreatedDto>(_ =>
            {
                _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(false);
                _sessionStore.GetCachedUserProfileAsync(Arg.Any<CancellationToken>()).Returns((UserProfileDto?)null);
                throw new ApiException("expired", HttpStatusCode.Unauthorized, ProblemCodes.Unauthorized);
            });
        _navigation.RequireSignInAsync(Arg.Any<string>()).Returns(_ =>
        {
            _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(true);
            _sessionStore.GetCachedUserProfileAsync(Arg.Any<CancellationToken>()).Returns(userB);
            return Task.FromResult(true);
        });

        using var sharedVm = new ReportListingPageModel(_reportGateway, _sessionStore, _navigation, draftStore)
        {
            RoomId = "room-reused-vm",
            LandlordId = "landlord-1"
        };
        await sharedVm.InitializeAsync();
        sharedVm.SelectReason(sharedVm.Reasons.Single(r => r.Reason == ReportReason.Scam));
        sharedVm.Note = "Secret note from A on reused VM";
        await sharedVm.SubmitAsync();

        await sharedVm.SignInAsync();

        Assert.Multiple(() =>
        {
            Assert.That(sharedVm.IsGuest, Is.False);
            Assert.That(sharedVm.IsFormVisible, Is.True);
            Assert.That(sharedVm.SelectedReason, Is.Null);
            Assert.That(sharedVm.Reasons.All(r => !r.IsSelected), Is.True);
            Assert.That(sharedVm.Note, Is.Empty);
            Assert.That(sharedVm.CanSubmit, Is.False);
            Assert.That(draftStore.TryConsume("student-a", ReportTargetType.Listing, "room-reused-vm", out _), Is.False);
        });
    }

    [Test]
    public void ReportDraftStore_TryConsumeWithDifferentUser_ReturnsFalseAndPurgesPendingDraft()
    {
        var draftStore = new RoomToRentRadar.PageModels.Base.ReportDraftStore();
        draftStore.Save(new RoomToRentRadar.PageModels.Base.ReportDraft(
            "user-a", ReportTargetType.Listing, "room-123", ReportReason.Scam, "Sensitive note"));

        Assert.Multiple(() =>
        {
            Assert.That(draftStore.TryConsume("user-b", ReportTargetType.Listing, "room-123", out var leaked), Is.False);
            Assert.That(leaked, Is.Null);
            Assert.That(draftStore.TryConsume("user-a", ReportTargetType.Listing, "room-123", out var afterSwitch), Is.False);
            Assert.That(afterSwitch, Is.Null);
        });
    }

    [Test]
    public void ReportDraftStore_ClearForOtherUser_KeepsForSameUserAndClearsForDifferentOrNullUser()
    {
        var draftStore = new RoomToRentRadar.PageModels.Base.ReportDraftStore();
        draftStore.Save(new RoomToRentRadar.PageModels.Base.ReportDraft(
            "user-a", ReportTargetType.Listing, "room-123", ReportReason.Scam, "Keep for A"));

        draftStore.ClearForOtherUser("user-a");
        Assert.That(draftStore.TryConsume("user-a", ReportTargetType.Listing, "room-123", out var kept), Is.True);
        Assert.That(kept?.Note, Is.EqualTo("Keep for A"));

        draftStore.Save(new RoomToRentRadar.PageModels.Base.ReportDraft(
            "user-a", ReportTargetType.Listing, "room-123", ReportReason.Scam, "Purge for B"));
        draftStore.ClearForOtherUser("user-b");
        Assert.That(draftStore.TryConsume("user-a", ReportTargetType.Listing, "room-123", out _), Is.False);
    }

    [Test]
    public async Task LoginPageModel_WhenDifferentUserSignsIn_PurgesPendingReportDraft()
    {
        var draftStore = new RoomToRentRadar.PageModels.Base.ReportDraftStore();
        draftStore.Save(new RoomToRentRadar.PageModels.Base.ReportDraft(
            "user-a", ReportTargetType.Listing, "room-123", ReportReason.Scam, "Account A draft"));

        var authGateway = Substitute.For<IAuthGateway>();
        var sessionStore = Substitute.For<ISessionStore>();
        var navigation = Substitute.For<INavigationService>();
        var userB = new UserProfileDto(
            "user-b", "b@ictu.edu.vn", "Student B", "Student", "Local", null, null, true, FixedCreatedAt);
        authGateway.LoginAsync(Arg.Any<RoomToRentRadar.Ports.Contracts.Requests.Auth.LoginRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AuthTokensDto(
                AccessToken: "tok-b",
                RefreshToken: "ref-b",
                AccessTokenExpiresAtUtc: FixedCreatedAt.AddHours(1),
                RefreshTokenExpiresAtUtc: FixedCreatedAt.AddDays(7),
                User: userB));
        sessionStore.SaveSessionAsync(Arg.Any<AuthTokensDto>(), Arg.Any<CancellationToken>()).Returns(true);

        var loginVm = new LoginPageModel(authGateway, sessionStore, navigation, reportDraftStore: draftStore)
        {
            Email = "b@ictu.edu.vn",
            Password = "Password123!"
        };

        await loginVm.LoginCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(draftStore.TryConsume("user-b", ReportTargetType.Listing, "room-123", out _), Is.False);
            Assert.That(draftStore.TryConsume("user-a", ReportTargetType.Listing, "room-123", out _), Is.False);
        });
    }

    [Test]
    public async Task AccountPageModel_SignOut_ClearsPendingReportDraft()
    {
        var draftStore = new RoomToRentRadar.PageModels.Base.ReportDraftStore();
        draftStore.Save(new RoomToRentRadar.PageModels.Base.ReportDraft(
            "user-a", ReportTargetType.Listing, "room-123", ReportReason.Scam, "Account A draft"));

        var authGateway = Substitute.For<IAuthGateway>();
        var sessionStore = Substitute.For<ISessionStore>();
        var navigation = Substitute.For<INavigationService>();
        var accountVm = new AccountPageModel(authGateway, sessionStore, navigation, reportDraftStore: draftStore);

        await accountVm.SignOutCommand.ExecuteAsync(null);

        Assert.That(draftStore.TryConsume("user-a", ReportTargetType.Listing, "room-123", out _), Is.False);
    }

    [Test]
    public async Task CloseAsync_ClearsPendingDraftFromStore()
    {
        var draftStore = new RoomToRentRadar.PageModels.Base.ReportDraftStore();
        draftStore.Save(new RoomToRentRadar.PageModels.Base.ReportDraft(
            "reporter-1", ReportTargetType.Listing, "room-123", ReportReason.Scam, "Old draft"));

        using var vm = new ReportListingPageModel(_reportGateway, _sessionStore, _navigation, draftStore)
        {
            RoomId = "room-123"
        };

        await vm.CloseAsync();

        Assert.That(draftStore.TryConsume("reporter-1", ReportTargetType.Listing, "room-123", out _), Is.False);
    }

    #endregion
}
