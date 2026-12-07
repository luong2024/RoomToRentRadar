using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.Navigation;

/// <summary>
/// T08.5 / US08 — ensures <see cref="AppRoutes.AdminReview"/> is a valid detail route
/// that does not collide with a Shell root element route.
/// </summary>
[TestFixture]
public class AdminReviewRouteTests
{
    private static readonly string[] ShellElementRoutes =
    [
        AppRoutes.Explore, AppRoutes.Map, AppRoutes.Saved, AppRoutes.MyListings,
        AppRoutes.Messages, AppRoutes.Moderation, AppRoutes.Account, AppRoutes.Login
    ];

    [Test]
    public void AdminReviewRoute_DoesNotStartWithAShellElementRoute()
    {
        var firstSegment = AppRoutes.AdminReview.Split('/')[0];

        Assert.Multiple(() =>
        {
            Assert.That(AppRoutes.AdminReview, Is.EqualTo("admin/review"));
            Assert.That(ShellElementRoutes, Does.Not.Contain(firstSegment));
            Assert.That(AppRoutes.DetailRoutes, Does.Contain(AppRoutes.AdminReview));
        });
    }
}
