using System.Globalization;
using System.Net;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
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
}
