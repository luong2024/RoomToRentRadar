using NUnit.Framework.Interfaces;
using RoomToRentRadarUIAppiumTests.Support;

namespace RoomToRentRadarUIAppiumTests.Journeys;

public abstract class JourneyBase
{
    private AppDriver? _app;

    protected AppDriver App => _app ?? throw new InvalidOperationException("AppDriver has not been initialized.");

    [SetUp]
    public void SetUp()
    {
        _app = AppDriver.Launch();
        _app.RelaunchFresh();
        _app.WaitForVisible(Locators.TabAccount, _app.Settings.InitialLaunchTimeout);
    }

    [TearDown]
    public void TearDown()
    {
        if (_app is not null && TestContext.CurrentContext.Result.Outcome.Status == TestStatus.Failed)
        {
            AppiumFixture.CaptureFailureArtifacts(_app.Driver, TestContext.CurrentContext.Test.Name);
        }

        _app?.Dispose();
        _app = null;
    }

    protected void EnsureGuestState()
    {
        App.Tap(Locators.TabAccount);
        var wait = App.CreateWait(App.Settings.ExplicitWaitTimeout);
        wait.Until(_ =>
            App.IsVisibleNow(Locators.AccountGuestCard) ||
            App.IsVisibleNow(Locators.AccountSignOutButton));

        if (App.IsVisibleNow(Locators.AccountSignOutButton))
        {
            App.Tap(Locators.AccountSignOutButton);
            App.WaitUntilGone(Locators.AccountSignOutButton);
            App.WaitForVisible(Locators.ExploreRoomsList);
            App.Tap(Locators.TabAccount);
            App.WaitForVisible(Locators.AccountGuestCard);
        }
    }

    protected void GoToExploreAsGuestWithDefaultCampusAndNoFilters()
    {
        EnsureGuestState();
        App.Tap(Locators.TabExplore);
        var campusLabel = App.WaitForVisible(Locators.ExploreCampusName);

        if (!string.Equals(campusLabel.Text?.Trim(), "ICTU", StringComparison.OrdinalIgnoreCase))
        {
            App.Tap(Locators.ExploreCampusChip);
            App.EnterText(Locators.CampusSearchInput, "ICTU");
            App.Tap(Locators.CampusOptionRow);
            App.Tap(Locators.CampusUseButton);

            var wait = App.CreateWait(App.Settings.ExplicitWaitTimeout);
            wait.Until(_ =>
            {
                var updated = App.FindAllVisible(Locators.ExploreCampusName).FirstOrDefault();
                return updated is not null &&
                       string.Equals(updated.Text?.Trim(), "ICTU", StringComparison.OrdinalIgnoreCase);
            });
        }

        if (App.IsVisibleNow(Locators.ExploreClearFiltersButton))
        {
            App.Tap(Locators.ExploreClearFiltersButton);
            App.WaitUntilGone(Locators.ActiveFilterChip);
        }
    }
}
