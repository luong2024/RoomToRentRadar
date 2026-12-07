using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.Navigation;

/// <summary>
/// T12.3 / US12 — ensures <see cref="AppRoutes.AdminReport"/> is a valid detail route
/// that does not collide with a Shell root element route.
/// </summary>
[TestFixture]
public class AdminReportRouteTests
{
    private static readonly string[] ShellElementRoutes =
    [
        AppRoutes.Explore, AppRoutes.Map, AppRoutes.Saved, AppRoutes.MyListings,
        AppRoutes.Messages, AppRoutes.Moderation, AppRoutes.Account, AppRoutes.Login
    ];

    [Test]
    public void AdminReportRoute_DoesNotStartWithAShellElementRoute()
    {
        var firstSegment = AppRoutes.AdminReport.Split('/')[0];

        Assert.Multiple(() =>
        {
            Assert.That(AppRoutes.AdminReport, Is.EqualTo("admin/report"));
            Assert.That(ShellElementRoutes, Does.Not.Contain(firstSegment));
            Assert.That(AppRoutes.DetailRoutes, Does.Contain(AppRoutes.AdminReport));
        });
    }
}
