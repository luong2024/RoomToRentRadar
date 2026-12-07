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

        // Step 3: Confirm approve removes item, decrements TotalPendingCount, and shows confirmation banner
        _viewModel.RequestApprove(room);
        _mockService
            .Setup(s => s.ApproveRoomAsync(roomId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(AdminModerationActionResult.Success(new RoomModerationDecisionResult(
                roomId, "campus-ictu", room.Title, "Available", RoomModerationStatus.Approved, true, Guid.NewGuid(), DateTimeOffset.UtcNow, null)));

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

    private static PendingRoomModerationItem CreatePendingItem(
        string id,
        string title,
        IReadOnlyList<string>? imageUrls = null) =>
        new(
            Id: id,
            CampusId: "campus-ictu",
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
}
