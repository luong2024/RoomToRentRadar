using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.Navigation;

/// <summary>
/// T13.4 &amp; BUG-F1 regressions (found on the Pixel 7 emulator):
/// 1) Shell treats a pushed route whose first segment is a tab route as a relative path to that tab
///    and throws "Relative routing to shell elements is currently not supported".
/// 2) Android warm relaunch recreates AppShell in the same process; re-registering routes with new
///    RouteFactory instances throws "ArgumentException: Duplicated Route".
/// </summary>
[TestFixture]
public class CampusRouteTests
{
    private static readonly string[] ShellElementRoutes =
    [
        AppRoutes.Explore, AppRoutes.Map, AppRoutes.Saved, AppRoutes.MyListings,
        AppRoutes.Messages, AppRoutes.Moderation, AppRoutes.Account, AppRoutes.Login
    ];

    [Test]
    public void AccountCampusRoute_DoesNotStartWithAShellElementRoute()
    {
        var firstSegment = AppRoutes.AccountCampus.Split('/')[0];

        Assert.That(ShellElementRoutes, Does.Not.Contain(firstSegment));
    }

    [Test]
    public void AllDetailRoutes_DoNotStartWithAShellElementRoute()
    {
        Assert.Multiple(() =>
        {
            foreach (var route in AppRoutes.DetailRoutes)
            {
                var firstSegment = route.Split('/')[0];
                Assert.That(
                    ShellElementRoutes,
                    Does.Not.Contain(firstSegment),
                    $"Detail route '{route}' starts with Shell element route '{firstSegment}'.");
            }
        });
    }

    [Test]
    public void AppRoutesRegistration_RegisterAll_GuardsAgainstDuplicateRegistration()
    {
        var source = File.ReadAllText(Locate("RoomToRentRadar/Services/Navigation/AppRoutes.Registration.cs"));

        Assert.Multiple(() =>
        {
            Assert.That(source, Does.Contain("Interlocked.Exchange"),
                "AppRoutes.RegisterAll must guard against duplicate registration across warm relaunches.");
            Assert.That(source, Does.Contain("public override bool Equals("),
                "PlaceholderRouteFactory must override Equals by route so MAUI Routing.ValidateRoute recognizes identical routes.");
            Assert.That(source, Does.Contain("public override int GetHashCode("),
                "PlaceholderRouteFactory must override GetHashCode alongside Equals.");
        });
    }

    [Test]
    public void AppShell_RouteRegistration_IsGuardedOncePerProcess()
    {
        var source = File.ReadAllText(Locate("RoomToRentRadar/AppShell.xaml.cs"));

        Assert.Multiple(() =>
        {
            Assert.That(source, Does.Contain("RegisterRoutesOnce()"),
                "AppShell constructor must invoke an idempotent RegisterRoutesOnce helper.");
            Assert.That(source, Does.Contain("Interlocked.Exchange(ref _routesRegistered, 1)"),
                "RegisterRoutesOnce must execute at most once per process.");
        });
    }

    private static string Locate(string relativePath)
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, relativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate {relativePath}.");
    }
}
