using Microsoft.Maui.Controls;
using Moq;
using RoomToRentRadar;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Infrastructure.Services;
using RoomToRentRadar.Shared.Services;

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
}
