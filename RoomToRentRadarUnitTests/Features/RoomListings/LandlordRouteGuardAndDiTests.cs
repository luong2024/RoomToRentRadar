using Microsoft.Extensions.DependencyInjection;
using Moq;
using NUnit.Framework;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Infrastructure.DependencyInjection;
using RoomToRentRadar.Infrastructure.Services;
using RoomToRentRadar.Services.RoomListings;
using RoomToRentRadar.ViewModels.RoomListings;
using RoomToRentRadar.Views.RoomListings;

namespace RoomToRentRadarUnitTests.Features.RoomListings;

[TestFixture]
public sealed class LandlordRouteGuardAndDiTests
{
    [TestCase(AppRoutes.MyListings)]
    [TestCase("my-listings")]
    [TestCase(AppRoutes.EditListing)]
    [TestCase("//my-listings/edit-listing?listingId=room-1")]
    public void RouteGuard_AllowsLandlordOnly_DeniesStudentAdminAndGuest(string route)
    {
        var guard = new RouteGuardService();
        var guest = guard.EvaluateRouteAccess(route, null);
        var student = guard.EvaluateRouteAccess(route, new AuthUser(Guid.NewGuid(), "student@example.test", "STUDENT", "email", true));
        var landlord = guard.EvaluateRouteAccess(route, new AuthUser(Guid.NewGuid(), "landlord@example.test", "LANDLORD", "email", true));
        var admin = guard.EvaluateRouteAccess(route, new AuthUser(Guid.NewGuid(), "admin@example.test", "ADMIN", "email", true));

        Assert.Multiple(() =>
        {
            Assert.That(guest, Is.EqualTo(RouteAccessStatus.RequiresAuthentication));
            Assert.That(student, Is.EqualTo(RouteAccessStatus.AccessDeniedRoleMismatch));
            Assert.That(landlord, Is.EqualTo(RouteAccessStatus.Allowed));
            Assert.That(admin, Is.EqualTo(RouteAccessStatus.AccessDeniedRoleMismatch));
        });
    }

    [Test]
    public void EditListingRoute_DoesNotCollideWithRoomsShellElementPrefix()
    {
        Assert.That(AppRoutes.EditListing, Is.EqualTo("edit-listing"));
        Assert.That(AppRoutes.EditListing, Does.Not.StartWith($"{AppRoutes.RoomListings}/"));
    }

    [Test]
    public void MobileDependencyInjection_RegistersAndResolvesListingManagementTypes()
    {
        var services = new ServiceCollection();
        services.AddMobileInfrastructure();
        services.AddMobileFeatures();

        Assert.Multiple(() =>
        {
            Assert.That(services.Single(s => s.ServiceType == typeof(IMultipartPutApiClient)).Lifetime, Is.EqualTo(ServiceLifetime.Singleton));
            Assert.That(services.Single(s => s.ServiceType == typeof(ILandlordListingManagementService)).Lifetime, Is.EqualTo(ServiceLifetime.Transient));
            Assert.That(services.Single(s => s.ServiceType == typeof(MyListingsViewModel)).Lifetime, Is.EqualTo(ServiceLifetime.Transient));
            Assert.That(services.Single(s => s.ServiceType == typeof(EditListingViewModel)).Lifetime, Is.EqualTo(ServiceLifetime.Transient));
        });

        var runtimeServices = new ServiceCollection();
        runtimeServices.AddMobileFeatures();
        runtimeServices.AddSingleton(new ApiClient(new HttpClient { BaseAddress = new Uri("https://api.test/") }));
        runtimeServices.AddSingleton<IApiClient>(sp => sp.GetRequiredService<ApiClient>());
        runtimeServices.AddSingleton<IMultipartPutApiClient>(sp => sp.GetRequiredService<ApiClient>());
        runtimeServices.AddSingleton(Mock.Of<INavigationService>());
        runtimeServices.AddSingleton(Mock.Of<IMediaPickerService>());
        runtimeServices.AddSingleton(Mock.Of<IAuthSessionState>());

        using var provider = runtimeServices.BuildServiceProvider();

        Assert.Multiple(() =>
        {
            Assert.That(provider.GetRequiredService<ILandlordListingManagementService>(), Is.Not.Null);
            Assert.That(provider.GetRequiredService<MyListingsViewModel>(), Is.Not.Null);
            Assert.That(provider.GetRequiredService<EditListingViewModel>(), Is.Not.Null);
        });
    }
}
