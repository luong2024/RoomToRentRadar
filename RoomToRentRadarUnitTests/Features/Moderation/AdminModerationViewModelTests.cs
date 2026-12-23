using System.Collections.Concurrent;
using System.Windows.Input;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NUnit.Framework;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Infrastructure.DependencyInjection;
using RoomToRentRadar.Infrastructure.Services;
using RoomToRentRadar.Models.Moderation;
using RoomToRentRadar.Services.Moderation;
using RoomToRentRadar.ViewModels.Moderation;
using RoomToRentRadar.Views.Moderation;

namespace RoomToRentRadarUnitTests.Features.Moderation;

[TestFixture]
public sealed class AdminModerationViewModelTests
{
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
    public async Task LoadAsync_PopulatesPendingRoomsTotalCountAndPaginationState()
    {
        var room1 = CreatePendingItem("room-1", "Phòng trọ 1");
        var room2 = CreatePendingItem("room-2", "Phòng trọ 2");
        _mockService
            .Setup(s => s.GetPendingRoomsAsync(null, 1, 20, "asc", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationQueueResult.Success([room1, room2], page: 1, pageSize: 20, totalCount: 25));

        await _viewModel.LoadAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsLoading, Is.False);
            Assert.That(_viewModel.HasError, Is.False);
            Assert.That(_viewModel.IsEmpty, Is.False);
            Assert.That(_viewModel.PendingRooms, Has.Count.EqualTo(2));
            Assert.That(_viewModel.TotalPendingCount, Is.EqualTo(25));
            Assert.That(_viewModel.CurrentPage, Is.EqualTo(1));
            Assert.That(_viewModel.HasMorePages, Is.True);
        });
    }

    [Test]
    public async Task LoadAsync_WhenEmptyOrError_UpdatesFlagsCleanly()
    {
        _mockService
            .Setup(s => s.GetPendingRoomsAsync(null, 1, 20, "asc", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationQueueResult.Success([], page: 1, pageSize: 20, totalCount: 0));

        await _viewModel.LoadAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsEmpty, Is.True);
            Assert.That(_viewModel.HasError, Is.False);
            Assert.That(_viewModel.TotalPendingCount, Is.EqualTo(0));
        });

        _mockService
            .Setup(s => s.GetPendingRoomsAsync(null, 1, 20, "asc", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationQueueResult.Failure("Không có quyền truy cập", AdminModerationErrorKind.Forbidden));

        await _viewModel.LoadAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasError, Is.True);
            Assert.That(_viewModel.ErrorMessage, Is.EqualTo("Không có quyền truy cập"));
            Assert.That(_viewModel.IsEmpty, Is.False);
        });
    }

    [Test]
    public async Task SelectCampusAndSortOrder_ResetsToPage1AndReloadsWithFilters()
    {
        _mockService
            .Setup(s => s.GetPendingRoomsAsync(It.IsAny<string?>(), 1, 20, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationQueueResult.Success([CreatePendingItem("room-ictu", "ICTU Room")], 1, 20, 1));

        var ictuOption = _viewModel.CampusOptions.Single(c => c.CampusId == "campus-ictu");
        await _viewModel.SelectCampusAsync(ictuOption);

        var descOption = _viewModel.SortOptions.Single(s => s.SortOrder == "desc");
        await _viewModel.SelectSortOrderAsync(descOption);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.SelectedCampusId, Is.EqualTo("campus-ictu"));
            Assert.That(ictuOption.IsSelected, Is.True);
            Assert.That(_viewModel.SortOrder, Is.EqualTo("desc"));
            Assert.That(descOption.IsSelected, Is.True);
            Assert.That(_viewModel.IsDescendingSort, Is.True);
            Assert.That(_viewModel.CurrentPage, Is.EqualTo(1));
        });

        _mockService.Verify(s => s.GetPendingRoomsAsync("campus-ictu", 1, 20, "asc", It.IsAny<CancellationToken>()), Times.Once);
        _mockService.Verify(s => s.GetPendingRoomsAsync("campus-ictu", 1, 20, "desc", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task LoadMoreAsync_AppendsNextPageItemsWithoutDuplicates()
    {
        var page1Item1 = CreatePendingItem("room-1", "Room 1");
        var page1Item2 = CreatePendingItem("room-2", "Room 2");
        var page2Item3 = CreatePendingItem("room-3", "Room 3");

        var vm = new AdminModerationViewModel(_mockService.Object) { PageSize = 2 };

        _mockService
            .Setup(s => s.GetPendingRoomsAsync(null, 1, 2, "asc", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationQueueResult.Success([page1Item1, page1Item2], page: 1, pageSize: 2, totalCount: 3));
        _mockService
            .Setup(s => s.GetPendingRoomsAsync(null, 2, 2, "asc", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationQueueResult.Success([page1Item2, page2Item3], page: 2, pageSize: 2, totalCount: 3));

        await vm.LoadAsync();
        await vm.LoadMoreAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.PendingRooms.Select(x => x.Id), Is.EqualTo(new[] { "room-1", "room-2", "room-3" }));
            Assert.That(vm.CurrentPage, Is.EqualTo(2));
            Assert.That(vm.HasMorePages, Is.False);
            Assert.That(vm.IsLoadingMore, Is.False);
        });
    }

    [Test]
    public void OpenAndCloseRoomDetail_ExposesRoomDetailsAndSwitchesPreviewImage()
    {
        var room = CreatePendingItem("room-detail", "Phòng chi tiết", ["https://img.test/a.jpg", "https://img.test/b.jpg"]);

        _viewModel.OpenRoomDetail(room);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsDetailSheetOpen, Is.True);
            Assert.That(_viewModel.SelectedDetailRoom, Is.EqualTo(room));
            Assert.That(_viewModel.SelectedPreviewImageUrl, Is.EqualTo("https://img.test/a.jpg"));
        });

        _viewModel.SelectPreviewImage("https://img.test/b.jpg");
        Assert.That(_viewModel.SelectedPreviewImageUrl, Is.EqualTo("https://img.test/b.jpg"));

        _viewModel.CloseRoomDetail();
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsDetailSheetOpen, Is.False);
            Assert.That(_viewModel.SelectedDetailRoom, Is.Null);
        });
    }

    [Test]
    public async Task ApproveFlow_RequiresConfirmationAndUpdatesListTotalCountAndConfirmationBanner()
    {
        var roomId = Guid.NewGuid().ToString("D");
        var room = CreatePendingItem(roomId, "Phòng trọ Ngõ 89 Z115");
        var otherRoom = CreatePendingItem("room-2", "Phòng trọ khác");
        _viewModel.PendingRooms.Add(room);
        _viewModel.PendingRooms.Add(otherRoom);
        _viewModel.TotalPendingCount = 2;

        // Step 1: RequestApprove opens confirmation dialog without calling API
        _viewModel.RequestApprove(room);
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsApproveConfirmOpen, Is.True);
            Assert.That(_viewModel.ApproveConfirmationMessage, Does.Contain("Phòng trọ Ngõ 89 Z115"));
        });
        _mockService.Verify(s => s.ApproveRoomAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);

        // Step 2: Cancelling keeps room and invokes nothing
        _viewModel.CancelApprove();
        Assert.That(_viewModel.IsApproveConfirmOpen, Is.False);
        _mockService.Verify(s => s.ApproveRoomAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);

        // Step 3: Confirm approve removes item, reloads page 1, decrements TotalPendingCount, and shows confirmation banner
        _viewModel.RequestApprove(room);
        _mockService
            .Setup(s => s.ApproveRoomAsync(roomId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationActionResult.Success(new RoomModerationDecisionResult(
                roomId, "campus-ictu", room.Title, "Available", RoomModerationStatus.Approved, true, Guid.NewGuid(), DateTimeOffset.UtcNow, null)));
        _mockService
            .Setup(s => s.GetPendingRoomsAsync(null, 1, 20, "asc", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationQueueResult.Success([otherRoom], page: 1, pageSize: 20, totalCount: 1));

        await _viewModel.ConfirmApproveAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsApproveConfirmOpen, Is.False);
            Assert.That(_viewModel.IsSubmittingDecision, Is.False);
            Assert.That(_viewModel.PendingRooms.Select(r => r.Id), Is.EqualTo(new[] { "room-2" }));
            Assert.That(_viewModel.TotalPendingCount, Is.EqualTo(1));
            Assert.That(_viewModel.HasConfirmationBanner, Is.True);
            Assert.That(_viewModel.IsApprovedBanner, Is.True);
            Assert.That(_viewModel.ConfirmationBannerTitle, Does.Contain("Đã duyệt"));
            Assert.That(_viewModel.ConfirmationBannerMessage, Does.Contain("Phòng trọ Ngõ 89 Z115"));
            Assert.That(_viewModel.ConfirmationBannerMessage, Does.Contain("Đã duyệt / Công khai"));
        });
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("ngắn")]
    public async Task RejectFlow_InvalidReason_BlocksSubmissionAndShowsValidationError(string invalidReason)
    {
        var room = CreatePendingItem("room-1", "Phòng trọ test");
        _viewModel.PendingRooms.Add(room);
        _viewModel.TotalPendingCount = 1;

        _viewModel.OpenRejectDialog(room);
        _viewModel.RejectionReason = invalidReason;

        Assert.That(_viewModel.CanConfirmReject, Is.False);
        await _viewModel.ConfirmRejectAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsRejectDialogOpen, Is.True);
            Assert.That(_viewModel.HasRejectionValidationError, Is.True);
            Assert.That(_viewModel.PendingRooms, Has.Count.EqualTo(1));
            Assert.That(_viewModel.TotalPendingCount, Is.EqualTo(1));
        });
        _mockService.Verify(s => s.RejectRoomAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task RejectFlow_ReasonOver500Characters_BlocksSubmission()
    {
        var room = CreatePendingItem("room-1", "Phòng trọ test");
        _viewModel.OpenRejectDialog(room);
        _viewModel.RejectionReason = new string('x', 501);

        Assert.That(_viewModel.CanConfirmReject, Is.False);
        await _viewModel.ConfirmRejectAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasRejectionValidationError, Is.True);
            Assert.That(_viewModel.RejectionValidationError, Does.Contain("500"));
        });
        _mockService.Verify(s => s.RejectRoomAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task RejectFlow_QuickReasonAndValidSubmission_RemovesItemAndDisplaysRejectionConfirmation()
    {
        var room = CreatePendingItem("room-1", "Phòng trọ thiếu ảnh");
        _viewModel.PendingRooms.Add(room);
        _viewModel.TotalPendingCount = 3;

        _viewModel.OpenRejectDialog(room);
        var quickOption = _viewModel.QuickRejectReasons[0];
        _viewModel.SelectQuickRejectReason(quickOption);

        Assert.Multiple(() =>
        {
            Assert.That(quickOption.IsSelected, Is.True);
            Assert.That(_viewModel.CanConfirmReject, Is.True);
            Assert.That(_viewModel.HasRejectionValidationError, Is.False);
        });

        _mockService
            .Setup(s => s.RejectRoomAsync("room-1", quickOption.ReasonText, It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationActionResult.Success(new RoomModerationDecisionResult(
                "room-1", "campus-ictu", room.Title, "Pending", RoomModerationStatus.Rejected, false, Guid.NewGuid(), DateTimeOffset.UtcNow, quickOption.ReasonText)));
        _mockService
            .Setup(s => s.GetPendingRoomsAsync(null, 1, 20, "asc", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationQueueResult.Success([], page: 1, pageSize: 20, totalCount: 2));

        await _viewModel.ConfirmRejectAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsRejectDialogOpen, Is.False);
            Assert.That(_viewModel.PendingRooms, Is.Empty);
            Assert.That(_viewModel.TotalPendingCount, Is.EqualTo(2));
            Assert.That(_viewModel.HasConfirmationBanner, Is.True);
            Assert.That(_viewModel.IsRejectedBanner, Is.True);
            Assert.That(_viewModel.ConfirmationBannerMessage, Does.Contain(room.Title));
            Assert.That(_viewModel.ConfirmationBannerMessage, Does.Contain(quickOption.ReasonText));
        });
    }

    [Test]
    public async Task ApproveAndReject_WhenConflictOrNotFoundReturned_ShowsWarningBannerAndRefreshesQueue()
    {
        var room = CreatePendingItem("room-stale", "Phòng đã bị xử lý");
        var freshRoom = CreatePendingItem("room-fresh", "Phòng mới");
        _viewModel.PendingRooms.Add(room);
        _viewModel.TotalPendingCount = 1;

        _mockService
            .Setup(s => s.ApproveRoomAsync("room-stale", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationActionResult.Failure(
                "Tin đăng này đã được quản trị viên khác xử lý.",
                AdminModerationErrorKind.Conflict));

        _mockService
            .Setup(s => s.GetPendingRoomsAsync(null, 1, 20, "asc", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationQueueResult.Success([freshRoom], 1, 20, 1));

        _viewModel.RequestApprove(room);
        await _viewModel.ConfirmApproveAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsApproveConfirmOpen, Is.False);
            Assert.That(_viewModel.HasConfirmationBanner, Is.True);
            Assert.That(_viewModel.IsConflictBanner, Is.True);
            Assert.That(_viewModel.ConfirmationBannerMessage, Does.Contain("quản trị viên khác"));
            Assert.That(_viewModel.PendingRooms.Select(x => x.Id), Is.EqualTo(new[] { "room-fresh" }));
        });
        _mockService.Verify(s => s.GetPendingRoomsAsync(null, 1, 20, "asc", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task ConfirmApproveAndReject_PreventDoubleSubmitWhileInFlight()
    {
        var room = CreatePendingItem("room-1", "Phòng chống double submit");
        _viewModel.PendingRooms.Add(room);
        _viewModel.TotalPendingCount = 1;

        var gate = new TaskCompletionSource<AdminModerationActionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _mockService
            .Setup(s => s.ApproveRoomAsync("room-1", It.IsAny<CancellationToken>()))
            .Returns(gate.Task);
        _mockService
            .Setup(s => s.GetPendingRoomsAsync(null, 1, 20, "asc", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationQueueResult.Success([], page: 1, pageSize: 20, totalCount: 0));

        _viewModel.RequestApprove(room);
        var firstCall = _viewModel.ConfirmApproveAsync();
        var secondCall = _viewModel.ConfirmApproveAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsSubmittingDecision, Is.True);
            Assert.That(_viewModel.ShouldBlockNavigation(), Is.True);
            Assert.That(_viewModel.ShouldBlockNavigation(isForcedSessionRedirect: true), Is.False);
        });

        _mockService.Verify(s => s.ApproveRoomAsync("room-1", It.IsAny<CancellationToken>()), Times.Once);

        gate.SetResult(AdminModerationActionResult.Success(new RoomModerationDecisionResult(
            "room-1", "campus-ictu", room.Title, "Available", RoomModerationStatus.Approved, true, Guid.NewGuid(), DateTimeOffset.UtcNow, null)));
        await Task.WhenAll(firstCall, secondCall);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsSubmittingDecision, Is.False);
            Assert.That(_viewModel.ShouldBlockNavigation(), Is.False);
        });
    }

    [Test]
    public void RouteGuardAndDi_AllowsAdminOnlyAndResolvesModerationFeature()
    {
        var guard = new RouteGuardService();
        var guest = guard.EvaluateRouteAccess(AppRoutes.AdminModeration, null);
        var student = guard.EvaluateRouteAccess(AppRoutes.AdminModeration, new AuthUser(Guid.NewGuid(), "s@test.vn", UserRoleConstants.Student, "LOCAL", true));
        var landlord = guard.EvaluateRouteAccess(AppRoutes.AdminModeration, new AuthUser(Guid.NewGuid(), "l@test.vn", UserRoleConstants.Landlord, "LOCAL", true));
        var admin = guard.EvaluateRouteAccess(AppRoutes.AdminModeration, new AuthUser(Guid.NewGuid(), "a@test.vn", UserRoleConstants.Admin, "LOCAL", true));
        var adminShell = guard.EvaluateRouteAccess($"//{AppRoutes.AdminModerationShell}", new AuthUser(Guid.NewGuid(), "a@test.vn", UserRoleConstants.Admin, "LOCAL", true));
        var studentShell = guard.EvaluateRouteAccess($"//{AppRoutes.AdminModerationShell}", new AuthUser(Guid.NewGuid(), "s@test.vn", UserRoleConstants.Student, "LOCAL", true));

        var services = new ServiceCollection();
        services.AddMobileInfrastructure();
        services.AddMobileFeatures();
        services.AddAdminModerationFeature();

        var runtimeServices = new ServiceCollection();
        runtimeServices.AddSingleton<IApiClient>(Mock.Of<IApiClient>());
        runtimeServices.AddSingleton<INavigationService>(Mock.Of<INavigationService>());
        runtimeServices.AddSingleton<IAuthSessionState>(Mock.Of<IAuthSessionState>());
        runtimeServices.AddAdminModerationFeature();
        using var provider = runtimeServices.BuildServiceProvider();

        Assert.Multiple(() =>
        {
            Assert.That(guest, Is.EqualTo(RouteAccessStatus.RequiresAuthentication));
            Assert.That(student, Is.EqualTo(RouteAccessStatus.AccessDeniedRoleMismatch));
            Assert.That(landlord, Is.EqualTo(RouteAccessStatus.AccessDeniedRoleMismatch));
            Assert.That(admin, Is.EqualTo(RouteAccessStatus.Allowed));
            Assert.That(adminShell, Is.EqualTo(RouteAccessStatus.Allowed));
            Assert.That(studentShell, Is.EqualTo(RouteAccessStatus.AccessDeniedRoleMismatch));

            Assert.That(services.Single(s => s.ServiceType == typeof(IAdminModerationService)).Lifetime, Is.EqualTo(ServiceLifetime.Transient));
            Assert.That(services.Single(s => s.ServiceType == typeof(AdminModerationViewModel)).Lifetime, Is.EqualTo(ServiceLifetime.Transient));
            Assert.That(services.Single(s => s.ServiceType == typeof(AdminModerationPage)).Lifetime, Is.EqualTo(ServiceLifetime.Transient));
            Assert.That(provider.GetRequiredService<IAdminModerationService>(), Is.Not.Null);
            Assert.That(provider.GetRequiredService<AdminModerationViewModel>(), Is.Not.Null);
        });
    }

    [Test]
    public async Task ConfirmApproveAsync_WithPageSizePlusOneItems_ReloadsPage1AndShowsAll20RemainingItemsIncludingItem21()
    {
        var allRooms = Enumerable.Range(1, 21)
            .Select(i => CreatePendingItem($"room-{i:D2}", $"Phòng trọ {i:D2}"))
            .ToList();
        var initialPage1 = allRooms.Take(20).ToList();
        var afterApprovePage1 = allRooms.Skip(1).ToList(); // room-02 .. room-21 (20 items)

        var callCount = 0;
        _mockService
            .Setup(s => s.GetPendingRoomsAsync("campus-ictu", 1, 20, "desc", It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                callCount++;
                return callCount == 1
                    ? AdminModerationQueueResult.Success(initialPage1, page: 1, pageSize: 20, totalCount: 21)
                    : AdminModerationQueueResult.Success(afterApprovePage1, page: 1, pageSize: 20, totalCount: 20);
            });
        _mockService
            .Setup(s => s.ApproveRoomAsync("room-01", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationActionResult.Success(new RoomModerationDecisionResult(
                "room-01", "campus-ictu", allRooms[0].Title, "Available", RoomModerationStatus.Approved, true, Guid.NewGuid(), DateTimeOffset.UtcNow, null)));

        _viewModel.SelectedCampusId = "campus-ictu";
        _viewModel.SortOrder = "desc";
        await _viewModel.LoadAsync();

        Assert.That(_viewModel.PendingRooms, Has.Count.EqualTo(20));
        Assert.That(_viewModel.HasMorePages, Is.True);

        _viewModel.RequestApprove(allRooms[0]);
        await _viewModel.ConfirmApproveAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.PendingRooms, Has.Count.EqualTo(20));
            Assert.That(_viewModel.PendingRooms.Select(r => r.Id), Is.EqualTo(afterApprovePage1.Select(r => r.Id)));
            Assert.That(_viewModel.PendingRooms.Any(r => r.Id == "room-21"), Is.True);
            Assert.That(_viewModel.PendingRooms.Any(r => r.Id == "room-01"), Is.False);
            Assert.That(_viewModel.TotalPendingCount, Is.EqualTo(20));
            Assert.That(_viewModel.CurrentPage, Is.EqualTo(1));
            Assert.That(_viewModel.HasMorePages, Is.False);
            Assert.That(_viewModel.HasConfirmationBanner, Is.True);
            Assert.That(_viewModel.IsApprovedBanner, Is.True);
        });
        _mockService.Verify(s => s.GetPendingRoomsAsync("campus-ictu", 1, 20, "desc", It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Test]
    public async Task ConfirmRejectAsync_WithPageSizePlusOneItems_ReloadsPage1AndShowsAll20RemainingItemsIncludingItem21()
    {
        var allRooms = Enumerable.Range(1, 21)
            .Select(i => CreatePendingItem($"room-{i:D2}", $"Phòng trọ {i:D2}"))
            .ToList();
        var initialPage1 = allRooms.Take(20).ToList();
        var afterRejectPage1 = allRooms.Skip(1).ToList(); // room-02 .. room-21 (20 items)

        var callCount = 0;
        _mockService
            .Setup(s => s.GetPendingRoomsAsync("campus-ictu", 1, 20, "asc", It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                callCount++;
                return callCount == 1
                    ? AdminModerationQueueResult.Success(initialPage1, page: 1, pageSize: 20, totalCount: 21)
                    : AdminModerationQueueResult.Success(afterRejectPage1, page: 1, pageSize: 20, totalCount: 20);
            });
        _mockService
            .Setup(s => s.RejectRoomAsync("room-01", "Ảnh mờ/thiếu ảnh thực tế", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationActionResult.Success(new RoomModerationDecisionResult(
                "room-01", "campus-ictu", allRooms[0].Title, "Pending", RoomModerationStatus.Rejected, false, Guid.NewGuid(), DateTimeOffset.UtcNow, "Ảnh mờ/thiếu ảnh thực tế")));

        _viewModel.SelectedCampusId = "campus-ictu";
        await _viewModel.LoadAsync();

        _viewModel.OpenRejectDialog(allRooms[0]);
        _viewModel.RejectionReason = "Ảnh mờ/thiếu ảnh thực tế";
        await _viewModel.ConfirmRejectAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.PendingRooms, Has.Count.EqualTo(20));
            Assert.That(_viewModel.PendingRooms.Select(r => r.Id), Is.EqualTo(afterRejectPage1.Select(r => r.Id)));
            Assert.That(_viewModel.PendingRooms.Any(r => r.Id == "room-21"), Is.True);
            Assert.That(_viewModel.PendingRooms.Any(r => r.Id == "room-01"), Is.False);
            Assert.That(_viewModel.TotalPendingCount, Is.EqualTo(20));
            Assert.That(_viewModel.CurrentPage, Is.EqualTo(1));
            Assert.That(_viewModel.HasMorePages, Is.False);
            Assert.That(_viewModel.HasConfirmationBanner, Is.True);
            Assert.That(_viewModel.IsRejectedBanner, Is.True);
        });
        _mockService.Verify(s => s.GetPendingRoomsAsync("campus-ictu", 1, 20, "asc", It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Test]
    public async Task ChangeSortOrderWhileInitialLoadIsPending_CancelsPreviousRequestIgnoresStaleResponseAndAppliesLatestSortOrder()
    {
        var ascTcs = new TaskCompletionSource<AdminModerationQueueResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ascToken = CancellationToken.None;
        var staleAscRoom = CreatePendingItem("room-asc-stale", "Tin cũ asc");
        var descRoom1 = CreatePendingItem("room-desc-1", "Tin mới nhất 1");
        var descRoom2 = CreatePendingItem("room-desc-2", "Tin mới nhất 2");

        _mockService
            .Setup(s => s.GetPendingRoomsAsync(null, 1, 20, "asc", It.IsAny<CancellationToken>()))
            .Returns((string? _, int _, int _, string _, CancellationToken ct) =>
            {
                ascToken = ct;
                return ascTcs.Task;
            });
        _mockService
            .Setup(s => s.GetPendingRoomsAsync(null, 1, 20, "desc", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationQueueResult.Success([descRoom1, descRoom2], page: 1, pageSize: 20, totalCount: 2));

        var initialLoadTask = _viewModel.LoadAsync();
        Assert.That(_viewModel.IsLoading, Is.True);

        var sortChangeTask = _viewModel.ChangeSortOrderAsync("desc");
        await sortChangeTask;

        Assert.Multiple(() =>
        {
            Assert.That(ascToken.IsCancellationRequested, Is.True);
            Assert.That(_viewModel.SortOrder, Is.EqualTo("desc"));
            Assert.That(_viewModel.PendingRooms.Select(r => r.Id), Is.EqualTo(new[] { "room-desc-1", "room-desc-2" }));
            Assert.That(_viewModel.TotalPendingCount, Is.EqualTo(2));
            Assert.That(_viewModel.IsLoading, Is.False);
        });

        // Resolve stale asc response after desc has already completed
        ascTcs.SetResult(AdminModerationQueueResult.Success([staleAscRoom], page: 1, pageSize: 20, totalCount: 99));
        await initialLoadTask;

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.SortOrder, Is.EqualTo("desc"));
            Assert.That(_viewModel.PendingRooms.Select(r => r.Id), Is.EqualTo(new[] { "room-desc-1", "room-desc-2" }));
            Assert.That(_viewModel.TotalPendingCount, Is.EqualTo(2));
            Assert.That(_viewModel.IsLoading, Is.False);
        });
    }

    [Test]
    public async Task LoadMoreAsync_WhenCurrentFilterPage1HasNotLoadedSuccessfully_DoesNotRequestPage2()
    {
        var ascRoom = CreatePendingItem("room-asc-1", "Tin asc");
        _mockService
            .Setup(s => s.GetPendingRoomsAsync(null, 1, 20, "asc", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationQueueResult.Success([ascRoom], page: 1, pageSize: 20, totalCount: 40));
        _mockService
            .Setup(s => s.GetPendingRoomsAsync(null, 1, 20, "desc", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationQueueResult.Failure("Lỗi mạng", AdminModerationErrorKind.Network));

        await _viewModel.LoadAsync();
        Assert.That(_viewModel.HasMorePages, Is.True);

        await _viewModel.ChangeSortOrderAsync("desc");
        _viewModel.HasError = false;
        _viewModel.HasMorePages = true;

        await _viewModel.LoadMoreAsync();

        _mockService.Verify(
            s => s.GetPendingRoomsAsync(It.IsAny<string?>(), 2, It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public void SelectedDetailRoomChanged_UpdatesNonNullableDetailVisibilityProperties()
    {
        var changedProperties = new List<string>();
        _viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is not null)
            {
                changedProperties.Add(args.PropertyName);
            }
        };

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasSelectedDetailPreviewImages, Is.False);
            Assert.That(_viewModel.HasSelectedDetailLandlordEmail, Is.False);
        });

        var roomWithImagesAndEmail = CreatePendingItem("room-full", "Phòng đầy đủ", ["https://img.test/1.jpg"]);
        _viewModel.OpenRoomDetail(roomWithImagesAndEmail);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasSelectedDetailPreviewImages, Is.True);
            Assert.That(_viewModel.HasSelectedDetailLandlordEmail, Is.True);
            Assert.That(changedProperties, Does.Contain(nameof(AdminModerationViewModel.HasSelectedDetailPreviewImages)));
            Assert.That(changedProperties, Does.Contain(nameof(AdminModerationViewModel.HasSelectedDetailLandlordEmail)));
        });

        var roomWithoutImagesOrEmail = roomWithImagesAndEmail with
        {
            Id = "room-minimal",
            ThumbnailUrl = null,
            ImageUrls = [],
            LandlordEmail = null
        };
        _viewModel.OpenRoomDetail(roomWithoutImagesOrEmail);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasSelectedDetailPreviewImages, Is.False);
            Assert.That(_viewModel.HasSelectedDetailLandlordEmail, Is.False);
        });

        _viewModel.CloseRoomDetail();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasSelectedDetailPreviewImages, Is.False);
            Assert.That(_viewModel.HasSelectedDetailLandlordEmail, Is.False);
        });
    }

    [Test]
    public async Task ConfirmApproveAsync_WhenRoomAGets409AndRefreshFinishesDuringRoomBSubmission_DoesNotReleaseRoomBDecisionGateEarly()
    {
        var roomA = CreatePendingItem("a", "Tin A xung đột");
        var roomB = CreatePendingItem("b", "Tin B hợp lệ");
        _viewModel.PendingRooms.Add(roomA);
        _viewModel.PendingRooms.Add(roomB);
        _viewModel.TotalPendingCount = 2;

        var refreshAStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var refreshATcs = new TaskCompletionSource<AdminModerationQueueResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var approveBTcs = new TaskCompletionSource<AdminModerationActionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var getCallCount = 0;

        _mockService
            .Setup(s => s.ApproveRoomAsync("a", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationActionResult.Failure(
                "Tin đăng đã được xử lý trước đó.",
                AdminModerationErrorKind.Conflict));
        _mockService
            .Setup(s => s.ApproveRoomAsync("b", It.IsAny<CancellationToken>()))
            .Returns(approveBTcs.Task);
        _mockService
            .Setup(s => s.GetPendingRoomsAsync(null, 1, 20, "asc", It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                getCallCount++;
                if (getCallCount == 1)
                {
                    refreshAStarted.TrySetResult();
                    return refreshATcs.Task;
                }

                return Task.FromResult(AdminModerationQueueResult.Success([], page: 1, pageSize: 20, totalCount: 0));
            });

        // 1. Approve room A -> receives 409 -> releases gate once -> awaits refreshATcs
        _viewModel.RequestApprove(roomA);
        var approveATask = _viewModel.ConfirmApproveAsync();
        await refreshAStarted.Task;

        Assert.That(_viewModel.IsSubmittingDecision, Is.False);

        // 2. While A's refresh is pending, approve room B (in-flight on approveBTcs)
        _viewModel.RequestApprove(roomB);
        var approveBFirstCall = _viewModel.ConfirmApproveAsync();
        Assert.That(_viewModel.IsSubmittingDecision, Is.True);

        // 3. Complete A's refresh while B is still in-flight -> must NOT unlock B or release _decisionGate
        refreshATcs.SetResult(AdminModerationQueueResult.Success([roomB], page: 1, pageSize: 20, totalCount: 1));
        await approveATask;

        Assert.That(_viewModel.IsSubmittingDecision, Is.True);

        // 4. Attempt a second submit for B while B is still in-flight -> must be blocked
        var approveBSecondCall = _viewModel.ConfirmApproveAsync();
        _mockService.Verify(s => s.ApproveRoomAsync("b", It.IsAny<CancellationToken>()), Times.Once);

        // 5. Complete B
        approveBTcs.SetResult(AdminModerationActionResult.Success(new RoomModerationDecisionResult(
            "b", "campus-ictu", roomB.Title, "Available", RoomModerationStatus.Approved, true, Guid.NewGuid(), DateTimeOffset.UtcNow, null)));
        await Task.WhenAll(approveBFirstCall, approveBSecondCall);

        Assert.That(_viewModel.IsSubmittingDecision, Is.False);
        _mockService.Verify(s => s.ApproveRoomAsync("b", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task ConfirmApproveAsync_WhenNotFoundAndRefreshFails_RemovesRoomImmediatelyAndDecrementsTotalCount()
    {
        var deletedRoom = CreatePendingItem("room-404", "Phòng đã bị xóa");
        var remainingRoom = CreatePendingItem("room-keep", "Phòng còn lại");
        _viewModel.PendingRooms.Add(deletedRoom);
        _viewModel.PendingRooms.Add(remainingRoom);
        _viewModel.TotalPendingCount = 2;

        _mockService
            .Setup(s => s.ApproveRoomAsync("room-404", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationActionResult.Failure(
                "Tin đăng không còn tồn tại.",
                AdminModerationErrorKind.NotFound));
        _mockService
            .Setup(s => s.GetPendingRoomsAsync(null, 1, 20, "asc", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationQueueResult.Failure("Mất kết nối mạng.", AdminModerationErrorKind.Network));

        _viewModel.RequestApprove(deletedRoom);
        await _viewModel.ConfirmApproveAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.PendingRooms.Select(r => r.Id), Is.EqualTo(new[] { "room-keep" }));
            Assert.That(_viewModel.TotalPendingCount, Is.EqualTo(1));
            Assert.That(_viewModel.HasConfirmationBanner, Is.True);
            Assert.That(_viewModel.IsConflictBanner, Is.True);
            Assert.That(_viewModel.HasError, Is.True);
        });
    }

    [Test]
    public async Task ConfirmRejectAsync_WhenConflictAndRefreshFails_LocksRoomAndBlocksReopeningApproveOrRejectDialogs()
    {
        var conflictRoom = CreatePendingItem("room-409", "Phòng xung đột trạng thái");
        var otherRoom = CreatePendingItem("room-ok", "Phòng khác");
        _viewModel.PendingRooms.Add(conflictRoom);
        _viewModel.PendingRooms.Add(otherRoom);
        _viewModel.TotalPendingCount = 2;

        _mockService
            .Setup(s => s.RejectRoomAsync("room-409", "Địa chỉ không chính xác", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationActionResult.Failure(
                "Tin đăng đã được xử lý bởi quản trị viên khác.",
                AdminModerationErrorKind.Conflict));
        _mockService
            .Setup(s => s.GetPendingRoomsAsync(null, 1, 20, "asc", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationQueueResult.Failure("Mất kết nối mạng.", AdminModerationErrorKind.Network));

        _viewModel.OpenRejectDialog(conflictRoom);
        _viewModel.RejectionReason = "Địa chỉ không chính xác";
        await _viewModel.ConfirmRejectAsync();

        Assert.Multiple(() =>
        {
            Assert.That(conflictRoom.IsStaleOrLocked, Is.True);
            Assert.That(conflictRoom.CanModerate, Is.False);
            Assert.That(otherRoom.IsStaleOrLocked, Is.False);
            Assert.That(_viewModel.HasConfirmationBanner, Is.True);
            Assert.That(_viewModel.IsConflictBanner, Is.True);
            Assert.That(_viewModel.HasError, Is.True);
        });

        _viewModel.RequestApprove(conflictRoom);
        _viewModel.OpenRejectDialog(conflictRoom);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsApproveConfirmOpen, Is.False);
            Assert.That(_viewModel.PendingApproveRoom, Is.Null);
            Assert.That(_viewModel.IsRejectDialogOpen, Is.False);
            Assert.That(_viewModel.PendingRejectRoom, Is.Null);
        });

        _viewModel.RequestApprove(otherRoom);
        Assert.That(_viewModel.IsApproveConfirmOpen, Is.True);
    }

    [Test]
    public async Task ResetIfSessionChanged_WhilePreviousSessionLoadIsPending_CancelsOldLoadAllowsNewLoadAndDisplaysNewSessionData()
    {
        _sessionState.SessionEpoch = 1;
        var session1Tcs = new TaskCompletionSource<AdminModerationQueueResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var session1Token = CancellationToken.None;
        var session1Room = CreatePendingItem("room-session-1", "Tin phiên cũ");
        var session2Room = CreatePendingItem("room-session-2", "Tin phiên mới");
        var callCount = 0;

        _mockService
            .Setup(s => s.GetPendingRoomsAsync(null, 1, 20, "asc", It.IsAny<CancellationToken>()))
            .Returns((string? _, int _, int _, string _, CancellationToken ct) =>
            {
                callCount++;
                if (callCount == 1)
                {
                    session1Token = ct;
                    return session1Tcs.Task;
                }

                return Task.FromResult(AdminModerationQueueResult.Success([session2Room], page: 1, pageSize: 20, totalCount: 1));
            });

        // Start load for session 1 via LoadCommand (mirrors AdminModerationPage.OnAppearing)
        _viewModel.ResetIfSessionChanged();
        var session1LoadTask = _viewModel.LoadCommand.ExecuteAsync(null);
        Assert.That(_viewModel.IsLoading, Is.True);

        // Session changes while session 1 load is still pending
        _sessionState.SessionEpoch = 2;
        _viewModel.ResetIfSessionChanged();

        Assert.Multiple(() =>
        {
            Assert.That(session1Token.IsCancellationRequested, Is.True);
            Assert.That(_viewModel.IsLoading, Is.False);
        });

        // New session load runs immediately without being blocked by old IsLoading
        await _viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.PendingRooms.Select(r => r.Id), Is.EqualTo(new[] { "room-session-2" }));
            Assert.That(_viewModel.TotalPendingCount, Is.EqualTo(1));
            Assert.That(_viewModel.IsLoading, Is.False);
        });

        // Old session 1 response arrives later -> must be ignored
        session1Tcs.SetResult(AdminModerationQueueResult.Success([session1Room], page: 1, pageSize: 20, totalCount: 99));
        await session1LoadTask;

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.PendingRooms.Select(r => r.Id), Is.EqualTo(new[] { "room-session-2" }));
            Assert.That(_viewModel.TotalPendingCount, Is.EqualTo(1));
            Assert.That(_viewModel.IsLoading, Is.False);
        });
    }

    [Test]
    public async Task SelectCampusCommand_RapidlySwitchingCampusesViaICommandExecute_SwallowsCancellationAndDisplaysLatestCampus()
    {
        var ictuOption = _viewModel.CampusOptions.Single(c => c.CampusId == "campus-ictu");
        var tnutOption = _viewModel.CampusOptions.Single(c => c.CampusId == "campus-tnut");
        var tnutRoom = CreatePendingItem("room-tnut-1", "Phòng trọ TNUT", campusId: "campus-tnut");

        var ictuTcs = new TaskCompletionSource<AdminModerationQueueResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ictuToken = CancellationToken.None;

        _mockService
            .Setup(s => s.GetPendingRoomsAsync("campus-ictu", 1, 20, "asc", It.IsAny<CancellationToken>()))
            .Returns((string? _, int _, int _, string _, CancellationToken ct) =>
            {
                ictuToken = ct;
                ct.Register(() => ictuTcs.TrySetCanceled(ct));
                return ictuTcs.Task;
            });

        _mockService
            .Setup(s => s.GetPendingRoomsAsync("campus-tnut", 1, 20, "asc", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationQueueResult.Success([tnutRoom], page: 1, pageSize: 20, totalCount: 1));

        var previousContext = SynchronizationContext.Current;
        var capturingContext = new CapturingSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(capturingContext);

        Task? firstExecutionTask;
        Task? secondExecutionTask;

        try
        {
            ICommand selectCampusCommand = _viewModel.SelectCampusCommand;
            selectCampusCommand.Execute(ictuOption);
            firstExecutionTask = _viewModel.SelectCampusCommand.ExecutionTask;

            selectCampusCommand.Execute(tnutOption);
            secondExecutionTask = _viewModel.SelectCampusCommand.ExecutionTask;

            Assert.That(firstExecutionTask, Is.Not.Null);
            Assert.That(secondExecutionTask, Is.Not.Null);

            await Task.WhenAll(firstExecutionTask!, secondExecutionTask!);
            await Task.Yield();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }

        Assert.Multiple(() =>
        {
            Assert.That(capturingContext.Exceptions, Is.Empty);
            Assert.That(ictuToken.IsCancellationRequested, Is.True);
            Assert.That(firstExecutionTask!.Status, Is.EqualTo(TaskStatus.RanToCompletion));
            Assert.That(secondExecutionTask!.Status, Is.EqualTo(TaskStatus.RanToCompletion));
            Assert.That(_viewModel.SelectedCampusId, Is.EqualTo("campus-tnut"));
            Assert.That(tnutOption.IsSelected, Is.True);
            Assert.That(ictuOption.IsSelected, Is.False);
            Assert.That(_viewModel.PendingRooms.Select(r => r.Id), Is.EqualTo(new[] { "room-tnut-1" }));
            Assert.That(_viewModel.TotalPendingCount, Is.EqualTo(1));
            Assert.That(_viewModel.IsLoading, Is.False);
            Assert.That(_viewModel.HasError, Is.False);
        });
    }

    [Test]
    public async Task ConfirmApproveAsync_WhenRoomAGets404AndRoomBFailsValidationDuringARefresh_StillReloadsQueueAndAllowsLoadMore()
    {
        var roomA = CreatePendingItem("room-a", "Tin A đã bị xóa");
        var roomB = CreatePendingItem("room-b", "Tin B lỗi validation");
        var roomC = CreatePendingItem("room-c", "Tin C trang 1");
        var roomD = CreatePendingItem("room-d", "Tin D trang 2");

        var vm = new AdminModerationViewModel(_mockService.Object, _mockNavigation.Object, _sessionState)
        {
            PageSize = 2
        };

        var refreshAStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var refreshATcs = new TaskCompletionSource<AdminModerationQueueResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var approveBTcs = new TaskCompletionSource<AdminModerationActionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var page1CallCount = 0;

        _mockService
            .Setup(s => s.GetPendingRoomsAsync(null, 1, 2, "asc", It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                page1CallCount++;
                return page1CallCount switch
                {
                    1 => Task.FromResult(AdminModerationQueueResult.Success([roomA, roomB], page: 1, pageSize: 2, totalCount: 4)),
                    2 => StartRefreshA(),
                    _ => Task.FromResult(AdminModerationQueueResult.Success([roomB, roomC], page: 1, pageSize: 2, totalCount: 3))
                };

                Task<AdminModerationQueueResult> StartRefreshA()
                {
                    refreshAStarted.TrySetResult();
                    return refreshATcs.Task;
                }
            });

        _mockService
            .Setup(s => s.GetPendingRoomsAsync(null, 2, 2, "asc", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationQueueResult.Success([roomD], page: 2, pageSize: 2, totalCount: 3));

        _mockService
            .Setup(s => s.ApproveRoomAsync("room-a", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationActionResult.Failure("Tin đăng không tồn tại.", AdminModerationErrorKind.NotFound));

        _mockService
            .Setup(s => s.ApproveRoomAsync("room-b", It.IsAny<CancellationToken>()))
            .Returns(approveBTcs.Task);

        // 1. Initial load of page 1
        await vm.LoadAsync();
        Assert.That(vm.PendingRooms.Select(r => r.Id), Is.EqualTo(new[] { "room-a", "room-b" }));

        // 2. Approve room A -> 404 -> starts GET refresh #2
        vm.RequestApprove(roomA);
        var approveATask = vm.ConfirmApproveAsync();
        await refreshAStarted.Task;

        // 3. While A's refresh is in flight, approve room B -> increments _mutationVersion
        vm.RequestApprove(roomB);
        var approveBTask = vm.ConfirmApproveAsync();
        Assert.That(vm.IsSubmittingDecision, Is.True);

        // 4. Complete A's refresh while B is in flight -> ignored because _mutationVersion changed
        refreshATcs.SetResult(AdminModerationQueueResult.Success([roomB, roomC], page: 1, pageSize: 2, totalCount: 3));
        await approveATask;
        Assert.That(vm.PendingRooms.Select(r => r.Id), Is.EqualTo(new[] { "room-b" }));

        // 5. Room B fails with validation error -> pending post-decision reload must still run
        approveBTcs.SetResult(AdminModerationActionResult.Failure(
            "Dữ liệu phê duyệt không hợp lệ.",
            AdminModerationErrorKind.Validation));
        await approveBTask;

        Assert.Multiple(() =>
        {
            Assert.That(vm.DecisionErrorMessage, Is.EqualTo("Dữ liệu phê duyệt không hợp lệ."));
            Assert.That(vm.PendingRooms.Select(r => r.Id), Is.EqualTo(new[] { "room-b", "room-c" }));
            Assert.That(vm.TotalPendingCount, Is.EqualTo(3));
            Assert.That(vm.CurrentPage, Is.EqualTo(1));
            Assert.That(vm.HasMorePages, Is.True);
            Assert.That(vm.IsSubmittingDecision, Is.False);
        });
        _mockService.Verify(s => s.GetPendingRoomsAsync(null, 1, 2, "asc", It.IsAny<CancellationToken>()), Times.Exactly(3));

        // 6. Queue is fully synchronized, so LoadMoreAsync works cleanly
        await vm.LoadMoreAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.PendingRooms.Select(r => r.Id), Is.EqualTo(new[] { "room-b", "room-c", "room-d" }));
            Assert.That(vm.CurrentPage, Is.EqualTo(2));
            Assert.That(vm.HasMorePages, Is.False);
        });
        _mockService.Verify(s => s.GetPendingRoomsAsync(null, 2, 2, "asc", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task SelectCampusAsync_WhenNewCampusLoadFails_ClearsOldCampusRoomsShowsErrorAndBlocksModerationDialogs()
    {
        var ictuOption = _viewModel.CampusOptions.Single(c => c.CampusId == "campus-ictu");
        var tnutOption = _viewModel.CampusOptions.Single(c => c.CampusId == "campus-tnut");
        var ictuRoom = CreatePendingItem("room-ictu-1", "Phòng trọ ICTU", campusId: "campus-ictu");

        _mockService
            .Setup(s => s.GetPendingRoomsAsync("campus-ictu", 1, 20, "asc", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationQueueResult.Success([ictuRoom], page: 1, pageSize: 20, totalCount: 1));

        _mockService
            .Setup(s => s.GetPendingRoomsAsync("campus-tnut", 1, 20, "asc", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationQueueResult.Failure("Không thể kết nối máy chủ.", AdminModerationErrorKind.Network));

        // 1. Load ICTU successfully and open detail sheet for an ICTU room
        await _viewModel.SelectCampusAsync(ictuOption);
        _viewModel.OpenRoomDetail(ictuRoom);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.PendingRooms.Select(r => r.Id), Is.EqualTo(new[] { "room-ictu-1" }));
            Assert.That(_viewModel.IsDetailSheetOpen, Is.True);
        });

        // 2. Switch to TNUT and fail with network error -> old ICTU items cleared & detail sheet closed
        await _viewModel.SelectCampusAsync(tnutOption);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.SelectedCampusId, Is.EqualTo("campus-tnut"));
            Assert.That(tnutOption.IsSelected, Is.True);
            Assert.That(ictuOption.IsSelected, Is.False);
            Assert.That(_viewModel.PendingRooms, Is.Empty);
            Assert.That(_viewModel.TotalPendingCount, Is.EqualTo(0));
            Assert.That(_viewModel.CurrentPage, Is.EqualTo(1));
            Assert.That(_viewModel.HasMorePages, Is.False);
            Assert.That(_viewModel.HasError, Is.True);
            Assert.That(_viewModel.ErrorMessage, Is.EqualTo("Không thể kết nối máy chủ."));
            Assert.That(_viewModel.IsDetailSheetOpen, Is.False);
            Assert.That(_viewModel.SelectedDetailRoom, Is.Null);
        });

        // 3. Attempting to open approve/reject/detail dialogs for stale ICTU room must be blocked
        _viewModel.RequestApprove(ictuRoom);
        _viewModel.OpenRejectDialog(ictuRoom);
        _viewModel.OpenRoomDetail(ictuRoom);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsApproveConfirmOpen, Is.False);
            Assert.That(_viewModel.PendingApproveRoom, Is.Null);
            Assert.That(_viewModel.IsRejectDialogOpen, Is.False);
            Assert.That(_viewModel.PendingRejectRoom, Is.Null);
            Assert.That(_viewModel.IsDetailSheetOpen, Is.False);
            Assert.That(_viewModel.SelectedDetailRoom, Is.Null);
        });
    }

    private static PendingRoomModerationItem CreatePendingItem(
        string id,
        string title,
        IReadOnlyList<string>? imageUrls = null,
        string campusId = "campus-ictu") =>
        new(
            Id: id,
            CampusId: campusId,
            Title: title,
            Description: "Phòng trọ thoáng mát gần cổng trường ICTU",
            Price: 1_800_000m,
            Deposit: 500_000m,
            Currency: "VND",
            Area: 22.0,
            RoomType: "BoardingRoom",
            Address: "Ngõ 89 Z115, Quyết Thắng",
            ThumbnailUrl: imageUrls?.FirstOrDefault(),
            ImageUrls: imageUrls ?? [],
            Amenities: ["Điều hòa", "Wi-Fi"],
            HouseRules: ["Không hút thuốc"],
            Latitude: 21.5852,
            Longitude: 105.8073,
            LandlordId: Guid.NewGuid(),
            LandlordName: "Chủ trọ mẫu",
            LandlordEmail: "landlord@test.vn",
            LandlordPhone: "0912345678",
            Status: "Pending",
            ModerationStatus: RoomModerationStatus.Pending,
            CreatedAt: DateTimeOffset.UtcNow.AddHours(-2),
            LastUpdatedAt: null);

    private sealed class StubAuthSessionState : IAuthSessionState
    {
        public bool IsAuthenticated => CurrentUser is not null;
        public bool IsInitialized => true;
        public AuthUser? CurrentUser { get; set; }
        public long SessionEpoch { get; set; }

#pragma warning disable CS0067
        public event EventHandler<AuthUser?>? CurrentUserChanged;
#pragma warning restore CS0067

        public Task EnsureInitializedAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class CapturingSynchronizationContext : SynchronizationContext
    {
        private readonly ConcurrentQueue<Exception> _exceptions = new();

        public IReadOnlyCollection<Exception> Exceptions => _exceptions.ToArray();

        public override void Post(SendOrPostCallback d, object? state)
        {
            try
            {
                d(state);
            }
            catch (Exception ex)
            {
                _exceptions.Enqueue(ex);
            }
        }
    }
}
