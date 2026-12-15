using System.Globalization;
using System.Net;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Device.Core;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.PageModels;

/// <summary>
/// T12.3 / US12 — Unit tests for <see cref="AdminReportDetailPageModel"/> (SCR-ADM-03, UC-42, BR-RPT-04..05, US15).
/// </summary>
[TestFixture]
public class AdminReportDetailPageModelTests
{
    private static readonly DateTime FixedNowUtc = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);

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

        _adminGateway.ListReportsAsync(ReportStatus.Open, Arg.Any<int>(), Arg.Any<int>(), Arg.Any<ReportTargetType?>(), Arg.Any<ReportReason?>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ReportDto>(CreateSampleReports(), 1, 50, 3));

        _adminGateway.GetModerationRoomAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(CreateSampleModerationRoom());

        _adminGateway.ResolveReportAsync(Arg.Any<string>(), Arg.Any<ResolveReportRequest>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(call => new ReportDto(
                call.ArgAt<string>(0),
                "room-1",
                "Cheap room near ICTU",
                ListingStatus.Suspended,
                "u-1",
                "Lê Minh",
                ReportReason.Scam,
                "Landlord asked me to transfer the deposit before visiting.",
                ReportStatus.ActionTaken,
                true,
                FixedNowUtc.AddHours(-2),
                FixedNowUtc,
                call.ArgAt<ResolveReportRequest>(1).Note,
                ReportTargetType.Listing,
                null,
                null,
                null,
                call.ArgAt<ResolveReportRequest>(1).Action,
                null,
                2));

        _sut = new AdminReportDetailPageModel(_adminGateway, _sessionStore, _navigation, () => FixedNowUtc, _deviceActions)
        {
            RoomId = "room-1",
            ReportId = "rpt-1"
        };
    }

    [TearDown]
    public void TearDown()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
    }

    #region Initialization & States

    [Test]
    public async Task InitializeAsync_WithHighPriorityReports_PopulatesSummaryAndReports()
    {
        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.HasContent, Is.True);
            Assert.That(_sut.IsHighPriority, Is.True);
            Assert.That(_sut.HeaderTitle, Is.EqualTo("Report · high priority"));
            Assert.That(_sut.RoomTitle, Is.EqualTo("Cheap room near ICTU"));
            Assert.That(_sut.RoomMetaLine, Is.EqualTo("900k/mo · Live · Trần Văn Nam"));
            Assert.That(_sut.OpenReportsSummary, Is.EqualTo("3 open reports · 3 × Scam or fraud"));
            Assert.That(_sut.ThumbnailUrl, Is.EqualTo("https://cdn.example/thumb.jpg"));
            Assert.That(_sut.Reports, Has.Count.EqualTo(3));
            Assert.That(_sut.Reports[0].RelativeTimeText, Is.EqualTo("2 h ago"));
            Assert.That(_sut.Reports[0].ReporterDisplayText, Is.EqualTo("by Lê Minh"));
            Assert.That(_sut.Reports[2].RelativeTimeText, Is.EqualTo("Yesterday"));
            Assert.That(_sut.CanSubmit, Is.False);
        });
    }

    [Test]
    public async Task InitializeAsync_WhenModerationRoomUnavailable_FallsBackToReportMetadata()
    {
        _adminGateway.GetModerationRoomAsync("room-1", Arg.Any<CancellationToken>())
            .Returns<ModerationRoomDto>(_ => throw new NotImplementedException("Pending T08.4"));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.RoomTitle, Is.EqualTo("Cheap room near ICTU"));
            Assert.That(_sut.RoomMetaLine, Is.EqualTo("Live"));
            Assert.That(_sut.ThumbnailUrl, Is.Null);
            Assert.That(_sut.Reports, Has.Count.EqualTo(3));
        });
    }

    [Test]
    public async Task InitializeAsync_WhenNoOpenReportsMatch_SetsEmptyState()
    {
        _adminGateway.ListReportsAsync(ReportStatus.Open, Arg.Any<int>(), Arg.Any<int>(), Arg.Any<ReportTargetType?>(), Arg.Any<ReportReason?>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ReportDto>([], 1, 50, 0));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Empty));
            Assert.That(_sut.HasContent, Is.False);
            Assert.That(_sut.Reports, Is.Empty);
            Assert.That(_sut.CanSubmit, Is.False);
        });
    }

    [Test]
    public async Task InitializeAsync_WhenRoomIdAndReportIdMissing_SetsErrorState()
    {
        _sut.RoomId = string.Empty;
        _sut.ReportId = string.Empty;

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Error));
            Assert.That(_sut.HasContent, Is.False);
            Assert.That(_sut.ErrorMessage, Is.Not.Empty);
        });
    }

    [Test]
    public async Task InitializeAsync_WhenNetworkError_SetsErrorAndOfflineAndRetryRecovers()
    {
        _adminGateway.ListReportsAsync(ReportStatus.Open, Arg.Any<int>(), Arg.Any<int>(), Arg.Any<ReportTargetType?>(), Arg.Any<ReportReason?>(), Arg.Any<CancellationToken>())
            .Returns<PagedResult<ReportDto>>(_ => throw new ApiException("offline", 0, ApiErrorCodes.NetworkError));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Error));
            Assert.That(_sut.IsOffline, Is.True);
        });

        _adminGateway.ListReportsAsync(ReportStatus.Open, Arg.Any<int>(), Arg.Any<int>(), Arg.Any<ReportTargetType?>(), Arg.Any<ReportReason?>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ReportDto>(CreateSampleReports(), 1, 50, 3));

        await _sut.RetryCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.IsOffline, Is.False);
            Assert.That(_sut.Reports, Has.Count.EqualTo(3));
        });
    }

    #endregion

    #region Resolution Selection & Validation (BR-RPT-04)

    [Test]
    public async Task SelectDismiss_AfterTakeActionWithSuspend_ResetsSuspendListingToFalse()
    {
        await _sut.InitializeAsync();

        _sut.SelectTakeActionCommand.Execute(null);
        _sut.ToggleSuspendListingCommand.Execute(null);
        Assert.That(_sut.SuspendListing, Is.True);

        _sut.SelectDismissCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsDismissSelected, Is.True);
            Assert.That(_sut.IsTakeActionSelected, Is.False);
            Assert.That(_sut.SuspendListing, Is.False);
        });
    }

    [Test]
    public async Task ToggleSuspendListing_WhenDismissSelected_RemainsFalse()
    {
        await _sut.InitializeAsync();
        _sut.SelectDismissCommand.Execute(null);

        _sut.ToggleSuspendListingCommand.Execute(null);

        Assert.That(_sut.SuspendListing, Is.False);
    }

    [Test]
    public async Task ResolveReportCommand_WhenNoteEmpty_SetsRequiredErrorAndDoesNotCallGateway()
    {
        await _sut.InitializeAsync();
        _sut.SelectTakeActionCommand.Execute(null);
        _sut.ResolutionNote = "   ";

        await _sut.ResolveReportCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasNoteError, Is.True);
            Assert.That(_sut.NoteErrorMessage, Is.EqualTo(AppResources.GetString("AdminReport_Note_RequiredError")));
            Assert.That(_sut.CanSubmit, Is.False);
        });

        await _adminGateway.DidNotReceive().ResolveReportAsync(
            Arg.Any<string>(),
            Arg.Any<ResolveReportRequest>(),
            Arg.Any<long>(),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ResolutionNote_WhenExceeds500Chars_DisablesSubmitAndShowsLengthError()
    {
        await _sut.InitializeAsync();
        _sut.SelectDismissCommand.Execute(null);
        _sut.ResolutionNote = new string('a', 501);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsNoteOverLimit, Is.True);
            Assert.That(_sut.HasNoteError, Is.True);
            Assert.That(_sut.NoteErrorMessage, Is.EqualTo(AppResources.GetString("AdminReport_Note_TooLongError")));
            Assert.That(_sut.CanSubmit, Is.False);
        });
    }

    #endregion

    #region Submit & Error Handling

    [Test]
    public async Task ResolveReportCommand_WithTakeActionAndSuspend_SendsRequestAndNavigatesBack()
    {
        await _sut.InitializeAsync();
        _sut.SelectTakeActionCommand.Execute(null);
        _sut.ToggleSuspendListingCommand.Execute(null);
        _sut.ResolutionNote = "  Landlord asked for a deposit before any visit.  ";

        Assert.That(_sut.CanSubmit, Is.True);

        await _sut.ResolveReportCommand.ExecuteAsync(null);

        await _adminGateway.Received(1).ResolveReportAsync(
            "rpt-1",
            Arg.Is<ResolveReportRequest>(r =>
                r.Resolution == ReportResolution.ActionTaken &&
                r.Action == ReportEnforcementAction.SuspendListing &&
                r.Note == "Landlord asked for a deposit before any visit."),
            1,
            Arg.Any<CancellationToken>());

        await _navigation.Received(1).GoBackAsync();
        Assert.That(_sut.IsSubmitting, Is.False);
    }

    [Test]
    public async Task ResolveReportCommand_WithDismiss_SendsDismissedAndSuspendFalse()
    {
        await _sut.InitializeAsync();
        _sut.SelectDismissCommand.Execute(null);
        _sut.ResolutionNote = "Verified by phone call.";

        await _sut.ResolveReportCommand.ExecuteAsync(null);

        await _adminGateway.Received(1).ResolveReportAsync(
            "rpt-1",
            Arg.Is<ResolveReportRequest>(r =>
                r.Resolution == ReportResolution.Dismissed &&
                r.Action == null &&
                r.Note == "Verified by phone call."),
            1,
            Arg.Any<CancellationToken>());

        await _navigation.Received(1).GoBackAsync();
    }

    [Test]
    public async Task ResolveReportCommand_WhenConcurrencyConflict_ShowsLocalizedErrorWithoutNavigating()
    {
        await _sut.InitializeAsync();
        _sut.SelectDismissCommand.Execute(null);
        _sut.ResolutionNote = "Already handled.";

        _adminGateway.ResolveReportAsync(Arg.Any<string>(), Arg.Any<ResolveReportRequest>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns<ReportDto>(_ => throw new ApiException("Conflict", HttpStatusCode.Conflict, ProblemCodes.ConcurrencyConflict));

        await _sut.ResolveReportCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasSubmitError, Is.True);
            Assert.That(_sut.SubmitErrorMessage, Is.EqualTo(AppResources.GetString("Error_CONCURRENCY_CONFLICT")));
            Assert.That(_sut.IsSubmitting, Is.False);
        });

        await _navigation.DidNotReceive().GoBackAsync();
    }

    [Test]
    public async Task ResolveReportCommand_WhenNetworkError_ShowsNetworkErrorWithoutOfflineBanner()
    {
        await _sut.InitializeAsync();
        _sut.SelectDismissCommand.Execute(null);
        _sut.ResolutionNote = "Check later.";

        _adminGateway.ResolveReportAsync(Arg.Any<string>(), Arg.Any<ResolveReportRequest>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns<ReportDto>(_ => throw new ApiException("offline", 0, ApiErrorCodes.NetworkError));

        await _sut.ResolveReportCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsOffline, Is.False);
            Assert.That(_sut.HasSubmitError, Is.True);
            Assert.That(_sut.SubmitErrorMessage, Is.EqualTo(AppResources.GetString("Error_NETWORK_ERROR")));
        });
    }

    #endregion

    #region Localization (US15)

    [Test]
    public async Task CultureSwitch_FromEnglishToVietnamese_RefreshesAllLocalizedText()
    {
        await _sut.InitializeAsync();

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HeaderTitle, Is.EqualTo("Báo cáo · ưu tiên cao"));
            Assert.That(_sut.RoomMetaLine, Is.EqualTo("900k/tháng · Đang hiển thị · Trần Văn Nam"));
            Assert.That(_sut.OpenReportsSummary, Does.StartWith("3 báo cáo đang mở"));
            Assert.That(_sut.Reports[0].RelativeTimeText, Is.EqualTo("2 giờ trước"));
            Assert.That(_sut.Reports[0].ReporterDisplayText, Is.EqualTo("bởi Lê Minh"));
            Assert.That(_sut.Reports[2].RelativeTimeText, Is.EqualTo("Hôm qua"));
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
            Assert.That(_sut.HasContent, Is.False);
            Assert.That(_sut.ErrorMessage, Is.EqualTo(AppResources.GetString("AdminReport_SessionExpired")));
        });

        await _adminGateway.DidNotReceive().ListReportsAsync(
            Arg.Any<ReportStatus?>(),
            Arg.Any<int>(),
            Arg.Any<int>(),
            Arg.Any<ReportTargetType?>(),
            Arg.Any<ReportReason?>(),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ResolveReportCommand_WhenSuccess_DisplaysSuccessToastBeforeNavigatingBack()
    {
        await _sut.InitializeAsync();
        _sut.SelectDismissCommand.Execute(null);
        _sut.ResolutionNote = "Verified valid listing.";

        await _sut.ResolveReportCommand.ExecuteAsync(null);

        Received.InOrder(() =>
        {
            _deviceActions.DisplayToastAsync(AppResources.GetString("AdminReport_Success_Toast"));
            _navigation.GoBackAsync();
        });
    }

    [Test]
    public async Task OpenListingDetailCommand_WithRoomId_NavigatesToRoomDetail()
    {
        await _sut.InitializeAsync();

        await _sut.OpenListingDetailCommand.ExecuteAsync(null);

        await _navigation.Received(1).GoToAsync(
            AppRoutes.RoomDetail,
            Arg.Is<IDictionary<string, object>?>(q => q != null && Equals(q["roomId"], "room-1")));
    }

    [Test]
    public async Task AccessibilityText_UpdatesOnSelectionAndCultureSwitch()
    {
        await _sut.InitializeAsync();

        _sut.SelectTakeActionCommand.Execute(null);
        _sut.ToggleSuspendListingCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.ListingSummaryAccessibilityText, Does.Contain("Cheap room near ICTU"));
            Assert.That(_sut.TakeActionAccessibilityText, Does.Contain(AppResources.GetString("Campus_Row_Selected")));
            Assert.That(_sut.SuspendListingAccessibilityText, Does.Contain(AppResources.GetString("AdminReport_Checkbox_Checked")));
        });

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(_sut.ListingSummaryAccessibilityText, Is.EqualTo("Xem chi tiết tin đăng: Cheap room near ICTU"));
            Assert.That(_sut.SuspendListingAccessibilityText, Does.Contain("Đã chọn"));
        });
    }

    #endregion

    private static IReadOnlyList<ReportDto> CreateSampleReports() =>
    [
        new(
            "rpt-1",
            "room-1",
            "Cheap room near ICTU",
            ListingStatus.Available,
            "u-1",
            "Lê Minh",
            ReportReason.Scam,
            "Landlord asked me to transfer the deposit before visiting.",
            ReportStatus.Open,
            true,
            FixedNowUtc.AddHours(-2),
            null,
            null),
        new(
            "rpt-2",
            "room-1",
            "Cheap room near ICTU",
            ListingStatus.Available,
            "u-2",
            "Vũ Thảo",
            ReportReason.Scam,
            "The photos are from another listing on Facebook.",
            ReportStatus.Open,
            true,
            FixedNowUtc.AddHours(-5),
            null,
            null),
        new(
            "rpt-3",
            "room-1",
            "Cheap room near ICTU",
            ListingStatus.Available,
            "u-3",
            "Hoàng Nam",
            ReportReason.Scam,
            "Phone number does not answer, Zalo asks for money.",
            ReportStatus.Open,
            true,
            FixedNowUtc.AddDays(-1),
            null,
            null)
    ];

    private static ModerationRoomDto CreateSampleModerationRoom() =>
        new(
            "room-1",
            ListingStatus.Available,
            null,
            false,
            true,
            true,
            1,
            new UpsertListingRequest(
                "Cheap room near ICTU",
                "Near ICTU",
                RoomType.BoardingRoom,
                900_000,
                900_000,
                18,
                2,
                Furnishing.Basic,
                null,
                new AddressDto("123 Z115", "Quyết Thắng"),
                new GeoPointDto(21.585, 105.806),
                null,
                null,
                null,
                ["p-1"],
                null),
            [
                new PhotoDto(
                    "p-1",
                    PhotoKind.Standard,
                    "https://cdn.example/thumb.jpg",
                    "https://cdn.example/med.jpg",
                    "https://cdn.example/orig.jpg",
                    800,
                    600,
                    0)
            ],
            null,
            FixedNowUtc.AddDays(-3),
            FixedNowUtc.AddDays(-1),
            FixedNowUtc.AddDays(-5),
            new ModerationLandlordDto("ll-1", "Trần Văn Nam", "nam@example.com", "0987654321", true));
}
