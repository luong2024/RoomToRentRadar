using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.Navigation;

/// <summary>
/// T12.2 / US12 — ensures <see cref="AppRoutes.RoomReport"/> does not collide with a Shell element route
/// (same MAUI Shell relative-routing invariant guarded by <see cref="CampusRouteTests"/>).
/// </summary>
[TestFixture]
public class ReportRouteTests
{
    private static readonly string[] ShellElementRoutes =
    [
        AppRoutes.Explore, AppRoutes.Map, AppRoutes.Saved, AppRoutes.MyListings,
        AppRoutes.Messages, AppRoutes.Moderation, AppRoutes.Account, AppRoutes.Login
    ];

    [Test]
    public void RoomReportRoute_DoesNotStartWithAShellElementRoute()
    {
        var firstSegment = AppRoutes.RoomReport.Split('/')[0];

        Assert.Multiple(() =>
        {
            Assert.That(AppRoutes.RoomReport, Is.EqualTo("report"));
            Assert.That(ShellElementRoutes, Does.Not.Contain(firstSegment));
        });
    }

    [Test]
    public void UserReportRoute_DoesNotStartWithAShellElementRoute()
    {
        var firstSegment = AppRoutes.UserReport.Split('/')[0];

        Assert.Multiple(() =>
        {
            Assert.That(AppRoutes.UserReport, Is.EqualTo("report-user"));
            Assert.That(ShellElementRoutes, Does.Not.Contain(firstSegment));
            Assert.That(AppRoutes.DetailRoutes, Does.Not.Contain(AppRoutes.UserReport));
        });
    }
}
