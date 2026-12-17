using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.Navigation;

/// <summary>
/// US21 / T21.2 — ensures Admin Dashboard, Campus Editor &amp; Audit Logs routes are Admin-only
/// and do not collide with Shell root element routes.
/// </summary>
[TestFixture]
public class AdminOperationalRoutesTests
{
    private static readonly string[] ShellElementRoutes =
    [
        AppRoutes.Explore, AppRoutes.Map, AppRoutes.Saved, AppRoutes.MyListings,
        AppRoutes.Messages, AppRoutes.Moderation, AppRoutes.Account, AppRoutes.Login
    ];

    [TestCase(AppRoutes.AdminDashboard, "admin/dashboard")]
    [TestCase(AppRoutes.AdminCampuses, "admin/campuses")]
    [TestCase(AppRoutes.AdminAuditLogs, "admin/audit-logs")]
    public void AdminOperationalRoute_DoesNotCollideWithShellRoot_AndRequiresAdminRole(
        string route,
        string expectedValue)
    {
        var firstSegment = route.Split('/')[0];

        Assert.Multiple(() =>
        {
            Assert.That(route, Is.EqualTo(expectedValue));
            Assert.That(ShellElementRoutes, Does.Not.Contain(firstSegment));
            Assert.That(NavigationPolicy.RequiredRole(route), Is.EqualTo("Admin"));
            Assert.That(NavigationPolicy.CanAccess("Admin", route), Is.True);
            Assert.That(NavigationPolicy.CanAccess("Student", route), Is.False);
            Assert.That(NavigationPolicy.CanAccess("Landlord", route), Is.False);
            Assert.That(NavigationPolicy.CanAccess(null, route), Is.False);
        });
    }
}
