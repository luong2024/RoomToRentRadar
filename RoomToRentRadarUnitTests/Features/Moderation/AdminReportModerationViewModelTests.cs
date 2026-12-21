using Moq;
using NUnit.Framework;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Models.Moderation;
using RoomToRentRadar.Services.Moderation;
using RoomToRentRadar.ViewModels.Moderation;

namespace RoomToRentRadarUnitTests.Features.Moderation;

[TestFixture]
public sealed class AdminReportModerationViewModelTests
{
    private sealed class StubAuthSessionState : IAuthSessionState
    {
        public bool IsAuthenticated => true;
        public bool IsInitialized => true;
        public AuthUser? CurrentUser => null;
        public long SessionEpoch { get; set; } = 1;
        public event EventHandler<AuthUser?>? CurrentUserChanged
        {
            add { }
            remove { }
        }
        public Task EnsureInitializedAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private Mock<IAdminModerationService> _mockService = null!;
    private Mock<INavigationService> _mockNavigation = null!;
    private StubAuthSessionState _sessionState = null!;
    private AdminModerationViewModel _viewModel = null!;

    [SetUp]
    public void SetUp()
    {
        _mockService = new Mock<IAdminModerationService>();
        _mockNavigation = new Mock<INavigationService>();
        _sessionState = new StubAuthSessionState();
        _viewModel = new AdminModerationViewModel(_mockService.Object, _mockNavigation.Object, _sessionState);
    }

    [Test]
    public async Task LoadActiveSectionAsync_DefaultsToReportsAndPopulatesQueue()
    {
        var report = CreateReportItem("report:1", "room-1", "Phòng trọ Z115");
        _mockService
            .Setup(s => s.GetModerationReportsAsync(ModerationReportStatus.Pending, 1, 20, It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminReportQueueResult.Success([report], 1, 20, 12));

        await _viewModel.LoadActiveSectionAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.ActiveSection, Is.EqualTo(AdminModerationSection.Reports));
            Assert.That(_viewModel.IsReportsSectionActive, Is.True);
            Assert.That(_viewModel.Reports, Has.Count.EqualTo(1));
            Assert.That(_viewModel.TotalReportCount, Is.EqualTo(12));
            Assert.That(_viewModel.HeaderCountSummary, Is.EqualTo("12 báo cáo"));
            Assert.That(_viewModel.HasReportError, Is.False);
            Assert.That(_viewModel.IsReportsEmpty, Is.False);
        });
    }

    [Test]
    public async Task SwitchSectionAsync_SwitchesToPendingListingsAndLoadsPendingQueue()
    {
        _mockService
            .Setup(s => s.GetPendingRoomsAsync(null, 1, 20, "asc", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationQueueResult.Success([], 1, 20, 0));

        await _viewModel.SwitchToPendingSectionAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.ActiveSection, Is.EqualTo(AdminModerationSection.PendingListings));
            Assert.That(_viewModel.IsPendingListingsSectionActive, Is.True);
            Assert.That(_viewModel.IsReportsSectionActive, Is.False);
            Assert.That(_viewModel.HeaderCountSummary, Is.EqualTo("0 tin chờ duyệt"));
        });
    }

    [Test]
    public async Task MarkReportInReviewAsync_CallsReviewApiAndShowsBannerAndReloads()
    {
        var report = CreateReportItem("report:1", "room-1", "Phòng nghi lừa đảo", etag: "\"v1\"");
        var updated = report with { Status = ModerationReportStatus.InReview, ETag = "\"v2\"" };

        _mockService
            .Setup(s => s.GetModerationReportsAsync(ModerationReportStatus.Pending, 1, 20, It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminReportQueueResult.Success([report], 1, 20, 1));
        _mockService
            .Setup(s => s.ReviewReportAsync("report:1", "room-1", ModerationReportStatus.InReview, null, "\"v1\"", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminReportReviewActionResult.Success(updated));

        await _viewModel.LoadReportsAsync();
        await _viewModel.MarkReportInReviewAsync(report);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasConfirmationBanner, Is.True);
            Assert.That(_viewModel.ConfirmationBannerTitle, Is.EqualTo("Đang xem xét báo cáo"));
            Assert.That(_viewModel.IsReportDetailSheetOpen, Is.False);
        });

        _mockService.Verify(
            s => s.ReviewReportAsync("report:1", "room-1", ModerationReportStatus.InReview, null, "\"v1\"", It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Test]
    public async Task ConfirmReviewReportAsync_DismissReport_ValidatesNoteCallsApiAndShowsBanner()
    {
        var report = CreateReportItem("report:2", "room-2", "Phòng trọ ICTU", etag: "\"etag-2\"");
        var dismissed = report with
        {
            Status = ModerationReportStatus.Dismissed,
            ResolutionNote = "Đã kiểm tra thực tế, tin hợp lệ"
        };

        _mockService
            .Setup(s => s.GetModerationReportsAsync(ModerationReportStatus.Pending, 1, 20, It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminReportQueueResult.Success([report], 1, 20, 1));
        _mockService
            .Setup(s => s.ReviewReportAsync(
                "report:2",
                "room-2",
                ModerationReportStatus.Dismissed,
                "Đã kiểm tra thực tế, tin hợp lệ",
                "\"etag-2\"",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminReportReviewActionResult.Success(dismissed));

        await _viewModel.LoadReportsAsync();
        _viewModel.OpenDismissReportDialog(report);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsReviewReportDialogOpen, Is.True);
            Assert.That(_viewModel.ShouldBlockNavigation(), Is.True);
            Assert.That(_viewModel.CanConfirmReportReview, Is.False);
        });

        _viewModel.ResolutionNote = "Đã kiểm tra thực tế, tin hợp lệ";
        Assert.That(_viewModel.CanConfirmReportReview, Is.True);

        await _viewModel.ConfirmReviewReportAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsReviewReportDialogOpen, Is.False);
            Assert.That(_viewModel.ShouldBlockNavigation(), Is.False);
            Assert.That(_viewModel.HasConfirmationBanner, Is.True);
            Assert.That(_viewModel.ConfirmationBannerTitle, Is.EqualTo("Đã bác bỏ báo cáo"));
        });
    }

    [Test]
    public async Task ConfirmRemoveListingAsync_RemovesListingClosesModalShowsResolvedCountBannerAndReloads()
    {
        var report1 = CreateReportItem("report:10", "room-99", "Phòng lừa đảo");
        var report2 = CreateReportItem("report:11", "room-99", "Phòng lừa đảo");
        var removedResult = new RemoveReportedListingResult(
            RoomId: "room-99",
            CampusId: "campus-ictu",
            Title: "Phòng lừa đảo",
            Status: "Pending",
            ModerationStatus: RoomModerationStatus.Removed,
            IsVerified: false,
            IsPublished: false,
            RemovalReason: "Xác nhận lừa đảo tiền cọc",
            RemovedByAdminId: Guid.NewGuid(),
            RemovedAtUtc: DateTimeOffset.UtcNow,
            ResolvedReportsCount: 2);

        _mockService
            .SetupSequence(s => s.GetModerationReportsAsync(ModerationReportStatus.Pending, 1, 20, It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminReportQueueResult.Success([report1, report2], 1, 20, 2))
            .ReturnsAsync(AdminReportQueueResult.Success([], 1, 20, 0));

        _mockService
            .Setup(s => s.RemoveReportedListingAsync("room-99", "Xác nhận lừa đảo tiền cọc", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminRemoveListingActionResult.Success(removedResult));

        await _viewModel.LoadReportsAsync();
        _viewModel.OpenRemoveListingDialog(report1);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsRemoveListingDialogOpen, Is.True);
            Assert.That(_viewModel.ShouldBlockNavigation(), Is.True);
            Assert.That(_viewModel.CanConfirmRemoveListing, Is.False);
        });

        _viewModel.RemovalReason = "abc";
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.CanConfirmRemoveListing, Is.False);
            Assert.That(_viewModel.HasRemovalReasonValidationError, Is.True);
        });

        _viewModel.RemovalReason = "Xác nhận lừa đảo tiền cọc";
        Assert.That(_viewModel.CanConfirmRemoveListing, Is.True);

        await _viewModel.ConfirmRemoveListingAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsRemoveListingDialogOpen, Is.False);
            Assert.That(_viewModel.ShouldBlockNavigation(), Is.False);
            Assert.That(_viewModel.HasConfirmationBanner, Is.True);
            Assert.That(_viewModel.IsRemovedBanner, Is.True);
            Assert.That(_viewModel.ConfirmationBannerMessage, Does.Contain("đóng 2 báo cáo"));
            Assert.That(_viewModel.Reports, Is.Empty);
            Assert.That(_viewModel.TotalReportCount, Is.EqualTo(0));
        });
    }

    [Test]
    public async Task ConfirmRemoveListingAsync_WhenConflict_ShowsConflictBannerAndReloads()
    {
        var report = CreateReportItem("report:20", "room-50", "Phòng đã gỡ");
        _mockService
            .Setup(s => s.GetModerationReportsAsync(ModerationReportStatus.Pending, 1, 20, It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminReportQueueResult.Success([report], 1, 20, 1));
        _mockService
            .Setup(s => s.RemoveReportedListingAsync("room-50", "Tin vi phạm chính sách", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminRemoveListingActionResult.Failure("Tin đăng đã bị gỡ trước đó.", AdminModerationErrorKind.Conflict));

        await _viewModel.LoadReportsAsync();
        _viewModel.OpenRemoveListingDialog(report);
        _viewModel.RemovalReason = "Tin vi phạm chính sách";
        await _viewModel.ConfirmRemoveListingAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsRemoveListingDialogOpen, Is.False);
            Assert.That(_viewModel.IsConflictBanner, Is.True);
            Assert.That(_viewModel.HasConfirmationBanner, Is.True);
        });
    }

    [Test]
    public async Task OpenReportedRoomAsync_NavigatesToRoomDetailWithRoomIdQuery()
    {
        var report = CreateReportItem("report:30", "room-abc", "Phòng trọ mẫu");

        await _viewModel.OpenReportedRoomAsync(report);

        _mockNavigation.Verify(
            n => n.GoToAsync($"{AppRoutes.RoomDetail}?roomId=room-abc"),
            Times.Once);
    }

    [Test]
    public async Task ResetIfSessionChanged_ClearsReportQueueAndModals()
    {
        var report = CreateReportItem("report:40", "room-40", "Phòng trọ cũ");
        _mockService
            .Setup(s => s.GetModerationReportsAsync(ModerationReportStatus.Pending, 1, 20, It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminReportQueueResult.Success([report], 1, 20, 1));

        await _viewModel.LoadReportsAsync();
        _viewModel.OpenRemoveListingDialog(report);

        _sessionState.SessionEpoch = 2;
        _viewModel.ResetIfSessionChanged();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Reports, Is.Empty);
            Assert.That(_viewModel.TotalReportCount, Is.EqualTo(0));
            Assert.That(_viewModel.IsRemoveListingDialogOpen, Is.False);
            Assert.That(_viewModel.HasCompletedInitialReportLoad, Is.False);
        });
    }

    private static ModerationReportItem CreateReportItem(
        string reportId,
        string roomId,
        string title,
        ModerationReportStatus status = ModerationReportStatus.Pending,
        string? etag = "\"etag-default\"") =>
        new(
            ReportId: reportId,
            RoomId: roomId,
            RoomTitleSnapshot: title,
            RoomLandlordId: Guid.NewGuid(),
            ReporterUserId: Guid.NewGuid(),
            Reason: ModerationReportReason.SuspectedScam,
            Note: "Ghi chú kiểm tra",
            Status: status,
            CreatedAtUtc: DateTimeOffset.UtcNow.AddHours(-2),
            UpdatedAtUtc: DateTimeOffset.UtcNow.AddHours(-2),
            ReviewedByUserId: null,
            ReviewedAtUtc: null,
            ResolutionNote: null,
            ETag: etag);
}
