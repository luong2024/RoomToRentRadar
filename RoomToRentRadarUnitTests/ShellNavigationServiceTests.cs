using Microsoft.Maui.Controls;
using Moq;
using RoomToRentRadar;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Infrastructure.Services;
using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.Services.Profile;
using RoomToRentRadar.Services.RoomListings;
using RoomToRentRadar.Shared.Services;
using RoomToRentRadar.ViewModels.Profile;
using RoomToRentRadar.ViewModels.RoomListings;

namespace RoomToRentRadarUnitTests;

public class ShellNavigationServiceTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void GetNavigationTarget_ForExplore_UsesSingleUseQueryAndPreservesCallerData(bool withParameters)
    {
        var parameters = withParameters
            ? new Dictionary<string, object>
            {
                ["search"] = "near campus",
                [AppRoutes.RoomListingsTabQueryKey] = AppRoutes.FavoritesTab
            }
            : null;

        var (route, query) = ShellNavigationService.GetNavigationTarget(AppRoutes.Explore, parameters);

        Assert.That(route, Is.EqualTo($"//{AppRoutes.RoomListings}"));
        Assert.That(query, Is.TypeOf<ShellNavigationQueryParameters>());
        Assert.That(query![AppRoutes.RoomListingsTabQueryKey], Is.EqualTo(AppRoutes.ExploreTab));
        if (parameters is not null)
        {
            Assert.That(query["search"], Is.EqualTo("near campus"));
            Assert.That(parameters[AppRoutes.RoomListingsTabQueryKey], Is.EqualTo(AppRoutes.FavoritesTab));
        }
    }

    [Test]
    public void GetNavigationTarget_ForOtherRoutes_PreservesRouteAndParameterLifetime()
    {
        var parameters = new Dictionary<string, object> { ["id"] = "room-1" };
        var (route, query) = ShellNavigationService.GetNavigationTarget(AppRoutes.RoomDetail, parameters);

        Assert.That(route, Is.EqualTo(AppRoutes.RoomDetail));
        Assert.That(query, Is.SameAs(parameters));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void GetSessionLossRedirect_OnProtectedRoute_RespectsExplicitLogoutOwner(bool signingOut)
    {
        var profile = $"//{AppRoutes.Profile}";
        var guard = new Mock<IRouteGuardService>(MockBehavior.Strict);
        guard.Setup(service => service.EvaluateRouteAccess(profile, null))
            .Returns(RouteAccessStatus.RequiresAuthentication);
        var loginRedirect = RouteGuardService.BuildLoginRedirectRoute(profile);
        guard.Setup(service => service.BuildLoginRedirectRoute(profile)).Returns(loginRedirect);

        var redirect = AppShell.GetSessionLossRedirect(guard.Object, profile, signingOut);

        Assert.That(redirect, Is.EqualTo(signingOut ? null : loginRedirect));
        guard.Verify(service => service.EvaluateRouteAccess(profile, null), signingOut ? Times.Never() : Times.Once());
        guard.Verify(service => service.BuildLoginRedirectRoute(profile), signingOut ? Times.Never() : Times.Once());
    }

    [Test]
    public async Task ShouldCancelNavigationForActiveSubmission_ProtectsActiveSubmitButAllowsSessionExpiryRedirect()
    {
        var gate = new TaskCompletionSource<CreateListingResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var createListingService = new Mock<ICreateListingService>();
        createListingService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .Returns(gate.Task);
        var mediaPicker = new Mock<IMediaPickerService>();
        var session = new Mock<IAuthenticationSessionService>();
        session.SetupGet(s => s.IsAuthenticated).Returns(true);
        session.SetupGet(s => s.SessionEpoch).Returns(1L);

        var vm = new CreateListingViewModel(createListingService.Object, mediaPicker.Object, session.Object)
        {
            Title = "Valid listing title near campus",
            Address = "12 Z115 Street",
            AreaText = "20",
            PriceText = "1500000",
            DepositText = "500000"
        };
        vm.SelectRoomType("BoardingRoom");
        vm.Extended.GeocodeDebounceDelay = TimeSpan.FromMinutes(10);
        vm.Extended.AvailableRoomCountText = "1";
        vm.Extended.MaxOccupantsText = "2";
        vm.Extended.SelectedProvince = new AdministrativeProvinceModel("19", "Tỉnh Thái Nguyên");
        vm.Extended.SelectedWard = new AdministrativeWardModel("05437", "Xã Quyết Thắng", "19");
        vm.Extended.StreetAddress = "12 Z115 Street";
        vm.Extended.RegisterManualLocationSelected();
        vm.Extended.ContactName = "Landlord A";
        vm.Extended.ContactPhone = "0912345678";
        vm.Extended.LandlordType = "Owner";
        vm.Extended.SelectWashingMachine("Shared");
        vm.Extended.SelectBathroom("Private");
        vm.Extended.SelectKitchen("Private");
        vm.Extended.SelectParking("Shared");
        vm.Extended.SelectAccessHours("Unrestricted");
        vm.Extended.SelectLivesWithLandlord("false");
        vm.Extended.SelectAllowsPets("false");
        vm.Extended.SelectAllowsCooking("true");
        vm.Extended.SelectVisitorPolicy("Allowed");
        vm.Extended.SelectTenantGender("Any");
        vm.Extended.SelectedMinimumLeaseOption = ListingExtendedFormState.MinimumLeaseOptions[3];
        vm.Extended.SelectedPaymentCycleOption = ListingExtendedFormState.PaymentCycleOptions[1];
        vm.Extended.SelectHasRentalContract("true");
        for (var i = 0; i < 3; i++)
        {
            vm.Photos.Add(new ListingPhotoItem
            {
                FilePath = $"photo_{i}.jpg",
                FileName = $"photo_{i}.jpg",
                FileSizeBytes = 1024
            });
        }

        var submitTask = vm.SubmitListingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(AppShell.ShouldCancelNavigationForActiveSubmission(vm, isRedirecting: false, isAuthenticated: true), Is.True);
            Assert.That(AppShell.ShouldCancelNavigationForActiveSubmission(vm, isRedirecting: true, isAuthenticated: true), Is.False);
            Assert.That(AppShell.ShouldCancelNavigationForActiveSubmission(vm, isRedirecting: false, isAuthenticated: false), Is.False);
        });

        gate.SetResult(CreateListingResult.Success("listing-shell-1"));
        await submitTask;

        Assert.That(AppShell.ShouldCancelNavigationForActiveSubmission(vm, isRedirecting: false, isAuthenticated: true), Is.False);
    }

    [Test]
    public void ResolveBottomTabRoute_ForAdminModeration_ReturnsAbsoluteShellRoute()
    {
        var route = ShellNavigationService.ResolveBottomTabRoute(AppRoutes.AdminModerationShell);
        var (targetRoute, query) = ShellNavigationService.GetNavigationTarget($"//{AppRoutes.AdminModerationShell}", null);

        Assert.Multiple(() =>
        {
            Assert.That(route, Is.EqualTo($"//{AppRoutes.AdminModerationShell}"));
            Assert.That(targetRoute, Is.EqualTo($"//{AppRoutes.AdminModerationShell}"));
            Assert.That(query, Is.Null);
        });
    }

    [TestCase(UserRoleConstants.Admin, "//rooms", true)]
    [TestCase("admin", "//rooms", true)]
    [TestCase(UserRoleConstants.Admin, "//rooms?bottomTab=explore", true)]
    [TestCase(UserRoleConstants.Admin, "//IMPL_rooms/IMPL_rooms/rooms", true)]
    [TestCase(UserRoleConstants.Admin, "//D_FAULT_FlyoutItem1/D_FAULT_Tab2/rooms", true)]
    [TestCase(UserRoleConstants.Admin, "//rooms?bottomTab=favorites", false)]
    [TestCase(UserRoleConstants.Admin, "//rooms/room-detail", false)]
    [TestCase(UserRoleConstants.Admin, "//map", false)]
    [TestCase(UserRoleConstants.Admin, "//auth/login", false)]
    [TestCase(UserRoleConstants.Admin, "//profile", false)]
    [TestCase(UserRoleConstants.Admin, "//admin-moderation", false)]
    [TestCase(UserRoleConstants.Admin, null, false)]
    [TestCase(UserRoleConstants.Admin, "", false)]
    [TestCase(UserRoleConstants.Student, "//rooms", false)]
    [TestCase(UserRoleConstants.Landlord, "//rooms", false)]
    [TestCase(null, "//rooms", false)]
    public void ShouldRedirectRestoredAdminFromRoute_OnlyRedirectsRestoredAdminAtInitialRoomsRoute(
        string? role,
        string? currentLocation,
        bool expectedRedirect)
    {
        var user = role is null
            ? null
            : new AuthUser(Guid.NewGuid(), "user@example.com", role, "LOCAL", true);

        Assert.That(AppShell.ShouldRedirectRestoredAdminFromRoute(user, currentLocation), Is.EqualTo(expectedRedirect));
    }

    [TestCase(UserRoleConstants.Admin, true)]
    [TestCase(UserRoleConstants.Student, false)]
    [TestCase(UserRoleConstants.Landlord, false)]
    public async Task ProfileViewModel_OpenAdminModerationCommand_NavigatesOnlyForAdmin(string role, bool shouldNavigate)
    {
        var navigation = new Mock<INavigationService>();
        var vm = new ProfileViewModel(
            Mock.Of<IProfileService>(),
            Mock.Of<IErrorHandler>(),
            Mock.Of<IAuthenticationSessionService>(),
            Mock.Of<IProfileUiThreadDispatcher>(),
            Mock.Of<IProfileAvatarPicker>(),
            navigation.Object)
        {
            Role = role
        };

        await vm.OpenAdminModerationCommand.ExecuteAsync(null);

        navigation.Verify(
            n => n.GoToAsync($"//{AppRoutes.AdminModerationShell}"),
            shouldNavigate ? Times.Once() : Times.Never());
    }
}
