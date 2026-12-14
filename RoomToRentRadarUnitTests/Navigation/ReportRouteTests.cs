using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Notifications.Core;

namespace RoomToRentRadarUnitTests.Navigation;

/// <summary>
/// T12.2 / US12 &amp; T18.2–T18.3 / US18 — ensures report routes do not collide with Shell element routes
/// and verifies ReportResolved notification deep-linking.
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

    [Test]
    public void MyReportsRoute_DoesNotStartWithAShellElementRoute()
    {
        var firstSegment = AppRoutes.MyReports.Split('/')[0];

        Assert.Multiple(() =>
        {
            Assert.That(AppRoutes.MyReports, Is.EqualTo("my-reports"));
            Assert.That(ShellElementRoutes, Does.Not.Contain(firstSegment));
            Assert.That(AppRoutes.DetailRoutes, Does.Not.Contain(AppRoutes.MyReports));
        });
    }

    [Test]
    public void PushDeepLinkMapper_ReportTarget_BuildsMyReportsRouteAndRequiresSignIn()
    {
        var withId = PushDeepLinkMapper.TryBuildRoute(NotificationTargetType.Report, "rep-42");
        var withoutId = PushDeepLinkMapper.TryBuildRoute(NotificationTargetType.Report, null);
        var fromRawString = PushDeepLinkMapper.TryBuildRoute("Report", "rep/1");

        Assert.Multiple(() =>
        {
            Assert.That(withId, Is.EqualTo("my-reports?reportId=rep-42"));
            Assert.That(withoutId, Is.EqualTo("my-reports"));
            Assert.That(fromRawString, Is.EqualTo("my-reports?reportId=rep%2F1"));
            Assert.That(PushDeepLinkMapper.ResolvePendingRouteForSession(withId, isSignedIn: true), Is.EqualTo(withId));
            Assert.That(PushDeepLinkMapper.ResolvePendingRouteForSession(withId, isSignedIn: false), Is.Null);
        });
    }
}
