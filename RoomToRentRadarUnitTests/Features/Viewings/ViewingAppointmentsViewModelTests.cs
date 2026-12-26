using System.Net;
using Moq;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Infrastructure.Services;
using RoomToRentRadar.Models.RoomDetails;
using RoomToRentRadar.Models.Viewings;
using RoomToRentRadar.Services.RoomDetails;
using RoomToRentRadar.Services.RoomListings;
using RoomToRentRadar.Services.Viewings;
using RoomToRentRadar.Shared.Services;
using RoomToRentRadar.ViewModels.RoomDetails;
using RoomToRentRadar.ViewModels.Viewings;

namespace RoomToRentRadarUnitTests.Features.Viewings;

public class ViewingAppointmentsViewModelTests
{
    private static ViewingAppointmentItem CreateSampleItem(
        string id = "apt-1",
        ViewingAppointmentStatus status = ViewingAppointmentStatus.Pending,
        DateTimeOffset? startUtc = null)
    {
        var start = startUtc ?? DateTimeOffset.UtcNow.AddDays(2);
        return new ViewingAppointmentItem(
            Id: id,
            RoomId: "room-1",
            RoomTitle: "Studio Near ICTU",
            TenantId: Guid.NewGuid(),
            LandlordId: Guid.NewGuid(),
            ScheduledStartUtc: start,
            ScheduledEndUtc: start.AddHours(1),
            Note: "Check wifi",
            Status: status,
            DeclineReason: null,
            CreatedAtUtc: DateTimeOffset.UtcNow,
            UpdatedAtUtc: DateTimeOffset.UtcNow);
    }

    [Test]
    public async Task LoadAsync_AsStudent_LoadsTenantViewingsAndCancelsSuccessfully()
    {
        var item = CreateSampleItem();
        var cancelledItem = item with { Status = ViewingAppointmentStatus.Cancelled };

        var viewingService = new Mock<IViewingAppointmentService>();
        viewingService
            .Setup(s => s.GetTenantViewingsAsync(null, 1, 20, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ViewingListResult.Success(new PagedViewingAppointmentsResult([item], 1, 20, 1)));
        viewingService
            .Setup(s => s.CancelViewingAsync(item.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ViewingActionResult.Success(cancelledItem));

        var session = new Mock<IAuthenticationSessionService>();
        session.SetupGet(s => s.IsAuthenticated).Returns(true);
        session.SetupGet(s => s.CurrentUser).Returns(new AuthUser(item.TenantId, "student@ictu.edu.vn", "Student", "STUDENT", true));

        var vm = new ViewingAppointmentsViewModel(
            viewingService.Object,
            session.Object,
            Mock.Of<IErrorHandler>(),
            displayAlertAsync: (_, _, _, _) => Task.FromResult(true));

        await vm.LoadAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsTenantMode, Is.True);
            Assert.That(vm.IsLandlordMode, Is.False);
            Assert.That(vm.Appointments, Has.Count.EqualTo(1));
        });

        await vm.CancelAppointmentAsync(vm.Appointments[0]);

        Assert.That(vm.Appointments[0].Status, Is.EqualTo(ViewingAppointmentStatus.Cancelled));
    }

    [Test]
    public async Task ConfirmAppointmentAsync_AsLandlordWhenSlotConflicts_ShowsErrorAndKeepsPending()
    {
        var item = CreateSampleItem();
        var alerts = new List<string>();

        var viewingService = new Mock<IViewingAppointmentService>();
        viewingService
            .Setup(s => s.GetLandlordViewingsAsync(null, 1, 20, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ViewingListResult.Success(new PagedViewingAppointmentsResult([item], 1, 20, 1)));
        viewingService
            .Setup(s => s.ConfirmViewingAsync(item.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ViewingActionResult.Failure(
                "Cannot confirm: this slot overlaps an existing confirmed viewing for this room.",
                isConflict: true));

        var session = new Mock<IAuthenticationSessionService>();
        session.SetupGet(s => s.IsAuthenticated).Returns(true);
        session.SetupGet(s => s.CurrentUser).Returns(new AuthUser(item.LandlordId, "landlord@ictu.edu.vn", "Landlord", "LANDLORD", true));

        var vm = new ViewingAppointmentsViewModel(
            viewingService.Object,
            session.Object,
            Mock.Of<IErrorHandler>(),
            displayAlertAsync: (_, message, _, _) =>
            {
                alerts.Add(message);
                return Task.FromResult(true);
            });

        await vm.LoadAsync();
        await vm.ConfirmAppointmentAsync(vm.Appointments[0]);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsLandlordMode, Is.True);
            Assert.That(vm.Appointments[0].Status, Is.EqualTo(ViewingAppointmentStatus.Pending));
            Assert.That(vm.ErrorMessage, Does.Contain("overlaps"));
            Assert.That(alerts, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task LoadMoreAsync_WhenPage2FailsThenRetries_DoesNotSkipPage2()
    {
        var page1Item = CreateSampleItem("apt-1");
        var page2Item = CreateSampleItem("apt-2");

        var viewingService = new Mock<IViewingAppointmentService>();
        viewingService
            .Setup(s => s.GetTenantViewingsAsync(null, 1, 20, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ViewingListResult.Success(new PagedViewingAppointmentsResult([page1Item], 1, 20, 2)));
        viewingService
            .SetupSequence(s => s.GetTenantViewingsAsync(null, 2, 20, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ViewingListResult.Failure("Transient error"))
            .ReturnsAsync(ViewingListResult.Success(new PagedViewingAppointmentsResult([page2Item], 2, 20, 2)));

        var session = new Mock<IAuthenticationSessionService>();
        session.SetupGet(s => s.IsAuthenticated).Returns(true);
        session.SetupGet(s => s.CurrentUser).Returns(new AuthUser(page1Item.TenantId, "student@ictu.edu.vn", "Student", "STUDENT", true));

        var vm = new ViewingAppointmentsViewModel(
            viewingService.Object,
            session.Object,
            Mock.Of<IErrorHandler>());

        await vm.LoadAsync();
        Assert.That(vm.CanLoadMore, Is.True);

        await vm.LoadMoreAsync();
        Assert.Multiple(() =>
        {
            Assert.That(vm.Appointments, Has.Count.EqualTo(1));
            Assert.That(vm.HasError, Is.True);
            Assert.That(vm.CanLoadMore, Is.True);
        });

        await vm.LoadMoreAsync();
        Assert.Multiple(() =>
        {
            Assert.That(vm.Appointments, Has.Count.EqualTo(2));
            Assert.That(vm.Appointments[1].Id, Is.EqualTo("apt-2"));
            Assert.That(vm.CanLoadMore, Is.False);
        });
    }

    [Test]
    public async Task SelectFilterAndDecline_RemovesItemWhenStatusNoLongerMatchesFilter_AndHandlesCancelledPrompt()
    {
        var item = CreateSampleItem("apt-1", ViewingAppointmentStatus.Pending);
        var declined = item with { Status = ViewingAppointmentStatus.Declined, DeclineReason = "Occupied" };

        var viewingService = new Mock<IViewingAppointmentService>();
        viewingService
            .SetupSequence(s => s.GetLandlordViewingsAsync(ViewingAppointmentStatus.Pending, 1, 20, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ViewingListResult.Success(new PagedViewingAppointmentsResult([item], 1, 20, 1)))
            .ReturnsAsync(ViewingListResult.Success(new PagedViewingAppointmentsResult([], 1, 20, 0)));
        viewingService
            .Setup(s => s.DeclineViewingAsync(item.Id, "Occupied", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ViewingActionResult.Success(declined));

        var session = new Mock<IAuthenticationSessionService>();
        session.SetupGet(s => s.IsAuthenticated).Returns(true);
        session.SetupGet(s => s.CurrentUser).Returns(new AuthUser(item.LandlordId, "landlord@ictu.edu.vn", "Landlord", "LANDLORD", true));

        var promptResult = "__CANCELLED__";
        var vm = new ViewingAppointmentsViewModel(
            viewingService.Object,
            session.Object,
            Mock.Of<IErrorHandler>(),
            displayAlertAsync: (_, _, _, _) => Task.FromResult(true),
            promptReasonAsync: (_, _) => Task.FromResult<string?>(promptResult));

        await vm.SelectFilterAsync("PENDING");
        await vm.DeclineAppointmentAsync(vm.Appointments[0]);
        viewingService.Verify(s => s.DeclineViewingAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);

        promptResult = "Occupied";
        await vm.DeclineAppointmentAsync(vm.Appointments[0]);

        Assert.Multiple(() =>
        {
            Assert.That(vm.Appointments, Is.Empty);
            Assert.That(vm.IsEmpty, Is.True);
        });
    }

    [Test]
    public async Task CurrentUserChanged_ClearsAppointmentsAndMarksEmpty()
    {
        var item = CreateSampleItem();
        var viewingService = new Mock<IViewingAppointmentService>();
        viewingService
            .Setup(s => s.GetTenantViewingsAsync(null, 1, 20, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ViewingListResult.Success(new PagedViewingAppointmentsResult([item], 1, 20, 1)));

        var session = new Mock<IAuthenticationSessionService>();
        session.SetupGet(s => s.IsAuthenticated).Returns(true);
        session.SetupGet(s => s.CurrentUser).Returns(new AuthUser(item.TenantId, "student@ictu.edu.vn", "Student", "STUDENT", true));

        var vm = new ViewingAppointmentsViewModel(
            viewingService.Object,
            session.Object,
            Mock.Of<IErrorHandler>());

        await vm.LoadAsync();
        Assert.That(vm.Appointments, Has.Count.EqualTo(1));

        session.Raise(s => s.CurrentUserChanged += null, session.Object, default(AuthUser)!);

        Assert.Multiple(() =>
        {
            Assert.That(vm.Appointments, Is.Empty);
            Assert.That(vm.IsEmpty, Is.True);
            Assert.That(vm.CanLoadMore, Is.False);
        });
    }

    [Test]
    public async Task CurrentUserChanged_WhenSameUserAndRoleRefreshToken_DoesNotClearListOrCancelInFlightRequest()
    {
        var item = CreateSampleItem();
        var sameUser = new AuthUser(item.TenantId, "student@ictu.edu.vn", "Student", "STUDENT", true);
        var inFlightLoad = new TaskCompletionSource<ViewingListResult>(TaskCreationOptions.RunContinuationsAsynchronously);

        var viewingService = new Mock<IViewingAppointmentService>();
        viewingService
            .SetupSequence(s => s.GetTenantViewingsAsync(null, 1, 20, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ViewingListResult.Success(new PagedViewingAppointmentsResult([item], 1, 20, 1)))
            .Returns(inFlightLoad.Task);

        var session = new Mock<IAuthenticationSessionService>();
        session.SetupGet(s => s.IsAuthenticated).Returns(true);
        session.SetupGet(s => s.CurrentUser).Returns(sameUser);

        var vm = new ViewingAppointmentsViewModel(
            viewingService.Object,
            session.Object,
            Mock.Of<IErrorHandler>());

        await vm.LoadAsync();
        Assert.That(vm.Appointments, Has.Count.EqualTo(1));

        var refreshTask = vm.RefreshAsync();
        Assert.That(vm.IsBusy, Is.True);

        // Simulate token refresh emitting CurrentUserChanged with the same user Id and Role.
        session.Raise(s => s.CurrentUserChanged += null, session.Object, sameUser);
        Assert.That(vm.Appointments, Has.Count.EqualTo(1));

        inFlightLoad.SetResult(ViewingListResult.Success(new PagedViewingAppointmentsResult([item], 1, 20, 1)));
        await refreshTask;

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsBusy, Is.False);
            Assert.That(vm.IsActionBusy, Is.False);
            Assert.That(vm.Appointments, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task ConfirmAppointmentAsync_With21PendingItems_ReloadsPage1So21stItemIsNotSkipped()
    {
        var landlordId = Guid.NewGuid();
        var allItems = Enumerable.Range(1, 21)
            .Select(i => CreateSampleItem($"apt-{i}", ViewingAppointmentStatus.Pending) with { LandlordId = landlordId })
            .ToList();
        var confirmedFirst = allItems[0] with { Status = ViewingAppointmentStatus.Confirmed };

        var viewingService = new Mock<IViewingAppointmentService>();
        viewingService
            .SetupSequence(s => s.GetLandlordViewingsAsync(ViewingAppointmentStatus.Pending, 1, 20, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ViewingListResult.Success(new PagedViewingAppointmentsResult(allItems.Take(20).ToList(), 1, 20, 21)))
            .ReturnsAsync(ViewingListResult.Success(new PagedViewingAppointmentsResult(allItems.Skip(1).Take(20).ToList(), 1, 20, 20)));
        viewingService
            .Setup(s => s.ConfirmViewingAsync("apt-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ViewingActionResult.Success(confirmedFirst));

        var session = new Mock<IAuthenticationSessionService>();
        session.SetupGet(s => s.IsAuthenticated).Returns(true);
        session.SetupGet(s => s.CurrentUser).Returns(new AuthUser(landlordId, "landlord@ictu.edu.vn", "Landlord", "LANDLORD", true));

        var vm = new ViewingAppointmentsViewModel(
            viewingService.Object,
            session.Object,
            Mock.Of<IErrorHandler>(),
            displayAlertAsync: (_, _, _, _) => Task.FromResult(true));

        await vm.SelectFilterAsync("PENDING");
        Assert.Multiple(() =>
        {
            Assert.That(vm.Appointments, Has.Count.EqualTo(20));
            Assert.That(vm.CanLoadMore, Is.True);
        });

        await vm.ConfirmAppointmentAsync(vm.Appointments[0]);

        Assert.Multiple(() =>
        {
            Assert.That(vm.Appointments, Has.Count.EqualTo(20));
            Assert.That(vm.Appointments.Select(a => a.Id), Does.Not.Contain("apt-1"));
            Assert.That(vm.Appointments.Select(a => a.Id), Does.Contain("apt-21"));
            Assert.That(vm.CanLoadMore, Is.False);
        });
    }

    [Test]
    public async Task RoomDetailViewModel_CloseRequestViewingDuringInFlightSubmit_IsBlockedUntilSubmitCompletes()
    {
        var tcs = new TaskCompletionSource<ViewingActionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var viewingService = new Mock<IViewingAppointmentService>();
        viewingService
            .Setup(s => s.RequestViewingAsync("room-1", It.IsAny<DateTimeOffset>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Returns(tcs.Task);

        var session = new Mock<IAuthenticationSessionService>();
        session.SetupGet(s => s.IsAuthenticated).Returns(true);
        session.SetupGet(s => s.CurrentUser).Returns(new AuthUser(Guid.NewGuid(), "student@ictu.edu.vn", "Student", "STUDENT", true));

        var vm = new RoomDetailViewModel(
            Mock.Of<IRoomDetailService>(),
            Mock.Of<IErrorHandler>(),
            session.Object,
            new Mock<IFavouritesCoordinator>().Object,
            Mock.Of<IFavouritesService>(),
            displayAlertAsync: (_, _, _, _) => Task.FromResult(true),
            viewingAppointmentService: viewingService.Object)
        {
            RoomId = "room-1",
            Room = new RoomDetailModel { Id = "room-1", Title = "Studio Near ICTU", Status = ListingStatus.Available }
        };

        await vm.BookInspectionAsync();
        vm.ViewingDate = DateTime.Today.AddDays(2);
        var submitTask = vm.SubmitViewingRequestAsync();

        Assert.That(vm.IsRequestViewingSubmitting, Is.True);

        // Closing during an active submission is blocked so the user cannot abandon and duplicate the request.
        vm.CloseRequestViewingCommand.Execute(null);
        Assert.Multiple(() =>
        {
            Assert.That(vm.IsRequestViewingVisible, Is.True);
            Assert.That(vm.IsRequestViewingSubmitting, Is.True);
            Assert.That(vm.CanSubmitViewingRequest, Is.False);
        });

        tcs.SetResult(ViewingActionResult.Success(CreateSampleItem()));
        await submitTask;

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsRequestViewingVisible, Is.False);
            Assert.That(vm.IsRequestViewingSubmitting, Is.False);
            Assert.That(vm.CanSubmitViewingRequest, Is.True);
        });
    }

    [Test]
    public async Task RoomDetailViewModel_WhenViewingServiceInjected_OpensOverlayAndSubmitsRequest()
    {
        var item = CreateSampleItem();
        var alerts = new List<string>();

        var viewingService = new Mock<IViewingAppointmentService>();
        viewingService
            .Setup(s => s.RequestViewingAsync("room-1", It.IsAny<DateTimeOffset>(), "Morning visit", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ViewingActionResult.Success(item));

        var session = new Mock<IAuthenticationSessionService>();
        session.SetupGet(s => s.IsAuthenticated).Returns(true);
        session.SetupGet(s => s.CurrentUser).Returns(new AuthUser(item.TenantId, "student@ictu.edu.vn", "Student", "STUDENT", true));

        var vm = new RoomDetailViewModel(
            Mock.Of<IRoomDetailService>(),
            Mock.Of<IErrorHandler>(),
            session.Object,
            new Mock<IFavouritesCoordinator>().Object,
            Mock.Of<IFavouritesService>(),
            displayAlertAsync: (title, _, _, _) =>
            {
                alerts.Add(title);
                return Task.FromResult(true);
            },
            viewingAppointmentService: viewingService.Object)
        {
            RoomId = "room-1",
            Room = new RoomDetailModel { Id = "room-1", Title = "Studio Near ICTU", Status = ListingStatus.Available }
        };

        await vm.BookInspectionAsync();
        Assert.That(vm.IsRequestViewingVisible, Is.True);

        vm.ViewingDate = DateTime.Today.AddDays(-1);
        await vm.SubmitViewingRequestAsync();
        Assert.Multiple(() =>
        {
            Assert.That(vm.IsRequestViewingVisible, Is.True);
            Assert.That(vm.HasRequestViewingError, Is.True);
        });

        vm.ViewingDate = DateTime.Today.AddDays(2);
        vm.ViewingTime = new TimeSpan(10, 0, 0);
        vm.ViewingNote = "Morning visit";
        await vm.SubmitViewingRequestAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsRequestViewingVisible, Is.False);
            Assert.That(vm.HasRequestViewingError, Is.False);
            Assert.That(alerts, Contains.Item("Viewing Requested"));
        });
    }

    private sealed class FakeThrowingApiClient(Func<string, Exception> exceptionFactory) : IApiClient
    {
        public Task<TResponse?> GetAsync<TResponse>(string endpoint, CancellationToken cancellationToken = default) =>
            Task.FromException<TResponse?>(exceptionFactory(endpoint));

        public Task<TResponse?> PutAsync<TRequest, TResponse>(string endpoint, TRequest request, CancellationToken cancellationToken = default) =>
            Task.FromException<TResponse?>(exceptionFactory(endpoint));

        public Task<TResponse?> PostAsync<TRequest, TResponse>(string endpoint, TRequest request, CancellationToken cancellationToken = default) =>
            Task.FromException<TResponse?>(exceptionFactory(endpoint));
    }

    [Test]
    public async Task ViewingAppointmentService_MapsHttpStatusCodesAndValidatesPastTime()
    {
        var statusToReturn = HttpStatusCode.TooManyRequests;
        var service = new ViewingAppointmentService(
            new FakeThrowingApiClient(_ => new HttpRequestException("Error", null, statusToReturn)));

        var pastResult = await service.RequestViewingAsync("room-1", DateTimeOffset.UtcNow.AddMinutes(-5), null);
        Assert.Multiple(() =>
        {
            Assert.That(pastResult.IsSuccess, Is.False);
            Assert.That(pastResult.IsValidationError, Is.True);
        });

        var rateLimited = await service.ConfirmViewingAsync("apt-1");
        Assert.Multiple(() =>
        {
            Assert.That(rateLimited.IsSuccess, Is.False);
            Assert.That(rateLimited.ErrorMessage, Does.Contain("Too many"));
        });

        statusToReturn = HttpStatusCode.Conflict;
        var conflict = await service.ConfirmViewingAsync("apt-1");
        Assert.Multiple(() =>
        {
            Assert.That(conflict.IsSuccess, Is.False);
            Assert.That(conflict.IsConflict, Is.True);
            Assert.That(conflict.ErrorMessage, Does.Contain("refresh"));
        });
    }

    [Test]
    public void RouteGuardService_ViewingAppointments_AllowsStudentAndLandlordAndBlocksGuestOrAdmin()
    {
        var guard = new RouteGuardService();
        var student = new AuthUser(Guid.NewGuid(), "s@ictu.edu.vn", "Student", "STUDENT", true);
        var landlord = new AuthUser(Guid.NewGuid(), "l@ictu.edu.vn", "Landlord", "LANDLORD", true);
        var admin = new AuthUser(Guid.NewGuid(), "a@ictu.edu.vn", "Admin", "ADMIN", true);

        Assert.Multiple(() =>
        {
            Assert.That(guard.EvaluateRouteAccess(AppRoutes.ViewingAppointments, null), Is.EqualTo(RouteAccessStatus.RequiresAuthentication));
            Assert.That(guard.EvaluateRouteAccess(AppRoutes.ViewingAppointments, admin), Is.EqualTo(RouteAccessStatus.AccessDeniedRoleMismatch));
            Assert.That(guard.EvaluateRouteAccess(AppRoutes.ViewingAppointments, student), Is.EqualTo(RouteAccessStatus.Allowed));
            Assert.That(guard.EvaluateRouteAccess(AppRoutes.ViewingAppointments, landlord), Is.EqualTo(RouteAccessStatus.Allowed));
        });
    }

    [Test]
    public async Task ApplyQueryAttributes_WhenAlreadyLoaded_ReloadsWithNewRoomIdWithoutDoubleUnescape()
    {
        var item = CreateSampleItem();
        var viewingService = new Mock<IViewingAppointmentService>();
        viewingService
            .Setup(s => s.GetLandlordViewingsAsync(null, 1, 20, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ViewingListResult.Success(new PagedViewingAppointmentsResult([item], 1, 20, 1)));
        viewingService
            .Setup(s => s.GetLandlordViewingsAsync(null, "room%2F1", 1, 20, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ViewingListResult.Success(new PagedViewingAppointmentsResult([item], 1, 20, 1)));

        var session = new Mock<IAuthenticationSessionService>();
        session.SetupGet(s => s.IsAuthenticated).Returns(true);
        session.SetupGet(s => s.CurrentUser).Returns(new AuthUser(item.LandlordId, "l@ictu.edu.vn", "Landlord", "LANDLORD", true));

        var vm = new ViewingAppointmentsViewModel(
            viewingService.Object,
            session.Object,
            Mock.Of<IErrorHandler>());

        await vm.LoadAsync();
        vm.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room%2F1" });
        await Task.Delay(50);

        Assert.That(vm.ActiveRoomId, Is.EqualTo("room%2F1"));
        viewingService.Verify(s => s.GetLandlordViewingsAsync(null, "room%2F1", 1, 20, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task CancelAppointment_WhenDialogAlreadyOpen_BlocksConcurrentSecondDialog()
    {
        var item = CreateSampleItem();
        var dialogTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialogCalls = 0;

        var viewingService = new Mock<IViewingAppointmentService>();
        var session = new Mock<IAuthenticationSessionService>();
        session.SetupGet(s => s.IsAuthenticated).Returns(true);
        session.SetupGet(s => s.CurrentUser).Returns(new AuthUser(item.TenantId, "s@ictu.edu.vn", "Student", "STUDENT", true));

        var vm = new ViewingAppointmentsViewModel(
            viewingService.Object,
            session.Object,
            Mock.Of<IErrorHandler>(),
            displayAlertAsync: (_, _, _, _) =>
            {
                Interlocked.Increment(ref dialogCalls);
                return dialogTcs.Task;
            });

        var first = vm.CancelAppointmentAsync(item);
        var second = vm.CancelAppointmentAsync(item);
        dialogTcs.SetResult(false);
        await Task.WhenAll(first, second);

        Assert.That(dialogCalls, Is.EqualTo(1));
    }
}
